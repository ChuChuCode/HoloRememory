using System.Collections;
using UnityEngine;
using Mirror;
using HR.UI;
using HR.Story;

namespace HR.Object.Player{
// Base for every character's active skill. Gated by SP, which passively
// regenerates continuously (every server frame, see Update()) instead of
// being granted by outside actions - once there's enough for this skill's
// Cost, the owning player's Skill input triggers Activate() and Cost (not
// the whole bar) is spent. Per-character skills subclass this and override
// Activate().
//
// TODO(HUD icon): SkillData still has no icon field, only Description
// (shown via SkillEnergyUI.SetSkillInfo) - deferred until that art exists
// (see GameHUDManager/LocalPlayerHUD).
//
// TODO(SP items, not started): proposed items discussed with user -
//   1. Instant SP refill - trivial, AddSkillEnergy(amount) is already
//      public; an item pickup just calls
//      character.SkillComponent.AddSkillEnergy(N) server-side.
//   2. Temporary faster regen - needs a runtime regenRateMultiplier field
//      here (Update() would multiply the per-second rate by it), plus a
//      timer to revert it - same "temporary buff + timer" shape as
//      CharacterBase's mountSpeedModifier/isBombImmune.
public abstract class CharacterSkillBase : NetworkBehaviour
{
    [SerializeField] protected SkillData data;

    // Unlike bombAmount/bombPower (which the owning client mutates itself
    // via client-side prediction before the Command even runs), every write
    // to this happens server-side only (Update/CmdActivate) - with no
    // SyncVar, a remote (non-host) client's own copy of this field would
    // just stay 0 forever and never reflect its own SP.
    [SyncVar(hook = nameof(OnSkillEnergyChanged))]
    protected float skillEnergy = 0f;
    public float SkillEnergy => skillEnergy;
    public float MaxSkillEnergy => data != null ? data.MaxEnergy : 10f;
    public float Cost => data != null ? data.Cost : MaxSkillEnergy;
    // Cooldown-type skills never touch skillEnergy at all - gated purely by
    // Time.time vs cooldownReadyTime instead. SyncVar for the same reason
    // skillEnergy is: a remote (non-host) client's own copy would otherwise
    // never reflect when this actually clears.
    [SyncVar] protected float cooldownReadyTime = 0f;
    bool IsCooldownType => data != null && data.ResourceType == SkillResourceType.Cooldown;
    public bool IsSkillReady => IsCooldownType ? Time.time >= cooldownReadyTime : skillEnergy >= Cost;
    // Solo Mode tutorial-trigger flag (see LevelEventTrigger.UsedSkill) -
    // read via CharacterBase.SkillComponent.TutorialUsedSkill.
    [SyncVar] public bool TutorialUsedSkill;

    protected CharacterBase owner;
    protected virtual void Awake()
    {
        owner = GetComponent<CharacterBase>();
    }
    void Start()
    {
        // SyncVar hooks only fire on change - push the resting 0/Max state
        // once up front so the HUD bar isn't just blank until the first
        // regen tick. A Cooldown-type skill has no SyncVar hook to piggyback
        // on at all (see LateUpdate below), so this just seeds the bar as
        // "fully ready" - Cost/Cost (Cost doubles as the cooldown duration
        // in seconds for this resource type).
        if (!isLocalPlayer) return;
        float barMax = IsCooldownType ? Cost : MaxSkillEnergy;
        float barCurrent = IsCooldownType ? barMax : skillEnergy;
        SkillEnergyUI.instance?.InitSkillEnergy(barCurrent, barMax);
        SkillEnergyUI.instance?.SetSkillInfo(
            data != null ? data.SkillName : "",
            data != null ? data.Description : "",
            data != null ? data.SkillIcon : null);
    }
    // Passive SP regen - continuous, not stepped: adds a per-second rate
    // (RegenAmount/RegenInterval) scaled by deltaTime every frame, instead
    // of a lump sum every few seconds, so the HUD bar fills smoothly rather
    // than jumping in visible steps. Held off entirely during the
    // match-start lock (owner.isInputLocked) - nothing should be building
    // up before the match has actually started. Runs regardless of
    // isDead/respawn once unlocked (SP already persists across respawn,
    // same as before this rework), and just naturally stops growing once
    // AddSkillEnergy's own clamp hits MaxSkillEnergy - no need to gate
    // that here. Cooldown-type skills skip this entirely - no SP to regen.
    // Virtual so a subclass that needs its own per-frame logic (Noel's
    // aim-highlight refresh) can override this and call base.Update() -
    // Unity only ever invokes the most-derived Update() declared on a
    // component, so a plain (non-override) Update() in a subclass would
    // silently hide this one entirely instead of running alongside it.
    [ServerCallback]
    protected virtual void Update()
    {
        if (data == null || IsCooldownType || data.RegenInterval <= 0f) return;
        if (owner != null && owner.isInputLocked) return;
        AddSkillEnergy((data.RegenAmount / data.RegenInterval) * Time.deltaTime);
    }
    void OnSkillEnergyChanged(float oldValue, float newValue)
    {
        if (!isLocalPlayer) return;
        SkillEnergyUI.instance?.UpdateSkillEnergy(newValue);
    }
    // Local-only HUD feedback for a Cooldown-type skill - same Bar widget
    // the SP version uses (SkillEnergyUI.EnergyBar), just fed time-until-
    // ready instead of SP, since there's no "value changed" SyncVar hook to
    // piggyback on the way OnSkillEnergyChanged does for SP.
    void LateUpdate()
    {
        if (!isLocalPlayer || !IsCooldownType) return;
        float remaining = Mathf.Max(0f, cooldownReadyTime - Time.time);
        SkillEnergyUI.instance?.UpdateSkillEnergy(Cost - remaining);
    }

    // Server-only, clamped to MaxSkillEnergy. Called every frame by this
    // component's own Update() now for passive regen - kept public so an
    // item/future mechanic can still grant a burst of SP on top of that.
    [Server]
    public void AddSkillEnergy(float amount)
    {
        skillEnergy = Mathf.Min(skillEnergy + amount, MaxSkillEnergy);
    }

    // Sandbox testing shortcut (see CharacterBase.CmdDebugRefillSkill,
    // which already gates this on SandboxModeActive before calling here) -
    // instantly ready regardless of resource type, instead of waiting out
    // the real regen/cooldown.
    [Server]
    public void DebugRefill()
    {
        skillEnergy = MaxSkillEnergy;
        cooldownReadyTime = Time.time;
    }

    // Per-character extra condition for actually using the skill right now
    // (a valid target, something to act on, etc.) - separate from
    // IsSkillReady, which only checks SP. Read-only, no side effects, so
    // it's safe for UI to poll every frame (e.g. to grey out the skill
    // icon when there's nothing to use it on). Defaults to true for skills
    // with no extra condition beyond having enough SP - override per
    // character to mirror whatever Activate() itself checks before acting.
    protected virtual bool CanUseExtra() => true;

    // What UI should actually check to decide bright vs. greyed-out - both
    // gates combined. Also the real, server-authoritative gate CmdActivate
    // uses below, not just a cosmetic hint.
    public bool CanUse => IsSkillReady && CanUseExtra();

    // Called from CharacterBase's Skill input binding (owning client only).
    // Virtual so a skill with its own two-stage aim/confirm flow (e.g.
    // Noel's hammer swing) can intercept the Skill button entirely instead
    // of always going straight to CmdActivate.
    public virtual void TryActivate()
    {
        if (!isOwned) return;
        CmdActivate();
    }

    // Set true by a skill that enters a multi-step aim state instead of
    // acting immediately (see NoelSkill) - read by CharacterBase so the
    // Bomb button can be reinterpreted as "cancel aim" while this is true.
    // False/no-op for every other skill, which never sets it.
    public bool IsAiming { get; protected set; }
    public virtual void CancelAim()
    {
        IsAiming = false;
    }

    [Command]
    protected void CmdActivate()
    {
        if (!CanUse) return;
        // Match-start countdown / match-over lock (Network_Manager sets
        // this on owner, not on this component) - server-authoritative
        // check, doesn't rely on the client having honored it.
        if (owner != null && owner.isInputLocked) return;
        // Solo Mode tutorial beats (see LevelEvent.SetsInputRestriction) -
        // skill use isn't part of either restricted mode, so it's blocked
        // under both, only allowed once the restriction clears back to None.
        if (owner != null && owner.InputRestriction != TutorialInputRestriction.None) return;
        StartCoroutine(ActivateAfterWindUp());
    }
    // WindUpTime is 0 (resolves immediately) for every skill except Usada
    // Pekora's bazooka - see OnWindUpStarted for the actual wind-up pose/lock.
    IEnumerator ActivateAfterWindUp()
    {
        float windUpTime = data != null ? data.WindUpTime : 0f;
        if (windUpTime > 0f)
        {
            OnWindUpStarted();
            yield return new WaitForSeconds(windUpTime);
        }

        // The resource is only spent if the skill actually happened - e.g.
        // Korone's Jump can be aimed at a blocked cell, and a wasted attempt
        // like that shouldn't cost anything.
        if (Activate())
        {
            if (IsCooldownType)
            {
                cooldownReadyTime = Time.time + Cost;
            }
            else
            {
                // Spends just Cost, not the whole bar - any leftover keeps
                // counting toward the next activation.
                skillEnergy = Mathf.Max(0f, skillEnergy - Cost);
            }
            // Solo Mode tutorial-trigger flag (see LevelEventTrigger.
            // UsedSkill) - set once and never cleared, only on an actual
            // (non-wasted) activation. Already server-side here, no Command
            // round-trip needed.
            TutorialUsedSkill = true;
        }
    }
    // The actual skill effect - implemented per character. Runs server-side
    // (called from CmdActivate). Return true if it actually happened (energy
    // gets spent), false to no-op the attempt for free.
    protected abstract bool Activate();

    // Called once, right as a nonzero WindUpTime actually starts counting
    // down - e.g. Usada Pekora raising her bazooka and holding completely
    // still/facing-locked for the whole windup instead of only reacting once
    // Activate() itself finally runs a second later. Empty default; every
    // other skill's WindUpTime is still 0, so this never fires for them.
    protected virtual void OnWindUpStarted() { }

    // Called the instant a shield this character granted itself (see
    // CharacterBase.BeginShield) absorbs a hit instead of letting it through -
    // e.g. Kanade's Monday Sign flying out of her hands. Empty default; only
    // a skill that calls BeginShield needs to override this.
    public virtual void OnShieldBroken() { }

    // Called once from CharacterBase.ResetMovementStatesOnDeath (shared by
    // every death path, including Sudden Death) - any lingering state a
    // skill left behind beyond its own SP/cooldown (e.g. Kanade's unclaimed
    // dropped sign) should never survive past a death. Empty default; most
    // skills have nothing extra to clear here.
    public virtual void OnOwnerDied() { }

}

}
