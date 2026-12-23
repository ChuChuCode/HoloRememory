using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Mirror;
using HR.Object.Player;

namespace HR.Map{
// A crate-like block a character slides into an adjacent free cell by
// walking into it and holding the direction - CharacterBase.CheckPushableBlock
// (client-side charge timer, just pacing) -> CmdTryPushBlock -> here
// (server-authoritative). Blocks movement/bomb placement/blast exactly like
// a Wall (see CellType.Pushable's own comment) until actually pushed.
[RequireComponent(typeof(GridCell))]
public class PushableBlock : NetworkBehaviour
{
    // How long a character must hold a direction into this block before it
    // actually starts moving - read by CharacterBase's own client-side
    // charge timer too, so both sides agree on the same number.
    [SerializeField] float pushHoldDuration = 0.5f;
    public float PushHoldDuration => pushHoldDuration;
    // How long the block itself takes to slide into the next cell once a
    // push actually starts.
    [SerializeField] float pushMoveDuration = 0.5f;

    GridCell gridCell;
    Collider blockCollider;
    bool isMoving;
    // A Bush this block ends up sitting on top of (spawned directly onto
    // one, or pushed there later) never shows up in a GridManager lookup
    // at that coord any more - this block's own GridCell.OnEnable/Register
    // already overwrote the Bush's entry there, same issue BombBase's own
    // bushUnderneath works around. Captured in Awake() (every component's
    // Awake on a GameObject runs before any of their OnEnable, so this
    // still sees the Bush before GridCell's own OnEnable clobbers it) and
    // refreshed on every successful push (see PushRoutine), so Break()
    // below can still burn it along with this block instead of orphaning
    // it from GridManager forever (unexplodable, since nothing is
    // registered at that coord any more once this block is gone).
    BushBlock bushUnderneath;

    // Same "stand on it without being blocked until everyone's off, then
    // it locks solid" mechanic as BombBase's own playersOnBomb/bombCollider
    // (see its OnStartServer/OnTriggerEnter/OnTriggerExit) - reused here so
    // Lamy's Yukimin Summon can land directly on top of a character
    // standing in its target cell (see ArmInitialOverlap) instead of just
    // skipping that cell. Does nothing for an ordinary crate, which never
    // has its collider switched to a trigger in the first place, so
    // OnTriggerEnter/Exit simply never fire for it.
    readonly HashSet<NetworkIdentity> playersOnBlock = new();

    void Awake()
    {
        gridCell = GetComponent<GridCell>();
        blockCollider = GetComponent<Collider>();
        RefreshBushUnderneath();
    }

    void RefreshBushUnderneath()
    {
        Vector2Int coord = GridManager.Instance.WorldToGrid(transform.position);
        bushUnderneath = GridManager.Instance.TryGetCell(coord, out GridCell existingCell) && existingCell.type == CellType.Bush
            ? existingCell.GetComponent<BushBlock>()
            : null;
    }

    // Called right after spawning this block on a cell a character already
    // happens to be standing in (LamySkill.SpawnYukimin) - lets that
    // character (and anyone else briefly overlapping) walk back out freely;
    // the moment the last one steps off, the collider locks solid like any
    // other pushable block, including against them trying to walk back in.
    [Server]
    public void ArmInitialOverlap()
    {
        blockCollider.isTrigger = true;
    }

    [ServerCallback]
    void OnTriggerEnter(Collider other)
    {
        // CharacterBase specifically, not just any NetworkIdentity - a Bush
        // or SmokeField tile overlapping this block is also a
        // NetworkBehaviour (has a NetworkIdentity) and, as of this session,
        // also carries its own Rigidbody for trigger detection, so it would
        // otherwise get mistaken for "a player standing on me" too.
        CharacterBase character = other.GetComponentInParent<CharacterBase>();
        if (character == null) return;

        playersOnBlock.Add(character.netIdentity);
    }

    [ServerCallback]
    void OnTriggerExit(Collider other)
    {
        CharacterBase character = other.GetComponentInParent<CharacterBase>();
        if (character == null) return;

        playersOnBlock.Remove(character.netIdentity);

        if (playersOnBlock.Count == 0)
        {
            blockCollider.isTrigger = false;
        }
    }

    // Re-validates everything itself (CmdTryPushBlock already checked once,
    // client-side charge timers are only ever pacing) - adjacency isn't
    // re-checked here since the caller already confirmed this block is the
    // one sitting at pusher's facing cell; occupancy of the destination is
    // the one thing that can still have changed since.
    // Called by BombBase.SideExoplosion - a Pushable crate still blocks a
    // blast from reaching further (same as a Wall), but breaks instead of
    // just stopping it there (CellType.Pushable's own comment is stale on
    // this point now).
    [Server]
    public void Break()
    {
        // A stacked Yukimin (see LamySkill.SpawnYukimin/BlockStackHolder)
        // rides this block instead of going down with it - hand off before
        // destroying so it drops to floor level and becomes a normal,
        // independent pushable block in this one's place.
        BlockStackHolder stack = GetComponent<BlockStackHolder>();
        if (stack != null && stack.Passenger != null)
        {
            stack.Passenger.PromoteToGround(gridCell.Coord);
        }
        if (bushUnderneath != null) bushUnderneath.Break();
        NetworkServer.Destroy(gameObject);
    }

    [Server]
    public bool TryPush(Vector2Int direction, CharacterBase pusher)
    {
        if (isMoving) return false;

        Vector2Int destination = gridCell.Coord + direction;
        // IsOccupied alone doesn't account for a player standing there
        // (characters aren't registered as cells) - same combined check
        // Watame's Bomb Push uses for the same reason.
        if (GridManager.Instance.IsOccupied(destination) || GridManager.Instance.IsPlayerAt(destination)) return false;

        isMoving = true;
        // Locks the pusher in place for the whole slide - see PushRoutine's
        // own comment on why the logical cell only switches once the slide
        // is fully done, not immediately like a pushed bomb (BombBase.MoveToCell).
        pusher.SetSkillLock(true);
        StartCoroutine(PushRoutine(destination, pusher));
        return true;
    }

    IEnumerator PushRoutine(Vector2Int destination, CharacterBase pusher)
    {
        Vector2Int origin = gridCell.Coord;
        Vector3 start = transform.position;
        // GridToWorld always returns y=0 (floor level) - this block's own
        // pivot sits above that (MapLoader.BlockPosition offsets it by half
        // its rendered height so it rests on the floor instead of
        // clipping into it), so only X/Z should come from the grid; reusing
        // start.y keeps the slide level instead of visibly dropping to the
        // floor partway through (same pattern as GridManager's own
        // GetRandomSpawnPosition/GetRandomUnusedSpawnPosition).
        Vector3 snapped = GridManager.Instance.GridToWorld(destination);
        Vector3 end = new Vector3(snapped.x, start.y, snapped.z);

        float elapsed = 0f;
        while (elapsed < pushMoveDuration)
        {
            elapsed += Time.deltaTime;
            transform.position = Vector3.Lerp(start, end, elapsed / pushMoveDuration);
            yield return null;
        }
        transform.position = end;

        // A dropped Item has no GridCell (never registered with GridManager,
        // so TryPush's occupancy check can't see it) and sits low enough
        // (DestructibleBlock.DropItem) to end up fully enclosed once the
        // crate lands on its cell - crush it on arrival instead of leaving
        // it alive-but-hidden inside the crate's mesh. Half-extents stay
        // just under half a cell so this can't also reach into a neighbour
        // cell's item.
        foreach (Collider hit in Physics.OverlapBox(end, new Vector3(0.45f, 0.5f, 0.45f)))
        {
            Item item = hit.GetComponentInParent<Item>();
            if (item != null) NetworkServer.Destroy(item.gameObject);
        }

        // Logical occupancy only switches now that the slide has visually
        // finished - unlike BombBase.MoveToCell (which registers the
        // destination immediately and only animates the visual afterward,
        // fine for a bomb nobody needs blocked from following), the pushing
        // character needs to stay fully blocked from the vacated origin
        // cell until the slide is actually done.
        GridManager.Instance.Unregister(origin, gridCell);
        // Before Register below overwrites whatever's there now - same
        // capture Awake() does, re-run here since a push can land this
        // block on a Bush (or off one) just as easily as spawning can.
        RefreshBushUnderneath();
        gridCell.UpdateCoord(destination);
        GridManager.Instance.Register(destination, gridCell);

        isMoving = false;
        pusher.SetSkillLock(false);
    }
}
}
