using System;
using System.IO;
using System.Text.Json;
using Godot;

namespace DraftWarfare.Core;

/// <summary>
/// Cross-platform local career profile & achievement stats stored in user:// (B4).
/// Uses System.Text.Json + ProjectSettings.GlobalizePath (zero OS-specific APIs).
/// </summary>
public sealed class SaveManager
{
    public sealed class PlayerProfileData
    {
        public int TotalRunsPlayed { get; set; }
        public int TotalVictories { get; set; }
        public int TotalEnemiesDefeated { get; set; }
        public int TotalQedCrits { get; set; }
        public int TotalIslandsCollapsed { get; set; }
        public int HighestSingleHitDamage { get; set; }
        public int BestVictoryTurns { get; set; }
    }

    private const string SaveVirtualPath = "user://draft_warfare_profile.json";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public PlayerProfileData Profile { get; private set; } = new();

    public void Load()
    {
        try
        {
            string fullPath = ProjectSettings.GlobalizePath(SaveVirtualPath);
            if (!File.Exists(fullPath))
            {
                Profile = new PlayerProfileData();
                return;
            }

            string json = File.ReadAllText(fullPath);
            Profile = JsonSerializer.Deserialize<PlayerProfileData>(json, JsonOptions) ?? new PlayerProfileData();
        }
        catch (Exception ex)
        {
            GD.PushWarning($"SaveManager.Load failed, resetting profile: {ex.Message}");
            Profile = new PlayerProfileData();
        }
    }

    public void Save()
    {
        try
        {
            string fullPath = ProjectSettings.GlobalizePath(SaveVirtualPath);
            string? dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string json = JsonSerializer.Serialize(Profile, JsonOptions);
            File.WriteAllText(fullPath, json);
        }
        catch (Exception ex)
        {
            GD.PushWarning($"SaveManager.Save failed: {ex.Message}");
        }
    }

    public void RecordRunStarted()
    {
        Profile.TotalRunsPlayed++;
        Save();
    }

    public void RecordEnemyDefeated()
    {
        Profile.TotalEnemiesDefeated++;
    }

    public void RecordHitDamage(int damage, bool isQedCrit)
    {
        if (damage > Profile.HighestSingleHitDamage)
        {
            Profile.HighestSingleHitDamage = damage;
        }

        if (isQedCrit)
        {
            Profile.TotalQedCrits++;
        }
    }

    public void RecordIslandCollapsed()
    {
        Profile.TotalIslandsCollapsed++;
    }

    public void RecordRunFinished(bool victory, int totalTurns)
    {
        if (victory)
        {
            Profile.TotalVictories++;
            if (Profile.BestVictoryTurns <= 0 || totalTurns < Profile.BestVictoryTurns)
            {
                Profile.BestVictoryTurns = totalTurns;
            }
        }

        Save();
    }
}
