using UnityEngine;

namespace HR.Object.Player{
// Smoke Field: Tokoyami Towa's own Apex Legends main is Bangalore - this
// borrows her smoke grenade/Rolling Thunder (drop a patch of smoke that
// hides whoever's standing in it) plus a nod to her passive Double Time
// (briefly faster while exposed). Fires instantly, no aim/lock - unlike
// Chihaya/Bijou/Ollie's skills this is fire-and-forget: nothing on
// CharacterBase needs to track an "active" state afterward, so there's no
// CanUseExtra override here (SP/cooldown alone already gates re-use).
//
// The actual area/hide logic lives on the spawned SmokeField object itself
// (reusing CharacterBase.SetHiddenInBush, same team-relative visibility as
// standing in a real Bush) rather than here - this skill is just the
// trigger plus the self speed boost, same shape as Ollie's Head Bomb
// reusing CharacterBase.BeginHeadBomb.
public class TowaSkill : CharacterSkillBase
{
    [SerializeField] GameObject smokeFieldPrefab;
    [Tooltip("How long the smoke stays out before it clears itself and reveals anyone still inside.")]
    [SerializeField] float fieldDuration = 6f;
    [Tooltip("How long Towa herself moves faster for right after dropping the smoke.")]
    [SerializeField] float hasteDuration = 1.5f;

    protected override bool Activate()
    {
        owner.BeginSmokeField(smokeFieldPrefab, fieldDuration, hasteDuration);
        return true;
    }
}
}
