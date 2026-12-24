using UnityEngine;

namespace HR.Object.Player{
[CreateAssetMenu(fileName = "Kiara_FireWall", menuName = "HoloBomber/Skill/Kiara Fire Wall")]
public class KiaraFireWallData : SkillData
{
    [Tooltip("How long each ignited Fire Wall tile lasts before it goes out on its own.")]
    public float FireWallDuration = 3f;
}
}
