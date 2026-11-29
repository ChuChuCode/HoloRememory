using System.Collections.Generic;
using UnityEngine;
using Mirror;
using HR.Object.Player;
using HR.Object.Minions;
using HR.Map;
using HR.Network;

namespace HR.Object.Skill{
// Miko's Blaze - spawned by BombBase.SpawnExplosionSegment alongside the
// normal ExplosionSegment on every blast tile, whenever the exploding bomb
// was armed via SetLeavesLingeringFire. It's spawned immediately (same
// frame as the explosion, since the bomb GameObject that would otherwise
// own a "wait then spawn" coroutine gets destroyed moments later) but stays
// dormant - no visual, no damage - until StartDelay has passed, so it reads
// as "fire left behind after the blast" instead of overlapping with the
// explosion itself. Once active, it repeatedly damages anyone standing in
// it on a per-target cooldown instead of a permanent "already hit" set -
// unlike ExplosionSegment, someone who walks in late still takes damage,
// and someone who stays the whole time gets hit more than once.
public class LingeringFire : NetworkBehaviour
{
    float lifeTime = 0.75f;
    float tickInterval = 0.25f;
    float startDelay = 0.5f;
    [SerializeField] int damage = 1;

    Vector2Int cell;
    bool isActive;
    MeshRenderer meshRenderer;
    // Players just get slowed (see CharacterBase.SetSlowedByLava) instead of
    // damaged - tracked here (not a per-target cooldown like minions below)
    // so OnDestroy can find everyone still standing in this fire and clear
    // their slow the instant it goes away, instead of leaving them stuck
    // slowed with nothing left to un-set it.
    readonly HashSet<CharacterBase> slowedCharacters = new();
    Dictionary<Minion, float> nextHitTimeMinion = new();

    // Set right after Instantiate, before NetworkServer.Spawn - same timing
    // as BombBase's SetOwner/SetPower. startDelay should match the normal
    // ExplosionSegment's own visual/hit-window duration (BombBase's
    // explosionVisualDuration) so the fire only appears once the blast
    // itself has fully played out.
    public void Configure(float lifeTime, float tickInterval, float startDelay)
    {
        this.lifeTime = lifeTime;
        this.tickInterval = tickInterval;
        this.startDelay = startDelay;
    }

    // Runs on every peer (server AND clients) the instant this is
    // instantiated - hides the flat fire tile so it doesn't visually
    // appear before the delay is up. RpcActivate below is what actually
    // shows it once the delay elapses.
    void Awake()
    {
        meshRenderer = GetComponent<MeshRenderer>();
        if (meshRenderer != null) meshRenderer.enabled = false;
    }

    public override void OnStartServer()
    {
        cell = GridManager.Instance.WorldToGrid(transform.position);
        Invoke(nameof(ServerActivate), startDelay);
    }

    [Server]
    void ServerActivate()
    {
        isActive = true;
        RpcActivate();
        Invoke(nameof(DestroySelf), lifeTime);
    }

    [ClientRpc]
    void RpcActivate()
    {
        if (meshRenderer != null) meshRenderer.enabled = true;
    }

    // Grid-based, same center-of-mass check as ExplosionSegment. Minions
    // still take repeated damage on a per-target cooldown; a player just
    // gets slowed for as long as they're actually standing in the cell -
    // computed fresh every tick off real contact, not a timed debuff, so
    // stepping out (or isDead - a character who died mid-slow should still
    // get cleared, not left stuck slowed on respawn) drops out of
    // slowedCharacters and un-slows immediately.
    [ServerCallback]
    void Update()
    {
        if (!isActive) return;

        Network_Manager manager = Network_Manager.singleton as Network_Manager;
        if (manager == null) return;

        foreach (CharacterBase character in manager.Player_List)
        {
            bool standingIn = !character.isDead && GridManager.Instance.WorldToGrid(character.transform.position) == cell;
            if (standingIn)
            {
                character.SetSlowedByLava(true);
                slowedCharacters.Add(character);
            }
            else if (slowedCharacters.Remove(character))
            {
                character.SetSlowedByLava(false);
            }
        }

        foreach (Minion minion in manager.Minion_List)
        {
            if (minion.isDead) continue;
            if (GridManager.Instance.WorldToGrid(minion.transform.position) != cell) continue;
            if (nextHitTimeMinion.TryGetValue(minion, out float next) && Time.time < next) continue;
            minion.HealthDamage(damage);
            nextHitTimeMinion[minion] = Time.time + tickInterval;
        }
    }

    [Server]
    void DestroySelf()
    {
        NetworkServer.Destroy(gameObject);
    }

    // Catches every way this can go away (natural DestroySelf below, or
    // anything else that might destroy it early) - without this, whoever
    // was standing in it the instant it's destroyed would stay slowed
    // forever, since nothing else is left to clear it.
    void OnDestroy()
    {
        if (!isServer) return;
        foreach (CharacterBase character in slowedCharacters)
        {
            if (character != null) character.SetSlowedByLava(false);
        }
    }
}
}
