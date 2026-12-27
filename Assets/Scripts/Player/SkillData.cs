using UnityEngine;

namespace HR.Object.Player{
// How a skill is gated - see CharacterSkillBase.IsSkillReady/ActivateAfterWindUp.
public enum SkillResourceType
{
    // Spends SP (Cost) on use, passively regenerates over time (RegenAmount/
    // RegenInterval) - the original system, for a skill meant to be used
    // repeatedly as SP allows.
    SkillPoint,
    // No SP at all - just a flat timer (CooldownSeconds) from the moment
    // it's used until it's usable again. For a skill strong or persistent/
    // duration-based enough that SP's "use it whenever you've saved enough"
    // model doesn't fit well - a plain "wait N seconds" instead.
    Cooldown,
}

// Base data for a character's active skill.
public class SkillData : ScriptableObject
{
    public string SkillName;
    [Tooltip("Shown on the Lobby character-detail preview and the in-match skill HUD.")]
    public Sprite SkillIcon;
    [TextArea]
    [Tooltip("Shown on the local player's skill HUD - what the skill actually does.")]
    public string Description;
    [Tooltip("How this skill is gated - SkillPoint (spends/regenerates SP, the fields below) or Cooldown (Cost doubles as the cooldown in seconds, no SP at all).")]
    public SkillResourceType ResourceType = SkillResourceType.SkillPoint;
    [Tooltip("SkillPoint only. Bar size, in SP units (displayed as current/MaxEnergy, e.g. 10/10). Same bar for every character - only Cost below actually differs per skill.")]
    public float MaxEnergy = 10f;
    [Tooltip("SkillPoint: SP required to activate this skill - spent on use, not a full-bar reset. Defaults to MaxEnergy (needs a full bar) until tuned per skill.\nCooldown: seconds from using this skill until it's usable again - no SP involved at all.")]
    public float Cost = 10f;
    [Tooltip("SkillPoint only. SP regenerated per RegenInterval - 1 (10% of a 10-unit bar) every 3s by default, so a full refill from empty takes 30s.")]
    public float RegenAmount = 1f;
    [Tooltip("SkillPoint only. Seconds between each passive SP regen tick.")]
    public float RegenInterval = 3f;
    [Tooltip("Delay between activating the skill and it actually happening - during this window CharacterSkillBase.OnWindUpStarted fires once (see Usada Pekora's bazooka). 0 (instant) for every other skill.")]
    public float WindUpTime = 0f;
}
}
