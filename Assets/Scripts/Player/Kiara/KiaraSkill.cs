using System.Collections.Generic;
using UnityEngine;
using Mirror;
using HR.Object.Skill;
using HR.Map;

namespace HR.Object.Player{
// Takanashi Kiara's "Fire Wall": two-stage aim/confirm, same idiom as
// NoelSkill's hammer swing - first Skill press locks the owner in place and
// shows a 3-cell preview, a second press actually commits (the normal
// CmdActivate()/energy-spend pipeline only runs at that point). Unlike
// Noel's hammer, the 3 cells aren't a line stepping away from her in
// FacingDir - they're the whole row one cell AHEAD of her, spanning left/
// center/right relative to that facing direction (numpad-style: standing
// on "5" facing "8" ignites "7,8,9"). Each cell is judged independently,
// same per-cell philosophy as Noel: Wall is the one obstacle that blocks a
// tile from igniting at all ("不可破壞就不顯示"); Destructible/Pushable/Bush
// all break first and the fire still takes the cell afterward; a Bomb
// detonates in place (BombBase.DetonateSelfOnly, same as Noel's hammer, so
// anyone standing on it dies instantly) and the fire still takes that cell
// too. The resulting FireWallBlock tiles block movement/bomb blast like a
// Wall and are just as impervious - only Kiara herself can walk through one
// (see CharacterBase.CanPassFireWalls).
public class KiaraSkill : CharacterSkillBase
{
    KiaraFireWallData FireWallData => data as KiaraFireWallData;
    float Duration => FireWallData != null ? FireWallData.FireWallDuration : 3f;

    [SerializeField] GameObject FireWallPrefab;

    // Local-only preview frames - same "plain Instantiate, never
    // NetworkServer.Spawn" idiom as Noel's own aim-range preview.
    readonly List<Transform> highlightFrames = new();
    Vector2Int? highlightedDir;

    public override void TryActivate()
    {
        if (!isOwned) return;
        if (IsAiming) { Confirm(); return; }
        if (!CanUse) return;
        EnterAim();
    }

    void EnterAim()
    {
        IsAiming = true;
        owner.SetSkillLock(true);
        RefreshHighlight();
    }

    public override void CancelAim()
    {
        base.CancelAim();
        owner.SetSkillLock(false);
        ClearHighlight();
    }

    void Confirm()
    {
        IsAiming = false;
        owner.SetSkillLock(false);
        ClearHighlight();
        CmdActivate();
    }

    protected override void Update()
    {
        // Must call base.Update() - that's where SP passively regenerates.
        base.Update();

        if (!isOwned || !IsAiming) return;
        if (highlightedDir != owner.FacingDir) RefreshHighlight();
    }

    // The 3 target cells: one row ahead of the owner in FacingDir, spanning
    // the perpendicular axis (-1/0/+1) - not a line stepping further away
    // like Noel's hammer range.
    List<Vector2Int> TargetCells()
    {
        Vector2Int origin = GridManager.Instance.WorldToGrid(owner.transform.position);
        Vector2Int dir = owner.FacingDir;
        Vector2Int perp = new Vector2Int(-dir.y, dir.x);
        Vector2Int targetRow = origin + dir;

        List<Vector2Int> cells = new List<Vector2Int>(3);
        for (int offset = -1; offset <= 1; offset++)
        {
            cells.Add(targetRow + perp * offset);
        }
        return cells;
    }

    void RefreshHighlight()
    {
        ClearHighlight();
        highlightedDir = owner.FacingDir;
        foreach (Vector2Int coord in TargetCells())
        {
            // See NoelSkill.RefreshHighlight's own comment on the +0.1
            // floor-marker offset - a free-standing preview frame reads as
            // too low at the +0.02 GridHighlight normally uses.
            Vector3 pos = GridManager.Instance.GridToWorld(coord);
            Transform frame = ProceduralShapes.BuildCornerFrame(transform, 1f, new Color(1f, 0.4f, 0f));
            frame.position = new Vector3(pos.x, 0.1f, pos.z);
            highlightFrames.Add(frame);
        }
    }

    void ClearHighlight()
    {
        foreach (Transform frame in highlightFrames)
        {
            if (frame != null) Destroy(frame.gameObject);
        }
        highlightFrames.Clear();
        highlightedDir = null;
    }

    protected override bool Activate()
    {
        foreach (Vector2Int coord in TargetCells())
        {
            if (ResolveCellForIgnition(coord)) SpawnFireWall(coord);
        }
        // Always true - igniting into mostly/entirely blocked cells is
        // still a real cast that happened, same reasoning as Noel's hammer
        // swinging at empty air.
        return true;
    }

    // Returns whether `coord` should actually ignite. Wall is the one cell
    // that blocks ignition outright; a cell that's already on fire is
    // skipped too (nothing to gain from re-igniting it, and doing so would
    // just orphan the earlier FireWallBlock's own GridCell registration).
    // Every other obstruction is cleared first (breaks/detonates exactly
    // like Noel's hammer treats the same cell types) and the fire still
    // takes the cell afterward.
    bool ResolveCellForIgnition(Vector2Int coord)
    {
        if (!GridManager.Instance.TryGetCell(coord, out GridCell cell)) return true; // open floor

        switch (cell.type)
        {
            case CellType.Wall:
                return false;
            case CellType.FireWall:
                return false;
            case CellType.Destructible:
                cell.GetComponent<DestructibleBlock>().Break(owner);
                return true;
            case CellType.Pushable:
                cell.GetComponent<PushableBlock>().Break();
                return true;
            case CellType.Bush:
                cell.GetComponent<BushBlock>().Break();
                return true;
            case CellType.Bomb:
                cell.GetComponent<BombBase>()?.DetonateSelfOnly();
                return true;
            default:
                // Spawn/MinionSpawn - open/walkable, nothing to clear.
                return true;
        }
    }

    void SpawnFireWall(Vector2Int coord)
    {
        if (FireWallPrefab == null) return;

        Vector3 basePos = GridManager.Instance.GridToWorld(coord);
        GameObject instance = Instantiate(FireWallPrefab, basePos, Quaternion.identity);

        // Same ground-anchoring as MapLoader.BlockPosition/GridSpawnerEditor -
        // GridToWorld always returns y=0, and this tile's own pivot sits at
        // its center, so it needs lifting by half its rendered height.
        Renderer wallRenderer = instance.GetComponentInChildren<Renderer>();
        float height = wallRenderer != null ? wallRenderer.bounds.size.y : GridManager.Instance.CellSize;
        instance.transform.position = basePos + Vector3.up * GridManager.GroundAnchoredPivotY(height);

        NetworkServer.Spawn(instance);
        instance.GetComponent<FireWallBlock>().Configure(Duration);
    }
}
}
