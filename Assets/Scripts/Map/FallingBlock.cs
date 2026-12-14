using System.Collections;
using Mirror;
using UnityEngine;
using HR.Network;
using HR.Object.Player;
using HR.Object.Minions;

namespace HR.Map{
// Sudden Death's falling block - spawned by Network_Manager's sudden-death
// routine once the match timer runs out, one per cell as the ring sweep
// reaches it. Drops from above down to floor level, instantly eliminating
// (CharacterBase.EliminateInstantly - bypasses lives entirely) anyone
// standing in the cell the moment it lands, then permanently seals the
// cell as a Wall. A NetworkTransform on the same prefab is what actually
// replicates the falling motion to every client - this script only ever
// writes transform.position on the server, same as BombBase's
// SlideVisual/ArcHop already do for their own server-driven movement.
[RequireComponent(typeof(Collider))]
public class FallingBlock : NetworkBehaviour
{
    [SerializeField] float fallDuration = 0.4f;
    [SerializeField] float fallHeight = 8f;
    // Network_Manager instantiates this at floor level (y=0, matching
    // GridManager.GridToWorld) same as every other grid-placed object -
    // this just lifts the actual landing height to match the cube's own
    // half-height so its bottom rests on the floor instead of clipping
    // half into it, same convention as MapLoader.BlockPosition.
    [SerializeField] float visualHeightOffset = 0.5f;

    Vector2Int coord;
    GridCell gridCell;
    Collider col;
    // The ground-level landing position isn't necessarily where this was
    // Instantiate()'d (see Network_Manager - it's spawned already at
    // fallHeight so clients see the whole drop), so it's captured once up
    // front rather than re-derived from "wherever transform.position
    // happens to be" after the fact.
    Vector3 landPosition;

    public override void OnStartServer()
    {
        Vector3 floorPosition = transform.position; // as Instantiate placed it - floor level
        coord = GridManager.Instance.WorldToGrid(floorPosition);
        landPosition = floorPosition + Vector3.up * visualHeightOffset;

        // Registered as a Wall immediately (not after landing) - this cell
        // is sealed the instant it's committed to falling, so nothing can
        // place a bomb into/walk through where it's about to land during
        // the brief fall animation.
        gridCell = gameObject.AddComponent<GridCell>();
        gridCell.type = CellType.Wall;

        // Trigger while falling - a solid collider dropping through 3D
        // space would otherwise physically shove any player/Rigidbody it
        // passes on the way down, well before it's actually landed. Made
        // solid again only once it settles (see FallRoutine), so it then
        // behaves exactly like a normal wall.
        col = GetComponent<Collider>();
        if (col != null) col.isTrigger = true;

        StartCoroutine(FallRoutine());
    }

    IEnumerator FallRoutine()
    {
        Vector3 start = landPosition + Vector3.up * fallHeight;
        transform.position = start;
        float elapsed = 0f;
        while (elapsed < fallDuration)
        {
            // Checked every frame the whole way down (not just once on
            // landing, and never via the Collider - that's only a trigger
            // during the fall anyway) - whoever's standing in this cell is
            // doomed the instant the sweep reaches it, not just if they're
            // unlucky enough to still be here on the exact landing frame.
            KillAnyoneHere();
            elapsed += Time.deltaTime;
            transform.position = Vector3.Lerp(start, landPosition, elapsed / fallDuration);
            yield return null;
        }
        transform.position = landPosition; // guarantee an exact landing despite frame-time drift
        if (col != null) col.isTrigger = false;

        KillAnyoneHere();
    }

    [Server]
    void KillAnyoneHere()
    {
        Network_Manager manager = Network_Manager.singleton as Network_Manager;
        if (manager == null) return;

        foreach (CharacterBase character in manager.Player_List)
        {
            if (character == null || character.isDead) continue;
            if (GridManager.Instance.WorldToGrid(character.transform.position) == coord)
            {
                character.EliminateInstantly();
            }
        }

        // Sandbox's placed standing-character targets (e.g. "Dummy
        // (Person)") are deliberately kept OUT of Player_List - see
        // Network_Manager.SandboxTargetCharacters' own comment. Moot in
        // practice today (Sandbox forces TimeLimit = -1, so Sudden Death
        // never actually triggers there), but kept consistent with every
        // other damage source this session already extended to check it.
        foreach (CharacterBase character in manager.SandboxTargetCharacters)
        {
            if (character == null || character.isDead) continue;
            if (GridManager.Instance.WorldToGrid(character.transform.position) == coord)
            {
                character.EliminateInstantly();
            }
        }

        // Minions (and the debug sandbox's Dummy) had no Sudden Death
        // interaction at all before this - same instant-out treatment as a
        // player, just via HealthDamage instead of EliminateInstantly
        // (Minion has no lives-vs-permanent-death split, so a large flat
        // amount is the simplest way to guarantee a kill in one hit).
        foreach (Minion minion in manager.Minion_List)
        {
            if (minion == null || minion.isDead) continue;
            if (GridManager.Instance.WorldToGrid(minion.transform.position) == coord)
            {
                minion.HealthDamage(9999);
            }
        }
    }
}
}
