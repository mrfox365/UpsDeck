using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using UpsDeck.Models;

namespace UpsDeck.UI;

/// <summary>
/// True elongated 2:1 horizontal battery indicator embedded natively as a Win32 WS_CHILD
/// directly inside Shell_TrayWnd (the Windows 11 taskbar itself!).
/// Because it lives inside Shell_TrayWnd:
/// - Slides away atomically with taskbar auto-hide (0ms lag!)
/// - Automatically hidden behind fullscreen videos (YouTube/browsers) and fullscreen games (0ms lag!)
/// - Never floats randomly over other windows
/// - Stays visible above the taskbar background even when clicking ^ or taskbar buttons
/// </summary>
public partial class TaskbarBatteryWindow : Window
{
    private const int GWL_STYLE = -16;
    private const int GWL_EXSTYLE = -20;
    private const int WM_GETMINMAXINFO = 0x0024;
    private const uint WS_CHILD = 0x40000000;
    private const uint WS_POPUP = 0x80000000;
    private const uint WS_CAPTION = 0x00C00000;
    private const uint WS_THICKFRAME = 0x00040000;
    private const uint WS_CLIPSIBLINGS = 0x04000000;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_TOPMOST = 0x00000008;
    private const uint GW_HWNDPREV = 3;

    private static readonly IntPtr HWND_TOP = IntPtr.Zero;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const uint SWP_FRAMECHANGED = 0x0020;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowExW(IntPtr hWndParent, IntPtr hWndChildAfter, string? lpszClass, string? lpszWindow);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    private static readonly SolidColorBrush BrushHoverBg = Freeze(Color.FromArgb(30, 255, 255, 255));
    private static readonly SolidColorBrush BrushIdleBg = Freeze(Color.FromArgb(1, 0, 0, 0));
    private static readonly SolidColorBrush BrushFrameOk = Freeze(Color.FromRgb(241, 245, 249));
    private static readonly SolidColorBrush BrushFrameOff = Freeze(Color.FromRgb(148, 163, 184));

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private AppSettings _settings;
    private readonly DispatcherTimer _dockTimer;
    private IntPtr _hwnd = IntPtr.Zero;
    private IntPtr _parentTrayWnd = IntPtr.Zero;
    private string _lastVisualKey = "";
    private int _lastX = int.MinValue, _lastY = int.MinValue, _lastW = int.MinValue, _lastH = int.MinValue;

    public event Action? OpenMainRequested;
    public event Action? OpenSettingsRequested;
    public event Action<bool, WidgetMode>? WidgetModeRequested;
    public event Action<PowerProfileId>? ProfileSelectedRequested;
    public event Action? ResetAutoEnergySaverRequested;
    public event Action? ExitRequested;

    private PowerProfileId _activeProfile = PowerProfileId.Normal;
    private bool _isManualOverride;

    public void UpdateProfileState(PowerProfileId active, bool manual)
    {
        _activeProfile = active;
        _isManualOverride = manual;
    }

    public TaskbarBatteryWindow(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;

        // Ultra-lightweight timer: keeps position synced if tray width changes or Explorer restarts,
        // and keeps our child window above DesktopWindowContentBridge inside Shell_TrayWnd.
        _dockTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _dockTimer.Tick += (_, _) => SyncInsideTaskbar();

        Loaded += (_, _) =>
        {
            AttachToTaskbar();
            SyncInsideTaskbar(forceMove: true);
            _dockTimer.Start();
        };
        SizeChanged += (_, _) => SyncInsideTaskbar(forceMove: true);
        Closed += (_, _) => _dockTimer.Stop();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
        AttachToTaskbar();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_GETMINMAXINFO)
        {
            var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
            mmi.ptMinTrackSize = new POINT { X = 32, Y = 20 };
            Marshal.StructureToPtr(mmi, lParam, false);
            handled = true;
        }
        return IntPtr.Zero;
    }

    private void AttachToTaskbar()
    {
        if (_hwnd == IntPtr.Zero) return;
        IntPtr trayWnd = FindWindowW("Shell_TrayWnd", null);
        if (trayWnd == IntPtr.Zero) return;

        if (_parentTrayWnd == trayWnd && IsWindow(_parentTrayWnd))
            return;

        // Convert to WS_CHILD so we natively live inside Shell_TrayWnd!
        uint style = (uint)GetWindowLong(_hwnd, GWL_STYLE);
        style = (style & ~(WS_POPUP | WS_CAPTION | WS_THICKFRAME)) | WS_CHILD | WS_CLIPSIBLINGS;
        SetWindowLong(_hwnd, GWL_STYLE, (int)style);

        int exStyle = GetWindowLong(_hwnd, GWL_EXSTYLE);
        exStyle = (exStyle & ~WS_EX_TOPMOST) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
        SetWindowLong(_hwnd, GWL_EXSTYLE, exStyle);

        SetParent(_hwnd, trayWnd);
        _parentTrayWnd = trayWnd;
        _lastX = int.MinValue;

        SetWindowPos(_hwnd, HWND_TOP, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    }

    public void ShowNoActivate()
    {
        var helper = new WindowInteropHelper(this);
        helper.EnsureHandle();
        _hwnd = helper.Handle;
        Show();
        AttachToTaskbar();
        SyncInsideTaskbar(forceMove: true);
    }

    public void ApplySettings(AppSettings settings)
    {
        _settings = settings;
        _lastVisualKey = "";
        PercentLabel.Visibility = settings.TaskbarBarShowPercent ? Visibility.Visible : Visibility.Collapsed;
        UpdateLayout();
        SyncInsideTaskbar(forceMove: true);
    }

    public void UpdateTelemetry(TelemetrySnapshot snap)
    {
        string key = $"{snap.IsConnected}|{snap.ChargePercent}|{snap.FlowState}|{_settings.TrayGreenMinPercent}|{_settings.TrayYellowMinPercent}|{_settings.TrayShowPowerBadge}|{_settings.TaskbarBarShowPercent}";
        if (key != _lastVisualKey)
        {
            _lastVisualKey = key;

            var c = TrayIconService.GetLevelColor(snap.ChargePercent, snap.IsConnected, _settings);
            var fillBrush = Freeze(Color.FromRgb(c.R, c.G, c.B));
            BatteryFill.Background = fillBrush;

            const double maxInnerW = 30.0;
            BatteryFill.Width = snap.IsConnected
                ? Math.Max(2.5, maxInnerW * (Math.Clamp(snap.ChargePercent, 0, 100) / 100.0))
                : 0;

            BatteryFrame.BorderBrush = snap.IsConnected ? BrushFrameOk : BrushFrameOff;
            BatteryNub.Background = snap.IsConnected ? BrushFrameOk : BrushFrameOff;

            PercentLabel.Visibility = _settings.TaskbarBarShowPercent ? Visibility.Visible : Visibility.Collapsed;
            PercentLabel.Text = snap.IsConnected ? $"{snap.ChargePercent}%" : "—%";
            PercentLabel.Foreground = snap.FlowState == PowerFlowState.Discharging && snap.ChargePercent < _settings.TrayYellowMinPercent
                ? fillBrush
                : BrushFrameOk;

            if (_settings.TrayShowPowerBadge && snap.IsConnected)
            {
                PlugIcon.Visibility = snap.FlowState == PowerFlowState.Bypass ? Visibility.Visible : Visibility.Collapsed;
                BoltIcon.Visibility = snap.FlowState == PowerFlowState.Charging ? Visibility.Visible : Visibility.Collapsed;
            }
            else
            {
                PlugIcon.Visibility = Visibility.Collapsed;
                BoltIcon.Visibility = Visibility.Collapsed;
            }

            UpdateLayout();
            SyncInsideTaskbar(forceMove: true);
        }

        string devName = string.IsNullOrWhiteSpace(snap.DeviceName) ? "UpsDeck" : snap.DeviceName;
        string volt = snap.GridVoltage > 50 ? $"{snap.GridVoltage:F1} V" : "0 V";
        HoverPill.ToolTip = snap.IsConnected
            ? $"{devName} • {snap.ChargePercent}% ({snap.FlowStateLabel})\n{Services.Loc.T("WidgetOut")}: {snap.TotalOutputWatts:F0} W • {Services.Loc.T("WidgetGrid")}: {volt} • {snap.FormattedRemainingTime}"
            : $"{devName} — {Services.Loc.T("Offline")}";
    }

    private void SyncInsideTaskbar(bool forceMove = false)
    {
        if (!_settings.TaskbarBarEnabled)
        {
            if (IsVisible) Hide();
            return;
        }

        if (_hwnd == IntPtr.Zero) return;

        // Re-attach automatically if explorer.exe restarted
        if (_parentTrayWnd == IntPtr.Zero || !IsWindow(_parentTrayWnd))
            AttachToTaskbar();

        if (_parentTrayWnd == IntPtr.Zero) return;

        GetWindowRect(_parentTrayWnd, out RECT tbRect);
        IntPtr notifyWnd = FindWindowExW(_parentTrayWnd, IntPtr.Zero, "TrayNotifyWnd", null);
        RECT notifyRect = tbRect;
        if (notifyWnd != IntPtr.Zero)
            GetWindowRect(notifyWnd, out notifyRect);

        var source = PresentationSource.FromVisual(this);
        double dpiX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double dpiY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        HoverPill.Measure(new Size(320, 48));
        double desiredW = Math.Max(48, Math.Ceiling(HoverPill.DesiredSize.Width));
        double desiredH = Math.Max(26, Math.Ceiling(HoverPill.DesiredSize.Height));
        if (Math.Abs(Width - desiredW) > 0.5) Width = desiredW;
        if (Math.Abs(Height - desiredH) > 0.5) Height = desiredH;

        int wPx = (int)Math.Ceiling(desiredW * dpiX);
        int hPx = (int)Math.Ceiling(desiredH * dpiY);
        int tbHeightPx = Math.Max(32, tbRect.Bottom - tbRect.Top);

        // Client coordinates INSIDE Shell_TrayWnd (relative to tbRect.Left / tbRect.Top!)
        int notifyRelLeft = notifyWnd != IntPtr.Zero ? (notifyRect.Left - tbRect.Left) : (tbRect.Right - tbRect.Left - 240);
        int offsetPx = (int)Math.Round(_settings.TaskbarBarOffsetX * dpiX);
        int targetX = Math.Max(8, notifyRelLeft - wPx - 6 + offsetPx);
        int targetY = Math.Max(0, (tbHeightPx - hPx) / 2);

        bool needPos = forceMove || targetX != _lastX || targetY != _lastY || wPx != _lastW || hPx != _lastH;
        bool needZOrder = GetWindow(_hwnd, GW_HWNDPREV) != IntPtr.Zero;

        if (needPos)
        {
            _lastX = targetX;
            _lastY = targetY;
            _lastW = wPx;
            _lastH = hPx;
            SetWindowPos(_hwnd, HWND_TOP, targetX, targetY, wPx, hPx, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }
        else if (needZOrder)
        {
            // Keep above Shell_TrayWnd's internal XAML background without moving or activating
            SetWindowPos(_hwnd, HWND_TOP, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
    }

    private void Root_MouseEnter(object sender, MouseEventArgs e) => HoverPill.Background = BrushHoverBg;
    private void Root_MouseLeave(object sender, MouseEventArgs e) => HoverPill.Background = BrushIdleBg;

    private void Root_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => OpenMainRequested?.Invoke();

    private void Root_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        var menu = new ContextMenu();
        var mOpen = new MenuItem { Header = Services.Loc.T("MenuOpen") };
        mOpen.Click += (_, _) => OpenMainRequested?.Invoke();

        var mProfSub = new MenuItem { Header = $"{Services.Loc.T("MenuProfileSub")}: {Services.AlertEngine.GetProfileShortName(_activeProfile)}" };
        foreach (PowerProfileId pid in Enum.GetValues<PowerProfileId>())
        {
            var id = pid;
            var mi = new MenuItem
            {
                Header = Services.AlertEngine.GetProfileName(id),
                IsCheckable = true,
                IsChecked = _activeProfile == id
            };
            mi.Click += (_, _) => ProfileSelectedRequested?.Invoke(id);
            mProfSub.Items.Add(mi);
        }
        if (_isManualOverride)
        {
            mProfSub.Items.Add(new Separator());
            var mAuto = new MenuItem { Header = Services.Loc.T("MenuEnergySaverAuto") };
            mAuto.Click += (_, _) => ResetAutoEnergySaverRequested?.Invoke();
            mProfSub.Items.Add(mAuto);
        }

        var mCompact = new MenuItem { Header = Services.Loc.T("MenuWidgetCompact") };
        mCompact.Click += (_, _) => WidgetModeRequested?.Invoke(true, WidgetMode.Compact);
        var mExt = new MenuItem { Header = Services.Loc.T("MenuWidgetExtended") };
        mExt.Click += (_, _) => WidgetModeRequested?.Invoke(true, WidgetMode.Extended);
        var mHideW = new MenuItem { Header = Services.Loc.T("MenuWidgetHide") };
        mHideW.Click += (_, _) => WidgetModeRequested?.Invoke(false, WidgetMode.Compact);
        var mSet = new MenuItem { Header = Services.Loc.T("MenuSettings") };
        mSet.Click += (_, _) => OpenSettingsRequested?.Invoke();
        var mExit = new MenuItem { Header = Services.Loc.T("MenuExit") };
        mExit.Click += (_, _) => ExitRequested?.Invoke();

        menu.Items.Add(mOpen);
        menu.Items.Add(new Separator());
        menu.Items.Add(mProfSub);
        menu.Items.Add(new Separator());
        menu.Items.Add(mCompact);
        menu.Items.Add(mExt);
        menu.Items.Add(mHideW);
        menu.Items.Add(new Separator());
        menu.Items.Add(mSet);
        menu.Items.Add(mExit);
        menu.IsOpen = true;
    }
}
