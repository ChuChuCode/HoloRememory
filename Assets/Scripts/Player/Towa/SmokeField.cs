using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Mirror;
using HR.Network;
using HR.Object.Player;
using HR.Map;

namespace HR.Object.Skill{
// Towa's "Smoke Field": spawned at the caster's position (snapped onto the
// grid - see CharacterBase.BeginSmokeField) and covers a 3x3 area centered
// on it, built as 9 separate per-cell tiles (Awake below), each with its
// OWN trigger collider so a character's presence is tracked per tile
// instead of across the whole 3x3 at once. Deliberately NOT a GridCell
// occupant (unlike BushBlock, which is real terrain) - it must not block
// movement, bomb placement, or explosion propagation, purely an overlay
// that hides whoever's standing inside it. Visual height/placement follows
// Bush_Placeholder's own convention (a short cube straddling ground level,
// see tileVisualHeight below) - a taller box was tried first but its near
// row ended up occluding the rows behind it.
//
// Hiding whoever's inside is tracked as a whole-area occupancy refcount
// (occupancyCount below), not per-tile, since crossing from one tile
// straight into an adjacent one should never flicker someone visible in
// between.
//
// Each tile's own transparency (which material it wears) is judged
// per-VIEWER, not per-team, straight from positions every client already
// has (own position locally, caster's position via its own NetworkTransform
// - no extra sync needed):
//   - Towa herself (the caster), once she has physically entered the
//     field, sees all 9 tiles lit - she knows where she dropped it.
//   - A teammate (not Towa) only sees the one tile Towa currently
//     occupies, plus their own tile if they've also stepped in - enough to
//     find her, not full vision of the field.
//   - Anyone else (the enemy team) only ever sees the exact tile their own
//     character is standing in - never another enemy's tile, never Towa's.
//
// Unlike BushBlock, which only reveals its occupants when an explosion
// burns it away, this has a fixed lifetime: once fieldDuration elapses it
// reveals anyone still inside and destroys itself - nothing currently
// clears it early (an explosion passing through does NOT cut it short,
// unlike a real Bush).
[RequireComponent(typeof(BoxCollider))]
public class SmokeField : NetworkBehaviour
{
    [SerializeField] int areaSizeInCells = 3;
    [SerializeField] float tileVisualHeight = 1f;
    [SerializeField] Material defaultMaterial;
    [Tooltip("Swapped in for a tile that the current viewer (see the per-viewer rules in the file header) is allowed to see into right now.")]
    [SerializeField] Material occupiedMaterial;

    BoxCollider areaCollider;
    readonly List<Renderer> tileRenderers = new();
    readonly List<Vector3> tileWorldPositions = new();
    float cellSize;

    // Set once at spawn (Configure) - every client already receives the
    // caster's own position via its NetworkTransform, so reading
    // caster.transform.position here needs no extra networked state.
    [SyncVar] CharacterBase caster;

    readonly Dictionary<CharacterBase, int> occupancyCount = new();

    void Awake()
    {
        cellSize = GridManager.Instance.CellSize;

        // The 9 per-tile colliders below do the actual detection now - this
        // stays only to satisfy [RequireComponent] and as a leftover
        // reference to the overall area's bounds.
        areaCollider = GetComponent<BoxCollider>();
        areaCollider.enabled = false;

        int half = areaSizeInCells / 2;
        for (int dx = -half; dx <= half; dx++)
        {
            for (int dz = -half; dz <= half; dz++)
            {
                GameObject tile = GameObject.CreatePrimitive(PrimitiveType.Cube);
                tile.name = $"Tile_{dx}_{dz}";
                Transform tileTransform = tile.transform;
                tileTransform.SetParent(transform, false);
                // Bottom-anchored at ground level via the same shared
                // helper MapLoader/GridSpawnerEditor use - centering a short
                // box on y=0 instead buries half of it below the floor,
                // leaving only a paper-thin sliver visible above ground.
                Vector3 localPos = new Vector3(dx * cellSize, GridManager.GroundAnchoredPivotY(tileVisualHeight), dz * cellSize);
                tileTransform.localPosition = localPos;
                tileTransform.localScale = new Vector3(cellSize, tileVisualHeight, cellSize);

                Collider tileCollider = tile.GetComponent<Collider>();
                tileCollider.isTrigger = true;
                // Unity only generates trigger events for a pair of
                // colliders if at least one side has a Rigidbody - a static
                // prefab like a crate or Yukimin (see PushableBlock, no
                // Rigidbody of its own) would otherwise never be detected by
                // this equally-static tile collider at all. Kinematic/no
                // gravity so it's purely a detection volume, same reasoning
                // as Bush_Placeholder's own Rigidbody.
                Rigidbody tileRigidbody = tile.AddComponent<Rigidbody>();
                tileRigidbody.isKinematic = true;
                tileRigidbody.useGravity = false;
                tile.AddComponent<SmokeFieldTileTrigger>().Init(this);

                Renderer tileRenderer = tile.GetComponent<Renderer>();
                tileRenderer.sharedMaterial = defaultMaterial;
                tileRenderers.Add(tileRenderer);
                tileWorldPositions.Add(transform.position + localPos);
            }
        }
    }

    // No SyncVar hooks here (visibility is recomputed from plain positions,
    // not from networked per-tile state) - cheap enough to just redo every
    // frame.
    void Update()
    {
        RefreshVisual();
    }

    void RefreshVisual()
    {
        Network_Manager manager = Network_Manager.singleton as Network_Manager;
        CharacterBase localCharacter = manager != null ? manager.Player_List.Find(p => p != null && p.isLocalPlayer) : null;

        bool isCaster = localCharacter != null && localCharacter == caster;
        bool isAlly = !isCaster && localCharacter != null && caster != null && localCharacter.TeamID == caster.TeamID;

        int localTile = localCharacter != null ? FindTileIndex(localCharacter.transform.position) : -1;
        int casterTile = caster != null ? FindTileIndex(caster.transform.position) : -1;

        // Towa only gets full vision once she's actually stepped into her
        // own field, not from the moment it's placed.
        bool fullVisibility = isCaster && localTile != -1;

        for (int i = 0; i < tileRenderers.Count; i++)
        {
            bool showOccupied = occupiedMaterial != null &&
                (fullVisibility || (isAlly ? (i == casterTile || i == localTile) : i == localTile));

            Renderer tileRenderer = tileRenderers[i];
            if (tileRenderer != null) tileRenderer.sharedMaterial = showOccupied ? occupiedMaterial : defaultMaterial;
        }
    }

    int FindTileIndex(Vector3 worldPos)
    {
        float halfCell = cellSize * 0.5f;
        for (int i = 0; i < tileWorldPositions.Count; i++)
        {
            Vector3 delta = worldPos - tileWorldPositions[i];
            if (Mathf.Abs(delta.x) <= halfCell && Mathf.Abs(delta.z) <= halfCell) return i;
        }
        return -1;
    }

    [Server]
    public void Configure(float duration, CharacterBase owner)
    {
        caster = owner;
        StartCoroutine(ExpireRoutine(duration));
    }

    IEnumerator ExpireRoutine(float duration)
    {
        yield return new WaitForSeconds(duration);

        foreach (CharacterBase character in occupancyCount.Keys)
        {
            if (character == null) continue;
            character.SetHiddenInBush(false);
        }
        occupancyCount.Clear();

        NetworkServer.Destroy(gameObject);
    }

    // Called by a tile's own SmokeFieldTileTrigger (server-checked there,
    // not via [ServerCallback] - that's a plain MonoBehaviour, not a
    // NetworkBehaviour Mirror's weaver processes). Tracked as a single
    // whole-area refcount, not per-tile, so something overlapping two tiles
    // at once (or crossing straight from one into the next) is only ever
    // revealed/hidden exactly once.
    [Server]
    public void OnAnyTileEnter(Collider other)
    {
        CharacterBase character = other.GetComponentInParent<CharacterBase>();
        if (character == null) return;

        occupancyCount.TryGetValue(character, out int count);
        if (count == 0) character.SetHiddenInBush(true);
        occupancyCount[character] = count + 1;
    }

    [Server]
    public void OnAnyTileExit(Collider other)
    {
        CharacterBase character = other.GetComponentInParent<CharacterBase>();
        if (character == null) return;
        if (!occupancyCount.TryGetValue(character, out int count)) return;

        count--;
        if (count <= 0)
        {
            occupancyCount.Remove(character);
            character.SetHiddenInBush(false);
        }
        else
        {
            occupancyCount[character] = count;
        }
    }
}

// Forwards one tile's own trigger events back to the SmokeField that built
// it - plain MonoBehaviour (not NetworkBehaviour; Mirror only weaves
// NetworkBehaviour-derived components), so it checks NetworkServer.active
// itself instead of relying on [ServerCallback].
public class SmokeFieldTileTrigger : MonoBehaviour
{
    SmokeField owner;

    public void Init(SmokeField owner)
    {
        this.owner = owner;
    }

    void OnTriggerEnter(Collider other)
    {
        if (!NetworkServer.active) return;
        owner.OnAnyTileEnter(other);
    }

    void OnTriggerExit(Collider other)
    {
        if (!NetworkServer.active) return;
        owner.OnAnyTileExit(other);
    }
}
}
