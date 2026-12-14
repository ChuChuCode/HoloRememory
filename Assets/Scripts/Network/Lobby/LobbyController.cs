using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TMPro;
using Steamworks;
using UnityEngine.UI;
using UnityEngine.SocialPlatforms;
using Mirror;
using HR.Network.Select;
using UnityEngine.Localization.Settings;

namespace HR.Network.Lobby{
public class LobbyController : MonoBehaviour
{
    public bool AllReady;
    public static LobbyController Instance;
    // Fixed 8 slots, pre-placed in the scene - never instantiated/destroyed,
    // just filled or cleared to "empty". TeamID is auto-spread across the 8
    // colors on connect, but players can freely re-pick any of the 8 colored
    // slots via the buttons below (SlotChange) - teams can be uneven in size.
    [Header("Player List (fixed 8 slots)")]
    [SerializeField] LobbyPlayerSlot[] PlayerSlots = new LobbyPlayerSlot[8];
    // Other Data
    public ulong CurrentLobbyID;
    [Header("UI")]
    public TMP_Text LobbyNameText;
    // Sits above ModeText in the layout - fixed at 3:00 for now (see
    // GameSettings.TimeLimit), not adjustable yet.
    public TMP_Text TimeLimitText;
    public TMP_Text ModeText;
    // Shows "On"/"Off" (see UpdateSupplyRunText) - toggled via change_supply_run,
    // host-only like the Time Limit arrows.
    public TMP_Text SupplyRunText;
    // Single shared button - host sees "Start", everyone else sees "Ready"/
    // "Unready". See MainButtonClick/RefreshMainButton.
    public TMP_Text ReadyButtonText;
    public Button ReadyButton;
    [Header("Slot Buttons (1-8, White/Red/Orange/Yellow/Green/Blue/Purple/Pink)")]
    [SerializeField] Button[] SlotButtons = new Button[8];
    [Header("Character Select (merged in from the old Select_Scene)")]
    [SerializeField] CharacterSelectItem CharacterPrefab;
    [SerializeField] Transform CharacterSelectPanel;
    [SerializeField] List<CharacterSelectItem> SelectItemList = new List<CharacterSelectItem>();
    // Any host-only controls (mode arrows, map select buttons, etc.) - drop
    // in as many GameObjects as needed, all hidden together for non-hosts.
    [Header("Host-Only UI")]
    [SerializeField] List<GameObject> HostOnlyUI = new List<GameObject>();
    [Header("Map")]
    // Big preview above the carousel - always the currently selected map's
    // image, no text label of its own.
    [SerializeField] Image MapPreviewImage;
    // 3-card carousel below - center card is always the currently selected
    // map (same image as MapPreviewImage); left/right show what
    // NextMap()/PreviousMap() would switch to. Each card has its own text.
    [SerializeField] Image MapCardLeftImage;
    [SerializeField] TMP_Text MapCardLeftText;
    [SerializeField] Image MapCardCenterImage;
    [SerializeField] TMP_Text MapCardCenterText;
    [SerializeField] Image MapCardRightImage;
    [SerializeField] TMP_Text MapCardRightText;
    [Header("Manager")]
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
    [HideInInspector] public PlayerObject LocalPlayerController;
    void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }
    }
    void OnEnable()
    {
        LocalizationSettings.SelectedLocaleChanged += OnLocaleChanged;
    }
    void OnDisable()
    {
        LocalizationSettings.SelectedLocaleChanged -= OnLocaleChanged;
    }
    // Mode text and the Start/Ready/Unready button pull their label from the
    // UI table at display time (see UpdateModeText/RefreshMainButton), so a
    // locale switch while already sitting in the lobby needs to redraw both.
    void OnLocaleChanged(UnityEngine.Localization.Locale locale)
    {
        UpdateModeText();
        RefreshMainButton();
    }
    void Start()
    {
        // Character select buttons - built once per Lobby_Scene load (ported
        // from the old Select_Scene, which no longer exists as a separate step).
        foreach (CharacterSelectComponent characterSelectComponent in Manager.characterSelectComponentsList)
        {
            if (characterSelectComponent.HiddenFromCharacterSelect) continue;
            CharacterSelectItem item = Instantiate(CharacterPrefab);
            item.SetCharacterData(characterSelectComponent.ID, characterSelectComponent.CharacterImage, characterSelectComponent.SelectAudio);
            item.transform.SetParent(CharacterSelectPanel);
            item.transform.localScale = Vector3.one;
            SelectItemList.Add(item);
        }
        // Host-only controls - hidden for everyone else.
        if (!NetworkServer.active)
        {
            foreach (GameObject ui in HostOnlyUI)
            {
                if (ui != null) ui.SetActive(false);
            }
        }
        UpdateTimeLimitText();
        UpdateModeText();
        UpdateMapText();
        UpdateSupplyRunText();
        // Safety net: both calls above silently no-op if GameSettings.Instance
        // (a scene-placed NetworkBehaviour singleton) isn't set yet at this
        // exact moment - a same-frame ordering race between different
        // objects' Start() calls that a real build can hit even when the
        // Editor never does. Once more, next frame, catches it either way.
        StartCoroutine(RefreshModeAndMapNextFrame());
        // If restart game -> PlayersInfoList has player -> re-get LocalGamePlayer object and refresh the button
        if (Manager.PlayersInfoList.Count > 0)
        {
            // GameObject.Find can come up empty here - this runs as soon as
            // LobbyController itself starts, which can beat the local
            // player's own PlayerObject.OnStartAuthority() (the thing that
            // actually renames it to "LocalGamePlayer") in a same-frame
            // ordering race. Leaves LocalPlayerController at whatever it
            // already was (likely still null too) rather than crashing -
            // OnStartAuthority sets it directly once it does run.
            GameObject localPlayerObject = GameObject.Find("LocalGamePlayer");
            if (localPlayerObject != null)
            {
                LocalPlayerController = localPlayerObject.GetComponent<PlayerObject>();
            }
            RefreshMainButton();
            // The character was already picked last round (CharacterID
            // carries over), but CharacterDetailPanel only ever gets filled
            // by a button click (see CharacterSelectItem.Select_Character) -
            // nothing re-shows it on a fresh Lobby load, so it was sitting
            // at its prefab's blank/default state instead of the pick.
            if (LocalPlayerController != null && LocalPlayerController.CharacterID != -1)
            {
                CharacterDetailPanel.Instance?.ShowCharacter(LocalPlayerController.CharacterID);
            }
        }
    }
    public void UpdateLobbyName()
    {
        // Called unconditionally from PlayerObject.OnStartClient/OnStartAuthority
        // the moment ANY player object spawns in this scene - including a dev
        // host/client started via Mirror's NetworkManagerHUD instead of the
        // Steam lobby flow. No Steam, no lobby data to show - leave the
        // existing text alone rather than crashing on an uninitialized call.
        if (!SteamManager.Initialized) return;
        CurrentLobbyID = SteamLobby.Instance.CurrentLobbyID;
        LobbyNameText.text = SteamMatchmaking.GetLobbyData(new CSteamID(CurrentLobbyID),"name");
    }
    public void UpdateTimeLimitText()
    {
        if (TimeLimitText == null || GameSettings.Instance == null) return;
        TimeLimitText.text = GameSettings.FormatTimeLimit(GameSettings.Instance.TimeLimit);
    }
    // Left/Right Arrow Buttons - same cycling pattern as NextMode/PreviousMode,
    // sourced from GameSettings.TimeLimitOptions. Should be in HostOnlyUI too.
    public void NextTimeLimit()
    {
        ChangeTimeLimit(1);
    }
    public void PreviousTimeLimit()
    {
        ChangeTimeLimit(-1);
    }
    void ChangeTimeLimit(int direction)
    {
        if (GameSettings.Instance == null) return;
        float[] options = GameSettings.TimeLimitOptions;

        int currentIndex = System.Array.FindIndex(options, v => v == GameSettings.Instance.TimeLimit);
        if (currentIndex == -1) currentIndex = 0;

        int nextIndex = (currentIndex + direction + options.Length) % options.Length;
        change_time_limit(options[nextIndex]);
    }
    // Time Limit Button - host-only; synced to everyone via GameSettings.TimeLimit.
    public void change_time_limit(float timeLimit)
    {
        if (!NetworkServer.active) return;
        GameSettings.Instance.CmdSetTimeLimit(timeLimit);
    }
    public void UpdateSupplyRunText()
    {
        if (SupplyRunText == null || GameSettings.Instance == null) return;
        string key = GameSettings.Instance.SupplyRunEnabled ? "lobby_supply_run_on" : "lobby_supply_run_off";
        SupplyRunText.text = LocalizationSettings.StringDatabase.GetLocalizedString("UI", key);
    }
    // Left/Right Arrow Buttons - same cycling pattern as NextMode/PreviousMode
    // and NextTimeLimit/PreviousTimeLimit, just over a 2-value (On/Off) cycle,
    // so either direction always lands on the same result: flip it. The
    // arrows should be in HostOnlyUI (see Start()), so only the host ever has
    // a way to trigger these.
    public void NextSupplyRun()
    {
        ChangeSupplyRun();
    }
    public void PreviousSupplyRun()
    {
        ChangeSupplyRun();
    }
    void ChangeSupplyRun()
    {
        if (!NetworkServer.active || GameSettings.Instance == null) return;
        GameSettings.Instance.CmdSetSupplyRunEnabled(!GameSettings.Instance.SupplyRunEnabled);
    }
    // Room Mode display - refreshed on Start and whenever GameSettings.Mode
    // syncs (GameSettings.OnModeChanged), since any client can change it.
    public void UpdateModeText()
    {
        if (ModeText == null || GameSettings.Instance == null) return;
        ModeText.text = SteamLobby.GetModeDisplayName(GameSettings.Instance.Mode);
    }
    // Left/Right Arrow Buttons - cycles through GameSettings.Configs in
    // order. The arrows should be in HostOnlyUI (see Start()), so only the
    // host ever has a way to trigger these.
    public void NextMode()
    {
        ChangeMode(1);
    }
    public void PreviousMode()
    {
        ChangeMode(-1);
    }
    void ChangeMode(int direction)
    {
        if (GameSettings.Instance == null) return;
        GameModeConfig[] configs = GameSettings.Instance.Configs;
        if (configs == null || configs.Length == 0) return;

        int currentIndex = System.Array.FindIndex(configs, c => c.mode == GameSettings.Instance.Mode);
        if (currentIndex == -1) currentIndex = 0;

        int nextIndex = (currentIndex + direction + configs.Length) % configs.Length;
        SetMode(configs[nextIndex].mode);
    }
    public void SetMode(GameMode mode)
    {
        if (GameSettings.Instance == null) return;
        GameSettings.Instance.CmdSetMode(mode);
    }
    // Bound to the single shared button - host triggers Start, everyone
    // else toggles their own Ready.
    public void MainButtonClick()
    {
        if (NetworkServer.active)
        {
            StarGame();
        }
        else
        {
            ReadyPlayer();
        }
    }
    // Host: "Start", enabled once every other player is Ready and the host
    // has picked a character themselves.
    // TEMP (testing): the "at least 2 teams" requirement is disabled below
    // so a single color can start solo - re-add "&& HasAtLeastTwoTeams()"
    // once done testing.
    // Everyone else: "Ready"/"Unready", a plain toggle gated only on having
    // picked a character - stays clickable even once Ready so it can be undone.
    public void RefreshMainButton()
    {
        if (ReadyButton == null || LocalPlayerController == null) return;

        bool hasCharacter = LocalPlayerController.CharacterID != -1;

        if (NetworkServer.active)
        {
            if (ReadyButtonText != null) ReadyButtonText.text = LocalizationSettings.StringDatabase.GetLocalizedString("UI", "lobby_start_button");
            ReadyButton.interactable = hasCharacter && AllReady;
        }
        else
        {
            string key = LocalPlayerController.Ready ? "lobby_unready_button" : "lobby_ready_button";
            if (ReadyButtonText != null) ReadyButtonText.text = LocalizationSettings.StringDatabase.GetLocalizedString("UI", key);
            ReadyButton.interactable = hasCharacter;
        }
    }
    // Fills the 8 fixed slots from the current roster - no more
    // Instantiate/Destroy, just data updates. Sorted by ConnectionID (a
    // SyncVar, so identical on every screen) rather than PlayersInfoList's
    // raw order, since Mirror doesn't guarantee that order matches between
    // the host and a client who joined mid-session - without this, slot 3
    // could show a different player on different screens.
    public void UpdatePlayerList()
    {
        List<PlayerObject> sortedPlayers = Manager.PlayersInfoList.OrderBy(p => p.ConnectionID).ToList();

        for (int i = 0; i < PlayerSlots.Length; i++)
        {
            if (PlayerSlots[i] == null) continue;

            if (i < sortedPlayers.Count)
            {
                PlayerObject player = sortedPlayers[i];
                PlayerSlots[i].SetPlayer(player);
            }
            else
            {
                PlayerSlots[i].SetEmpty();
            }
        }
        CheckSlotButtons();
        CheckCharacterButtons();
        CheckIfAllReady();
        RefreshMainButton();
    }
    // The host has no Ready toggle of their own (Start IS their
    // confirmation), so they're excluded from this check - it only asks
    // whether every OTHER player is Ready.
    public void CheckIfAllReady()
    {
        AllReady = true;

        foreach(PlayerObject player in Manager.PlayersInfoList)
        {
            if (player.ConnectionID == 0) continue;
            if (!player.Ready)
            {
                AllReady = false;
                break;
            }
        }
    }
    // Teams are asymmetric - any number of players can share a color, so a
    // slot button only disables when it's already your own pick, or you're
    // Ready (locked in). It never disables just because someone else has it.
    public void CheckSlotButtons()
    {
        for (int i = 0; i < SlotButtons.Length; i++)
        {
            if (SlotButtons[i] == null) continue;
            int slot = i + 1;

            bool isMine = LocalPlayerController != null && LocalPlayerController.TeamID == slot;
            bool locked = LocalPlayerController != null && LocalPlayerController.Ready;

            SlotButtons[i].interactable = !isMine && !locked;
        }
    }
    // Same "locked while Ready" pattern as CheckSlotButtons: a character
    // button only disables for being your own current pick, or Ready.
    public void CheckCharacterButtons()
    {
        bool locked = LocalPlayerController != null && LocalPlayerController.Ready;
        foreach (CharacterSelectItem item in SelectItemList)
        {
            bool isMine = LocalPlayerController != null && LocalPlayerController.CharacterID == item.CharacterID;
            Button btn = item.GetComponent<Button>();
            if (btn != null) btn.interactable = !isMine && !locked;
        }
    }
    // Kick Button - called from LobbyPlayerSlot, host-only (slot itself hides
    // the button for everyone else, and for the host's own slot since
    // ConnectionID == 0 there - see LobbyPlayerSlot.SetPlayerValues). Plain
    // Disconnect(), not a dedicated "you were kicked" message - the kicked
    // client's own Network_Manager.OnClientDisconnect() already routes it
    // back to the lobby browser, same as an unexpected host loss.
    public void KickPlayer(int connectionId)
    {
        if (!NetworkServer.active || connectionId == 0) return;
        if (NetworkServer.connections.TryGetValue(connectionId, out NetworkConnectionToClient conn))
        {
            conn.Disconnect();
        }
    }
    // Left/Right Arrow Buttons - same cycling pattern as NextMode/PreviousMode,
    // sourced from Network_Manager.mapConfigList (auto-loaded from
    // Resources/Data/Map). Should be in HostOnlyUI too.
    public void NextMap()
    {
        ChangeMap(1);
    }
    public void PreviousMap()
    {
        ChangeMap(-1);
    }
    void ChangeMap(int direction)
    {
        if (GameSettings.Instance == null) return;
        List<MapConfig> maps = Manager.SelectableMapList;
        if (maps == null || maps.Count == 0) return;

        int currentIndex = maps.FindIndex(c => c.MapId == GameSettings.Instance.MapName);
        if (currentIndex == -1) currentIndex = 0;

        int nextIndex = (currentIndex + direction + maps.Count) % maps.Count;
        change_map(maps[nextIndex].MapId);
    }
    // Map Button - host-only; synced to everyone via GameSettings.MapName.
    public void change_map(string mapName)
    {
        if (!NetworkServer.active) return;
        GameSettings.Instance.CmdSetMap(mapName);
    }
    public void UpdateMapText()
    {
        if (GameSettings.Instance == null) return;
        List<MapConfig> maps = Manager.SelectableMapList;
        MapConfig current = maps != null ? maps.Find(c => c.MapId == GameSettings.Instance.MapName) : null;
        RefreshMapCarousel(maps, current);
    }
    // GameSettings is a scene-placed NetworkIdentity - its Instance can still
    // be null a full frame after LobbyController.Start() (something about the
    // host/server startup sequence sets it up later than a same-frame
    // ordering race would). Polling here covers that regardless of the exact
    // Mirror-internal reason.
    IEnumerator RefreshModeAndMapNextFrame()
    {
        float elapsed = 0f;
        const float timeout = 5f;
        while (GameSettings.Instance == null && elapsed < timeout)
        {
            yield return null;
            elapsed += Time.deltaTime;
        }
        UpdateModeText();
        UpdateMapText();
    }
    // Called on Start and whenever GameSettings.MapName syncs (host or
    // anyone else's screen alike), so every client's carousel stays centered
    // on the room's actual current pick, even though only the host can
    // scroll it (arrows are host-only, see HostOnlyUI).
    void RefreshMapCarousel(List<MapConfig> maps, MapConfig current)
    {
        if (maps == null || maps.Count == 0 || current == null) return;

        int centerIndex = maps.IndexOf(current);
        int count = maps.Count;
        MapConfig left = maps[((centerIndex - 1) % count + count) % count];
        MapConfig right = maps[(centerIndex + 1) % count];

        if (MapPreviewImage != null) MapPreviewImage.sprite = current.Thumbnail;

        SetMapCard(MapCardLeftImage, MapCardLeftText, left);
        SetMapCard(MapCardCenterImage, MapCardCenterText, current);
        SetMapCard(MapCardRightImage, MapCardRightText, right);
    }
    void SetMapCard(Image image, TMP_Text text, MapConfig config)
    {
        if (image != null) image.sprite = config.Thumbnail;
        if (text != null) text.text = config.DisplayName;
    }
    // Start requires at least 2 different colors actually in play - everyone
    // picking the same one would "start" a match with no opponents.
    bool HasAtLeastTwoTeams()
    {
        HashSet<int> teams = new HashSet<int>();
        foreach (PlayerObject player in Manager.PlayersInfoList)
        {
            teams.Add(player.TeamID);
        }
        return teams.Count >= 2;
    }
    // Called from MainButtonClick when the local player isn't the host.
    void ReadyPlayer()
    {
        LocalPlayerController.ChangeReady();
    }
    // Slot Button
    public void SlotChange(int TeamID)
    {
        LocalPlayerController.CanTeamJoin(TeamID);
    }
    // Called from MainButtonClick when the local player is the host - goes
    // straight to the picked map (change_map) since Select_Scene no longer
    // exists as a separate step.
    void StarGame()
    {
        LocalPlayerController.CanStartGame(GameSettings.Instance.MapName);
    }
    // Leave Button
    public void LeaveGame()
    {
        LocalPlayerController.LeaveGame();
    }
}

}