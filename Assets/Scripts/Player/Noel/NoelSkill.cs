using System.Collections.Generic;
using UnityEngine;
using HR.Object.Skill;
using HR.Map;
using HR.Network;

namespace HR.Object.Player{
// Hammer Swing: two-stage aim/confirm, not an instant activation like every
// other P0 skill. First Skill press enters an aiming state (owner locked in
// place via SetSkillLock, same bracket Jump/Push already use) and shows a
// 3-cell range preview in the current FacingDir - the Bomb button is
// reinterpreted as "cancel aim" for exactly one press while this is active
// (see CharacterBase.StartHoldingBomb). A second Skill press commits: the
// normal CmdActivate()/energy-spend pipeline only actually runs at that
// point, so freely entering/backing out of aim costs nothing.
//
// Each of the Range cells in front is judged independently (no stop-at-
// first-obstacle propagation like a bomb's blast) - Destructible blocks
// break, a Bomb (including Botan's SSRB, which is just a BombBase subclass
// sharing CellType.Bomb) detonates confined to its own single cell
// (BombBase.DetonateSelfOnly, no 4-way blast/chain), Wall/Pushable just
// block with no effect, and anything else (open floor/Spawn/MinionSpawn/
// Bush) is checked for an enemy character standing there - a mounted one
// has their mount destroyed (CharacterBase.ApplyHammerHit already reuses
// the exact same dismount/stagger-hop a bomb hit causes), an unmounted one
// is slowed instead. Items are never touched at all - they aren't part of
// the grid-cell system this swing reads, so there's nothing here that
// could react to one.
public class NoelSkill : CharacterSkillBase
{
    NoelHammerData HammerData => data as NoelHammerData;
    int Range => HammerData != null ? HammerData.Range : 3;
    float SlowDuration => HammerData != null ? HammerData.SlowDuration : 1f;

    // Local-only preview frames (same "plain Instantiate, never
    // NetworkServer.Spawn" idiom as Rui's Hawk Eye) - only the aiming
    // player ever sees these.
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

    // Called by CharacterBase when the Bomb button is pressed while aiming.
    public override void CancelAim()
    {
        base.CancelAim();
        owner.SetSkillLock(false);
        ClearHighlight();
    }

    void Confirm()
    {
        // Unlocks here, client-side, rather than inside Activate() (which
        // runs server-side via CmdActivate) - isSkillLocked is a plain,
        // non-SyncVar field FixedUpdate only ever reads on the owning
        // client's own copy, same reason Korone/Watame's locks are always
        // flipped through a TargetRpc back to the owner rather than from
        // inside their server-side Activate().
        IsAiming = false;
        owner.SetSkillLock(false);
        ClearHighlight();
        CmdActivate();
    }

    protected override void Update()
    {
        // Must call base.Update() - that's where SP passively regenerates
        // (see CharacterSkillBase.Update's own comment on why this has to
        // be an override, not a plain hiding Update()).
        base.Update();

        if (!isOwned || !IsAiming) return;
        if (highlightedDir != owner.FacingDir) RefreshHighlight();
    }

    void RefreshHighlight()
    {
        ClearHighlight();
        highlightedDir = owner.FacingDir;
        Vector2Int origin = GridManager.Instance.WorldToGrid(owner.transform.position);
        for (int i = 1; i <= Range; i++)
        {
            // GridToWorld always returns y=0 - sits visibly low/clipped into
            // the floor at that raw height. +0.02 (the offset CharacterBase's
            // own GridHighlight uses) turned out to still read as too low
            // for a free-standing marker not attached to a character - use
            // TutorialWaypointMarker's own floor-marker offset instead
            // (+0.1, explicitly "above the floor, clear of it").
            Vector3 pos = GridManager.Instance.GridToWorld(origin + owner.FacingDir * i);
            Transform frame = ProceduralShapes.BuildCornerFrame(transform, 1f, Color.yellow);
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
        // Runs server-side (via CmdActivate) - movement is already unlocked
        // by Confirm() on the owning client itself, see its own comment.
        Vector2Int origin = GridManager.Instance.WorldToGrid(owner.transform.position);
        Vector2Int dir = owner.FacingDir;
        for (int i = 1; i <= Range; i++)
        {
            ApplyHammerEffect(origin + dir * i);
        }
        // Always true - swinging at empty air is still a real swing that
        // happened, unlike Jump/Throw which can be aimed at something that
        // makes the attempt itself impossible.
        return true;
    }

    void ApplyHammerEffect(Vector2Int coord)
    {
        if (GridManager.Instance.TryGetCell(coord, out GridCell cell))
        {
            switch (cell.type)
            {
                case CellType.Destructible:
                    cell.GetComponent<DestructibleBlock>().Break(owner);
                    return;
                case CellType.Bomb:
                    cell.GetComponent<BombBase>()?.DetonateSelfOnly();
                    return;
                case CellType.Wall:
                case CellType.Pushable:
                    return; // solid obstacle - blocks, no effect
            }
            // Spawn / MinionSpawn / Bush: walkable terrain, fall through to
            // the character check below same as open floor would.
        }
        TryHitPlayerAt(coord);
    }

    void TryHitPlayerAt(Vector2Int coord)
    {
        Network_Manager manager = Network_Manager.singleton as Network_Manager;
        if (manager == null) return;

        foreach (CharacterBase character in manager.Player_List)
        {
            if (character == owner || character.isDead) continue;
            if (GridManager.Instance.WorldToGrid(character.transform.position) != coord) continue;
            character.ApplyHammerHit(SlowDuration);
            return;
        }
    }
}
}
