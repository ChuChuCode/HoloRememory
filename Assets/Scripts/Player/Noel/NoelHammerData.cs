using UnityEngine;

namespace HR.Object.Player{
[CreateAssetMenu(fileName = "Noel_HammerSwing", menuName = "HoloBomber/Skill/Noel Hammer Swing")]
public class NoelHammerData : SkillData
{
    [Tooltip("How many cells forward the swing reaches - each one is judged independently.")]
    public int Range = 3;
    [Tooltip("How long a hit enemy character (not riding a mount) is slowed for.")]
    public float SlowDuration = 1f;
}
}
