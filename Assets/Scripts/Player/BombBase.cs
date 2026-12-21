using UnityEngine;
using Mirror;
using HR.Object.Player;
using HR.Map;
using HR.Network;
using System.Collections;
using System.Collections.Generic;

namespace HR.Object.Skill{
public class BombBase : NetworkBehaviour, IBushHideable, IBushTeamOwned
{
    [SerializeField] protected CharacterBase Owned;
    // Read-only access for skills that aren't themselves a BombBase (e.g.
    // Noel needs to confirm "is this the bomb in front of me actually mine"
    // before throwing it).
    public CharacterBase Owner => Owned;
    [SerializeField] protected Rigidbody Rd;
    [SerializeField] protected int AttackDamage;
    // SyncVar for the same reason as BombPower below - Rui's Hawk Eye reads
    // this (via FuseProgress) on the caster's own client, which isn't
    // necessarily the server, and needs the REAL fuse time (SetFuseTime can
    // shorten it, e.g. Botan's SSRB) rather than whatever the prefab default is.
    [SyncVar] [SerializeField] protected float BombTime;
    // SyncVar so a remote (non-host) client's own copy correctly reflects
    // the actual placing player's Fire Power - needed for Rui's Hawk Eye to
    // compute the right blast range for bombs it doesn't own. Nothing
    // client-side previously read this at all (SpawnExplosion is
    // [ServerCallback], so it never ran on clients anyway), so this only
    // adds correctness, nothing relies on the old plain-field behavior.
    [SyncVar] [SerializeField] protected int BombPower;
    private float Timer ;
    [SerializeField] GameObject ExplosionPrefab;

    // Tutorial full-control flow (see LevelEventTrigger.LeftBombBlastRadius) -
    // set via HoldFuse() right after Instantiate, before Start() runs, so the
    // normal Invoke'd timer below never gets scheduled at all. Something else
    // (Network_Manager, once the player has walked out of GetBlastCells())
    // is then responsible for calling the already-public SpawnExplosion()
    // directly - this bomb just sits there, armed but silent, until it does.
    bool holdFuse;
    public void HoldFuse()
    {
        holdFuse = true;
    }

    [SerializeField] Collider bombCollider;
    // Skill bombs that don't come out of the owner's normal bomb count (e.g.
    // Botan's SSRB) never decremented it on spawn, so refunding one here on
    // explosion would hand out a free bonus bomb. True by default since
    // every normal bomb DOES come out of that count.
    protected bool countsTowardBombLimit = true;
    public void SetCountsTowardBombLimit(bool value)
    {
        countsTowardBombLimit = value;
    }

    // One character this specific bomb's own blast won't hurt (e.g. Bae's
    // Dice Bomb shouldn't punish the caster for the free bomb they just
    // rolled) - passed down to every ExplosionSegment THIS bomb spawns.
    // Deliberately per-instance, not inherited: if this blast chain-reacts
    // into a different bomb (see SideExoplosion's CellType.Bomb case), that
    // bomb's own SpawnExplosion() runs with its own (usually unset)
    // immunity, so the chain still hurts the immune character same as
    // anyone else.
    protected CharacterBase blastImmuneCharacter;
    public void SetBlastImmuneCharacter(CharacterBase character)
    {
        blastImmuneCharacter = character;
    }

    // Deliberately skips the occupant tracking below entirely while true -
    // set by OllieHeadBomb while it's still actively flying (continuous
    // Rigidbody movement over/through characters, not a stationary placed
    // bomb), so passing over someone mid-flight can never flip this bomb's
    // own collider solid out from under it. False (tracked normally) for
    // every other kind of bomb, and for OllieHeadBomb too once it actually
    // comes to rest - see OllieHeadBomb.OnStartServer/CmdStopAndArm.
    protected bool suppressOccupantTracking = false;
    HashSet<NetworkIdentity> playersOnBomb = new();
    // Cached so anything that moves this bomb after it's placed (Watame's
    // Bomb Push, SSRB's own chase hops) can re-register it without a
    // GetComponent lookup every time.
    protected GridCell gridCell;
    // Captured at placement time (see OnStartServer) - a bomb can be placed
    // on top of a Bush (it's excluded from GridManager.IsOccupied), and
    // AddComponent<GridCell> below immediately overwrites the Bush's own
    // registration at this coord, so by the time this bomb explodes,
    // GridManager.TryGetCell(origin) would just find this bomb's own cell,
    // never the Bush underneath it. Held directly instead of relying on
    // that lookup, so SpawnExplosion can still burn it away.
    BushBlock bushUnderneath;

    // Set on every peer (not just the server) - Rui's Hawk Eye runs entirely
    // on the caster's own client and needs this to compute FuseProgress()
    // for bombs it doesn't own.
    float spawnTime;

    protected virtual void Start()
    {
        spawnTime = Time.time;
        if (!isServer) return;
        Timer = BombTime;
        if (!holdFuse) Invoke("SpawnExplosion", BombTime);
    }

    // 0 = just placed, 1 = about to explode - used by Rui's Hawk Eye to
    // color-code the highlight per bomb instead of a single flat color.
    public float FuseProgress()
    {
        if (BombTime <= 0f) return 1f;
        return Mathf.Clamp01((Time.time - spawnTime) / BombTime);
    }

    // void Update()
    // {
    //     if (!isServer) return;
    //     if (Timer > 0)
    //     {
    //         Timer -= Time.deltaTime;
    //     }
    //     else
    //     {
    //         // Spawn Explosion
    //         SpawnExplosion();
    //         NetworkServer.Destroy(gameObject);
    //     }
    // }

    public override void OnStartServer()
    {
        bombCollider.isTrigger = true; // ⭐ 關鍵

        // Must read this BEFORE AddComponent<GridCell> below, which
        // immediately registers this bomb's own cell at the same coord -
        // see bushUnderneath's own comment.
        Vector2Int coord = GridManager.Instance.WorldToGrid(transform.position);
        if (GridManager.Instance.TryGetCell(coord, out GridCell existingCell) && existingCell.type == CellType.Bush)
        {
            bushUnderneath = existingCell.GetComponent<BushBlock>();
        }

        // Register immediately (Spawn-time, not next-frame Start()) so a
        // rapid second CmdSpawnBomb can't sneak into the same cell first.
        gridCell = gameObject.AddComponent<GridCell>();
        gridCell.type = CellType.Bomb;
    }
    [ServerCallback]
    void OnTriggerEnter(Collider other)
    {
        if (suppressOccupantTracking) return;
        // CharacterBase specifically, not just any NetworkIdentity - a Bush
        // or SmokeField tile overlapping this bomb is also a
        // NetworkBehaviour (has a NetworkIdentity) and, as of this session,
        // also carries its own Rigidbody for trigger detection, so it would
        // otherwise get mistaken for "a player standing on me" too, and
        // since it never moves off its own tile again, this bomb's
        // playersOnBomb count would never be able to reach 0.
        CharacterBase character = other.GetComponentInParent<CharacterBase>();
        if (character == null) return;

        playersOnBomb.Add(character.netIdentity);
    }

    [ServerCallback]
    void OnTriggerExit(Collider other)
    {
        if (suppressOccupantTracking) return;
        CharacterBase character = other.GetComponentInParent<CharacterBase>();
        if (character == null) return;

        playersOnBomb.Remove(character.netIdentity);

        // ⭐ 只有「最後一個人離開」才變成牆
        if (playersOnBomb.Count == 0)
        {
            bombCollider.isTrigger = false;
        }
    }
    public void SetOwner(CharacterBase owner)
    {
        Owned = owner;
    }
    // IBushTeamOwned - lets BushBlock's occupantTeamIds track a hidden bomb
    // the same way it already tracks a hidden character.
    public int BushTeamID => Owned != null ? Owned.TeamID : -1;

    // Same team-relative concealment as CharacterBase.SetHiddenInBush - the
    // owner's own team still sees this bomb (e.g. Botan's SSRB, chasing an
    // enemy through a Bush/Smoke Field), every other team's clients just
    // disable the renderers outright.
    [SyncVar(hook = nameof(OnHiddenInBushChanged))] bool isHiddenInBush;
    [Server]
    public void SetHiddenInBush(bool hidden)
    {
        isHiddenInBush = hidden;
    }
    void OnHiddenInBushChanged(bool _, bool hidden)
    {
        Network_Manager manager = Network_Manager.singleton as Network_Manager;
        CharacterBase localCharacter = manager != null ? manager.Player_List.Find(p => p != null && p.isLocalPlayer) : null;
        bool visibleToMe = !hidden || (localCharacter != null && localCharacter.TeamID == BushTeamID);

        foreach (Renderer renderer in GetComponentsInChildren<Renderer>())
        {
            renderer.enabled = visibleToMe;
        }
    }
    public void SetPower(int power)
    {
        BombPower = power;
    }
    // Called before Start() runs (right after Instantiate, from
    // CmdSpawnBomb) so the shortened fuse is what Start() actually reads
    // into Timer/Invoke - e.g. Botan's quick-fuse skill.
    public void SetFuseTime(float time)
    {
        BombTime = time;
    }

    // Visually slides this bomb's transform to a world position over
    // `duration` seconds instead of snapping - shared by anything that
    // needs a bomb to look like it's actually traveling (SSRB's chase hops,
    // Watame's Bomb Push).
    protected IEnumerator SlideVisual(Vector3 destination, float duration)
    {
        Vector3 start = transform.position;
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            transform.position = Vector3.Lerp(start, destination, elapsed / duration);
            yield return null;
        }
        transform.position = destination; // guarantee an exact landing despite frame-time drift
    }

    // Server-only, fire-and-forget: physically relocate this bomb to a new
    // grid cell over `duration` seconds, keeping GridManager registration
    // correct throughout. Used by Watame's Bomb Push.
    [Server]
    public void MoveToCell(Vector2Int destination, float duration)
    {
        StartCoroutine(MoveToCellRoutine(destination, duration));
    }
    protected IEnumerator MoveToCellRoutine(Vector2Int destination, float duration)
    {
        GridManager.Instance.Unregister(gridCell.Coord, gridCell);
        gridCell.UpdateCoord(destination);
        GridManager.Instance.Register(destination, gridCell);
        yield return SlideVisual(GridManager.Instance.GridToWorld(destination), duration);
    }

    // Noel's Muscle Throw: bounces through every cell in `path` (worked out
    // by NoelSkill.Activate() - each blocked attempt along the way, ending
    // with the one clear cell it actually lands on), doing a visible arc
    // hop for each one in sequence, like a grenade actually bouncing off
    // obstacles instead of a single long throw straight to the final spot.
    // Only the LAST cell in the path is ever registered as this bomb's real
    // grid position - the earlier ones are purely visual waypoints, never
    // actually landed on (they're blocked, that's why it kept bouncing).
    // The bomb keeps whatever fuse was already ticking since it was first
    // placed (see Start()) and explodes wherever it ends up.
    [Server]
    public void ThrowBounce(List<Vector2Int> path, List<bool> wrapped, float hopDuration, float arcHeight)
    {
        StartCoroutine(ThrowBounceRoutine(path, wrapped, hopDuration, arcHeight));
    }
    IEnumerator ThrowBounceRoutine(List<Vector2Int> path, List<bool> wrapped, float hopDuration, float arcHeight)
    {
        // The fuse (Invoke'd back in Start()) keeps running in real
        // background time regardless of how long this bounce sequence
        // takes - pause it for the duration so it can't go off mid-air,
        // then resume with whatever time was actually left once it lands.
        CancelInvoke(nameof(SpawnExplosion));
        float fuseRemaining = Mathf.Max(0f, BombTime - (Time.time - spawnTime));

        for (int i = 0; i < path.Count; i++)
        {
            Vector3 targetWorld = GridManager.Instance.GridToWorld(path[i]);
            bool isFinalLanding = i == path.Count - 1;

            if (wrapped[i])
            {
                // Crossed the map edge to get here - snapping straight to
                // the opposite side reads as an intentional wrap (like
                // Pac-Man); animating a normal-speed arc across the whole
                // map's width in the same short duration just looks like a
                // glitchy teleport instead.
                transform.position = targetWorld;
                continue;
            }
            if (!isFinalLanding)
            {
                // Blocked cell - bounce off partway there instead of
                // visually flying into/through it.
                targetWorld = Vector3.Lerp(transform.position, targetWorld, 0.5f);
            }
            yield return ArcHop(targetWorld, hopDuration, arcHeight);
        }

        Vector2Int landing = path[path.Count - 1];
        GridManager.Instance.Unregister(gridCell.Coord, gridCell);
        gridCell.UpdateCoord(landing);
        GridManager.Instance.Register(landing, gridCell);

        // A fizzled bomb stays fizzled through a throw - don't re-arm a fuse
        // that was deliberately put out.
        if (!hasExploded && !isFizzled) Invoke(nameof(SpawnExplosion), fuseRemaining);
    }
    IEnumerator ArcHop(Vector3 destination, float duration, float arcHeight)
    {
        Vector3 start = transform.position;
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = elapsed / duration;
            Vector3 flat = Vector3.Lerp(start, destination, t);
            float arc = arcHeight * Mathf.Sin(t * Mathf.PI); // 0 at release/landing, peaks at the midpoint
            transform.position = new Vector3(flat.x, flat.y + arc, flat.z);
            yield return null;
        }
        transform.position = destination; // guarantee an exact landing despite frame-time drift
    }

    // Miko's Blaze: set right before this bomb is spawned (see
    // CharacterBase.CmdSpawnBomb) so every blast tile it produces also
    // spawns a lingering hazard - see SpawnExplosionSegment.
    bool leavesLingeringFire;
    float lingerDuration;
    float lingerTickInterval;
    [SerializeField] GameObject LingeringFirePrefab;
    // How long the normal ExplosionSegment's own blast visual/hit-window
    // plays before the fire should appear - kept in sync by hand with
    // ExplosionSegment's own `lifeTime` field (0.5s by default) since that
    // field is private to that script. The fire is deliberately delayed by
    // this long so it reads as "left behind after the blast", not
    // overlapping with the explosion itself.
    [SerializeField] float explosionVisualDuration = 0.5f;
    public void SetLeavesLingeringFire(float lingerDuration, float tickInterval)
    {
        leavesLingeringFire = true;
        this.lingerDuration = lingerDuration;
        this.lingerTickInterval = tickInterval;
    }

    bool hasExploded = false;

    // A fizzled bomb's own fuse was put out (future skill's job, not this
    // class's) - it never self-detonates from Start()'s Invoke, but it's
    // still physically a bomb sitting there: SideExoplosion's CellType.Bomb
    // case calls SpawnExplosion() directly on whatever it hits, bypassing
    // the Invoke/timer entirely, so a fizzled bomb still goes off if caught
    // in another explosion's blast.
    bool isFizzled;
    public bool IsFizzled => isFizzled;

    // Cancels this bomb's own fuse. Safe to call more than once, or after it
    // already exploded (no-ops either way) - a future skill doesn't need to
    // track whether this particular bomb is still fizzle-able itself.
    [Server]
    public void Fizzle()
    {
        if (hasExploded || isFizzled) return;
        isFizzled = true;
        CancelInvoke(nameof(SpawnExplosion));
    }

    // Removes this bomb without detonating it - e.g. Kronii's Time Rewind
    // clearing the 3x3 area she lands in, so an armed bomb there doesn't
    // just trade "can't land here, it's occupied" for "landed here, about
    // to explode". Same bomb-count refund SpawnExplosion gives, just skips
    // every explosion-segment/chain-reaction/DropItem side effect those go
    // through - this should only ever make the area safer, never act like
    // a second detonation.
    [Server]
    public void Defuse()
    {
        if (hasExploded) return;
        hasExploded = true;

        NetworkServer.Destroy(gameObject);
        if (Owned != null && countsTowardBombLimit)
        {
            Owned.RefundBomb();
        }
    }

    // Noel's hammer swing: detonates this bomb (including an SSRB, which is
    // just a BombBase subclass) confined to its own cell only - no 4-way
    // SideExoplosion walk, no chain reaction into neighboring bombs. Mirrors
    // SpawnExplosion()'s own bookkeeping (bush-underneath, destroy, bomb
    // refund) minus the cross-shaped blast.
    [Server]
    public void DetonateSelfOnly()
    {
        if (hasExploded) return;
        hasExploded = true;

        Vector2Int origin = gridCell.Coord;
        SpawnExplosionSegment(origin);
        if (bushUnderneath != null) bushUnderneath.Break();

        NetworkServer.Destroy(gameObject);
        if (Owned != null && countsTowardBombLimit)
        {
            Owned.RefundBomb();
        }
    }

    [ServerCallback]
    public virtual void SpawnExplosion()
    {
        // Guards against chain-reaction re-entrancy: two bombs close enough
        // to catch each other in both directions would otherwise call back
        // into an explosion that's still mid-execution.
        if (hasExploded) return;
        hasExploded = true;

        // gridCell.Coord (not WorldToGrid(transform.position)) - if this
        // bomb is mid-slide (pushed, or an SSRB still chasing) when its
        // fuse runs out, the visual transform can still be sitting between
        // cells, but the logical cell was already updated the instant the
        // move was decided. Exploding from the visual position would have
        // rounded back to wherever it started.
        Vector2Int origin = gridCell.Coord;
        SpawnExplosionSegment(origin);
        // A Bush this bomb was placed on top of (see bushUnderneath) never
        // shows up in a GridManager lookup at this coord - placing the bomb
        // already overwrote its registration. Burn it directly instead.
        if (bushUnderneath != null) bushUnderneath.Break();

        // Side Explosion
        SideExoplosion(origin, Vector2Int.up);
        SideExoplosion(origin, Vector2Int.down);
        SideExoplosion(origin, Vector2Int.left);
        SideExoplosion(origin, Vector2Int.right);

        NetworkServer.Destroy(gameObject);

        // Frees up the slot this bomb was using - NOT a capacity increase
        // (that's AddBombCount, only from picking up a BombCount item).
        if (Owned != null && countsTowardBombLimit)
        {
            Owned.RefundBomb();
        }
    }
    // Dry-run version of SpawnExplosion's walk, for anything that needs to
    // know "which cells would this hit" without actually detonating - Rui's
    // Hawk Eye uses this to preview blast range. Mirrors SideExoplosion's
    // exact stopping rules (walls block entirely and aren't included;
    // destructibles/bombs ARE included since they'd be hit, but nothing
    // past them is) without side effects.
    // gridCell only exists on whichever peer actually ran OnStartServer (the
    // server/host) - AddComponent calls made there don't replicate to remote
    // clients. A remote client reading this (Rui's Hawk Eye runs entirely on
    // the caster's own client) falls back to the bomb's own networked
    // transform position instead.
    public Vector2Int OriginCoord => gridCell != null ? gridCell.Coord : GridManager.Instance.WorldToGrid(transform.position);
    public List<Vector2Int> GetBlastCells()
    {
        Vector2Int origin = OriginCoord;
        List<Vector2Int> cells = new List<Vector2Int> { origin };
        cells.AddRange(GetBlastCellsInDirection(origin, Vector2Int.up));
        cells.AddRange(GetBlastCellsInDirection(origin, Vector2Int.down));
        cells.AddRange(GetBlastCellsInDirection(origin, Vector2Int.left));
        cells.AddRange(GetBlastCellsInDirection(origin, Vector2Int.right));
        return cells;
    }
    List<Vector2Int> GetBlastCellsInDirection(Vector2Int origin, Vector2Int direction)
    {
        List<Vector2Int> cells = new List<Vector2Int>();
        for (int i = 1; i <= BombPower; i++)
        {
            Vector2Int coord = origin + direction * i;
            if (GridManager.Instance.TryGetCell(coord, out GridCell cell))
            {
                if (cell.type == CellType.Wall) break;
                cells.Add(coord);
                if (cell.type == CellType.Destructible || cell.type == CellType.Pushable || cell.type == CellType.Bomb) break;
            }
            else
            {
                cells.Add(coord);
            }
        }
        return cells;
    }
    // Walk the grid step by step in one direction, stopping at walls, and
    // breaking (then stopping past) the first Destructible or Pushable
    // block found - both break, the only difference is Destructible also
    // rolls an item drop (see DestructibleBlock.Break).
    private void SideExoplosion(Vector2Int origin, Vector2Int direction)
    {
        for (int i = 1; i <= BombPower; i++)
        {
            Vector2Int coord = origin + direction * i;

            if (GridManager.Instance.TryGetCell(coord, out GridCell cell))
            {
                if (cell.type == CellType.Wall) return;

                if (cell.type == CellType.Pushable)
                {
                    // Breaks the same way a Destructible block does instead
                    // of just stopping the blast - in every mode, not just
                    // Sandbox (see PushableBlock.Break's own comment, which
                    // this supersedes).
                    cell.GetComponent<PushableBlock>().Break();
                    return;
                }

                if (cell.type == CellType.Destructible)
                {
                    // No explosion segment here - the block vanishing is
                    // feedback enough, and this cell (plus any item it drops)
                    // is immediately safe to walk into instead of making
                    // players wait out a hit window for a tile with nothing
                    // left to explode.
                    cell.GetComponent<DestructibleBlock>().Break(Owned);
                    return;
                }

                if (cell.type == CellType.Bomb)
                {
                    // Chain reaction: detonate it now instead of waiting for its own timer.
                    cell.GetComponent<BombBase>().SpawnExplosion();
                    return;
                }

                if (cell.type == CellType.Bush)
                {
                    // Unlike Destructible, doesn't stop the blast here -
                    // grass burns but doesn't block it. Falls through to
                    // SpawnExplosionSegment below and the loop keeps going.
                    cell.GetComponent<BushBlock>().Break();
                }
            }

            SpawnExplosionSegment(coord);
        }
    }
    protected void SpawnExplosionSegment(Vector2Int coord)
    {
        GameObject explosion = Instantiate(ExplosionPrefab, GridManager.Instance.GridToWorld(coord), Quaternion.identity);
        ExplosionSegment segment = explosion.GetComponent<ExplosionSegment>();
        if (blastImmuneCharacter != null) segment.SetImmuneCharacter(blastImmuneCharacter);
        // Same-team friendly fire immunity, for every bomb, not just Bae's -
        // in FFA every character already has a unique TeamID (see
        // ExplosionSegment's own comment), so this only ever does anything
        // in an actual team mode.
        if (Owned != null) segment.SetOwnerTeam(Owned);
        NetworkServer.Spawn(explosion);

        if (leavesLingeringFire && LingeringFirePrefab != null)
        {
            // Instantiate(prefab, position, rotation) always forces the
            // spawned root object to exactly `position`, ignoring whatever
            // Transform the prefab asset itself was authored with - so the
            // visible height offset has to be added here, not on the
            // prefab, or it silently does nothing (GridToWorld always
            // returns y=0).
            Vector3 firePos = GridManager.Instance.GridToWorld(coord);
            firePos.y += 0.4f;
            GameObject fire = Instantiate(LingeringFirePrefab, firePos, Quaternion.identity);
            fire.GetComponent<LingeringFire>().Configure(lingerDuration, lingerTickInterval, explosionVisualDuration);
            NetworkServer.Spawn(fire);
        }
    }
    // [ServerCallback]
    // void OnTriggerEnter(Collider other) 
    // {
    //     if (other.transform.root == Target)
    //     {
    //         Health health = other.transform.root.GetComponent<Health>();
    //         if (health is CharacterBase )
    //         {
    //             CharacterBase character = health as CharacterBase;
    //             bool isdead = character.HealthDamage(AttackDamage);
    //             if (isdead)
    //             {
    //                 TriggerCharacterBaseDead(character);
    //             }
    //         }
    //         // Destory Ball
    //         NetworkServer.Destroy(gameObject);
    //     }
    // }
    // protected virtual void TriggerCharacterBaseDead(CharacterBase characterBase)
    // {
    //     characterBase.AddKDA("death");
    // }
}

}