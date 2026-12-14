namespace HR.Object.Minions{
// Debug sandbox test target - placed via CharacterBase.CmdPlaceSandboxObject.
// A Minion in every other respect (already hittable via Minion_List by
// ExplosionSegment/LingeringFire, and now NoelSkill/BotanSkill/FallingBlock
// too), except it never wanders off and never actually dies - it just heals
// back to full instead, so repeated skill tests always have the same target
// sitting in the same place.
public class Dummy : Minion
{
    public override void BeginWandering()
    {
        // Intentionally does nothing - a test dummy stays exactly where it
        // was placed.
    }

    protected override void OnHealthDepleted()
    {
        // Never actually dies (skips Minion's own lives-then-Death chain
        // entirely) - a hit should read as "confirmed", not "destroyed".
        InitialHealth();
    }
}
}
