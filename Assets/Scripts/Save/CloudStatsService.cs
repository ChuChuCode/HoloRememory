using System;
using System.Collections.Generic;
using UnityEngine;
using Unity.Services.Core;
using Unity.Services.Authentication;
using Unity.Services.Leaderboards;

namespace HR.Save{
// Global, cross-session, cross-player leaderboards via Unity Gaming
// Services - a separate, parallel copy of the same totals SteamStatsService
// pushes to Steam's own Leaderboards (see SaveSystem.SyncStatsToCloud),
// chosen so losing/dropping either backend later doesn't mean starting
// over. Signed in anonymously - no separate account UI; the same player
// identity persists locally across restarts on this device (Authentication
// caches its own session token under the hood).
//
// Self-bootstrapping (RuntimeInitializeOnLoadMethod below) - no scene/
// prefab wiring needed, same reasoning as every other "find a clear spot
// automatically" piece built this session: one less thing to forget to
// place in the Editor.
//
// Best-effort throughout: every failure just logs a warning and gives up -
// this should never be able to break a match over a dropped network call
// or a not-yet-linked Unity Cloud Project.
//
// Setup this code can't do for you: the four leaderboard IDs below have to
// actually exist as Leaderboards on this project's Unity Dashboard (Engage
// > Leaderboards) before AddPlayerScoreAsync will succeed against them.
public class CloudStatsService : MonoBehaviour
{
    public static CloudStatsService Instance { get; private set; }

    const string BombsPlacedLeaderboard = "bombs_placed";
    const string BlocksDestroyedLeaderboard = "blocks_destroyed";
    const string DeathsLeaderboard = "deaths";
    const string MatchesPlayedLeaderboard = "matches_played";
    // One leaderboard per character ID (CharacterBase.CharacterID) - e.g.
    // "character_4_plays" for Rui. The Dashboard side (one leaderboard per
    // currently-existing character) can be set up whenever; this just
    // always submits whatever's actually in CharacterPlayCounts today, new
    // characters included, with no further code changes needed later.
    static string CharacterPlaysLeaderboard(int characterId) => $"character_{characterId}_plays";

    bool isReady;
    // Circuit breaker - the Dashboard leaderboards aren't created yet during
    // development, so every submission fails the same way every time. Without
    // this, each match end re-pays the full network round trip for all ~5
    // leaderboards again, which is what made testing (repeated match ends)
    // feel like it kept stalling. One real failure is enough to know none of
    // them will succeed this session - stop trying until next launch.
    bool disabledAfterFailure;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Bootstrap()
    {
        if (Instance != null) return;
        GameObject go = new GameObject(nameof(CloudStatsService));
        go.AddComponent<CloudStatsService>();
    }

    async void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        DontDestroyOnLoad(gameObject);

        try
        {
            await UnityServices.InitializeAsync();
            if (!AuthenticationService.Instance.IsSignedIn)
            {
                await AuthenticationService.Instance.SignInAnonymouslyAsync();
            }
            isReady = true;
        }
        catch (Exception e)
        {
            // Most likely cause during development: this Unity project
            // isn't linked to a Unity Cloud Project yet, or the four
            // leaderboards haven't been created on the Dashboard yet.
            Debug.LogWarning($"[CloudStatsService] Failed to initialize: {e}");
        }
    }

    public void SubmitStats(PlayerStats stats)
    {
        if (!isReady || disabledAfterFailure) return;
        SubmitScore(BombsPlacedLeaderboard, stats.BombsPlaced);
        SubmitScore(BlocksDestroyedLeaderboard, stats.BlocksDestroyed);
        SubmitScore(DeathsLeaderboard, stats.Deaths);
        SubmitScore(MatchesPlayedLeaderboard, stats.MatchesPlayed);
        foreach (KeyValuePair<int, int> entry in stats.CharacterPlayCounts)
        {
            SubmitScore(CharacterPlaysLeaderboard(entry.Key), entry.Value);
        }
    }

    async void SubmitScore(string leaderboardId, int score)
    {
        try
        {
            await LeaderboardsService.Instance.AddPlayerScoreAsync(leaderboardId, score);
        }
        catch (Exception e)
        {
            disabledAfterFailure = true;
            Debug.LogWarning($"[CloudStatsService] Failed to submit '{leaderboardId}' - disabling further cloud stat submissions this session (most likely cause: this leaderboard isn't created on the Unity Dashboard yet): {e}");
        }
    }
}
}
