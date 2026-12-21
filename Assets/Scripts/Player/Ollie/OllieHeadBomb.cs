using UnityEngine;
using Mirror;
using HR.Map;

namespace HR.Object.Skill{
// Ollie's Head Bomb: spawned with client authority handed to Ollie's own
// connection (see CharacterBase.BeginHeadBomb), so the same input that
// drives her own CharacterBase.FixedUpdate (redirected here while she's
// locked - see CharacterBase.IsHeadBombActive) keeps steering this instead,
// exactly like Chihaya's Brake Failure charge steers her own character:
// forced-forward, never stops on its own, only ends on hitting an actual
// obstacle - NOT a character (unlike Chihaya's charge, which also stops on
// a player - see CheckStop). Once stopped, this becomes a normal bomb
// sitting in that cell - it just didn't start counting down until now
// (Start() below skips BombBase's usual immediate Invoke, CmdStopAndArm
// arms it instead) - everything after that (fuse, cross-blast, chain
// reaction, block destruction) is 100% inherited, unmodified BombBase.
public class OllieHeadBomb : BombBase
{
    [SerializeField] float moveSpeed = 5f;

    Vector2 moveVector;
    Vector2Int facingDir;
    // Movement here is entirely client-authoritative (same split as every
    // other player-driven object in this game) - StopAndArm's own
    // Rd.velocity = Vector3.zero only ever runs in its [Server] context, so
    // it only zeroes the SERVER's own physics copy. Without this hook the
    // OWNING client (the one actually driving the Rigidbody everyone else
    // sees via NetworkTransform) never got told to stop - it just kept
    // coasting at whatever velocity ClientDrive last set, on both the
    // obstacle-hit and the manual skill-key-stop paths alike, even though
    // hasStopped itself (and the fuse/grid registration behind it) was
    // already correctly set server-side.
    [SyncVar(hook = nameof(OnHasStoppedChanged))] bool hasStopped;
    // Read by CharacterBase (IsPilotingHeadBomb) to tell "still flying, her
    // input is redirected here" apart from "stopped and arming, she already
    // has her own movement back but the head itself hasn't exploded yet".
    public bool HasStopped => hasStopped;
    void OnHasStoppedChanged(bool oldValue, bool newValue)
    {
        if (newValue && Rd != null) Rd.velocity = Vector3.zero;
    }

    // The nested copy of the shared placeholder model's root transform (see
    // the prefab) - same model every character uses. Only the head/face
    // meshes should ever render here - unlike Ollie's own standing body
    // (where isHeadHidden toggles at runtime, see CharacterBase), THIS
    // object's body-part renderers never need to turn back on for as long
    // as it exists, so they're just left permanently disabled on the prefab
    // itself (uncheck Enabled on each one in the Inspector) instead of
    // toggled by code here. headRenderers below is only used to compute
    // where to pivot the rolling animation (see Update) - it doesn't drive
    // visibility. Rotated in Update to look like it's actually rolling.
    [SerializeField] Transform headModelRoot;
    [SerializeField] float rollRadius = 0.3f;
    [Tooltip("Every Renderer under headModelRoot that's part of the head/face (the head mesh AND the separate expression/face mesh are apparently two different renderers, not one) - used only to compute the rolling animation's pivot (see Update). Visibility itself isn't driven from here - disable every non-head/face Renderer's own Enabled checkbox directly on this prefab instead.")]
    [SerializeField] Renderer[] headRenderers;
    Vector3 lastPosition;

    void Awake()
    {
        lastPosition = transform.position;
    }

    // Visual-only sanity check for headRenderers - draws a wire sphere at
    // exactly the same point Update rotates around, so whether it's
    // actually sitting on the head can be checked right in the Scene view
    // (works in Edit mode too, including inside Prefab Mode, since
    // Renderer.bounds doesn't need Play mode) instead of having to guess
    // from how the roll looks in Play mode.
    void OnDrawGizmosSelected()
    {
        if (headModelRoot == null) return;
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(GetHeadVisualCenter(), 0.1f);
    }

    // Purely cosmetic, driven off transform.position itself (synced to
    // every peer via this object's own NetworkTransform already) rather
    // than Rd.velocity (only ever meaningfully set on the owning client,
    // the one actually driving the physics) - this way every peer sees the
    // same rolling motion, not just the owner. Classic "ball rolling on a
    // plane" axis - perpendicular to both world up and the direction just
    // traveled - with the spin rate derived from distance covered over
    // rollRadius so faster movement visibly spins faster.
    void Update()
    {
        if (headModelRoot == null) return;
        Vector3 delta = transform.position - lastPosition;
        lastPosition = transform.position;
        if (delta.sqrMagnitude < 0.0000001f) return;
        Vector3 axis = Vector3.Cross(Vector3.up, delta.normalized);
        if (axis.sqrMagnitude < 0.0001f) return;
        float angleDegrees = (delta.magnitude / rollRadius) * Mathf.Rad2Deg;
        // Pivot around the head/face meshes' own current combined
        // world-space bounds center (recomputed every frame, cheap for just
        // 2 renderers) instead of a hand-tuned fixed height above Root - a
        // fixed guess only ever matched one specific pose/scale and was
        // tuned for a since-abandoned "whole body as the head" visual; this
        // spins correctly in place regardless of pose now that only the
        // actual head meshes are what's rotating.
        headModelRoot.RotateAround(GetHeadVisualCenter(), axis, angleDegrees);
    }

    Vector3 GetHeadVisualCenter()
    {
        if (headRenderers == null || headRenderers.Length == 0) return headModelRoot.position;

        Bounds? bounds = null;
        foreach (Renderer renderer in headRenderers)
        {
            if (renderer == null) continue;
            if (bounds == null) bounds = renderer.bounds;
            else { Bounds b = bounds.Value; b.Encapsulate(renderer.bounds); bounds = b; }
        }
        return bounds?.center ?? headModelRoot.position;
    }

    // Set right after Instantiate, before NetworkServer.Spawn - same timing
    // as the inherited SetOwner/SetPower/SetFuseTime (see
    // CharacterBase.BeginHeadBomb). facingDir itself is a plain field (only
    // ever meaningful on the owning client from here on, same as moveVector),
    // so it isn't visible to other peers - initialFacingDir is a SyncVar
    // purely so every peer's own copy of headModelRoot can be turned to face
    // the direction it's about to launch in before Update's own delta-based
    // roll has any actual movement to work with, instead of sitting in
    // whatever default orientation the shared model happens to rest in.
    [SyncVar(hook = nameof(OnInitialFacingDirChanged))] Vector2Int initialFacingDir;
    void OnInitialFacingDirChanged(Vector2Int oldValue, Vector2Int newValue)
    {
        if (headModelRoot != null) headModelRoot.rotation = Quaternion.LookRotation(new Vector3(newValue.x, 0, newValue.y));
    }
    public void Configure(Vector2Int initialFacing)
    {
        facingDir = initialFacing;
        moveVector = new Vector2(initialFacing.x, initialFacing.y);
        initialFacingDir = initialFacing;
    }

    public override void OnStartServer()
    {
        GetComponent<Collider>().isTrigger = true;
        suppressOccupantTracking = true;
        // Deliberately skips BombBase's own immediate GridCell registration
        // (AddComponent<GridCell>() at the spawn cell) - this doesn't
        // occupy a fixed cell the way a normal placed bomb does until it's
        // actually done flying (see CmdStopAndArm below); while airborne,
        // nothing should treat wherever it started as "a bomb sitting right
        // here" - SideExoplosion's CellType.Bomb chain-reaction case would
        // otherwise detonate it there using that stale cell as the blast
        // origin, instead of wherever it actually ends up.
    }

    // Deliberately doesn't call base.Start() - a normal bomb starts
    // counting its fuse down the instant it's placed, but this one only
    // starts once it's actually done flying (see CmdStopAndArm).
    protected override void Start()
    {
    }

    // Called every FixedUpdate tick by the owning CharacterBase while this
    // is its activeHeadBomb (see CharacterBase.FixedUpdate) - same
    // client-authoritative split as every other player-driven movement in
    // this game: movement is decided locally by the owning client, then
    // replicated out via this object's own (client-authoritative)
    // NetworkTransform. No-ops once stopped - hasStopped is a SyncVar so
    // this client-side guard reflects the server's own CmdStopAndArm call
    // almost immediately, same brief one-tick race already accepted by
    // Chihaya's CheckRunawayCharge/CmdEndRunawayCharge.
    public void ClientDrive(Vector2 moveVector, Vector2Int facingDir)
    {
        if (!isOwned || hasStopped) return;
        this.moveVector = moveVector;
        this.facingDir = facingDir;
        Rd.velocity = new Vector3(moveVector.x, 0, moveVector.y) * moveSpeed;
        CheckStop();
    }

    // Same lookahead idiom as CharacterBase.CheckRunawayCharge, just
    // IsOccupied alone, no IsPlayerAt - an actual obstacle (wall/
    // destructible/pushable/another bomb) stops this, a character doesn't,
    // per spec.
    void CheckStop()
    {
        Vector2Int next = GridManager.Instance.WorldToGrid(transform.position) + facingDir;
        if (GridManager.Instance.IsOccupied(next))
        {
            CmdStopAndArm();
        }
    }

    // Public (not just CheckStop's own internal call) - also called directly
    // by the owning CharacterBase when the player taps the skill key again
    // mid-flight to stop it early instead of waiting for an obstacle (see
    // CharacterBase.OnSkillStarted). Same authority this client already has
    // over this object (NetworkServer.Spawn(obj, connectionToClient) in
    // BeginHeadBomb) lets it call a [Command] on it directly, same as any
    // other Command call site.
    [Command]
    public void CmdStopAndArm()
    {
        StopAndArm();
    }
    // The actual stop/arm logic, split out of the [Command] above so it can
    // also be called directly from pure server-side code - specifically
    // CharacterBase.OnHealthDepleted, forcing this to stop wherever it
    // currently is if Ollie dies/respawns while it's still mid-flight.
    // Without that, nothing would ever call ClientDrive/CheckStop on this
    // again once her own FixedUpdate stops running (isDead/
    // isWaitingToRespawn both early-return there), so it would fly in a
    // straight line forever, AND she'd respawn permanently stuck
    // isSkillLocked - ReleaseHeadBombLock below never otherwise runs. Calling
    // a [Command] method directly from server-only code (no local
    // NetworkClient) would just log a warning and do nothing, hence the
    // split instead of calling CmdStopAndArm() itself here.
    [Server]
    public void StopAndArm()
    {
        if (hasStopped) return;
        hasStopped = true;
        Rd.velocity = Vector3.zero;
        suppressOccupantTracking = false;
        gridCell = gameObject.AddComponent<GridCell>();
        gridCell.type = CellType.Bomb;
        Invoke(nameof(SpawnExplosion), BombTime);
        // Her position is settled now - give Ollie her own movement back
        // right away instead of making her wait out the fuse too.
        // activeHeadBomb stays set until it actually explodes (EndHeadBomb),
        // so the skill key still reads as "stop it" rather than offering to
        // launch a second head in the meantime.
        if (Owned != null) Owned.ReleaseHeadBombLock();
    }

    // Called by CharacterBase.AbortHeadBomb if Ollie dies/respawns while this
    // is still mid-flight (never actually stopped/armed) - just gone, no
    // explosion, no damage to anything, same as her own death doesn't leave
    // a normal held bomb detonating on her behalf either.
    [Server]
    public void DestroyWithoutExploding()
    {
        NetworkServer.Destroy(gameObject);
    }

    // Hands control back to Ollie the instant this actually goes off -
    // every other kind of ending (getting caught in another bomb's chain
    // reaction, Fizzle/Defuse from a future skill) would otherwise leave
    // her permanently locked with no bomb left to ever call this.
    public override void SpawnExplosion()
    {
        base.SpawnExplosion();
        if (Owned != null) Owned.EndHeadBomb();
    }
}
}
