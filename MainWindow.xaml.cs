using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using UpsDeck.Models;
using UpsDeck.Services;
using UpsDeck.UI;

namespace UpsDeck;

public partial class MainWindow : Window
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_CAPTION_COLOR = 35;
    private const int DWMWA_TEXT_COLOR = 36;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private readonly AppSettings _settings;
    private readonly TelemetryService _telemetry;
    private readonly AlertEngine _alertEngine;
    private readonly TrayIconService _tray;
    private readonly Action _applySettings;
    private readonly Action _exitApp;

    private bool _suppressUiEvents = true;
    private List<PowerPlanInfo> _powerPlans = new();
    private List<int> _supportedRefreshRates = new();
    private PowerProfileId _selectedEditProfile = PowerProfileId.LowEco;

    private static readonly (string Code, string LabelKey)[] LanguageItems =
    {
        ("auto", "LangAuto"),
        ("en", "English"),
        ("uk", "Українська"),
        ("ru", "Русский")
    };

    private static (AlertSeverity Value, string Label)[] GetSeverityItems() => new[]
    {
        (AlertSeverity.Minimal, $"1. {Loc.T("SevMinimal")}"),
        (AlertSeverity.Standard, $"2. {Loc.T("SevStandard")}"),
        (AlertSeverity.GamerOsd, $"3. {Loc.T("SevOverlay")}"),
        (AlertSeverity.Hardcore, $"4. {Loc.T("SevCritical")}")
    };

    private static (CriticalActionType Value, string Label)[] GetCriticalActionItems() => new[]
    {
        (CriticalActionType.Hibernate, Loc.T("ActHibernate")),
        (CriticalActionType.Sleep, Loc.T("ActSleep")),
        (CriticalActionType.Shutdown, Loc.T("ActShutdown")),
        (CriticalActionType.None, Loc.T("ActNone"))
    };

    private static (WidgetMode Value, string Label)[] GetWidgetModeItems() => new[]
    {
        (WidgetMode.Compact, Loc.T("WidgetCompact")),
        (WidgetMode.Extended, Loc.T("WidgetExtended"))
    };

    private static (bool TopMost, string Label)[] GetWidgetLayerItems() => new[]
    {
        (false, Loc.T("LayerDesktop")),
        (true, Loc.T("LayerTopMost"))
    };

    private static (MonitorBrightnessProvider Value, string Label)[] GetBrightnessProviderItems() => new[]
    {
        (MonitorBrightnessProvider.BuiltInDdcCi, Loc.T("BrightBuiltIn")),
        (MonitorBrightnessProvider.TwinkleTray, Loc.T("BrightTwinkle"))
    };

    private static (StartupPriorityMode Value, string Label)[] GetStartupModeItems() => new[]
    {
        (StartupPriorityMode.Disabled, Loc.T("StartupDisabled")),
        (StartupPriorityMode.Normal, Loc.T("StartupNormal")),
        (StartupPriorityMode.HighPriority, Loc.T("StartupHigh"))
    };

    private static (PowerProfileId Value, string Label)[] GetProfileItems() => new[]
    {
        (PowerProfileId.Normal, Loc.T("ProfNormal")),
        (PowerProfileId.LowEco, Loc.T("ProfLowEco")),
        (PowerProfileId.MediumEco, Loc.T("ProfMediumEco")),
        (PowerProfileId.MaxEco, Loc.T("ProfMaxEco"))
    };

    private static (CpuBoostOption Value, string Label)[] GetCpuBoostItems() => new[]
    {
        (CpuBoostOption.NoChange, Loc.T("CpuBoostNoChange")),
        (CpuBoostOption.Aggressive, Loc.T("CpuBoostAggressive")),
        (CpuBoostOption.Efficient, Loc.T("CpuBoostEfficient")),
        (CpuBoostOption.Disabled, Loc.T("CpuBoostDisabled"))
    };

    private static (WallpaperEngineAction Value, string Label)[] GetWallpaperActionItems() => new[]
    {
        (WallpaperEngineAction.NoChange, Loc.T("WpNoChange")),
        (WallpaperEngineAction.Play, Loc.T("WpPlay")),
        (WallpaperEngineAction.Pause, Loc.T("WpPause")),
        (WallpaperEngineAction.Stop, Loc.T("WpStop"))
    };

    private static (TelemetrySourceMode Value, string Label)[] GetSourceModeItems() => new[]
    {
        (TelemetrySourceMode.AutoUsb, Loc.T("SrcAutoUsb")),
        (TelemetrySourceMode.EcoFlowUsb, Loc.T("SrcEcoFlowUsb")),
        (TelemetrySourceMode.WindowsHidUps, Loc.T("SrcWinHidUps")),
        (TelemetrySourceMode.LanBridgeClient, Loc.T("SrcLanClient")),
        (TelemetrySourceMode.NutClient, Loc.T("SrcNut")),
        (TelemetrySourceMode.EcoFlowCloudApi, Loc.T("SrcCloud"))
    };

    private static (string HostUrl, string Label)[] GetCloudRegionItems() => new[]
    {
        ("https://api-e.ecoflow.com", Loc.T("CloudRegionEu")),
        ("https://api-a.ecoflow.com", Loc.T("CloudRegionUs"))
    };

    public MainWindow(
        AppSettings settings,
        TelemetryService telemetry,
        AlertEngine alertEngine,
        TrayIconService tray,
        Action applySettings,
        Action exitApp)
    {
        InitializeComponent();
        _settings = settings;
        _telemetry = telemetry;
        _alertEngine = alertEngine;
        _tray = tray;
        _applySettings = applySettings;
        _exitApp = exitApp;

        ChartOutputWatts.Configure(Loc.T("ChartOutputTitle"), "W", Color.FromRgb(245, 158, 11), minSpan: 60.0, floorAtZero: true);
        ChartGridVoltage.Configure(Loc.T("ChartVoltageTitle"), "V", Color.FromRgb(34, 197, 94), minSpan: 24.0, floorAtZero: false);

        _supportedRefreshRates = SystemPowerTweaksService.GetSupportedRefreshRates();
        ApplyLocalization();
        ReloadPowerPlans();
        SyncUiFromSettings();

        _alertEngine.OutagesChanged += () => Dispatcher.Invoke(RefreshOutagesGrid);
        RefreshOutagesGrid();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            int dark = 1;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
            // COLORREF is 0x00BBGGRR -> #0B0F19 = R:0x0B, G:0x0F, B:0x19 -> 0x00190F0B
            int captionColor = 0x00190F0B;
            DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref captionColor, sizeof(int));
            int textColor = 0x00F8FAFC;
            DwmSetWindowAttribute(hwnd, DWMWA_TEXT_COLOR, ref textColor, sizeof(int));
        }
        catch { }
    }

    public void ApplyLocalization()
    {
        _suppressUiEvents = true;

        AppSubtitleText.Text = Loc.T("AppSubtitle");
        NavDashboard.Content = Loc.T("NavDashboard");
        NavAlerts.Content = Loc.T("NavAlerts");
        NavPower.Content = Loc.T("NavPower");
        NavWidget.Content = Loc.T("NavWidget");
        NavSystem.Content = Loc.T("NavSystem");
        BtnExitApp.Content = Loc.T("ExitApp");

        // Dashboard
        DashTitleText.Text = Loc.T("DashTitle");
        SimActiveBadgeText.Text = Loc.T("SimBadge");
        BtnRefreshNow.Content = Loc.T("RefreshBtn");
        LblGridVoltageHeader.Text = Loc.T("GridVoltageHeader");
        LblSafeRange.Text = Loc.T("SafeRange");
        LblInputHeader.Text = Loc.T("InputPowerHeader");
        LblOutputHeader.Text = Loc.T("OutputPowerHeader");
        LblTempsHeader.Text = Loc.T("TempsHeader");
        DashTempsSub.Text = Loc.T("TempsSub");
        LblRuntimeHeader.Text = Loc.T("RuntimeHeader");
        LblPortBreakdown.Text = Loc.T("PortBreakdownHeader");
        ChartOutputWatts.SetTitle(Loc.T("ChartOutputTitle"));
        ChartGridVoltage.SetTitle(Loc.T("ChartVoltageTitle"));

        // Alerts Page
        LblAlertsTitle.Text = Loc.T("AlertsTitle");
        LblAlertsDesc.Text = Loc.T("AlertsDesc");
        LblAlertsTestHeader.Text = Loc.T("AlertsTestHeader");
        BtnTestMinimal.Content = $"1. {Loc.T("SevMinimal")}";
        BtnTestStandard.Content = $"2. {Loc.T("SevStandard")}";
        BtnTestOverlay.Content = $"3. {Loc.T("SevOverlay")}";
        BtnTestCritical.Content = $"4. {Loc.T("SevCritical")}";
        LblRulesHeader.Text = Loc.T("RulesHeader");
        LblRulesSub.Text = Loc.T("RulesSub");
        BtnAddRule.Content = Loc.T("AddThresholdBtn");
        LblHysteresis.Text = Loc.T("HysteresisLabel");
        LblGridEventsHeader.Text = Loc.T("GridEventsHeader");
        ChkAlertPowerLost.Content = Loc.T("ChkPowerLost");
        ChkAlertPowerRestored.Content = Loc.T("ChkPowerRestored");
        ChkAlertFullCharge.Content = Loc.T("ChkFullCharge");
        ChkAlertVoltage.Content = Loc.T("ChkUnstableVoltage");
        LblVoltMin.Text = Loc.T("VoltMinLabel");
        LblVoltMax.Text = Loc.T("VoltMaxLabel");

        // Power & Display Page
        LblPowerTitle.Text = Loc.T("PowerTitle");
        LblPowerDesc.Text = Loc.T("PowerDesc");
        LblProfilesHeader.Text = Loc.T("ProfilesHeader");
        LblProfilesSub.Text = Loc.T("ProfilesSub");
        BtnReloadPlans.Content = Loc.T("ReloadPlansBtn");
        ChkAutoPowerPlan.Content = Loc.T("ChkAutoPlan");
        LblEditProfile.Text = Loc.T("EditProfileLabel");
        BtnApplyProfileNow.Content = Loc.T("ApplyProfileNowBtn");
        LblProfilePlan.Text = Loc.T("ProfilePlanLabel");
        ChkProfWinEnergySaver.Content = Loc.T("ChkWinEnergySaver");
        ChkProfDisableTransp.Content = Loc.T("ChkDisableTransp");
        LblProfCpuBoost.Text = Loc.T("CpuBoostLabel");
        LblProfMaxCpu.Text = Loc.T("MaxCpuLabel");
        LblProfRefreshRate.Text = Loc.T("RefreshRateLabel");
        LblProfBright.Text = Loc.T("ProfileBrightLabel");
        LblProfWallpaper.Text = Loc.T("WallpaperActionLabel");

        LblDynRulesHeader.Text = Loc.T("DynRulesHeader");
        LblDynRulesSub.Text = Loc.T("DynRulesSub");
        BtnAddDynRule.Content = Loc.T("AddDynRuleBtn");
        ChkUseDynRules.Content = Loc.T("ChkUseDynRules");

        LblAntiSpamHeader.Text = Loc.T("AntiSpamHeader");
        LblAntiSpamSub.Text = Loc.T("AntiSpamSub");
        ChkAntiSpamEnabled.Content = Loc.T("ChkAntiSpam");
        LblAntiSpamEntry.Text = Loc.T("AntiSpamEntryLabel");
        LblAntiSpamStable.Text = Loc.T("AntiSpamStableLabel");
        LblAntiSpamCharge.Text = Loc.T("AntiSpamChargeLabel");
        LblAntiSpamChargeHint.Text = Loc.T("AntiSpamChargeHint");

        LblWallpaperHeader.Text = Loc.T("WallpaperHeader");
        ChkWallpaperEnabled.Content = Loc.T("ChkWallpaperEnable");
        LblWallpaperPath.Text = Loc.T("WallpaperPathLabel");
        BtnFindWallpaper.Content = Loc.T("FindBtn");
        BtnBrowseWallpaper.Content = Loc.T("BrowseBtn");

        LblCriticalHeader.Text = Loc.T("CriticalHeader");
        ChkCriticalEnabled.Content = Loc.T("ChkCritical");
        LblCritLevel.Text = Loc.T("CritLevelLabel");
        LblCritAction.Text = Loc.T("CritActionLabel");
        BtnTestCountdown.Content = Loc.T("TestCountdownBtn");
        LblCritTimer.Text = Loc.T("CritTimerLabel");
        LblDisplayHeader.Text = Loc.T("DisplayHeader");
        LblDisplaySafeNote.Text = Loc.T("DisplaySafeNote");
        ChkTwinkleEnabled.Content = Loc.T("ChkBrightness");
        LblBrightMethod.Text = Loc.T("BrightMethodLabel");
        LblTwinklePath.Text = Loc.T("TwinklePathLabel");
        LblBrightFade.Text = Loc.T("BrightFadeLabel");
        BtnFindTwinkle.Content = Loc.T("FindBtn");
        BtnBrowseTwinkle.Content = Loc.T("BrowseBtn");
        BtnTestBrightAc.Content = $"{Loc.T("TestBtn")} (80%)";
        BtnTestBrightBatt.Content = $"{Loc.T("TestBtn")} (35%)";

        // Indicator & Widget Page
        LblWidgetPageTitle.Text = Loc.T("WidgetPageTitle");
        LblWidgetPageDesc.Text = Loc.T("WidgetPageDesc");
        LblIndicatorHeader.Text = Loc.T("IndicatorHeader");
        LblGreenFrom.Text = Loc.T("GreenFrom");
        LblYellowFrom.Text = Loc.T("YellowFrom");
        ChkTaskbarBarEnabled.Content = Loc.T("ChkTaskbarBar");
        ChkTaskbarBarPercent.Content = Loc.T("ChkTaskbarPct");
        ChkHideDupTray.Content = Loc.T("ChkHideDupTray");
        LblOffset.Text = Loc.T("OffsetLabel");
        ChkTrayPercent.Content = Loc.T("ChkTrayPct");
        ChkTrayBadge.Content = Loc.T("ChkTrayBadge");
        LblPreviewHeader.Text = Loc.T("PreviewHeader");
        LblPreviewLive.Text = Loc.T("PreviewLive");
        LblWidgetHeader.Text = Loc.T("WidgetHeader");
        ChkWidgetEnabled.Content = Loc.T("ChkWidgetEnabled");
        LblWidgetMode.Text = Loc.T("WidgetModeLabel");
        LblWidgetLayer.Text = Loc.T("WidgetLayerLabel");
        ChkWidgetLock.Content = Loc.T("ChkWidgetLock");
        LblWidgetOpacity.Text = Loc.T("WidgetOpacityLabel");
        BtnResetWidgetPos.Content = Loc.T("ResetWidgetBtn");

        // History & System Page
        LblSystemTitle.Text = Loc.T("SystemTitle");
        LblConnHeader.Text = Loc.T("ConnHeader");
        LblConnSource.Text = Loc.T("ConnSourceLabel");
        LblLanClientHost.Text = Loc.T("LanClientHostLabel");
        LblLanClientPort.Text = Loc.T("LanClientPortLabel");
        BtnDiscoverLan.Content = Loc.T("BtnDiscoverLan");
        ChkLanServer.Content = Loc.T("ChkLanServer");
        LblLanServerPort.Text = Loc.T("LanServerPortLabel");
        LblNutHost.Text = Loc.T("NutHostLabel");
        LblNutPort.Text = Loc.T("NutPortLabel");
        LblNutUps.Text = Loc.T("NutUpsLabel");
        LblNutAutoHint.Text = Loc.T("NutAutoHint");
        LblCloudRegion.Text = Loc.T("CloudRegionLabel");
        LblCloudAk.Text = Loc.T("CloudAkLabel");
        LblCloudSk.Text = Loc.T("CloudSkLabel");
        LblCloudSn.Text = Loc.T("CloudSnLabel");
        LblCloudDevHint.Text = Loc.T("CloudDevHint");
        LblDriverWarnTitle.Text = Loc.T("DriverWarnTitle");
        LblDriverWarnBody.Text = Loc.T("DriverWarnBody");
        BtnOpenZadig.Content = Loc.T("BtnOpenZadig");
        BtnCreateShortcut.Content = Loc.T("BtnCreateShortcut");

        LblSystemHeader.Text = Loc.T("SystemHeader");
        LblLanguage.Text = Loc.T("LanguageLabel");
        LblStartupMode.Text = Loc.T("StartupModeLabel");
        ChkStartMin.Content = Loc.T("ChkStartMin");
        ChkCloseToTray.Content = Loc.T("ChkCloseToTray");
        LblPoll.Text = Loc.T("PollLabel");
        LblCapWh.Text = Loc.T("CapWhLabel");
        LblSimHeader.Text = Loc.T("SimHeader");
        ChkSimEnabled.Content = Loc.T("ChkSim");
        ChkSimOnGrid.Content = Loc.T("SimOnGrid");
        ChkSimCharging.Content = Loc.T("SimCharging");
        ChkSimVoltProt.Content = Loc.T("SimVoltProt");
        LblSimCharge.Text = Loc.T("SimCharge");
        LblSimVolt.Text = Loc.T("SimVolt");
        LblSimWatts.Text = Loc.T("SimWatts");
        LblOutagesHeader.Text = Loc.T("OutagesHeader");
        BtnClearOutages.Content = Loc.T("ClearOutagesBtn");
        ColStart.Header = Loc.T("ColStart");
        ColDuration.Header = Loc.T("ColDuration");
        ColCharge.Header = Loc.T("ColCharge");
        ColPeak.Header = Loc.T("ColPeak");
        ColVoltBefore.Header = Loc.T("ColVoltBefore");
        ColNotes.Header = Loc.T("ColNotes");

        // ComboBoxes
        var sevLabels = GetSeverityItems().Select(x => x.Label).ToList();
        CmbPowerLostSeverity.ItemsSource = sevLabels;
        CmbPowerRestoredSeverity.ItemsSource = sevLabels;
        CmbVoltageSeverity.ItemsSource = sevLabels;
        CmbCriticalAction.ItemsSource = GetCriticalActionItems().Select(x => x.Label).ToList();
        CmbWidgetMode.ItemsSource = GetWidgetModeItems().Select(x => x.Label).ToList();
        CmbWidgetLayer.ItemsSource = GetWidgetLayerItems().Select(x => x.Label).ToList();
        CmbBrightnessProvider.ItemsSource = GetBrightnessProviderItems().Select(x => x.Label).ToList();
        CmbStartupMode.ItemsSource = GetStartupModeItems().Select(x => x.Label).ToList();
        CmbLanguage.ItemsSource = LanguageItems.Select(x => x.Code == "auto" ? Loc.T("LangAuto") : x.LabelKey).ToList();
        CmbSourceMode.ItemsSource = GetSourceModeItems().Select(x => x.Label).ToList();
        CmbCloudRegion.ItemsSource = GetCloudRegionItems().Select(x => x.Label).ToList();

        var profLabels = GetProfileItems().Select(x => x.Label).ToList();
        DashProfileCombo.ItemsSource = profLabels;
        CmbEditProfile.ItemsSource = profLabels;
        CmbProfCpuBoost.ItemsSource = GetCpuBoostItems().Select(x => x.Label).ToList();
        CmbProfWallpaper.ItemsSource = GetWallpaperActionItems().Select(x => x.Label).ToList();

        var hzLabels = new List<string> { Loc.T("RefreshRateKeep") };
        hzLabels.AddRange(_supportedRefreshRates.Select(hz => $"{hz} Hz"));
        CmbProfRefreshRate.ItemsSource = hzLabels;

        DashEcoResetBtn.ToolTip = Loc.T("MenuEnergySaverAuto");
        UpdateEnergySaverUi(_alertEngine.ActiveProfile, _alertEngine.IsManualOverride);

        _suppressUiEvents = false;
    }

    public void ShowAndActivate(int tabIndex)
    {
        SwitchTab(tabIndex);
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        UpdateTelemetry(_telemetry.Latest);
        Activate();
    }

    private void ReloadPowerPlans()
    {
        _suppressUiEvents = true;
        _powerPlans = PowerControlService.GetPowerPlans();
        CmbProfilePlan.ItemsSource = _powerPlans;
        LoadSelectedProfileIntoEditor();
        var active = _powerPlans.FirstOrDefault(p => p.IsActive);
        DashActivePlanText.Text = Loc.F("PcPlanPrefix", active?.Name ?? "—");
        _suppressUiEvents = false;
    }

    private void SelectPlanByGuid(ComboBox cmb, string guid)
    {
        var match = _powerPlans.FirstOrDefault(p => p.Guid.Equals(guid, StringComparison.OrdinalIgnoreCase));
        cmb.SelectedItem = match ?? _powerPlans.FirstOrDefault();
    }

    public void SyncUiFromSettings()
    {
        _suppressUiEvents = true;

        var sevItems = GetSeverityItems();
        var critItems = GetCriticalActionItems();
        var wModeItems = GetWidgetModeItems();
        var wLayerItems = GetWidgetLayerItems();
        var bProvItems = GetBrightnessProviderItems();

        // Alerts
        HysteresisSlider.Value = _settings.AlertHysteresisPercent;
        HysteresisLabel.Text = $"{_settings.AlertHysteresisPercent}%";
        ChkAlertPowerLost.IsChecked = _settings.AlertOnPowerLost;
        CmbPowerLostSeverity.SelectedIndex = Math.Max(0, Array.FindIndex(sevItems, x => x.Value == _settings.PowerLostSeverity));
        ChkAlertPowerRestored.IsChecked = _settings.AlertOnPowerRestored;
        CmbPowerRestoredSeverity.SelectedIndex = Math.Max(0, Array.FindIndex(sevItems, x => x.Value == _settings.PowerRestoredSeverity));
        ChkAlertFullCharge.IsChecked = _settings.AlertOnFullCharge;
        FullChargeSlider.Value = _settings.FullChargeNotifyPercent;
        FullChargeBox.Text = _settings.FullChargeNotifyPercent.ToString();

        ChkAlertVoltage.IsChecked = _settings.AlertOnUnstableVoltage;
        CmbVoltageSeverity.SelectedIndex = Math.Max(0, Array.FindIndex(sevItems, x => x.Value == _settings.VoltageAlertSeverity));
        VoltMinSlider.Value = _settings.VoltageMinThreshold;
        VoltMinBox.Text = _settings.VoltageMinThreshold.ToString();
        VoltMaxSlider.Value = _settings.VoltageMaxThreshold;
        VoltMaxBox.Text = _settings.VoltageMaxThreshold.ToString();
        DashVoltageBoundsText.Text = $"{_settings.VoltageMinThreshold} – {_settings.VoltageMaxThreshold} V";

        RebuildRulesUi();

        // Power & Display
        ChkAutoPowerPlan.IsChecked = _settings.AutoSwitchPowerPlan;
        CmbEditProfile.SelectedIndex = Math.Max(0, Array.FindIndex(GetProfileItems(), x => x.Value == _selectedEditProfile));
        LoadSelectedProfileIntoEditor();

        ChkUseDynRules.IsChecked = _settings.UseDynamicProfileRules;
        RebuildDynRulesUi();

        ChkAntiSpamEnabled.IsChecked = _settings.AntiSpamEnabled;
        AntiSpamControlsPanel.IsEnabled = _settings.AntiSpamEnabled;
        SldAntiSpamEntry.Value = Math.Clamp(_settings.AntiSpamGridLostDelaySeconds, 0, 15);
        TxtAntiSpamEntry.Text = _settings.AntiSpamGridLostDelaySeconds.ToString();
        SldAntiSpamStable.Value = Math.Clamp(_settings.AntiSpamGridStableSeconds, 5, 180);
        TxtAntiSpamStable.Text = _settings.AntiSpamGridStableSeconds.ToString();
        SldAntiSpamCharge.Value = Math.Clamp(_settings.AntiSpamChargeDeltaPercent, 0, 10);
        TxtAntiSpamCharge.Text = _settings.AntiSpamChargeDeltaPercent.ToString();

        ChkWallpaperEnabled.IsChecked = _settings.WallpaperEngineEnabled;
        WallpaperPathBox.Text = _settings.WallpaperEngineExePath;

        ChkCriticalEnabled.IsChecked = _settings.CriticalActionEnabled;
        CritPctSlider.Value = _settings.CriticalActionPercent;
        CritPctBox.Text = _settings.CriticalActionPercent.ToString();
        CmbCriticalAction.SelectedIndex = Math.Max(0, Array.FindIndex(critItems, x => x.Value == _settings.CriticalAction));
        CritSecSlider.Value = _settings.CriticalCountdownSeconds;
        CritSecBox.Text = _settings.CriticalCountdownSeconds.ToString();

        ChkTwinkleEnabled.IsChecked = _settings.TwinkleTrayEnabled;
        CmbBrightnessProvider.SelectedIndex = Math.Max(0, Array.FindIndex(bProvItems, x => x.Value == _settings.BrightnessProvider));
        TwinklePathRow.Visibility = _settings.BrightnessProvider == MonitorBrightnessProvider.TwinkleTray ? Visibility.Visible : Visibility.Collapsed;
        TwinklePathBox.Text = _settings.TwinkleTrayExePath;
        SldBrightFade.Value = Math.Clamp(_settings.BrightnessFadeDurationSeconds, 0.0, 10.0);
        TxtBrightFade.Text = FormatFadeSeconds(_settings.BrightnessFadeDurationSeconds);

        // Indicator & Widget
        TrayGreenSlider.Value = _settings.TrayGreenMinPercent;
        TrayGreenBox.Text = _settings.TrayGreenMinPercent.ToString();
        TrayYellowSlider.Value = _settings.TrayYellowMinPercent;
        TrayYellowBox.Text = _settings.TrayYellowMinPercent.ToString();
        TrayRedRangeText.Text = Loc.F("RedRange", Math.Max(0, _settings.TrayYellowMinPercent - 1));
        ChkTaskbarBarEnabled.IsChecked = _settings.TaskbarBarEnabled;
        ChkTaskbarBarPercent.IsChecked = _settings.TaskbarBarShowPercent;
        ChkHideDupTray.IsChecked = _settings.HideTrayIconWhenTaskbarBarActive;
        TaskbarOffsetSlider.Value = Math.Clamp(_settings.TaskbarBarOffsetX, -250, 150);
        TaskbarOffsetLabel.Text = $"{_settings.TaskbarBarOffsetX} px";
        ChkTrayPercent.IsChecked = _settings.TrayShowPercentText;
        ChkTrayBadge.IsChecked = _settings.TrayShowPowerBadge;

        ChkWidgetEnabled.IsChecked = _settings.WidgetEnabled;
        DashWidgetToggleBtn.Content = _settings.WidgetEnabled ? Loc.T("WidgetOn") : Loc.T("WidgetOff");
        CmbWidgetMode.SelectedIndex = Math.Max(0, Array.FindIndex(wModeItems, x => x.Value == _settings.WidgetMode));
        CmbWidgetLayer.SelectedIndex = Math.Max(0, Array.FindIndex(wLayerItems, x => x.TopMost == _settings.WidgetTopMost));
        ChkWidgetLock.IsChecked = _settings.WidgetLockPosition;
        WidgetOpacitySlider.Value = Math.Round(_settings.WidgetOpacity * 100);
        WidgetOpacityLabel.Text = $"{Math.Round(_settings.WidgetOpacity * 100)}%";

        // Connection & Data Sources
        var srcItems = GetSourceModeItems();
        CmbSourceMode.SelectedIndex = Math.Max(0, Array.FindIndex(srcItems, x => x.Value == _settings.SourceMode));
        TxtLanClientHost.Text = _settings.LanClientHost;
        TxtLanClientPort.Text = _settings.LanClientPort.ToString();
        ChkLanServer.IsChecked = _settings.LanServerEnabled;
        TxtLanServerPort.Text = _settings.LanServerPort.ToString();
        TxtNutHost.Text = _settings.NutHost;
        TxtNutPort.Text = _settings.NutPort.ToString();
        TxtNutUps.Text = _settings.NutUpsName;
        var cloudRegs = GetCloudRegionItems();
        CmbCloudRegion.SelectedIndex = Math.Max(0, Array.FindIndex(cloudRegs, x => x.HostUrl.Equals(_settings.EcoFlowCloudHost, StringComparison.OrdinalIgnoreCase)));
        TxtCloudAk.Text = _settings.EcoFlowAccessKey;
        TxtCloudSk.Text = _settings.EcoFlowSecretKey;
        TxtCloudSn.Text = _settings.EcoFlowDeviceSn;
        UpdateSourceSubPanelsVisibility();

        // System
        CmbLanguage.SelectedIndex = Math.Max(0, Array.FindIndex(LanguageItems, x => x.Code.Equals(_settings.Language, StringComparison.OrdinalIgnoreCase)));
        var detectedStartup = PowerControlService.DetectStartupMode();
        _settings.StartupMode = detectedStartup;
        var startupItems = GetStartupModeItems();
        CmbStartupMode.SelectedIndex = Math.Max(0, Array.FindIndex(startupItems, x => x.Value == detectedStartup));
        StartupStatusText.Text = detectedStartup switch
        {
            StartupPriorityMode.HighPriority => Loc.T("StartupStatusHigh"),
            StartupPriorityMode.Normal => Loc.T("StartupStatusNormal"),
            _ => Loc.T("StartupStatusDisabled")
        };
        ChkStartMin.IsChecked = _settings.StartMinimizedToTray;
        ChkCloseToTray.IsChecked = _settings.MinimizeToTrayOnClose;
        PollSlider.Value = Math.Clamp(_settings.PollIntervalSeconds, 0.5, 15.0);
        PollLabel.Text = FormatSeconds(_settings.PollIntervalSeconds);
        CapacityWhBox.Text = _settings.NominalCapacityWh.ToString();

        _suppressUiEvents = false;
        UpdateTrayPreview(_telemetry.Latest);
    }

    private void RebuildRulesUi()
    {
        RulesHostPanel.Children.Clear();
        var sevItems = GetSeverityItems();
        foreach (var rule in _settings.BatteryDropRules.OrderByDescending(r => r.ThresholdPercent))
        {
            var r = rule;
            var card = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)),
                Padding = new Thickness(12, 9, 12, 9),
                Margin = new Thickness(0, 0, 0, 8)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(145) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(185) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var chk = new CheckBox { IsChecked = r.Enabled, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            chk.Checked += (_, _) => { r.Enabled = true; _applySettings(); };
            chk.Unchecked += (_, _) => { r.Enabled = false; _applySettings(); };
            Grid.SetColumn(chk, 0);

            var slider = new Slider
            {
                Minimum = 5,
                Maximum = 95,
                Value = Math.Clamp(r.ThresholdPercent, 5, 95),
                IsSnapToTickEnabled = true,
                TickFrequency = 1,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            Grid.SetColumn(slider, 1);

            var numBox = new TextBox
            {
                Text = r.ThresholdPercent.ToString(),
                TextAlignment = TextAlignment.Center,
                Height = 32,
                Margin = new Thickness(0, 0, 10, 0)
            };
            Grid.SetColumn(numBox, 2);

            bool syncLocal = false;
            slider.ValueChanged += (_, _) =>
            {
                if (syncLocal) return;
                syncLocal = true;
                r.ThresholdPercent = (int)slider.Value;
                numBox.Text = r.ThresholdPercent.ToString();
                syncLocal = false;
                _applySettings();
            };
            numBox.LostFocus += (_, _) =>
            {
                if (int.TryParse(numBox.Text, out int v))
                {
                    v = Math.Clamp(v, 1, 99);
                    syncLocal = true;
                    r.ThresholdPercent = v;
                    slider.Value = Math.Clamp(v, 5, 95);
                    numBox.Text = v.ToString();
                    syncLocal = false;
                    _applySettings();
                }
                else
                {
                    numBox.Text = r.ThresholdPercent.ToString();
                }
            };

            var sevCombo = new ComboBox
            {
                ItemsSource = sevItems.Select(x => x.Label).ToList(),
                SelectedIndex = Math.Max(0, Array.FindIndex(sevItems, x => x.Value == r.Severity)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0)
            };
            sevCombo.SelectionChanged += (_, _) =>
            {
                if (sevCombo.SelectedIndex >= 0)
                {
                    r.Severity = sevItems[sevCombo.SelectedIndex].Value;
                    _applySettings();
                }
            };
            Grid.SetColumn(sevCombo, 3);

            var sndChk = new CheckBox
            {
                Content = "🔊",
                IsChecked = r.PlaySound,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0)
            };
            sndChk.Checked += (_, _) => { r.PlaySound = true; _applySettings(); };
            sndChk.Unchecked += (_, _) => { r.PlaySound = false; _applySettings(); };
            Grid.SetColumn(sndChk, 4);

            var titleBox = new TextBox
            {
                Text = r.CustomTitle,
                Height = 32,
                Margin = new Thickness(0, 0, 8, 0)
            };
            titleBox.LostFocus += (_, _) => { r.CustomTitle = titleBox.Text.Trim(); _applySettings(); };
            Grid.SetColumn(titleBox, 5);

            var delBtn = new Button
            {
                Content = "✕",
                Style = (Style)FindResource("GhostBtnStyle"),
                Padding = new Thickness(8, 4, 8, 4)
            };
            delBtn.Click += (_, _) =>
            {
                _settings.BatteryDropRules.Remove(r);
                _applySettings();
                RebuildRulesUi();
            };
            Grid.SetColumn(delBtn, 6);

            grid.Children.Add(chk);
            grid.Children.Add(slider);
            grid.Children.Add(numBox);
            grid.Children.Add(sevCombo);
            grid.Children.Add(sndChk);
            grid.Children.Add(titleBox);
            grid.Children.Add(delBtn);

            card.Child = grid;
            RulesHostPanel.Children.Add(card);
        }
    }

    public void UpdateTelemetry(TelemetrySnapshot snap)
    {
        DashGauge.Update(snap, _settings, compactFont: false);
        if (PageWidget.Visibility == Visibility.Visible)
            UpdateTrayPreview(snap);

        SimActiveBadge.Visibility = snap.IsSimulated ? Visibility.Visible : Visibility.Collapsed;
        AntiSpamBadge.Visibility = _alertEngine.IsAntiSpamHolding ? Visibility.Visible : Visibility.Collapsed;
        AntiSpamBadgeText.Text = _alertEngine.AntiSpamStatusText;
        DriverWarningBanner.Visibility = snap.EcoFlowDriverWarning ? Visibility.Visible : Visibility.Collapsed;
        SidebarStatusDot.Fill = snap.IsConnected
            ? (_alertEngine.IsVoltageProtectionActive
                ? new SolidColorBrush(Color.FromRgb(239, 68, 68))
                : (snap.FlowState == PowerFlowState.Discharging
                    ? new SolidColorBrush(Color.FromRgb(245, 158, 11))
                    : new SolidColorBrush(Color.FromRgb(34, 197, 94))))
            : new SolidColorBrush(Color.FromRgb(239, 68, 68));
        SidebarStatusTitle.Text = snap.IsConnected ? $"{snap.ChargePercent}% • {snap.FlowStateLabel}" : Loc.T("Offline");
        SidebarStatusSub.Text = snap.IsSimulated
            ? Loc.T("SimStatus")
            : snap.StatusMessage;

        string devName = string.IsNullOrWhiteSpace(snap.DeviceName) ? "UpsDeck" : snap.DeviceName;
        string snPart = string.IsNullOrWhiteSpace(snap.SerialNumber) ? "" : $" ({snap.SerialNumber})";
        DashSerialSubtitle.Text = $"{devName}{snPart} • {SidebarStatusSub.Text}";
        DashCapacityLabel.Text = snap.HasExtraBattery
            ? Loc.F("CapWithExtra", _settings.NominalCapacityWh)
            : Loc.F("CapBase", _settings.NominalCapacityWh);

        // AC Grid Voltage card (always shows live voltage >= 5V, plus explicit red Voltage Protection state!)
        bool voltProt = _alertEngine.IsVoltageProtectionActive;
        if (!snap.IsConnected)
        {
            DashVoltageValue.Text = "— V";
            DashFreqValue.Text = "— Hz";
            DashVoltageStatusText.Text = Loc.T("VoltOffline");
            DashVoltageStatusText.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            DashVoltageStatusPill.Background = new SolidColorBrush(Color.FromArgb(40, 148, 163, 184));
            DashVoltageCard.BorderBrush = (Brush)FindResource("BorderSubtleBrush");
        }
        else if (voltProt)
        {
            DashVoltageValue.Text = snap.GridVoltage >= 5.0 ? $"{snap.GridVoltage:F1} V" : "0.0 V";
            DashFreqValue.Text = snap.GridVoltage >= 5.0
                ? (snap.GridFrequencyHz > 0 ? $"{snap.GridFrequencyHz} Hz" : "AC")
                : (_alertEngine.VoltageProtectionTriggerV >= 5.0 ? $"🛡 ~{_alertEngine.VoltageProtectionTriggerV:F0} V" : "0 Hz");
            DashVoltageValue.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
            DashVoltageStatusText.Text = $"🛡 {Loc.T("VoltProtection")}";
            DashVoltageStatusText.Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113));
            DashVoltageStatusPill.Background = new SolidColorBrush(Color.FromArgb(65, 239, 68, 68));
            DashVoltageCard.BorderBrush = new SolidColorBrush(Color.FromRgb(239, 68, 68));
        }
        else if (snap.GridVoltage >= 5.0)
        {
            DashVoltageValue.Text = $"{snap.GridVoltage:F1} V";
            DashFreqValue.Text = snap.GridFrequencyHz > 0 ? $"{snap.GridFrequencyHz} Hz" : "AC";
            bool low = snap.GridVoltage < _settings.VoltageMinThreshold;
            bool high = snap.GridVoltage > _settings.VoltageMaxThreshold;
            if (low || high)
            {
                DashVoltageValue.Foreground = new SolidColorBrush(Color.FromRgb(249, 115, 22));
                DashVoltageStatusText.Text = low ? Loc.T("VoltLow") : Loc.T("VoltHigh");
                DashVoltageStatusText.Foreground = new SolidColorBrush(Color.FromRgb(249, 115, 22));
                DashVoltageStatusPill.Background = new SolidColorBrush(Color.FromArgb(50, 249, 115, 22));
                DashVoltageCard.BorderBrush = new SolidColorBrush(Color.FromRgb(249, 115, 22));
            }
            else
            {
                DashVoltageValue.Foreground = new SolidColorBrush(Color.FromRgb(34, 197, 94));
                DashVoltageStatusText.Text = Loc.T("VoltNormal");
                DashVoltageStatusText.Foreground = new SolidColorBrush(Color.FromRgb(34, 197, 94));
                DashVoltageStatusPill.Background = new SolidColorBrush(Color.FromArgb(40, 34, 197, 94));
                DashVoltageCard.BorderBrush = (Brush)FindResource("BorderSubtleBrush");
            }
        }
        else
        {
            DashVoltageValue.Text = "0.0 V";
            DashFreqValue.Text = "0 Hz";
            DashVoltageValue.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
            DashVoltageStatusText.Text = Loc.T("VoltNoGrid");
            DashVoltageStatusText.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
            DashVoltageStatusPill.Background = new SolidColorBrush(Color.FromArgb(50, 239, 68, 68));
            DashVoltageCard.BorderBrush = new SolidColorBrush(Color.FromArgb(160, 239, 68, 68));
        }

        // Power & Temps
        DashInputWatts.Text = $"{snap.TotalInputWatts:F1} W";
        DashInputSub.Text = Loc.F("InputSub", snap.AcInputWatts, snap.SolarDcInputWatts);
        DashOutputWatts.Text = $"{snap.TotalOutputWatts:F1} W";
        DashOutputSub.Text = Loc.F("OutputSub", snap.RatedOutputWatts > 0 ? snap.RatedOutputWatts : 600, snap.OutputFrequencyHz > 0 ? snap.OutputFrequencyHz : 50);

        DashTempsMain.Text = $"{snap.TempInverterC}° / {snap.TempBatteryC}° / {snap.TempExtra1C}°C";
        DashRuntimeMain.Text = snap.FormattedRemainingTime;
        DashFlowSummary.Text = Loc.F("StatePrefix", snap.FlowStateLabel);

        // Per-port breakdown
        DashAcOut.Text = $"{snap.AcOutputWatts:F1} W";
        DashUsbCOut.Text = $"{snap.UsbCOutputWatts:F1} W";
        DashUsbAOut.Text = $"{snap.UsbAOutputWatts:F1} W";
        DashDcOut.Text = $"{snap.DcOutputWatts:F1} W";

        // Update charts
        List<double> watts, volts;
        lock (_telemetry.History)
        {
            watts = _telemetry.History.Select(p => p.OutputWatts).ToList();
            volts = _telemetry.History.Select(p => p.GridVoltage).ToList();
        }
        ChartOutputWatts.SetValues(watts);
        ChartGridVoltage.SetValues(volts);

        string snDisplay = string.IsNullOrWhiteSpace(snap.SerialNumber) ? "—" : snap.SerialNumber;
        DiagInfoText.Text = $"{snap.ProviderName}: {SidebarStatusSub.Text} • SN: {snDisplay} • Flags: 0x{snap.RawFlags:X4} • {snap.Timestamp:HH:mm:ss}";
    }

    private void UpdateTrayPreview(TelemetrySnapshot snap)
    {
        try
        {
            using var bmp = TrayIconService.RenderTrayBitmap(snap, _settings, 64);
            using var ms = new MemoryStream();
            bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
            ms.Position = 0;
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.StreamSource = ms;
            img.EndInit();
            img.Freeze();
            TrayPreviewImage.Source = img;
        }
        catch { }
    }

    private void RefreshOutagesGrid()
    {
        OutagesGrid.ItemsSource = null;
        OutagesGrid.ItemsSource = _alertEngine.Outages;
    }

    // --- Navigation ---
    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton rb && int.TryParse(rb.Tag?.ToString(), out int idx))
            SwitchTab(idx);
    }

    private void SwitchTab(int idx)
    {
        if (PageDashboard == null) return;
        PageDashboard.Visibility = idx == 0 ? Visibility.Visible : Visibility.Collapsed;
        PageAlerts.Visibility = idx == 1 ? Visibility.Visible : Visibility.Collapsed;
        PagePower.Visibility = idx == 2 ? Visibility.Visible : Visibility.Collapsed;
        PageWidget.Visibility = idx == 3 ? Visibility.Visible : Visibility.Collapsed;
        PageSystem.Visibility = idx == 4 ? Visibility.Visible : Visibility.Collapsed;

        NavDashboard.IsChecked = idx == 0;
        NavAlerts.IsChecked = idx == 1;
        NavPower.IsChecked = idx == 2;
        NavWidget.IsChecked = idx == 3;
        NavSystem.IsChecked = idx == 4;
        if (idx == 3) UpdateTrayPreview(_telemetry.Latest);
    }

    // --- Dashboard Actions ---
    public void UpdateEnergySaverUi(PowerProfileId activeProfile, bool manual)
    {
        if (DashProfileCombo == null) return;
        bool prev = _suppressUiEvents;
        _suppressUiEvents = true;
        DashProfileCombo.SelectedIndex = Math.Max(0, Array.FindIndex(GetProfileItems(), x => x.Value == activeProfile));
        DashEcoResetBtn.Visibility = manual ? Visibility.Visible : Visibility.Collapsed;
        _suppressUiEvents = prev;
        ReloadPowerPlans();
    }

    private void DashProfileCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || DashProfileCombo.SelectedIndex < 0) return;
        var chosen = GetProfileItems()[DashProfileCombo.SelectedIndex].Value;
        _alertEngine.SetProfileManual(chosen);
    }

    private void QuickResetEcoAuto_Click(object sender, RoutedEventArgs e)
    {
        _alertEngine.ResetToAutoEnergySaver(_telemetry.Latest);
    }

    // --- Power Profiles Editor & Dynamic % Rules ---
    private void LoadSelectedProfileIntoEditor()
    {
        if (CmbProfilePlan == null) return;
        bool prev = _suppressUiEvents;
        _suppressUiEvents = true;

        var prof = _settings.GetProfile(_selectedEditProfile);
        SelectPlanByGuid(CmbProfilePlan, prof.PowerPlanGuid);
        ChkProfWinEnergySaver.IsChecked = prof.WindowsEnergySaver;
        ChkProfDisableTransp.IsChecked = prof.DisableTransparency;
        CmbProfCpuBoost.SelectedIndex = Math.Max(0, Array.FindIndex(GetCpuBoostItems(), x => x.Value == prof.CpuBoost));
        SldProfMaxCpu.Value = Math.Clamp(prof.MaxCpuPercent, 40, 100);
        TxtProfMaxCpu.Text = $"{(int)SldProfMaxCpu.Value}%";

        if (!prof.ApplyRefreshRate || prof.RefreshRateHz <= 0)
        {
            CmbProfRefreshRate.SelectedIndex = 0;
        }
        else
        {
            int hzIdx = _supportedRefreshRates.IndexOf(prof.RefreshRateHz);
            CmbProfRefreshRate.SelectedIndex = hzIdx >= 0 ? hzIdx + 1 : 0;
        }

        ChkProfApplyBright.IsChecked = prof.ApplyBrightness;
        SldProfBright.Value = Math.Clamp(prof.BrightnessPercent, 5, 100);
        TxtProfBright.Text = $"{(int)SldProfBright.Value}%";
        CmbProfWallpaper.SelectedIndex = Math.Max(0, Array.FindIndex(GetWallpaperActionItems(), x => x.Value == prof.WallpaperAction));

        _suppressUiEvents = prev;
    }

    private void EditProfile_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || CmbEditProfile.SelectedIndex < 0) return;
        _selectedEditProfile = GetProfileItems()[CmbEditProfile.SelectedIndex].Value;
        LoadSelectedProfileIntoEditor();
    }

    private void ApplySelectedProfileNow_Click(object sender, RoutedEventArgs e)
    {
        _alertEngine.SetProfileManual(_selectedEditProfile);
    }

    private void ProfileField_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        var prof = _settings.GetProfile(_selectedEditProfile);
        if (CmbProfilePlan.SelectedItem is PowerPlanInfo p)
            prof.PowerPlanGuid = p.Guid;
        prof.WindowsEnergySaver = ChkProfWinEnergySaver.IsChecked == true;
        prof.DisableTransparency = ChkProfDisableTransp.IsChecked == true;
        if (CmbProfCpuBoost.SelectedIndex >= 0)
            prof.CpuBoost = GetCpuBoostItems()[CmbProfCpuBoost.SelectedIndex].Value;

        if (CmbProfRefreshRate.SelectedIndex <= 0)
        {
            prof.ApplyRefreshRate = false;
            prof.RefreshRateHz = 0;
        }
        else
        {
            prof.ApplyRefreshRate = true;
            prof.RefreshRateHz = _supportedRefreshRates[CmbProfRefreshRate.SelectedIndex - 1];
        }

        prof.ApplyBrightness = ChkProfApplyBright.IsChecked == true;
        if (CmbProfWallpaper.SelectedIndex >= 0)
            prof.WallpaperAction = GetWallpaperActionItems()[CmbProfWallpaper.SelectedIndex].Value;

        _applySettings();
    }

    private void ProfileSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents) return;
        var prof = _settings.GetProfile(_selectedEditProfile);
        prof.MaxCpuPercent = (int)SldProfMaxCpu.Value;
        TxtProfMaxCpu.Text = $"{prof.MaxCpuPercent}%";
        prof.BrightnessPercent = (int)SldProfBright.Value;
        TxtProfBright.Text = $"{prof.BrightnessPercent}%";
        _applySettings();
    }

    private void RebuildDynRulesUi()
    {
        if (DynRulesHostPanel == null) return;
        DynRulesHostPanel.Children.Clear();
        var profItems = GetProfileItems();

        foreach (var rule in _settings.DynamicProfileRules.OrderByDescending(r => r.ThresholdPercent))
        {
            var r = rule;
            var card = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 0, 0, 8)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var chk = new CheckBox { IsChecked = r.Enabled, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            chk.Checked += (_, _) => { r.Enabled = true; _applySettings(); };
            chk.Unchecked += (_, _) => { r.Enabled = false; _applySettings(); };
            Grid.SetColumn(chk, 0);

            var leLbl = new TextBlock { Text = "≤", Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), FontWeight = FontWeights.Bold };
            Grid.SetColumn(leLbl, 1);

            var slider = new Slider
            {
                Minimum = 10,
                Maximum = 100,
                Value = Math.Clamp(r.ThresholdPercent, 10, 100),
                IsSnapToTickEnabled = true,
                TickFrequency = 1,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            Grid.SetColumn(slider, 2);

            var numBox = new TextBox
            {
                Text = r.ThresholdPercent.ToString(),
                TextAlignment = TextAlignment.Center,
                Height = 32,
                Margin = new Thickness(0, 0, 8, 0)
            };
            Grid.SetColumn(numBox, 3);

            bool syncLocal = false;
            slider.ValueChanged += (_, _) =>
            {
                if (syncLocal) return;
                syncLocal = true;
                r.ThresholdPercent = (int)slider.Value;
                numBox.Text = r.ThresholdPercent.ToString();
                syncLocal = false;
                _applySettings();
            };
            numBox.LostFocus += (_, _) =>
            {
                if (int.TryParse(numBox.Text, out int v))
                {
                    v = Math.Clamp(v, 5, 100);
                    syncLocal = true;
                    r.ThresholdPercent = v;
                    slider.Value = Math.Clamp(v, 10, 100);
                    numBox.Text = v.ToString();
                    syncLocal = false;
                    _applySettings();
                }
                else numBox.Text = r.ThresholdPercent.ToString();
            };

            var arrowLbl = new TextBlock { Text = "% →", Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            Grid.SetColumn(arrowLbl, 4);

            var profCombo = new ComboBox
            {
                ItemsSource = profItems.Select(x => x.Label).ToList(),
                SelectedIndex = Math.Max(0, Array.FindIndex(profItems, x => x.Value == r.TargetProfile)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0)
            };
            profCombo.SelectionChanged += (_, _) =>
            {
                if (profCombo.SelectedIndex >= 0)
                {
                    r.TargetProfile = profItems[profCombo.SelectedIndex].Value;
                    _applySettings();
                }
            };
            Grid.SetColumn(profCombo, 5);

            var delBtn = new Button { Content = "✕", Style = (Style)FindResource("GhostBtnStyle"), Padding = new Thickness(8, 4, 8, 4) };
            delBtn.Click += (_, _) =>
            {
                _settings.DynamicProfileRules.Remove(r);
                _applySettings();
                RebuildDynRulesUi();
            };
            Grid.SetColumn(delBtn, 6);

            grid.Children.Add(chk);
            grid.Children.Add(leLbl);
            grid.Children.Add(slider);
            grid.Children.Add(numBox);
            grid.Children.Add(arrowLbl);
            grid.Children.Add(profCombo);
            grid.Children.Add(delBtn);

            card.Child = grid;
            DynRulesHostPanel.Children.Add(card);
        }
    }

    private void AddDynRule_Click(object sender, RoutedEventArgs e)
    {
        _settings.DynamicProfileRules.Add(new DynamicProfileRule
        {
            Enabled = true,
            ThresholdPercent = 45,
            TargetProfile = PowerProfileId.MediumEco
        });
        _applySettings();
        RebuildDynRulesUi();
    }

    private void WallpaperPathBox_LostFocus(object sender, RoutedEventArgs e)
    {
        _settings.WallpaperEngineExePath = WallpaperPathBox.Text.Trim();
        _applySettings();
    }

    private void AutoFindWallpaper_Click(object sender, RoutedEventArgs e)
    {
        string found = SystemPowerTweaksService.FindWallpaperEngineExe();
        if (!string.IsNullOrEmpty(found))
        {
            WallpaperPathBox.Text = found;
            _settings.WallpaperEngineExePath = found;
            WallpaperStatusText.Text = $"✓ {found}";
            WallpaperStatusText.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
            _applySettings();
        }
        else
        {
            WallpaperStatusText.Text = "Wallpaper Engine (wallpaper64.exe) not found";
            WallpaperStatusText.Foreground = new SolidColorBrush(Color.FromRgb(245, 158, 11));
        }
    }

    private void BrowseWallpaper_Click(object sender, RoutedEventArgs e)
    {
        var ofd = new OpenFileDialog
        {
            Filter = "Wallpaper Engine|wallpaper64.exe;wallpaper32.exe|Executable|*.exe",
            Title = "Wallpaper Engine"
        };
        if (ofd.ShowDialog() == true)
        {
            WallpaperPathBox.Text = ofd.FileName;
            _settings.WallpaperEngineExePath = ofd.FileName;
            _applySettings();
        }
    }

    private void TestWpPlay_Click(object sender, RoutedEventArgs e)
    {
        bool ok = SystemPowerTweaksService.ControlWallpaperEngine(_settings.WallpaperEngineExePath, WallpaperEngineAction.Play);
        WallpaperStatusText.Text = ok ? "✓ Wallpaper Engine: Play" : "⚠ Wallpaper Engine not running / not found";
    }

    private void TestWpPause_Click(object sender, RoutedEventArgs e)
    {
        bool ok = SystemPowerTweaksService.ControlWallpaperEngine(_settings.WallpaperEngineExePath, WallpaperEngineAction.Pause);
        WallpaperStatusText.Text = ok ? "✓ Wallpaper Engine: Pause" : "⚠ Wallpaper Engine not running / not found";
    }

    private void QuickToggleWidget_Click(object sender, RoutedEventArgs e)
    {
        _settings.WidgetEnabled = !_settings.WidgetEnabled;
        _applySettings();
        SyncUiFromSettings();
    }

    private void RefreshNow_Click(object sender, RoutedEventArgs e) => _telemetry.TriggerImmediateRefresh();

    // --- Alert Test Buttons ---
    private void TestAlertMinimal_Click(object sender, RoutedEventArgs e) =>
        AlertEngine.ShowAlert(Loc.T("SevMinimal"), "70% • 185 W", "70%", "🔋", AlertSeverity.Minimal, Color.FromRgb(56, 189, 248), false);

    private void TestAlertStandard_Click(object sender, RoutedEventArgs e) =>
        AlertEngine.ShowAlert(Loc.F("NotifBattDropTitle", 50), $"{Loc.T("StateDischarging")} • 190 W", "50%", "🔋", AlertSeverity.Standard, Color.FromRgb(245, 158, 11), true);

    private void TestAlertGamer_Click(object sender, RoutedEventArgs e) =>
        AlertEngine.ShowAlert(Loc.F("NotifBattDropTitle", 30), $"{Loc.T("SevOverlay")} • 190 W", "30%", "⚡", AlertSeverity.GamerOsd, Color.FromRgb(245, 158, 11), true);

    private void TestAlertHardcore_Click(object sender, RoutedEventArgs e) =>
        AlertEngine.ShowAlert(Loc.F("NotifBattDropTitle", 15), $"{Loc.T("SevCritical")} • 190 W", "15%", "⚠", AlertSeverity.Hardcore, Color.FromRgb(239, 68, 68), true);

    private void AddRule_Click(object sender, RoutedEventArgs e)
    {
        _settings.BatteryDropRules.Add(new AlertRule
        {
            ThresholdPercent = 40,
            Severity = AlertSeverity.Standard,
            PlaySound = true,
            CustomTitle = ""
        });
        _applySettings();
        RebuildRulesUi();
    }

    private void AlertCommon_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        var sevItems = GetSeverityItems();
        _settings.AlertHysteresisPercent = (int)HysteresisSlider.Value;
        HysteresisLabel.Text = $"{_settings.AlertHysteresisPercent}%";
        _settings.AlertOnPowerLost = ChkAlertPowerLost.IsChecked == true;
        if (CmbPowerLostSeverity.SelectedIndex >= 0)
            _settings.PowerLostSeverity = sevItems[CmbPowerLostSeverity.SelectedIndex].Value;
        _settings.AlertOnPowerRestored = ChkAlertPowerRestored.IsChecked == true;
        if (CmbPowerRestoredSeverity.SelectedIndex >= 0)
            _settings.PowerRestoredSeverity = sevItems[CmbPowerRestoredSeverity.SelectedIndex].Value;
        _settings.AlertOnFullCharge = ChkAlertFullCharge.IsChecked == true;
        _settings.FullChargeNotifyPercent = (int)FullChargeSlider.Value;
        FullChargeBox.Text = _settings.FullChargeNotifyPercent.ToString();
        _settings.AlertOnUnstableVoltage = ChkAlertVoltage.IsChecked == true;
        if (CmbVoltageSeverity.SelectedIndex >= 0)
            _settings.VoltageAlertSeverity = sevItems[CmbVoltageSeverity.SelectedIndex].Value;
        _applySettings();
    }

    private void FullChargeBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (int.TryParse(FullChargeBox.Text, out int v))
        {
            v = Math.Clamp(v, 80, 100);
            _settings.FullChargeNotifyPercent = v;
            FullChargeSlider.Value = v;
            FullChargeBox.Text = v.ToString();
            _applySettings();
        }
    }

    private void VoltMinSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents) return;
        _settings.VoltageMinThreshold = (int)VoltMinSlider.Value;
        VoltMinBox.Text = _settings.VoltageMinThreshold.ToString();
        DashVoltageBoundsText.Text = $"{_settings.VoltageMinThreshold} – {_settings.VoltageMaxThreshold} V";
        _applySettings();
    }

    private void VoltMinBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (int.TryParse(VoltMinBox.Text, out int v))
        {
            v = Math.Clamp(v, 150, 219);
            _settings.VoltageMinThreshold = v;
            VoltMinSlider.Value = Math.Clamp(v, 160, 215);
            VoltMinBox.Text = v.ToString();
            DashVoltageBoundsText.Text = $"{_settings.VoltageMinThreshold} – {_settings.VoltageMaxThreshold} V";
            _applySettings();
        }
    }

    private void VoltMaxSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents) return;
        _settings.VoltageMaxThreshold = (int)VoltMaxSlider.Value;
        VoltMaxBox.Text = _settings.VoltageMaxThreshold.ToString();
        DashVoltageBoundsText.Text = $"{_settings.VoltageMinThreshold} – {_settings.VoltageMaxThreshold} V";
        _applySettings();
    }

    private void VoltMaxBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (int.TryParse(VoltMaxBox.Text, out int v))
        {
            v = Math.Clamp(v, 221, 270);
            _settings.VoltageMaxThreshold = v;
            VoltMaxSlider.Value = Math.Clamp(v, 225, 265);
            VoltMaxBox.Text = v.ToString();
            DashVoltageBoundsText.Text = $"{_settings.VoltageMinThreshold} – {_settings.VoltageMaxThreshold} V";
            _applySettings();
        }
    }

    // --- Power & Display Handlers ---
    private void ReloadPlans_Click(object sender, RoutedEventArgs e) => ReloadPowerPlans();

    private void PowerSettings_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        var critItems = GetCriticalActionItems();
        var bProvItems = GetBrightnessProviderItems();
        _settings.AutoSwitchPowerPlan = ChkAutoPowerPlan.IsChecked == true;
        _settings.UseDynamicProfileRules = ChkUseDynRules.IsChecked == true;
        _settings.WallpaperEngineEnabled = ChkWallpaperEnabled.IsChecked == true;
        _settings.CriticalActionEnabled = ChkCriticalEnabled.IsChecked == true;
        if (CmbCriticalAction.SelectedIndex >= 0)
            _settings.CriticalAction = critItems[CmbCriticalAction.SelectedIndex].Value;
        _settings.TwinkleTrayEnabled = ChkTwinkleEnabled.IsChecked == true;
        if (CmbBrightnessProvider.SelectedIndex >= 0)
        {
            _settings.BrightnessProvider = bProvItems[CmbBrightnessProvider.SelectedIndex].Value;
            TwinklePathRow.Visibility = _settings.BrightnessProvider == MonitorBrightnessProvider.TwinkleTray ? Visibility.Visible : Visibility.Collapsed;
        }
        _applySettings();
    }

    private void CritPctSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents) return;
        _settings.CriticalActionPercent = (int)CritPctSlider.Value;
        CritPctBox.Text = _settings.CriticalActionPercent.ToString();
        _applySettings();
    }

    private void CritPctBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (int.TryParse(CritPctBox.Text, out int v))
        {
            v = Math.Clamp(v, 3, 50);
            _settings.CriticalActionPercent = v;
            CritPctSlider.Value = Math.Clamp(v, 5, 40);
            CritPctBox.Text = v.ToString();
            _applySettings();
        }
    }

    private void CritSecSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents) return;
        _settings.CriticalCountdownSeconds = (int)CritSecSlider.Value;
        CritSecBox.Text = _settings.CriticalCountdownSeconds.ToString();
        _applySettings();
    }

    private void CritSecBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (int.TryParse(CritSecBox.Text, out int v))
        {
            v = Math.Clamp(v, 10, 300);
            _settings.CriticalCountdownSeconds = v;
            CritSecSlider.Value = Math.Clamp(v, 15, 120);
            CritSecBox.Text = v.ToString();
            _applySettings();
        }
    }

    private void TestCountdown_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new CriticalCountdownWindow(_settings.CriticalAction, _settings.CriticalCountdownSeconds, _settings.CriticalActionPercent);
        dlg.Show();
    }

    private void TwinklePathBox_LostFocus(object sender, RoutedEventArgs e)
    {
        _settings.TwinkleTrayExePath = TwinklePathBox.Text.Trim();
        _applySettings();
    }

    private void BrowseTwinkle_Click(object sender, RoutedEventArgs e)
    {
        var ofd = new OpenFileDialog
        {
            Filter = "Twinkle Tray|Twinkle Tray.exe|Executable|*.exe",
            Title = "Twinkle Tray.exe"
        };
        if (ofd.ShowDialog() == true)
        {
            TwinklePathBox.Text = ofd.FileName;
            _settings.TwinkleTrayExePath = ofd.FileName;
            _applySettings();
        }
    }

    private void AutoFindTwinkle_Click(object sender, RoutedEventArgs e)
    {
        string found = MonitorBrightnessService.FindTwinkleTrayExe();
        if (!string.IsNullOrEmpty(found))
        {
            TwinklePathBox.Text = found;
            _settings.TwinkleTrayExePath = found;
            BrightnessStatusText.Text = $"✓ {found}";
            BrightnessStatusText.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
            _applySettings();
        }
        else
        {
            BrightnessStatusText.Text = "Twinkle Tray.exe not found";
            BrightnessStatusText.Foreground = new SolidColorBrush(Color.FromRgb(245, 158, 11));
        }
    }

    private static string FormatSeconds(double sec) =>
        $"{sec:0.#} {Loc.T("SecUnit")}";

    private static string FormatFadeSeconds(double sec) =>
        sec < 0.05 ? Loc.T("InstantLabel") : FormatSeconds(sec);

    private void AntiSpam_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _settings.AntiSpamEnabled = ChkAntiSpamEnabled.IsChecked == true;
        AntiSpamControlsPanel.IsEnabled = _settings.AntiSpamEnabled;
        _applySettings();
    }

    private void AntiSpamSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents) return;
        _settings.AntiSpamGridLostDelaySeconds = (int)SldAntiSpamEntry.Value;
        TxtAntiSpamEntry.Text = _settings.AntiSpamGridLostDelaySeconds.ToString();
        _settings.AntiSpamGridStableSeconds = (int)SldAntiSpamStable.Value;
        TxtAntiSpamStable.Text = _settings.AntiSpamGridStableSeconds.ToString();
        _settings.AntiSpamChargeDeltaPercent = (int)SldAntiSpamCharge.Value;
        TxtAntiSpamCharge.Text = _settings.AntiSpamChargeDeltaPercent.ToString();
        _applySettings();
    }

    private void AntiSpamBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _suppressUiEvents = true;
        if (int.TryParse(TxtAntiSpamEntry.Text, out int en))
            _settings.AntiSpamGridLostDelaySeconds = Math.Clamp(en, 0, 30);
        if (int.TryParse(TxtAntiSpamStable.Text, out int st))
            _settings.AntiSpamGridStableSeconds = Math.Clamp(st, 0, 300);
        if (int.TryParse(TxtAntiSpamCharge.Text, out int ch))
            _settings.AntiSpamChargeDeltaPercent = Math.Clamp(ch, 0, 15);

        SldAntiSpamEntry.Value = Math.Clamp(_settings.AntiSpamGridLostDelaySeconds, 0, 15);
        TxtAntiSpamEntry.Text = _settings.AntiSpamGridLostDelaySeconds.ToString();
        SldAntiSpamStable.Value = Math.Clamp(_settings.AntiSpamGridStableSeconds, 5, 180);
        TxtAntiSpamStable.Text = _settings.AntiSpamGridStableSeconds.ToString();
        SldAntiSpamCharge.Value = Math.Clamp(_settings.AntiSpamChargeDeltaPercent, 0, 10);
        TxtAntiSpamCharge.Text = _settings.AntiSpamChargeDeltaPercent.ToString();
        _suppressUiEvents = false;
        _applySettings();
    }

    private void BrightFadeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents) return;
        _settings.BrightnessFadeDurationSeconds = Math.Round(SldBrightFade.Value * 2.0) / 2.0;
        TxtBrightFade.Text = FormatFadeSeconds(_settings.BrightnessFadeDurationSeconds);
        _applySettings();
    }

    private async void TestBrightAc_Click(object sender, RoutedEventArgs e)
    {
        BrightnessStatusText.Text = "…";
        var (ok, msg) = await System.Threading.Tasks.Task.Run(() =>
        {
            bool res = MonitorBrightnessService.ApplyBrightness(_settings, 80, out string m);
            return (res, m);
        });
        BrightnessStatusText.Text = (ok ? "✓ " : "⚠ ") + msg;
        BrightnessStatusText.Foreground = ok ? new SolidColorBrush(Color.FromRgb(52, 211, 153)) : new SolidColorBrush(Color.FromRgb(245, 158, 11));
    }

    private async void TestBrightBatt_Click(object sender, RoutedEventArgs e)
    {
        BrightnessStatusText.Text = "…";
        var (ok, msg) = await System.Threading.Tasks.Task.Run(() =>
        {
            bool res = MonitorBrightnessService.ApplyBrightness(_settings, 35, out string m);
            return (res, m);
        });
        BrightnessStatusText.Text = (ok ? "✓ " : "⚠ ") + msg;
        BrightnessStatusText.Foreground = ok ? new SolidColorBrush(Color.FromRgb(52, 211, 153)) : new SolidColorBrush(Color.FromRgb(245, 158, 11));
    }

    // --- Indicator & Widget Handlers ---
    private void TrayColorSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents) return;
        _suppressUiEvents = true;
        int g = (int)TrayGreenSlider.Value;
        int y = (int)TrayYellowSlider.Value;
        if (y >= g) y = Math.Max(5, g - 5);
        TrayYellowSlider.Value = y;
        _settings.TrayGreenMinPercent = g;
        _settings.TrayYellowMinPercent = y;
        TrayGreenBox.Text = g.ToString();
        TrayYellowBox.Text = y.ToString();
        TrayRedRangeText.Text = Loc.F("RedRange", Math.Max(0, y - 1));
        _suppressUiEvents = false;
        _applySettings();
        UpdateTrayPreview(_telemetry.Latest);
    }

    private void TrayColorBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (int.TryParse(TrayGreenBox.Text, out int g) && int.TryParse(TrayYellowBox.Text, out int y))
        {
            g = Math.Clamp(g, 20, 99);
            y = Math.Clamp(y, 5, g - 1);
            _settings.TrayGreenMinPercent = g;
            _settings.TrayYellowMinPercent = y;
            SyncUiFromSettings();
            _applySettings();
        }
    }

    private void TrayWidget_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        var wModeItems = GetWidgetModeItems();
        var wLayerItems = GetWidgetLayerItems();
        _settings.TaskbarBarEnabled = ChkTaskbarBarEnabled.IsChecked == true;
        _settings.TaskbarBarShowPercent = ChkTaskbarBarPercent.IsChecked == true;
        _settings.HideTrayIconWhenTaskbarBarActive = ChkHideDupTray.IsChecked == true;
        _settings.TrayShowPercentText = ChkTrayPercent.IsChecked == true;
        _settings.TrayShowPowerBadge = ChkTrayBadge.IsChecked == true;
        _settings.WidgetEnabled = ChkWidgetEnabled.IsChecked == true;
        if (CmbWidgetMode.SelectedIndex >= 0)
            _settings.WidgetMode = wModeItems[CmbWidgetMode.SelectedIndex].Value;
        if (CmbWidgetLayer.SelectedIndex >= 0)
            _settings.WidgetTopMost = wLayerItems[CmbWidgetLayer.SelectedIndex].TopMost;
        _settings.WidgetLockPosition = ChkWidgetLock.IsChecked == true;
        DashWidgetToggleBtn.Content = _settings.WidgetEnabled ? Loc.T("WidgetOn") : Loc.T("WidgetOff");
        _applySettings();
        UpdateTrayPreview(_telemetry.Latest);
    }

    private void TaskbarOffsetSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents) return;
        _settings.TaskbarBarOffsetX = (int)TaskbarOffsetSlider.Value;
        TaskbarOffsetLabel.Text = $"{_settings.TaskbarBarOffsetX} px";
        _applySettings();
    }

    private void WidgetOpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents) return;
        _settings.WidgetOpacity = WidgetOpacitySlider.Value / 100.0;
        WidgetOpacityLabel.Text = $"{(int)WidgetOpacitySlider.Value}%";
        _applySettings();
    }

    private void ResetWidgetPos_Click(object sender, RoutedEventArgs e)
    {
        (Application.Current as App)?.ResetWidgetPosition();
    }

    // --- Connection, LAN Discovery, Driver Help & Shortcut Handlers ---
    private void UpdateSourceSubPanelsVisibility()
    {
        PanelLanClient.Visibility = _settings.SourceMode == TelemetrySourceMode.LanBridgeClient ? Visibility.Visible : Visibility.Collapsed;
        PanelNutClient.Visibility = _settings.SourceMode == TelemetrySourceMode.NutClient ? Visibility.Visible : Visibility.Collapsed;
        PanelCloudApi.Visibility = _settings.SourceMode == TelemetrySourceMode.EcoFlowCloudApi ? Visibility.Visible : Visibility.Collapsed;
        PanelLanServerSettings.Visibility = _settings.LanServerEnabled ? Visibility.Visible : Visibility.Collapsed;
        if (_settings.LanServerEnabled)
            LanServerStatusText.Text = Loc.F("LanServerActiveInfo", LanBridgeService.GetLocalIpAddress(), _settings.LanServerPort);
    }

    private void SourceMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || CmbSourceMode.SelectedIndex < 0) return;
        _settings.SourceMode = GetSourceModeItems()[CmbSourceMode.SelectedIndex].Value;
        UpdateSourceSubPanelsVisibility();
        _applySettings();
        _telemetry.TriggerImmediateRefresh();
    }

    private void CloudRegion_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || CmbCloudRegion.SelectedIndex < 0) return;
        _settings.EcoFlowCloudHost = GetCloudRegionItems()[CmbCloudRegion.SelectedIndex].HostUrl;
        _applySettings();
        _telemetry.TriggerImmediateRefresh();
    }

    private void ConnField_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _settings.LanClientHost = TxtLanClientHost.Text.Trim();
        if (int.TryParse(TxtLanClientPort.Text, out int lcp)) _settings.LanClientPort = Math.Clamp(lcp, 1024, 65535);
        TxtLanClientPort.Text = _settings.LanClientPort.ToString();

        if (int.TryParse(TxtLanServerPort.Text, out int lsp)) _settings.LanServerPort = Math.Clamp(lsp, 1024, 65535);
        TxtLanServerPort.Text = _settings.LanServerPort.ToString();

        _settings.NutHost = TxtNutHost.Text.Trim();
        if (int.TryParse(TxtNutPort.Text, out int np)) _settings.NutPort = Math.Clamp(np, 1, 65535);
        TxtNutPort.Text = _settings.NutPort.ToString();
        _settings.NutUpsName = TxtNutUps.Text.Trim();

        _settings.EcoFlowAccessKey = TxtCloudAk.Text.Trim();
        _settings.EcoFlowSecretKey = TxtCloudSk.Text.Trim();
        _settings.EcoFlowDeviceSn = TxtCloudSn.Text.Trim();

        UpdateSourceSubPanelsVisibility();
        _applySettings();
        _telemetry.TriggerImmediateRefresh();
    }

    private void LanServer_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _settings.LanServerEnabled = ChkLanServer.IsChecked == true;
        UpdateSourceSubPanelsVisibility();
        _applySettings();
    }

    private async void DiscoverLan_Click(object sender, RoutedEventArgs e)
    {
        BtnDiscoverLan.IsEnabled = false;
        LanDiscoverStatusText.Text = Loc.T("LanDiscovering");
        LanDiscoveredPanel.Children.Clear();

        try
        {
            var hosts = await LanBridgeService.DiscoverHostsAsync(1800);
            if (hosts.Count == 0)
            {
                LanDiscoverStatusText.Text = Loc.T("LanNoneFound");
            }
            else
            {
                LanDiscoverStatusText.Text = Loc.F("LanFoundCount", hosts.Count);
                foreach (var h in hosts)
                {
                    var hostItem = h;
                    var btn = new Button
                    {
                        Content = $"📡  {hostItem}",
                        Style = (Style)FindResource("GhostBtnStyle"),
                        HorizontalAlignment = HorizontalAlignment.Left,
                        Margin = new Thickness(0, 3, 0, 3)
                    };
                    btn.Click += (_, _) =>
                    {
                        _settings.LanClientHost = hostItem.IpAddress;
                        _settings.LanClientPort = hostItem.Port;
                        TxtLanClientHost.Text = hostItem.IpAddress;
                        TxtLanClientPort.Text = hostItem.Port.ToString();
                        _applySettings();
                        _telemetry.TriggerImmediateRefresh();
                    };
                    LanDiscoveredPanel.Children.Add(btn);
                }
            }
        }
        finally
        {
            BtnDiscoverLan.IsEnabled = true;
        }
    }

    private void OpenZadig_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://zadig.akeo.ie/")
            {
                UseShellExecute = true
            });
        }
        catch { }
    }

    private void CreateShortcut_Click(object sender, RoutedEventArgs e)
    {
        if (PowerControlService.CreateDesktopShortcut(out string err))
        {
            ShortcutStatusText.Text = $"✓ {Loc.T("ShortcutCreated")}";
            ShortcutStatusText.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
        }
        else
        {
            ShortcutStatusText.Text = $"⚠ {Loc.F("ShortcutFailed", err)}";
            ShortcutStatusText.Foreground = new SolidColorBrush(Color.FromRgb(245, 158, 11));
        }
    }

    // --- System & Language Handlers ---
    private void Language_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || CmbLanguage.SelectedIndex < 0) return;
        _settings.Language = LanguageItems[CmbLanguage.SelectedIndex].Code;
        Loc.SetLanguage(_settings.Language);
        ApplyLocalization();
        SyncUiFromSettings();
        _applySettings();
        UpdateTelemetry(_telemetry.Latest);
    }

    private void StartupMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || CmbStartupMode.SelectedIndex < 0) return;
        var targetMode = GetStartupModeItems()[CmbStartupMode.SelectedIndex].Value;
        bool ok = PowerControlService.ApplyStartupMode(targetMode, _settings.StartMinimizedToTray, out string msg);
        StartupStatusText.Text = (ok ? "✓ " : "⚠ ") + msg;
        StartupStatusText.Foreground = ok
            ? new SolidColorBrush(Color.FromRgb(52, 211, 153))
            : new SolidColorBrush(Color.FromRgb(245, 158, 11));

        if (ok)
        {
            _settings.StartupMode = targetMode;
            _settings.StartWithWindows = targetMode != StartupPriorityMode.Disabled;
            _applySettings();
        }
        else
        {
            // Revert dropdown to actual detected state (e.g. if UAC was cancelled)
            SyncUiFromSettings();
        }
    }

    private void SystemSettings_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        bool prevMin = _settings.StartMinimizedToTray;
        _settings.StartMinimizedToTray = ChkStartMin.IsChecked == true;
        _settings.MinimizeToTrayOnClose = ChkCloseToTray.IsChecked == true;
        _settings.PollIntervalSeconds = Math.Round(PollSlider.Value * 2.0) / 2.0;
        PollLabel.Text = FormatSeconds(_settings.PollIntervalSeconds);

        if (prevMin != _settings.StartMinimizedToTray && _settings.StartupMode != StartupPriorityMode.Disabled)
        {
            PowerControlService.ApplyStartupMode(_settings.StartupMode, _settings.StartMinimizedToTray, out string msg);
            StartupStatusText.Text = msg;
        }
        _applySettings();
    }

    private void CapacityWhBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (int.TryParse(CapacityWhBox.Text, out int wh) && wh >= 50 && wh <= 10000)
        {
            _settings.NominalCapacityWh = wh;
            _applySettings();
        }
        else
        {
            CapacityWhBox.Text = _settings.NominalCapacityWh.ToString();
        }
    }

    private void Sim_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        bool simOn = ChkSimEnabled.IsChecked == true;
        SimControlsPanel.IsEnabled = simOn;
        _telemetry.SimulationEnabled = simOn;
        _telemetry.SimOnGrid = ChkSimOnGrid.IsChecked == true;
        _telemetry.SimCharging = ChkSimCharging.IsChecked == true;
        _telemetry.SimVoltageProtection = ChkSimVoltProt.IsChecked == true;
        _telemetry.SimChargePercent = (int)SimChargeSlider.Value;
        _telemetry.SimGridVoltage = SimVoltSlider.Value;
        _telemetry.SimOutputWatts = SimWattsSlider.Value;

        SimChargeLabel.Text = $"{_telemetry.SimChargePercent}%";
        SimVoltLabel.Text = $"{_telemetry.SimGridVoltage:F0} V";
        SimWattsLabel.Text = $"{_telemetry.SimOutputWatts:F0} W";

        if (!simOn) _alertEngine.ResetRuleMemory();
        _telemetry.TriggerImmediateRefresh();
    }

    private void ClearOutages_Click(object sender, RoutedEventArgs e)
    {
        _alertEngine.Outages.Clear();
        SettingsStore.SaveOutages(_alertEngine.Outages);
        RefreshOutagesGrid();
    }

    private void Window_Closing(object sender, CancelEventArgs e)
    {
        if (_settings.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            Hide();
        }
        else
        {
            _exitApp();
        }
    }

    private void ExitApp_Click(object sender, RoutedEventArgs e)
    {
        _settings.MinimizeToTrayOnClose = false;
        _exitApp();
    }
}
