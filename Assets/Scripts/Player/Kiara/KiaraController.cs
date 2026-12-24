namespace HR.Object.Player{
public class KiaraController : CharacterBase
{
    protected override void Passive()
    {
        // Takanashi Kiara's only P0 mechanic is her active Fire Wall skill
        // (KiaraSkill) - passing through her own fire is an always-on
        // passive handled by CanPassFireWalls below, not per-frame logic.
    }

    // The one character who can walk through a Fire Wall - see
    // CharacterBase.OnCollisionEnter, which special-cases FireWallBlock the
    // same Physics.IgnoreCollision way it already does DestructibleBlock/
    // BombBase for the Wall Pass/Bomb Pass items, just always-on instead of
    // granted by a pickup.
    protected override bool CanPassFireWalls => true;
}
}
