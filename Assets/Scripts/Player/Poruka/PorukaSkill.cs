using UnityEngine;

namespace HR.Object.Player{
// Omaru Poruka's "Balance Ball Charge": circus-ball themed version of
// Chihaya's Brake Failure - mounts up and charges forward, boosted over
// time instead of up front, and never stops on its own. All of the actual
// movement-override/collision-ending logic lives on CharacterBase itself
// (BeginBallCharge/EndBallCharge/CheckBallCharge), exactly like Chihaya's
// own skill - this component is just the trigger plus the one prefab
// CharacterBase needs but shouldn't carry as a field of its own (the
// instant, zero-fuse "ball exploded against a wall" bomb - see
// CharacterBase.CmdBallChargeHitWall), same reasoning as BeginHeadBomb
// taking its own prefab as a parameter instead.
public class PorukaSkill : CharacterSkillBase
{
    [Tooltip("Placeholder circus-ball tint (see CharacterBase.ShowBallChargeVisual) - a plain sphere standing in for a real balance-ball model/animation. Omaru Poruka's own red.")]
    [SerializeField] Color ballColor = new Color(0.8f, 0.12f, 0.12f);
    [Tooltip("Instant, zero-fuse bomb spawned right under her feet if the ride ends by hitting a wall/destructible (see CharacterBase.CmdBallChargeHitWall) - NOT used when it ends by ramming a bomb (that bomb detonates itself instead) or passing over a character (the ride just continues).")]
    [SerializeField] GameObject ballExplosionPrefab;

    // Mirrors Activate()'s own guard below, without the side effect - see
    // CharacterSkillBase.CanUseExtra. Already-riding shouldn't be
    // re-triggerable - it'd waste the cooldown for no effect and restart
    // the mount-stagger hop/lock mid-ride (see
    // CharacterBase.TargetApplyBallChargeStagger) as if the ride had just
    // begun again.
    protected override bool CanUseExtra()
    {
        return !owner.IsOnBallCharge;
    }

    protected override bool Activate()
    {
        if (owner.IsOnBallCharge) return false; // already on the ball - one at a time
        owner.BeginBallCharge(ballExplosionPrefab, ballColor);
        return true;
    }
}
}
