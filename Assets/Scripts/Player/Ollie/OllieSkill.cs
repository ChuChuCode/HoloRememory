using UnityEngine;

namespace HR.Object.Player{
// Head Bomb: Kureiji Ollie's head pops off and becomes a remote-control
// bomb - same "launch something forward that never stops on its own" shape
// as Chihaya's Brake Failure, except what's actually moving is a separate
// bomb object (OllieHeadBomb), not Ollie's own character - she stays locked
// in place the whole time (see CharacterBase.BeginHeadBomb). The bomb only
// stops on hitting an obstacle (not a character), then waits out its own
// ordinary fuse in place before exploding and handing control back - see
// OllieHeadBomb for the actual travel/stop/fuse logic.
public class OllieSkill : CharacterSkillBase
{
    [SerializeField] GameObject headBombPrefab;
    [Tooltip("How long the head bomb waits once it stops before exploding.")]
    [SerializeField] float detonateDelay = 1f;

    // Mirrors Activate()'s own guard below, without the side effect - see
    // CharacterSkillBase.CanUseExtra. Same defensive-guard spirit as
    // ChihayaSkill/BijouSkill's own CanUseExtra overrides.
    protected override bool CanUseExtra()
    {
        return !owner.IsHeadBombActive;
    }

    protected override bool Activate()
    {
        if (owner.IsHeadBombActive) return false; // head's already out there
        owner.BeginHeadBomb(headBombPrefab, detonateDelay);
        return true;
    }
}
}
