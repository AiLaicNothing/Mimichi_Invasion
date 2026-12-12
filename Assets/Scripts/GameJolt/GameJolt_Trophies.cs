/// <summary>
/// The game's achievements. Each one maps to a Game Jolt trophy.
/// To add one: add it to the enum, create the trophy on Game Jolt, paste its ID below,
/// then call GameJolt_Manager.Unlock(Achievement.X) wherever it should unlock.
/// </summary>
public enum Achievement
{
    FirstBlood,   // kill your first enemy
    Exterminator, // kill ExterminatorKills enemies in total (across all matches)
    Survivor,     // clear SurvivorWaves waves in one match
    Veteran,      // clear VeteranWaves waves in one match
    BossSlayer,   // be in a match when a boss dies
    TeamPlayer,   // clear a wave in an online match
}

public static class GameJolt_Trophies
{
    // Thresholds
    public const int ExterminatorKills = 100;
    public const int SurvivorWaves = 5;
    public const int VeteranWaves = 10;

    /// <summary>
    /// Trophy IDs from gamejolt.com > Dashboard > your game > Game API > Trophies.
    /// 0 = not created yet: that achievement is simply skipped.
    /// </summary>
    public static int GetId(Achievement achievement) => achievement switch
    {
        Achievement.FirstBlood => 0,
        Achievement.Exterminator => 0,
        Achievement.Survivor => 0,
        Achievement.Veteran => 0,
        Achievement.BossSlayer => 0,
        Achievement.TeamPlayer => 0,
        _ => 0
    };
}
