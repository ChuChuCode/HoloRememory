using System.Collections.Generic;
using UnityEngine;
using Mirror;
using HR.Object.Player;
using HR.Object.Minions;
using HR.Map;
using HR.Network;

namespace HR.Object.Skill{
public class ExplosionSegment : NetworkBehaviour
{
    [SerializeField] float lifeTime = 0.5f; // how long the visual effect plays before the object is removed
    [SerializeField] float hitWindow = 0.15f; // how long it can actually deal damage - much shorter, so rushing in for a dropped item isn't a death sentence
    [SerializeField] int damage = 1;

    HashSet<CharacterBase> hitTargets = new();
    HashSet<Minion> hitMinions = new();
    Collider col;
    Vector2Int cell;
    bool isHitting;

    // Set by the bomb that spawned this segment (see BombBase.SpawnExplosionSegment) -
    // one character this particular blast tile never damages. Not synced,
    // since hit detection only ever runs server-side (see Update below).
    CharacterBase immuneCharacter;
    public void SetImmuneCharacter(CharacterBase character)
    {
        immuneCharacter = character;
    }

    // The placing bomb's owner - kept by reference (not just team id) so the
    // team-equality check below can explicitly exclude the owner from their
    // OWN exclusion: the owner trivially shares "their own team" with
    // themselves, so comparing team id alone made every bomb silently
    // immune to its own placer (self-damage should still happen unless the
    // bomb explicitly opted in via SetImmuneCharacter). In FFA every
    // character has a unique TeamID (see Chat_Controller's own comment on
    // this), so ownerTeamId never matches anyone but a real teammate in an
    // actual team mode. No owner (e.g. a neutral/environmental bomb) just
    // never matches either.
    CharacterBase ownerCharacter;
    int? ownerTeamId;
    public void SetOwnerTeam(CharacterBase owner)
    {
        ownerCharacter = owner;
        ownerTeamId = owner.TeamID;
    }

    public override void OnStartServer()
    {
        col = GetComponent<Collider>();
        cell = GridManager.Instance.WorldToGrid(transform.position);
        isHitting = true;
        Invoke(nameof(StopHitting), hitWindow);
        Invoke(nameof(DestroySelf), lifeTime);
    }

    // Grid-based, not the physics collider - a character only takes damage
    // when their own logical cell (the same center-of-mass check used
    // everywhere else: Jump, Bomb Push, movement) actually matches this
    // blast tile, instead of dying just from a collider edge brushing it.
    [ServerCallback]
    void Update()
    {
        if (!isHitting) return;
        Network_Manager manager = Network_Manager.singleton as Network_Manager;
        if (manager == null) return;

        // Snapshotted (.ToArray()) before iterating on all three below - a
        // lethal hit's own death handling can synchronously mutate these
        // same lists from inside HealthDamage (e.g. OnHealthDepleted's
        // sandbox-target branch does Manager.SandboxTargetCharacters.Remove
        // (this) immediately, not deferred like NetworkServer.Destroy),
        // which throws "Collection was modified" if done to the live list
        // mid-foreach.
        foreach (CharacterBase character in manager.Player_List.ToArray())
        {
            if (character.isDead || hitTargets.Contains(character) || character == immuneCharacter) continue;
            if (ownerTeamId.HasValue && character != ownerCharacter && character.TeamID == ownerTeamId.Value) continue;
            if (GridManager.Instance.WorldToGrid(character.transform.position) != cell) continue;
            hitTargets.Add(character);
            character.HealthDamage(damage);
        }

        // Sandbox's placed standing-character targets (e.g. "Dummy
        // (Person)") are deliberately kept OUT of Player_List - see
        // Network_Manager.SandboxTargetCharacters' own comment.
        foreach (CharacterBase character in manager.SandboxTargetCharacters.ToArray())
        {
            if (character == null || character.isDead || hitTargets.Contains(character) || character == immuneCharacter) continue;
            if (ownerTeamId.HasValue && character != ownerCharacter && character.TeamID == ownerTeamId.Value) continue;
            if (GridManager.Instance.WorldToGrid(character.transform.position) != cell) continue;
            hitTargets.Add(character);
            character.HealthDamage(damage);
        }

        foreach (Minion minion in manager.Minion_List.ToArray())
        {
            if (minion.isDead || hitMinions.Contains(minion)) continue;
            if (GridManager.Instance.WorldToGrid(minion.transform.position) != cell) continue;
            hitMinions.Add(minion);
            minion.HealthDamage(damage);
        }
    }

    [ServerCallback]
    void OnTriggerEnter(Collider other)
    {
        // Unlike walls/destructibles, items never block the grid (no
        // GridCell), so the blast already passes straight through them -
        // this just also destroys the item caught in it, on top of that.
        // Still physics-based (unlike player damage above) since a loose
        // item's exact position isn't grid-snapped the way a character's
        // hit detection needs to be.
        Item item = other.GetComponentInParent<Item>();
        if (item != null && !item.BlastImmune)
        {
            NetworkServer.Destroy(item.gameObject);
        }
    }

    [Server]
    void StopHitting()
    {
        isHitting = false;
        col.enabled = false;
    }

    [Server]
    void DestroySelf()
    {
        NetworkServer.Destroy(gameObject);
    }
}
}
