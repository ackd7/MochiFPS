using System;
using System.Windows;
using System.Windows.Media;

namespace MochiFPS.Controls;

/// <summary>
/// Ultra-low-overhead frametime sparkline rendered directly via DrawingContext for the in-game OSD
/// with subtle gradient area fill and 16.6ms baseline guide (MSI Afterburner / RTSS inspired).
/// </summary>
public sealed class MiniSparkline : FrameworkElement
{
    private double[] _values = Array.Empty<double>();
    private System.Windows.Media.Color _accentColor = System.Windows.Media.Color.FromRgb(52, 211, 153);

    public void Update(double[] frameTimesMs, System.Windows.Media.Color color)
    {
        _values = frameTimesMs ?? Array.Empty<double>();
        _accentColor = color;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 4 || h <= 4) return;

        // Subtle baseline guide
        var guidePen = new System.Windows.Media.Pen(
            new SolidColorBrush(System.Windows.Media.Color.FromArgb(34, 255, 255, 255)), 0.75)
        {
            DashStyle = DashStyles.Dash
        };
        guidePen.Freeze();
        dc.DrawLine(guidePen, new System.Windows.Point(0, h * 0.5), new System.Windows.Point(w, h * 0.5));

        if (_values.Length < 2) return;

        double maxVal = 33.3; // Baseline 30fps ceiling so 16.6ms sits cleanly in the middle
        for (int i = 0; i < _values.Length; i++)
        {
            if (_values[i] > maxVal) maxVal = _values[i];
        }
        maxVal = Math.Min(maxVal * 1.15, 100.0);

        var lineGeom = new StreamGeometry();
        var areaGeom = new StreamGeometry();

        using (var lineCtx = lineGeom.Open())
        using (var areaCtx = areaGeom.Open())
        {
            for (int i = 0; i < _values.Length; i++)
            {
                double x = w * (i / (double)(_values.Length - 1));
                double norm = Math.Clamp(_values[i] / maxVal, 0, 1);
                double y = h - 2 - (h - 4) * norm;
                var pt = new System.Windows.Point(x, y);
                if (i == 0)
                {
                    lineCtx.BeginFigure(pt, false, false);
                    areaCtx.BeginFigure(new System.Windows.Point(x, h), true, true);
                    areaCtx.LineTo(pt, false, false);
                }
                else
                {
                    lineCtx.LineTo(pt, true, true);
                    areaCtx.LineTo(pt, false, false);
                }
            }
            areaCtx.LineTo(new System.Windows.Point(w, h), false, false);
        }
        lineGeom.Freeze();
        areaGeom.Freeze();

        var fillBrush = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0),
            EndPoint = new System.Windows.Point(0, 1),
            GradientStops = new GradientStopCollection
            {
                new GradientStop(System.Windows.Media.Color.FromArgb(64, _accentColor.R, _accentColor.G, _accentColor.B), 0),
                new GradientStop(System.Windows.Media.Color.FromArgb(4, _accentColor.R, _accentColor.G, _accentColor.B), 1)
            }
        };
        fillBrush.Freeze();
        dc.DrawGeometry(fillBrush, null, areaGeom);

        var brush = new SolidColorBrush(_accentColor);
        brush.Freeze();
        var pen = new System.Windows.Media.Pen(brush, 1.5)
        {
            LineJoin = PenLineJoin.Round,
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        pen.Freeze();
        dc.DrawGeometry(null, pen, lineGeom);
    }
}
