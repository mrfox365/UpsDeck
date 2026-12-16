using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using UpsDeck.Models;
using UpsDeck.UI;

namespace UpsDeck.Services;

/// <summary>
/// Evaluates live telemetry against all user alert rules, voltage bounds,
/// laptop-mode power plan / Twinkle Tray transitions, outage logging, and critical actions.
/// </summary>
public sealed class AlertEngine
{
    public AppSettings Settings { get; set; }
    public List<OutageRecord> Outages { get; }

    private bool _hasBaseline;
    private bool _wasOnGrid = true;
    private readonly HashSet<string> _triggeredRuleIds = new();
    private bool _fullChargeTriggered;
    private DateTime _lastVoltageAlertTime = DateTime.MinValue;
    private DateTime _criticalSnoozeUntil = DateTime.MinValue;
    private bool _criticalTriggeredThisDischarge;
    private CriticalCountdownWindow? _activeCountdown;
    private OutageRecord? _activeOutage;
    private double _lastKnownGridVoltage = 220;

    public PowerProfileId ActiveProfile { get; private set; } = PowerProfileId.Normal;
    public bool IsEnergySaverActive => ActiveProfile != PowerProfileId.Normal;
    public bool IsManualOverride { get; private set; }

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
    }

    public void Process(TelemetrySnapshot snap)
    {
        if (!snap.IsConnected) return;

        bool onGrid = snap.FlowState != PowerFlowState.Discharging;
        if (onGrid && snap.GridVoltage > 50)
            _lastKnownGridVoltage = snap.GridVoltage;

        if (!_hasBaseline)
        {
            _hasBaseline = true;
            _wasOnGrid = onGrid;

            if (!onGrid)
            {
                // PC booted while grid power was ALREADY out!
                // Immediately engage Energy Saver (Power Plan + Monitor Brightness) and log outage.
                foreach (var r in Settings.BatteryDropRules)
                    if (snap.ChargePercent <= r.ThresholdPercent)
                        _triggeredRuleIds.Add(r.Id);

                _activeOutage = new OutageRecord
                {
                    StartTime = DateTime.Now,
                    StartPercent = snap.ChargePercent,
                    EndPercent = snap.ChargePercent,
                    PeakOutputWatts = snap.TotalOutputWatts,
                    MinGridVoltageBefore = 0,
                    Notes = snap.IsSimulated ? Loc.T("SimStatus") : Loc.T("OutageStartedOnBattery")
                };
                Outages.Insert(0, _activeOutage);
                SettingsStore.SaveOutages(Outages);
                OutagesChanged?.Invoke();

                var targetProf = EvaluateAutoProfile(snap);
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
                // PC booted on AC grid — if it was previously left in Battery Power Plan (e.g. after hibernate), restore Normal profile!
                ActiveProfile = PowerProfileId.Normal;
                IsManualOverride = false;
                if (Settings.AutoSwitchPowerPlan && !string.IsNullOrWhiteSpace(Settings.AcPowerPlanGuid) && !string.IsNullOrWhiteSpace(Settings.BatteryPowerPlanGuid))
                {
                    var plans = PowerControlService.GetPowerPlans();
                    var active = plans.Find(p => p.IsActive);
                    if (active != null && active.Guid.Equals(Settings.BatteryPowerPlanGuid, StringComparison.OrdinalIgnoreCase))
                    {
                        ApplyPowerProfile(PowerProfileId.Normal, isManual: false);
                    }
                }
                EnergySaverStateChanged?.Invoke();
            }
            return;
        }

        // 1. Grid <-> Battery transition
        if (_wasOnGrid && !onGrid)
        {
            OnGridLost(snap);
        }
        else if (!_wasOnGrid && onGrid)
        {
            OnGridRestored(snap);
        }
        _wasOnGrid = onGrid;

        // Track active outage stats & evaluate dynamic % power profile rules while discharging
        if (!onGrid)
        {
            if (_activeOutage != null)
            {
                _activeOutage.EndPercent = snap.ChargePercent;
                if (snap.TotalOutputWatts > _activeOutage.PeakOutputWatts)
                    _activeOutage.PeakOutputWatts = snap.TotalOutputWatts;
            }

            if (!IsManualOverride && Settings.UseDynamicProfileRules)
            {
                var desired = EvaluateAutoProfile(snap);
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

            if (snap.ChargePercent >= rule.ThresholdPercent + hyst)
            {
                _triggeredRuleIds.Remove(rule.Id);
            }
            else if (!onGrid && snap.ChargePercent <= rule.ThresholdPercent && !_triggeredRuleIds.Contains(rule.Id))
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
            else if (onGrid && snap.ChargePercent >= Settings.FullChargeNotifyPercent && !_fullChargeTriggered)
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

        // 4. Unstable Wall Voltage Alert (while on grid!)
        if (Settings.AlertOnUnstableVoltage && onGrid && snap.GridVoltage > 50)
        {
            bool low = snap.GridVoltage < Settings.VoltageMinThreshold;
            bool high = snap.GridVoltage > Settings.VoltageMaxThreshold;
            if ((low || high) && (DateTime.Now - _lastVoltageAlertTime).TotalSeconds >= 45)
            {
                _lastVoltageAlertTime = DateTime.Now;
                string kind = low ? Loc.T("NotifLowVoltTitle") : Loc.T("NotifHighVoltTitle");
                ShowAlert(
                    kind,
                    $"{snap.GridVoltage:F1} V ({snap.GridFrequencyHz} Hz) • {Settings.VoltageMinThreshold}–{Settings.VoltageMaxThreshold} V",
                    $"{snap.GridVoltage:F0} V",
                    "⚡",
                    Settings.VoltageAlertSeverity,
                    Color.FromRgb(249, 115, 22),
                    true);
            }
        }

        // 5. Critical Battery Action (Laptop auto-hibernate/sleep/shutdown)
        if (Settings.CriticalActionEnabled && Settings.CriticalAction != CriticalActionType.None)
        {
            if (onGrid)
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
                     && DateTime.Now >= _criticalSnoozeUntil
                     && _activeCountdown == null)
            {
                _criticalTriggeredThisDischarge = true;
                TriggerCriticalCountdown(snap);
            }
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
            Notes = snap.IsSimulated ? "Симуляція" : ""
        };
        Outages.Insert(0, _activeOutage);
        SettingsStore.SaveOutages(Outages);
        OutagesChanged?.Invoke();

        var targetProf = EvaluateAutoProfile(snap);
        ApplyPowerProfile(targetProf, isManual: false);

        if (Settings.AlertOnPowerLost)
        {
            ShowAlert(
                Loc.T("NotifPowerLostTitle"),
                $"{snap.ChargePercent}% • {Loc.T("WidgetOut")}: {snap.TotalOutputWatts:F0} W • {snap.FormattedRemainingTime}",
                $"{snap.ChargePercent}%",
                "⚡",
                Settings.PowerLostSeverity,
                Color.FromRgb(245, 158, 11),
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

    public PowerProfileId EvaluateAutoProfile(TelemetrySnapshot snap)
    {
        if (!snap.IsConnected || snap.FlowState != PowerFlowState.Discharging)
            return PowerProfileId.Normal;

        if (Settings.UseDynamicProfileRules && Settings.DynamicProfileRules != null)
        {
            DynamicProfileRule? best = null;
            foreach (var rule in Settings.DynamicProfileRules)
            {
                if (!rule.Enabled) continue;
                if (snap.ChargePercent <= rule.ThresholdPercent)
                {
                    if (best == null || rule.ThresholdPercent < best.ThresholdPercent)
                        best = rule;
                }
            }
            if (best != null) return best.TargetProfile;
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
        ApplyPowerProfile(EvaluateAutoProfile(snap), isManual: false);
    }

    private void ApplyPowerProfile(PowerProfileId id, bool isManual)
    {
        ActiveProfile = id;
        IsManualOverride = isManual;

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
