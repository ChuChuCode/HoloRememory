using Mirror;
using UnityEngine;
using HR.Network;
using HR.Object.Player;

namespace HR.Map{
[RequireComponent(typeof(GridCell))]
public class DestructibleBlock : NetworkBehaviour
{
    [SerializeField] GameObject[] itemPrefabs;
    [Range(0f, 1f)] [SerializeField] float dropChance = 0.3f;
    [Header("Debuff")]
    [SerializeField] GameObject[] debuffPrefabs;
    [Tooltip("Rolled separately from (and before) the normal item drop above - a debuff is a lot more annoying than a regular power-up is helpful, so it needs to be rarer.")]
    [Range(0f, 1f)] [SerializeField] float debuffDropChance = 0.05f;
    [Header("Mount")]
    [SerializeField] GameObject[] mountPrefabs;
    [Tooltip("Rolled separately from (and before) the normal item drop above - a mount absorbs a whole hit, so it needs to be much rarer than a regular power-up.")]
    [Range(0f, 1f)] [SerializeField] float mountDropChance = 0.05f;

    // Not [SerializeField] - set by MapLoader right after spawning a text
    // map's 'Y' cell (see MapLoader.BuildSymbol), not something to hand-tune
    // per-prefab. Skips the normal dropChance roll below so a level that
    // gates progress on LevelEventTrigger.PickedUpItem (the tutorial) can't
    // get stuck on bad luck - every other destructible on the map keeps the
    // normal random chance untouched.
    public bool guaranteedDrop = false;

    // SP no longer comes from destroying blocks - it passively regenerates
    // over time instead (see CharacterSkillBase.RegenRoutine). destroyedBy
    // is optional (null for a chain reaction with no clear single owner,
    // or any other call site that doesn't track it) and is only used to
    // credit a personal stat (SaveSystem.RecordBlockDestroyed) - nothing
    // else here depends on it.
    [Server]
    public void Break(CharacterBase destroyedBy = null)
    {
        Vector2Int coord = GridManager.Instance.WorldToGrid(transform.position);

        if (destroyedBy != null) destroyedBy.TargetRecordBlockDestroyed(destroyedBy.connectionToClient);

        if (mountPrefabs != null && mountPrefabs.Length > 0 && Random.value < mountDropChance)
        {
            DropItem(mountPrefabs[Random.Range(0, mountPrefabs.Length)], coord);
        }
        else if (debuffPrefabs != null && debuffPrefabs.Length > 0 && Random.value < debuffDropChance)
        {
            DropItem(debuffPrefabs[Random.Range(0, debuffPrefabs.Length)], coord);
        }
        else if (itemPrefabs != null && itemPrefabs.Length > 0 && (guaranteedDrop || Random.value < dropChance))
        {
            DropItem(itemPrefabs[Random.Range(0, itemPrefabs.Length)], coord);
        }

        // Solo Mode tutorial-trigger (see LevelEventTrigger.ReachedBlockPosition) -
        // recorded regardless of game mode/item drop, harmless when nothing reads it.
        // Prefers an authored ExitMarker ('E' in the text map) over the
        // block's own coordinate - a level's exit isn't always right where
        // the block itself stood (e.g. a newly-opened doorway elsewhere on
        // the map), so an ExitMarker lets the level say so explicitly; a map
        // with no 'E' symbol has none in the scene, so this falls back to
        // today's behavior unchanged.
        ExitMarker exitMarker = FindObjectOfType<ExitMarker>();
        Vector2Int exitCoord = exitMarker != null ? GridManager.Instance.WorldToGrid(exitMarker.transform.position) : coord;
        Network_Manager manager = Network_Manager.singleton as Network_Manager;
        if (manager != null) manager.LastDestroyedBlockCoord = exitCoord;

        // Visual "walk here" marker - Solo Mode only. TutorialWaypointMarker
        // builds its own visuals from primitives in Awake(), so there's no
        // prefab asset to wire up here, just a bare GameObject. Plain
        // Instantiate() (not NetworkServer.Spawn): Solo is always
        // host+client in the same process, so this purely cosmetic object
        // never needs to reach another client. Network_Manager destroys it
        // once the player actually reaches this coord (see IsEventTriggered).
        if (manager != null && manager.SoloModeActive)
        {
            // Replaces the "approach the block" marker ShowApproachWaypoint
            // left standing nearby - without this it'd linger forever, never
            // reached (nothing points at it once the block is gone).
            if (manager.LastDestroyedBlockMarker != null) Destroy(manager.LastDestroyedBlockMarker);
            Vector3 markerPosition = GridManager.Instance.GridToWorld(exitCoord);
            GameObject marker = new GameObject("TutorialWaypointMarker", typeof(TutorialWaypointMarker));
            marker.transform.position = markerPosition;
            manager.LastDestroyedBlockMarker = marker;
        }

        // guaranteedDrop also marks this as THE tutorial's own block - tell
        // Network_Manager so LevelEventTrigger.BlockDestroyed can fire.
        if (guaranteedDrop && manager != null) manager.TutorialBlockDestroyed = true;

        // Don't rely solely on NetworkServer.Destroy's scene-object handling
        // (SetActive(false), synced to clients as a separate message) -
        // disable collision/visuals here immediately, on the server's own
        // copy, so nothing can linger even for a moment.
        foreach (Collider col in GetComponentsInChildren<Collider>())
        {
            col.enabled = false;
        }
        foreach (Renderer rend in GetComponentsInChildren<Renderer>())
        {
            rend.enabled = false;
        }

        // A stacked Yukimin (see LamySkill.SpawnYukimin/BlockStackHolder)
        // rides this block instead of going down with it - hand off before
        // destroying so it drops to floor level and becomes a normal,
        // independent pushable block in this one's place.
        BlockStackHolder stack = GetComponent<BlockStackHolder>();
        if (stack != null && stack.Passenger != null)
        {
            stack.Passenger.PromoteToGround(coord);
        }

        NetworkServer.Destroy(gameObject);
    }

    void DropItem(GameObject prefab, Vector2Int coord)
    {
        // Destructible blocks can be scaled tall (obstacleLayers), so
        // transform.position may sit well above ground level - drop the
        // item at true floor height (matches where GridManager spawns
        // explosion segments), or its collider never overlaps a blast.
        // +0.25 so the placeholder sphere (0.25 radius) sits on top of
        // the floor instead of clipping half into it.
        Vector3 dropPosition = GridManager.Instance.GridToWorld(coord) + Vector3.up * 0.25f;

        GameObject item = Instantiate(prefab, dropPosition, Quaternion.identity);
        NetworkServer.Spawn(item);
    }
}
}
