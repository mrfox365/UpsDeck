using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using UpsDeck.Models;
using UpsDeck.UI;

namespace UpsDeck.Services;

/// <summary>
/// Evaluates live telemetry against all user alert rules, voltage bounds,
/// hybrid anti-spam / anti-flap stabilization, voltage protection detection,
/// laptop-mode power profiles, outage logging, and critical actions.
/// </summary>
public sealed class AlertEngine
{
    public AppSettings Settings { get; set; }
    public List<OutageRecord> Outages { get; }

    private bool _hasBaseline;
    private bool _wasRawOnGrid = true;
    private bool _effectiveOnGrid = true;

    // Anti-spam / anti-flap state
    private DateTime? _pendingBatterySince;
    private DateTime? _pendingGridStableSince;
    private DateTime? _continuousBypassSince;
    private int? _gridReturnBaseCharge;
    private readonly Queue<DateTime> _recentFlaps = new();

    // Voltage protection tracking
    private double _lastKnownGridVoltage = 220;
    private double _lastOutOfRangeVoltage;
    private DateTime _lastOutOfRangeVoltageTime = DateTime.MinValue;
    private bool _voltageProtectionLatched;

    // Alert deduplication & critical countdown
    private readonly HashSet<string> _triggeredRuleIds = new();
    private bool _fullChargeTriggered;
    private DateTime _lastVoltageAlertTime = DateTime.MinValue;
    private DateTime _criticalSnoozeUntil = DateTime.MinValue;
    private bool _criticalTriggeredThisDischarge;
    private CriticalCountdownWindow? _activeCountdown;
    private OutageRecord? _activeOutage;

    public PowerProfileId ActiveProfile { get; private set; } = PowerProfileId.Normal;
    public bool IsEnergySaverActive => ActiveProfile != PowerProfileId.Normal;
    public bool IsManualOverride { get; private set; }

    // Live diagnostics for Dashboard & Widget UI
    public bool IsVoltageProtectionActive { get; private set; }
    public double VoltageProtectionTriggerV { get; private set; }
    public bool IsAntiSpamHolding { get; private set; }
    public string AntiSpamStatusText { get; private set; } = "";

    public event Action? OutagesChanged;
    public event Action? EnergySaverStateChanged;

    public AlertEngine(AppSettings settings, List<OutageRecord> outages)
    {
        Settings = settings;
        Outages = outages;
    }

    public void ResetRuleMemory()
    {
        _triggeredRuleIds.Clear();
        _fullChargeTriggered = false;
        _criticalTriggeredThisDischarge = false;
        _criticalSnoozeUntil = DateTime.MinValue;
        _pendingBatterySince = null;
        _pendingGridStableSince = null;
        _continuousBypassSince = null;
        _gridReturnBaseCharge = null;
        _recentFlaps.Clear();
        _voltageProtectionLatched = false;
        IsVoltageProtectionActive = false;
        VoltageProtectionTriggerV = 0;
        IsAntiSpamHolding = false;
        AntiSpamStatusText = "";
    }

    public void Process(TelemetrySnapshot snap)
    {
        if (!snap.IsConnected) return;

        var now = DateTime.Now;
        bool rawOnGrid = snap.FlowState != PowerFlowState.Discharging;

        // Track live AC voltage & detect Voltage Protection state
        UpdateVoltageProtectionState(snap, rawOnGrid, now);

        if (!_hasBaseline)
        {
            _hasBaseline = true;
            _wasRawOnGrid = rawOnGrid;
            _effectiveOnGrid = rawOnGrid;

            if (!rawOnGrid)
            {
                foreach (var r in Settings.BatteryDropRules)
                    if (snap.ChargePercent <= r.ThresholdPercent)
                        _triggeredRuleIds.Add(r.Id);

                _activeOutage = new OutageRecord
                {
                    StartTime = now,
                    StartPercent = snap.ChargePercent,
                    EndPercent = snap.ChargePercent,
                    PeakOutputWatts = snap.TotalOutputWatts,
                    MinGridVoltageBefore = snap.GridVoltage >= 5.0 ? snap.GridVoltage : 0,
                    Notes = snap.IsSimulated ? Loc.T("SimStatus") : Loc.T("OutageStartedOnBattery")
                };
                Outages.Insert(0, _activeOutage);
                SettingsStore.SaveOutages(Outages);
                OutagesChanged?.Invoke();

                var targetProf = EvaluateAutoProfile(snap, allowRelaxHysteresis: false);
                ApplyPowerProfile(targetProf, isManual: false);

                if (Settings.AlertOnPowerLost)
                {
                    ShowAlert(
                        Loc.T("NotifStartedOnBatteryTitle"),
                        $"{snap.ChargePercent}% • {GetProfileName(targetProf)} • {snap.TotalOutputWatts:F0} W",
                        $"{snap.ChargePercent}%",
                        "🔋",
                        Settings.PowerLostSeverity,
                        Color.FromRgb(245, 158, 11),
                        true);
                }
            }
            else
            {
                ActiveProfile = PowerProfileId.Normal;
                IsManualOverride = false;
                // PC booted on AC grid: detect ANY leftover Eco state (Battery power plan OR Best Power Efficiency
                // overlay left behind by LowEco on the same Balanced plan!) and cleanly restore Normal profile.
                bool stuckInEco = SystemPowerTweaksService.IsBestEfficiencyOverlayActive();
                if (!stuckInEco && Settings.AutoSwitchPowerPlan && !string.IsNullOrWhiteSpace(Settings.BatteryPowerPlanGuid))
                {
                    var plans = PowerControlService.GetPowerPlans();
                    var active = plans.Find(p => p.IsActive);
                    if (active != null && active.Guid.Equals(Settings.BatteryPowerPlanGuid, StringComparison.OrdinalIgnoreCase))
                        stuckInEco = true;
                }
                if (stuckInEco)
                {
                    ApplyPowerProfile(PowerProfileId.Normal, isManual: false);
                }
                else
                {
                    // Always guarantee CPU boost / overlay / Energy Saver are not stuck from a prior battery session
                    if (Settings.AutoSwitchPowerPlan)
                        SystemPowerTweaksService.EnsureNormalCpuPowerAsync(Settings);
                    EnergySaverStateChanged?.Invoke();
                }
            }
            return;
        }

        // Track raw Grid <-> Battery flips over a rolling 5-minute window to detect voltage storms
        if (rawOnGrid != _wasRawOnGrid)
        {
            _recentFlaps.Enqueue(now);
            _wasRawOnGrid = rawOnGrid;
        }
        while (_recentFlaps.Count > 0 && (now - _recentFlaps.Peek()).TotalSeconds > 300)
            _recentFlaps.Dequeue();

        // 1. Hybrid Anti-Spam / Anti-Flap State Machine for Effective Grid <-> Battery transitions
        ProcessGridTransitionWithAntiSpam(snap, rawOnGrid, now);

        // Track active outage stats & evaluate dynamic % power profile rules while effectively on battery
        if (!_effectiveOnGrid)
        {
            if (_activeOutage != null)
            {
                _activeOutage.EndPercent = snap.ChargePercent;
                if (snap.TotalOutputWatts > _activeOutage.PeakOutputWatts)
                    _activeOutage.PeakOutputWatts = snap.TotalOutputWatts;
            }

            // Only step dynamic profiles while actually discharging (don't bump up/down during grid stabilization hold)
            if (!rawOnGrid && !IsManualOverride && Settings.UseDynamicProfileRules)
            {
                var desired = EvaluateAutoProfile(snap, allowRelaxHysteresis: true);
                if (desired != ActiveProfile)
                {
                    ApplyPowerProfile(desired, isManual: false);
                    ShowAlert(
                        Loc.F("NotifProfileSwitched", GetProfileName(desired)),
                        $"{snap.ChargePercent}% • {Loc.T("WidgetOut")}: {snap.TotalOutputWatts:F0} W",
                        $"{snap.ChargePercent}%",
                        "🍃",
                        AlertSeverity.Minimal,
                        Color.FromRgb(52, 211, 153),
                        false);
                }
            }
        }

        // 2. Battery Drop Thresholds (only when discharging)
        int hyst = Math.Max(1, Settings.AlertHysteresisPercent);
        foreach (var rule in Settings.BatteryDropRules)
        {
            if (!rule.Enabled) continue;

            if (snap.ChargePercent >= Math.Min(100, rule.ThresholdPercent + hyst))
            {
                _triggeredRuleIds.Remove(rule.Id);
            }
            else if (!rawOnGrid && snap.ChargePercent <= rule.ThresholdPercent && !_triggeredRuleIds.Contains(rule.Id))
            {
                _triggeredRuleIds.Add(rule.Id);
                string title = string.IsNullOrWhiteSpace(rule.CustomTitle)
                    ? Loc.F("NotifBattDropTitle", snap.ChargePercent)
                    : rule.CustomTitle;
                string sub = $"{snap.FlowStateLabel} • {Loc.T("WidgetOut")}: {snap.TotalOutputWatts:F0} W • {snap.FormattedRemainingTime}";
                var color = snap.ChargePercent <= Settings.TrayYellowMinPercent
                    ? Color.FromRgb(239, 68, 68)
                    : Color.FromRgb(245, 158, 11);

                ShowAlert(title, sub, $"{snap.ChargePercent}%", "🔋", rule.Severity, color, rule.PlaySound);
            }
        }

        // 3. Full Charge Alert
        if (Settings.AlertOnFullCharge)
        {
            if (snap.ChargePercent <= Settings.FullChargeNotifyPercent - hyst)
                _fullChargeTriggered = false;
            else if (rawOnGrid && snap.ChargePercent >= Settings.FullChargeNotifyPercent && !_fullChargeTriggered)
            {
                _fullChargeTriggered = true;
                ShowAlert(
                    Loc.F("NotifFullChargeTitle", snap.ChargePercent),
                    $"{Loc.T("WidgetGrid")}: {snap.GridVoltage:F1} V",
                    $"{snap.ChargePercent}%",
                    "✅",
                    AlertSeverity.Minimal,
                    Color.FromRgb(34, 197, 94),
                    false);
            }
        }

        // 4. Unstable Wall Voltage Alert (works both on grid AND when station enters voltage protection with live V)
        if (Settings.AlertOnUnstableVoltage && snap.GridVoltage >= 5.0)
        {
            bool low = snap.GridVoltage < Settings.VoltageMinThreshold;
            bool high = snap.GridVoltage > Settings.VoltageMaxThreshold;
            if ((low || high) && (now - _lastVoltageAlertTime).TotalSeconds >= 45)
            {
                _lastVoltageAlertTime = now;
                string kind = IsVoltageProtectionActive
                    ? Loc.T("VoltProtection")
                    : (low ? Loc.T("NotifLowVoltTitle") : Loc.T("NotifHighVoltTitle"));
                ShowAlert(
                    kind,
                    $"{snap.GridVoltage:F1} V ({snap.GridFrequencyHz} Hz) • {Settings.VoltageMinThreshold}–{Settings.VoltageMaxThreshold} V",
                    $"{snap.GridVoltage:F0} V",
                    IsVoltageProtectionActive ? "🛡" : "⚡",
                    Settings.VoltageAlertSeverity,
                    IsVoltageProtectionActive ? Color.FromRgb(239, 68, 68) : Color.FromRgb(249, 115, 22),
                    true);
            }
        }

        // 5. Critical Battery Action (ALWAYS cancels immediately on raw AC return for safety!)
        if (Settings.CriticalActionEnabled && Settings.CriticalAction != CriticalActionType.None)
        {
            if (rawOnGrid)
            {
                _criticalTriggeredThisDischarge = false;
                if (_activeCountdown != null)
                {
                    Application.Current.Dispatcher.Invoke(() =>
                    {
                        _activeCountdown?.CancelDueToGridRestored();
                        _activeCountdown = null;
                    });
                }
            }
            else if (snap.ChargePercent <= Settings.CriticalActionPercent
                     && !_criticalTriggeredThisDischarge
                     && now >= _criticalSnoozeUntil
                     && _activeCountdown == null)
            {
                _criticalTriggeredThisDischarge = true;
                TriggerCriticalCountdown(snap);
            }
        }
    }

    private void UpdateVoltageProtectionState(TelemetrySnapshot snap, bool rawOnGrid, DateTime now)
    {
        bool hasVoltageSensor = snap.GridVoltage >= 5.0;
        bool outOfRange = hasVoltageSensor
            && (snap.GridVoltage < Settings.VoltageMinThreshold || snap.GridVoltage > Settings.VoltageMaxThreshold);

        if (hasVoltageSensor)
        {
            _lastKnownGridVoltage = snap.GridVoltage;
            if (outOfRange)
            {
                _lastOutOfRangeVoltage = snap.GridVoltage;
                _lastOutOfRangeVoltageTime = now;
            }
        }

        if (!rawOnGrid)
        {
            if (hasVoltageSensor)
            {
                // Station reports live wall voltage while refusing AC bypass -> definite Voltage Protection!
                _voltageProtectionLatched = true;
                IsVoltageProtectionActive = true;
                VoltageProtectionTriggerV = snap.GridVoltage;
            }
            else if (_voltageProtectionLatched || (now - _lastOutOfRangeVoltageTime).TotalSeconds <= 18.0)
            {
                // Station physically opened its AC relay (reporting 0 V) right after out-of-range voltage!
                _voltageProtectionLatched = true;
                IsVoltageProtectionActive = true;
                VoltageProtectionTriggerV = _lastOutOfRangeVoltage;
            }
            else
            {
                IsVoltageProtectionActive = false;
                VoltageProtectionTriggerV = 0;
            }
        }
        else
        {
            // Back on grid: clear voltage protection latch once voltage is healthy (or no V sensor)
            if (!outOfRange)
            {
                _voltageProtectionLatched = false;
                IsVoltageProtectionActive = false;
                VoltageProtectionTriggerV = 0;
            }
            else
            {
                // Still on grid but voltage out of range (pre-trip warning)
                IsVoltageProtectionActive = false;
                VoltageProtectionTriggerV = snap.GridVoltage;
            }
        }
    }

    private void ProcessGridTransitionWithAntiSpam(TelemetrySnapshot snap, bool rawOnGrid, DateTime now)
    {
        if (!Settings.AntiSpamEnabled)
        {
            IsAntiSpamHolding = false;
            AntiSpamStatusText = "";
            _pendingBatterySince = null;
            _pendingGridStableSince = null;
            _continuousBypassSince = null;
            _gridReturnBaseCharge = null;

            if (_effectiveOnGrid && !rawOnGrid)
            {
                _effectiveOnGrid = false;
                OnGridLost(snap);
            }
            else if (!_effectiveOnGrid && rawOnGrid)
            {
                _effectiveOnGrid = true;
                OnGridRestored(snap);
            }
            return;
        }

        // CASE A: Effectively on Grid, raw telemetry dropped to Battery
        if (_effectiveOnGrid)
        {
            if (!rawOnGrid)
            {
                int entryDelay = Math.Clamp(Settings.AntiSpamGridLostDelaySeconds, 0, 30);
                if (entryDelay == 0)
                {
                    _pendingBatterySince = null;
                    _effectiveOnGrid = false;
                    IsAntiSpamHolding = false;
                    AntiSpamStatusText = "";
                    OnGridLost(snap);
                }
                else
                {
                    _pendingBatterySince ??= now;
                    double elapsed = (now - _pendingBatterySince.Value).TotalSeconds;
                    if (elapsed >= entryDelay)
                    {
                        _pendingBatterySince = null;
                        _effectiveOnGrid = false;
                        IsAntiSpamHolding = false;
                        AntiSpamStatusText = "";
                        OnGridLost(snap);
                    }
                    else
                    {
                        int rem = Math.Max(1, (int)Math.Ceiling(entryDelay - elapsed));
                        IsAntiSpamHolding = true;
                        AntiSpamStatusText = Loc.F("AntiSpamEntryHold", rem);
                    }
                }
            }
            else
            {
                // Micro-blip recovered before entry delay expired -> zero switches!
                _pendingBatterySince = null;
                IsAntiSpamHolding = false;
                AntiSpamStatusText = "";
            }
            return;
        }

        // CASE B: Effectively on Battery (Eco active), evaluating whether Grid is truly back & stable
        if (!rawOnGrid)
        {
            // Still on battery (or dipped back to battery during a flap!) -> reset grid stabilization quietly!
            _pendingGridStableSince = null;
            _continuousBypassSince = null;
            _gridReturnBaseCharge = null;
            IsAntiSpamHolding = false;
            AntiSpamStatusText = "";
            return;
        }

        // Raw grid IS back while effectively on battery: check stability!
        bool voltageHealthy = snap.GridVoltage < 5.0
            || (snap.GridVoltage >= Settings.VoltageMinThreshold && snap.GridVoltage <= Settings.VoltageMaxThreshold);

        if (!voltageHealthy)
        {
            // Voltage is still outside safe limits (e.g. 168V dancing near cutoff) -> keep holding Eco!
            _pendingGridStableSince = null;
            _continuousBypassSince = null;
            IsAntiSpamHolding = true;
            AntiSpamStatusText = Loc.F("AntiSpamUnstableV", snap.GridVoltage);
            return;
        }

        _pendingGridStableSince ??= now;
        _gridReturnBaseCharge ??= snap.ChargePercent;

        if (snap.FlowState == PowerFlowState.Bypass)
            _continuousBypassSince ??= now;
        else
            _continuousBypassSince = null;

        int baseStableSec = Math.Clamp(Settings.AntiSpamGridStableSeconds, 0, 300);
        // Adaptive storm penalty: if >= 4 flips occurred in the last 5 minutes (2+ flap cycles), double hold up to 180s
        bool stormDetected = _recentFlaps.Count >= 4;
        int reqStableSec = stormDetected ? Math.Min(180, Math.Max(baseStableSec * 2, 45)) : baseStableSec;

        double elapsedStable = (now - _pendingGridStableSince.Value).TotalSeconds;
        bool timeMet = elapsedStable >= reqStableSec;

        int delta = Math.Clamp(Settings.AntiSpamChargeDeltaPercent, 0, 15);
        int targetCharge = Math.Min(100, _gridReturnBaseCharge.Value + delta);

        // Edge-case guards so anti-spam NEVER gets stuck:
        // 1) delta == 0 (timer-only mode)
        // 2) Already at >= 99% / 100% (cannot charge further!)
        // 3) Station stays in Bypass (not charging — e.g. user set 80% charge limit in EcoFlow app) for reqStableSec
        bool bypassGuardMet = _continuousBypassSince.HasValue
            && (now - _continuousBypassSince.Value).TotalSeconds >= Math.Max(10, reqStableSec);
        bool chargeMet = delta == 0
            || snap.ChargePercent >= targetCharge
            || snap.ChargePercent >= 99
            || bypassGuardMet;

        if (timeMet && chargeMet)
        {
            _pendingGridStableSince = null;
            _continuousBypassSince = null;
            _gridReturnBaseCharge = null;
            _effectiveOnGrid = true;
            IsAntiSpamHolding = false;
            AntiSpamStatusText = "";
            OnGridRestored(snap);
        }
        else
        {
            IsAntiSpamHolding = true;
            int remSec = Math.Max(0, (int)Math.Ceiling(reqStableSec - elapsedStable));
            if (!chargeMet && remSec > 0)
                AntiSpamStatusText = Loc.F("AntiSpamHoldBoth", remSec, targetCharge);
            else if (!chargeMet)
                AntiSpamStatusText = Loc.F("AntiSpamHoldCharge", targetCharge);
            else
                AntiSpamStatusText = Loc.F("AntiSpamHoldTime", remSec);
        }
    }

    private void OnGridLost(TelemetrySnapshot snap)
    {
        _activeOutage = new OutageRecord
        {
            StartTime = DateTime.Now,
            StartPercent = snap.ChargePercent,
            EndPercent = snap.ChargePercent,
            PeakOutputWatts = snap.TotalOutputWatts,
            MinGridVoltageBefore = _lastKnownGridVoltage,
            Notes = snap.IsSimulated
                ? Loc.T("SimStatus")
                : (IsVoltageProtectionActive ? $"{Loc.T("VoltProtection")} ({VoltageProtectionTriggerV:F0} V)" : "")
        };
        Outages.Insert(0, _activeOutage);
        SettingsStore.SaveOutages(Outages);
        OutagesChanged?.Invoke();

        var targetProf = EvaluateAutoProfile(snap, allowRelaxHysteresis: false);
        if (targetProf != ActiveProfile || IsManualOverride)
            ApplyPowerProfile(targetProf, isManual: false);

        if (Settings.AlertOnPowerLost)
        {
            string title = IsVoltageProtectionActive
                ? $"{Loc.T("VoltProtection")} ({VoltageProtectionTriggerV:F0} V)"
                : Loc.T("NotifPowerLostTitle");
            ShowAlert(
                title,
                $"{snap.ChargePercent}% • {Loc.T("WidgetOut")}: {snap.TotalOutputWatts:F0} W • {snap.FormattedRemainingTime}",
                $"{snap.ChargePercent}%",
                IsVoltageProtectionActive ? "🛡" : "⚡",
                Settings.PowerLostSeverity,
                IsVoltageProtectionActive ? Color.FromRgb(239, 68, 68) : Color.FromRgb(245, 158, 11),
                true);
        }
    }

    private void OnGridRestored(TelemetrySnapshot snap)
    {
        _triggeredRuleIds.Clear();
        _criticalTriggeredThisDischarge = false;

        if (_activeOutage != null)
        {
            _activeOutage.EndTime = DateTime.Now;
            _activeOutage.EndPercent = snap.ChargePercent;
            _activeOutage = null;
            SettingsStore.SaveOutages(Outages);
            OutagesChanged?.Invoke();
        }

        if (ActiveProfile != PowerProfileId.Normal || IsManualOverride)
            ApplyPowerProfile(PowerProfileId.Normal, isManual: false);

        if (Settings.AlertOnPowerRestored)
        {
            ShowAlert(
                Loc.T("NotifPowerRestoredTitle"),
                $"{Loc.T("WidgetGrid")}: {snap.GridVoltage:F1} V • {snap.ChargePercent}%",
                $"{snap.ChargePercent}%",
                "🔌",
                Settings.PowerRestoredSeverity,
                Color.FromRgb(34, 197, 94),
                Settings.PowerRestoredSeverity != AlertSeverity.Minimal);
        }
    }

    public static string GetProfileName(PowerProfileId id) => id switch
    {
        PowerProfileId.Normal => Loc.T("ProfNormal"),
        PowerProfileId.LowEco => Loc.T("ProfLowEco"),
        PowerProfileId.MediumEco => Loc.T("ProfMediumEco"),
        PowerProfileId.MaxEco => Loc.T("ProfMaxEco"),
        _ => id.ToString()
    };

    public static string GetProfileShortName(PowerProfileId id) => id switch
    {
        PowerProfileId.Normal => Loc.T("ProfShortNormal"),
        PowerProfileId.LowEco => Loc.T("ProfShortLowEco"),
        PowerProfileId.MediumEco => Loc.T("ProfShortMediumEco"),
        PowerProfileId.MaxEco => Loc.T("ProfShortMaxEco"),
        _ => id.ToString()
    };

    public PowerProfileId EvaluateAutoProfile(TelemetrySnapshot snap, bool allowRelaxHysteresis = false)
    {
        if (!snap.IsConnected || snap.FlowState != PowerFlowState.Discharging)
            return PowerProfileId.Normal;

        if (Settings.UseDynamicProfileRules && Settings.DynamicProfileRules != null)
        {
            var enabledRules = Settings.DynamicProfileRules
                .Where(r => r.Enabled)
                .OrderBy(r => r.ThresholdPercent)
                .ToList();

            if (enabledRules.Count > 0)
            {
                // Find the strictest matching rule (smallest threshold >= ChargePercent)
                DynamicProfileRule? matched = null;
                foreach (var rule in enabledRules)
                {
                    if (snap.ChargePercent <= rule.ThresholdPercent)
                    {
                        matched = rule;
                        break;
                    }
                }

                // If above all enabled thresholds (e.g. 95% when top rule is <= 90%), target is Normal!
                PowerProfileId rawTarget = matched != null ? matched.TargetProfile : PowerProfileId.Normal;

                // Directional hysteresis when relaxing eco while still on battery (prevents 90% <-> 91% chatter!)
                if (allowRelaxHysteresis && Settings.AntiSpamEnabled && (int)rawTarget < (int)ActiveProfile)
                {
                    int hyst = Math.Max(1, Settings.AntiSpamChargeDeltaPercent);
                    // Find the rule threshold that owns ActiveProfile
                    var activeRule = enabledRules.LastOrDefault(r => r.TargetProfile == ActiveProfile);
                    if (activeRule != null)
                    {
                        int exitThreshold = Math.Min(100, activeRule.ThresholdPercent + hyst);
                        if (snap.ChargePercent < exitThreshold)
                            return ActiveProfile;
                    }
                }

                return rawTarget;
            }
        }

        return Settings.DefaultBatteryProfile;
    }

    public void ToggleEnergySaverManual()
    {
        var next = ActiveProfile == PowerProfileId.Normal
            ? (Settings.DefaultBatteryProfile == PowerProfileId.Normal ? PowerProfileId.LowEco : Settings.DefaultBatteryProfile)
            : PowerProfileId.Normal;
        ApplyPowerProfile(next, isManual: true);
    }

    public void SetProfileManual(PowerProfileId id)
    {
        ApplyPowerProfile(id, isManual: true);
    }

    public void ResetToAutoEnergySaver(TelemetrySnapshot snap)
    {
        IsAntiSpamHolding = false;
        AntiSpamStatusText = "";
        _pendingGridStableSince = null;
        _pendingBatterySince = null;
        _effectiveOnGrid = snap.FlowState != PowerFlowState.Discharging;
        ApplyPowerProfile(EvaluateAutoProfile(snap, allowRelaxHysteresis: false), isManual: false);
    }

    private void ApplyPowerProfile(PowerProfileId id, bool isManual)
    {
        ActiveProfile = id;
        IsManualOverride = isManual;
        if (isManual)
        {
            IsAntiSpamHolding = false;
            AntiSpamStatusText = "";
        }

        var profile = Settings.GetProfile(id);
        SystemPowerTweaksService.ApplyProfileAsync(Settings, profile);
        EnergySaverStateChanged?.Invoke();
    }

    private void TriggerCriticalCountdown(TelemetrySnapshot snap)
    {
        SoundAlertService.PlayForSeverity(AlertSeverity.Hardcore);

        Application.Current.Dispatcher.Invoke(() =>
        {
            var dlg = new CriticalCountdownWindow(Settings.CriticalAction, Settings.CriticalCountdownSeconds, snap.ChargePercent);
            _activeCountdown = dlg;
            dlg.Closed += (_, _) =>
            {
                bool confirmed = dlg.ActionConfirmed;
                bool snoozed = dlg.Snoozed;
                _activeCountdown = null;

                if (snoozed)
                {
                    _criticalSnoozeUntil = DateTime.Now.AddMinutes(10);
                    _criticalTriggeredThisDischarge = false;
                }
                else if (confirmed)
                {
                    if (snap.IsSimulated)
                    {
                        ShowAlert(
                            "Симуляція: критична дія спрацювала",
                            $"У реальному режимі ПК виконав би: {Settings.CriticalAction}",
                            "SIM",
                            "🛡",
                            AlertSeverity.Standard,
                            Color.FromRgb(59, 130, 246),
                            true);
                    }
                    else
                    {
                        PowerControlService.ExecuteCriticalAction(Settings.CriticalAction);
                    }
                }
            };
            dlg.Show();
        });
    }

    public static void ShowAlert(string title, string subtitle, string badge, string icon, AlertSeverity severity, Color accent, bool playSound)
    {
        if (playSound)
            SoundAlertService.PlayForSeverity(severity);

        Application.Current.Dispatcher.Invoke(() =>
        {
            var win = new OsdNotificationWindow(title, subtitle, badge, icon, severity, accent);
            win.ShowNoActivate();
        });
    }
}
