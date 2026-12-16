using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using UpsDeck.Models;

namespace UpsDeck.UI;

/// <summary>
/// Gamer-safe, click-through, ZERO-focus-stealing notification overlay.
/// Uses Win32 WS_EX_NOACTIVATE | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_TOOLWINDOW
/// so mouse clicks and keyboard input ALWAYS pass straight through to fullscreen/borderless games.
/// </summary>
public partial class OsdNotificationWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_TOPMOST = 0x00000008;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int SW_SHOWNOACTIVATE = 4;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_SHOWWINDOW = 0x0040;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    private readonly DispatcherTimer _closeTimer;
    private readonly AlertSeverity _severity;

    public OsdNotificationWindow(string title, string subtitle, string badgeText, string icon, AlertSeverity severity, Color accentColor)
    {
        InitializeComponent();
        _severity = severity;

        TitleText.Text = title;
        SubtitleText.Text = subtitle;
        PercentPill.Text = badgeText;
        IconText.Text = icon;

        var accentBrush = new SolidColorBrush(accentColor);
        RootCard.BorderBrush = accentBrush;
        ProgressFill.Background = accentBrush;
        PercentPill.Foreground = accentBrush;
        BadgeCircle.Background = new SolidColorBrush(Color.FromArgb(55, accentColor.R, accentColor.G, accentColor.B));

        double durationSec = severity switch
        {
            AlertSeverity.Minimal => 4.0,
            AlertSeverity.Standard => 6.0,
            AlertSeverity.GamerOsd => 7.5,
            AlertSeverity.Hardcore => 10.0,
            _ => 5.0
        };

        if (severity == AlertSeverity.Minimal)
        {
            TagText.Text = Services.Loc.T("OsdTagMinimal");
            RootCard.Padding = new Thickness(12, 8, 12, 8);
            RootCard.BorderThickness = new Thickness(1);
            TitleText.FontSize = 13;
            SubtitleText.FontSize = 11;
            ProgressTrack.Visibility = Visibility.Collapsed;
        }
        else if (severity == AlertSeverity.Standard)
        {
            TagText.Text = Services.Loc.T("OsdTagStandard");
            RootCard.BorderThickness = new Thickness(1.5);
        }
        else if (severity == AlertSeverity.GamerOsd)
        {
            TagText.Text = Services.Loc.T("OsdTagOverlay");
            RootCard.Background = new SolidColorBrush(Color.FromArgb(242, 16, 20, 30));
            RootCard.BorderThickness = new Thickness(2.5);
            TitleText.FontSize = 16;
        }
        else // Critical Alarm
        {
            TagText.Text = Services.Loc.T("OsdTagCritical");
            TagText.Foreground = accentBrush;
            RootCard.Background = new SolidColorBrush(Color.FromArgb(250, 28, 12, 16));
            RootCard.BorderThickness = new Thickness(3.5);
            RootCard.Padding = new Thickness(22, 15, 22, 15);
            TitleText.FontSize = 18;
            SubtitleText.FontSize = 13;
        }

        _closeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(durationSec) };
        _closeTimer.Tick += (_, _) =>
        {
            _closeTimer.Stop();
            FadeOutAndClose();
        };

        Loaded += (_, _) =>
        {
            PositionWindow();
            StartAnimations(durationSec);
            _closeTimer.Start();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOPMOST | WS_EX_TOOLWINDOW);
    }

    public void ShowNoActivate()
    {
        var helper = new WindowInteropHelper(this);
        helper.EnsureHandle();
        Show();
        SetWindowPos(helper.Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        ShowWindow(helper.Handle, SW_SHOWNOACTIVATE);
    }

    private void PositionWindow()
    {
        var work = SystemParameters.WorkArea;
        if (_severity is AlertSeverity.GamerOsd or AlertSeverity.Hardcore)
        {
            // Top-center HUD overlay — clearly visible in games without blocking crosshair
            Left = (SystemParameters.PrimaryScreenWidth - ActualWidth) / 2.0;
            Top = 26;
        }
        else
        {
            // Bottom-right standard toast position
            Left = work.Right - ActualWidth - 10;
            Top = work.Bottom - ActualHeight - 10;
        }
    }

    private void StartAnimations(double durationSec)
    {
        Opacity = 0;
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));

        if (ProgressTrack.Visibility == Visibility.Visible)
        {
            double fullW = Math.Max(180, RootCard.ActualWidth - RootCard.Padding.Left - RootCard.Padding.Right - 4);
            ProgressFill.Width = fullW;
            ProgressFill.BeginAnimation(WidthProperty, new DoubleAnimation(fullW, 0, TimeSpan.FromSeconds(durationSec)));
        }

        if (_severity == AlertSeverity.Hardcore)
        {
            var pulse = new DoubleAnimation(1.0, 0.35, TimeSpan.FromMilliseconds(420))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever
            };
            RootCard.BorderBrush.BeginAnimation(Brush.OpacityProperty, pulse);
        }
    }

    private void FadeOutAndClose()
    {
        var fade = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(240));
        fade.Completed += (_, _) => Close();
        BeginAnimation(OpacityProperty, fade);
    }
}
