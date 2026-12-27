using UnityEngine;
using UnityEngine.AI;
using UnityEngine.EventSystems;
using HR.UI;
using HR.Network.Game;
using HR.Global;
using System.Collections;
using UnityEngine.VFX;
using Mirror;
using HR.Network;
using static UnityEngine.InputSystem.InputAction;
using HR.Object.Skill;
using HR.Map;
using HR.Network.Select;
using HR.Story;
using HR.Save;
using HR.Object.Minions;

namespace HR.Object.Player{
// [RequireComponent(typeof(NavMeshAgent))]
[RequireComponent(typeof(CharacterSkillBase))]
[RequireComponent(typeof(Outline))]
[RequireComponent(typeof(Rigidbody))]
public abstract class CharacterBase: Health
{
    // TODO(placeholder visuals): every skill-driven visual on this class that
    // builds its own shape at runtime (GameObject.CreatePrimitive/
    // ProceduralShapes.ApplyColor) instead of referencing a real authored
    // model - ShowRunawayChargeVisual's car box, RpcShowMountVisual's mount
    // shapes, ShowMoaiVisual's statue cylinder - is a stand-in for real
    // per-character/per-mount/per-skill art and animation that doesn't exist
    // yet. Once that art exists, replace each Instantiate/CreatePrimitive
    // call with the real prefab/animation the same way RpcShowMountVisual
    // already does for MountData.VisualPrefab, rather than tinting a plain
    // shape.
    [Header("Animator")]
    [SerializeField] protected Animator animator;
    [SerializeField] protected NetworkAnimator networkAnimator;

    [Header("Image Sprite")]
    public Sprite CharacterImage;

    [Header("Economy")]
    public int ownMoney = 0;

    // [Header("Agent")]
    // public NavMeshAgent agent;
    [Header("Skillbase")]
    protected CharacterSkillBase skillComponent;
    public CharacterSkillBase SkillComponent => skillComponent;

    [Header("Network Parameter")]
    [SyncVar] public int ConnectionID;
    [SyncVar] public int PlayerIdNumber;
    [SyncVar] public ulong PlayerSteamID;
    [SyncVar] public int TeamID;
    [SyncVar] public int CharacterID;
    [SyncVar(hook = nameof(OnPlayerNameChanged))] public string PlayerName;

    [Space(20)]
    [Header("Button Pressed Zone")]
    [Space(20)]

    [Header("Move Target")]
    [Tooltip("Particle that show move target")]
    [SerializeField] protected ParticleSystem Target_Particle;
    public Vector3 mouseProject;

    [Header("Lives (set from the active GameModeConfig at spawn)")]
    [SyncVar(hook = nameof(OnLivesChanged))] public int lives = 1;
    [SerializeField] float respawnDelay = 3f;
    [SyncVar(hook = nameof(OnWaitingToRespawnChanged))] bool isWaitingToRespawn;
    // Read by Network_Manager.IsEventTriggered (LevelEventTrigger.
    // PlayerRespawning) - lets a solo level react to "the player just burned
    // a life and is about to respawn" without needing a Tutorial* flag of
    // its own.
    public bool IsWaitingToRespawn => isWaitingToRespawn;
    // Match-flow lock (start-of-match countdown, match-over) - separate
    // from isSkillLocked (a short self-clearing movement lock tied to an
    // in-progress skill animation/mount hop). Set/cleared by Network_Manager,
    // not by anything on this class itself. Defaults locked so there's no
    // window to act before Network_Manager explicitly arms the countdown.
    [SyncVar] public bool isInputLocked = true;
    // Solo Mode tutorial beats only (see LevelEvent.SetsInputRestriction) -
    // narrows what's allowed WITHOUT a full isInputLocked freeze, e.g.
    // "only moving works right now" while still letting the player walk
    // over to where a bomb is supposed to go. None for every non-tutorial
    // level/game mode - never set outside Network_Manager.FireLevelEvent.
    [SyncVar] public TutorialInputRestriction InputRestriction;

    [Header("Status")]
    public float moveSpeed;
    [SerializeField] float maxMoveSpeed = 10f;
    // Current is spent on placement, refunded when that specific bomb
    // explodes (see RefundBomb) - Max only grows from a BombCount item
    // pickup (see AddBombCount) and is the "how many total" HUD denominator.
    public int bombAmount;
    public int maxBombAmount = 1;
    public int bombPower = 1;
    // Permanent for the rest of the match, same as bombAmount/bombPower/
    // moveSpeed above - granted by WallPassItem/BombPassItem and read only
    // by this same character's own OnCollisionEnter below, so (like those
    // three) it isn't a SyncVar; TargetSyncPassBuffs mirrors how they reach
    // a non-host owning client. "Wall" here means Destructible blocks only
    // (the bombable kind) - Wall/Pushable stay solid regardless.
    public bool canPassWalls;
    public bool canPassBombs;
    // Set once in Awake, before anything can touch moveSpeed/bombPower/
    // maxBombAmount - see their own use in CmdDebugFullReset.
    float baseMoveSpeed;
    int baseBombPower;
    int baseMaxBombAmount;
    int baseMaxHealth;
    [SerializeField] protected BombBase Bomb_Prefab;
    // Set by Miko's Blaze skill (see MikoSkill.Activate) - EVERY bomb THIS
    // character places before Time.time reaches bombFireExpiryTime leaves
    // lingering fire behind when it explodes (see
    // BombBase.SetLeavesLingeringFire), not just the first one placed -
    // a window, not a one-shot flag. -1 (the default) never passes the
    // Time.time check in CmdSpawnBomb.
    [HideInInspector] public float bombFireExpiryTime = -1f;
    [HideInInspector] public float bombFireLingerDuration;
    [HideInInspector] public float bombFireTickInterval;
    bool isHoldingBomb;
    float holdStartTime;
    [SerializeField] float autoBombHoldThreshold = 0.15f; // a quick tap released before this never auto-places, no matter how far it moved
    [SerializeField] float bombPlaceCooldown = 0.05f;
    float nextBombPlaceTime;
    [SerializeField] private Vector2 moveVector;
    [SerializeField] Rigidbody rd;
    // Last non-zero move direction, snapped to a grid cardinal axis - lets
    // skills (e.g. Korone's Jump) know which way to act without a separate
    // facing/rotation system.
    Vector2Int facingDir = Vector2Int.down;
    public Vector2Int FacingDir => facingDir;

    // How long this client has been holding movement into an adjacent
    // PushableBlock - purely a local "when to actually ask the server"
    // timer (see CheckPushableBlock), not authoritative; the server
    // re-validates adjacency/occupancy itself before actually moving
    // anything (CmdTryPushBlock).
    float pushChargeElapsed;
    Vector2Int pushChargeDirection;
    // Guards CmdTryPushBlock so holding the direction keeps sending at most
    // one request, not one every FixedUpdate tick - cleared the instant the
    // charge resets (direction changed, let go, or no longer facing a
    // pushable cell).
    bool pushRequestSent;

    [Header("Debuff")]
    [SerializeField] float debuffDuration = 10f;
    [Tooltip("The character's own visible body mesh(es) - flashed while a debuff is active so everyone (not just the affected player) can see it. Not the GridHighlight or Outline - just the colored body. The rigged model splits the body across multiple renderers, so this needs every one of them, not just one.")]
    [SerializeField] Renderer[] bodyRenderers;
    [SerializeField] Color debuffFlashColor = Color.white;
    [SerializeField] float debuffFlashInterval = 0.15f;
    bool forcedAutoBomb;
    bool controlsReversed;
    Coroutine forceAutoBombRoutine;
    Coroutine reverseControlsRoutine;
    Coroutine debuffFlashRoutine;
    Color[] bodyOriginalColors;
    bool bodyColorCaptured;
    bool isSkillLocked;
    // Forces facingDir (and the visible body rotation) to a fixed direction,
    // ignoring movement input entirely, until released - e.g. Kanade's
    // Monday Sign, which should always face forward while raised regardless
    // of which way movement is held. Separate from isSkillLocked, which only
    // stops her from actually moving - CharacterMove still updates facingDir
    // off raw input even while isSkillLocked (that's what lets Callie/Noel
    // turn in place during their own aim lock), so a skill that also needs
    // facing itself pinned needs this instead.
    bool isFacingForced;

    [Header("Bush")]
    // Server-authoritative (see BushBlock.OnTriggerEnter/Exit) - set here
    // and replicated via the hook below, rather than each client deciding
    // for itself, so a laggy/cheating client can't fake staying visible.
    [SyncVar(hook = nameof(OnHiddenInBushChanged))] bool isHiddenInBush;

    // A mount absorbs the next bomb hit instead of costing a life - see
    // HealthDamage/Dismount. currentMount is the server's own authoritative
    // copy (used for the CanPickupItems gate and to decide what Dismount
    // does); mountSpeedModifier is a client-local mirror of just the one
    // value FixedUpdate actually needs, pushed over by TargetApplyMount
    // since movement is client-authoritative.
    [Header("Mount")]
    [SerializeField] float mountStaggerDuration = 0.5f;
    [Tooltip("Peak height of the placeholder hop played on mounting/getting knocked off - same arc shape as Korone's Jump, just standing in for a real animation.")]
    [SerializeField] float mountHopHeight = 0.4f;
    [Tooltip("How much higher the character sits once mounted - placeholder for actually raising the model onto a mount, since there's no sit animation yet.")]
    [SerializeField] float mountRideHeight = 0.3f;
    MountData currentMount;
    float mountSpeedModifier;
    // Miko's Blaze lava - set/cleared by LingeringFire.Update() purely off
    // "is this character standing in my cell right now" each tick, so it's
    // always exactly in sync with actual contact: stepping off (or the fire
    // itself expiring/being destroyed - see LingeringFire.OnDestroy) clears
    // it immediately, never a timed debuff that outlives the fire. SyncVar
    // so the OWNING client (who actually applies EffectiveMoveSpeed in its
    // own FixedUpdate - movement is client-authoritative) sees it, even
    // though the server is what decides it via LingeringFire's grid check.
    [SyncVar] bool isSlowedByLava;
    [SerializeField] float lavaSlowMultiplier = 0.5f;
    public void SetSlowedByLava(bool slowed)
    {
        isSlowedByLava = slowed;
    }
    // Noel's hammer swing: unlike the lava case above (continuous contact,
    // cleared the instant contact ends), this is a one-shot timed debuff -
    // same "set true, wait, set false" shape as forcedAutoBomb/
    // controlsReversed below, just feeding EffectiveMoveSpeed instead.
    [SyncVar] bool isSlowedByHammer;
    [SerializeField] float hammerSlowMultiplier = 0.5f;
    Coroutine hammerSlowRoutine;
    // Bae's "Absolute Chaos" dice-roll result: same one-shot timed-buff
    // shape as isSlowedByHammer above, just a multiplier greater than 1
    // instead of less - stacks with a slow multiplicatively rather than
    // cancelling it outright (e.g. a 0.5x slow and a 1.5x haste together
    // nets 0.75x, not 1x) - discussed with user, kept this way to reuse the
    // existing multiplier chain instead of reworking lava/hammer's own
    // tuned values into an additive system just for this.
    [SyncVar] bool isHastedByDice;
    [SerializeField] float diceHasteMultiplier = 1.5f;
    Coroutine diceHasteRoutine;
    [Server]
    public void ApplyDiceHaste(float duration)
    {
        if (diceHasteRoutine != null) StopCoroutine(diceHasteRoutine);
        diceHasteRoutine = StartCoroutine(DiceHasteRoutine(duration));
    }
    IEnumerator DiceHasteRoutine(float duration)
    {
        isHastedByDice = true;
        yield return new WaitForSeconds(duration);
        isHastedByDice = false;
        diceHasteRoutine = null;
    }
    // Towa's "Smoke Field": a brief speed boost the instant it's dropped - a
    // nod to her own Apex main Bangalore's passive "Double Time" (faster
    // while exposed/under fire) - same one-shot timed-buff shape as
    // isHastedByDice above.
    [SyncVar] bool isHastedBySmoke;
    [SerializeField] float smokeHasteMultiplier = 1.3f;
    Coroutine smokeHasteRoutine;
    [Server]
    public void ApplySmokeHaste(float duration)
    {
        if (smokeHasteRoutine != null) StopCoroutine(smokeHasteRoutine);
        smokeHasteRoutine = StartCoroutine(SmokeHasteRoutine(duration));
    }
    IEnumerator SmokeHasteRoutine(float duration)
    {
        isHastedBySmoke = true;
        yield return new WaitForSeconds(duration);
        isHastedBySmoke = false;
        smokeHasteRoutine = null;
    }
    // Chihaya's "Brake Failure": a forced-forward charge, steerable (facingDir
    // still responds to input in CharacterMove below, same as always) but
    // never stops on its own - only CheckRunawayCharge's own lookahead below
    // ends it, on hitting anything solid or another character. Movement in
    // this class is already entirely client-authoritative (FixedUpdate only
    // ever runs for isLocalPlayer), so the owning client is the one that
    // notices it's about to hit something and reports that back to the
    // server via CmdEndRunawayCharge - same "detect locally, ask the server
    // to act" shape CheckPushableBlock below already uses for pushing.
    [SyncVar(hook = nameof(OnRunawayChargeChanged))] bool isOnRunawayCharge;
    public bool IsOnRunawayCharge => isOnRunawayCharge;
    // Set right before isOnRunawayCharge flips true - Mirror applies all of
    // a NetworkBehaviour's pending SyncVar changes before firing any of
    // their hooks, so this is already correct by the time
    // OnRunawayChargeChanged runs on a remote peer and builds the visual.
    [SyncVar] Color runawayChargeVisualColor = Color.white;
    [SerializeField] float runawayChargeSpeedMultiplier = 1.8f;
    // Kicks moveVector onto facingDir the instant the charge starts, rather
    // than waiting for the player's next direction input - standing
    // perfectly still when the skill fires should still send it rolling,
    // not sit frozen until a fresh key press. Ending snaps it back to zero;
    // if a direction is still actually held, the input system's own
    // .performed re-fires and restores it almost immediately. The visual
    // half runs for every peer (not just isLocalPlayer) - same "everyone
    // should see this" spirit as the item-mount visual (RpcShowMountVisual)
    // a bit further down, just driven off this SyncVar's own hook instead
    // of a separate Rpc, since both ends (start here, end from
    // CmdEndRunawayCharge below OR anything else that calls
    // EndRunawayCharge) already flow through this one flag either way.
    void OnRunawayChargeChanged(bool oldValue, bool newValue)
    {
        if (isLocalPlayer) moveVector = newValue ? new Vector2(facingDir.x, facingDir.y) : Vector2.zero;
        if (newValue) ShowRunawayChargeVisual();
        else HideRunawayChargeVisual();
    }
    [Server]
    public void BeginRunawayCharge(Color visualColor)
    {
        runawayChargeVisualColor = visualColor;
        isOnRunawayCharge = true;
        TargetApplyRunawayChargeStagger(connectionToClient);
    }
    [Server]
    public void EndRunawayCharge()
    {
        isOnRunawayCharge = false;
        TargetApplyRunawayChargeStagger(connectionToClient);
        // Getting knocked off is never an instant death just because
        // HealthDamage's own isOnRunawayCharge absorb-hit branch no longer
        // applies the instant this flips off - same brief grace a Mount's
        // Dismount always grants regardless of cause, and specifically what
        // lets ramming into and detonating a bomb (CmdEndRunawayCharge
        // below) be survivable instead of a guaranteed self-kill the moment
        // she lands right next to her own blast.
        RestartBombImmune(mountStaggerDuration);
    }
    // Same stagger-lock-then-hop as Mount's own TargetApplyMount - without
    // it, OnRunawayChargeChanged's instant moveVector snap (onto facingDir
    // when starting, back to zero when ending) let the charge begin/end
    // mid-stride with zero felt transition, as if nothing had happened.
    // endYOffset 0 (not +/-mountRideHeight) since the car doesn't actually
    // raise this character's own root the way sitting on a Mount does -
    // same "hop in place" as Korone's Jump/Watame's Bomb Push.
    [TargetRpc]
    void TargetApplyRunawayChargeStagger(NetworkConnection target)
    {
        StartCoroutine(MountStaggerLockRoutine(mountStaggerDuration, 0f));
    }
    [Command]
    void CmdEndRunawayCharge(Vector2Int hitCoord)
    {
        // Ramming it at full speed sets it off right there instead of just
        // bumping to a stop in front of it like any other obstacle - fits a
        // "brakes don't work" reckless-driving skill. Not a free, harmless
        // detonation though: EndRunawayCharge below only grants the normal
        // post-dismount immunity window (mountStaggerDuration), the same
        // brief grace getting knocked off any other way already gets - once
        // that expires, sitting in your own blast still hurts like anyone
        // else's bomb would.
        if (GridManager.Instance.TryGetCell(hitCoord, out GridCell cell) && cell.type == CellType.Bomb)
        {
            BombBase bomb = cell.GetComponent<BombBase>();
            if (bomb != null) bomb.SpawnExplosion();
        }
        EndRunawayCharge();
    }
    GameObject runawayChargeVisualInstance;
    // Placeholder only, same spirit as RpcShowMountVisual - a plain tinted
    // box standing in for a real car model/animation. No collider: this is
    // purely cosmetic and must never itself block/trigger anything, the
    // Rigidbody on this same root already handles all of that.
    void ShowRunawayChargeVisual()
    {
        if (runawayChargeVisualInstance != null) Destroy(runawayChargeVisualInstance);
        runawayChargeVisualInstance = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Destroy(runawayChargeVisualInstance.GetComponent<Collider>());
        runawayChargeVisualInstance.transform.SetParent(transform, false);
        runawayChargeVisualInstance.transform.localPosition = new Vector3(0f, 0.3f, 0f);
        runawayChargeVisualInstance.transform.localScale = new Vector3(1.2f, 0.5f, 1.8f);
        ProceduralShapes.ApplyColor(runawayChargeVisualInstance.GetComponent<Renderer>(), runawayChargeVisualColor);
    }
    void HideRunawayChargeVisual()
    {
        if (runawayChargeVisualInstance != null) Destroy(runawayChargeVisualInstance);
        runawayChargeVisualInstance = null;
    }
    // One cell ahead in facingDir, same spot CheckPushableBlock below already
    // looks at while moving - IsOccupied+IsPlayerAt together is the same
    // "combine both checks yourself" idiom WatameSkill's Bomb Push uses, since
    // neither call alone catches both a real obstacle and a standing
    // character. Bush is deliberately not a stopping condition - IsOccupied
    // already excludes it (see GridManager.IsOccupied's own comment), the
    // same as every other skill that walks the grid.
    void CheckRunawayCharge()
    {
        if (!isOnRunawayCharge) return;
        Vector2Int next = GridManager.Instance.WorldToGrid(transform.position) + facingDir;
        if (GridManager.Instance.IsOccupied(next) || GridManager.Instance.IsPlayerAt(next))
        {
            CmdEndRunawayCharge(next);
        }
    }
    // Koseki Bijou's "Moai Transformation": an ultimate that turns the caster
    // into a stone Moai statue for a few seconds - fully immune to damage
    // (reuses the same isBombImmune/RestartBombImmune a Mount's Dismount
    // already grants, just for the whole duration instead of a brief grace
    // window - ExplosionSegment is the only damage source, and HealthDamage's
    // existing `if (isBombImmune) return false;` already covers this with no
    // extra check needed here) and unable to move (SetSkillLock, same lock
    // MountStaggerLockRoutine below uses) - then automatically reverts on its
    // own timer, unlike Chihaya's charge which only ends on an outside event.
    [SyncVar(hook = nameof(OnMoaiFormChanged))] bool isMoaiForm;
    public bool IsMoaiForm => isMoaiForm;
    Coroutine moaiFormRoutine;
    void OnMoaiFormChanged(bool oldValue, bool newValue)
    {
        if (newValue) ShowMoaiVisual();
        else HideMoaiVisual();
    }
    // Total real time the form actually holds - duration (the hold itself,
    // counting the entry hop below) PLUS one more mountStaggerDuration for
    // the symmetric exit hop (see MoaiFormLockRoutine) - the statue jumps
    // again before turning back, not just snapping back to the character
    // instantly. isBombImmune/isMoaiForm both need to span this whole
    // stretched-out window, not just the original duration, so both hops are
    // just as invincible as the hold in between.
    [Server]
    public void BeginMoaiForm(float duration)
    {
        if (moaiFormRoutine != null) StopCoroutine(moaiFormRoutine);
        float totalDuration = duration + mountStaggerDuration;
        isMoaiForm = true;
        RestartBombImmune(totalDuration);
        TargetApplyMoaiFormLock(connectionToClient, duration);
        moaiFormRoutine = StartCoroutine(EndMoaiFormAfter(totalDuration));
    }
    IEnumerator EndMoaiFormAfter(float totalDuration)
    {
        yield return new WaitForSeconds(totalDuration);
        isMoaiForm = false;
        moaiFormRoutine = null;
    }
    // Movement is client-authoritative, so the lock has to be applied here on
    // the owning client - same split as TargetApplyMount/
    // TargetApplyRunawayChargeStagger. Reuses the same brief hop pop as those
    // two (mountStaggerDuration/mountHopHeight) for both the "lifted up"
    // moment going in AND the matching hop coming back out, holding the lock
    // (and, server-side, isMoaiForm/isBombImmune - see BeginMoaiForm above)
    // for the whole stretch in between with no further transform writes -
    // unlike HopRoutine's own lerp, a statue should snap into place and stay
    // put, not slowly arc through the whole hold.
    [TargetRpc]
    void TargetApplyMoaiFormLock(NetworkConnection target, float duration)
    {
        StartCoroutine(MoaiFormLockRoutine(duration));
    }
    IEnumerator MoaiFormLockRoutine(float duration)
    {
        SetSkillLock(true);
        yield return StartCoroutine(HopRoutine(mountStaggerDuration, 0f));
        float remaining = duration - mountStaggerDuration;
        if (remaining > 0f) yield return new WaitForSeconds(remaining);
        yield return StartCoroutine(HopRoutine(mountStaggerDuration, 0f));
        SetSkillLock(false);
    }
    GameObject moaiVisualInstance;
    [Tooltip("Placeholder Moai-statue tint (see ShowMoaiVisual) - a plain shape standing in for a real statue model.")]
    [SerializeField] Color moaiStoneColor = new Color(0.55f, 0.3f, 0.65f);
    // Placeholder only, same spirit as ShowRunawayChargeVisual/
    // RpcShowMountVisual - a plain tinted shape standing in for a real Moai
    // model/animation. Unlike those two (which add alongside the still-
    // visible character), this one actually replaces it - "becomes a statue"
    // reads as the character itself disappearing, not something extra
    // appearing next to them - so bodyRenderers are hidden for the duration,
    // same direct renderer.enabled toggle OnHiddenInBushChanged already uses.
    void ShowMoaiVisual()
    {
        SetBodyRenderersVisible(false);
        if (moaiVisualInstance != null) Destroy(moaiVisualInstance);
        moaiVisualInstance = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        Destroy(moaiVisualInstance.GetComponent<Collider>());
        moaiVisualInstance.transform.SetParent(transform, false);
        moaiVisualInstance.transform.localPosition = new Vector3(0f, 0.5f, 0f);
        moaiVisualInstance.transform.localScale = new Vector3(0.5f, 0.5f, 0.5f);
        ProceduralShapes.ApplyColor(moaiVisualInstance.GetComponent<Renderer>(), moaiStoneColor);
    }
    void HideMoaiVisual()
    {
        SetBodyRenderersVisible(true);
        if (moaiVisualInstance != null) Destroy(moaiVisualInstance);
        moaiVisualInstance = null;
    }
    void SetBodyRenderersVisible(bool visible)
    {
        if (bodyRenderers == null) return;
        foreach (Renderer renderer in bodyRenderers)
        {
            if (renderer != null) renderer.enabled = visible;
        }
    }
    // Ollie's "Head Bomb": similar shape to Chihaya's Brake Failure
    // (isOnRunawayCharge) - forced-forward, steerable, never stops on its
    // own - but instead of the CHARACTER herself charging, her own body
    // stays locked in place (SetSkillLock, same freeze Mount/Moai above
    // use) while a separate networked bomb object (OllieHeadBomb) launches
    // from her position and does the actual traveling. Movement is still
    // entirely client-authoritative and still driven by THIS object's own
    // moveVector/facingDir (CharacterMove above keeps those updated
    // regardless of lock state, same as every other locked state) -
    // FixedUpdate below just redirects where that velocity actually gets
    // applied: her own Rigidbody normally, the head bomb's Rigidbody while
    // one is active. Unlike isOnRunawayCharge, this never ends itself on
    // hitting a character - only an actual obstacle (see
    // OllieHeadBomb.CheckStop) - and doesn't return control the instant it
    // stops either: it waits out its own ordinary bomb fuse in place first
    // (armed only once it's done moving - see OllieHeadBomb.CmdStopAndArm),
    // same timing a normal placed bomb already uses, and only unlocks once
    // that fuse actually goes off (OllieHeadBomb.SpawnExplosion calls
    // EndHeadBomb below).
    OllieHeadBomb activeHeadBomb;
    public bool IsHeadBombActive => activeHeadBomb != null;
    // True only while the head is still actually flying (not yet stopped/
    // armed) - the window where her own moveVector/facingDir input needs
    // redirecting onto IT instead of her own body (FixedUpdate,
    // OnMovementCancelled, CharacterMove's rotation guard all key off this).
    // False again the instant it stops even though activeHeadBomb itself
    // stays set until the explosion - see ReleaseHeadBombLock below.
    bool IsPilotingHeadBomb => activeHeadBomb != null && !activeHeadBomb.HasStopped;
    [Tooltip("Ollie-only: every Renderer that's part of her head/face (the head mesh AND the separate expression/face mesh are apparently two different renderers, not one - picking a single one by vertical bounds position guessed wrong twice in a row, so this is assigned by hand instead of detected automatically). Open Ollie's prefab, expand her model, click through the renderers under it, and drag each head/face one in here. Left empty for every other character - isHeadHidden is only ever set by Ollie's own Head Bomb skill anyway.")]
    [SerializeField] Renderer[] headRenderers;
    // Synced to every peer (not just the owner) - everyone watching should
    // see her head actually missing while it's out, the same "everyone sees
    // this" spirit as isMoaiForm's own visual hook.
    [SyncVar(hook = nameof(OnHeadHiddenChanged))] bool isHeadHidden;
    void OnHeadHiddenChanged(bool oldValue, bool newValue)
    {
        if (headRenderers == null) return;
        foreach (Renderer renderer in headRenderers)
        {
            if (renderer != null) renderer.enabled = !newValue;
        }
    }
    [Server]
    public void BeginHeadBomb(GameObject headBombPrefab, float fuseDelay)
    {
        if (headBombPrefab == null) return;
        isHeadHidden = true;
        GameObject obj = Instantiate(headBombPrefab, transform.position, Quaternion.identity);
        OllieHeadBomb bomb = obj.GetComponent<OllieHeadBomb>();
        bomb.SetOwner(this);
        bomb.SetPower(bombPower);
        bomb.SetCountsTowardBombLimit(false);
        bomb.SetFuseTime(fuseDelay);
        bomb.Configure(facingDir);
        NetworkServer.Spawn(obj, connectionToClient);
        activeHeadBomb = bomb;
        TargetSetActiveHeadBomb(connectionToClient, bomb);
    }
    // Movement is client-authoritative, so the lock has to be applied here on
    // the owning client - same split as TargetApplyMount/
    // TargetApplyMoaiFormLock (a direct SetSkillLock(true) back in
    // BeginHeadBomb's own [Server] context would only ever take effect on the
    // server's own copy, never reaching the actual owning client except by
    // accident in host mode).
    [TargetRpc]
    void TargetSetActiveHeadBomb(NetworkConnection target, OllieHeadBomb bomb)
    {
        activeHeadBomb = bomb;
        SetSkillLock(true);
        // Same instant-kick as OnRunawayChargeChanged above - standing
        // perfectly still when the skill fires should still send the head
        // bomb rolling off in whatever direction Ollie's already facing, not
        // sit dead still until the next fresh direction key press.
        moveVector = new Vector2(facingDir.x, facingDir.y);
    }
    // Called by OllieHeadBomb.CmdStopAndArm the moment it actually comes to
    // rest and arms its fuse - Ollie gets her own movement back immediately
    // rather than staying frozen for however long the fuse still has left.
    // activeHeadBomb deliberately stays set (not cleared) until it actually
    // explodes - see EndHeadBomb - so a second skill-key tap still reads as
    // "stop it early" (OnSkillStarted) instead of offering to launch a second
    // head in the meantime.
    [Server]
    public void ReleaseHeadBombLock()
    {
        TargetReleaseHeadBombLock(connectionToClient);
    }
    [TargetRpc]
    void TargetReleaseHeadBombLock(NetworkConnection target)
    {
        SetSkillLock(false);
        // Same unconditional stop as OnRunawayChargeChanged's own ending
        // branch - IsPilotingHeadBomb's OnMovementCancelled override had
        // been forcing this onto facingDir the whole flight (that's what
        // "doesn't stop on its own" means), so without resetting it here
        // too she'd immediately walk off in that same stale direction the
        // instant she gets her own movement back, with no key actually held
        // - whether it stopped by hitting something or by the skill key
        // being tapped again (both paths land here).
        moveVector = Vector2.zero;
    }
    // Called by OllieHeadBomb.SpawnExplosion once it actually detonates -
    // this runs on whichever copy of CharacterBase the bomb's own [Server]
    // context reaches (the server's authoritative one); TargetClearActiveHeadBomb
    // below mirrors the same clear to the owning client's own local copy,
    // the one FixedUpdate itself reads every tick. The movement lock itself
    // was already released back in ReleaseHeadBombLock above, well before
    // this ever runs.
    [Server]
    public void EndHeadBomb()
    {
        activeHeadBomb = null;
        isHeadHidden = false;
        TargetClearActiveHeadBomb(connectionToClient);
    }
    [TargetRpc]
    void TargetClearActiveHeadBomb(NetworkConnection target)
    {
        activeHeadBomb = null;
    }
    // Only while it's still actually mid-flight (never stopped/armed) - once
    // it's stopped it's already a normal independent bomb sitting on the
    // grid with her own lock already released (ReleaseHeadBombLock), no
    // longer tied to her fate, so dying some unrelated way afterward
    // shouldn't make it vanish out from under its own ordinary fuse.
    [Server]
    void AbortHeadBomb()
    {
        if (activeHeadBomb == null || activeHeadBomb.HasStopped) return;
        activeHeadBomb.DestroyWithoutExploding();
        activeHeadBomb = null;
        isHeadHidden = false;
        TargetClearActiveHeadBomb(connectionToClient);
        ReleaseHeadBombLock();
    }
    // Towa's "Smoke Field": drops a temporary area (SmokeField) at her own
    // position that hides anyone standing in it (SmokeField.OnTriggerEnter/
    // Exit call CharacterBase.SetHiddenInBush directly - same team-relative
    // visibility as a real Bush), plus a brief speed boost on herself
    // (ApplySmokeHaste above). Fire-and-forget - unlike Head Bomb/Moai Form/
    // Runaway Charge, nothing here needs tracking on CharacterBase
    // afterward, so there's no lock/TargetRpc machinery: the spawned object
    // is entirely self-contained (see SmokeField.Configure/ExpireRoutine).
    [Server]
    public void BeginSmokeField(GameObject smokeFieldPrefab, float fieldDuration, float hasteDuration)
    {
        if (smokeFieldPrefab == null) return;
        // Snapped onto the grid (not the caster's raw, possibly off-cell
        // transform.position) so the 3x3 area and its 9 tiles line up
        // exactly with the actual grid cells instead of straddling them.
        Vector3 spawnPos = GridManager.Instance.GridToWorld(GridManager.Instance.WorldToGrid(transform.position));
        GameObject obj = Instantiate(smokeFieldPrefab, spawnPos, Quaternion.identity);
        SmokeField field = obj.GetComponent<SmokeField>();
        field.Configure(fieldDuration, this);
        NetworkServer.Spawn(obj);
        ApplySmokeHaste(hasteDuration);
    }
    // Omaru Poruka's "Balance Ball Charge": same forced-forward, steerable,
    // never-stops-on-its-own shape as Chihaya's Brake Failure
    // (isOnRunawayCharge) - CheckBallCharge below is this skill's own
    // version of CheckRunawayCharge's lookahead - but with three different
    // outcomes instead of a single "stop" everywhere:
    //   - rolling over a character doesn't end the ride at all, just slows
    //     them (see CmdBallChargeEnterCell) - unlike isOnRunawayCharge's own
    //     lookahead, which treats a character ahead exactly like a wall.
    //   - rolling onto a bomb detonates it and ends the ride with no
    //     explosion of her own (same "ram it, set it off, survive on the
    //     normal post-dismount grace window" idiom as CmdEndRunawayCharge).
    //   - hitting anything else solid (wall/destructible/pushable) ends the
    //     ride AND drops an instant, zero-fuse bomb of her own right where
    //     she's actually standing (see CmdBallChargeHitWall), using
    //     ballExplosionPrefab - stashed at BeginBallCharge time the same way
    //     BeginHeadBomb takes its own prefab as a parameter instead of a
    //     field baked onto every character.
    // Power scales with how far she's ridden before that happens: every
    // ballChargeMilestoneCells cells crossed (tracked by
    // CmdBallChargeEnterCell, reset at BeginBallCharge) bumps
    // ballChargePower - the ball's OWN power, kept separate from her real
    // bombPower stat (unlike the speed half, which does reuse the real,
    // permanent AddMoveSpeed/moveSpeed plumbing) so a long ride only makes
    // THIS explosion bigger, not every bomb she drops afterward. The ball
    // itself also gets faster and harder to bail out of in time the longer
    // the ride runs, through the real AddMoveSpeed stat.
    [SyncVar(hook = nameof(OnBallChargeChanged))] bool isOnBallCharge;
    public bool IsOnBallCharge => isOnBallCharge;
    [SyncVar] Color ballChargeVisualColor = Color.white;
    [SerializeField] float ballChargeSlowDuration = 1.5f;
    [SerializeField] int ballChargeMilestoneCells = 5;
    [SerializeField] int ballChargeMilestonePowerBonus = 1;
    [SerializeField] float ballChargeMilestoneSpeedBonus = 0.5f;
    [SerializeField] float ballChargeVisualRadius = 0.4f;
    GameObject ballExplosionPrefab;
    int ballChargeCellsTraveled;
    Vector2Int ballChargeLastCell;
    // The ball's own explosion power - starts at her real bombPower when the
    // ride begins, then only this copy grows with distance (see
    // CmdBallChargeEnterCell), never the real stat. Keeping it entirely
    // separate from bombPower means a long ride only makes THIS blast
    // bigger, not every bomb she places afterward too.
    int ballChargePower;
    // The speed half, unlike power above, is only ever meant to make THIS
    // ride progressively harder to control - snapshotted here so
    // EndBallCharge can restore it directly. Subtracting back the nominal
    // granted amount instead (as this used to) under-restores whenever
    // AddMoveSpeed's own maxMoveSpeed clamp silently discarded part of a
    // milestone bonus mid-ride - the full nominal amount still got
    // subtracted afterward, leaving her slower than her real original speed.
    float ballChargeOriginalSpeed;
    void OnBallChargeChanged(bool oldValue, bool newValue)
    {
        if (isLocalPlayer) moveVector = newValue ? new Vector2(facingDir.x, facingDir.y) : Vector2.zero;
        if (newValue) ShowBallChargeVisual();
        else HideBallChargeVisual();
    }
    [Server]
    public void BeginBallCharge(GameObject explosionPrefab, Color visualColor)
    {
        ballExplosionPrefab = explosionPrefab;
        ballChargeVisualColor = visualColor;
        ballChargeCellsTraveled = 0;
        ballChargePower = bombPower;
        ballChargeOriginalSpeed = moveSpeed;
        ballChargeLastCell = GridManager.Instance.WorldToGrid(transform.position);
        isOnBallCharge = true;
        TargetApplyBallChargeStagger(connectionToClient, true);
    }
    [Server]
    public void EndBallCharge()
    {
        isOnBallCharge = false;
        // Restores her exact pre-ride speed (see ballChargeOriginalSpeed) -
        // the power half is deliberately left alone, same as a real
        // BombPower item would be. moveSpeed isn't a SyncVar (see
        // AddMoveSpeed's own TargetSyncMoveSpeed call) - movement runs
        // client-authoritative on the owning client, so setting the
        // server's own copy alone never reaches the client actually driving
        // her Rigidbody, leaving her still at whatever speed it last synced.
        moveSpeed = ballChargeOriginalSpeed;
        TargetSyncMoveSpeed(connectionToClient, moveSpeed);
        TargetApplyBallChargeStagger(connectionToClient, false);
        // Same brief grace window reasoning as EndRunawayCharge - ramming a
        // bomb or a wall shouldn't be a guaranteed self-kill the instant
        // control returns (self-collision is meant to be safe, same as
        // "類似千速" always was for Chihaya's own car). Only getting caught
        // in a SEPARATE, external explosion - not the one this ride itself
        // just caused - is meant to be a real death risk; HealthDamage no
        // longer has an isOnBallCharge absorb branch for that in-ride case.
        RestartBombImmune(mountStaggerDuration);
    }
    // Same stagger-lock timing Mount's own TargetApplyMount uses, but unlike
    // Mount (which raises the whole root - nothing physical needs to stay
    // grounded while mounted) this only raises "Model base", the fixed-name
    // visual child every character prefab already has (same convention as
    // GridHighlight) - raising the actual root/Rigidbody instead dragged the
    // collider, GridHighlight and physics off the floor along with it,
    // fighting gravity for the whole ride and leaving her unable to move
    // once back down. The ball itself (ShowBallChargeVisual) stays a sibling
    // of Model base, parented directly under the never-moving root, so it
    // just sits at ProceduralShapes.BuildBall's own ordinary floor-resting
    // height - only her visible body rises to stand on top of it.
    [TargetRpc]
    void TargetApplyBallChargeStagger(NetworkConnection target, bool charging)
    {
        float endYOffset = charging ? ballChargeVisualRadius * 2f : -(ballChargeVisualRadius * 2f);
        StartCoroutine(BallChargeStaggerLockRoutine(mountStaggerDuration, endYOffset));
    }
    Transform ballChargeModelBase;
    IEnumerator BallChargeStaggerLockRoutine(float duration, float endYOffset)
    {
        SetSkillLock(true);
        yield return StartCoroutine(BallChargeModelHopRoutine(duration, endYOffset));
        SetSkillLock(false);
    }
    IEnumerator BallChargeModelHopRoutine(float duration, float endYOffset)
    {
        if (ballChargeModelBase == null) ballChargeModelBase = transform.Find("Model base");
        if (ballChargeModelBase == null) yield break;
        Vector3 basePos = ballChargeModelBase.localPosition;
        Vector3 targetPos = basePos + new Vector3(0, endYOffset, 0);
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = elapsed / duration;
            ballChargeModelBase.localPosition = Vector3.Lerp(basePos, targetPos, t);
            yield return null;
        }
        ballChargeModelBase.localPosition = targetPos;
    }
    // One cell ahead in facingDir (same spot CheckRunawayCharge/
    // CheckPushableBlock already look at), checked every tick the ride is
    // still active - a Bomb ahead takes priority over the general
    // IsOccupied check below since GridManager.IsOccupied treats Bomb as
    // occupied too (it would otherwise always fall into the "hit a wall"
    // branch and never actually detonate anything). A character standing
    // at `next` is deliberately not a stop condition at all - that's
    // CmdBallChargeEnterCell's job (slows anyone sharing the cell she's
    // actually just rolled INTO, not the one still ahead of her).
    void CheckBallCharge()
    {
        if (!isOnBallCharge) return;

        Vector2Int current = GridManager.Instance.WorldToGrid(transform.position);
        if (current != ballChargeLastCell)
        {
            ballChargeLastCell = current;
            CmdBallChargeEnterCell();
        }

        Vector2Int next = current + facingDir;
        if (GridManager.Instance.TryGetCell(next, out GridCell cell) && cell.type == CellType.Bomb)
        {
            CmdBallChargeHitBomb();
            return;
        }
        if (GridManager.Instance.IsOccupied(next))
        {
            CmdBallChargeHitWall();
        }
    }
    [Command]
    void CmdBallChargeEnterCell()
    {
        if (!isOnBallCharge) return;
        ballChargeCellsTraveled++;
        if (ballChargeCellsTraveled % ballChargeMilestoneCells == 0)
        {
            ballChargePower += ballChargeMilestonePowerBonus;
            AddMoveSpeed(ballChargeMilestoneSpeedBonus);
        }

        // Same two-list sweep as GridManager.IsPlayerAt (Player_List, then
        // Sandbox's own dummy targets) - this needs the actual CharacterBase
        // reference to slow, not just a yes/no like IsPlayerAt returns. The
        // `target == null` check specifically mirrors IsPlayerAt's own -
        // a Sandbox dummy can be destroyed (NetworkServer.Destroy) without
        // first being removed from SandboxTargetCharacters, and without this
        // guard that throws a MissingReferenceException reading .transform
        // on it, which Mirror treats as a fatal Command error and
        // disconnects this client outright - every further Command (bomb/
        // wall detection included) silently stops arriving from that point
        // on, which is what actually caused "rides forever, never explodes"
        // instead of any obstacle-detection bug.
        Vector2Int coord = GridManager.Instance.WorldToGrid(transform.position);
        foreach (CharacterBase player in Manager.Player_List)
        {
            if (player == null || player == this || player.isDead) continue;
            if (GridManager.Instance.WorldToGrid(player.transform.position) == coord) player.ApplyHammerHit(ballChargeSlowDuration);
        }
        foreach (CharacterBase target in Manager.SandboxTargetCharacters)
        {
            if (target == null || target.isDead) continue;
            if (GridManager.Instance.WorldToGrid(target.transform.position) == coord) target.ApplyHammerHit(ballChargeSlowDuration);
        }
    }
    [Command]
    void CmdBallChargeHitBomb()
    {
        if (!isOnBallCharge) return;
        Vector2Int hitCoord = GridManager.Instance.WorldToGrid(transform.position) + facingDir;
        // EndBallCharge BEFORE SpawnExplosion - grants its own post-dismount
        // RestartBombImmune window right away, same as CmdEndRunawayCharge's
        // identical ordering, so ramming the bomb is survivable (self-
        // collision is meant to be safe) regardless of whether this
        // existing bomb's own SpawnExplosion() happens to resolve damage
        // synchronously within this same call.
        EndBallCharge();
        if (GridManager.Instance.TryGetCell(hitCoord, out GridCell cell) && cell.type == CellType.Bomb)
        {
            BombBase bomb = cell.GetComponent<BombBase>();
            if (bomb != null) bomb.SpawnExplosion();
        }
    }
    [Command]
    void CmdBallChargeHitWall()
    {
        if (!isOnBallCharge) return;
        if (ballExplosionPrefab != null)
        {
            Vector2Int originCoord = GridManager.Instance.WorldToGrid(transform.position);
            GameObject obj = Instantiate(ballExplosionPrefab, GridManager.Instance.GridToWorld(originCoord), Quaternion.identity);
            BombBase bomb = obj.GetComponent<BombBase>();
            bomb.SetOwner(this);
            bomb.SetPower(ballChargePower);
            bomb.SetCountsTowardBombLimit(false);
            bomb.SetFuseTime(0f);
            NetworkServer.Spawn(obj);
        }
        EndBallCharge();
    }
    GameObject ballChargeVisualInstance;
    // Placeholder only, same spirit as ShowRunawayChargeVisual - a plain
    // tinted sphere standing in for a real balance-ball model/animation.
    // Parented under the root (never raised - see TargetApplyBallChargeStagger),
    // so BuildBall's own default floor-resting placement is already correct;
    // only "Model base" rises to visually stand on top of it.
    void ShowBallChargeVisual()
    {
        if (ballChargeVisualInstance != null) Destroy(ballChargeVisualInstance);
        Transform ball = ProceduralShapes.BuildBall(transform, ballChargeVisualRadius, ballChargeVisualColor);
        ballChargeVisualInstance = ball.gameObject;
    }
    void HideBallChargeVisual()
    {
        if (ballChargeVisualInstance != null) Destroy(ballChargeVisualInstance);
        ballChargeVisualInstance = null;
    }
    // What FixedUpdate actually drives movement with - moveSpeed alone
    // doesn't reflect a mount's speed bonus/penalty or standing in lava, so
    // anything displaying "current speed" (LocalPlayerHUD) should read
    // this, not moveSpeed.
    public float EffectiveMoveSpeed => Mathf.Max(0f, (moveSpeed + mountSpeedModifier) * (isSlowedByLava ? lavaSlowMultiplier : 1f) * (isSlowedByHammer ? hammerSlowMultiplier : 1f) * (isHastedByDice ? diceHasteMultiplier : 1f) * (isHastedBySmoke ? smokeHasteMultiplier : 1f) * (isOnRunawayCharge ? runawayChargeSpeedMultiplier : 1f));
    // A hammer hit's only entry point - server-side. A mounted target just
    // loses the mount (same stagger-hop a bomb hit already causes via
    // HealthDamage/Dismount) and isn't also slowed; an unmounted one is
    // slowed for `slowDuration` instead.
    [Server]
    public void ApplyHammerHit(float slowDuration)
    {
        if (currentMount != null)
        {
            Dismount();
            return;
        }
        if (hammerSlowRoutine != null) StopCoroutine(hammerSlowRoutine);
        hammerSlowRoutine = StartCoroutine(HammerSlowRoutine(slowDuration));
    }
    IEnumerator HammerSlowRoutine(float duration)
    {
        isSlowedByHammer = true;
        yield return new WaitForSeconds(duration);
        isSlowedByHammer = false;
        hammerSlowRoutine = null;
    }
    // Mori Calliope's Scythe Swing: knocks a hit player one cell in `dir`.
    // Movement is client-authoritative (same reasoning as TargetApplyMount
    // above), so the actual slide has to be driven on the owning client via
    // TargetRpc, not written to transform.position here on the server.
    // Blocked destination (checked server-side, where GridManager/Player_List
    // are authoritative) means no displacement, but the same hitstun
    // duration still applies either way (see ScytheKnockbackRoutine).
    [Server]
    public void ApplyScytheKnockback(Vector2Int dir, float duration)
    {
        Vector2Int origin = GridManager.Instance.WorldToGrid(transform.position);
        Vector2Int destCoord = origin + dir;
        bool blocked = GridManager.Instance.IsOccupied(destCoord) || GridManager.Instance.IsPlayerAt(destCoord);
        Vector3 worldOffset = blocked
            ? Vector3.zero
            : GridManager.Instance.GridToWorld(destCoord) - GridManager.Instance.GridToWorld(origin);
        // A Sandbox standing target (e.g. "Dummy (Person)") has no owning
        // connection at all - nobody ever drives it client-side, so there's
        // no TargetRpc to send this to (connectionToClient is null). Run
        // the same slide directly here on the server instead; nothing else
        // is fighting it for control of this particular character.
        if (connectionToClient == null)
        {
            StartCoroutine(ScytheKnockbackRoutine(worldOffset, duration));
            return;
        }
        TargetApplyScytheKnockback(connectionToClient, worldOffset, duration);
    }
    [TargetRpc]
    void TargetApplyScytheKnockback(NetworkConnection target, Vector3 worldOffset, float duration)
    {
        StartCoroutine(ScytheKnockbackRoutine(worldOffset, duration));
    }
    // worldOffset is Vector3.zero for a blocked push - skips the slide
    // entirely but still holds the lock for the full duration, so a
    // blocked hit reads as "staggered in place" instead of a no-op.
    IEnumerator ScytheKnockbackRoutine(Vector3 worldOffset, float duration)
    {
        SetSkillLock(true);
        if (worldOffset != Vector3.zero)
        {
            Vector3 basePos = transform.position;
            Vector3 targetPos = basePos + worldOffset;
            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                transform.position = Vector3.Lerp(basePos, targetPos, elapsed / duration);
                yield return null;
            }
            transform.position = targetPos;
        }
        else
        {
            yield return new WaitForSeconds(duration);
        }
        SetSkillLock(false);
    }
    bool isBombImmune;
    // A character's own shield-type skill (e.g. Kanade's Monday Sign) - fully
    // immune to damage for a duration, same effect as isBombImmune, but ends
    // the instant it actually absorbs a hit (see HealthDamage) rather than
    // running out its full timer regardless, and tells the owning skill
    // component when that happens (CharacterSkillBase.OnShieldBroken).
    // isBombImmune is also granted by unrelated windows (Mount dismount,
    // Moai Transformation, Runaway Charge) that must never trigger that
    // reaction, which is why this needs its own separate flag instead of
    // just reusing isBombImmune directly.
    bool isShielded;
    Coroutine shieldRoutine;
    [Server]
    public void BeginShield(float duration)
    {
        if (shieldRoutine != null) StopCoroutine(shieldRoutine);
        isShielded = true;
        shieldRoutine = StartCoroutine(EndShieldAfter(duration));
    }
    IEnumerator EndShieldAfter(float duration)
    {
        yield return new WaitForSeconds(duration);
        isShielded = false;
        shieldRoutine = null;
    }
    GameObject mountVisualInstance;
    // Client-local mirror of "is currently mounted" - the elevated ride
    // height has nothing solid under it, so gravity has to stay off for the
    // whole ride, not just the brief hop/stagger window (see SetSkillLock).
    bool isMountedLocally;
    public bool CanPickupItems => currentMount == null || currentMount.CanPickupItems;

    private Network_Manager manager;

    public Network_Manager Manager
    {
        get
        {
            if (manager != null)
            {
                return manager;
            }
            return manager = Network_Manager.singleton as Network_Manager;
        }
    }
    // Single source of truth for this character's portrait is the
    // CharacterSelectComponent asset (same one the Lobby/Result screens
    // already read from), looked up by CharacterID - not a separate copy on
    // this prefab, which would just be one more place for the art to get
    // out of sync (or forgotten) when a character's portrait changes.
    public Sprite Portrait
    {
        get
        {
            CharacterSelectComponent component = Manager.characterSelectComponentsList.Find(c => c.ID == CharacterID);
            return component != null ? component.CharacterImage : null;
        }
    }
    protected override void Awake()
    {
        base.Awake();
        // NavMeshAgent Check
        if (!TryGetComponent<Rigidbody>(out rd))
        {
            Debug.LogError("CharacterBase must have a NavMeshAgent Component.",rd);
        }
        // Outline Component Check
        if (!TryGetComponent<Outline>(out Outline _))
        {
            Debug.LogError("CharacterBase must have a Outline Component.");
        }
        // CharacterSkillBase Check
        if (!TryGetComponent<CharacterSkillBase>(out skillComponent))
        {
            Debug.LogError("CharacterBase must have a CharacterSkillBase Component.");
        }
        networkAnimator = GetComponent<NetworkAnimator>();
        // Captured once, before anything (an item pickup, Sandbox's own
        // stat-boost buttons) ever touches these - lets Sandbox's "Full
        // Reset" put a character back to ITS OWN actual baseline instead of
        // some hardcoded one-size value every character would otherwise
        // get flattened to.
        baseMoveSpeed = moveSpeed;
        baseBombPower = bombPower;
        baseMaxBombAmount = maxBombAmount;
        baseMaxHealth = maxHealth;
        // A Sandbox standing target (e.g. "Dummy (Person)") carries this
        // marker on its own prefab - checked here, before Player_List ever
        // sees it, rather than added then immediately removed afterward
        // (this runs synchronously inside Instantiate(), before the
        // instantiating code - CmdPlaceSandboxObject - regains control to
        // do any such cleanup itself). See SandboxStandingTargetMarker's
        // own comment and Network_Manager.SandboxTargetCharacters' own
        // comment for why it needs to be a separate list at all.
        if (TryGetComponent<SandboxStandingTargetMarker>(out _))
        {
            Manager.SandboxTargetCharacters.Add(this);
        }
        else
        {
            Manager.Player_List.Add(this);
        }
        DontDestroyOnLoad(gameObject);
        ReplaceGridHighlightWithCornerFrame();
        // A new slot just appeared in Player_List - PlayerName/lives haven't
        // synced yet at this exact moment, but their own hooks will refresh
        // this again the instant they do (see OnPlayerNameChanged/
        // OnLivesChanged), so showing briefly-blank here is self-correcting.
        GameHUDManager.Instance?.RefreshAll();
    }
    // Fires once, locally, the instant this client gains authority over its
    // own freshly-spawned character for this match - i.e. "my load is done,
    // I'm ready to play." Reported through the PlayerObject rather than this
    // object: ReplacePlayerForConnection(..., KeepAuthority) leaves client
    // authority on the PlayerObject throughout the Lobby<->Game swap, and
    // Network_Manager gates the match-start countdown on every PlayerObject's
    // MatchLoaded flag (see Network_Manager.WaitForAllPlayersLoadedThenStartMatch)
    // instead of starting it the instant the host's own scene change
    // completes, which let a fast machine move/act while slower ones were
    // still loading.
    public override void OnStartAuthority()
    {
        Manager.LocalPlayerObject?.CmdSetMatchLoaded();
        // Once per match per character (this fires exactly once for this
        // freshly-spawned object, not again on respawn within the same
        // match) - personal career stats, see SaveSystem.RecordMatchPlayed.
        SaveSystem.Instance?.RecordMatchPlayed(CharacterID);
    }
    protected virtual void OnEnable()
    {
        InputComponent.instance.playerInput.Player.Enable();
        // UI map (always-on from the Main Menu onward - see InputComponent)
        // shares Arrow/Escape with Player's Move/Option composites. With a
        // character alive, those keys are gameplay's to interpret - no
        // in-match panel uses mouse/keyboard UI navigation, so UI can stay
        // off entirely until this character is gone.
        InputComponent.instance.playerInput.UI.Disable();
    }
    protected virtual void OnDisable()
    {
        // See skipInputTeardown's comment - mid-swap, a replacement
        // character is already relying on this same shared Player map
        // staying enabled; disabling it here would cut off ITS input with
        // nothing left to ever turn it back on.
        if (skipInputTeardown) return;
        InputComponent.instance.playerInput.Player.Disable();
        InputComponent.instance.playerInput.UI.Enable();
    }
    protected virtual void Start()
    {
        // FFA has no friend/foe distinction, so there's no need to sort
        // players onto separate Team1/Team2 layers for mouse-targeting
        // exclusion anymore (that whole system was MOBA-era and unused
        // elsewhere in the codebase besides this block).

        if (!isLocalPlayer) return;

        // Bomb/power/speed don't have hooks of their own (see the comment on
        // AddBombCount) - push the starting values once up front, same
        // reasoning as SkillEnergyUI's own "resting state" push.
        LocalPlayerHUD.Instance?.Refresh(this);

        // Set Skill UI and Spells
        // MainInfoUI.instance.Character_Image.sprite = CharacterImage;

        // Set Level and exp add 1 from -1 to 0
        // skillComponent.AddExp(1);

        // Set LocalPlayer for MiniMap, ShowPath, StorePanel
        GameController.Instance.LocalPlayer = this;
        // ShowPath.Instance.LocalPlayer = this;
        // MainInfoUI.instance.LocalPlayer = this;
        // LocalPlayerInfo.Instance.Update_KDA(this);
        // OptionPanel.Instance.LocalPlayer = this;
        // StatusController.Instance.characterBase = this;

        // Health Initial
        // InitialHealth();
        // Mana Initial
        // InitialMana();

        // Move
        InputComponent.instance.playerInput.Player.Move.performed += CharacterMove;
        InputComponent.instance.playerInput.Player.Move.canceled += OnMovementCancelled;

        // Option
        InputComponent.instance.playerInput.Player.Option.started += OnOptionStarted;

        // Tab for Player Info
        InputComponent.instance.playerInput.Player.Tab.started += OnTabStarted;
        InputComponent.instance.playerInput.Player.Tab.canceled += OnTabCanceled;

        InputComponent.instance.playerInput.Player.Bomb.started += OnBombStarted;
        InputComponent.instance.playerInput.Player.Bomb.canceled += OnBombCanceled;

        // Skill - gated entirely by skillComponent's own energy check, not
        // by anything here.
        InputComponent.instance.playerInput.Player.Skill.started += OnSkillStarted;

        // Debug sandbox only - plain MonoBehaviours (not NetworkBehaviour),
        // safe to attach at runtime like this since they're never spawned
        // over the network themselves; they just call this already-spawned
        // character's own Commands (CmdPlaceSandboxObject/
        // CmdDebugSwapCharacter) below.
        if (Manager.SandboxModeActive)
        {
            gameObject.AddComponent<SandboxPlacementController>();
            gameObject.AddComponent<SandboxPanelController>();
        }
    }
    protected virtual void Update()
    {
        if (!isLocalPlayer) return;
        if (isDead) return;
        // Otherwise this polled loop (unlike the disabled Input actions)
        // would keep running during the respawn wait - e.g. still
        // auto-placing bombs if the button was held when this life was lost.
        if (isWaitingToRespawn) return;

        // Holding the bomb button: once held past autoBombHoldThreshold (so a
        // quick tap - even one that covers real distance at high speed -
        // never triggers this), keep dropping a bomb in whatever cell you're
        // standing in the moment it's free of one. This covers both moving
        // to a fresh cell AND standing still waiting for your own bomb to
        // clear (bombAmount refunds on explosion, but that alone doesn't
        // change what cell you're in, so cell-change alone can't catch it).
        // forcedAutoBomb (the Chaos debuff) skips the hold threshold - it
        // should start spamming immediately, not wait for a real hold.
        // isSkillLocked excluded here too - a skill that roots her in place
        // without granting immunity (Ollie's Head Bomb in particular - Moai/
        // Mount both already cover their own lock with full bomb immunity,
        // see HealthDamage/RestartBombImmune) would otherwise let her drop a
        // bomb on the one cell she's stuck standing in and have no way to
        // ever walk off it before it goes off. isOnBallCharge excluded for
        // the whole ride too (not just its own brief stagger-lock window) -
        // by design, placing bombs while balanced on the ball isn't allowed.
        bool wantsAutoPlace = !isSkillLocked && !isOnBallCharge && (forcedAutoBomb || (isHoldingBomb && Time.time - holdStartTime >= autoBombHoldThreshold));
        if (wantsAutoPlace && Time.time >= nextBombPlaceTime)
        {
            Vector2Int currentCell = GridManager.Instance.WorldToGrid(transform.position);
            if (bombAmount > 0 && !GridManager.Instance.IsOccupied(currentCell))
            {
                PlaceBomb();
            }
        }

        // Passive skill
        Passive();
        // Auto Regeneration
        // AutoRegen();
    }
    void StartHoldingBomb()
    {
        // A skill mid-aim (Noel's hammer swing) reinterprets this exact
        // button as "cancel" for one press instead of placing a bomb - the
        // skill component owns leaving its own aim state/visuals cleanly.
        if (skillComponent != null && skillComponent.IsAiming)
        {
            skillComponent.CancelAim();
            return;
        }
        // Same isSkillLocked/isOnBallCharge exclusion as the auto-place
        // check above - an immediate press-to-place (not just holding)
        // would otherwise still slip a bomb in under her own feet while
        // she's rooted in place with no way to step off it, or let her drop
        // bombs while riding the ball at all.
        if (isSkillLocked || isOnBallCharge) return;

        isHoldingBomb = true;
        holdStartTime = Time.time;
        // Always honor an actual button press immediately, even if it's
        // within the cooldown window from a previous one - the cooldown is
        // only meant to stop the auto-place check above from double-firing,
        // not to throttle deliberate rapid taps at different spots.
        PlaceBomb();
    }
    void PlaceBomb()
    {
        NormalAttack();
        nextBombPlaceTime = Time.time + bombPlaceCooldown;
    }
    // A mount absorbs the hit instead of it reaching health/lives at all -
    // ExplosionSegment is the only damage source in this game, and it always
    // goes through here. isBombImmune additionally covers the brief window
    // right after mounting/dismounting, so getting knocked off doesn't
    // immediately chain into a second, un-absorbed hit from the same blast.
    public override bool HealthDamage(int damage)
    {
        if (isBombImmune) return false;
        // A shield (see BeginShield) absorbs exactly one hit, then breaks -
        // the owning skill reacts to that (e.g. Kanade's sign flying out of
        // her hands), unlike isBombImmune above which just silently no-ops.
        if (isShielded)
        {
            isShielded = false;
            if (shieldRoutine != null) { StopCoroutine(shieldRoutine); shieldRoutine = null; }
            skillComponent?.OnShieldBroken();
            return false;
        }
        // Same absorb-the-hit-instead-of-the-driver idiom as a Mount above -
        // a bomb catching the car ends the charge (the driver jumps clear)
        // rather than reaching health/lives at all. EndRunawayCharge below
        // already grants the same post-dismount immunity window a Mount's
        // Dismount gets, so landing in a second, still-lingering blast tile
        // doesn't immediately re-hit the now on-foot character before
        // they've actually cleared it.
        if (isOnRunawayCharge)
        {
            EndRunawayCharge();
            return false;
        }
        // Deliberately NOT the same absorb-the-hit idiom isOnRunawayCharge
        // gets above - self-collision (ramming a bomb/wall) is still safe
        // (EndBallCharge's own RestartBombImmune covers that, same as
        // EndRunawayCharge), but getting caught in a SEPARATE explosion
        // while still actively riding should be a real death risk, not
        // absorbed into just ending the ride harmlessly. A hit that doesn't
        // kill her just falls through to base.HealthDamage below with the
        // ride left running; one that does, ResetMovementStatesOnDeath
        // already ends the charge (see its own isOnBallCharge check) when
        // she actually dies.
        if (currentMount != null)
        {
            Dismount();
            return false;
        }
        return base.HealthDamage(damage);
    }
    // Spend a life instead of permanently dying, if any remain (MultiLife
    // mode). OneLife/HealthBar modes are both configured with lives = 1, so
    // this always falls straight through to permanent elimination for them.
    // isWaitingToRespawn (separate from isDead) drives the same hide/disable
    // reaction on every peer without touching CheckGameOver's "who's still
    // alive" count - a player mid-respawn-wait still has lives left.
    protected override void OnHealthDepleted()
    {
        // Regardless of which forced-movement state (if any - see
        // ResetMovementStatesOnDeath) was active, none of them should
        // survive past this point.
        ResetMovementStatesOnDeath();

        // Testing shouldn't ever get interrupted by a death screen, input
        // lock, random-spawn teleport, or (after enough hits) a real
        // elimination/match-end screen - skip the whole lives/respawn-wait
        // pipeline below and just stand back up immediately, in place,
        // full health, lives untouched.
        if (Manager.SandboxModeActive)
        {
            // TargetClearDebuffs is a [TargetRpc] - a null connection just
            // logs an error and returns (confirmed from Mirror's own
            // NetworkBehaviour.SendTargetRPCInternal), it does NOT throw, so
            // this guard is just to avoid that log noise for a placed
            // standing-character target (e.g. "Dummy (Person)"), which has
            // no owning connection - it was never the actual cause of
            // anything failing to reset below.
            if (connectionToClient != null) TargetClearDebuffs(connectionToClient);
            RpcStopDebuffFlash();

            // A placed standing-character target (e.g. "Dummy (Person)") -
            // just gone, no grey-screen/respawn theatrics. ClearSandboxCell
            // destroys it the same way for the "Clear" button; this is just
            // "killed by a bomb" reaching that same end state.
            if (Manager.SandboxTargetCharacters.Contains(this))
            {
                Manager.SandboxTargetCharacters.Remove(this);
                NetworkServer.Destroy(gameObject);
                return;
            }

            // The real player character: same grey dead-screen/respawn-wait
            // cycle as an ordinary mid-match life loss below
            // (isWaitingToRespawn's own hook already drives DeadScreen for
            // the local player) - it just never costs a life or reaches
            // base.OnHealthDepleted()/isDead, so the match can't end here,
            // and it respawns in place instead of at a random spawn point
            // (nothing to fairly respawn away from in a sandbox).
            isWaitingToRespawn = true;
            StartCoroutine(SandboxRespawnAfterDelay());
            return;
        }

        // Debuffs run on a plain timer on the owning client with no death
        // check of their own - without this, dying mid-debuff would still
        // leave forcedAutoBomb/controlsReversed active into the next life
        // (or forever, for a permanent death) until their original duration
        // happened to run out.
        TargetClearDebuffs(connectionToClient);
        RpcStopDebuffFlash();
        // Personal stats (see SaveSystem.RecordDeath) - every life lost, not
        // just final elimination. This runs server-side, so the owning
        // client (whose own local save it actually is) needs telling, same
        // reasoning as TargetClearDebuffs above.
        TargetRecordDeath(connectionToClient);
        lives -= 1;
        if (lives > 0)
        {
            isWaitingToRespawn = true;
            StartCoroutine(RespawnAfterDelay());
            return;
        }
        base.OnHealthDepleted(); // sets isDead = true -> Death() via the hook
    }
    // Shared by every death path (OnHealthDepleted's normal/sandbox branches
    // AND EliminateInstantly's Sudden Death path, which bypasses
    // OnHealthDepleted entirely) - none of this class's forced-movement
    // states should ever survive past a death, regardless of which one was
    // active or which path killed her:
    // - RunawayCharge forces moveVector onto facingDir while active and
    //   otherwise only ends via CheckRunawayCharge's own hit detection,
    //   which stops running the instant isDead/isWaitingToRespawn make
    //   FixedUpdate return early - EliminateInstantly in particular skips
    //   HealthDamage's own isOnRunawayCharge-absorbs-the-hit branch
    //   entirely, so this is the only place that would ever end it.
    // - AbortHeadBomb covers the other forced-movement case
    //   (OllieHeadBomb) the same way.
    // moveVector itself is reset separately in OnWaitingToRespawnChanged -
    // by the time that fires she might not be in either state above, e.g. a
    // perfectly ordinary death mid-stride with a direction still held.
    [Server]
    void ResetMovementStatesOnDeath()
    {
        AbortHeadBomb();
        if (isOnRunawayCharge) EndRunawayCharge();
        if (isOnBallCharge) EndBallCharge();
        // Same reasoning, but for a skill's own lingering state that isn't a
        // forced-movement lock - e.g. Kanade's unclaimed dropped sign
        // shouldn't survive past her own death either.
        skillComponent?.OnOwnerDied();
    }
    // Sudden Death's falling blocks (see Network_Manager's sudden-death
    // routine / FallingBlock) call this instead of HealthDamage - the whole
    // point of Sudden Death is to force the match to actually conclude once
    // the timer runs out, so getting caught under a falling block is a real
    // out regardless of remaining lives (MultiLife included), not just one
    // more life spent. Skips OnHealthDepleted's respawn branch entirely and
    // goes straight to permanent elimination.
    [Server]
    public void EliminateInstantly()
    {
        if (isDead) return;
        ResetMovementStatesOnDeath();
        TargetClearDebuffs(connectionToClient);
        RpcStopDebuffFlash();
        TargetRecordDeath(connectionToClient);
        lives = 0;
        currentHealth = 0;
        isDead = true; // Set_Dead hook -> Death() on every peer, same as a normal elimination
    }
    IEnumerator RespawnAfterDelay()
    {
        yield return new WaitForSeconds(respawnDelay);

        InitialHealth();
        transform.position = GridManager.Instance.GetRandomSpawnPosition();
        isWaitingToRespawn = false;
    }
    // Same grey-screen wait as RespawnAfterDelay, but reappears exactly
    // where it died instead of teleporting to a map spawn point.
    IEnumerator SandboxRespawnAfterDelay()
    {
        yield return new WaitForSeconds(respawnDelay);

        InitialHealth();
        isWaitingToRespawn = false;
    }
    // Fires on every peer whenever this SyncVar arrives/changes - covers the
    // 8-slot top bar (everyone) and, when it's this client's own character,
    // the bottom-left local panel too.
    void OnPlayerNameChanged(string oldValue, string newValue)
    {
        GameHUDManager.Instance?.RefreshAll();
    }
    void OnLivesChanged(int oldValue, int newValue)
    {
        GameHUDManager.Instance?.RefreshAll();
        if (isLocalPlayer) LocalPlayerHUD.Instance?.Refresh(this);
    }
    void OnWaitingToRespawnChanged(bool oldValue, bool newValue)
    {
        SetPresence(!newValue);

        if (!isLocalPlayer) return;

        DeadScreen.instance.isDead(newValue);
        if (newValue)
        {
            InputComponent.instance.playerInput.Player.Disable();
        }
        else
        {
            // Respawning shouldn't carry over whatever direction was still
            // "held" the instant she died - the input map was disabled the
            // whole time she was dead/waiting, so releasing a key during
            // that window never fired the usual cancel callback to zero
            // this out, and ResetMovementStatesOnDeath's RunawayCharge/
            // HeadBomb cases both force this to a nonzero value while
            // active in the first place. Without this she'd otherwise just
            // start walking the instant she reappears, no key held at all.
            moveVector = Vector2.zero;
            InputComponent.instance.playerInput.Player.Enable();
        }
    }
    void SetPresence(bool active)
    {
        rd.isKinematic = !active;
        foreach (Collider col in GetComponentsInChildren<Collider>())
        {
            col.enabled = active;
        }
        foreach (Renderer rend in GetComponentsInChildren<Renderer>())
        {
            rend.enabled = active;
        }
    }
    // Elimination is permanent for the round - fires on every peer (server +
    // all clients) via the isDead SyncVar hook, so a dead character stops
    // blocking movement/bombs for everyone, not just their own client.
    protected override void Death()
    {
        Target = null;
        SetPresence(false);
        // Fires on every peer (isDead's own hook calls this) - greys out
        // this player's lives readout in the top bar for everyone watching.
        GameHUDManager.Instance?.RefreshAll();

        if (isServer)
        {
            Manager.CheckGameOver();
        }

        if (!isLocalPlayer) return;

        // Defensive: a skill mid-aim (Noel's hammer swing) owns its own
        // lock/highlight cleanup - dying while aiming shouldn't leave either
        // behind.
        skillComponent?.CancelAim();

        // Unlike the respawn-wait flash (OnWaitingToRespawnChanged, a few
        // seconds), permanent elimination can leave this player watching for
        // the rest of the match - stay in full color instead of leaving the
        // screen desaturated the whole time. The camera is one shared,
        // fixed top-down view of the whole arena (not per-player), so
        // there's nothing else to switch to - just let them keep watching it.
        InputComponent.instance.playerInput.Player.Disable();
    }
    // Called on every client the instant this character's owner
    // disconnects mid-match - kept separate from Death()/OnHealthDepleted
    // since a disconnect isn't triggered by taking damage. Empty for now;
    // Network_Manager calls this (server-side) before the disconnecting
    // connection's object actually gets torn down.
    //
    // TODO(disconnect self-destruct): waiting on real animation/timing
    // before building this out. Planned behavior:
    //   1. Character should NOT vanish immediately - stay visible/in place.
    //   2. Some UI should update to show this player as "disconnected"
    //      (exact UI element still undecided - no in-match player-roster
    //      HUD exists yet to hang this off of).
    //   3. Play a "self-destruct" animation on the character.
    //   4. Only after the animation finishes should the object actually be
    //      removed - this needs Network_Manager.OnServerDisconnect to stop
    //      relying on Mirror's default base.OnServerDisconnect() (which
    //      destroys the connection's object immediately) and instead defer
    //      the NetworkServer.Destroy() call until the animation completes.
    [ClientRpc]
    public void RpcOnDisconnect()
    {
        OnDisconnect();
    }
    protected virtual void OnDisconnect()
    {
    }
    // Set true by CmdDebugSwapCharacter right before destroying this - a
    // replacement character is already alive and relying on the shared
    // InputComponent.instance.playerInput for its own input. Guards TWO
    // separate teardown steps below that are each fine on every OTHER
    // destroy path (disconnect, end of match - nothing needs input bound
    // anymore there) but actively break the replacement if they run here:
    // OnDisable's Player.Disable() would cut off its input map with nothing
    // left to ever re-enable it (its own OnEnable already ran, earlier,
    // before this object's deferred destroy catches up to it), and
    // InputComponent.Reset() fully disposes/recreates playerInput, wiping
    // the replacement's freshly-(re)subscribed handlers too.
    protected bool skipInputTeardown;
    protected virtual void OnDestroy()
    {
        // NOT gated on isLocalPlayer: ReplacePlayerForConnection(KeepAuthority)
        // (see CmdDebugSwapCharacter) clears THIS object's own isLocalPlayer
        // back to false (via its queued ChangeOwnerMessage) before this
        // deferred Destroy even runs, so that check was never true here in
        // practice, leaving the old subscriptions dangling - exactly the bug
        // this is meant to fix. -= on a handler that was never added (any
        // remote player's own character, which never subscribed at all) is
        // always a safe no-op, so this is correct unconditionally.
        InputComponent.instance.playerInput.Player.Move.performed -= CharacterMove;
        InputComponent.instance.playerInput.Player.Move.canceled -= OnMovementCancelled;
        InputComponent.instance.playerInput.Player.Option.started -= OnOptionStarted;
        InputComponent.instance.playerInput.Player.Tab.started -= OnTabStarted;
        InputComponent.instance.playerInput.Player.Tab.canceled -= OnTabCanceled;
        InputComponent.instance.playerInput.Player.Bomb.started -= OnBombStarted;
        InputComponent.instance.playerInput.Player.Bomb.canceled -= OnBombCanceled;
        InputComponent.instance.playerInput.Player.Skill.started -= OnSkillStarted;
        // Reset all bindings
        if (!skipInputTeardown) InputComponent.instance.Reset();
        // Destroy(Free_CameParent);
        // Covers a disconnect (Mirror destroys this on every peer once the
        // connection drops) - without this, a remote client's own
        // Player_List still holds this now-destroyed reference until
        // something else happens to trigger a refresh, so the top bar keeps
        // showing them until then instead of immediately going empty.
        GameHUDManager.Instance?.RefreshAll();
    }
    [Command]
    public override void CmdSetlHealth(int NewHealth)
    {
        currentHealth = NewHealth;
    }
    public override void Set_Health(int OldValue, int NewValue)
    {
        base.Set_Health(OldValue, NewValue);
        if (!isLocalPlayer) return;
        if (MainInfoUI.instance != null) MainInfoUI.instance.updateInfo();
    }

    public virtual void OnEscKeyClick()
    {
        // OptionPanel (old MOBA UI) isn't placed anywhere in the current
        // scene and isn't null-safe enough to partially activate -
        // LeaveGamePanel is the minimal replacement actually used here.
        if (LeaveGamePanel.Instance == null) return;

        // Show/Hide UI
        LeaveGamePanel.Instance.SetVisible(!LeaveGamePanel.Instance.IsVisible);
    }
    public virtual void OnTabKeyDown()
    {
        // CharacterInfoPanel (old MOBA UI) isn't placed anywhere in the
        // current scene yet - guard so this doesn't throw once Tab's own
        // input binding actually fires.
        if (CharacterInfoPanel.Instance == null) return;
        CharacterInfoPanel.Instance.gameObject.SetActive(true);
    }
    public virtual void OnTabKeyUp()
    {
        if (CharacterInfoPanel.Instance == null) return;
        CharacterInfoPanel.Instance.gameObject.SetActive(false);
    }
    // Passive Skill
    /// <summary>This method relate to Passive Skill.</summary>
    protected abstract void Passive();
    /// <summary>This is invoked when Mouse Move. Now use "Get_Project_Mouse" to Update Project Point.</summary>
    // public virtual void OnMousePositionInput()
    // {
    //     Vector3 mousePos = InputComponent.instance.playerInput.Player.MousePosition.ReadValue<Vector2>();
    //     RaycastHit hit;
    //     ray = Camera.main.ScreenPointToRay(mousePos);
    //     if (Physics.Raycast(ray, out hit))
    //     {
    //         mouseProject = hit.point;
    //     }
    // }
    protected void CharacterMove(CallbackContext callback)
    {
        // SetForcedFacing's whole point is to ignore movement input entirely
        // while it holds - moveVector is left at whatever it already was,
        // but isSkillLocked (set alongside this by every caller so far)
        // already zeroes actual movement in FixedUpdate regardless.
        if (isFacingForced) return;
        moveVector = callback.ReadValue<Vector2>();
        if (controlsReversed) moveVector = -moveVector;
        if (moveVector != Vector2.zero)
        {
            facingDir = Mathf.Abs(moveVector.x) > Mathf.Abs(moveVector.y)
                ? new Vector2Int(moveVector.x > 0 ? 1 : -1, 0)
                : new Vector2Int(0, moveVector.y > 0 ? 1 : -1);
            // Snap moveVector itself onto the same single axis as facingDir -
            // a diagonal composite input (e.g. W+D both held) would otherwise
            // still drive diagonal velocity in FixedUpdate/ClientDrive even
            // though facing/aiming already only ever picks one cardinal axis.
            moveVector = new Vector2(facingDir.x, facingDir.y);
            // Rotate the instant facingDir changes, not on the next
            // FixedUpdate tick (moved here from there) - FixedUpdate runs on
            // a fixed timestep that isn't synced to this input callback's
            // own timing, while NoelSkill's aim-preview reads FacingDir
            // every rendered Update() frame instead. A quick re-aim tap
            // (not held) could land between two FixedUpdate ticks, so the
            // body's rotation (and anything physically parented to this
            // transform, e.g. Noel's raised hammer prop) kept showing the
            // PREVIOUS direction for up to one whole tick after the preview
            // had already moved on - with quick successive taps (exactly
            // how aiming is normally tested) that lag never fully caught up,
            // reading as a constant, fixed offset between facing and the
            // skill's actual direction (a quarter-turn between each
            // cardinal direction looks the same as "off by 90 degrees").
            // Setting it right here, in lockstep with facingDir itself,
            // removes the gap entirely.
            // Piloting the head bomb excluded here too - facingDir still has
            // to keep updating above (it's what steers the bomb), but
            // Ollie's own body is frozen in place for as long as it's still
            // flying (SetSkillLock, released early by ReleaseHeadBombLock
            // the instant it stops) and shouldn't visibly spin in place to
            // match every steering tap while it's out.
            if (!isInputLocked && InputRestriction != TutorialInputRestriction.BombOnly && !IsPilotingHeadBomb)
            {
                transform.rotation = Quaternion.LookRotation(new Vector3(facingDir.x, 0, facingDir.y));
            }
        }
    }
    // Solo Mode tutorial-trigger flag (see LevelEventTrigger.PlacedBomb) -
    // set once and never cleared.
    [SyncVar] public bool TutorialPlacedBomb;
    // Set directly by Item.OnTriggerEnter ([ServerCallback], already
    // server-side) - see LevelEventTrigger.PickedUpItem.
    [SyncVar] public bool TutorialPickedUpItem;
    protected void OnMovementCancelled(CallbackContext callback)
    {
        // Can't stop, only steer - releasing input mid-charge/mid-flight
        // keeps carrying it forward in whatever direction it's still facing
        // instead of actually stopping (see isOnRunawayCharge/
        // activeHeadBomb's own comments).
        moveVector = (isOnRunawayCharge || isOnBallCharge || IsPilotingHeadBomb) ? new Vector2(facingDir.x, facingDir.y) : Vector2.zero;
    }
    // Named (not inline lambda) so OnDestroy can unsubscribe the exact same
    // delegate - an inline lambda can never be removed with -=, it creates a
    // brand new delegate instance every time. Without unsubscribing, a
    // destroyed character's dangling handler stays in the multicast list
    // forever; invoking it throws (MissingReferenceException), which aborts
    // the whole multicast call and silently skips every handler added AFTER
    // it - e.g. a freshly swapped-in Sandbox character's own handler never
    // firing at all. Only ever surfaced once something destroyed and
    // replaced the ACTIVE local character mid-session (CmdDebugSwapCharacter) -
    // every other destroy path (disconnect, end of match) ends the whole
    // session for this player anyway, so nothing was ever left needing input.
    void OnOptionStarted(CallbackContext _) => OnEscKeyClick();
    void OnTabStarted(CallbackContext _) => OnTabKeyDown();
    void OnTabCanceled(CallbackContext _) => OnTabKeyUp();
    void OnBombStarted(CallbackContext _) => StartHoldingBomb();
    void OnBombCanceled(CallbackContext _) => isHoldingBomb = false;
    void OnSkillStarted(CallbackContext _)
    {
        // Head Bomb's skill key doubles as "stop it now" while it's already
        // out (OllieSkill.CanUseExtra blocks a normal re-activation attempt
        // outright, so without this a second tap would just silently do
        // nothing) - calls straight onto the bomb object this client already
        // has authority over, same as its own CheckStop does, instead of
        // round-tripping through CharacterSkillBase's resource/cooldown-gated
        // CmdActivate for something that isn't spending a second charge.
        // activeHeadBomb is only ever non-null for Ollie, so this is a no-op
        // for every other character.
        if (activeHeadBomb != null) { activeHeadBomb.CmdStopAndArm(); return; }
        skillComponent.TryActivate();
    }
    void FixedUpdate()
    {
        // Same guards as Update() - without these, this keeps running for
        // dead/respawn-waiting characters (whose Rigidbody just got set
        // isKinematic = true by SetPresence), and Unity rejects setting
        // velocity on a kinematic body.
        if (!isLocalPlayer) return;
        if (isDead) return;
        if (isWaitingToRespawn) return;

        // Locked states (skill/input) hold the Rigidbody still even if
        // moveVector is still nonzero (input isn't disabled for every lock),
        // so Idle/Walk has to be driven off whether movement will actually
        // apply this tick, not off moveVector alone - otherwise the walk
        // animation keeps playing while the character is frozen in place.
        // Set on the owning client only; NetworkAnimator (client authority)
        // replicates the parameter to everyone else.
        bool canMove = !isSkillLocked && !isInputLocked && InputRestriction != TutorialInputRestriction.BombOnly;
        bool isMoving = canMove && moveVector != Vector2.zero;
        if (animator != null) animator.SetBool("isMove", isMoving);

        // Facing rotation itself now lives in CharacterMove, set the instant
        // facingDir changes rather than on this tick's own delay - see its
        // own comment there for why.

        if (!canMove)
        {
            // Stopping here used to just mean "stop SETTING velocity" -
            // whatever the Rigidbody was already carrying when a lock
            // engaged (isInputLocked, InputRestriction.BombOnly, mid-stride
            // at full speed) kept it coasting in a straight line with
            // nothing to actually halt it, e.g. shooting right off the edge
            // of the tutorial's exit tile the instant it triggers the
            // completion dialogue. Explicitly zero it every locked tick
            // instead, the same way SetSkillLocked already does for its own
            // lock.
            rd.velocity = Vector3.zero;
            // Ollie's Head Bomb locks HER OWN movement (see BeginHeadBomb)
            // but still needs somewhere to send the very same moveVector/
            // facingDir this tick would otherwise have driven her own
            // Rigidbody with - redirected onto the separate bomb object
            // that's actually traveling instead.
            if (activeHeadBomb != null) activeHeadBomb.ClientDrive(moveVector, facingDir);
            return;
        }
        rd.velocity = new Vector3(moveVector.x, 0, moveVector.y) * EffectiveMoveSpeed;

        CheckPushableBlock();
        CheckRunawayCharge();
        CheckBallCharge();
    }
    // Client-side "when should I actually ask the server to push" timer -
    // the server (CmdTryPushBlock/PushableBlock.TryPush) re-validates
    // everything itself before actually moving anything, so this only has
    // to be a reasonable local approximation of "has this player been
    // walking into the block long enough", not authoritative.
    void CheckPushableBlock()
    {
        if (moveVector == Vector2.zero)
        {
            ResetPushCharge();
            return;
        }

        Vector2Int myCell = GridManager.Instance.WorldToGrid(transform.position);
        Vector2Int targetCell = myCell + facingDir;
        if (!GridManager.Instance.TryGetCell(targetCell, out GridCell cell) || cell.type != CellType.Pushable)
        {
            ResetPushCharge();
            return;
        }

        PushableBlock block = cell.GetComponent<PushableBlock>();
        if (block == null)
        {
            ResetPushCharge();
            return;
        }

        if (pushChargeDirection != facingDir)
        {
            pushChargeDirection = facingDir;
            pushChargeElapsed = 0f;
            pushRequestSent = false;
        }
        pushChargeElapsed += Time.fixedDeltaTime;

        if (!pushRequestSent && pushChargeElapsed >= block.PushHoldDuration)
        {
            pushRequestSent = true;
            CmdTryPushBlock(facingDir);
        }
    }
    void ResetPushCharge()
    {
        pushChargeElapsed = 0f;
        pushRequestSent = false;
    }
    // Re-derives everything server-side instead of trusting the client's
    // own notion of "which cell, which block" - the client's push-charge
    // timer above is just pacing (when to even send this), not authority.
    [Command]
    void CmdTryPushBlock(Vector2Int direction)
    {
        Vector2Int myCell = GridManager.Instance.WorldToGrid(transform.position);
        Vector2Int targetCell = myCell + direction;
        if (!GridManager.Instance.TryGetCell(targetCell, out GridCell cell) || cell.type != CellType.Pushable) return;

        PushableBlock block = cell.GetComponent<PushableBlock>();
        block?.TryPush(direction, this);
    }
    protected virtual void NormalAttack()
    {
        if (isInputLocked) return;
        if (InputRestriction == TutorialInputRestriction.MovementOnly) return;
        if (bombAmount == 0) return;
        bombAmount -= 1;
        LocalPlayerHUD.Instance?.Refresh(this);
        CmdSpawnBomb();
        // Optimistic, same spirit as bombAmount above - counts the attempt,
        // not confirmed placement (CmdSpawnBomb can still reject an
        // occupied cell and refund). Personal stats, not worth a round trip
        // over.
        SaveSystem.Instance?.RecordBombPlaced();
    }
    /// Minimap Method
    // public void Set_Destination(Vector3 position,bool SpawnParticle)
    // {
    //     // Spawn Particle
    //     if (SpawnParticle) Instantiate(Target_Particle,position + new Vector3(0,0.01f,0), Quaternion.identity);
    //     Vector3 moveVelocity = position - transform.position;
    //     // Rotate Immediately
    //     agent.velocity = moveVelocity.normalized * agent.speed;
    //     // Walk goal
    //     agent.destination = position;
    //     moveVelocity.y = 0;
    //     // transform.LookAt(transform.position + moveVelocity);
    // }
    /// <summary> Add or Spend Money </summary>
    public void AddMoney(int money)
    {
        MoneyChange(money);
    }
    public void SpendMoney(int money)
    {
        MoneyChange(-money);
    }
    void MoneyChange(int money)
    {
        ownMoney += money;
        MainInfoUI.instance.updateInfo();
    }
    // bombAmount/bombPower/moveSpeed aren't SyncVars (see the comment on
    // bombAmount's declaration) - these are only ever called server-side
    // (Item.Apply, via OnTriggerEnter's [ServerCallback]), so without this
    // TargetRpc a non-host client's own copy would never actually change.
    // For bombPower this was a silent gap (the server's own copy is what
    // CmdSpawnBomb reads, so the blast itself was already correct) - but for
    // bombAmount specifically it was gameplay-breaking: NormalAttack's
    // bombAmount==0 check runs client-side, so a remote player picking up a
    // BombCount item would still be unable to place the extra bomb at all.
    [Server]
    public void AddBombCount(int count)
    {
        // A permanent capacity upgrade - unlike RefundBomb (a bomb exploding,
        // just restoring availability up to whatever the current max already
        // is), this raises the max itself too.
        maxBombAmount += count;
        bombAmount += count;
        TargetSyncBombAmount(connectionToClient, bombAmount, maxBombAmount);
    }
    // Called when one of this player's own bombs explodes - frees up the
    // slot it was using, but (unlike AddBombCount) never raises the max.
    [Server]
    public void RefundBomb()
    {
        bombAmount = Mathf.Min(bombAmount + 1, maxBombAmount);
        TargetSyncBombAmount(connectionToClient, bombAmount, maxBombAmount);
    }
    [Server]
    public void AddBombPower(int power)
    {
        bombPower += power;
        TargetSyncBombPower(connectionToClient, bombPower);
    }
    [Server]
    public void AddMoveSpeed(float amount)
    {
        moveSpeed = Mathf.Min(moveSpeed + amount, maxMoveSpeed);
        TargetSyncMoveSpeed(connectionToClient, moveSpeed);
    }
    [TargetRpc]
    void TargetSyncBombAmount(NetworkConnection target, int amount, int maxAmount)
    {
        bombAmount = amount;
        maxBombAmount = maxAmount;
        LocalPlayerHUD.Instance?.Refresh(this);
    }
    [TargetRpc]
    void TargetSyncBombPower(NetworkConnection target, int power)
    {
        bombPower = power;
        LocalPlayerHUD.Instance?.Refresh(this);
    }
    [TargetRpc]
    void TargetSyncMoveSpeed(NetworkConnection target, float speed)
    {
        moveSpeed = speed;
        LocalPlayerHUD.Instance?.Refresh(this);
    }
    [Server]
    public void GrantWallPass()
    {
        canPassWalls = true;
        TargetSyncPassBuffs(connectionToClient, canPassWalls, canPassBombs);
    }
    [Server]
    public void GrantBombPass()
    {
        canPassBombs = true;
        TargetSyncPassBuffs(connectionToClient, canPassWalls, canPassBombs);
    }
    [TargetRpc]
    void TargetSyncPassBuffs(NetworkConnection target, bool wallPass, bool bombPass)
    {
        canPassWalls = wallPass;
        canPassBombs = bombPass;
    }
    // Takanashi Kiara-only passive (see KiaraController's override) - unlike
    // canPassWalls/canPassBombs above, this is never granted by a pickup,
    // it's just always true for her, so OnCollisionEnter below treats it the
    // same way without needing its own SyncVar/TargetRpc plumbing.
    protected virtual bool CanPassFireWalls => false;

    // Wall Pass/Bomb Pass are permanent, so once a given obstacle collider
    // has actually been touched while the matching buff is active, it can
    // be ignored for good - this also naturally covers anything placed
    // AFTER the buff was picked up (a bomb dropped later, say), since it's
    // evaluated live on contact rather than snapshotting what exists now.
    // isLocalPlayer-gated like every other movement-adjacent callback here -
    // movement (and therefore its own collision) is client-authoritative,
    // only ever actually driven by the owning client's physics.
    void OnCollisionEnter(Collision collision)
    {
        if (!isLocalPlayer) return;
        if (!canPassWalls && !canPassBombs && !CanPassFireWalls) return;

        bool shouldIgnore =
            (canPassWalls && collision.collider.GetComponentInParent<DestructibleBlock>() != null) ||
            (canPassBombs && collision.collider.GetComponentInParent<BombBase>() != null) ||
            (CanPassFireWalls && collision.collider.GetComponentInParent<FireWallBlock>() != null);
        if (!shouldIgnore) return;

        foreach (Collider myCollider in GetComponentsInChildren<Collider>())
        {
            Physics.IgnoreCollision(myCollider, collision.collider, true);
        }
    }
    // Chaos item debuff - server picks one of two equally likely effects and
    // pushes it to the owning client only (both movement input and the
    // auto-place loop only ever run on isLocalPlayer, so nothing needs to
    // reach anyone else).
    [Server]
    public void ApplyRandomDebuff()
    {
        if (Random.value < 0.5f) TargetForceAutoBomb(connectionToClient, debuffDuration);
        else TargetReverseControls(connectionToClient, debuffDuration);
        // Everyone should see this, not just the affected player - the
        // actual gameplay effect above is TargetRpc'd only to them, but the
        // flash itself is just a visual tell.
        RpcStartDebuffFlash(debuffDuration);
    }
    [ClientRpc]
    void RpcStartDebuffFlash(float duration)
    {
        if (debuffFlashRoutine != null) StopCoroutine(debuffFlashRoutine);
        debuffFlashRoutine = StartCoroutine(DebuffFlashRoutine(duration));
    }
    [ClientRpc]
    void RpcStopDebuffFlash()
    {
        if (debuffFlashRoutine != null)
        {
            StopCoroutine(debuffFlashRoutine);
            debuffFlashRoutine = null;
        }
        RestoreBodyColor();
    }
    IEnumerator DebuffFlashRoutine(float duration)
    {
        if (bodyRenderers == null || bodyRenderers.Length == 0) yield break;
        if (!bodyColorCaptured)
        {
            // The Toon shader's actual body-tint property is _MainColor, not
            // the standard URP Lit _BaseColor - that reference name is a
            // leftover from before the shader switch and isn't read by the
            // graph at all, so writing to it had no visible effect.
            // Captured per-renderer since the rigged model splits the body
            // across several materials that aren't guaranteed to share the
            // same base color (e.g. skin vs. outfit).
            bodyOriginalColors = new Color[bodyRenderers.Length];
            for (int i = 0; i < bodyRenderers.Length; i++)
            {
                bodyOriginalColors[i] = bodyRenderers[i].sharedMaterial.GetColor("_MainColor");
            }
            bodyColorCaptured = true;
        }
        MaterialPropertyBlock block = new MaterialPropertyBlock();
        bool flashOn = false;
        float elapsed = 0f;
        while (elapsed < duration)
        {
            flashOn = !flashOn;
            for (int i = 0; i < bodyRenderers.Length; i++)
            {
                block.SetColor("_MainColor", flashOn ? debuffFlashColor : bodyOriginalColors[i]);
                bodyRenderers[i].SetPropertyBlock(block);
            }
            yield return new WaitForSeconds(debuffFlashInterval);
            elapsed += debuffFlashInterval;
        }
        RestoreBodyColor();
        debuffFlashRoutine = null;
    }
    void RestoreBodyColor()
    {
        if (bodyRenderers == null || !bodyColorCaptured) return;
        MaterialPropertyBlock block = new MaterialPropertyBlock();
        for (int i = 0; i < bodyRenderers.Length; i++)
        {
            block.SetColor("_MainColor", bodyOriginalColors[i]);
            bodyRenderers[i].SetPropertyBlock(block);
        }
    }
    // Called by BushBlock on the server (OnTriggerEnter/Exit) - never by
    // the character itself, so a client can't fake leaving concealment.
    [Server]
    public void SetHiddenInBush(bool hidden)
    {
        isHiddenInBush = hidden;
    }
    // Fires on every peer whenever isHiddenInBush changes (same "runs
    // everywhere, including the owner" SyncVar hook behavior as
    // isDead/lives above). Concealment is team-relative: yourself and your
    // own team keep seeing this character exactly as normal (the Bush
    // itself fades instead - see BushBlock), while every other team's
    // clients just disable the renderers outright - a laggy network
    // doesn't matter since it's purely visual, gameplay never reads this
    // back.
    void OnHiddenInBushChanged(bool _, bool hidden)
    {
        if (bodyRenderers == null) return;

        bool visibleToMe = !hidden || IsSameTeamAsLocalPlayer();
        foreach (Renderer renderer in bodyRenderers)
        {
            if (renderer != null) renderer.enabled = visibleToMe;
        }
    }
    // Self counts as same-team trivially (isLocalPlayer short-circuits
    // before this is even reached in practice, but this covers it too).
    bool IsSameTeamAsLocalPlayer()
    {
        if (isLocalPlayer) return true;
        CharacterBase localCharacter = Manager.Player_List.Find(p => p != null && p.isLocalPlayer);
        return localCharacter != null && localCharacter.TeamID == TeamID;
    }
    [TargetRpc]
    void TargetForceAutoBomb(NetworkConnection target, float duration)
    {
        if (forceAutoBombRoutine != null) StopCoroutine(forceAutoBombRoutine);
        forceAutoBombRoutine = StartCoroutine(ForceAutoBombRoutine(duration));
    }
    IEnumerator ForceAutoBombRoutine(float duration)
    {
        forcedAutoBomb = true;
        yield return new WaitForSeconds(duration);
        forcedAutoBomb = false;
        forceAutoBombRoutine = null;
    }
    [TargetRpc]
    void TargetReverseControls(NetworkConnection target, float duration)
    {
        if (reverseControlsRoutine != null) StopCoroutine(reverseControlsRoutine);
        reverseControlsRoutine = StartCoroutine(ReverseControlsRoutine(duration));
    }
    IEnumerator ReverseControlsRoutine(float duration)
    {
        controlsReversed = true;
        yield return new WaitForSeconds(duration);
        controlsReversed = false;
        reverseControlsRoutine = null;
    }
    // Called the instant health hits 0 (see OnHealthDepleted) - records one
    // death to this player's own local save (SaveSystem is per-machine, not
    // networked, so only the owning client can act on it).
    [TargetRpc]
    void TargetRecordDeath(NetworkConnection target)
    {
        SaveSystem.Instance?.RecordDeath();
    }
    // Called by DestructibleBlock.Break(destroyedBy) - same "server decided
    // it, owning client's local save has to record it" reasoning as
    // TargetRecordDeath above. Public: DestructibleBlock lives in a
    // different namespace/assembly area (HR.Map) and calls this directly
    // rather than going through a Command round-trip it doesn't need.
    [TargetRpc]
    public void TargetRecordBlockDestroyed(NetworkConnection target)
    {
        SaveSystem.Instance?.RecordBlockDestroyed();
    }
    // Called the instant health hits 0 (see OnHealthDepleted) - stops
    // whichever debuff coroutine is running on the owning client and resets
    // both flags immediately, instead of letting them expire on their own.
    [TargetRpc]
    void TargetClearDebuffs(NetworkConnection target)
    {
        if (forceAutoBombRoutine != null)
        {
            StopCoroutine(forceAutoBombRoutine);
            forceAutoBombRoutine = null;
        }
        if (reverseControlsRoutine != null)
        {
            StopCoroutine(reverseControlsRoutine);
            reverseControlsRoutine = null;
        }
        forcedAutoBomb = false;
        controlsReversed = false;
    }
    // Mount item pickup - grants one absorbed hit (see HealthDamage) instead
    // of a straight stat buff. Replaces whatever mount is already active, if
    // any (matches picking up a second mount before the first was knocked
    // off - no need to be dismounted first).
    [Server]
    public void Mount(MountData mount)
    {
        currentMount = mount;
        TargetApplyMount(connectionToClient, mount.MoveSpeedModifier, mountStaggerDuration, true);
        // Sending mount.name (matches its Resources/Data/Mount/<name>.asset
        // filename) instead of the MountData/VisualPrefab reference directly
        // - Mirror can't serialize a plain (non-networked) asset reference
        // through an RPC, but every client has the identical Resources
        // folder, so resolving the same name locally on each machine works.
        RpcShowMountVisual(mount.name, mount.VisualColor);
        RestartBombImmune(mountStaggerDuration);
    }
    [Server]
    void Dismount()
    {
        currentMount = null;
        TargetApplyMount(connectionToClient, 0f, mountStaggerDuration, false);
        RpcHideMountVisual();
        RestartBombImmune(mountStaggerDuration);
    }
    Coroutine bombImmuneRoutine;
    // Swapping mounts calls this again before the previous window ends -
    // without stopping that older one first, it would still turn
    // isBombImmune back off early once its own (now stale) duration
    // elapses, cutting the new window short.
    [Server]
    void RestartBombImmune(float duration)
    {
        if (bombImmuneRoutine != null) StopCoroutine(bombImmuneRoutine);
        bombImmuneRoutine = StartCoroutine(BombImmuneRoutine(duration));
    }
    // Placeholder only - a plain tinted shape parented under the character,
    // sent to every client (not just the owner) since riding a mount is
    // something everyone should see. TODO(mount visuals): once real per-
    // mount models/animations exist, replace this instantiate with swapping
    // the character's own animator state instead.
    [ClientRpc]
    void RpcShowMountVisual(string mountName, Color color)
    {
        MountData mount = Resources.Load<MountData>("Data/Mount/" + mountName);
        GameObject prefab = mount != null ? mount.VisualPrefab : null;
        if (prefab == null)
        {
            Debug.LogError($"{name}: mount '{mountName}' has no VisualPrefab assigned - nothing will show.", this);
            return;
        }

        // Each mount has its own shape now (not just a shared one recolored),
        // so swapping mounts while already riding one has to replace the
        // instance entirely, not just retint it.
        bool firstMount = mountVisualInstance == null;
        if (mountVisualInstance != null) Destroy(mountVisualInstance);
        mountVisualInstance = Instantiate(prefab, transform);
        // The character's own root rises by mountRideHeight while mounted
        // (see HopRoutine) - since this is parented under that same
        // transform, it would rise right along with it and end up hovering
        // in the air instead of sitting near the ground. Shift it back down
        // by the same amount so it stays put underfoot - needed on every
        // fresh instance, including a swap to a different mount's shape.
        mountVisualInstance.transform.localPosition -= new Vector3(0, mountRideHeight, 0);

        if (firstMount)
        {
            // GridHighlight is a direct child of this same root (every
            // character prefab has one) - same rising-with-the-parent issue,
            // so it needs the same counter-offset. Only ever done on the
            // FIRST mount of a ride, though - unlike the visual instance
            // above, GridHighlight isn't recreated on a swap, so re-applying
            // the offset again would push it down further each time.
            OffsetGridHighlight(-mountRideHeight);
        }

        Renderer rend = mountVisualInstance.GetComponentInChildren<Renderer>();
        if (rend != null)
        {
            MaterialPropertyBlock block = new MaterialPropertyBlock();
            block.SetColor("_BaseColor", color);
            rend.SetPropertyBlock(block);
        }
    }
    [ClientRpc]
    void RpcHideMountVisual()
    {
        if (mountVisualInstance != null) Destroy(mountVisualInstance);
        OffsetGridHighlight(mountRideHeight);
    }
    Transform gridHighlight;
    // Measuring the original square's renderer bounds in Awake() turned out
    // unreliable (Renderer.bounds isn't always valid that early) - exposed
    // as a tunable instead so it can just be dialed in by eye per-prefab.
    [SerializeField] float gridHighlightFrameSize = 0.9f;
    void OffsetGridHighlight(float deltaY)
    {
        if (gridHighlight == null) gridHighlight = transform.Find("GridHighlight");
        if (gridHighlight == null) return;
        gridHighlight.localPosition += new Vector3(0, deltaY, 0);
    }
    // Swaps the prefab's plain green square for a procedural 4-corner
    // "target lock" frame (same shared builder as TutorialWaypointMarker) -
    // every character prefab already has a GridHighlight child positioned
    // correctly at floor height, so this only hides its existing renderer(s)
    // and adds the new frame geometry under it, without touching the
    // prefab asset itself.
    void ReplaceGridHighlightWithCornerFrame()
    {
        if (gridHighlight == null) gridHighlight = transform.Find("GridHighlight");
        if (gridHighlight == null)
        {
            Debug.LogWarning($"{name}: no direct child named 'GridHighlight' - corner frame not added.", this);
            return;
        }
        foreach (Renderer rend in gridHighlight.GetComponentsInChildren<Renderer>())
        {
            rend.enabled = false;
        }
        ProceduralShapes.BuildCornerFrame(gridHighlight, gridHighlightFrameSize, color: Color.green);
    }
    // Fixed entry point for "recolor the floor marker under this character" -
    // every character prefab already has one (GridHighlight, now the corner
    // frame ReplaceGridHighlightWithCornerFrame builds above instead of the
    // old flat square), so a future skill (e.g. a cast-position indicator)
    // just calls this instead of each one spawning its own ground decal.
    // Targets every bar's renderer under the frame - BuildCornerFrame already
    // gives each one its own Material instance (ProceduralShapes.ApplyColor),
    // so recoloring here never leaks into another character's copy. The
    // original (now-disabled) flat square renderer is skipped via the
    // `rend.enabled` check, so it's never mistaken for the visible frame.
    public void SetGridHighlightColor(Color color)
    {
        if (gridHighlight == null) gridHighlight = transform.Find("GridHighlight");
        if (gridHighlight == null) return;
        foreach (Renderer rend in gridHighlight.GetComponentsInChildren<Renderer>())
        {
            if (rend.enabled) ProceduralShapes.ApplyColor(rend, color);
        }
    }
    // Reverts whatever SetGridHighlightColor last set, back to the frame's
    // own default color - the counterpart every caller of
    // SetGridHighlightColor should call once its reason for recoloring ends.
    public void ResetGridHighlightColor()
    {
        SetGridHighlightColor(Color.green);
    }
    // Movement is client-authoritative, so both the speed modifier and the
    // stagger's movement lock have to be applied here on the owning client,
    // not just server-side - isBombImmune is the only part of this that can
    // stay server-only, since ExplosionSegment's damage check already runs
    // there.
    [TargetRpc]
    void TargetApplyMount(NetworkConnection target, float speedModifier, float staggerDuration, bool mounting)
    {
        mountSpeedModifier = speedModifier;
        LocalPlayerHUD.Instance?.Refresh(this);
        bool wasMountedAlready = isMountedLocally;
        isMountedLocally = mounting;

        // HopRoutine's end height is relative to wherever it starts, not an
        // absolute ground height - picking up a second mount while already
        // riding one (swap, no need to dismount first - see Mount()) would
        // otherwise stack another +mountRideHeight on top of the current
        // (already elevated) position each time, climbing higher forever.
        // Already at ride height in that case, so just skip the hop - the
        // color/stat swap (RpcShowMountVisual/mountSpeedModifier) is enough.
        if (mounting && wasMountedAlready) return;

        // Mounting ends the hop mountRideHeight HIGHER than it started
        // (character now sits on top of the mount); dismounting is the
        // reverse, back down to normal ground height.
        StartCoroutine(MountStaggerLockRoutine(staggerDuration, mounting ? mountRideHeight : -mountRideHeight));
    }
    // Same lock skills use (Korone's Jump, Watame's Bomb Push) - covers both
    // just-mounted and just-knocked-off, since both are "briefly can't act".
    // Plays a small hop for the same duration as a placeholder for a real
    // "climb on"/"fall off" animation - timed with RpcShowMountVisual/
    // RpcHideMountVisual, which fire in the same frame Mount()/Dismount() do.
    IEnumerator MountStaggerLockRoutine(float duration, float endYOffset)
    {
        SetSkillLock(true);
        yield return StartCoroutine(HopRoutine(duration, endYOffset));
        SetSkillLock(false);
    }
    // Runs on the owning client - direct transform writes, same as Korone's
    // Jump, replicate out to every other client via this character's own
    // client-authoritative NetworkTransform. endYOffset is where the hop
    // settles relative to where it started - 0 for Korone/Watame's skills
    // (return to the same spot), +/-mountRideHeight for mounting/dismounting
    // (settle higher/lower - the mount visual, parented under this same
    // transform, rises and falls right along with it).
    IEnumerator HopRoutine(float duration, float endYOffset = 0f)
    {
        Vector3 basePos = transform.position;
        Vector3 targetPos = basePos + new Vector3(0, endYOffset, 0);
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = elapsed / duration;
            Vector3 flat = Vector3.Lerp(basePos, targetPos, t);
            float arc = mountHopHeight * Mathf.Sin(t * Mathf.PI); // 0 at both ends, peaks at the midpoint
            transform.position = new Vector3(flat.x, flat.y + arc, flat.z);
            yield return null;
        }
        transform.position = targetPos;
    }
    IEnumerator BombImmuneRoutine(float duration)
    {
        isBombImmune = true;
        yield return new WaitForSeconds(duration);
        isBombImmune = false;
        bombImmuneRoutine = null;
    }
    // Called by skills that move this character's own transform (Korone's
    // Jump) or otherwise need it to hold still for a moment (Watame's Bomb
    // Push) - without this, FixedUpdate's normal WASD handling would fight
    // whatever the skill is doing to the Rigidbody/transform.
    public void SetSkillLock(bool locked)
    {
        isSkillLocked = locked;
        // FixedUpdate skips its usual "velocity.y = 0 every tick" reset
        // while locked, so gravity would otherwise accumulate downward
        // velocity unopposed for the whole locked window - once the floor's
        // collider catches it, that fights (and was winning against) any
        // manual transform lift a hop tries to do, like mounting settling
        // higher than ground level. Unlocking only turns gravity back on if
        // NOT still mounted - the elevated ride height has nothing solid
        // under it, so gravity has to stay off for the whole ride, not just
        // this brief hop, or it drifts back down afterward.
        rd.useGravity = locked ? false : !isMountedLocally;
        if (locked) rd.velocity = Vector3.zero;
    }
    // Client-local, same as SetSkillLock - call directly if already running
    // client-side (Callie/Noel's own aim-stage idiom), or via a skill's own
    // TargetRpc if (like Kanade's) it only ever triggers server-side.
    public void SetForcedFacing(bool forced, Vector2Int forcedDirection = default)
    {
        isFacingForced = forced;
        if (!forced) return;
        facingDir = forcedDirection;
        // Same exclusions CharacterMove's own rotation write already uses -
        // don't fight a locked/restricted/piloting-a-head-bomb body.
        if (!isInputLocked && InputRestriction != TutorialInputRestriction.BombOnly && !IsPilotingHeadBomb)
        {
            transform.rotation = Quaternion.LookRotation(new Vector3(facingDir.x, 0, facingDir.y));
        }
    }
    [Command]
    void CmdSpawnBomb()
    {
        // Snap to the same cell-center convention GridManager/GridSpawnerEditor use,
        // instead of a separate ad-hoc formula that could land between cells.
        Vector2Int coord = GridManager.Instance.WorldToGrid(transform.position);
        Vector3 spawnPos = GridManager.Instance.GridToWorld(coord);
        if (GridManager.Instance.IsOccupied(coord))
        {
            // Client already optimistically spent a bomb in NormalAttack(); give it back.
            TargetRefundBomb(connectionToClient);
            return;
        }

        BombBase bomb = Instantiate(Bomb_Prefab, spawnPos, Quaternion.identity);
        bomb.SetOwner(this);
        bomb.SetPower(bombPower);
        if (Time.time < bombFireExpiryTime)
        {
            bomb.SetLeavesLingeringFire(bombFireLingerDuration, bombFireTickInterval);
        }

        // Tutorial full-control flow (see LevelEventTrigger.LeftBombBlastRadius):
        // only levels that actually author that trigger hold the fuse open -
        // every other solo level keeps the normal timer-based explosion.
        Network_Manager manager = Network_Manager.singleton as Network_Manager;
        if (manager != null && manager.SoloModeActive && manager.CurrentSoloLevel != null
            && manager.CurrentSoloLevel.Events.Exists(e => e.Trigger == LevelEventTrigger.LeftBombBlastRadius))
        {
            bomb.HoldFuse();
            manager.TutorialBomb = bomb;
        }

        NetworkServer.Spawn(bomb.gameObject);
        // Already server-side here (unlike movement above) - set directly,
        // no Command round-trip needed. Only reached past the occupied-cell
        // early return, i.e. a bomb was actually placed, not just attempted.
        TutorialPlacedBomb = true;
    }
    [TargetRpc]
    void TargetRefundBomb(NetworkConnection conn)
    {
        bombAmount = Mathf.Min(bombAmount + 1, maxBombAmount);
        LocalPlayerHUD.Instance?.Refresh(this);
    }

    // Debug sandbox only - mid-session character swap, triggered by
    // SandboxPanelController's own character list. Mirrors
    // Network_Manager.OnServerSceneChanged's existing PlayerObject<->
    // CharacterBase replace pattern, just CharacterBase-to-CharacterBase
    // instead. Mount/debuff/skill-energy state intentionally does NOT carry
    // over - a clean respawn as the new character, which is the right
    // behavior for testing.
    [Command]
    public void CmdDebugSwapCharacter(int newCharacterID)
    {
        if (!Manager.SandboxModeActive) return;
        CharacterSelectComponent component = Manager.characterSelectComponentsList.Find(c => c.ID == newCharacterID);
        if (component == null || component.CharacterModel == null) return;

        CharacterBase replacement = Instantiate(component.CharacterModel, transform.position, transform.rotation);
        replacement.ConnectionID = ConnectionID;
        replacement.PlayerIdNumber = PlayerIdNumber;
        replacement.PlayerSteamID = PlayerSteamID;
        replacement.TeamID = TeamID;
        replacement.CharacterID = newCharacterID;
        replacement.PlayerName = PlayerName;
        replacement.lives = 99; // same generous sandbox allowance as the initial spawn
        // Same one-hit health default as the initial Sandbox spawn (see
        // Network_Manager.cs's own SandboxModeActive override right before
        // its InitialHealth() call) - without this, a freshly swapped-in
        // character fell back to its own prefab's much larger HealthBar-mode
        // maxHealth instead, silently undoing whatever health mode the
        // Sandbox panel's "Health: 1 Hit"/"Health: Normal" buttons had set.
        replacement.maxHealth = 1;
        replacement.InitialHealth();
        replacement.isInputLocked = false;

        NetworkServer.ReplacePlayerForConnection(connectionToClient, replacement.gameObject, ReplacePlayerOptions.KeepAuthority);

        Manager.Player_List.Remove(this);
        // replacement's own Start() has already subscribed its input
        // handlers by the time this object's OnDestroy() fires next frame -
        // InputComponent.Reset() would dispose/recreate playerInput and
        // wipe those fresh subscriptions too (see skipInputTeardown's comment).
        skipInputTeardown = true;
        // ReplacePlayerForConnection(KeepAuthority) just queued a
        // ChangeOwnerMessage for THIS identity (clearing isLocalPlayer
        // client-side while keeping hasAuthority) - that message only
        // flushes in NetworkClient's LateUpdate, but Destroy's own
        // host-mode client-side bookkeeping happens immediately. Destroying
        // this object in the same frame races the two and the client can
        // process ChangeOwner after the object's already gone locally
        // ("OnChangeOwner: Could not find object with netId ..."). One
        // frame's grace avoids it - same reason OnServerSceneChanged's own
        // Lobby->Game replace leaves the old object for Destroy to catch up
        // to instead of destroying it inline.
        StartCoroutine(DestroyNextFrame(gameObject));
    }
    IEnumerator DestroyNextFrame(GameObject target)
    {
        yield return null;
        NetworkServer.Destroy(target);
    }

    // Debug sandbox only - click-to-place, triggered by
    // SandboxPlacementController's own raycast. coord is already resolved
    // client-side (floor raycast + GridManager.WorldToGrid) - re-validated
    // here, not trusted, same as every other server-authoritative action on
    // this class.
    [Command]
    public void CmdPlaceSandboxObject(Vector2Int coord, int placeableId)
    {
        if (!Manager.SandboxModeActive) return;
        SandboxPlaceableData placeable = Manager.sandboxPlaceableList.Find(p => p.ID == placeableId);
        if (placeable == null || placeable.Prefab == null) return;
        // Never drop something on top of a standing character - that's the
        // one thing Sandbox placement can't just clear out of the way.
        if (GridManager.Instance.IsPlayerAt(coord)) return;
        // Same cell already has something sandbox-placed on it (or a map
        // obstacle like a destructible/pushable/bush) - swap it out instead
        // of silently rejecting the click, so re-picking a cell to try a
        // different object doesn't first require manually clearing it.
        ClearSandboxCell(coord);

        // Same obstacle-stacking formula as MapLoader.BlockPosition - floor
        // sits at y=0, and a block's pivot is centered half its own rendered
        // height above that.
        Vector3 floorPos = GridManager.Instance.GridToWorld(coord);
        Renderer prefabRenderer = placeable.Prefab.GetComponentInChildren<Renderer>();
        float height = prefabRenderer != null ? prefabRenderer.bounds.size.y : 1f;
        Vector3 spawnPos = floorPos + Vector3.up * (height * 0.5f);

        GameObject instance = Instantiate(placeable.Prefab, spawnPos, Quaternion.identity);
        CharacterBase placedCharacter = null;

        if (instance.TryGetComponent(out BombBase bomb))
        {
            bomb.SetOwner(this);
            bomb.SetPower(bombPower);
            bomb.SetCountsTowardBombLimit(false);

            // A placed homing summon (e.g. Botan's SSRB) needs a chase
            // target configured BEFORE it's spawned (see SSRBBomb.Start -
            // it reads chaseTarget the instant Start() runs, with no null
            // guard) - there's no caster to lock onto an enemy
            // automatically the way the real skill does, so find one the
            // same way BotanSkill itself would. Checked via IHomingSummon
            // (see its own file), not a concrete SSRBBomb type check - any
            // future character's similar summon is picked up here
            // automatically, with nothing here to update.
            if (instance.TryGetComponent(out IHomingSummon homingSummon))
            {
                Transform target = FindSandboxChaseTarget();
                if (target == null)
                {
                    Debug.LogWarning($"[Sandbox] {placeable.DisplayName} needs something to chase, but nothing's placed yet (no other character, Minion, or standing target) - place one first, then place this.");
                    Destroy(instance);
                    return;
                }
                homingSummon.Configure(target, 3, 0.3f);
            }
        }
        // A standing, uncontrolled "human" target (e.g. the no-skill Debug
        // character, as opposed to the Minion-based Dummy) - its own
        // Awake() already joined Network_Manager.SandboxTargetCharacters
        // instead of Player_List on its own (see SandboxStandingTargetMarker
        // on its prefab), so there's nothing left to move between lists
        // here. skipInputTeardown is forced true forever on it too: nobody
        // owns it, so isLocalPlayer never becomes true and none of its own
        // input ever gets bound, but OnDisable/OnDestroy's shared input-map
        // teardown (see skipInputTeardown's own comment) doesn't know
        // that - if this target is ever destroyed (Clear/replaced), that
        // teardown would still cut off the REAL local player's input right
        // along with it.
        else if (instance.TryGetComponent(out placedCharacter))
        {
            placedCharacter.skipInputTeardown = true;
            placedCharacter.lives = 99;
            // Inherited from the character prefab it's cloned from (~60 by
            // default) - any single hit should give obvious feedback
            // (reset to full instantly, see OnHealthDepleted's Sandbox
            // branch), not get lost somewhere in a multi-hit health pool
            // nobody can see draining.
            placedCharacter.maxHealth = 1;
        }

        NetworkServer.Spawn(instance);

        // InitialHealth() needs isServer to actually read true (set once
        // spawned), same ordering CmdDebugSwapCharacter/OnServerSceneChanged
        // already rely on - calling it before NetworkServer.Spawn above
        // would silently no-op.
        if (placedCharacter != null) placedCharacter.InitialHealth();
    }

    // Explicit "erase this cell" action (SandboxPlacementController's Clear
    // mode) - same cleanup CmdPlaceSandboxObject already does before
    // dropping a replacement, just without anything replacing it.
    [Command]
    public void CmdClearSandboxCell(Vector2Int coord)
    {
        if (!Manager.SandboxModeActive) return;
        ClearSandboxCell(coord);
    }

    // Destroys whatever sandbox placement currently occupies coord. Covers
    // three different shapes of "occupying": a GridCell-based placeable, a
    // placed Minion (Dummy), and a placed standing-character target (e.g.
    // "Dummy (Person)") - none of Minion/CharacterBase register as a
    // GridCell at all (see GridManager.IsPlayerAt's own comment on
    // characters/minions not registering as cells). Leaves Wall/Spawn/
    // MinionSpawn alone - the map's own authored layout, never a
    // placement's to clear.
    void ClearSandboxCell(Vector2Int coord)
    {
        if (GridManager.Instance.TryGetCell(coord, out GridCell existingCell))
        {
            if (existingCell.type != CellType.Wall && existingCell.type != CellType.Spawn && existingCell.type != CellType.MinionSpawn)
            {
                NetworkServer.Destroy(existingCell.gameObject);
            }
        }

        Minion placedMinion = Manager.Minion_List.Find(m => m != null && GridManager.Instance.WorldToGrid(m.transform.position) == coord);
        if (placedMinion != null) NetworkServer.Destroy(placedMinion.gameObject);

        CharacterBase placedTarget = Manager.SandboxTargetCharacters.Find(c => c != null && GridManager.Instance.WorldToGrid(c.transform.position) == coord);
        if (placedTarget != null)
        {
            Manager.SandboxTargetCharacters.Remove(placedTarget);
            NetworkServer.Destroy(placedTarget.gameObject);
        }
    }

    // Sandbox testing shortcut - instantly ready, regardless of resource
    // type (fills SP to Cost for a Cost-type skill, or clears whatever
    // cooldown is left on a Cooldown-type one), instead of waiting out the
    // real regen/cooldown while iterating on a test setup.
    [Command]
    public void CmdDebugRefillSkill()
    {
        if (!Manager.SandboxModeActive) return;
        skillComponent.DebugRefill();
    }

    // Sandbox testing shortcuts - the same permanent, stacking stat changes
    // a real BombCountItem/BombPowerItem/SpeedItem pickup grants
    // (AddBombCount/AddBombPower/AddMoveSpeed, all [Server]-only - a UI
    // button click only ever runs on the owning CLIENT, so each needs its
    // own Command wrapper the same way the item pickups themselves don't,
    // since Item.OnTriggerEnter is already [ServerCallback]).
    [Command]
    public void CmdDebugAddBombCount(int count)
    {
        if (!Manager.SandboxModeActive) return;
        AddBombCount(count);
    }
    [Command]
    public void CmdDebugAddBombPower(int power)
    {
        if (!Manager.SandboxModeActive) return;
        AddBombPower(power);
    }
    [Command]
    public void CmdDebugAddMoveSpeed(float amount)
    {
        if (!Manager.SandboxModeActive) return;
        AddMoveSpeed(amount);
    }
    // Lets a Sandbox test pick between the two health models a real match
    // can end up in (see GameModeConfig.overrideHealth / Network_Manager's
    // mode-based maxHealth override) without actually going through a full
    // match-start flow - oneHit true mirrors OneLife/MultiLife's forced
    // maxHealth = 1 (any hit kills), false restores this character's own
    // prefab maxHealth (HealthBar mode). Also fully heals either way, same
    // as InitialHealth, so switching mode never leaves her at some stale
    // currentHealth left over from before the switch.
    [Command]
    public void CmdDebugSetHealthMode(bool oneHit)
    {
        if (!Manager.SandboxModeActive) return;
        maxHealth = oneHit ? 1 : baseMaxHealth;
        currentHealth = maxHealth;
    }

    // "Full Reset" - wipes everything a test session could have left behind
    // except the player themselves and the map, so the next test starts
    // from a clean slate without reloading the whole scene.
    [Command]
    public void CmdDebugFullReset()
    {
        if (!Manager.SandboxModeActive) return;

        // Every placed object (Destructible/Pushable/Bush/Bomb/SSRB) is a
        // GridCell of some type - Wall/Spawn/MinionSpawn are the map's own
        // authored layout, left untouched (same exclusion ClearSandboxCell
        // uses for a single coord).
        foreach (GridCell cell in GridManager.Instance.GetAllCells())
        {
            if (cell == null) continue;
            if (cell.type == CellType.Wall || cell.type == CellType.Spawn || cell.type == CellType.MinionSpawn) continue;
            NetworkServer.Destroy(cell.gameObject);
        }

        // Placed standing-character targets (e.g. "Dummy (Person)") aren't
        // GridCell-based - see Network_Manager.SandboxTargetCharacters' own
        // comment. ToArray() snapshots before destroying, same reasoning as
        // GridManager.GetAllCells() - each one's own OnDestroy-adjacent
        // teardown doesn't mutate this list, but there's no reason to rely
        // on that holding forever.
        foreach (CharacterBase target in Manager.SandboxTargetCharacters.ToArray())
        {
            if (target != null) NetworkServer.Destroy(target.gameObject);
        }
        Manager.SandboxTargetCharacters.Clear();

        // "Only the player and the map left" also means this player's own
        // CmdDebugAddBombCount/Power/MoveSpeed testing bumps shouldn't
        // carry into the next test setup either - back to this
        // character's own actual baseline (see Awake), not some shared
        // default every character would otherwise get flattened to.
        maxBombAmount = baseMaxBombAmount;
        bombAmount = baseMaxBombAmount;
        bombPower = baseBombPower;
        moveSpeed = baseMoveSpeed;
        // Same reasoning - CmdDebugSetHealthMode's own one-hit toggle
        // shouldn't carry into the next test setup either.
        maxHealth = baseMaxHealth;
        currentHealth = baseMaxHealth;
        TargetSyncBombAmount(connectionToClient, bombAmount, maxBombAmount);
        TargetSyncBombPower(connectionToClient, bombPower);
        TargetSyncMoveSpeed(connectionToClient, moveSpeed);
    }

    // Mirrors BotanSkill.FindNearestEnemyOrMinion's own nearest-enemy-or-
    // minion search - a placed SSRB needs the same kind of target the real
    // skill would give it.
    Transform FindSandboxChaseTarget()
    {
        Transform nearest = null;
        float nearestDistance = float.MaxValue;
        foreach (CharacterBase candidate in Manager.Player_List)
        {
            if (candidate == this || candidate.isDead) continue;
            float distance = Vector3.Distance(candidate.transform.position, transform.position);
            if (distance < nearestDistance) { nearestDistance = distance; nearest = candidate.transform; }
        }
        // Sandbox's placed standing-character targets (e.g. "Dummy
        // (Person)") are deliberately kept OUT of Player_List - see
        // Network_Manager.SandboxTargetCharacters' own comment.
        foreach (CharacterBase candidate in Manager.SandboxTargetCharacters)
        {
            if (candidate == null || candidate == this || candidate.isDead) continue;
            float distance = Vector3.Distance(candidate.transform.position, transform.position);
            if (distance < nearestDistance) { nearestDistance = distance; nearest = candidate.transform; }
        }
        foreach (Minion minion in Manager.Minion_List)
        {
            if (minion == null || minion.isDead) continue;
            float distance = Vector3.Distance(minion.transform.position, transform.position);
            if (distance < nearestDistance) { nearestDistance = distance; nearest = minion.transform; }
        }
        return nearest;
    }
}

}