using Mirror;
using Steamworks;
using UnityEngine.SceneManagement;
using HR.Network.Lobby;
using HR.Network.Result;
using UnityEngine;
using HR.Object.Player;
using HR.UI;
using UnityEngine.Localization.Settings;

namespace HR.Network{
public class PlayerObject : NetworkBehaviour
{
     // PlayerData
    [SyncVar] public int ConnectionID;
    [SyncVar] public int PlayerIdNumber;
    [SyncVar] public ulong PlayerSteamID;
    [SyncVar(hook = nameof(PlayerNameUpdate))] public string PlayerName;
    [SyncVar(hook = nameof(PlayerReadyUpdate))] public bool Ready;
    [SyncVar(hook = nameof(PlayerTeamUpdate))] public int TeamID = 0;
    [SyncVar(hook = nameof(CharacterSelect))] public int CharacterID = -1;
    // Reset to false by Network_Manager right as a match's characters spawn,
    // set true by this client's own CharacterBase.OnStartAuthority() once its
    // scene load + character are actually ready. Network_Manager gates the
    // match-start countdown on every PlayerObject's MatchLoaded (see
    // Network_Manager.WaitForAllPlayersLoadedThenStartMatch) instead of
    // starting it the instant the host's own scene change completes, which
    // let a fast machine move/act while slower ones were still loading.
    [SyncVar] public bool MatchLoaded;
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
    void Start()
    {
        DontDestroyOnLoad(gameObject);
    }
    public override void OnStartClient()
    {
        Manager.PlayersInfoList.Add(this);
        // Solo Mode never loads Lobby_Scene (see Network_Manager.StartSoloLevel) -
        // LobbyController.Instance is null there, same guard CharacterSelect/
        // PlayerReadyUpdate/OnStopClient below already use.
        if (SceneManager.GetActiveScene().name == "Lobby_Scene")
        {
            LobbyController.Instance.UpdateLobbyName();
            LobbyController.Instance.UpdatePlayerList();
        }
    }
    public override void OnStartAuthority()
    {
        // Same fallback SteamLobby.RefreshDefaultRoomName already uses for a
        // dev host/client started without Steam (e.g. via NetworkManagerHUD) -
        // SteamFriends.GetPersonaName() would otherwise be an unguarded call
        // into an uninitialized Steamworks interface.
        string playerName = SteamManager.Initialized
            ? SteamFriends.GetPersonaName().ToString()
            : LocalizationSettings.StringDatabase.GetLocalizedString("UI", "generic_player_name");
        CmdSetPlayerName(playerName);
        gameObject.name = "LocalGamePlayer";
        // Set Network_Manager - needed outside the Lobby too (Chat_Controller,
        // CharacterBase.CmdSetMatchLoaded), so this stays unconditional.
        manager.LocalPlayerObject = this;
        // Lobby-only UI - Solo Mode never loads Lobby_Scene (see
        // Network_Manager.StartSoloLevel), so LobbyController.Instance is null there.
        if (SceneManager.GetActiveScene().name == "Lobby_Scene")
        {
            LobbyController.Instance.LocalPlayerController = this;
            LobbyController.Instance.RefreshMainButton();
            LobbyController.Instance.UpdateLobbyName();
        }
    }
    public override void OnStopClient()
    {
        Manager.PlayersInfoList.Remove(this);
        if (SceneManager.GetActiveScene().name == "Lobby_Scene")  LobbyController.Instance.UpdatePlayerList();
    }
    // Server-only, fires once when this connection's PlayerObject is
    // actually destroyed (real disconnect) - unlike OnStopClient this never
    // fires for the mid-match Lobby<->Game swap, since ReplacePlayerForConnection
    // (..., KeepAuthority) keeps this object alive across that transition.
    public override void OnStopServer()
    {
        // Sandbox never loads Lobby_Scene/a real match's chat UI, so there's
        // no Chat_Controller instance to tell - this fired as a hard NRE on
        // quit/disconnect from a sandbox session otherwise.
        Chat_Controller.Instance?.RpcAddSystemMessage("chat_player_left", PlayerName);
    }
    // if is owned -> call Cmd
    public void ChangeReady(bool ready)
    {
        if (isOwned)
        {
            CmdSetPlayerReady(ready);
        }
    }
    public void ChangeReady()
    {
        // if this oject is player's
        if (isOwned)
        {
            CmdSetPlayerReady(!this.Ready);
        }
    }
    // client -> server(only on server)
    [Command]
    void CmdSetPlayerReady(bool ready)
    {
        this.Ready = ready;
    }
    /// Ready Change
    void PlayerReadyUpdate(bool OldValue,bool NewValue)
    {
        if (SceneManager.GetActiveScene().name == "Lobby_Scene")
        {
            LobbyController.Instance.UpdatePlayerList();
        }
    }
    /// Name Change
    [Command]
    void CmdSetPlayerName(string PlayerName)
    {
        this.PlayerName = PlayerName;
        Chat_Controller.Instance.RpcAddSystemMessage("chat_player_joined", PlayerName);
    }
    public void PlayerNameUpdate(string OldValue,string NewValue)
    {
        if (SceneManager.GetActiveScene().name == "Lobby_Scene")
        {
            LobbyController.Instance.UpdatePlayerList();
        }
    }
    // Called by CharacterBase.OnStartAuthority() - ReplacePlayerForConnection
    // (..., KeepAuthority) leaves client authority on THIS object throughout
    // the Lobby<->Game swap, so the owning client can still call Commands on
    // it even while a CharacterBase is the active "player".
    [Command]
    public void CmdSetMatchLoaded()
    {
        MatchLoaded = true;
    }
    /// Start Button
    public void CanStartGame(string SceneName)
    {
        // Reset Ready for select scene
        // ChangeReady();
        if (isOwned)
        {
            CmdCanStartGame(SceneName);
        }
    }
    [Command]
    public void CmdCanStartGame(string SceneName)
    {
        manager.ChangeScene(SceneName);
    }
    /// Team change - auto-assigned on connect (Network_Manager.NextAutoTeam)
    /// for an even initial spread, but freely re-pickable afterward. Teams
    /// are allowed to be uneven in size (asymmetric) - any of the 8 colors
    /// can have any number of players, including zero or several.
    public void CanTeamJoin(int TeamID)
    {
        if (isOwned)
        {
            CmdSetPlayerTeam(TeamID);
        }
    }
    [Command]
    void CmdSetPlayerTeam(int TeamID)
    {
        this.TeamID = TeamID;
    }
    void PlayerTeamUpdate(int OldValue,int NewValue)
    {
        if (SceneManager.GetActiveScene().name == "Lobby_Scene")
        {
            LobbyController.Instance.UpdatePlayerList();
        }
    }
    /// Set Character ID
    public void CanSetCharacter(int CharacterID)
    {
        if (isOwned)
        {
            CmdSeCharacterID(CharacterID);
        }
    }
    [Command]
    void CmdSeCharacterID(int CharacterID)
    {
        this.CharacterID = CharacterID;

    }
    void CharacterSelect(int OldValue,int NewValue)
    {
        if (SceneManager.GetActiveScene().name == "Lobby_Scene")
        {
            LobbyController.Instance.UpdatePlayerList();
        }
    }
    [Command]
    public void CmdAddMessage(string userName, string message)
    {
        Chat_Controller.Instance.RpcAddMessage(userName, message);
    }
    public void LeaveGame()
    {
        // Mirror auto-reloads Main_Scene (offlineScene) below - tell it to
        // land on Game UI instead of defaulting back to Title.
        ModeSelectPanel.ReturnToGameUI = true;
        // isServer
        if (NetworkServer.active)
        {
            Manager.StopHost();
        }
        // Client
        if (NetworkClient.active)
        {
            Manager.StopClient();
        }
        Destroy(Manager.gameObject);
    }
}

}