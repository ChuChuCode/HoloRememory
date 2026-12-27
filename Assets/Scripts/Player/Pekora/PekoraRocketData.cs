using UnityEngine;

namespace HR.Object.Player{
[CreateAssetMenu(fileName = "Pekora_Bazooka", menuName = "HoloBomber/Skill/Pekora Bazooka")]
public class PekoraRocketData : SkillData
{
    [Tooltip("How fast the fired rocket travels across the grid, in world units/second.")]
    public float RocketSpeed = 11f;
    [Tooltip("How long the rocket sits armed (fuse) once it actually stops, before it explodes - NOT how long it takes to fly there.")]
    public float ArmDelay = 0.6f;
    [Tooltip("Blast radius (in cells) of the rocket's explosion once armed - same meaning as a normal bomb's BombPower.")]
    public int RocketPower = 2;
}
}
