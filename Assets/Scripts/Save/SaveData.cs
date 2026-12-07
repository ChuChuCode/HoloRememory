using System;
using System.Collections.Generic;

namespace HR.Save{
// Plain data, no Unity/Mirror dependency - serialized with Newtonsoft
// (com.unity.nuget.newtonsoft-json, already a package dependency) by
// SaveSystem, both to the local save file and to Steam Cloud.
[Serializable]
public class SaveData
{
    public int SchemaVersion = 1;
    public int Currency = 0;
    // Namespaced so characters/skins/collectibles can share one list
    // without colliding, e.g. "character:4", "collectible:xyz". No
    // consumer other than SaveSystem needs to parse the prefix.
    public List<string> UnlockedIds = new List<string>();
    public PlayerStats Stats = new PlayerStats();
}

// Lifetime career totals for this local save - see SaveSystem.Record*. Local/
// client-trusted the same way the rest of SaveData is (class comment on
// SaveSystem): a personal stats page, not a competitive/anti-cheat metric.
[Serializable]
public class PlayerStats
{
    public int BombsPlaced = 0;
    public int BlocksDestroyed = 0;
    public int Deaths = 0;
    public int MatchesPlayed = 0;
    // CharacterBase.CharacterID -> number of matches played as that
    // character. Dictionary<int,int> serializes fine with Newtonsoft (as a
    // JSON object with stringified keys) - no extra wrapper type needed.
    public Dictionary<int, int> CharacterPlayCounts = new Dictionary<int, int>();
}
}
