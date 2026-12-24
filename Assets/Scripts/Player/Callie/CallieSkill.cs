using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Mirror;
using HR.Object.Skill;
using HR.Map;
using HR.Network;

namespace HR.Object.Player{
// Mori Calliope's "Scythe Swing": two-stage aim/confirm, same idiom as
// NoelSkill's hammer and KiaraSkill's Fire Wall. The 3 target cells are the
// same perpendicular row one cell ahead that Kiara's Fire Wall uses
// (numpad-style: standing on "5" facing "8" swings into "7,8,9"), not a
// line stepping away like Noel's hammer - see TargetCells().
//
// Each cell is judged independently: Destructible/Pushable/Bush (crates,
// Lamy's yukimin, grass) all break; Wall/FireWall are untouched obstacles;
// a Bomb (including a skill-placed one like Botan's SSRB/Ollie's Head
// Bomb, which are just BombBase subclasses sharing CellType.Bomb) has its
// fuse put out (BombBase.Fizzle) rather than being defused/detonated - it
// still sits there and goes off if caught in another bomb's blast later.
// A player standing in an otherwise-open cell gets knocked back one cell
// in Callie's own FacingDir (CharacterBase.ApplyScytheKnockback) - if their
// destination cell is blocked they don't move, but still suffer the same
// hitstun.
public class CallieSkill : CharacterSkillBase
{
    CallieScytheData ScytheData => data as CallieScytheData;
    float SwingDuration => ScytheData != null ? ScytheData.SwingDuration : 1f;
    float KnockbackDuration => ScytheData != null ? ScytheData.KnockbackDuration : 0.5f;

    // Local-only preview frames - same "plain Instantiate, never
    // NetworkServer.Spawn" idiom as Noel/Kiara's own aim-range preview.
    readonly List<Transform> highlightFrames = new();
    Vector2Int? highlightedDir;

    // No real art/animation for the scythe yet - a placeholder prop
    // (ProceduralShapes.BuildScythe), same "no art assets available"
    // reasoning as Noel's hammer.
    [Header("Scythe Prop (placeholder art - no real model/animation yet)")]
    [SerializeField] float scytheHandleLength = 0.7f;
    [SerializeField] float scytheBladeSize = 0.35f;
    [SerializeField] Color scytheBladeColor = new Color(0.9f, 0.1f, 0.55f);
    [SerializeField] Vector3 scytheLocalOffset = new Vector3(0.3f, 0.4f, 0.2f);
    static readonly Quaternion ScytheRaisedRotation = Quaternion.Euler(-20f, 0f, 0f);
    static readonly Quaternion ScytheSwungRotation = Quaternion.Euler(70f, 0f, 0f);

    [SyncVar(hook = nameof(OnAimingChanged))] bool isAimingNetworked;
    Transform scytheProp;
    Coroutine scytheRoutine;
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
        CmdSetAiming(false);
        // Callie can't move/act again until the swing animation itself has
        // played out - timed client-side (same reasoning as NoelSkill's own
        // UnlockAfterSwing) so a CanUse-race rejection on the server can
        // never leave her stuck locked.
        StartCoroutine(UnlockAfterSwing());
    }

    IEnumerator UnlockAfterSwing()
    {
        yield return new WaitForSeconds(SwingDuration);
        owner.SetSkillLock(false);
    }

    [Command]
    void CmdSetAiming(bool aiming)
    {
        isAimingNetworked = aiming;
    }

    void OnAimingChanged(bool oldValue, bool newValue)
    {
        if (newValue) ShowScytheRaised();
        else if (!swinging) HideScythe();
    }

    void ShowScytheRaised()
    {
        if (scytheProp == null)
        {
            scytheProp = ProceduralShapes.BuildScythe(transform, scytheHandleLength, scytheBladeSize, scytheBladeColor);
            scytheProp.localPosition = scytheLocalOffset;
            scytheProp.localRotation = ScytheRaisedRotation;
        }
        if (scytheRoutine != null) StopCoroutine(scytheRoutine);
        scytheRoutine = StartCoroutine(RotateScythe(ScytheRaisedRotation, SwingDuration * 0.3f));
    }

    void HideScythe()
    {
        if (scytheRoutine != null) StopCoroutine(scytheRoutine);
        scytheRoutine = null;
        if (scytheProp != null) Destroy(scytheProp.gameObject);
        scytheProp = null;
    }

    IEnumerator RotateScythe(Quaternion target, float duration)
    {
        Quaternion start = scytheProp.localRotation;
        float elapsed = 0f;
        while (elapsed < duration)
        {
            if (scytheProp == null) yield break;
            scytheProp.localRotation = Quaternion.Slerp(start, target, elapsed / duration);
            elapsed += Time.deltaTime;
            yield return null;
        }
        if (scytheProp != null) scytheProp.localRotation = target;
    }

    // Separate from the aim-raise above - only played when Activate()
    // really runs server-side (a wasted/cancelled aim attempt never
    // reaches this), same split as NoelSkill.RpcSwingHammer.
    [ClientRpc]
    void RpcSwingScythe()
    {
        if (scytheRoutine != null) StopCoroutine(scytheRoutine);
        scytheRoutine = StartCoroutine(SwingThenHide());
    }

    IEnumerator SwingThenHide()
    {
        swinging = true;
        if (scytheProp == null)
        {
            scytheProp = ProceduralShapes.BuildScythe(transform, scytheHandleLength, scytheBladeSize, scytheBladeColor);
            scytheProp.localPosition = scytheLocalOffset;
            scytheProp.localRotation = ScytheRaisedRotation;
        }
        yield return RotateScythe(ScytheSwungRotation, SwingDuration * 0.4f);
        yield return new WaitForSeconds(SwingDuration * 0.3f);
        swinging = false;
        HideScythe();
    }

    void OnDestroy()
    {
        if (scytheProp != null) Destroy(scytheProp.gameObject);
    }

    protected override void Update()
    {
        // Must call base.Update() - that's where SP passively regenerates.
        base.Update();

        if (!isOwned || !IsAiming) return;
        if (highlightedDir != owner.FacingDir) RefreshHighlight();
    }

    // Same perpendicular-row geometry as Kiara's Fire Wall - see
    // KiaraSkill.TargetCells's own comment for the numpad reasoning.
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
            Vector3 pos = GridManager.Instance.GridToWorld(coord);
            Transform frame = ProceduralShapes.BuildCornerFrame(transform, 1f, new Color(1f, 0.3f, 0.6f));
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
        Vector2Int dir = owner.FacingDir;
        foreach (Vector2Int coord in TargetCells())
        {
            ApplyScytheEffect(coord, dir);
        }
        RpcSwingScythe();
        // Always true - swinging at empty air is still a real swing that
        // happened, same reasoning as Noel/Kiara's own Activate().
        return true;
    }

    void ApplyScytheEffect(Vector2Int coord, Vector2Int dir)
    {
        if (GridManager.Instance.TryGetCell(coord, out GridCell cell))
        {
            switch (cell.type)
            {
                case CellType.Wall:
                    return;
                case CellType.FireWall:
                    return;
                case CellType.Destructible:
                    cell.GetComponent<DestructibleBlock>().Break(owner);
                    return;
                case CellType.Pushable:
                    cell.GetComponent<PushableBlock>().Break();
                    return;
                case CellType.Bomb:
                    cell.GetComponent<BombBase>()?.Fizzle();
                    return;
                case CellType.Bush:
                    // Grass breaks but, same as Noel/Kiara's own Bush
                    // handling, doesn't stop a hiding player from also
                    // being hit - falls through to the knockback check.
                    cell.GetComponent<BushBlock>().Break();
                    break;
            }
        }
        TryKnockbackPlayerAt(coord, dir);
    }

    void TryKnockbackPlayerAt(Vector2Int coord, Vector2Int dir)
    {
        Network_Manager manager = Network_Manager.singleton as Network_Manager;
        if (manager == null) return;

        foreach (CharacterBase character in manager.Player_List)
        {
            if (character == owner || character.isDead) continue;
            if (GridManager.Instance.WorldToGrid(character.transform.position) != coord) continue;
            character.ApplyScytheKnockback(dir, KnockbackDuration);
            return;
        }

        // Sandbox's placed standing-character targets (e.g. "Dummy
        // (Person)") are deliberately kept OUT of Player_List - see
        // Network_Manager.SandboxTargetCharacters' own comment and
        // NoelSkill.TryHitPlayerAt's identical check.
        foreach (CharacterBase character in manager.SandboxTargetCharacters)
        {
            if (character == null || character == owner || character.isDead) continue;
            if (GridManager.Instance.WorldToGrid(character.transform.position) != coord) continue;
            character.ApplyScytheKnockback(dir, KnockbackDuration);
            return;
        }
    }
}
}
