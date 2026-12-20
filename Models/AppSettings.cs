using System;
using System.Collections.Generic;

namespace UpsDeck.Models;

public enum AlertSeverity
{
    Minimal,     // Quiet, unobtrusive small corner pill, no sound
    Standard,    // Clear banner + soft chime
    GamerOsd,    // Top-center/corner click-through non-activating OSD overlay + crisp ping
    Hardcore     // Pulsing high-visibility click-through OSD overlay + loud triple alarm tone
}

public enum CriticalActionType
{
    None,
    Hibernate,
    Sleep,
    Shutdown
}

public enum WidgetMode
{
    Compact,
    Extended
}

public enum TrayBadgeMode
{
    AutoPlugAndBolt,
    PercentageOnly,
    BatteryBarOnly
}

public enum MonitorBrightnessProvider
{
    BuiltInDdcCi,
    TwinkleTray
}

public enum StartupPriorityMode
{
    Disabled,
    Normal,
    HighPriority
}

public enum TelemetrySourceMode
{
    AutoUsb,          // Default: EcoFlow USB first, then standard Windows HID UPS / Battery
    EcoFlowUsb,       // EcoFlow USB (WinUSB + COM)
    WindowsHidUps,    // Standard Windows HID UPS / Battery (APC, CyberPower, Eaton, etc.)
    LanBridgeClient,  // Remote UpsDeck host on local Wi-Fi/LAN
    NutClient,        // Network UPS Tools (upsd port 3493)
    EcoFlowCloudApi   // Official EcoFlow Developer Open API (REST over Wi-Fi)
}

public enum PowerProfileId
{
    Normal,
    LowEco,
    MediumEco,
    MaxEco
}

public enum WallpaperEngineAction
{
    NoChange,
    Play,
    Pause,
    Stop
}

public enum CpuBoostOption
{
    NoChange,
    Aggressive,     // 2
    Efficient,      // 4
    Disabled        // 0
}

public sealed class PowerProfileConfig
{
    public PowerProfileId Id { get; set; }
    public string PowerPlanGuid { get; set; } = "";
    public bool WindowsEnergySaver { get; set; }
    public bool DisableTransparency { get; set; }
    public CpuBoostOption CpuBoost { get; set; } = CpuBoostOption.NoChange;
    public int MaxCpuPercent { get; set; } = 100; // 0 = no change, 30..100
    public bool ApplyBrightness { get; set; }
    public int BrightnessPercent { get; set; } = 80;
    public bool ApplyRefreshRate { get; set; }
    public int RefreshRateHz { get; set; } = 0; // 0 = no change
    public WallpaperEngineAction WallpaperAction { get; set; } = WallpaperEngineAction.NoChange;
}

public sealed class DynamicProfileRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public bool Enabled { get; set; } = true;
    public int ThresholdPercent { get; set; } = 100;
    public PowerProfileId TargetProfile { get; set; } = PowerProfileId.LowEco;
}

public sealed class AlertRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public bool Enabled { get; set; } = true;
    public int ThresholdPercent { get; set; } = 50;
    public AlertSeverity Severity { get; set; } = AlertSeverity.Standard;
    public bool PlaySound { get; set; } = true;
    public string CustomTitle { get; set; } = "";
}

public sealed class AppSettings
{
    // Telemetry Source & Remote Connections
    public TelemetrySourceMode SourceMode { get; set; } = TelemetrySourceMode.AutoUsb;

    // Built-in LAN Bridge (Host OFF by default!)
    public bool LanServerEnabled { get; set; } = false;
    public int LanServerPort { get; set; } = 47392;
    public string LanClientHost { get; set; } = "";
    public int LanClientPort { get; set; } = 47392;

    // NUT (Network UPS Tools) Client
    public string NutHost { get; set; } = "127.0.0.1";
    public int NutPort { get; set; } = 3493;
    public string NutUpsName { get; set; } = ""; // blank = auto-detect first UPS on server

    // EcoFlow Open API (REST over Wi-Fi — official developer.ecoflow.com keys)
    public string EcoFlowCloudHost { get; set; } = "https://api-e.ecoflow.com"; // EU/Global or https://api-a.ecoflow.com (US)
    public string EcoFlowAccessKey { get; set; } = "";
    public string EcoFlowSecretKey { get; set; } = "";
    public string EcoFlowDeviceSn { get; set; } = "";

    // Polling & System
    public string Language { get; set; } = "auto"; // "auto", "en", "uk", "ru"
    public double PollIntervalSeconds { get; set; } = 3.0;
    public bool StartWithWindows { get; set; } = false;
    public StartupPriorityMode StartupMode { get; set; } = StartupPriorityMode.Disabled;
    public bool StartMinimizedToTray { get; set; } = false;
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public int NominalCapacityWh { get; set; } = 858; // RIVER 3 Plus (286Wh) + EB600 (572Wh) = 858Wh

    // Tray Icon & Wide Taskbar Battery Indicator
    public int TrayGreenMinPercent { get; set; } = 70;
    public int TrayYellowMinPercent { get; set; } = 30;
    public bool TrayShowPercentText { get; set; } = false;
    public bool TrayShowPowerBadge { get; set; } = true;
    public bool TaskbarBarEnabled { get; set; } = true;
    public bool TaskbarBarShowPercent { get; set; } = true;
    public bool HideTrayIconWhenTaskbarBarActive { get; set; } = true;
    public int TaskbarBarOffsetX { get; set; } = 0;

    // Desktop Widget
    public bool WidgetEnabled { get; set; } = true;
    public WidgetMode WidgetMode { get; set; } = WidgetMode.Compact;
    public bool WidgetTopMost { get; set; } = false; // Default: Desktop-only (behind normal windows!)
    public bool WidgetLockPosition { get; set; } = false;
    public double WidgetOpacity { get; set; } = 0.92;
    public double WidgetLeft { get; set; } = -1; // -1 = auto bottom-right
    public double WidgetTop { get; set; } = -1;

    // Alert Rules
    public int AlertHysteresisPercent { get; set; } = 3;
    public bool AlertOnPowerLost { get; set; } = true;
    public AlertSeverity PowerLostSeverity { get; set; } = AlertSeverity.GamerOsd;
    public bool AlertOnPowerRestored { get; set; } = true;
    public AlertSeverity PowerRestoredSeverity { get; set; } = AlertSeverity.Minimal;
    public bool AlertOnFullCharge { get; set; } = false;
    public int FullChargeNotifyPercent { get; set; } = 100;

    // Voltage Instability Alerts
    public bool AlertOnUnstableVoltage { get; set; } = true;
    public int VoltageMinThreshold { get; set; } = 198;
    public int VoltageMaxThreshold { get; set; } = 245;
    public AlertSeverity VoltageAlertSeverity { get; set; } = AlertSeverity.Standard;

    public List<AlertRule> BatteryDropRules { get; set; } = new()
    {
        new AlertRule { ThresholdPercent = 70, Severity = AlertSeverity.Minimal, PlaySound = false, CustomTitle = "Заряд нижче 70%" },
        new AlertRule { ThresholdPercent = 50, Severity = AlertSeverity.Standard, PlaySound = true, CustomTitle = "Половина заряду (50%)" },
        new AlertRule { ThresholdPercent = 30, Severity = AlertSeverity.GamerOsd, PlaySound = true, CustomTitle = "Низький заряд (30%)" },
        new AlertRule { ThresholdPercent = 15, Severity = AlertSeverity.Hardcore, PlaySound = true, CustomTitle = "Критичний заряд (15%)!" }
    };

    // Power Management (Laptop Mode)
    public bool AutoSwitchPowerPlan { get; set; } = true;
    public string AcPowerPlanGuid { get; set; } = "";
    public string BatteryPowerPlanGuid { get; set; } = "";

    public bool CriticalActionEnabled { get; set; } = true;
    public int CriticalActionPercent { get; set; } = 12;
    public CriticalActionType CriticalAction { get; set; } = CriticalActionType.Hibernate;
    public int CriticalCountdownSeconds { get; set; } = 60;

    // Monitor Brightness (Built-in DDC/CI VCP 0x10 or Twinkle Tray — NEVER touches monitor power!)
    public bool TwinkleTrayEnabled { get; set; } = false;
    public MonitorBrightnessProvider BrightnessProvider { get; set; } = MonitorBrightnessProvider.BuiltInDdcCi;
    public string TwinkleTrayExePath { get; set; } = "";
    public int BrightnessOnAc { get; set; } = 80;
    public int BrightnessOnBattery { get; set; } = 35;
    public double BrightnessFadeDurationSeconds { get; set; } = 1.5; // 0 = instant, 0.5..10s smooth fade

    // Anti-Spam / Anti-Flap Stabilization (prevents profile & brightness flickering during unstable grid!)
    public bool AntiSpamEnabled { get; set; } = true;
    public int AntiSpamGridLostDelaySeconds { get; set; } = 3;     // Ignore micro-blips before entering Eco (0..15s)
    public int AntiSpamGridStableSeconds { get; set; } = 30;       // Grid must stay stably in-bounds before exiting Eco (5..180s)
    public int AntiSpamChargeDeltaPercent { get; set; } = 2;       // +N% charge recovery before exiting Eco (0=timer only, auto-bypassed at >=99% or Bypass)

    // Wallpaper Engine Integration (auto-detected from Steam or custom path)
    public bool WallpaperEngineEnabled { get; set; } = true;
    public string WallpaperEngineExePath { get; set; } = "";

    // Multi-tier Power Profiles (Normal / LowEco / MediumEco / MaxEco) + Dynamic % Switching
    public bool UseDynamicProfileRules { get; set; } = true;
    public PowerProfileId DefaultBatteryProfile { get; set; } = PowerProfileId.LowEco;
    public List<PowerProfileConfig> PowerProfiles { get; set; } = CreateDefaultProfiles();
    public List<DynamicProfileRule> DynamicProfileRules { get; set; } = new()
    {
        new DynamicProfileRule { Enabled = true, ThresholdPercent = 100, TargetProfile = PowerProfileId.LowEco },
        new DynamicProfileRule { Enabled = true, ThresholdPercent = 60, TargetProfile = PowerProfileId.MediumEco },
        new DynamicProfileRule { Enabled = true, ThresholdPercent = 30, TargetProfile = PowerProfileId.MaxEco }
    };

    public static List<PowerProfileConfig> CreateDefaultProfiles() => new()
    {
        new PowerProfileConfig
        {
            Id = PowerProfileId.Normal,
            WindowsEnergySaver = false,
            DisableTransparency = false,
            CpuBoost = CpuBoostOption.Aggressive,
            MaxCpuPercent = 100,
            ApplyBrightness = true,
            BrightnessPercent = 80,
            ApplyRefreshRate = false,
            RefreshRateHz = 0,
            WallpaperAction = WallpaperEngineAction.Play
        },
        new PowerProfileConfig
        {
            Id = PowerProfileId.LowEco,
            WindowsEnergySaver = false,
            DisableTransparency = false,
            CpuBoost = CpuBoostOption.Efficient,
            MaxCpuPercent = 100,
            ApplyBrightness = true,
            BrightnessPercent = 65,
            ApplyRefreshRate = false,
            RefreshRateHz = 120,
            WallpaperAction = WallpaperEngineAction.Pause
        },
        new PowerProfileConfig
        {
            Id = PowerProfileId.MediumEco,
            WindowsEnergySaver = true,
            DisableTransparency = false,
            CpuBoost = CpuBoostOption.Disabled,
            MaxCpuPercent = 90,
            ApplyBrightness = true,
            BrightnessPercent = 45,
            ApplyRefreshRate = false,
            RefreshRateHz = 60,
            WallpaperAction = WallpaperEngineAction.Pause
        },
        new PowerProfileConfig
        {
            Id = PowerProfileId.MaxEco,
            WindowsEnergySaver = true,
            DisableTransparency = true,
            CpuBoost = CpuBoostOption.Disabled,
            MaxCpuPercent = 65,
            ApplyBrightness = true,
            BrightnessPercent = 25,
            ApplyRefreshRate = false,
            RefreshRateHz = 60,
            WallpaperAction = WallpaperEngineAction.Stop
        }
    };

    public PowerProfileConfig GetProfile(PowerProfileId id)
    {
        PowerProfiles ??= CreateDefaultProfiles();
        var found = PowerProfiles.Find(p => p.Id == id);
        if (found != null) return found;
        var def = CreateDefaultProfiles().Find(p => p.Id == id) ?? new PowerProfileConfig { Id = id };
        PowerProfiles.Add(def);
        return def;
    }
}

public sealed class OutageRecord
{
    public DateTime StartTime { get; set; }
    public DateTime? EndTime { get; set; }
    public int StartPercent { get; set; }
    public int EndPercent { get; set; }
    public double PeakOutputWatts { get; set; }
    public double MinGridVoltageBefore { get; set; }
    public string Notes { get; set; } = "";

    public string DurationText
    {
        get
        {
            var end = EndTime ?? DateTime.Now;
            var d = end - StartTime;
            if (d.TotalHours >= 1) return $"{(int)d.TotalHours}г {d.Minutes:D2}хв";
            if (d.TotalMinutes >= 1) return $"{d.Minutes}хв {d.Seconds:D2}с";
            return $"{Math.Max(1, (int)d.TotalSeconds)} сек";
        }
    }

    public string DeltaPercentText => $"{StartPercent}% → {EndPercent}%";
}
