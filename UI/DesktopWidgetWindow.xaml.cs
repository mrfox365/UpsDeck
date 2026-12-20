using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using UpsDeck.Models;

namespace UpsDeck.UI;

public partial class DesktopWidgetWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WM_WINDOWPOSCHANGING = 0x0046;
    private static readonly IntPtr HWND_BOTTOM = new(1);
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOACTIVATE = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPOS
    {
        public IntPtr hwnd;
        public IntPtr hwndInsertAfter;
        public int x;
        public int y;
        public int cx;
        public int cy;
        public uint flags;
    }

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    // Pre-frozen brushes to avoid GC churn on every tick
    private static readonly SolidColorBrush BrushGreen = Freeze(Color.FromRgb(34, 197, 94));
    private static readonly SolidColorBrush BrushBlue = Freeze(Color.FromRgb(56, 189, 248));
    private static readonly SolidColorBrush BrushAmber = Freeze(Color.FromRgb(245, 158, 11));
    private static readonly SolidColorBrush BrushOrange = Freeze(Color.FromRgb(249, 115, 22));
    private static readonly SolidColorBrush BrushRed = Freeze(Color.FromRgb(239, 68, 68));
    private static readonly SolidColorBrush BrushMuted = Freeze(Color.FromRgb(148, 163, 184));
    private static readonly SolidColorBrush BrushBorderNormal = Freeze(Color.FromArgb(56, 255, 255, 255));
    private static readonly SolidColorBrush BrushBorderBatt = Freeze(Color.FromArgb(145, 245, 158, 11));
    private static readonly SolidColorBrush BrushBorderVoltProt = Freeze(Color.FromArgb(190, 239, 68, 68));
    private static readonly SolidColorBrush BrushVoltNormalBg = Freeze(Color.FromArgb(20, 255, 255, 255));
    private static readonly SolidColorBrush BrushVoltWarnBg = Freeze(Color.FromArgb(45, 249, 115, 22));
    private static readonly SolidColorBrush BrushVoltLostBg = Freeze(Color.FromArgb(45, 239, 68, 68));
    private static readonly SolidColorBrush BrushPinActive = Freeze(Color.FromArgb(95, 59, 130, 246));
    private static readonly SolidColorBrush BrushEcoActive = Freeze(Color.FromArgb(110, 34, 197, 94));
    private static readonly SolidColorBrush BrushPinIdle = Freeze(Color.FromArgb(26, 255, 255, 255));

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private AppSettings _settings;
    private IntPtr _hwnd = IntPtr.Zero;

    public event Action? OpenMainRequested;
    public event Action? ModeOrPinChanged;
    public event Action? PositionSaved;
    public event Action? ToggleEnergySaverRequested;

    public DesktopWidgetWindow(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;
        ApplySettings(settings);
        Loaded += (_, _) =>
        {
            RestorePosition();
            ApplyZOrder();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        // Hide from Alt+Tab switcher
        int exStyle = GetWindowLong(_hwnd, GWL_EXSTYLE);
        SetWindowLong(_hwnd, GWL_EXSTYLE, exStyle | WS_EX_TOOLWINDOW);

        var src = HwndSource.FromHwnd(_hwnd);
        src?.AddHook(WndProc);
        ApplyZOrder();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // In Desktop-only mode, ALWAYS keep the widget at HWND_BOTTOM so it never pops over apps/games!
        if (msg == WM_WINDOWPOSCHANGING && !_settings.WidgetTopMost)
        {
            var wp = Marshal.PtrToStructure<WINDOWPOS>(lParam);
            wp.hwndInsertAfter = HWND_BOTTOM;
            Marshal.StructureToPtr(wp, lParam, false);
        }
        return IntPtr.Zero;
    }

    private void ApplyZOrder()
    {
        if (_hwnd == IntPtr.Zero) return;
        if (_settings.WidgetTopMost)
        {
            Topmost = true;
            SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
        else
        {
            Topmost = false;
            SetWindowPos(_hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
    }

    public void ApplySettings(AppSettings settings)
    {
        _settings = settings;
        Opacity = Math.Clamp(settings.WidgetOpacity, 0.35, 1.0);
        ExtendedPanel.Visibility = settings.WidgetMode == WidgetMode.Extended ? Visibility.Visible : Visibility.Collapsed;
        ToggleModeBtn.Content = settings.WidgetMode == WidgetMode.Extended ? "⤡" : "⤢";
        PinBtn.Background = settings.WidgetLockPosition ? BrushPinActive : BrushPinIdle;
        WidgetInLabel.Text = Services.Loc.T("WidgetIn");
        WidgetOutLabel.Text = Services.Loc.T("WidgetOut");
        WidgetGridLabel.Text = Services.Loc.T("WidgetGrid");
        WidgetPortsHeader.Text = Services.Loc.T("WidgetPortsHeader");
        EcoBtn.ToolTip = Services.Loc.T("WidgetEcoTooltip");
        ApplyZOrder();
    }

    public void UpdateEnergySaverVisual(bool active)
    {
        EcoBtn.Background = active ? BrushEcoActive : BrushPinIdle;
    }

    public void ResetPosition()
    {
        var work = SystemParameters.WorkArea;
        Left = work.Right - Math.Max(ActualWidth, 300) - 14;
        Top = work.Bottom - Math.Max(ActualHeight, 190) - 14;
        _settings.WidgetLeft = Left;
        _settings.WidgetTop = Top;
        PositionSaved?.Invoke();
    }

    private void RestorePosition()
    {
        var work = SystemParameters.WorkArea;
        if (_settings.WidgetLeft >= 0 && _settings.WidgetTop >= 0
            && _settings.WidgetLeft < SystemParameters.VirtualScreenWidth - 60
            && _settings.WidgetTop < SystemParameters.VirtualScreenHeight - 60)
        {
            Left = _settings.WidgetLeft;
            Top = _settings.WidgetTop;
        }
        else
        {
            Left = work.Right - ActualWidth - 14;
            Top = work.Bottom - ActualHeight - 14;
        }
    }

    public void UpdateTelemetry(TelemetrySnapshot snap, bool voltageProtectionActive = false, double protectionTriggerV = 0)
    {
        Gauge.Update(snap, _settings, compactFont: true);
        WidgetDeviceName.Text = string.IsNullOrWhiteSpace(snap.DeviceName) ? "UpsDeck" : snap.DeviceName;
        VoltProtBadge.Visibility = voltageProtectionActive ? Visibility.Visible : Visibility.Collapsed;
        VoltProtBadge.ToolTip = Services.Loc.T("VoltProtection");

        if (!snap.IsConnected)
        {
            StatusDot.Fill = BrushMuted;
            VoltProtBadge.Visibility = Visibility.Collapsed;
            InputWattsText.Text = "— W";
            OutputWattsText.Text = "— W";
            VoltageText.Text = "— V";
            FreqText.Text = "—";
            return;
        }

        StatusDot.Fill = voltageProtectionActive
            ? BrushRed
            : snap.FlowState switch
            {
                PowerFlowState.Bypass => BrushGreen,
                PowerFlowState.Charging => BrushBlue,
                PowerFlowState.Discharging => BrushAmber,
                _ => BrushMuted
            };

        CardBorder.BorderBrush = voltageProtectionActive
            ? BrushBorderVoltProt
            : (snap.FlowState == PowerFlowState.Discharging ? BrushBorderBatt : BrushBorderNormal);

        InputWattsText.Text = $"{snap.TotalInputWatts:F0} W";
        OutputWattsText.Text = $"{snap.TotalOutputWatts:F0} W";

        if (snap.GridVoltage >= 5.0)
        {
            VoltageText.Text = $"{snap.GridVoltage:F1} V";
            if (voltageProtectionActive)
            {
                FreqText.Text = Services.Loc.T("VoltProtectionShort");
                VoltageText.Foreground = BrushRed;
                VoltageCard.Background = BrushVoltLostBg;
            }
            else
            {
                FreqText.Text = snap.GridFrequencyHz > 0 ? $"{snap.GridFrequencyHz} Hz" : "AC";
                bool unstable = snap.GridVoltage < _settings.VoltageMinThreshold || snap.GridVoltage > _settings.VoltageMaxThreshold;
                VoltageText.Foreground = unstable ? BrushOrange : BrushGreen;
                VoltageCard.Background = unstable ? BrushVoltWarnBg : BrushVoltNormalBg;
            }
        }
        else if (voltageProtectionActive)
        {
            VoltageText.Text = protectionTriggerV >= 5.0 ? $"~{protectionTriggerV:F0} V" : "0 V";
            FreqText.Text = Services.Loc.T("VoltProtectionShort");
            VoltageText.Foreground = BrushRed;
            VoltageCard.Background = BrushVoltLostBg;
        }
        else
        {
            VoltageText.Text = "0 V";
            FreqText.Text = Services.Loc.T("WidgetNoGrid");
            VoltageText.Foreground = BrushRed;
            VoltageCard.Background = BrushVoltLostBg;
        }

        if (ExtendedPanel.Visibility == Visibility.Visible)
        {
            AcOutText.Text = $"{snap.AcOutputWatts:F1} W";
            UsbCOutText.Text = $"{snap.UsbCOutputWatts:F1} W";
            UsbAOutText.Text = $"{snap.UsbAOutputWatts:F1} W";
            DcOutText.Text = $"{snap.DcOutputWatts:F1} W";
            TempSummaryText.Text = $"{snap.TempInverterC}° / {snap.TempBatteryC}° / {snap.TempExtra1C}°C";
            SolarText.Text = snap.SolarDcInputWatts > 0.5 ? $"☀ {snap.SolarDcInputWatts:F0} W" : "";
        }
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_settings.WidgetLockPosition && e.ChangedButton == MouseButton.Left)
        {
            try
            {
                DragMove();
                // Save position ONCE after drag completes (no per-pixel JSON writes or UI rebuilds!)
                _settings.WidgetLeft = Left;
                _settings.WidgetTop = Top;
                PositionSaved?.Invoke();
                ApplyZOrder();
            }
            catch { }
        }
    }

    private void ToggleMode_Click(object sender, RoutedEventArgs e)
    {
        _settings.WidgetMode = _settings.WidgetMode == WidgetMode.Compact ? WidgetMode.Extended : WidgetMode.Compact;
        ApplySettings(_settings);
        ModeOrPinChanged?.Invoke();
    }

    private void Pin_Click(object sender, RoutedEventArgs e)
    {
        _settings.WidgetLockPosition = !_settings.WidgetLockPosition;
        ApplySettings(_settings);
        ModeOrPinChanged?.Invoke();
    }

    private void Eco_Click(object sender, RoutedEventArgs e)
    {
        ToggleEnergySaverRequested?.Invoke();
    }

    private void OpenMain_Click(object sender, RoutedEventArgs e)
    {
        OpenMainRequested?.Invoke();
    }
}
