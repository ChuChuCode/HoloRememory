using System;
using HR.Global;

namespace HR.Story{
public enum LevelEventTrigger
{
    // Fires once Network_Manager.Minion_List.Count <= TriggerValue.
    MinionsRemaining,
    // Fires once seconds-since-match-start >= TriggerValue (see
    // Network_Manager.IsEventTriggered for the exact calc).
    TimeElapsed,
    // Tutorial-style triggers - fire once the solo player has performed the
    // named action at least once (CharacterBase.TutorialMovedUp/Down/Left/
    // Right/PlacedBomb, CharacterSkillBase.TutorialUsedSkill). TriggerValue
    // is unused for these.
    MovedUp,
    MovedDown,
    MovedLeft,
    MovedRight,
    PlacedBomb,
    UsedSkill,
    PickedUpItem,
    // Fires once the solo level's specially-marked destructible block (a
    // text map's 'Y' cell, see MapLoader/DestructibleBlock.guaranteedDrop)
    // is destroyed - Network_Manager.TutorialBlockDestroyed.
    BlockDestroyed,
    // Fires once the solo character is hit hard enough to burn a life but
    // has more left (CharacterBase.IsWaitingToRespawn) - lets a tutorial
    // react to "the player just got blown up and is about to respawn"
    // without ending the match, as long as the level's own LivesOverride
    // (LevelConfig) gives the character more than 1 life to begin with.
    PlayerRespawning,
    // Fires once the solo player's current grid cell matches the most
    // recently destroyed DestructibleBlock's cell (see
    // Network_Manager.LastDestroyedBlockCoord, set by DestructibleBlock.Break()
    // regardless of game mode) - "walk onto the block you just blew up",
    // as opposed to PickedUpItem above which needs an item to have dropped
    // there and actually be collected. TriggerValue is unused.
    ReachedBlockPosition,
    // Fires once the solo player has placed a bomb that's being held open for
    // tutorial control (see BombBase.HoldFuse / CharacterBase.CmdSpawnBomb -
    // only levels that author this trigger hold the fuse at all) and has
    // walked outside every cell that bomb's blast would hit (including its
    // own cell). Detonating purely on a timer would mean the player can't
    // actually control when it goes off, so for a level that wants "you must
    // walk away before it explodes" to be a real, literal rule, this is the
    // trigger that enforces it - as a side effect of becoming true, it also
    // detonates the held bomb right then (see Network_Manager.IsEventTriggered),
    // the same way ReachedBlockPosition cleans up its own marker as a side
    // effect. TriggerValue is unused.
    LeftBombBlastRadius,
    // Fires once the solo player's current grid cell matches
    // Network_Manager.ApproachWaypointCoord, set by ShowApproachWaypoint -
    // deliberately a SEPARATE trigger/field from ReachedBlockPosition above,
    // even though both are "walk onto this one tile": the two markers can be
    // targeting different levels of progress at different sections of the
    // same level, and sharing one trigger meant whichever event with that
    // trigger got checked first that tick (MonitorLevelEvents evaluates
    // every remaining event every frame, not strictly in list order) could
    // fire using the OTHER marker's stale coordinate the moment it happened
    // to match - e.g. reaching the approach marker also satisfied the
    // level's own final "reached the exit" completion check in the same
    // tick, ending the level immediately. TriggerValue is unused.
    ReachedApproachWaypoint,
    // TODO: add more trigger types (score, position, etc.) as needed.
}

// Restricts which inputs CharacterBase will actually act on - lets a Solo
// Mode tutorial beat force "only moving works right now" or "only the bomb
// button works right now" instead of the player being free to do
// everything the moment isInputLocked lifts (see LevelEvent.
// SetsInputRestriction/InputRestrictionValue below, and CharacterBase.
// InputRestriction). None = no restriction beyond whatever isInputLocked/
// isSkillLocked already enforce - the default for every non-tutorial level.
public enum TutorialInputRestriction
{
    None,
    MovementOnly,
    BombOnly,
}

public enum LevelEventAction
{
    // Uses Dialogue - pauses input (same treatment as the intro dialogue),
    // plays it, resumes once dismissed.
    PlayDialogue,
    // Uses SpawnCount, via MinionSpawner.Instance.SpawnWave() - always
    // reuses the map's own MinionSpawner.minionPrefabs, not a per-event list.
    SpawnMinions,
    // Uses ControlName/PromptTextKey/PromptDuration - a lightweight "press
    // this key" hint (icon via the existing KeyIconSet + short text),
    // doesn't lock input, auto-hides after PromptDuration seconds regardless
    // of whether the player actually did it yet.
    ShowPrompt,
    // Ends the match as a win right now (calls Network_Manager.EndMatch()),
    // regardless of WinCondition/Minion_List - for a tutorial/non-combat
    // level that has no minions to clear at all (Minion_List.Count is
    // trivially 0 for those, so the existing ClearAllMinions win check
    // already reads this as a win with no further changes needed there).
    // Reuses the Dialogue field (optional) for a "congratulations" line
    // played BEFORE ending the match, instead of needing a second event on
    // the same trigger and relying on list-order to sequence them.
    CompleteLevel,
    // Highlights whatever cells the most recently-placed bomb will hit (same
    // GetBlastCells()/highlight-marker approach as Rui's Hawk Eye skill,
    // Network_Manager.ShowBombRangeWarning) for as long as that bomb exists,
    // clearing itself the instant it explodes - a visual "get out of here"
    // warning, no extra fields needed.
    ShowBombRangeWarning,
    // Spawns a TutorialWaypointMarker next to the (single, tutorial-only)
    // DestructibleBlock in the scene - found automatically, no authored
    // position needed - and points LevelEventTrigger.ReachedBlockPosition
    // at that spot instead of the block's own cell, so a later event can
    // fire once the player actually walks over to approach the block
    // (DestructibleBlock.Break() re-points it at the block's own former
    // cell once it's destroyed, for the "walk to the exit" beat after).
    ShowApproachWaypoint,
    // Finds the bomb the solo player just placed (Network_Manager.TutorialBomb,
    // only ever set when the level authors a LeftBombBlastRadius trigger) and
    // drops a TutorialWaypointMarker one tile past its blast range, in
    // whichever cardinal direction is clear first - "run here to be safe",
    // found automatically the same way ShowApproachWaypoint finds its own
    // spot, no authored position needed.
    ShowSafeZoneWaypoint,
    // No-op. For an event whose entire purpose is its OWN trigger's side
    // effect (LeftBombBlastRadius detonates the held bomb the instant it
    // becomes true) rather than anything the Action should additionally do -
    // every LevelEvent still needs some Action value, this is that value.
    None,
    // TODO: add more action types as needed.
}

// One scripted beat that can fire partway through a solo level - a trigger
// condition plus an action. Each entry fires at most once per match (see
// Network_Manager.MonitorLevelEvents) - a level that wants several waves
// just lists several entries with increasing TriggerValue, rather than this
// supporting a repeat/interval of its own.
[Serializable]
public class LevelEvent
{
    public LevelEventTrigger Trigger;
    public float TriggerValue;
    public LevelEventAction Action;
    public DialogueScript Dialogue;
    public int SpawnCount = 1;
    // Used when Action == ShowPrompt and the prompt should show a key icon
    // (leave ShowControlIcon unchecked for a text-only prompt, e.g. "pick up
    // the item" - nothing specific to press that instant). ControlKey is a
    // logical action (MoveUp, Bomb, ...), resolved to whatever the player's
    // CURRENT binding actually is via KeyBindingManager at the moment the
    // prompt fires (Network_Manager.FireLevelEvent) - not a hardcoded key
    // name, so a rebind (KeyBindPanel) is reflected immediately instead of
    // the tutorial showing a stale/wrong key.
    public bool ShowControlIcon;
    public BindableKey ControlKey;
    public string PromptTextKey;
    public float PromptDuration = 2.5f;
    // Optional - when true, firing THIS event also sets every solo player's
    // CharacterBase.InputRestriction to InputRestrictionValue, as a direct
    // consequence of this specific beat. Deliberately part of the event
    // itself rather than a separate LevelEvent sharing the same trigger -
    // MonitorLevelEvents evaluates every remaining event every frame, not
    // strictly in authored order (see LevelEventTrigger.ReachedApproachWaypoint's
    // own comment for a case where that already caused a bug), so a
    // separate event would have no reliable guarantee of firing before or
    // after this one in the same tick.
    public bool SetsInputRestriction;
    public TutorialInputRestriction InputRestrictionValue;
}
}
