using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using UpsDeck.Models;

namespace UpsDeck.UI;

/// <summary>
/// Clean custom vector circular battery gauge showing charge arc, flow state direction
/// (rising / falling / stable bypass), percentage, and remaining time.
/// Uses dirty-check caching to avoid redundant geometry/brush allocations.
/// </summary>
public sealed class CircularGaugeControl : UserControl
{
    private readonly Path _trackPath;
    private readonly Path _arcPath;
    private readonly TextBlock _pctText;
    private readonly TextBlock _flowText;
    private readonly TextBlock _subText;

    public double GaugeSize { get; set; } = 160;
    public double StrokeWidth { get; set; } = 11;

    private int _lastPct = -1;
    private PowerFlowState _lastState = PowerFlowState.Disconnected;
    private Color _lastColor = Color.FromRgb(34, 197, 94);
    private string _lastSub = "";
    private string _lastLang = "";
    private double _lastDrawnSize = -1;

    public CircularGaugeControl()
    {
        var grid = new Grid();

        _trackPath = new Path
        {
            Stroke = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
            StrokeThickness = StrokeWidth,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };

        _arcPath = new Path
        {
            Stroke = new SolidColorBrush(Color.FromRgb(34, 197, 94)),
            StrokeThickness = StrokeWidth,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };

        var center = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(14, 4, 14, 0)
        };

        _flowText = new TextBlock
        {
            Text = "● БАЙПАС",
            FontSize = 10,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153)),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 1)
        };

        _pctText = new TextBlock
        {
            Text = "—%",
            FontSize = 32,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            LineHeight = 32
        };

        _subText = new TextBlock
        {
            Text = "—",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 1, 0, 0)
        };

        center.Children.Add(_flowText);
        center.Children.Add(_pctText);
        center.Children.Add(_subText);

        grid.Children.Add(_trackPath);
        grid.Children.Add(_arcPath);
        grid.Children.Add(center);

        Content = grid;
        Loaded += (_, _) => RedrawArc(0, PowerFlowState.Disconnected, Color.FromRgb(148, 163, 184), force: true);
        SizeChanged += (_, _) => RedrawArc(Math.Max(0, _lastPct), _lastState, _lastColor, force: true);
    }

    public void Update(TelemetrySnapshot snap, AppSettings settings, bool compactFont = false)
    {
        var drawCol = TrayIconService.GetLevelColor(snap.ChargePercent, snap.IsConnected, settings);
        var wpfCol = Color.FromRgb(drawCol.R, drawCol.G, drawCol.B);

        if (snap.FlowState == PowerFlowState.Charging)
            wpfCol = Color.FromRgb(56, 189, 248);

        int pct = snap.IsConnected ? snap.ChargePercent : 0;
        var state = snap.FlowState;
        string sub = snap.IsConnected ? snap.FormattedRemainingTime : Services.Loc.T("NoUsb");
        string lang = Services.Loc.CurrentLang;

        // Dirty-check: skip redraw if nothing visually changed
        if (pct == _lastPct && state == _lastState && wpfCol == _lastColor && sub == _lastSub && lang == _lastLang)
            return;

        _lastSub = sub;
        _lastLang = lang;

        if (compactFont)
        {
            _flowText.FontSize = 8.5;
            _pctText.FontSize = 24;
            _pctText.LineHeight = 26;
            _subText.FontSize = 9.5;
        }
        else
        {
            _flowText.FontSize = 10.5;
            _pctText.FontSize = 36;
            _pctText.LineHeight = 38;
            _subText.FontSize = 12;
        }

        if (!snap.IsConnected)
        {
            _pctText.Text = "—%";
            _flowText.Text = compactFont ? Services.Loc.T("OfflineShort") : Services.Loc.T("OfflineLong");
            _flowText.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            _subText.Text = sub;
            RedrawArc(0, PowerFlowState.Disconnected, Color.FromRgb(100, 116, 139), force: false);
            return;
        }

        _pctText.Text = $"{pct}%";
        _subText.Text = sub;

        switch (state)
        {
            case PowerFlowState.Bypass:
                _flowText.Text = compactFont ? Services.Loc.T("GaugeBypassShort") : Services.Loc.T("GaugeBypassLong");
                _flowText.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
                break;
            case PowerFlowState.Charging:
                _flowText.Text = compactFont ? Services.Loc.T("GaugeChargingShort") : Services.Loc.T("GaugeChargingLong");
                _flowText.Foreground = new SolidColorBrush(Color.FromRgb(56, 189, 248));
                break;
            case PowerFlowState.Discharging:
                _flowText.Text = compactFont ? Services.Loc.T("GaugeBatteryShort") : Services.Loc.T("GaugeBatteryLong");
                _flowText.Foreground = new SolidColorBrush(wpfCol);
                break;
        }

        RedrawArc(pct, state, wpfCol, force: false);
    }

    private void RedrawArc(int pct, PowerFlowState state, Color color, bool force)
    {
        double size = ActualWidth > 20 ? Math.Min(ActualWidth, ActualHeight > 20 ? ActualHeight : ActualWidth) : GaugeSize;
        if (!force && pct == _lastPct && state == _lastState && color == _lastColor && Math.Abs(size - _lastDrawnSize) < 0.5)
            return;

        _lastPct = pct;
        _lastState = state;
        _lastColor = color;
        _lastDrawnSize = size;

        double stroke = size < 138 ? 8.5 : StrokeWidth;
        _trackPath.StrokeThickness = stroke;
        _arcPath.StrokeThickness = stroke;

        double r = (size - stroke) / 2.0 - 2;
        if (r <= 5) return;

        double cx = size / 2.0;
        double cy = size / 2.0;

        const double startDeg = 135.0;
        const double sweepMax = 270.0;

        _trackPath.Data = BuildArcGeometry(cx, cy, r, startDeg, sweepMax);

        double clamped = Math.Clamp(pct, 0, 100);
        if (clamped <= 0)
        {
            _arcPath.Data = null;
            return;
        }

        double sweep = sweepMax * (clamped / 100.0);
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        _arcPath.Stroke = brush;
        _arcPath.Data = BuildArcGeometry(cx, cy, r, startDeg, sweep);
    }

    private static Geometry BuildArcGeometry(double cx, double cy, double r, double startAngleDeg, double sweepAngleDeg)
    {
        if (sweepAngleDeg >= 359.9) sweepAngleDeg = 359.9;
        double startRad = startAngleDeg * Math.PI / 180.0;
        double endRad = (startAngleDeg + sweepAngleDeg) * Math.PI / 180.0;

        Point startPt = new(cx + r * Math.Cos(startRad), cy + r * Math.Sin(startRad));
        Point endPt = new(cx + r * Math.Cos(endRad), cy + r * Math.Sin(endRad));

        var fig = new PathFigure { StartPoint = startPt, IsClosed = false };
        fig.Segments.Add(new ArcSegment
        {
            Point = endPt,
            Size = new Size(r, r),
            IsLargeArc = sweepAngleDeg > 180.0,
            SweepDirection = SweepDirection.Clockwise
        });

        var geo = new PathGeometry();
        geo.Figures.Add(fig);
        geo.Freeze();
        return geo;
    }
}
