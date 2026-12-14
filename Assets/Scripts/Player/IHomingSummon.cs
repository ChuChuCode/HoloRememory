using UnityEngine;

namespace HR.Object.Skill{
// A character skill's summoned object that chases a target (e.g. Botan's
// SSRB) instead of just sitting where it's placed. An interface rather than
// a shared base class (e.g. a "HomingBomb : BombBase") on purpose - a
// future character's similar summon might not even be bomb-like (it could
// end up closer to a Destructible block, or something else entirely), and
// an interface can sit on top of whatever base class it actually needs
// without forcing one specific hierarchy. Implementers are found via
// GetComponent<IHomingSummon>() instead of a concrete type check (see
// CharacterBase.CmdPlaceSandboxObject, the only place that needs this
// today) - any new implementer is picked up automatically, no extra
// call site to update.
public interface IHomingSummon
{
    // Set right after Instantiate, before NetworkServer.Spawn - same timing
    // as BombBase's own SetOwner/SetPower/SetFuseTime (see SSRBBomb's own
    // comment on why).
    void Configure(Transform chaseTarget, int maxChaseDistance, float moveInterval);
}
}
