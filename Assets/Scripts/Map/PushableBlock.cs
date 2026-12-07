using System.Collections;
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
    bool isMoving;

    void Awake()
    {
        gridCell = GetComponent<GridCell>();
    }

    // Re-validates everything itself (CmdTryPushBlock already checked once,
    // client-side charge timers are only ever pacing) - adjacency isn't
    // re-checked here since the caller already confirmed this block is the
    // one sitting at pusher's facing cell; occupancy of the destination is
    // the one thing that can still have changed since.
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
        Vector3 end = GridManager.Instance.GridToWorld(destination);

        float elapsed = 0f;
        while (elapsed < pushMoveDuration)
        {
            elapsed += Time.deltaTime;
            transform.position = Vector3.Lerp(start, end, elapsed / pushMoveDuration);
            yield return null;
        }
        transform.position = end;

        // Logical occupancy only switches now that the slide has visually
        // finished - unlike BombBase.MoveToCell (which registers the
        // destination immediately and only animates the visual afterward,
        // fine for a bomb nobody needs blocked from following), the pushing
        // character needs to stay fully blocked from the vacated origin
        // cell until the slide is actually done.
        GridManager.Instance.Unregister(origin, gridCell);
        gridCell.UpdateCoord(destination);
        GridManager.Instance.Register(destination, gridCell);

        isMoving = false;
        pusher.SetSkillLock(false);
    }
}
}
