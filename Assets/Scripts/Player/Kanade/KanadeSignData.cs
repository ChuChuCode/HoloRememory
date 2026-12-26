using UnityEngine;

namespace HR.Object.Player{
[CreateAssetMenu(fileName = "Kanade_MondaySign", menuName = "HoloBomber/Skill/Kanade Monday Sign")]
public class KanadeSignData : SkillData
{
    [Tooltip("How long Kanade is fully immune while her sign is raised - ends early (see KanadeSkill.OnShieldBroken) if a blast actually reaches her during this window.")]
    public float ShieldDuration = 2f;
}
}
