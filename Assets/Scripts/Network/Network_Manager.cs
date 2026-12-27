using System.Collections;
using System.Collections.Generic;
using Mirror;
using UnityEngine.SceneManagement;
using UnityEngine;
using Steamworks;
using HR.UI;
using HR.Network.Select;
using HR.Network.Game;
using HR.Object.Player;
using HR.Network.Lobby;
using HR.Network.Result;
using HR.Map;
using HR.Object.Minions;
using HR.Story;
using HR.Save;
using HR.Global;
using UnityEngine.InputSystem;
using HR.Object.Skill;

namespace HR.Network{
public class Network_Manager : NetworkManager
{
    [Header("Lobby")]
    [SerializeField] PlayerObject PlayerObject_Prefab;
    // Same component Lobby_Scene's own GameSettings GameObject uses, pulled
    // out into a prefab so OnStartServer (below) can spawn it immediately on
    // ANY server start - Solo Mode never loads Lobby_Scene (see
    // StartSoloLevel), so it can no longer rely on that scene's copy to ever
    // spawn. Must also be added to this component's own "Registered
    // Spawnable Prefabs" list in the Inspector (Mirror requires that for any
    // prefab spawned from code, not just ones received over the network).
    [SerializeField] GameSettings GameSettingsPrefab;
    // Local-only visual (never NetworkServer.Spawn'd) - same ground-tile
    // marker Rui's Hawk Eye skill already uses to preview a bomb's blast
    // range, reused here for LevelEventAction.ShowBombRangeWarning.
    [SerializeField] GameObject bombRangeHighlightPrefab;
    public const int MaxPlayers = 8; // Number of selectable team colors (1..MaxPlayers) - teams can hold any number of players
    public List<PlayerObject> PlayersInfoList = new List<PlayerObject>();
    public PlayerObject LocalPlayerObject;
    [Header("Character Component")]
    public List<CharacterSelectComponent> characterSelectComponentsList = new List<CharacterSelectComponent>();
    [Header("Map Component")]
    public List<MapConfig> mapConfigList = new List<MapConfig>();
    // What the Lobby's map carousel (LobbyController.ChangeMap/UpdateMapText)
    // actually cycles through - mapConfigList itself stays unfiltered since
    // ChangeScene still needs to find a hidden map (tutorial, dev test maps)
    // by MapId when Solo Mode loads it directly.
    public List<MapConfig> SelectableMapList => mapConfigList.FindAll(m => m != null && m.Category == MapConfig.MapCategory.PvP);
    [Header("Sudden Death")]
    // See StartSuddenDeath/SuddenDeathRoutine below - must be a real
    // NetworkIdentity prefab (FallingBlock : NetworkBehaviour), not a
    // runtime-built GameObject, so remote clients in actual multiplayer
    // can replicate it correctly.
    [SerializeField] GameObject FallingBlockPrefab;
    [SerializeField] float suddenDeathTickInterval = 0.2f;
    [Header("Solo Mode")]
    // Auto-loaded from Assets/Resources/Data/Level, same pattern as
    // characterSelectComponentsList/mapConfigList above.
    public List<LevelConfig> levelConfigList = new List<LevelConfig>();
    // Set by StartSoloLevel(), read by OnServerAddPlayer/OnServerSceneChanged/
    // CheckSoloWin/EndMatchAfterDelay to branch solo-only behavior without
    // touching the existing multiplayer paths.
    public bool SoloModeActive;
    public LevelConfig CurrentSoloLevel;
    // Set by DestructibleBlock.Break() when the one block it marked
    // guaranteedDrop (the tutorial's own, see MapLoader's 'Y' cell) is
    // destroyed - read by IsEventTriggered(LevelEventTrigger.BlockDestroyed).
    // Reset to false at the start of each match (OnServerSceneChanged's
    // "Game" branch) alongside matchEnding.
    public bool TutorialBlockDestroyed;
    // Set by DestructibleBlock.Break() (every game mode, harmless when
    // SoloModeActive is false) - see LevelEventTrigger.ReachedBlockPosition.
    // Reset at the start of each solo level's MonitorLevelEvents() below so a
    // previous level's coord can't carry over.
    public Vector2Int? LastDestroyedBlockCoord;
    // The TutorialWaypointMarker spawned alongside LastDestroyedBlockCoord
    // above (Solo Mode only) - destroyed once IsEventTriggered's
    // ReachedBlockPosition case fires, so the marker disappears exactly
    // when the player reaches it instead of lingering after the beat ends.
    public GameObject LastDestroyedBlockMarker;
    // Set by ShowApproachWaypoint - kept separate from LastDestroyedBlockCoord
    // above (see LevelEventTrigger.ReachedApproachWaypoint) so the two
    // "walk onto this tile" phases can never accidentally satisfy each
    // other's check.
    public Vector2Int? ApproachWaypointCoord;
    // Set by CharacterBase.CmdSpawnBomb only when the current level actually
    // authors a LeftBombBlastRadius event - that bomb's fuse is held open
    // (see BombBase.HoldFuse) until IsEventTriggered's LeftBombBlastRadius
    // case below detonates it directly, once the player has walked clear.
    public BombBase TutorialBomb;
    public List<CharacterBase> Player_List = new List<CharacterBase>();
    // Populated/cleaned up by Minion itself (Awake/OnDestroy) - same
    // per-machine local list pattern as Player_List, read by
    // ExplosionSegment to damage mobs the same way it damages players.
    public List<Minion> Minion_List = new List<Minion>();
    [Header("Debug Sandbox")]
    // Auto-loaded from Assets/Resources/Data/SandboxPlaceable, same pattern
    // as characterSelectComponentsList/mapConfigList above - read by
    // CharacterBase.CmdPlaceSandboxObject and SandboxPanelController's own
    // placeable button list.
    public List<SandboxPlaceableData> sandboxPlaceableList = new List<SandboxPlaceableData>();
    // Placed, uncontrolled standing-character targets (e.g. "Dummy
    // (Person)") - deliberately kept OUT of Player_List. A character whose
    // prefab carries SandboxStandingTargetMarker joins this list instead of
    // Player_List straight from its own Awake() (see CharacterBase.Awake's
    // own comment), since every Player_List entry elsewhere is assumed to
    // map to a real connection (CheckGameOver's team-counting, the
    // Lobby/Result scene-transition loops). Being left out of Player_List
    // would otherwise make these invisible to anything that only checks
    // Player_List/Minion_List for a valid damage target (ExplosionSegment,
    // NoelSkill, BotanSkill, CallieSkill, FallingBlock, GridManager.IsPlayerAt -
    // all extended to check this too).
    public List<CharacterBase> SandboxTargetCharacters = new List<CharacterBase>();
    // Set by StartSandbox() - deliberately its own flag, NOT SoloModeActive,
    // so none of Solo's win-condition/tutorial-event logic (CheckSoloWin,
    // MonitorLevelEvents, etc.) accidentally engages for a sandbox session.
    public bool SandboxModeActive;
    // Stashed by StartSandbox(), read once by OnServerAddPlayer's own
    // sandbox branch - the in-sandbox character picker
    // (SandboxPanelController/CmdDebugSwapCharacter) is how you actually
    // change character afterward, this is just the starting pick.
    int sandboxStartingCharacterId;
    // Set by SteamLobby.HostLobby() from the Create Room screen's mode
    // picker, before GameSettings exists (it only spawns once Lobby_Scene
    // loads) - GameSettings.OnStartServer applies and clears this once it
    // does. Null on every machine that isn't actively creating a lobby right
    // now, including this same host for every match after the first.
    public static GameMode? PendingInitialMode;
    // Same stash pattern as PendingInitialMode - set by SteamLobby.HostLobby()
    // from the Create Room screen's time limit picker, applied once by
    // GameSettings.OnStartServer() the moment it spawns in Lobby_Scene.
    public static float? PendingInitialTimeLimit;
    // Same stash pattern as PendingInitialMode/PendingInitialTimeLimit - set
    // by SteamLobby.HostLobby() from the Create Room screen's supply run
    // toggle, applied once by GameSettings.OnStartServer() the moment it
    // spawns in Lobby_Scene.
    public static bool? PendingInitialSupplyRunEnabled;
    // Set by OnClientDisconnect below when the connection drops for a reason
    // we didn't choose (host crashed/quit, or we got kicked) - survives the
    // Main_Scene reload since it's static, same pattern as
    // ModeSelectPanel.ReturnToGameUI, so Main_Scene can route straight back
    // to the lobby browser instead of stranding the player on Title with no
    // explanation. There's no real host migration here - this is the
    // fallback for when the host disappears mid-session.
    public static bool ReturnToLobbyBrowser = false;
    int Player_num = 0;
    // Guards against CheckGameOver() (last team standing) and the match
    // timer (time's up) both trying to end the match at once.
    bool matchEnding = false;
    // Whole match-start window, countdown display included - MatchCountdownUI
    // shows this as "3, 2, 1" (one per second) then "Start" for the final
    // second (see its own startFlashDuration), so 4s here reads as 3
    // numbers + 1 Start beat, not a literal 4-count. Input/minion-wander/
    // SP-regen/match-timer-start all wait for the same total, so nothing
    // goes live before "Start" finishes showing.
    [SerializeField] float matchStartLockDuration = 4f;
    // Was in Start() - but LobbyController.Start() (a different GameObject)
    // reads characterSelectComponentsList/mapConfigList too, and Unity only
    // guarantees ALL Awakes run before ANY Starts, not any ordering between
    // different objects' own Start() calls. In the Editor this apparently
    // always resolved in our favor by luck of load order; in an actual
    // build it didn't, so the Lobby's map/mode carousel could still be
    // sitting on its placeholder text when LobbyController.Start() ran.
    public override void Awake()
    {
        // Initial CharacterSelectComponent
        var playerObjects = Resources.LoadAll("Data/Character");
        foreach (var playerobject in playerObjects)
        {
            characterSelectComponentsList.Add(playerobject as CharacterSelectComponent);
        }
        // Initial MapConfig
        var mapObjects = Resources.LoadAll("Data/Map");
        foreach (var mapObject in mapObjects)
        {
            mapConfigList.Add(mapObject as MapConfig);
        }
        // Initial LevelConfig
        var levelObjects = Resources.LoadAll("Data/Level");
        foreach (var levelObject in levelObjects)
        {
            levelConfigList.Add(levelObject as LevelConfig);
        }
        // Initial SandboxPlaceableData
        var sandboxPlaceableObjects = Resources.LoadAll("Data/SandboxPlaceable");
        foreach (var sandboxPlaceableObject in sandboxPlaceableObjects)
        {
            sandboxPlaceableList.Add(sandboxPlaceableObject as SandboxPlaceableData);
        }
        base.Awake();
    }
    // GameSettings used to only ever exist as a scene object placed inside
    // Lobby_Scene, spawned whenever Mirror's own NetworkServer.SpawnObjects()
    // ran for that scene. That's no longer good enough now that Solo Mode
    // skips Lobby_Scene entirely (see StartSoloLevel) - MapLoader,
    // LocalPlayerInfo, MatchCountdownUI, etc. all assume GameSettings.Instance
    // exists for the whole match. Spawning it here instead - on literally any
    // server start (solo, multiplayer host, or a dedicated Edgegap server) -
    // covers Solo too, and runs before OnServerAddPlayer/OnServerSceneChanged
    // either way need it.
    //
    // For multiplayer this is a no-op: by the time OnStartServer fires here,
    // Lobby_Scene (and its own scene-placed GameSettings) has already loaded,
    // so GameSettings.Instance is already set and this guard skips spawning
    // a second one.
    public override void OnStartServer()
    {
        base.OnStartServer();
        if (GameSettings.Instance == null && GameSettingsPrefab != null)
        {
            GameObject gameSettings = Instantiate(GameSettingsPrefab.gameObject);
            NetworkServer.Spawn(gameSettings);
        }
    }
    public override void OnServerAddPlayer(NetworkConnectionToClient conn)
    {
        // A match already running has no spectator/late-join state to put a
        // fresh connection into - rather than leaving it connected with no
        // player object (silently stuck), reject it outright. Solo Mode and
        // Sandbox Mode both never load Lobby_Scene at all (see
        // StartSoloLevel/StartSandbox) - their one and only connection (the
        // host itself) arrives straight from whatever scene it was started
        // from, so both are exempted from this gate instead of being rejected.
        if (SceneManager.GetActiveScene().name != "Lobby_Scene" && !SoloModeActive && !SandboxModeActive)
        {
            conn.Disconnect();
            return;
        }
        // print(PlayersInfoList.Count);
        // print(Player_num);
        // ******Spawn Twice when Rematch
        if (PlayersInfoList.Count != Player_num)
        {
            PlayerObject player = Instantiate(PlayerObject_Prefab);
            // Set connectID, PlayerID, SteamID
            // Start from 0
            player.ConnectionID = conn.connectionId;
            // Start frome 1
            player.PlayerIdNumber = PlayersInfoList.Count + 1;
            // Steam ID -> For player Info. SteamLobby.Instance is null under
            // the KCP fallback (no Steam running) - PlayerSteamID just stays
            // 0 in that case, there's no Steam lobby membership to look up.
            if (SteamLobby.Instance != null)
            {
                player.PlayerSteamID = (ulong)SteamMatchmaking.GetLobbyMemberByIndex((CSteamID)SteamLobby.Instance.CurrentLobbyID,PlayersInfoList.Count);
            }
            // instantiating a "Player" prefab gives it the name "Player(clone)"
            // => appending the connectionId is WAY more useful for debugging!
            player.name = $"{player.name} [connId={conn.connectionId}]";
            // Auto-spread new joiners across the 8 colors by default; teams
            // can be uneven and players can freely re-pick afterward (see
            // PlayerObject.CanTeamJoin), including matching someone else's
            // color - asymmetric team sizes are allowed.
            player.TeamID = NextAutoTeam();
            NetworkServer.AddPlayerForConnection(conn, player.gameObject);

            // Add when PlayerObject in OnStartClient
            // PlayersInfoList.Add(player);

            // Solo mode skips the human Lobby step entirely (no Ready, no
            // character pick, no Lobby_Scene load at all - see
            // StartSoloLevel) - straight from whatever scene Solo Mode was
            // started from to the chosen level's arena, reusing the exact
            // same Game spawn branch below (OnServerSceneChanged) as
            // multiplayer.
            if (SandboxModeActive)
            {
                player.CharacterID = sandboxStartingCharacterId;
                // Same reasoning as the solo branch below - nothing else
                // sets GameSettings.MapName outside the Lobby's own map
                // carousel, which Sandbox (same as Solo) skips entirely.
                if (GameSettings.Instance != null) GameSettings.Instance.MapName = "test_01";
                ChangeScene("test_01");
                onlineScene = multiplayerOnlineScene;
            }
            else if (SoloModeActive && CurrentSoloLevel != null)
            {
                player.CharacterID = CurrentSoloLevel.Character != null ? CurrentSoloLevel.Character.ID : -1;
                // Multiplayer keeps this in sync via LobbyController.change_map
                // (host picks a map in the Lobby UI) - solo skips that whole
                // step, so nothing else ever sets it. Without this,
                // GameSettings.MapName stays at its hardcoded default
                // ("Game_Test_Scene") and MapLoader.ResolveConfig() resolves
                // to THAT MapConfig instead of the chosen level's.
                if (GameSettings.Instance != null) GameSettings.Instance.MapName = CurrentSoloLevel.Map.MapId;
                ChangeScene(CurrentSoloLevel.Map.MapId);
                // Restore onlineScene now - see StartSoloLevel's comment for
                // why this can't just happen synchronously right after
                // StartHost() there. By the time this solo branch runs,
                // Mirror's host-mode local client has already connected and
                // authenticated (that's what triggered OnServerAddPlayer in
                // the first place), so the race window that matters has
                // already safely passed.
                onlineScene = multiplayerOnlineScene;
            }
        }
    }
    // Stashed by StartSoloLevel, restored by OnServerAddPlayer's solo branch
    // once it's safe to (see both comments).
    string multiplayerOnlineScene;
    // Called by LevelSelectPanel once a level (and its optional intro
    // dialogue) is confirmed - no Steam lobby involved, just a direct local
    // host start.
    public void StartSoloLevel(LevelConfig level)
    {
        SoloModeActive = true;
        CurrentSoloLevel = level;
        // GameSettings is a DontDestroyOnLoad singleton (survives the
        // StopHost() a finished match or a mid-match leave does), so a
        // replay otherwise starts with matchFinished still true from last
        // time. The existing reset inside OnServerSceneChanged (once the new
        // Map scene is actually live) is too late for this specifically -
        // the new scene's own MatchCountdownUI.Start() can run and read the
        // still-stale value before that server callback gets to fire,
        // flashing FINISH the instant the level opens. Clearing it here,
        // before StartHost() even begins loading anything, closes that race
        // outright rather than depending on callback ordering.
        if (GameSettings.Instance != null) GameSettings.Instance.matchFinished = false;
        // Mirror's StartHost() auto-loads onlineScene (Lobby_Scene) before
        // anything else - fine for multiplayer (that's the whole point of
        // the Lobby), but Solo has no use for it at all.
        //
        // Restoring onlineScene synchronously right after this StartHost()
        // call (as an earlier version of this method did) is a race: the
        // host's own local client only actually connects/authenticates (and
        // reads onlineScene, to decide whether to wait for a scene-change
        // message before calling NetworkClient.AddPlayer() - see Mirror's
        // NetworkManager.OnClientAuthenticated) on a LATER tick, not
        // synchronously inside this call. Restoring here raced that and lost
        // every time: onlineScene was already back to "Lobby_Scene" by the
        // time Mirror read it, so it waited forever for a SceneMessage that
        // StartSoloLevel never sends, and NetworkClient.AddPlayer() (hence
        // OnServerAddPlayer, hence the actual scene change below) never
        // fired at all - no exception, just a permanently black screen.
        // Restoring it instead from inside OnServerAddPlayer's solo branch
        // (once that's already running, proving the race window has passed)
        // avoids this.
        multiplayerOnlineScene = onlineScene;
        onlineScene = "";
        StartHost();
    }
    // Called by LeaveGamePanel when Solo Mode's own host leaves mid-match via
    // the ESC menu - same effective exit EndMatchAfterDelay's own solo branch
    // uses (back to level select, host torn down), but setting matchEnding
    // first instead of going through EndMatch() itself: StopHost() disconnects
    // the local connection, which runs OnServerDisconnect -> CheckGameOver()
    // on the way out, and with only one player, removing it from Player_List
    // right before that check makes it read as "0 alive" and call EndMatch()
    // - flashing GameSettings.matchFinished's FINISH banner for a match the
    // player quit out of, not actually finished. The matchEnding guard
    // EndMatch() itself already checks stops that.
    public void LeaveSoloMatch()
    {
        if (!SoloModeActive) return;
        matchEnding = true;
        SoloModeActive = false;
        CurrentSoloLevel = null;
        ModeSelectPanel.ReturnToGameUI = true;
        ModeSelectPanel.ReturnToLevelSelect = true;
        StopHost();
    }
    // Debug/sandbox test map (see MapConfig.MapCategory.Test, "test_01" -
    // already hidden from the Lobby's map carousel, never referenced by any
    // LevelConfig, open floor plan) - same direct host-start shape as
    // StartSoloLevel, but with no LevelConfig/win condition at all.
    // startingCharacterId is just the INITIAL pick - DebugSandboxBootstrap
    // calls this with a fixed default, since the in-sandbox character picker
    // (SandboxPanelController/CmdDebugSwapCharacter) is how you actually
    // change it afterward.
    public void StartSandbox(int startingCharacterId)
    {
        SandboxModeActive = true;
        sandboxStartingCharacterId = startingCharacterId;
        // Network_Manager is a DontDestroyOnLoad singleton - without this a
        // second sandbox session in the same play session would start with
        // stale (destroyed) references left over from the last one.
        SandboxTargetCharacters.Clear();
        if (GameSettings.Instance != null) GameSettings.Instance.matchFinished = false;
        // Same onlineScene dance as StartSoloLevel - see its own comment for
        // why this can't just be restored synchronously right after
        // StartHost().
        multiplayerOnlineScene = onlineScene;
        onlineScene = "";
        StartHost();
    }
    // Called by LeaveGamePanel when leaving the sandbox mid-session via the
    // ESC menu - same shape as LeaveSoloMatch (matchEnding guard first, then
    // StopHost(), no ChangeScene("Lobby_Scene") since Sandbox never set up
    // any of the Lobby's own GameSettings/PlayerObject hookups either).
    // Unlike LeaveSoloMatch, doesn't set ReturnToLevelSelect - that routes to
    // the Solo tutorial's own Level Select screen, which Sandbox was never
    // launched from and has no reason to land on; ReturnToGameUI alone is
    // enough to skip back past Title.
    public void LeaveSandbox()
    {
        if (!SandboxModeActive) return;
        matchEnding = true;
        SandboxModeActive = false;
        // NOT ReturnToGameUI - that lands on Multiplayer's Host/Join screen,
        // which Sandbox never went through in the first place (see
        // StartSandbox). ReturnToModeSelect lands back on Mode Select itself.
        ModeSelectPanel.ReturnToModeSelect = true;
        StopHost();
    }
    // Prefer a color nobody currently in the room is using, so a fresh
    // joiner doesn't land on the same color as an existing player by luck
    // of the count (players are free to re-pick, so a plain round robin by
    // count can drift onto an already-occupied color).
    int NextAutoTeam()
    {
        HashSet<int> usedTeams = new HashSet<int>();
        foreach (PlayerObject player in PlayersInfoList)
        {
            usedTeams.Add(player.TeamID);
        }
        for (int team = 1; team <= MaxPlayers; team++)
        {
            if (!usedTeams.Contains(team)) return team;
        }
        // All colors already taken - fall back to round robin (best effort share).
        return (PlayersInfoList.Count % MaxPlayers) + 1;
    }
    public override void OnServerConnect(NetworkConnectionToClient conn)
    {
        Player_num++;
    }
    public override void OnServerDisconnect(NetworkConnectionToClient conn)
    {
        // Find the mid-match character for this connection (if any) before
        // the base call destroys it (ReplacePlayerForConnection made this
        // the connection's actual player object when the match started, so
        // Mirror's own disconnect handling already tears it down - nothing
        // currently removes the now-dead reference from Player_List though,
        // which would crash the next CheckGameOver() call).
        CharacterBase disconnectedCharacter = Player_List.Find(p => p != null && p.ConnectionID == conn.connectionId);
        
        // TODO(disconnect self-destruct): notify everyone before the object
        // is torn down below - this is the hook a future disconnect
        // "self-destruct" animation plays from (see
        // CharacterBase.OnDisconnect), not wired to anything yet. Once that
        // exists, the NetworkServer.Destroy() below needs to be deferred
        // until the animation finishes instead of firing immediately via
        // base.OnServerDisconnect().
        disconnectedCharacter?.RpcOnDisconnect();

        base.OnServerDisconnect(conn);
        Player_num--;

        if (disconnectedCharacter != null)
        {
            Player_List.Remove(disconnectedCharacter);
            // A remaining player leaving mid-match should end the match
            // once at most one player is left, same as if they'd been
            // eliminated. If the HOST leaves instead, StopHost() (already
            // wired to the leave button) tears down the whole server for
            // everyone before this would even run.
            CheckGameOver();
        }
    }
    public override void OnStopServer()
    {
        Player_num = 0;
    }
    // Fires on every remaining client when the connection drops for ANY
    // reason - voluntary leave (PlayerObject.LeaveGame), host crash/quit, or
    // getting kicked. A voluntary leave already set ReturnToGameUI right
    // before calling StopHost/StopClient; anything else reaching here wasn't
    // our choice, so route back to the lobby browser instead of the plain
    // Title screen.
    public override void OnClientDisconnect()
    {
        // ReturnToModeSelect is Sandbox's own version of a voluntary leave
        // (see LeaveSandbox) - same "already handled, don't also route to
        // the lobby browser" reasoning as ReturnToGameUI.
        if (!ModeSelectPanel.ReturnToGameUI && !ModeSelectPanel.ReturnToModeSelect)
        {
            ReturnToLobbyBrowser = true;
        }
        base.OnClientDisconnect();
    }
    public override void OnServerSceneChanged(string newSceneName)
    {
        // base.ServerChangeScene(newSceneName);
        /// Lobby Scene
        if (newSceneName.StartsWith("Lobby_Scene"))
        {
            if (!NetworkClient.ready)
            {
                NetworkClient.Ready();
            }
            // Delete all PlayerObject - Player_List is only ever populated
            // while a match is running (see the "Game" branch below), so a
            // non-empty list here means we're returning FROM one, regardless
            // of which specific map scene it was. (Previously checked
            // SceneManager.GetActiveScene().name == "Game_Scene", but no
            // scene is ever actually named that - real matches use whatever
            // GameSettings.MapName/MapConfig.SceneName says, e.g.
            // "Game_Test_Scene" - and by the time OnServerSceneChanged runs,
            // the active scene is already newSceneName (Lobby_Scene) anyway.
            // This whole block was dead code: old match characters were
            // never destroyed or swapped back to PlayerObject, so they kept
            // running via DontDestroyOnLoad with all their end-of-match state
            // (health, bombAmount, isHoldingBomb, mount, debuffs...) straight
            // into the next match, and their still-live input bindings could
            // fire (e.g. auto-placing a bomb the instant a new life spawned).
            if (Player_List.Count > 0)
            {
                foreach(CharacterBase playerobject in Player_List)
                {
                    PlayerObject gameplayInsance = PlayersInfoList.Find(player => player.ConnectionID == playerobject.ConnectionID);
                    // Use gameplayInsance's OWN connectionToClient, not
                    // playerobject's copy of it - KeepAuthority (see the
                    // Lobby->Game swap below) never cleared gameplayInsance's
                    // ownership, so Mirror's ReplacePlayerForConnection
                    // rejects the swap ("already owned by a different
                    // connection") the instant these two references aren't
                    // the exact same NetworkConnectionToClient instance,
                    // which host-mode's local connection doesn't reliably
                    // stay across the scene change. Sourcing conn from the
                    // object we're restoring ownership to is always
                    // consistent by construction.
                    NetworkServer.ReplacePlayerForConnection(gameplayInsance.connectionToClient,gameplayInsance.gameObject,ReplacePlayerOptions.KeepAuthority);
                    // Delete CharacterBase
                    NetworkServer.Destroy(playerobject.gameObject);
                }
                Player_List.Clear();
            }
            foreach (PlayerObject player in PlayersInfoList)
            {
                // Ready still resets - everyone has to re-confirm before the
                // next match starts - but CharacterID carries over so each
                // player's already-picked character stays selected/shown in
                // the lobby instead of forcing a re-pick every round.
                player.Ready = false;
            }
            // Set LocalPlayer ** need to change to client
            LobbyController.Instance.LocalPlayerController = LocalPlayerObject;
            // Update UI
            LobbyController.Instance.UpdatePlayerList();
        }
        /// Game Scene
        if (newSceneName.StartsWith("Game") )
        {
            matchEnding = false;
            TutorialBlockDestroyed = false;
            // Spawn points are no longer scoped by team/color (a color isn't
            // a strict side of the map anymore) - everyone draws from the
            // same random pool, tracked here so nobody doubles up.
            HashSet<Vector2Int> usedSpawnCoords = new HashSet<Vector2Int>();
            foreach (PlayerObject player in PlayersInfoList)
            {
                NetworkConnectionToClient conn = player.connectionToClient;
                // GameObject oldPlayer = conn.identity.gameObject;
                // Spawn Prefab
                CharacterSelectComponent characterModelComponent = characterSelectComponentsList.Find(component => component.ID == player.CharacterID);
                CharacterBase characterModel = characterModelComponent.CharacterModel;
                CharacterBase gameplayInsance;

                Vector3 SpawnPosition = GridManager.Instance.GetRandomUnusedSpawnPosition(usedSpawnCoords);
                // Face toward the arena center
                Quaternion rotation = Quaternion.LookRotation(Vector3.zero - SpawnPosition);
                gameplayInsance = Instantiate(characterModel,SpawnPosition,rotation);
                // // Set Layer to all child
                // Transform[] children = gameplayInsance.GetComponentsInChildren<Transform>(includeInactive: true);
                // foreach(Transform child in children)
                // {
                //     child.gameObject.layer = PlayerLayer;
                // }
                
                gameplayInsance.ConnectionID = player.ConnectionID;
                gameplayInsance.PlayerIdNumber = player.PlayerIdNumber;
                gameplayInsance.PlayerSteamID = player.PlayerSteamID;
                gameplayInsance.TeamID = player.TeamID;
                gameplayInsance.CharacterID = player.CharacterID;
                gameplayInsance.PlayerName = player.PlayerName;
                // Reset for this match's load-wait cycle - gameplayInsance's
                // own OnStartAuthority() (the owning client only) sets this
                // back to true once that client's load actually finishes;
                // see WaitForAllPlayersLoadedThenStartMatch below.
                player.MatchLoaded = false;
                // NetworkServer.Destroy(oldPlayer);
                
                // Ensure the client is ready before replacing the player
                if (!NetworkClient.ready)
                {
                    NetworkClient.Ready();
                }
                // NetworkServer.Spawn(gameplayInsance.gameObject);
                NetworkServer.ReplacePlayerForConnection(conn,gameplayInsance.gameObject,ReplacePlayerOptions.KeepAuthority);
                // OneLife/MultiLife force everyone to the same maxHealth (1
                // hit kill, regardless of character). HealthBar leaves each
                // character's own prefab maxHealth alone, so per-character
                // tankier/frailer differences still apply.
                GameModeConfig modeConfig = GameSettings.Instance != null ? GameSettings.Instance.CurrentConfig() : null;
                if (modeConfig != null)
                {
                    if (modeConfig.overrideHealth) gameplayInsance.maxHealth = modeConfig.maxHealth;
                    gameplayInsance.lives = modeConfig.lives;
                }
                // A solo level can give its character more lives than the
                // mode's own default - e.g. the tutorial, so blowing yourself
                // up on your own bomb respawns you with a "try again" instead
                // of ending the level (LevelEventTrigger.PlayerRespawning).
                if (SoloModeActive && CurrentSoloLevel != null && CurrentSoloLevel.LivesOverride > 0)
                {
                    gameplayInsance.lives = CurrentSoloLevel.LivesOverride;
                }
                // Sandbox testing shouldn't end the whole session just
                // because a test character got hit once - same idea as
                // LivesOverride above, just a flat generous number instead
                // of a per-level value (there's no LevelConfig here at all).
                if (SandboxModeActive) gameplayInsance.lives = 99;
                // Default Sandbox straight into OneLife's "any hit kills"
                // health model (see CharacterBase.CmdDebugSetHealthMode's
                // own comment) - testing whether something is actually
                // lethal is the common case, and this character's own much
                // larger HealthBar-mode maxHealth would otherwise silently
                // absorb the first several hits before a kill visibly
                // confirms anything. The Sandbox panel's own "Health:
                // Normal"/"Health: 1 Hit" buttons still switch freely from
                // here if a test specifically needs the other model.
                if (SandboxModeActive) gameplayInsance.maxHealth = 1;
                // Now actually spawned/server-authoritative, so isServer reads
                // correctly - sets currentHealth = maxHealth instead of
                // relying on the SyncVar's hardcoded default of 1.
                gameplayInsance.InitialHealth();
                // Defaults true on the prefab already - set explicitly here
                // too so intent isn't just an implicit field default.
                gameplayInsance.isInputLocked = true;

                // Player_List.Add(gameplayInsance);
                // All Player Info *** need to change to client
                // CharacterInfoPanel.Instance.RpcAdd_to_Info(characterModelComponent.CharacterImage,gameplayInsance.gameObject);
            }
            // Reset from the last match - otherwise MatchCountdownUI would
            // still see it as true and flash FINISH again the instant this
            // new match starts.
            if (GameSettings.Instance != null)
            {
                GameSettings.Instance.matchFinished = false;
                // Solo levels aren't bound by the multiplayer match timer -
                // clearing minions can take as long as it takes. Without
                // this, whatever TimeLimit carried over from the last
                // multiplayer lobby (or the 180s default) could cut a solo
                // level short with an ambiguous "still alive but out of
                // time" outcome.
                if (SoloModeActive || SandboxModeActive) GameSettings.Instance.TimeLimit = -1f;
            }
            // Don't arm the countdown yet - everyone's isInputLocked stays
            // true (set above) until WaitForAllPlayersLoadedThenStartMatch
            // actually starts it, once every connected client's own load
            // finishes (or the timeout gives up waiting on a frozen one).
            StartCoroutine(WaitForAllPlayersLoadedThenStartMatch());
        }
        if (newSceneName.StartsWith("Result_Scene"))
        {
            // int LocalPlayerTeamID = 0;
            // Delete all PlayerObject
            foreach(PlayerObject player in PlayersInfoList)
            {
                CharacterBase playerobject = Player_List.Find(playerobject => player.ConnectionID == playerobject.ConnectionID);
                // Change back to PlayerObject
                // Ensure the client is ready before replacing the player
                if (!NetworkClient.ready)
                {
                    NetworkClient.Ready();
                }
                NetworkServer.ReplacePlayerForConnection(playerobject.connectionToClient,player.gameObject,ReplacePlayerOptions.KeepAuthority);

                // Destroy CharacterBase
                NetworkServer.Destroy(playerobject.gameObject);
            }
            Player_List.Clear();
        }
    }
    public override void OnClientSceneChanged()
    {
        base.OnClientSceneChanged();
        if (SceneManager.GetActiveScene().name == "Result_Scene")
        {
            // Delete all PlayerObject
            foreach(CharacterBase playerobject in Player_List)
            {
                // Destroy CharacterBase
                Destroy(playerobject.gameObject);
            }
            Player_List.Clear();
        }
    }
    // Server Change Scene - mapId is a MapConfig.MapId (see
    // GameSettings.MapName's comment), not necessarily a literal scene name:
    // a text-file map resolves to the shared Game_Map_Runtime scene, a
    // legacy baked map resolves to its own MapConfig.SceneName. Falls back to
    // treating mapId as a literal scene name directly (e.g. "Lobby_Scene",
    // which has no MapConfig at all) when no MapConfig matches.
    public void ChangeScene(string mapId)
    {
        MapConfig config = mapConfigList.Find(c => c.MapId == mapId);
        string sceneToLoad = config != null
            ? (config.MapFile != null ? "Game_Map_Runtime" : config.SceneName)
            : mapId;
        print($"Change Scene to : {sceneToLoad}");
        ServerChangeScene(sceneToLoad);
    }
    // Called (server-only) whenever a player dies - FFA, so TeamID is really
    // just each player's unique slot; this ends the game once at most one
    // player is still alive.
    public void CheckGameOver()
    {
        HashSet<int> alivePlayers = new HashSet<int>();
        foreach (CharacterBase player in Player_List)
        {
            if (!player.isDead) alivePlayers.Add(player.TeamID);
        }

        if (alivePlayers.Count <= 1)
        {
            EndMatch();
        }
    }
    // Called (server-only) by Minion.OnDestroy() - a solo level's win
    // condition, separate from CheckGameOver's team-elimination check above
    // (which already correctly ends a solo match as a loss the instant the
    // lone player dies, no changes needed there).
    public void CheckSoloWin()
    {
        if (!SoloModeActive || CurrentSoloLevel == null) return;
        if (CurrentSoloLevel.WinCondition != LevelWinCondition.ClearAllMinions) return;
        if (Minion_List.Count == 0) EndMatch();
    }
    // Called by LocalPlayerInfo once the match timer reaches 0, INSTEAD OF
    // ending the match directly - the map seals itself off ring by ring
    // from the outside in (see SuddenDeathRoutine) until either only one
    // player's left standing (CheckGameOver's own EndMatch() call wins that
    // race - safe, EndMatch() already guards against a second call) or the
    // whole map's been swept, at which point SuddenDeathRoutine itself
    // calls EndMatch() as a draw.
    bool suddenDeathStarted;
    public void StartSuddenDeath()
    {
        if (suddenDeathStarted || matchEnding) return;
        suddenDeathStarted = true;
        StartCoroutine(SuddenDeathRoutine());
    }
    IEnumerator SuddenDeathRoutine()
    {
        if (FallingBlockPrefab == null || !GridManager.Instance.TryGetBounds(out int minX, out int maxX, out int minZ, out int maxZ))
        {
            EndMatch();
            yield break;
        }

        // TryGetBounds' own extent IS the existing permanent border wall -
        // shrink one cell in before starting the sweep, rather than
        // spending the first tick re-sealing a ring that's already wall
        // (harmless either way, DropFallingBlock below skips an existing
        // Wall cell, but there's nothing to gain from visiting it).
        minX++; maxX--; minZ++; maxZ--;

        while (minX <= maxX && minZ <= maxZ && !matchEnding)
        {
            // Walk this ring's perimeter once around: top edge left->right,
            // right edge top->bottom, bottom edge right->left, left edge
            // bottom->top - the maxZ>minZ/maxX>minX guards stop a
            // degenerate single-row or single-column ring from visiting
            // its own corners twice.
            List<Vector2Int> ring = new List<Vector2Int>();
            for (int x = minX; x <= maxX; x++) ring.Add(new Vector2Int(x, minZ));
            for (int z = minZ + 1; z <= maxZ; z++) ring.Add(new Vector2Int(maxX, z));
            if (maxZ > minZ)
            {
                for (int x = maxX - 1; x >= minX; x--) ring.Add(new Vector2Int(x, maxZ));
            }
            if (maxX > minX)
            {
                for (int z = maxZ - 1; z > minZ; z--) ring.Add(new Vector2Int(minX, z));
            }

            foreach (Vector2Int coord in ring)
            {
                if (matchEnding) break;
                DropFallingBlock(coord);
                yield return new WaitForSeconds(suddenDeathTickInterval);
            }

            minX++; maxX--; minZ++; maxZ--;
        }

        EndMatch();
    }
    // Whatever's already standing in this cell (Destructible, Bomb, ...) is
    // left as-is - the FallingBlock just drops straight on top of it. Only
    // skipped if it's already a sealed Wall (nothing to gain from stacking
    // another one on top of itself).
    void DropFallingBlock(Vector2Int coord)
    {
        if (GridManager.Instance.TryGetCell(coord, out GridCell cell) && cell.type == CellType.Wall) return;

        Vector3 pos = GridManager.Instance.GridToWorld(coord);
        GameObject block = Instantiate(FallingBlockPrefab, pos, Quaternion.identity);
        NetworkServer.Spawn(block);
    }
    // Called by CheckGameOver() (last one standing) or SuddenDeathRoutine
    // (whole map swept, nobody left wins it before then - a draw). Either
    // way, pause 5s before returning to the lobby so the ending actually
    // registers, even without a win/loss screen yet.
    public void EndMatch()
    {
        if (matchEnding) return;
        matchEnding = true;
        // Result's decided - nobody should be able to keep moving/bombing/
        // using skills during the 5s pause before the scene changes.
        foreach (CharacterBase character in Player_List)
        {
            if (character != null) character.isInputLocked = true;
        }
        // Flashes FINISH on MatchCountdownUI (see GameSettings.matchFinished).
        if (GameSettings.Instance != null) GameSettings.Instance.matchFinished = true;
        StartCoroutine(EndMatchAfterDelay());
    }
    IEnumerator EndMatchAfterDelay()
    {
        yield return new WaitForSeconds(5f);
        if (SoloModeActive)
        {
            // Outcome is read from the actual win condition, not from
            // "did EndMatch() get triggered via CheckSoloWin or
            // CheckGameOver" - that way a stray timeout or any other future
            // EndMatch() call site still resolves correctly instead of
            // silently misreporting a win.
            bool won = CurrentSoloLevel != null
                && CurrentSoloLevel.WinCondition == LevelWinCondition.ClearAllMinions
                && Minion_List.Count == 0;
            if (won && CurrentSoloLevel != null) SaveSystem.Instance?.Unlock($"level:{CurrentSoloLevel.LevelId}");
            SoloModeActive = false;
            CurrentSoloLevel = null;
            // ReturnToGameUI marks this as an expected disconnect (same as
            // PlayerObject.LeaveGame()) so OnClientDisconnect() below doesn't
            // ALSO set ReturnToLobbyBrowser for what is actually a normal
            // solo level ending, not a host loss.
            ModeSelectPanel.ReturnToGameUI = true;
            ModeSelectPanel.ReturnToLevelSelect = true;
            StopHost();
            yield break;
        }
        ChangeScene("Lobby_Scene");
    }
    // Gates the match-start countdown/timer on every connected player's own
    // client actually finishing its scene load and getting its character
    // (PlayerObject.MatchLoaded, set via CharacterBase.OnStartAuthority())
    // instead of arming it the instant the HOST's own scene change completes
    // server-side, which let a fast machine move/act while slower ones were
    // still loading. A disconnect mid-wait drops that connection's
    // PlayerObject out of PlayersInfoList on its own (OnStopClient), so it
    // can't stall this forever; the timeout is just a last-resort fallback
    // for a frozen/very slow client.
    IEnumerator WaitForAllPlayersLoadedThenStartMatch()
    {
        // Disarms LocalPlayerInfo's timer-expiry check for the whole setup
        // window below (player-load wait, fade, intro dialogue) - otherwise
        // it's comparing against the PREVIOUS match's matchCountdownEndTime
        // (this object survives across matches) and reads as already
        // expired before this match's own countdown has even been set.
        if (GameSettings.Instance != null) GameSettings.Instance.MatchTimerArmed = false;

        float elapsed = 0f;
        const float timeout = 20f;
        // Sandbox skips this wait entirely (not just the lockDuration below) -
        // a direct Editor sandbox test never goes through the normal
        // Lobby_Scene/PlayerObject.OnStartAuthority handshake that sets
        // MatchLoaded (see CharacterBase.OnStartAuthority's CmdSetMatchLoaded),
        // so PlayersInfoList.Exists(p => !p.MatchLoaded) would otherwise stay
        // true for the full 20s timeout before input ever unlocks, even
        // though SandboxModeActive already means lockDuration below is 0.
        while (!SandboxModeActive && elapsed < timeout && PlayersInfoList.Exists(p => !p.MatchLoaded))
        {
            yield return null;
            elapsed += Time.deltaTime;
        }

        // Reveal the arena - fades out the black cover LevelSelectPanel.
        // SelectLevel() faded in before the brief Lobby_Scene pass-through
        // StartHost() causes.
        if (SoloModeActive) TransitionScene.Instance?.FadeOut();

        // Solo intro dialogue plays here - AFTER arriving in the arena
        // (character already spawned, isInputLocked still true from the
        // spawn loop above), not before the scene transition. The countdown
        // doesn't arm until it finishes, so the player sees: spawn -> brief
        // pause -> dialogue box + portrait -> countdown -> gameplay. Solo is
        // always host+client on the same machine, so driving this locally
        // off the server coroutine (no RPC) is correct - there's no other
        // peer who'd need it synced.
        if (SoloModeActive && CurrentSoloLevel != null && CurrentSoloLevel.IntroDialogue != null && DialogueUI.Instance != null)
        {
            yield return StartCoroutine(PlayDialogueAndWait(CurrentSoloLevel.IntroDialogue));
        }

        // Sandbox testing shouldn't sit through a 3-2-1/"Start" flash every
        // time you swap characters or just want to get moving again - a 0
        // duration here means ApplyMatchCountdown's remaining<=0 check never
        // even calls MatchCountdownUI.StartCountdown, and input below
        // unlocks on the very next frame instead of after the real wait.
        float lockDuration = SandboxModeActive ? 0f : matchStartLockDuration;
        // Setting this SyncVar fires its hook immediately wherever it's set
        // (same as Mode/MapName already do), including on the host's own
        // client - no separate manual push needed.
        if (GameSettings.Instance != null)
        {
            GameSettings.Instance.matchCountdownEndTime = NetworkTime.time + lockDuration;
            GameSettings.Instance.MatchTimerArmed = true;
        }
        StartCoroutine(UnlockInputAfterMatchStart(lockDuration));
        if (SoloModeActive) StartCoroutine(MonitorLevelEvents());
    }
    // Watches CurrentSoloLevel.Events for the rest of the match, firing each
    // one at most once as its trigger condition becomes true. Multiplayer
    // never starts this (SoloModeActive gate above) and a level with no
    // events just exits immediately.
    IEnumerator MonitorLevelEvents()
    {
        if (CurrentSoloLevel == null || CurrentSoloLevel.Events.Count == 0) yield break;
        LastDestroyedBlockCoord = null;
        if (LastDestroyedBlockMarker != null) Destroy(LastDestroyedBlockMarker);
        LastDestroyedBlockMarker = null;
        ApproachWaypointCoord = null;
        TutorialBomb = null;
        List<LevelEvent> remaining = new List<LevelEvent>(CurrentSoloLevel.Events);
        while (remaining.Count > 0 && SoloModeActive)
        {
            for (int i = remaining.Count - 1; i >= 0; i--)
            {
                if (!IsEventTriggered(remaining[i])) continue;
                LevelEvent triggered = remaining[i];
                remaining.RemoveAt(i);
                yield return StartCoroutine(FireLevelEvent(triggered));
            }
            yield return null;
        }
    }
    // Solo Mode has exactly one playable character - the tutorial-trigger
    // flags (TutorialPlacedBomb/UsedSkill) always belong to this one.
    CharacterBase SoloCharacter => Player_List.Count > 0 ? Player_List[0] : null;
    bool IsEventTriggered(LevelEvent ev)
    {
        switch (ev.Trigger)
        {
            case LevelEventTrigger.MinionsRemaining:
                return Minion_List.Count <= ev.TriggerValue;
            case LevelEventTrigger.TimeElapsed:
                // Same elapsed-since-countdown-armed calc as
                // LocalPlayerInfo.GetRemaining() uses for the HUD timer.
                if (GameSettings.Instance == null) return false;
                return (NetworkTime.time - GameSettings.Instance.matchCountdownEndTime) >= ev.TriggerValue;
            case LevelEventTrigger.PlacedBomb:
                return SoloCharacter != null && SoloCharacter.TutorialPlacedBomb;
            case LevelEventTrigger.UsedSkill:
                return SoloCharacter != null && SoloCharacter.SkillComponent != null && SoloCharacter.SkillComponent.TutorialUsedSkill;
            case LevelEventTrigger.PickedUpItem:
                return SoloCharacter != null && SoloCharacter.TutorialPickedUpItem;
            case LevelEventTrigger.BlockDestroyed:
                return TutorialBlockDestroyed;
            case LevelEventTrigger.PlayerRespawning:
                return SoloCharacter != null && SoloCharacter.IsWaitingToRespawn;
            case LevelEventTrigger.ReachedBlockPosition:
                if (SoloCharacter == null || !LastDestroyedBlockCoord.HasValue) return false;
                if (GridManager.Instance.WorldToGrid(SoloCharacter.transform.position) != LastDestroyedBlockCoord.Value) return false;
                if (LastDestroyedBlockMarker != null) Destroy(LastDestroyedBlockMarker);
                LastDestroyedBlockMarker = null;
                return true;
            case LevelEventTrigger.LeftBombBlastRadius:
                if (SoloCharacter == null || TutorialBomb == null) return false;
                Vector2Int playerCoord = GridManager.Instance.WorldToGrid(SoloCharacter.transform.position);
                // Still standing somewhere the blast would hit - not clear yet.
                if (TutorialBomb.GetBlastCells().Contains(playerCoord)) return false;
                TutorialBomb.SpawnExplosion();
                TutorialBomb = null;
                return true;
            case LevelEventTrigger.ReachedApproachWaypoint:
                if (SoloCharacter == null || !ApproachWaypointCoord.HasValue) return false;
                if (GridManager.Instance.WorldToGrid(SoloCharacter.transform.position) != ApproachWaypointCoord.Value) return false;
                if (LastDestroyedBlockMarker != null) Destroy(LastDestroyedBlockMarker);
                LastDestroyedBlockMarker = null;
                ApproachWaypointCoord = null;
                return true;
            default:
                return false;
        }
    }
    // Shared by every PlayDialogue call site (the intro dialogue, a mid-level
    // LevelEvent beat, the CompleteLevel outro) - pauses Time.timeScale for
    // the duration so nothing in the scene keeps moving/animating behind the
    // dialogue box, restoring whatever it was before once the player's
    // advanced past the last line. DialogueUI.Advance() is driven by a UI
    // Button click (Unity's EventSystem, not a scaled Update/coroutine), so
    // the player can still dismiss it with timeScale at 0. Every call site is
    // Solo Mode only (see MonitorLevelEvents/WaitForAllPlayersLoadedThenStartMatch),
    // which always runs host+client in the same process - there's no other
    // real client whose game this would desync by pausing.
    IEnumerator PlayDialogueAndWait(DialogueScript dialogue)
    {
        if (dialogue == null || DialogueUI.Instance == null) yield break;
        float previousTimeScale = Time.timeScale;
        Time.timeScale = 0f;
        bool done = false;
        DialogueUI.Instance.Play(dialogue, () => done = true);
        while (!done) yield return null;
        Time.timeScale = previousTimeScale;
    }
    IEnumerator FireLevelEvent(LevelEvent ev)
    {
        switch (ev.Action)
        {
            case LevelEventAction.PlayDialogue:
                if (ev.Dialogue == null || DialogueUI.Instance == null) break;
                // Same "pause while talking" treatment as the intro dialogue.
                foreach (CharacterBase character in Player_List)
                {
                    if (character != null) character.isInputLocked = true;
                }
                yield return StartCoroutine(PlayDialogueAndWait(ev.Dialogue));
                foreach (CharacterBase character in Player_List)
                {
                    if (character != null && !character.isDead) character.isInputLocked = false;
                }
                break;
            case LevelEventAction.SpawnMinions:
                MinionSpawner.Instance?.SpawnWave(ev.SpawnCount);
                break;
            case LevelEventAction.ShowPrompt:
                // Fire-and-forget - doesn't lock input or wait for the
                // player to actually do it, unlike PlayDialogue above.
                //
                // Resolved from the player's CURRENT binding right here,
                // rather than a hardcoded key name baked into LevelEvent's
                // data - see LevelEvent.ControlKey's own comment for why.
                string liveControlName = null;
                if (ev.ShowControlIcon)
                {
                    (InputAction action, int bindingIndex) = KeyBindingManager.Resolve(ev.ControlKey);
                    if (action != null && bindingIndex >= 0) liveControlName = KeyBindingManager.GetControlName(action, bindingIndex);
                }
                TutorialPromptUI.Instance?.Show(liveControlName, ev.PromptTextKey, ev.PromptDuration);
                break;
            case LevelEventAction.ShowBombRangeWarning:
                StartCoroutine(ShowBombRangeWarningRoutine());
                break;
            case LevelEventAction.CompleteLevel:
                if (ev.Dialogue != null && DialogueUI.Instance != null)
                {
                    yield return StartCoroutine(PlayDialogueAndWait(ev.Dialogue));
                }
                EndMatch();
                break;
            case LevelEventAction.ShowApproachWaypoint:
                ShowApproachWaypoint();
                break;
            case LevelEventAction.ShowSafeZoneWaypoint:
                ShowSafeZoneWaypoint();
                break;
            case LevelEventAction.None:
                break;
        }

        // Applies regardless of which Action above ran - see LevelEvent.
        // SetsInputRestriction's own comment for why this lives here
        // instead of as a separate event sharing the same trigger.
        if (ev.SetsInputRestriction)
        {
            foreach (CharacterBase character in Player_List)
            {
                if (character != null) character.InputRestriction = ev.InputRestrictionValue;
            }
        }
    }
    // Finds the (single, tutorial-only) DestructibleBlock in the scene and
    // drops a TutorialWaypointMarker on the first clear cell next to it, so
    // the player has somewhere concrete to walk toward before they've even
    // placed a bomb yet - no hand-authored position needed per level.
    static readonly Vector2Int[] CardinalOffsets = { Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right };
    void ShowApproachWaypoint()
    {
        DestructibleBlock block = FindObjectOfType<DestructibleBlock>();
        if (block == null) return;
        Vector2Int blockCoord = GridManager.Instance.WorldToGrid(block.transform.position);

        // The exit (ExitMarker, or just wherever the block itself stands -
        // see DestructibleBlock.Break()) is a valid, walkable neighbor on
        // some maps (e.g. a doorway right next to the block), but it's
        // never where the player should be told to approach FROM - exclude
        // it so this never picks the exit side over the actual approach side.
        ExitMarker exitMarker = FindObjectOfType<ExitMarker>();
        Vector2Int? exitCoord = exitMarker != null ? GridManager.Instance.WorldToGrid(exitMarker.transform.position) : (Vector2Int?)null;

        Vector2Int approachCoord = blockCoord;
        bool found = false;
        foreach (Vector2Int offset in CardinalOffsets)
        {
            Vector2Int candidate = blockCoord + offset;
            if (exitCoord.HasValue && candidate == exitCoord.Value) continue;
            if (!GridManager.Instance.IsOccupied(candidate))
            {
                approachCoord = candidate;
                found = true;
                break;
            }
        }
        if (!found) return; // every neighbor is blocked - nothing sensible to point at

        if (LastDestroyedBlockMarker != null) Destroy(LastDestroyedBlockMarker);
        Vector3 markerPosition = GridManager.Instance.GridToWorld(approachCoord);
        LastDestroyedBlockMarker = new GameObject("TutorialWaypointMarker", typeof(TutorialWaypointMarker));
        LastDestroyedBlockMarker.transform.position = markerPosition;
        ApproachWaypointCoord = approachCoord;
    }
    // Drops a marker on the NEAREST cell the player could actually walk to
    // that's outside TutorialBomb's blast - purely a visual suggestion of
    // where to run. Breadth-first over walkable cells (not a straight
    // cardinal ray out from the bomb) because a corridor can turn a corner
    // before it clears the blast - e.g. a ring-shaped layout where every
    // straight line out from the bomb is a wall or the blast itself, and the
    // only way out is around a bend. The actual "safe now" condition the
    // level waits on is LevelEventTrigger.LeftBombBlastRadius (the player
    // can stand anywhere outside GetBlastCells(), not just on this exact
    // tile), so unlike ShowApproachWaypoint this marker doesn't drive
    // ApproachWaypointCoord/LastDestroyedBlockCoord - it just gets
    // replaced/destroyed like any other marker once the next one (the
    // post-explosion "walk to the exit" marker, from DestructibleBlock.Break())
    // takes its place.
    void ShowSafeZoneWaypoint()
    {
        if (TutorialBomb == null) return;
        Vector2Int origin = TutorialBomb.OriginCoord;
        HashSet<Vector2Int> blastCells = new HashSet<Vector2Int>(TutorialBomb.GetBlastCells());

        Queue<Vector2Int> frontier = new Queue<Vector2Int>();
        HashSet<Vector2Int> visited = new HashSet<Vector2Int> { origin };
        frontier.Enqueue(origin);

        while (frontier.Count > 0)
        {
            Vector2Int current = frontier.Dequeue();
            foreach (Vector2Int offset in CardinalOffsets)
            {
                Vector2Int next = current + offset;
                if (!visited.Add(next)) continue;
                // Can't currently walk here at all (wall/destructible/bomb) -
                // not a candidate, and nothing past it is reachable this way.
                if (GridManager.Instance.IsOccupied(next)) continue;

                if (!blastCells.Contains(next))
                {
                    if (LastDestroyedBlockMarker != null) Destroy(LastDestroyedBlockMarker);
                    Vector3 markerPosition = GridManager.Instance.GridToWorld(next);
                    LastDestroyedBlockMarker = new GameObject("TutorialWaypointMarker", typeof(TutorialWaypointMarker));
                    LastDestroyedBlockMarker.transform.position = markerPosition;
                    return;
                }

                frontier.Enqueue(next);
            }
        }
    }
    // Highlights whatever cells the most recently-placed bomb will hit -
    // same GetBlastCells()/marker-instantiate approach as RuiSkill's Hawk
    // Eye (see RuiSkill.RefreshHighlights), reused here instead of
    // duplicating the blast-range math. Refreshes on a short timer in case
    // the bomb moves (pushed, SSRB chase), and stops the instant the bomb's
    // gone - whether because it exploded or (in multiplayer) someone else's
    // explosion chain-reacted it early - rather than needing to know its
    // exact fuse time up front.
    IEnumerator ShowBombRangeWarningRoutine()
    {
        if (bombRangeHighlightPrefab == null) yield break;

        List<GameObject> activeHighlights = new List<GameObject>();
        BombBase bomb = FindObjectOfType<BombBase>();
        while (bomb != null)
        {
            foreach (GameObject highlight in activeHighlights)
            {
                if (highlight != null) Destroy(highlight);
            }
            activeHighlights.Clear();

            // Same "owner's own y" reasoning as RuiSkill.RefreshHighlights -
            // GridToWorld always returns y=0, which doesn't reflect the
            // floor's real height.
            float y = SoloCharacter != null ? SoloCharacter.transform.position.y + 0.02f : 0.02f;
            foreach (Vector2Int cell in bomb.GetBlastCells())
            {
                Vector3 worldXZ = GridManager.Instance.GridToWorld(cell);
                GameObject highlight = Instantiate(bombRangeHighlightPrefab, new Vector3(worldXZ.x, y, worldXZ.z), Quaternion.identity);
                activeHighlights.Add(highlight);
            }

            yield return new WaitForSeconds(0.15f);
            bomb = FindObjectOfType<BombBase>();
        }

        foreach (GameObject highlight in activeHighlights)
        {
            if (highlight != null) Destroy(highlight);
        }
    }
    // Started once the load-wait above clears (see
    // WaitForAllPlayersLoadedThenStartMatch) - not per-character, since it
    // applies uniformly. Player_List is safe to read here even though it's
    // not populated inside the spawn loop itself: CharacterBase.Awake()
    // (which does the Player_List.Add) runs synchronously at Instantiate
    // time, well before any of this elapses.
    IEnumerator UnlockInputAfterMatchStart(float lockDuration)
    {
        yield return new WaitForSeconds(lockDuration);
        foreach (CharacterBase character in Player_List)
        {
            if (character != null && !character.isDead) character.isInputLocked = false;
        }
        // Same reasoning as Player_List above - MinionSpawner.Start() (which
        // spawns them) runs well before this delay elapses, so Minion_List
        // is already fully populated by now.
        foreach (Minion minion in Minion_List)
        {
            if (minion != null) minion.BeginWandering();
        }
    }
}

}