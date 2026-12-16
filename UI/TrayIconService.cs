using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using UpsDeck.Models;
using UpsDeck.Services;

namespace UpsDeck.UI;

public sealed class TrayIconService : IDisposable
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    private const int SM_CXSMICON = 49;

    private readonly NotifyIcon _notifyIcon;
    private IntPtr _currentHIcon = IntPtr.Zero;
    private Icon? _currentManagedIcon;
    private string _lastRenderKey = "";
    private string _lastTooltip = "";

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
        RebuildMenu();
    }

    public TrayIconService()
    {
        _notifyIcon = new NotifyIcon
        {
            Visible = true,
            Text = "UpsDeck"
        };

        RebuildMenu();

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                OpenMainRequested?.Invoke();
        };
    }

    public void RebuildMenu()
    {
        var oldMenu = _notifyIcon.ContextMenuStrip;
        var menu = new ContextMenuStrip();
        menu.Items.Add(Loc.T("MenuOpen"), null, (_, _) => OpenMainRequested?.Invoke());
        menu.Items.Add(new ToolStripSeparator());
        var profMenu = new ToolStripMenuItem($"{Loc.T("MenuProfileSub")}: {AlertEngine.GetProfileShortName(_activeProfile)}");
        foreach (PowerProfileId pid in Enum.GetValues<PowerProfileId>())
        {
            var id = pid;
            var item = new ToolStripMenuItem(AlertEngine.GetProfileName(id), null, (_, _) => ProfileSelectedRequested?.Invoke(id))
            {
                Checked = _activeProfile == id
            };
            profMenu.DropDownItems.Add(item);
        }
        if (_isManualOverride)
        {
            profMenu.DropDownItems.Add(new ToolStripSeparator());
            profMenu.DropDownItems.Add(Loc.T("MenuEnergySaverAuto"), null, (_, _) => ResetAutoEnergySaverRequested?.Invoke());
        }
        menu.Items.Add(profMenu);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Loc.T("MenuWidgetCompact"), null, (_, _) => WidgetModeRequested?.Invoke(true, WidgetMode.Compact));
        menu.Items.Add(Loc.T("MenuWidgetExtended"), null, (_, _) => WidgetModeRequested?.Invoke(true, WidgetMode.Extended));
        menu.Items.Add(Loc.T("MenuWidgetHide"), null, (_, _) => WidgetModeRequested?.Invoke(false, WidgetMode.Compact));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Loc.T("MenuSettings"), null, (_, _) => OpenSettingsRequested?.Invoke());
        menu.Items.Add(Loc.T("MenuExit"), null, (_, _) => ExitRequested?.Invoke());
        _notifyIcon.ContextMenuStrip = menu;
        oldMenu?.Dispose();
    }

    public void SetVisible(bool visible)
    {
        if (_notifyIcon.Visible != visible)
            _notifyIcon.Visible = visible;
    }

    public void Update(TelemetrySnapshot snap, AppSettings settings)
    {
        bool shouldShow = !(settings.TaskbarBarEnabled && settings.HideTrayIconWhenTaskbarBarActive);
        SetVisible(shouldShow);
        if (!shouldShow) return;

        string renderKey = $"{snap.IsConnected}|{snap.ChargePercent}|{snap.FlowState}|{settings.TrayGreenMinPercent}|{settings.TrayYellowMinPercent}|{settings.TrayShowPercentText}|{settings.TrayShowPowerBadge}";
        if (renderKey != _lastRenderKey)
        {
            _lastRenderKey = renderKey;
            int iconSize = Math.Clamp(GetSystemMetrics(SM_CXSMICON), 16, 48);
            using var bmp = RenderTrayBitmap(snap, settings, Math.Max(32, iconSize));
            IntPtr newHIcon = bmp.GetHicon();
            var newIcon = Icon.FromHandle(newHIcon);

            var oldHIcon = _currentHIcon;
            var oldManaged = _currentManagedIcon;

            _currentHIcon = newHIcon;
            _currentManagedIcon = newIcon;
            _notifyIcon.Icon = newIcon;

            oldManaged?.Dispose();
            if (oldHIcon != IntPtr.Zero)
                DestroyIcon(oldHIcon);
        }

        string devName = string.IsNullOrWhiteSpace(snap.DeviceName) ? "UpsDeck" : snap.DeviceName;
        string tip;
        if (!snap.IsConnected)
        {
            tip = $"{devName}\n{Loc.T("Offline")}";
        }
        else
        {
            string volt = snap.GridVoltage > 50 ? $"{snap.GridVoltage:F0}V" : "0V";
            tip = $"{devName}: {snap.ChargePercent}% ({snap.FlowStateLabel})\n{Loc.T("WidgetOut")}: {snap.TotalOutputWatts:F0}W • {volt}";
        }
        if (tip.Length > 63) tip = tip[..63];
        if (tip != _lastTooltip)
        {
            _lastTooltip = tip;
            _notifyIcon.Text = tip;
        }
    }

    public static Color GetLevelColor(int pct, bool connected, AppSettings settings)
    {
        if (!connected) return Color.FromArgb(148, 163, 184);
        if (pct >= settings.TrayGreenMinPercent) return Color.FromArgb(34, 197, 94);
        if (pct >= settings.TrayYellowMinPercent) return Color.FromArgb(250, 204, 21);
        return Color.FromArgb(239, 68, 68);
    }

    public static Bitmap RenderTrayBitmap(TelemetrySnapshot snap, AppSettings settings, int size = 32)
    {
        var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.Transparent);

        float s = size / 32f;
        var fillCol = GetLevelColor(snap.ChargePercent, snap.IsConnected, settings);
        var state = snap.FlowState;

        // MODE A: Numeric percentage tray icon — clean large digits + bottom level bar, ZERO plug overlap!
        if (settings.TrayShowPercentText && snap.IsConnected)
        {
            // Dark rounded tile
            using (var bg = new SolidBrush(Color.FromArgb(245, 14, 20, 34)))
                FillRoundedRect(g, bg, 0.5f * s, 1.5f * s, 31.0f * s, 29.0f * s, 5.0f * s);

            // Subtle colored border indicating AC vs Battery
            Color rimCol = state == PowerFlowState.Charging
                ? Color.FromArgb(255, 56, 189, 248)
                : (state == PowerFlowState.Bypass ? Color.FromArgb(220, 34, 197, 94) : fillCol);
            using (var rim = new Pen(rimCol, 2.0f * s))
                DrawRoundedRect(g, rim, 1.0f * s, 2.0f * s, 30.0f * s, 28.0f * s, 4.5f * s);

            // Crisp centered percentage digits (never overlapped by plug!)
            string txt = snap.ChargePercent >= 100 ? "100" : snap.ChargePercent.ToString();
            float fontSize = snap.ChargePercent >= 100 ? 14.5f * s : 18.0f * s;
            using var font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel);
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            using var textBrush = new SolidBrush(Color.White);
            g.DrawString(txt, font, textBrush, new RectangleF(0, 2.0f * s, 32f * s, 21.0f * s), sf);

            // Bottom proportional charge bar
            float barX = 4.0f * s;
            float barY = 23.5f * s;
            float barW = 24.0f * s;
            float barH = 4.0f * s;
            using (var track = new SolidBrush(Color.FromArgb(65, 255, 255, 255)))
                FillRoundedRect(g, track, barX, barY, barW, barH, 1.5f * s);
            float fillW = Math.Max(3.0f * s, barW * (Math.Clamp(snap.ChargePercent, 0, 100) / 100f));
            using (var fill = new SolidBrush(fillCol))
                FillRoundedRect(g, fill, barX, barY, fillW, barH, 1.5f * s);

            return bmp;
        }

        // MODE B: Clean graphical battery bar + power source badge (no text overlap)
        float bodyX = 0.5f * s;
        float bodyY = 4.0f * s;
        float bodyW = 27.6f * s;
        float bodyH = 24.0f * s;

        using (var nubBrush = new SolidBrush(Color.FromArgb(255, 248, 250, 252)))
            FillRoundedRect(g, nubBrush, bodyX + bodyW + 0.4f * s, bodyY + 6.5f * s, 3.2f * s, 11.0f * s, 1.4f * s);

        using (var bgBrush = new SolidBrush(Color.FromArgb(240, 10, 15, 26)))
            FillRoundedRect(g, bgBrush, bodyX, bodyY, bodyW, bodyH, 3.8f * s);

        if (snap.IsConnected)
        {
            float pad = 3.2f * s;
            float innerW = bodyW - pad * 2f;
            float innerH = bodyH - pad * 2f;
            float pctFrac = Math.Clamp(snap.ChargePercent, 0, 100) / 100f;
            float fillW = Math.Max(3.0f * s, innerW * pctFrac);

            using var fillBrush = new SolidBrush(fillCol);
            FillRoundedRect(g, fillBrush, bodyX + pad, bodyY + pad, fillW, innerH, 1.8f * s);
        }
        else
        {
            using var xPen = new Pen(Color.FromArgb(220, 148, 163, 184), 2.6f * s);
            g.DrawLine(xPen, 10.0f * s, 11.5f * s, 18.5f * s, 20.5f * s);
            g.DrawLine(xPen, 18.5f * s, 11.5f * s, 10.0f * s, 20.5f * s);
        }

        Color borderCol = snap.IsConnected
            ? Color.FromArgb(255, 248, 250, 252)
            : Color.FromArgb(190, 148, 163, 184);
        using (var borderPen = new Pen(borderCol, 2.4f * s))
            DrawRoundedRect(g, borderPen, bodyX + 0.6f * s, bodyY + 0.6f * s, bodyW - 1.2f * s, bodyH - 1.2f * s, 3.6f * s);

        if (settings.TrayShowPowerBadge && snap.IsConnected)
        {
            if (state == PowerFlowState.Charging)
            {
                PointF[] bolt =
                {
                    new(15.5f * s, 2.5f * s),
                    new(8.2f * s, 16.8f * s),
                    new(14.2f * s, 16.8f * s),
                    new(12.0f * s, 29.5f * s),
                    new(21.4f * s, 14.0f * s),
                    new(15.2f * s, 14.0f * s)
                };
                using var haloPen = new Pen(Color.FromArgb(250, 8, 12, 22), 3.6f * s) { LineJoin = LineJoin.Round };
                g.DrawPolygon(haloPen, bolt);
                using var boltBrush = new SolidBrush(Color.White);
                g.FillPolygon(boltBrush, bolt);
            }
            else if (state == PowerFlowState.Bypass)
            {
                using var haloBrush = new SolidBrush(Color.FromArgb(250, 8, 12, 22));
                FillRoundedRect(g, haloBrush, 0.0f * s, 6.2f * s, 13.6f * s, 24.4f * s, 3.6f * s);

                using var plugBrush = new SolidBrush(Color.White);
                g.FillRectangle(plugBrush, 2.8f * s, 8.0f * s, 2.6f * s, 5.6f * s);
                g.FillRectangle(plugBrush, 8.2f * s, 8.0f * s, 2.6f * s, 5.6f * s);
                FillRoundedRect(g, plugBrush, 1.4f * s, 13.4f * s, 10.8f * s, 8.0f * s, 2.8f * s);
                g.FillRectangle(plugBrush, 5.4f * s, 21.2f * s, 2.8f * s, 7.6f * s);
            }
        }

        return bmp;
    }

    private static GraphicsPath CreateRoundedRectPath(float x, float y, float w, float h, float r)
    {
        float d = Math.Min(r * 2, Math.Min(w, h));
        var path = new GraphicsPath();
        path.AddArc(x, y, d, d, 180, 90);
        path.AddArc(x + w - d, y, d, d, 270, 90);
        path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        path.AddArc(x, y + h - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static void FillRoundedRect(Graphics g, Brush brush, float x, float y, float w, float h, float r)
    {
        using var path = CreateRoundedRectPath(x, y, w, h, r);
        g.FillPath(brush, path);
    }

    private static void DrawRoundedRect(Graphics g, Pen pen, float x, float y, float w, float h, float r)
    {
        using var path = CreateRoundedRectPath(x, y, w, h, r);
        g.DrawPath(pen, path);
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _currentManagedIcon?.Dispose();
        _currentManagedIcon = null;
        if (_currentHIcon != IntPtr.Zero)
        {
            DestroyIcon(_currentHIcon);
            _currentHIcon = IntPtr.Zero;
        }
    }
}
