using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using UpsDeck.Services;

namespace UpsDeck.UI;

/// <summary>
/// Task-Manager style right-aligned scrolling live area/line chart.
/// Uses a fixed time window (60 slots) growing smoothly from right to left so 1–3 initial
/// points never stretch into a misleading full-width diagonal slope.
/// </summary>
public sealed class SparklineChartControl : UserControl
{
    private const int WindowSlots = 60;

    private readonly Canvas _canvas;
    private readonly Line[] _gridLines;
    private readonly Polyline _line;
    private readonly Polygon _fill;
    private readonly Ellipse _latestDot;
    private readonly TextBlock _titleText;
    private readonly TextBlock _rangeText;

    private List<double> _values = new();
    private Color _color = Color.FromRgb(56, 189, 248);
    private string _unit = "W";
    private double _minSpan = 50.0;
    private bool _floorAtZero = true;

    public SparklineChartControl()
    {
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var hdr = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        _titleText = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)) };
        _rangeText = new TextBlock { FontSize = 10.5, Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)), HorizontalAlignment = HorizontalAlignment.Right };
        hdr.Children.Add(_titleText);
        hdr.Children.Add(_rangeText);
        Grid.SetRow(hdr, 0);

        _canvas = new Canvas { ClipToBounds = true, MinHeight = 62 };

        _gridLines = new Line[3];
        var gridBrush = new SolidColorBrush(Color.FromArgb(22, 255, 255, 255));
        gridBrush.Freeze();
        for (int i = 0; i < 3; i++)
        {
            _gridLines[i] = new Line { Stroke = gridBrush, StrokeThickness = 1 };
            _canvas.Children.Add(_gridLines[i]);
        }

        _fill = new Polygon();
        _line = new Polyline { StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
        _latestDot = new Ellipse { Width = 6, Height = 6, Visibility = Visibility.Collapsed };

        _canvas.Children.Add(_fill);
        _canvas.Children.Add(_line);
        _canvas.Children.Add(_latestDot);
        Grid.SetRow(_canvas, 1);

        grid.Children.Add(hdr);
        grid.Children.Add(_canvas);
        Content = grid;

        SizeChanged += (_, _) => Redraw();
    }

    public void Configure(string title, string unit, Color color, double minSpan = 50.0, bool floorAtZero = true)
    {
        _titleText.Text = title;
        _unit = unit;
        _color = color;
        _minSpan = minSpan;
        _floorAtZero = floorAtZero;

        var stroke = new SolidColorBrush(color);
        stroke.Freeze();
        _line.Stroke = stroke;
        _latestDot.Fill = stroke;

        var fill = new LinearGradientBrush(
            Color.FromArgb(75, color.R, color.G, color.B),
            Color.FromArgb(4, color.R, color.G, color.B),
            90);
        fill.Freeze();
        _fill.Fill = fill;
    }

    public void SetTitle(string title) => _titleText.Text = title;

    public void SetValues(IReadOnlyList<double> values)
    {
        // Keep only the latest WindowSlots samples
        if (values.Count > WindowSlots)
            _values = values.Skip(values.Count - WindowSlots).ToList();
        else
            _values = values.ToList();
        Redraw();
    }

    private void Redraw()
    {
        double w = _canvas.ActualWidth;
        double h = _canvas.ActualHeight;
        if (w < 10 || h < 10) return;

        // Draw subtle horizontal reference gridlines at 25%, 50%, 75%
        for (int i = 0; i < 3; i++)
        {
            double gy = h * (i + 1) / 4.0;
            _gridLines[i].X1 = 0;
            _gridLines[i].X2 = w;
            _gridLines[i].Y1 = gy;
            _gridLines[i].Y2 = gy;
        }

        if (_values.Count == 0)
        {
            _line.Points = new PointCollection();
            _fill.Points = new PointCollection();
            _latestDot.Visibility = Visibility.Collapsed;
            _rangeText.Text = Loc.T("ChartCollecting");
            return;
        }

        double dataMin = _values.Min();
        double dataMax = _values.Max();
        double min, max;

        if (_floorAtZero)
        {
            // Power chart: realistic headroom & never exaggerates tiny 2W ripples into huge cliffs
            min = Math.Max(0, dataMin - Math.Max(20, (dataMax - dataMin) * 0.2));
            max = dataMax + Math.Max(20, (dataMax - dataMin) * 0.2);
            if (max - min < _minSpan)
            {
                double mid = (min + max) / 2.0;
                min = Math.Max(0, mid - _minSpan / 2.0);
                max = min + _minSpan;
            }
        }
        else
        {
            // Voltage chart: centered realistic band (at least +/- 12V) so 1V jitter stays calm & real sags show clearly
            double mid = (dataMin + dataMax) / 2.0;
            double half = Math.Max(_minSpan / 2.0, (dataMax - dataMin) * 0.65);
            min = Math.Max(0, mid - half);
            max = mid + half;
        }

        _rangeText.Text = _values.Count == 1
            ? $"{_values[0]:F1} {_unit}"
            : Loc.F("ChartRange", dataMin, dataMax, _unit);

        double stepX = w / (WindowSlots - 1);
        int count = _values.Count;
        // Anchor newest sample to right edge (w - 3)
        double rightX = w - 3;

        var linePts = new PointCollection(count + 1);
        var fillPts = new PointCollection(count + 3);

        double MapY(double val)
        {
            double norm = Math.Clamp((val - min) / Math.Max(0.1, max - min), 0, 1);
            return h - 4 - norm * (h - 8);
        }

        if (count == 1)
        {
            // Single point: draw a neat short baseline segment on the right + live dot
            double y = MapY(_values[0]);
            double x0 = Math.Max(0, rightX - stepX * 2);
            linePts.Add(new Point(x0, y));
            linePts.Add(new Point(rightX, y));
            fillPts.Add(new Point(x0, h));
            fillPts.Add(new Point(x0, y));
            fillPts.Add(new Point(rightX, y));
            fillPts.Add(new Point(rightX, h));
        }
        else
        {
            double firstX = rightX - (count - 1) * stepX;
            fillPts.Add(new Point(firstX, h));
            for (int i = 0; i < count; i++)
            {
                double x = rightX - (count - 1 - i) * stepX;
                double y = MapY(_values[i]);
                var pt = new Point(x, y);
                linePts.Add(pt);
                fillPts.Add(pt);
            }
            fillPts.Add(new Point(rightX, h));
        }

        _line.Points = linePts;
        _fill.Points = fillPts;

        double lastY = MapY(_values[^1]);
        Canvas.SetLeft(_latestDot, rightX - 3);
        Canvas.SetTop(_latestDot, lastY - 3);
        _latestDot.Visibility = Visibility.Visible;
    }
}
