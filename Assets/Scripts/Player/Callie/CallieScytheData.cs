using UnityEngine;

namespace HR.Object.Player{
[CreateAssetMenu(fileName = "Callie_ScytheSwing", menuName = "HoloBomber/Skill/Callie Scythe Swing")]
public class CallieScytheData : SkillData
{
    [Tooltip("How long Callie's own swing animation/hitstun lasts - she can't move or act again until this elapses.")]
    public float SwingDuration = 1f;
    [Tooltip("How long a hit player's knockback slide (or, if blocked, their hitstun-only freeze) lasts.")]
    public float KnockbackDuration = 0.5f;
}
}
