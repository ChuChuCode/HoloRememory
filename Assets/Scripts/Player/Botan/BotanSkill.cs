using UnityEngine;
using Mirror;
using HR.Object.Skill;
using HR.Map;
using HR.Object.Minions;

namespace HR.Object.Player{
// SSRB: locks onto the nearest enemy the instant the skill is used, then
// spawns an SSRBBomb that chases them a few cells before arming and
// exploding through the normal Bomb system. Doesn't touch the owner's
// normal bomb count - it's a separate skill object entirely.
public class BotanSkill : CharacterSkillBase
{
    [SerializeField] SSRBBomb SSRBPrefab;
    BotanSSRBData Data => data as BotanSSRBData;

    // UnityEngine.Object's == override treats a destroyed SSRB as null
    // automatically, so this doesn't need to be cleared by hand once it
    // explodes.
    SSRBBomb activeSSRB;

    // Mirrors Activate()'s own guard/target checks below, without the side
    // effect - see CharacterSkillBase.CanUseExtra.
    protected override bool CanUseExtra()
    {
        if (activeSSRB != null) return false;
        return FindNearestEnemyOrMinion() != null || FindNearestDestructibleBlock() != null;
    }

    protected override bool Activate()
    {
        if (activeSSRB != null) return false; // only one SSRB at a time, per spec

        // No living enemy/minion -> chase the nearest destructible block
        // instead of just doing nothing. Otherwise the skill would be
        // untestable (and unusable) with nobody else left standing nearby.
        Transform target = FindNearestEnemyOrMinion() ?? FindNearestDestructibleBlock();
        if (target == null) return false; // nothing anywhere - free no-op

        Vector2Int coord = GridManager.Instance.WorldToGrid(owner.transform.position);
        Vector3 spawnPos = GridManager.Instance.GridToWorld(coord);

        SSRBBomb ssrb = Instantiate(SSRBPrefab, spawnPos, Quaternion.identity);
        ssrb.SetOwner(owner);
        ssrb.SetPower(owner.bombPower); // Fire Range = the caster's own Fire Range
        ssrb.SetCountsTowardBombLimit(false);
        ssrb.SetFuseTime(Data != null ? Data.FuseTime : 1.5f);
        ssrb.Configure(target, Data != null ? Data.MaxChaseDistance : 3, Data != null ? Data.MoveInterval : 0.3f);
        NetworkServer.Spawn(ssrb.gameObject);

        activeSSRB = ssrb;
        return true;
    }

    // Transform, not CharacterBase - a Minion/Dummy is a valid chase target
    // too (see below) but isn't one.
    Transform FindNearestEnemyOrMinion()
    {
        Transform nearest = null;
        float nearestDistance = float.MaxValue;
        foreach (CharacterBase candidate in owner.Manager.Player_List)
        {
            if (candidate == owner || candidate.isDead) continue;
            float distance = Vector3.Distance(candidate.transform.position, owner.transform.position);
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearest = candidate.transform;
            }
        }
        // Sandbox's placed standing-character targets (e.g. "Dummy
        // (Person)") are deliberately kept OUT of Player_List - see
        // Network_Manager.SandboxTargetCharacters' own comment.
        foreach (CharacterBase candidate in owner.Manager.SandboxTargetCharacters)
        {
            if (candidate == null || candidate == owner || candidate.isDead) continue;
            float distance = Vector3.Distance(candidate.transform.position, owner.transform.position);
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearest = candidate.transform;
            }
        }
        // Minions (and the debug sandbox's Dummy, a Minion subclass) are
        // valid chase targets too - previously only real players were, so
        // SSRB had nothing to lock onto in a Minion-only scene (e.g. the
        // sandbox with no other player around).
        foreach (Minion minion in owner.Manager.Minion_List)
        {
            if (minion == null || minion.isDead) continue;
            float distance = Vector3.Distance(minion.transform.position, owner.transform.position);
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearest = minion.transform;
            }
        }
        return nearest;
    }

    // activeSSRB is a separately spawned NetworkObject (not a child of
    // owner), so Unity's hierarchy destruction doesn't clean it up on its
    // own - without this it's left behind chasing/orphaned whenever this
    // skill instance goes away for any reason OTHER than its own GameObject
    // being destroyed in the normal way, e.g. Sandbox's
    // CmdDebugSwapCharacter destroying the whole character mid-session.
    void OnDestroy()
    {
        if (isServer && activeSSRB != null) NetworkServer.Destroy(activeSSRB.gameObject);
    }

    Transform FindNearestDestructibleBlock()
    {
        GridCell nearest = null;
        float nearestDistance = float.MaxValue;
        foreach (GridCell cell in FindObjectsOfType<GridCell>())
        {
            if (cell.type != CellType.Destructible) continue;
            float distance = Vector3.Distance(cell.transform.position, owner.transform.position);
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearest = cell;
            }
        }
        return nearest != null ? nearest.transform : null;
    }
}
}
