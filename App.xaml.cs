using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using UpsDeck.Models;
using UpsDeck.Services;
using UpsDeck.UI;

namespace UpsDeck;

public partial class App : Application
{
    private Mutex? _singleInstanceMutex;
    private AppSettings _settings = null!;
    private List<OutageRecord> _outages = null!;
    private TelemetryService _telemetry = null!;
    private AlertEngine _alertEngine = null!;
    private TrayIconService _tray = null!;
    private TaskbarBatteryWindow? _taskbarBar;
    private DesktopWidgetWindow? _widget;
    private MainWindow _mainWindow = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        _singleInstanceMutex = new Mutex(true, "UpsDeck_SingleInstance_Mutex", out bool isNew);
        if (!isNew)
        {
            MessageBox.Show("UpsDeck is already running (check the system tray).", "UpsDeck",
                MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        _settings = SettingsStore.LoadSettings();
        Loc.SetLanguage(_settings.Language);
        _outages = SettingsStore.LoadOutages();

        // Auto-detect sensible defaults on first run
        InitializeDefaults(_settings);

        _telemetry = new TelemetryService(_settings);
        _alertEngine = new AlertEngine(_settings, _outages);
        _tray = new TrayIconService();

        _mainWindow = new MainWindow(_settings, _telemetry, _alertEngine, _tray, ApplySettingsEverywhere, ShutdownApp);

        _tray.OpenMainRequested += () => Dispatcher.Invoke(() => _mainWindow.ShowAndActivate(0));
        _tray.OpenSettingsRequested += () => Dispatcher.Invoke(() => _mainWindow.ShowAndActivate(1));
        _tray.ProfileSelectedRequested += id => Dispatcher.Invoke(() => _alertEngine.SetProfileManual(id));
        _tray.ResetAutoEnergySaverRequested += () => Dispatcher.Invoke(() => _alertEngine.ResetToAutoEnergySaver(_telemetry.Latest));
        _tray.WidgetModeRequested += (enabled, mode) => Dispatcher.Invoke(() =>
        {
            _settings.WidgetEnabled = enabled;
            if (enabled) _settings.WidgetMode = mode;
            SettingsStore.SaveSettings(_settings);
            ApplySettingsEverywhere();
            _mainWindow.SyncUiFromSettings();
        });
        _tray.ExitRequested += () => Dispatcher.Invoke(ShutdownApp);

        _alertEngine.EnergySaverStateChanged += () => Dispatcher.BeginInvoke(() =>
        {
            var prof = _alertEngine.ActiveProfile;
            bool active = _alertEngine.IsEnergySaverActive;
            bool manual = _alertEngine.IsManualOverride;
            _tray.UpdateProfileState(prof, manual);
            _taskbarBar?.UpdateProfileState(prof, manual);
            _widget?.UpdateEnergySaverVisual(active);
            _mainWindow.UpdateEnergySaverUi(prof, manual);
        });

        _telemetry.TelemetryUpdated += snap =>
        {
            _alertEngine.Process(snap);
            Dispatcher.BeginInvoke(() =>
            {
                _tray.Update(snap, _settings);

                bool fullscreen = SystemStateHelper.IsFullscreenAppActive();
                if (_taskbarBar != null && _taskbarBar.IsVisible && !fullscreen)
                    _taskbarBar.UpdateTelemetry(snap);

                // Skip desktop-only widget rendering when covered by a fullscreen game/app (0% GPU overhead!)
                if (_widget != null && _widget.IsVisible)
                {
                    bool skipWidget = !_settings.WidgetTopMost && fullscreen;
                    if (!skipWidget)
                        _widget.UpdateTelemetry(snap, _alertEngine.IsVoltageProtectionActive, _alertEngine.VoltageProtectionTriggerV);
                }

                // Skip MainWindow UI updates while minimized/hidden in tray (0% WPF dashboard CPU!)
                if (_mainWindow.IsVisible && _mainWindow.WindowState != WindowState.Minimized)
                {
                    _mainWindow.UpdateTelemetry(snap);
                }
            });
        };

        ApplySettingsEverywhere();
        _tray.Update(_telemetry.Latest, _settings);
        _telemetry.Start();

        bool startMin = _settings.StartMinimizedToTray || e.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        if (!startMin)
            _mainWindow.Show();
    }

    private static void InitializeDefaults(AppSettings settings)
    {
        bool dirty = false;
        if (string.IsNullOrWhiteSpace(settings.AcPowerPlanGuid) || string.IsNullOrWhiteSpace(settings.BatteryPowerPlanGuid))
        {
            var plans = PowerControlService.GetPowerPlans();
            var active = plans.FirstOrDefault(p => p.IsActive) ?? plans.FirstOrDefault();
            var saver = plans.FirstOrDefault(p => p.Guid.Equals("a1841308-3541-4fab-bc81-f71556f20b4a", StringComparison.OrdinalIgnoreCase))
                        ?? plans.FirstOrDefault(p => p.Name.Contains("Эконом", StringComparison.OrdinalIgnoreCase) || p.Name.Contains("Saver", StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrWhiteSpace(settings.AcPowerPlanGuid) && active != null)
            {
                settings.AcPowerPlanGuid = active.Guid;
                dirty = true;
            }
            if (string.IsNullOrWhiteSpace(settings.BatteryPowerPlanGuid) && saver != null)
            {
                settings.BatteryPowerPlanGuid = saver.Guid;
                dirty = true;
            }
        }

        if (string.IsNullOrWhiteSpace(settings.TwinkleTrayExePath))
        {
            string found = MonitorBrightnessService.FindTwinkleTrayExe();
            if (!string.IsNullOrEmpty(found))
            {
                settings.TwinkleTrayExePath = found;
                dirty = true;
            }
        }

        if (string.IsNullOrWhiteSpace(settings.WallpaperEngineExePath))
        {
            string wp = SystemPowerTweaksService.FindWallpaperEngineExe();
            if (!string.IsNullOrEmpty(wp))
            {
                settings.WallpaperEngineExePath = wp;
                dirty = true;
            }
        }

        // Sync default power plans & native monitor refresh rate onto profiles when uninitialized
        int curHz = SystemPowerTweaksService.GetCurrentRefreshRate();
        foreach (var prof in settings.PowerProfiles)
        {
            if (string.IsNullOrWhiteSpace(prof.PowerPlanGuid))
            {
                prof.PowerPlanGuid = prof.Id is PowerProfileId.Normal or PowerProfileId.LowEco
                    ? settings.AcPowerPlanGuid
                    : settings.BatteryPowerPlanGuid;
                dirty = true;
            }
            if (prof.Id == PowerProfileId.Normal && prof.RefreshRateHz == 0 && curHz >= 60)
            {
                prof.RefreshRateHz = curHz;
                dirty = true;
            }
        }

        if (dirty) SettingsStore.SaveSettings(settings);
    }

    private void ApplySettingsEverywhere()
    {
        SettingsStore.SaveSettings(_settings);
        Loc.SetLanguage(_settings.Language);
        _telemetry.Settings = _settings;
        _telemetry.LanBridge.ConfigureServer(_settings.LanServerEnabled, _settings.LanServerPort);
        _alertEngine.Settings = _settings;
        _tray.RebuildMenu();

        // Wide Taskbar Battery Indicator (2:1 Win11/Android style docked right on taskbar)
        if (_settings.TaskbarBarEnabled)
        {
            if (_taskbarBar == null)
            {
                _taskbarBar = new TaskbarBatteryWindow(_settings);
                _taskbarBar.OpenMainRequested += () => _mainWindow.ShowAndActivate(0);
                _taskbarBar.OpenSettingsRequested += () => _mainWindow.ShowAndActivate(1);
                _taskbarBar.ProfileSelectedRequested += id => _alertEngine.SetProfileManual(id);
                _taskbarBar.ResetAutoEnergySaverRequested += () => _alertEngine.ResetToAutoEnergySaver(_telemetry.Latest);
                _taskbarBar.WidgetModeRequested += (enabled, mode) =>
                {
                    _settings.WidgetEnabled = enabled;
                    if (enabled) _settings.WidgetMode = mode;
                    SettingsStore.SaveSettings(_settings);
                    ApplySettingsEverywhere();
                    _mainWindow.SyncUiFromSettings();
                };
                _taskbarBar.ExitRequested += ShutdownApp;
                _taskbarBar.UpdateProfileState(_alertEngine.ActiveProfile, _alertEngine.IsManualOverride);
                _taskbarBar.ShowNoActivate();
            }
            else
            {
                _taskbarBar.ApplySettings(_settings);
                if (!_taskbarBar.IsVisible) _taskbarBar.ShowNoActivate();
            }
            _taskbarBar.UpdateTelemetry(_telemetry.Latest);
        }
        else if (_taskbarBar != null)
        {
            _taskbarBar.Hide();
        }

        // Widget lifecycle
        if (_settings.WidgetEnabled)
        {
            if (_widget == null)
            {
                _widget = new DesktopWidgetWindow(_settings);
                _widget.OpenMainRequested += () => _mainWindow.ShowAndActivate(0);
                _widget.ToggleEnergySaverRequested += () => _alertEngine.ToggleEnergySaverManual();
                _widget.PositionSaved += () => SettingsStore.SaveSettings(_settings);
                _widget.ModeOrPinChanged += () =>
                {
                    SettingsStore.SaveSettings(_settings);
                    _mainWindow.SyncUiFromSettings();
                };
                _widget.UpdateEnergySaverVisual(_alertEngine.IsEnergySaverActive);
                _widget.Show();
            }
            else
            {
                _widget.ApplySettings(_settings);
                if (!_widget.IsVisible) _widget.Show();
            }
            _widget.UpdateTelemetry(_telemetry.Latest, _alertEngine.IsVoltageProtectionActive, _alertEngine.VoltageProtectionTriggerV);
        }
        else if (_widget != null)
        {
            _widget.Hide();
        }

        _tray.Update(_telemetry.Latest, _settings);
        if (_mainWindow.IsVisible)
            _mainWindow.UpdateTelemetry(_telemetry.Latest);
    }

    public void ResetWidgetPosition()
    {
        if (_widget != null)
            _widget.ResetPosition();
    }

    private void ShutdownApp()
    {
        _telemetry.Dispose();
        _tray.Dispose();
        _taskbarBar?.Close();
        _widget?.Close();
        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        Shutdown();
    }
}
