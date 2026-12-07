using System.Collections.Generic;
using UnityEngine;
using HR.Network;
using HR.Network.Select;

namespace HR.Story{
public enum LevelWinCondition
{
    ClearAllMinions,
    // TODO: add SurviveTimer / ReachExit / Escort / etc. here as future solo
    // modes are designed - Network_Manager.CheckSoloWin() needs a branch per
    // new value when they're built.
}

// Auto-loaded from Assets/Resources/Data/Level (same pattern as
// CharacterSelectComponent/MapConfig) - drop a new asset in that folder to
// add a level, no code or array editing needed.
[CreateAssetMenu(fileName = "LevelConfig", menuName = "HoloBomber/Story/Level Config")]
public class LevelConfig : ScriptableObject
{
    // Unlock key used against SaveSystem: $"level:{LevelId}".
    public string LevelId;
    // Localization key (Story table) shown on the Level Select screen.
    public string DisplayNameKey;
    // Reuses the existing PvP arena map system as-is - a solo level is just
    // an existing arena played alone against Minions.
    public MapConfig Map;
    // Which character this level is played as - per-level, not a single
    // fixed default, so different levels can star different characters
    // (e.g. once dialogue content exists for more than just Watame).
    public CharacterSelectComponent Character;
    // 0 = unlocked by default.
    public int UnlockCost;
    // "" = no prerequisite; otherwise must already be unlocked first.
    public string RequiredLevelId;
    public LevelWinCondition WinCondition = LevelWinCondition.ClearAllMinions;
    // Off by default would silently change every existing level's behavior,
    // so this defaults on (matches SupplyRun always running today) - a
    // tutorial level (random airdrops mid-scripted-beat would be a mess)
    // is the one that should explicitly opt out, not the other way around.
    public bool EnableSupplyRun = true;
    // Optional - null skips straight to gameplay, no dialogue screen.
    public DialogueScript IntroDialogue;
    // 0 = use whatever GameSettings.Mode's GameModeConfig says (normally 1,
    // i.e. one hit and the match ends). Set above 1 for a level that wants
    // getting hit to respawn the player and keep going instead of ending the
    // match outright - e.g. a tutorial step the player might blow themselves
    // up on (see LevelEventTrigger.PlayerRespawning).
    public int LivesOverride;
    // Scripted beats that can fire partway through the match (dialogue,
    // extra minion waves) - see Network_Manager.MonitorLevelEvents. Empty is
    // fine; IntroDialogue above is unaffected either way.
    public List<LevelEvent> Events = new List<LevelEvent>();
}
}
