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
    // TODO: add more trigger types (score, position, etc.) as needed.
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
}
}
