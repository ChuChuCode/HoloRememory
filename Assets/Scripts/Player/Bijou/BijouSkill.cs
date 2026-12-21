using UnityEngine;

namespace HR.Object.Player{
// Moai Transformation: Koseki Bijou (a stone/Moai-themed character) hops up
// and turns into a Moai statue for a fixed duration, fully immune and unable
// to move, then automatically turns back - a defensive ultimate rather than
// an offensive one, which is why it's gated by Cooldown (see
// Bijou_MoaiForm.asset's ResourceType) instead of SP like most other P0
// skills - a single long-recharge "oh no" button fits a flat timer better
// than a bar that could otherwise be saved up and double-tapped.
//
// All of the actual transform/immunity/lock logic lives on CharacterBase
// itself (BeginMoaiForm/MoaiFormLockRoutine/ShowMoaiVisual) rather than here,
// same shape as Chihaya's Brake Failure reusing CharacterBase.
// BeginRunawayCharge for its own movement-override machinery - this skill is
// just the trigger.
public class BijouSkill : CharacterSkillBase
{
    [Tooltip("How long the Moai form lasts, in seconds - also how long the bomb immunity and movement lock last.")]
    [SerializeField] float formDuration = 3f;

    // Mirrors Activate()'s own guard below, without the side effect - see
    // CharacterSkillBase.CanUseExtra. Already redundant in practice (Cost
    // below is the cooldown in seconds and is longer than formDuration, so
    // IsSkillReady alone already blocks a re-trigger mid-form) but kept
    // anyway in case either value is ever retuned past that assumption -
    // same defensive-guard spirit as ChihayaSkill.CanUseExtra.
    protected override bool CanUseExtra()
    {
        return !owner.IsMoaiForm;
    }

    protected override bool Activate()
    {
        if (owner.IsMoaiForm) return false; // already a statue - one at a time
        owner.BeginMoaiForm(formDuration);
        return true;
    }
}
}
