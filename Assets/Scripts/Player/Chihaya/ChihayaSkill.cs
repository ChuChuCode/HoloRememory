using UnityEngine;

namespace HR.Object.Player{
// Brake Failure: Rindo Chihaya is a self-proclaimed "300 horsepower driver"
// with a racing/driving theme (her own car "Fugutarou") - this skill floors
// it and the brakes just don't work any more. Mounts up and charges forward
// in whatever direction the caster is currently facing, boosted speed, and
// never stops on its own - direction keys still steer it (see
// CharacterBase.CharacterMove, unchanged), but releasing input no longer
// actually stops (see OnMovementCancelled). Only ends when it hits
// something solid or another character (CharacterBase.CheckRunawayCharge) -
// deliberately NOT when passing over a Bush, since GridManager.IsOccupied
// already treats Bush as passable terrain, same as everywhere else that
// walks the grid.
//
// All of the actual movement-override/collision-ending logic lives on
// CharacterBase itself (BeginRunawayCharge/EndRunawayCharge/
// CheckRunawayCharge) rather than here, since it has to reach into
// FixedUpdate/moveVector/OnMovementCancelled directly - this skill is just
// the trigger, same shape as Effect_AbsoluteChaos reusing
// CharacterBase.ApplyDiceHaste.
public class ChihayaSkill : CharacterSkillBase
{
    [Tooltip("Placeholder car-visual tint (see CharacterBase.ShowRunawayChargeVisual) - a plain box standing in for a real car model/animation.")]
    [SerializeField] Color carColor = new Color(0.216f, 0.729f, 0.729f); // Chihaya's own teal

    // Mirrors Activate()'s own guard below, without the side effect - see
    // CharacterSkillBase.CanUseExtra. Already-charging shouldn't be
    // re-triggerable - it'd waste SP for no effect and restart the
    // mount-stagger hop/lock mid-charge (see
    // CharacterBase.TargetApplyRunawayChargeStagger) as if the charge had
    // just begun again.
    protected override bool CanUseExtra()
    {
        return !owner.IsOnRunawayCharge;
    }

    protected override bool Activate()
    {
        if (owner.IsOnRunawayCharge) return false; // already on the car - one at a time
        owner.BeginRunawayCharge(carColor);
        return true;
    }
}
}
