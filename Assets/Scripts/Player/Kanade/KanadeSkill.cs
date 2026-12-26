using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Mirror;
using HR.Map;

namespace HR.Object.Player{
// Otonose Kanade's "Monday Sign" (月曜日): raises a signboard and is fully
// immune (CharacterBase.BeginShield) for ShieldDuration. Ends the instant a
// blast actually reaches her during that window (same "absorbs one hit"
// idiom as a Mount, but reacting instead of just no-opping) - the sign
// flies out of her hands and lands as a KanadeSignItem in a free cell near
// her (OnShieldBroken/DropSign). Everyone can see it sitting there, but
// only Kanade herself can actually reclaim it (KanadeSignItem's own owner
// check) - until she does, CanUseExtra blocks using this skill again,
// regardless of cooldown. Dying while it's still down (OnOwnerDied) clears
// that block and despawns the orphaned sign outright, rather than leaving
// her locked out of her own skill after respawning.
public class KanadeSkill : CharacterSkillBase
{
    KanadeSignData SignData => data as KanadeSignData;
    float ShieldDuration => SignData != null ? SignData.ShieldDuration : 2f;

    // No real art/animation for the sign yet - a placeholder prop
    // (ProceduralShapes.BuildSign), same "no art assets available"
    // reasoning as Noel/Callie's own placeholder props.
    [Header("Sign Prop (placeholder art - no real model/animation yet)")]
    [SerializeField] GameObject signItemPrefab;
    [SerializeField] float signPoleLength = 0.6f;
    [SerializeField] float signBoardSize = 0.5f;
    [SerializeField] Color signBoardColor = new Color(0.95f, 0.8f, 0.1f);
    [SerializeField] Vector3 signLocalOffset = new Vector3(0.3f, 0.4f, 0.2f);
    [SerializeField] float signThrowDuration = 0.4f;
    [SerializeField] float signThrowArcHeight = 0.6f;
    // Dropped sign rests hovering at this height, tilted (baked into
    // KanadeSignItem.prefab's own rotation) rather than ground-anchored
    // flat on the floor - a floating pickup reads clearer than one lying
    // flush with the ground.
    [SerializeField] float signHoverHeight = 0.4f;

    [SyncVar(hook = nameof(OnSignRaisedChanged))] bool isSignRaisedNetworked;
    Transform signProp;

    // Blocks reusing the skill outright (regardless of cooldown) while her
    // sign is still lying out there unclaimed - see OnShieldBroken/
    // OnSignRecovered.
    bool awaitingSignRecovery;
    GameObject droppedSignInstance;

    protected override bool CanUseExtra() => !awaitingSignRecovery;

    protected override bool Activate()
    {
        owner.BeginShield(ShieldDuration);
        isSignRaisedNetworked = true;
        // Movement/facing are both client-authoritative (see
        // CharacterBase.canMove/CharacterMove), so this has to reach the
        // owning client via TargetRpc, same as
        // CharacterBase.TargetApplyMoaiFormLock - Activate() only ever runs
        // server-side (via CmdActivate), unlike Callie/Noel's own
        // SetSkillLock calls, which happen client-side already during their
        // aim stage. Forced facing (not just the movement lock) so she
        // always turns to show the sign off facing forward, regardless of
        // whatever direction movement input is held in at the moment.
        TargetSetSignPose(connectionToClient, true);
        StartCoroutine(LowerSignAfter(ShieldDuration));
        return true;
    }

    // Local timer paralleling CharacterBase's own shield window - a no-op if
    // OnShieldBroken already lowered the sign early (same "safe to call
    // again" spirit as CallieSkill.UnlockAfterSwing).
    IEnumerator LowerSignAfter(float duration)
    {
        yield return new WaitForSeconds(duration);
        LowerSign();
    }

    void LowerSign()
    {
        isSignRaisedNetworked = false;
        TargetSetSignPose(connectionToClient, false);
    }

    [TargetRpc]
    void TargetSetSignPose(NetworkConnection target, bool raised)
    {
        owner.SetSkillLock(raised);
        owner.SetForcedFacing(raised, Vector2Int.down);
    }

    void OnSignRaisedChanged(bool oldValue, bool newValue)
    {
        if (newValue) ShowSignRaised();
        else HideSign();
    }

    void ShowSignRaised()
    {
        if (signProp != null) Destroy(signProp.gameObject);
        signProp = ProceduralShapes.BuildSign(transform, signPoleLength, signBoardSize, signBoardColor);
        signProp.localPosition = signLocalOffset;
    }

    void HideSign()
    {
        if (signProp != null) Destroy(signProp.gameObject);
        signProp = null;
    }

    void OnDestroy()
    {
        if (signProp != null) Destroy(signProp.gameObject);
    }

    // Called by CharacterBase.HealthDamage the instant the shield from
    // Activate() above absorbs a hit.
    public override void OnShieldBroken()
    {
        LowerSign();
        DropSign();
    }

    [Server]
    void DropSign()
    {
        awaitingSignRecovery = true;
        if (signItemPrefab == null) return;

        // Spawned where the held sign prop actually was (signLocalOffset),
        // not at its landing cell - ThrowTo below is what actually gets it
        // there, on a visible arc instead of just appearing. Rotation comes
        // from the prefab itself (baked tilted - see KanadeSignItem.prefab),
        // not Quaternion.identity - ThrowRoutine only ever interpolates
        // position, so whatever rotation it's spawned with is the one it
        // keeps all the way to landing.
        Vector3 startPos = owner.transform.position + signLocalOffset;
        droppedSignInstance = Instantiate(signItemPrefab, startPos, signItemPrefab.transform.rotation);

        Vector2Int dropCoord = FindNearbyFreeCell(GridManager.Instance.WorldToGrid(owner.transform.position));
        Vector3 groundPos = GridManager.Instance.GridToWorld(dropCoord);
        // Hovering, not ground-anchored - the tilted-floating look this is
        // going for only reads as "floating" with daylight under it, not
        // flush against the floor.
        Vector3 landPos = groundPos + Vector3.up * signHoverHeight;

        KanadeSignItem signItem = droppedSignInstance.GetComponent<KanadeSignItem>();
        signItem.SetOwner(owner);
        NetworkServer.Spawn(droppedSignInstance);
        signItem.ThrowTo(landPos, signThrowDuration, signThrowArcHeight);
    }

    // Small-radius scan around `origin` for a cell that isn't blocked and
    // doesn't already have a player standing on it - same criteria
    // GridManager.TryGetRandomClearCoord itself uses, just restricted to a
    // handful of nearby cells instead of the whole map (there's no existing
    // "clear coord near a point" utility to reuse). Falls back to her own
    // cell if everything nearby happens to be blocked.
    Vector2Int FindNearbyFreeCell(Vector2Int origin)
    {
        List<Vector2Int> candidates = new List<Vector2Int>();
        for (int dx = -2; dx <= 2; dx++)
        {
            for (int dz = -2; dz <= 2; dz++)
            {
                if (dx == 0 && dz == 0) continue;
                Vector2Int c = origin + new Vector2Int(dx, dz);
                if (GridManager.Instance.IsOccupied(c) || GridManager.Instance.IsPlayerAt(c)) continue;
                candidates.Add(c);
            }
        }
        return candidates.Count > 0 ? candidates[Random.Range(0, candidates.Count)] : origin;
    }

    // Called by KanadeSignItem.OnTriggerEnter once Kanade herself walks over
    // her own dropped sign.
    public void OnSignRecovered()
    {
        awaitingSignRecovery = false;
        droppedSignInstance = null;
    }

    public override void OnOwnerDied()
    {
        awaitingSignRecovery = false;
        // Also releases the movement lock/forced facing from Activate() -
        // without this, a death that catches her mid-shield would leave
        // isSkillLocked/isFacingForced stuck true forever afterward: both
        // are plain fields on the owning client, never reset on respawn, and
        // TargetSetSignPose(false) would otherwise never fire for this
        // death.
        LowerSign();
        if (droppedSignInstance != null)
        {
            NetworkServer.Destroy(droppedSignInstance);
            droppedSignInstance = null;
        }
    }
}
}
