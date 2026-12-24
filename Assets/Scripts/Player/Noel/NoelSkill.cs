using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Mirror;
using HR.Object.Skill;
using HR.Map;
using HR.Network;
using HR.Object.Minions;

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
// first-obstacle propagation like a bomb's blast) - per cell, this mirrors
// exactly what a bomb's own blast does to it (BombBase.SideExoplosion):
// Destructible and Pushable both break, a Bomb (including Botan's SSRB,
// which is just a BombBase subclass sharing CellType.Bomb) detonates
// confined to its own single cell (BombBase.DetonateSelfOnly, no 4-way
// blast/chain), Bush breaks too but doesn't stop anything, and Wall is the
// one real solid obstacle left (blocks, no effect). Open floor/Spawn/
// MinionSpawn/Bush (after breaking) are all checked for an enemy character
// standing there - a mounted one has their mount destroyed
// (CharacterBase.ApplyHammerHit already reuses the exact same dismount/
// stagger-hop a bomb hit causes), an unmounted one is slowed instead. Items
// are never touched at all - they aren't part of the grid-cell system this
// swing reads, so there's nothing here that could react to one.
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

    // No real art/animation for Hammer Swing yet - a placeholder prop
    // (ProceduralShapes.BuildHammer, same "no art assets available"
    // reasoning as every other procedural shape here) that visibly lifts
    // while aiming and swings down on confirm, so the skill reads as doing
    // SOMETHING instead of a silent instant hit. Unlike the yellow preview
    // frames above, this needs to be visible to every player (not just the
    // one aiming), hence the SyncVar/RPC plumbing below instead of a plain
    // local Instantiate.
    [Header("Hammer Prop (placeholder art - no real model/animation yet)")]
    [SerializeField] float hammerHandleLength = 0.6f;
    [SerializeField] float hammerHeadSize = 0.25f;
    [SerializeField] Color hammerColor = new Color(0.55f, 0.35f, 0.15f);
    // Rough hand height to the character's front-right - there's no actual
    // hand bone this can parent to yet (the rig has one, but nothing in
    // code references it by name), so this is a fixed offset off the
    // character's own root transform instead. Revisit once a real hand
    // socket is wired up. Kept low/close to the body on purpose - the
    // camera here is a fixed top-down view (see Death()'s own comment on
    // that), not a side-on third-person one, so a big X-axis tilt (the
    // original -70/+40 values) doesn't read as "raised near the shoulder"
    // at all - it reads as the whole prop flying up and away along the
    // camera's view axis, landing far from the body on screen.
    [SerializeField] Vector3 hammerLocalOffset = new Vector3(0.3f, 0.4f, 0.2f);
    static readonly Quaternion HammerRaisedRotation = Quaternion.Euler(-20f, 0f, 0f);
    static readonly Quaternion HammerSwungRotation = Quaternion.Euler(15f, 0f, 0f);
    const float HammerRaiseDuration = 0.15f;
    const float HammerSwingDuration = 0.12f;

    [SyncVar(hook = nameof(OnAimingChanged))] bool isAimingNetworked;
    Transform hammerProp;
    Coroutine hammerRoutine;
    bool swinging;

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
        CmdSetAiming(true);
    }

    // Called by CharacterBase when the Bomb button is pressed while aiming.
    public override void CancelAim()
    {
        base.CancelAim();
        owner.SetSkillLock(false);
        ClearHighlight();
        CmdSetAiming(false);
    }

    void Confirm()
    {
        IsAiming = false;
        ClearHighlight();
        CmdActivate();
        // The raised pose comes down either way, even if CmdActivate's own
        // server-side CanUse re-check ends up rejecting this attempt - a
        // real swing (Activate() actually running) additionally plays
        // RpcSwingHammer, which this hook defers to (see OnAimingChanged).
        CmdSetAiming(false);
        // Noel can't move/act again until the swing has actually played out
        // - held here client-side (not inside Activate(), which runs
        // server-side via CmdActivate - isSkillLocked is a plain, non-SyncVar
        // field FixedUpdate only reads on the owning client's own copy) so
        // this still unlocks on schedule even on the rare CanUse-race where
        // the server rejects the activation and RpcSwingHammer never plays.
        StartCoroutine(UnlockAfterSwing());
    }
    IEnumerator UnlockAfterSwing()
    {
        yield return new WaitForSeconds(HammerSwingDuration);
        owner.SetSkillLock(false);
    }

    [Command]
    void CmdSetAiming(bool aiming)
    {
        isAimingNetworked = aiming;
    }

    // Fires on every peer (no isLocalPlayer gate) - unlike the aim-range
    // preview frames, the raised hammer itself needs to be visible to
    // everyone, not just the player aiming it.
    void OnAimingChanged(bool oldValue, bool newValue)
    {
        if (newValue) ShowHammerRaised();
        // A real swing (RpcSwingHammer) owns lowering/hiding the prop
        // itself once it's actually playing - don't yank it away mid-swing
        // just because Confirm() also clears the aim flag at the same time.
        else if (!swinging) HideHammer();
    }

    void ShowHammerRaised()
    {
        if (hammerProp == null)
        {
            hammerProp = ProceduralShapes.BuildHammer(transform, hammerHandleLength, hammerHeadSize, hammerColor);
            hammerProp.localPosition = hammerLocalOffset;
            hammerProp.localRotation = HammerRaisedRotation;
        }
        if (hammerRoutine != null) StopCoroutine(hammerRoutine);
        hammerRoutine = StartCoroutine(RotateHammer(HammerRaisedRotation, HammerRaiseDuration));
    }

    void HideHammer()
    {
        if (hammerRoutine != null) StopCoroutine(hammerRoutine);
        hammerRoutine = null;
        if (hammerProp != null) Destroy(hammerProp.gameObject);
        hammerProp = null;
    }

    IEnumerator RotateHammer(Quaternion target, float duration)
    {
        Quaternion start = hammerProp.localRotation;
        float elapsed = 0f;
        while (elapsed < duration)
        {
            if (hammerProp == null) yield break;
            hammerProp.localRotation = Quaternion.Slerp(start, target, elapsed / duration);
            elapsed += Time.deltaTime;
            yield return null;
        }
        if (hammerProp != null) hammerProp.localRotation = target;
    }

    // Separate from the aim-raise above - this is the actual swing, only
    // played when Activate() really runs server-side (a wasted/cancelled
    // aim attempt never reaches this).
    [ClientRpc]
    void RpcSwingHammer()
    {
        if (hammerRoutine != null) StopCoroutine(hammerRoutine);
        hammerRoutine = StartCoroutine(SwingDownThenHide());
    }

    IEnumerator SwingDownThenHide()
    {
        swinging = true;
        // Covers a client that somehow never saw isAimingNetworked flip
        // true (e.g. a late-joining observer) - the swing should still be
        // visible from wherever the prop would otherwise already be.
        if (hammerProp == null)
        {
            hammerProp = ProceduralShapes.BuildHammer(transform, hammerHandleLength, hammerHeadSize, hammerColor);
            hammerProp.localPosition = hammerLocalOffset;
            hammerProp.localRotation = HammerRaisedRotation;
        }
        yield return RotateHammer(HammerSwungRotation, HammerSwingDuration);
        swinging = false;
        HideHammer();
    }

    void OnDestroy()
    {
        if (hammerProp != null) Destroy(hammerProp.gameObject);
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

    // See ProceduralShapes' own TODO(per-cell preview) - applies here too,
    // not just to Rui's Hawk Eye.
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
        RpcSwingHammer();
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
                case CellType.Pushable:
                    // Same as a bomb's own blast now treats it
                    // (BombBase.SideExoplosion) - breaks instead of just
                    // blocking with no effect.
                    cell.GetComponent<PushableBlock>().Break();
                    return;
                case CellType.Bomb:
                    cell.GetComponent<BombBase>()?.DetonateSelfOnly();
                    return;
                case CellType.Bush:
                    // Same as a bomb's blast - grass burns/breaks too, but
                    // (unlike Destructible/Pushable) that's never stopped a
                    // character from also being hit standing in it, so
                    // this falls through to the character check below
                    // instead of returning.
                    cell.GetComponent<BushBlock>().Break();
                    break;
                case CellType.Wall:
                    return; // the one real solid obstacle left - blocks, no effect
                case CellType.FireWall:
                    return; // Kiara's Fire Wall is just as impervious - blocks, no effect
            }
            // Spawn / MinionSpawn / (Bush, already broken above): walkable
            // terrain, fall through to the character check below same as
            // open floor would.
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

        // Sandbox's placed standing-character targets (e.g. "Dummy
        // (Person)") are deliberately kept OUT of Player_List - see
        // Network_Manager.SandboxTargetCharacters' own comment. A real
        // CharacterBase, so it gets the full mount/slow hit same as above,
        // not just the Minion fallback's flat damage.
        foreach (CharacterBase character in manager.SandboxTargetCharacters)
        {
            if (character == null || character == owner || character.isDead) continue;
            if (GridManager.Instance.WorldToGrid(character.transform.position) != coord) continue;
            character.ApplyHammerHit(SlowDuration);
            return;
        }

        // Minions (and the debug sandbox's Dummy, a Minion subclass) have no
        // mount/slow infrastructure of their own (that's CharacterBase-only) -
        // a flat 1 damage is enough to visibly confirm the swing's hit
        // detection actually landed on this cell.
        foreach (Minion minion in manager.Minion_List)
        {
            if (minion == null || minion.isDead) continue;
            if (GridManager.Instance.WorldToGrid(minion.transform.position) != coord) continue;
            minion.HealthDamage(1);
            return;
        }
    }
}
}
