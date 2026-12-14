namespace HR.Object.Player{
// Sandbox's default starting character has no real skill of its own - just
// bomb + movement, a blank baseline to swap away from via the in-sandbox
// character panel (see SandboxPanelController). CharacterBase still
// [RequireComponent(typeof(CharacterSkillBase))]'s something, so this is
// that something: Activate() always no-ops (costs nothing, does nothing).
public class DebugNoSkill : CharacterSkillBase
{
    protected override bool Activate() => false;
}
}
