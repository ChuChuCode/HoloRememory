using System.Collections.Generic;
using UnityEngine;
#if !DISABLESTEAMWORKS
using Steamworks;
#endif

namespace HR.Save{
// Steam's own equivalent of CloudStatsService - the same four lifetime
// totals, pushed to Steam Leaderboards instead of (in addition to) Unity
// Gaming Services (see SaveSystem.SyncStatsToCloud). #if !DISABLESTEAMWORKS-
// guarded throughout, same as the rest of this project's Steam integration
// (SaveSystem's own cloud-save mirror, FizzySteamworks) - compiles out
// cleanly for a build with Steam support stripped.
//
// Self-bootstrapping (RuntimeInitializeOnLoadMethod below), same reasoning
// as CloudStatsService - no scene/prefab wiring needed.
//
// Steam explicitly rate-limits leaderboard uploads (10 per 10 minutes, one
// outstanding call at a time - see Steamworks partner docs), so this only
// ever runs from SaveSystem.SyncStatsToCloud(), itself only called once per
// match (GameSettings.ApplyMatchFinished) - nowhere near that limit. The
// queue+uploadInFlight below exists purely to serialize the four stats'
// own uploads one at a time, not to work around real spam.
//
// Setup this code can't do for you: needs a real (non-480/Spacewar) Steam
// App ID to mean anything as "global" data - see the Leaderboard tab on
// the Steamworks partner site for that App ID. FindOrCreateLeaderboard
// below creates each leaderboard automatically the first time it's used,
// so no manual leaderboard setup is required once the App ID is real.
public class SteamStatsService : MonoBehaviour
{
    public static SteamStatsService Instance { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Bootstrap()
    {
        if (Instance != null) return;
        GameObject go = new GameObject(nameof(SteamStatsService));
        go.AddComponent<SteamStatsService>();
    }

#if !DISABLESTEAMWORKS
    CallResult<LeaderboardFindResult_t> findResult;
    CallResult<LeaderboardScoreUploaded_t> uploadResult;

    readonly Dictionary<string, SteamLeaderboard_t> cachedHandles = new();
    readonly Queue<(string id, int score)> pending = new();
    bool uploadInFlight;
    // Set right before a find-or-create call goes out, read back once its
    // CallResult fires - CallResult's own callback signature has no room
    // to carry this through directly.
    string pendingLeaderboardId;
    int pendingScore;
#endif

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        DontDestroyOnLoad(gameObject);
#if !DISABLESTEAMWORKS
        findResult = CallResult<LeaderboardFindResult_t>.Create(OnLeaderboardFound);
        uploadResult = CallResult<LeaderboardScoreUploaded_t>.Create(OnScoreUploaded);
#endif
    }

    // Steam's own public test App ID (Spacewar) - every developer testing
    // Steamworks integration before their real App ID exists runs under
    // this same ID, so any leaderboard created here is shared with every
    // one of them, not private test data. Uploading real stats to it would
    // mean this project's "global" leaderboard is actually a mix of
    // strangers' unrelated test runs - not just meaningless, actively
    // confusing if anyone ever sees it. Skip entirely while on 480; this
    // starts working the instant CCMC provisions the real App ID, no code
    // change or manual re-enable needed.
    const uint SteamTestAppId = 480;
    bool loggedTestAppIdSkip;

    public void SubmitStats(PlayerStats stats)
    {
#if !DISABLESTEAMWORKS
        if (!SteamManager.Initialized) return;
        if ((uint)SteamUtils.GetAppID() == SteamTestAppId)
        {
            if (!loggedTestAppIdSkip)
            {
                loggedTestAppIdSkip = true;
                Debug.Log("[SteamStatsService] Running under Steam's test App ID (480) - skipping leaderboard upload so it doesn't write into the shared public test sandbox. Totals still save locally (see SaveSystem).");
            }
            return;
        }
        // Sort direction here is just this leaderboard's own display
        // convention (who shows at rank 1), not uploaded per-score - fine
        // to revisit per stat later (e.g. "deaths" read as better-when-
        // lower) without touching this upload code at all.
        Enqueue("bombs_placed", stats.BombsPlaced);
        Enqueue("blocks_destroyed", stats.BlocksDestroyed);
        Enqueue("deaths", stats.Deaths);
        Enqueue("matches_played", stats.MatchesPlayed);
        // One leaderboard per character ID - same naming as
        // CloudStatsService.CharacterPlaysLeaderboard, so the two backends
        // read as the same dataset even though nothing actually shares code
        // between them. FindOrCreateLeaderboard makes each one the first
        // time it's needed - no per-character Steamworks setup required.
        foreach (KeyValuePair<int, int> entry in stats.CharacterPlayCounts)
        {
            Enqueue($"character_{entry.Key}_plays", entry.Value);
        }
#endif
    }

#if !DISABLESTEAMWORKS
    void Enqueue(string leaderboardId, int score)
    {
        pending.Enqueue((leaderboardId, score));
        TryProcessNext();
    }

    void TryProcessNext()
    {
        if (uploadInFlight || pending.Count == 0) return;
        (string id, int score) = pending.Dequeue();
        uploadInFlight = true;

        if (cachedHandles.TryGetValue(id, out SteamLeaderboard_t handle))
        {
            UploadScore(handle, score);
            return;
        }

        pendingLeaderboardId = id;
        pendingScore = score;
        SteamAPICall_t call = SteamUserStats.FindOrCreateLeaderboard(
            id,
            ELeaderboardSortMethod.k_ELeaderboardSortMethodDescending,
            ELeaderboardDisplayType.k_ELeaderboardDisplayTypeNumeric);
        findResult.Set(call);
    }

    void OnLeaderboardFound(LeaderboardFindResult_t result, bool ioFailure)
    {
        if (ioFailure || result.m_bLeaderboardFound == 0)
        {
            Debug.LogWarning($"[SteamStatsService] Could not find/create leaderboard '{pendingLeaderboardId}'.");
            uploadInFlight = false;
            TryProcessNext();
            return;
        }
        cachedHandles[pendingLeaderboardId] = result.m_hSteamLeaderboard;
        UploadScore(result.m_hSteamLeaderboard, pendingScore);
    }

    void UploadScore(SteamLeaderboard_t handle, int score)
    {
        SteamAPICall_t call = SteamUserStats.UploadLeaderboardScore(
            handle, ELeaderboardUploadScoreMethod.k_ELeaderboardUploadScoreMethodKeepBest, score, null, 0);
        uploadResult.Set(call);
    }

    void OnScoreUploaded(LeaderboardScoreUploaded_t result, bool ioFailure)
    {
        if (ioFailure || result.m_bSuccess == 0)
        {
            Debug.LogWarning("[SteamStatsService] Score upload failed.");
        }
        uploadInFlight = false;
        TryProcessNext();
    }
#endif
}
}
