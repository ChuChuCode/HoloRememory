using UnityEngine;
using Mirror;
using HR.Map;
using HR.Object.Skill;

namespace HR.Object.Player{
// Usada Pekora's bazooka: a 1-second wind-up (SkillData.WindUpTime, raising
// the bazooka - see OnWindUpStarted) during which she's fully locked in
// place AND forced to keep facing whichever direction she was aiming when
// she started, then fires a rocket straight down that direction (see
// PekoraRocket) once the windup completes.
public class PekoraSkill : CharacterSkillBase
{
    PekoraRocketData RocketData => data as PekoraRocketData;
    float RocketSpeed => RocketData != null ? RocketData.RocketSpeed : 11f;
    float ArmDelay => RocketData != null ? RocketData.ArmDelay : 0.6f;
    int RocketPower => RocketData != null ? RocketData.RocketPower : 2;

    [SerializeField] GameObject rocketPrefab;
    [SerializeField] float bazookaTubeLength = 0.9f;
    [SerializeField] float bazookaTubeRadius = 0.12f;
    [SerializeField] Color bazookaColor = new Color(0.3f, 0.32f, 0.28f);
    [SerializeField] Vector3 bazookaLocalOffset = new Vector3(0.3f, 0.5f, 0.1f);

    // Networked so every peer (not just the owner) sees her actually holding
    // the bazooka up, same split as Kanade's isSignRaisedNetworked - the
    // owner's own movement lock/forced facing below are client-authoritative
    // fields that only ever matter on her own client, so those go out via a
    // separate TargetRpc instead of piggybacking on this hook.
    [SyncVar(hook = nameof(OnBazookaRaisedChanged))] bool isBazookaRaisedNetworked;
    Transform bazookaProp;

    // Captured the instant the windup starts, not re-read at fire time -
    // SetForcedFacing below already freezes owner.FacingDir to exactly this
    // for the whole windup, but Activate() reads this copy directly instead
    // of depending on that freeze still being in effect by the time it runs.
    Vector2Int aimedDirection;

    protected override void OnWindUpStarted()
    {
        aimedDirection = owner.FacingDir;
        isBazookaRaisedNetworked = true;
        TargetSetBazookaPose(connectionToClient, true, aimedDirection);
    }

    [TargetRpc]
    void TargetSetBazookaPose(NetworkConnection target, bool raised, Vector2Int direction)
    {
        owner.SetSkillLock(raised);
        owner.SetForcedFacing(raised, direction);
    }

    void OnBazookaRaisedChanged(bool oldValue, bool newValue)
    {
        if (newValue) ShowBazooka(); else HideBazooka();
    }
    void ShowBazooka()
    {
        if (bazookaProp != null) Destroy(bazookaProp.gameObject);
        bazookaProp = ProceduralShapes.BuildBazooka(transform, bazookaTubeLength, bazookaTubeRadius, bazookaColor);
        bazookaProp.localPosition = bazookaLocalOffset;
    }
    void HideBazooka()
    {
        if (bazookaProp != null) Destroy(bazookaProp.gameObject);
        bazookaProp = null;
    }
    void OnDestroy()
    {
        if (bazookaProp != null) Destroy(bazookaProp.gameObject);
    }

    protected override bool Activate()
    {
        isBazookaRaisedNetworked = false;
        TargetSetBazookaPose(connectionToClient, false, default);

        // She may have died mid-windup (see OnOwnerDied) - the windup
        // coroutine still runs to completion regardless, but a dead
        // character shouldn't fire a rocket on the way to respawning.
        if (owner.isDead || rocketPrefab == null) return false;

        Vector2Int coord = GridManager.Instance.WorldToGrid(owner.transform.position);
        Vector3 spawnPos = GridManager.Instance.GridToWorld(coord);
        Quaternion spawnRotation = Quaternion.LookRotation(new Vector3(aimedDirection.x, 0f, aimedDirection.y));

        GameObject instance = Instantiate(rocketPrefab, spawnPos, spawnRotation);
        PekoraRocket rocket = instance.GetComponent<PekoraRocket>();
        rocket.SetOwner(owner);
        rocket.SetPower(RocketPower);
        rocket.SetFuseTime(ArmDelay);
        rocket.Configure(aimedDirection, RocketSpeed);
        NetworkServer.Spawn(instance);

        return true;
    }

    // Any lingering bazooka-raised lock/pose needs to clear on death the
    // same way Kanade's dropped sign does - without this, dying mid-windup
    // would leave the owning client permanently movement-locked once
    // Activate() later no-ops (see the isDead guard above) instead of ever
    // calling SetSkillLock(false)/SetForcedFacing(false) itself.
    public override void OnOwnerDied()
    {
        isBazookaRaisedNetworked = false;
        TargetSetBazookaPose(connectionToClient, false, default);
    }
}
}
