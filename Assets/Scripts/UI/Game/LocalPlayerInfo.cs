using UnityEngine;
using TMPro;
using Mirror;
using HR.Network;
using UnityEngine.Localization.Settings;

namespace HR.UI{
public class LocalPlayerInfo : NetworkBehaviour
{
    public static LocalPlayerInfo Instance;
    [SerializeField] TMP_Text Time_Text;
    // Fallback only, in case GameSettings isn't around - real duration comes
    // from GameSettings.TimeLimit, same value shown in the Lobby above.
    [SerializeField] float matchDuration = 180f;
    public double timer;
    bool matchEnded = false;

    private Network_Manager manager;
    public Network_Manager Manager
    {
        get
        {
            if (manager != null) return manager;
            return manager = Network_Manager.singleton as Network_Manager;
        }
    }

    void Awake()
    {
        if (Instance == null) Instance = this;
    }
    void Update()
    {
        // This component sits directly on the "Game Duration" box itself
        // (Time_Text is a child) - a match timer makes no sense in Sandbox
        // (TimeLimit is forced to -1, see Network_Manager.OnServerSceneChanged),
        // so hide the whole box instead of just showing "unlimited" text in it.
        if (Manager != null && Manager.SandboxModeActive)
        {
            if (gameObject.activeSelf) gameObject.SetActive(false);
            return;
        }
        Time_Text.text = Time_format();

        // Server-authoritative - once time's up, don't end the match
        // outright: Sudden Death seals the map off ring by ring instead,
        // only actually ending the match once that concludes (see
        // Network_Manager.StartSuddenDeath).
        if (isServer && !matchEnded && GameSettings.Instance != null && GameSettings.Instance.MatchTimerArmed && GetRemaining() <= 0)
        {
            matchEnded = true;
            Manager.StartSuddenDeath();
        }
    }
    // Anchored on GameSettings.matchCountdownEndTime (the same instant
    // player input actually unlocks) instead of this object's own spawn
    // time - it used to start counting the moment this HUD object spawned,
    // well before the match-start lock/countdown even finished, silently
    // burning match time nobody could actually play through. Clamped to
    // never exceed duration, so the display just holds steady at the full
    // time limit during the lock window instead of counting down early.
    double GetRemaining()
    {
        if (GameSettings.Instance == null) return matchDuration;
        double duration = GameSettings.Instance.TimeLimit;
        // -1 = no limit - never counts down to the Update() auto-end check.
        if (duration < 0) return double.PositiveInfinity;
        double elapsed = NetworkTime.time - GameSettings.Instance.matchCountdownEndTime;
        return System.Math.Min(duration - elapsed, duration);
    }
    string Time_format()
    {
        if (GameSettings.Instance != null && GameSettings.Instance.TimeLimit < 0)
        {
            return LocalizationSettings.StringDatabase.GetLocalizedString("UI", "lobby_time_limit_unlimited");
        }
        timer = Mathf.Max(0f, (float)GetRemaining());
        int min = (int) timer / 60;
        int sec = (int) timer % 60;
        return string.Format("{0:00}:{1:00}", min, sec);
    }
}

}