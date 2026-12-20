using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using UpsDeck.Models;

namespace UpsDeck.Services;

public static class SettingsStore
{
    private static readonly string AppDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "UpsDeck");

    private static readonly string SettingsPath = Path.Combine(AppDir, "settings.json");
    private static readonly string HistoryPath = Path.Combine(AppDir, "outages.json");

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static AppSettings LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                var s = JsonSerializer.Deserialize<AppSettings>(json, JsonOpts);
                if (s != null)
                {
                    s.BatteryDropRules ??= new List<AlertRule>();
                    if (s.PowerProfiles == null || s.PowerProfiles.Count < 4)
                        s.PowerProfiles = AppSettings.CreateDefaultProfiles();
                    s.DynamicProfileRules ??= new List<DynamicProfileRule>
                    {
                        new() { Enabled = true, ThresholdPercent = 100, TargetProfile = PowerProfileId.LowEco },
                        new() { Enabled = true, ThresholdPercent = 60, TargetProfile = PowerProfileId.MediumEco },
                        new() { Enabled = true, ThresholdPercent = 30, TargetProfile = PowerProfileId.MaxEco }
                    };
                    s.PollIntervalSeconds = Math.Clamp(Math.Round(s.PollIntervalSeconds * 2.0) / 2.0, 0.5, 30.0);
                    s.BrightnessFadeDurationSeconds = Math.Clamp(Math.Round(s.BrightnessFadeDurationSeconds * 2.0) / 2.0, 0.0, 10.0);
                    s.AntiSpamGridLostDelaySeconds = Math.Clamp(s.AntiSpamGridLostDelaySeconds, 0, 30);
                    s.AntiSpamGridStableSeconds = Math.Clamp(s.AntiSpamGridStableSeconds, 0, 300);
                    s.AntiSpamChargeDeltaPercent = Math.Clamp(s.AntiSpamChargeDeltaPercent, 0, 15);
                    s.TrayGreenMinPercent = Math.Clamp(s.TrayGreenMinPercent, 20, 99);
                    s.TrayYellowMinPercent = Math.Clamp(s.TrayYellowMinPercent, 5, s.TrayGreenMinPercent - 1);
                    s.WidgetOpacity = Math.Clamp(s.WidgetOpacity, 0.35, 1.0);
                    return s;
                }
            }
        }
        catch { }
        return new AppSettings();
    }

    public static void SaveSettings(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(AppDir);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(settings, JsonOpts));
        }
        catch { }
    }

    public static List<OutageRecord> LoadOutages()
    {
        try
        {
            if (File.Exists(HistoryPath))
            {
                var json = File.ReadAllText(HistoryPath);
                return JsonSerializer.Deserialize<List<OutageRecord>>(json, JsonOpts) ?? new List<OutageRecord>();
            }
        }
        catch { }
        return new List<OutageRecord>();
    }

    public static void SaveOutages(List<OutageRecord> records)
    {
        try
        {
            Directory.CreateDirectory(AppDir);
            // Keep latest 200 records
            if (records.Count > 200)
                records = records.GetRange(0, 200);
            File.WriteAllText(HistoryPath, JsonSerializer.Serialize(records, JsonOpts));
        }
        catch { }
    }
}
