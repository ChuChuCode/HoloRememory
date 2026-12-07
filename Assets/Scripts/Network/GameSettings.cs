using Mirror;
using UnityEngine;
using UnityEngine.SceneManagement;
using HR.Network.Lobby;
using HR.UI;
using UnityEngine.Localization.Settings;
using HR.Save;

namespace HR.Network{
public class GameSettings : NetworkBehaviour
{
    public static GameSettings Instance;

    [SyncVar(hook = nameof(OnModeChanged))] public GameMode Mode = GameMode.OneLife;

    // A MapConfig.MapId (not a literal Unity scene name, despite the field
    // name - kept as-is since it's already wired through this SyncVar/hook/
    // SteamLobby's lobby-data sync, and renaming buys nothing functionally).
    // Network_Manager.ChangeScene looks up the matching MapConfig to decide
    // which actual scene to load (its own Scene, or the shared
    // Game_Map_Runtime for a text-file map). Synced (not just host-local) so
    // every client's map UI actually shows what the host picked, not just
    // the host's own screen.
    [SyncVar(hook = nameof(OnMapChanged))] public string MapName = "Game_Test_Scene";

    // Host cycles through these via LobbyController.NextTimeLimit/
    // PreviousTimeLimit, same arrow-cycling pattern as Mode/MapName. -1
    // means "no limit" (see LocalPlayerInfo.GetRemaining / LobbyController.
    // UpdateTimeLimitText for how each side displays/handles it).
    // TODO(temporary, for testing Sudden Death): remove the 60f entry once
    // testing is done - not a real option we want to ship.
    public static readonly float[] TimeLimitOptions = { 420f, 300f, 180f, 60f, -1f };

    [SyncVar(hook = nameof(OnTimeLimitChanged))] public float TimeLimit = 180f;

    // Multiplayer's equivalent of LevelConfig.EnableSupplyRun - whether
    // SupplyRun.cs's airdrop should run at all for this room. Solo levels
    // read their own LevelConfig flag instead (see SupplyRun.Start()); this
    // one's for PvP, synced the same way Mode/TimeLimit are.
    [SyncVar(hook = nameof(OnSupplyRunEnabledChanged))] public bool SupplyRunEnabled = true;

    // Shared by the Lobby's own display (LobbyController.UpdateTimeLimitText)
    // and the Create Room screen's picker (SteamLobby.PopulateTimeLimitDropdown)
    // so both always agree on how a given value reads.
    public static string FormatTimeLimit(float value)
    {
        if (value < 0f) return LocalizationSettings.StringDatabase.GetLocalizedString("UI", "lobby_time_limit_unlimited");
        int min = (int)value / 60;
        int sec = (int)value % 60;
        return string.Format("{0:00}:{1:00}", min, sec);
    }

    [SerializeField] GameModeConfig[] configs;
    // Read-only - lets LobbyController generate mode buttons the same way
    // it generates character buttons from characterSelectComponentsList.
    public GameModeConfig[] Configs => configs;

    void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }
    }

    // Applies the mode picked on the Create Room screen (SteamLobby.HostLobby
    // stashes it here since GameSettings doesn't exist yet at that point -
    // it only spawns once Lobby_Scene loads). OnStartServer (not Awake) so
    // this only ever runs on the host that's actually creating the lobby,
    // never on a joining client's own copy of this object.
    public override void OnStartServer()
    {
        if (Network_Manager.PendingInitialMode.HasValue)
        {
            Mode = Network_Manager.PendingInitialMode.Value;
            Network_Manager.PendingInitialMode = null;
        }
        if (Network_Manager.PendingInitialTimeLimit.HasValue)
        {
            TimeLimit = Network_Manager.PendingInitialTimeLimit.Value;
            Network_Manager.PendingInitialTimeLimit = null;
        }
        if (Network_Manager.PendingInitialSupplyRunEnabled.HasValue)
        {
            SupplyRunEnabled = Network_Manager.PendingInitialSupplyRunEnabled.Value;
            Network_Manager.PendingInitialSupplyRunEnabled = null;
        }
    }
    public GameModeConfig CurrentConfig()
    {
        foreach (GameModeConfig config in configs)
        {
            if (config.mode == Mode) return config;
        }
        Debug.LogWarning($"No GameModeConfig set up for {Mode}.");
        return null;
    }

    void OnModeChanged(GameMode oldMode, GameMode newMode)
    {
        if (SceneManager.GetActiveScene().name == "Lobby_Scene" && LobbyController.Instance != null)
        {
            LobbyController.Instance.UpdateModeText();
        }
        // Keep the room browser (anyone not yet joined) showing the current
        // mode too - only the host actually owns the Steam Lobby Data.
        if (NetworkServer.active && SteamLobby.Instance != null)
        {
            GameModeConfig config = CurrentConfig();
            SteamLobby.Instance.UpdateLobbyMode(config != null ? config.DisplayName : newMode.ToString());
        }
    }

    void OnMapChanged(string oldMap, string newMap)
    {
        if (SceneManager.GetActiveScene().name == "Lobby_Scene" && LobbyController.Instance != null)
        {
            LobbyController.Instance.UpdateMapText();
        }
        if (NetworkServer.active && SteamLobby.Instance != null)
        {
            SteamLobby.Instance.UpdateLobbyMap(newMap);
        }
    }

    // Called from the lobby UI - any connected client can set the room's
    // mode (same permission model as team/character selection already has).
    [Command(requiresAuthority = false)]
    public void CmdSetMode(GameMode mode)
    {
        Mode = mode;
    }

    void OnTimeLimitChanged(float oldValue, float newValue)
    {
        if (SceneManager.GetActiveScene().name == "Lobby_Scene" && LobbyController.Instance != null)
        {
            LobbyController.Instance.UpdateTimeLimitText();
        }
    }

    // Time limit is host-only to pick (LobbyController.change_time_limit
    // gates on NetworkServer.active before calling this), but synced so
    // every client's UI reflects the current pick.
    [Command(requiresAuthority = false)]
    public void CmdSetTimeLimit(float timeLimit)
    {
        TimeLimit = timeLimit;
    }

    // Map is host-only to pick (LobbyController.change_map gates on
    // NetworkServer.active before calling this), but synced so every
    // client's UI reflects the current pick.
    [Command(requiresAuthority = false)]
    public void CmdSetMap(string mapName)
    {
        MapName = mapName;
    }

    void OnSupplyRunEnabledChanged(bool oldValue, bool newValue)
    {
        if (SceneManager.GetActiveScene().name == "Lobby_Scene" && LobbyController.Instance != null)
        {
            LobbyController.Instance.UpdateSupplyRunText();
        }
    }

    // Supply run toggle is host-only to pick (LobbyController.change_supply_run
    // gates on NetworkServer.active before calling this), but synced so
    // every client's UI reflects the current pick.
    [Command(requiresAuthority = false)]
    public void CmdSetSupplyRunEnabled(bool value)
    {
        SupplyRunEnabled = value;
    }

    // Set by Network_Manager once, right after every character for a match
    // has spawned - NetworkTime.time (not Time.time), so every machine
    // agrees on the same instant regardless of local clock differences.
    //
    // A SyncVar instead of a ClientRpc deliberately - a fire-once RPC can
    // arrive before a given client (including the host's own client) has
    // actually finished loading the Game scene and re-created
    // MatchCountdownUI, silently doing nothing (same class of race as the
    // Lobby map/mode bug from earlier). A SyncVar is durable state: the
    // hook covers whoever's already watching when it changes, and
    // MatchCountdownUI.Start() separately pulls the current value itself
    // for whoever becomes ready after the fact - correct regardless of
    // which side initializes first.
    [SyncVar(hook = nameof(OnMatchCountdownChanged))] public double matchCountdownEndTime;

    void OnMatchCountdownChanged(double oldValue, double newValue)
    {
        ApplyMatchCountdown();
    }

    public void ApplyMatchCountdown()
    {
        float remaining = (float)(matchCountdownEndTime - NetworkTime.time);
        if (remaining > 0f) MatchCountdownUI.instance?.StartCountdown(remaining);
    }

    // Guards LocalPlayerInfo's own timer-expiry check - matchCountdownEndTime
    // alone isn't enough, since this object survives across matches
    // (DontDestroyOnLoad) and still holds the PREVIOUS match's timestamp
    // right up until WaitForAllPlayersLoadedThenStartMatch() gets around to
    // overwriting it (after the player-load wait + any intro dialogue, which
    // together can take several seconds - long enough for LocalPlayerInfo's
    // own Update() to already be ticking). Without this, GetRemaining()
    // reads against that stale leftover value and reads as "expired"
    // immediately, triggering Sudden Death during the 3-2-1 countdown itself
    // instead of at the real time limit. Reset to false right as that wait
    // begins (Network_Manager.WaitForAllPlayersLoadedThenStartMatch), set
    // true in the same place matchCountdownEndTime itself gets its real
    // value for the match that's actually starting.
    public bool MatchTimerArmed;

    // Set true by Network_Manager.EndMatch() the instant a winner's
    // decided, reset back to false at the start of the next match (same
    // spawn point matchCountdownEndTime gets refreshed at) - otherwise this
    // would still read true the next time MatchCountdownUI.Start() pulls
    // it, showing FINISH again the moment the next match begins. Same
    // SyncVar-not-RPC reasoning as matchCountdownEndTime above.
    [SyncVar(hook = nameof(OnMatchFinishedChanged))] public bool matchFinished;

    void OnMatchFinishedChanged(bool oldValue, bool newValue)
    {
        ApplyMatchFinished();
    }

    public void ApplyMatchFinished()
    {
        if (!matchFinished) return;
        MatchCountdownUI.instance?.ShowFinish();
        // Runs on every peer (this hook fires locally on each client, host
        // or not) - each one syncing its OWN local SaveSystem totals to the
        // global leaderboards, once per match. See SaveSystem.SyncStatsToCloud.
        SaveSystem.Instance?.SyncStatsToCloud();
    }
}
}
