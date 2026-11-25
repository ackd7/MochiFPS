using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace MochiFPS.Controls;

public sealed class ChartSeriesData
{
    public string Name { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public System.Windows.Media.Color StrokeColor { get; set; } = System.Windows.Media.Color.FromRgb(52, 130, 255);
    public List<double> Values { get; set; } = new();
}

/// <summary>
/// Ultra-lightweight, zero-dependency Liquid Glass spline chart with gradient area fills
/// and interactive hover cursor.
/// </summary>
public sealed class LiquidChart : FrameworkElement
{
    private List<ChartSeriesData> _series = new();
    private List<string> _xLabels = new();
    private double? _hoverX;

    public LiquidChart()
    {
        SnapsToDevicePixels = false;
        MouseMove += OnMouseMove;
        MouseLeave += (_, _) =>
        {
            _hoverX = null;
            InvalidateVisual();
        };
    }

    public void SetData(List<ChartSeriesData> series, List<string>? xLabels = null)
    {
        _series = series ?? new List<ChartSeriesData>();
        _xLabels = xLabels ?? new List<string>();
        InvalidateVisual();
    }

    private void OnMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _hoverX = e.GetPosition(this).X;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        double h = ActualHeight;
        if (w < 40 || h < 40) return;

        // Transparent hit-test surface
        dc.DrawRectangle(System.Windows.Media.Brushes.Transparent, null, new Rect(0, 0, w, h));

        const double padLeft = 44;
        const double padRight = 14;
        const double padTop = 16;
        const double padBottom = 26;

        double plotW = Math.Max(10, w - padLeft - padRight);
        double plotH = Math.Max(10, h - padTop - padBottom);

        int maxCount = _series.Count > 0 ? _series.Max(s => s.Values.Count) : 0;
        if (maxCount < 2)
        {
            DrawCenteredEmptyState(dc, w, h, "等待采集数据...");
            return;
        }

        double maxVal = _series.SelectMany(s => s.Values).DefaultIfEmpty(10).Max();
        double minVal = 0;
        if (maxVal <= 1) maxVal = 10;
        maxVal *= 1.12; // Headroom

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var typeface = new Typeface(new System.Windows.Media.FontFamily("Segoe UI Variable, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var gridPen = new System.Windows.Media.Pen(new SolidColorBrush(System.Windows.Media.Color.FromArgb(26, 255, 255, 255)), 1);
        gridPen.Freeze();
        var labelBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(145, 226, 232, 240));
        labelBrush.Freeze();

        // Horizontal gridlines & Y-axis labels
        const int gridLines = 4;
        for (int i = 0; i <= gridLines; i++)
        {
            double frac = i / (double)gridLines;
            double y = padTop + plotH * (1.0 - frac);
            dc.DrawLine(gridPen, new System.Windows.Point(padLeft, y), new System.Windows.Point(padLeft + plotW, y));

            double val = minVal + (maxVal - minVal) * frac;
            var ft = new FormattedText(
                val >= 100 ? $"{val:F0}" : $"{val:F1}",
                CultureInfo.CurrentCulture,
                System.Windows.FlowDirection.LeftToRight,
                typeface,
                10.5,
                labelBrush,
                dpi);
            dc.DrawText(ft, new System.Windows.Point(padLeft - ft.Width - 8, y - ft.Height / 2));
        }

        // X-axis start/mid/end labels
        if (_xLabels.Count >= 2)
        {
            int[] indices = { 0, _xLabels.Count / 2, _xLabels.Count - 1 };
            foreach (int idx in indices.Distinct())
            {
                double x = padLeft + plotW * (idx / (double)Math.Max(1, _xLabels.Count - 1));
                var ft = new FormattedText(_xLabels[idx], CultureInfo.CurrentCulture, System.Windows.FlowDirection.LeftToRight, typeface, 10, labelBrush, dpi);
                double tx = Math.Clamp(x - ft.Width / 2, padLeft, padLeft + plotW - ft.Width);
                dc.DrawText(ft, new System.Windows.Point(tx, padTop + plotH + 7));
            }
        }

        // Draw each series with smooth curve + gradient area fill
        foreach (var series in _series)
        {
            if (series.Values.Count < 2) continue;

            var pts = new List<System.Windows.Point>(series.Values.Count);
            for (int i = 0; i < series.Values.Count; i++)
            {
                double x = padLeft + plotW * (i / (double)(series.Values.Count - 1));
                double norm = Math.Clamp((series.Values[i] - minVal) / (maxVal - minVal), 0, 1);
                double y = padTop + plotH * (1.0 - norm);
                pts.Add(new System.Windows.Point(x, y));
            }

            // Area fill geometry
            var areaGeom = new StreamGeometry();
            using (var ctx = areaGeom.Open())
            {
                ctx.BeginFigure(new System.Windows.Point(pts[0].X, padTop + plotH), true, true);
                ctx.LineTo(pts[0], false, false);
                AppendSmoothCurve(ctx, pts);
                ctx.LineTo(new System.Windows.Point(pts[^1].X, padTop + plotH), false, false);
            }
            areaGeom.Freeze();

            var fillBrush = new LinearGradientBrush
            {
                StartPoint = new System.Windows.Point(0, 0),
                EndPoint = new System.Windows.Point(0, 1),
                GradientStops = new GradientStopCollection
                {
                    new GradientStop(System.Windows.Media.Color.FromArgb(80, series.StrokeColor.R, series.StrokeColor.G, series.StrokeColor.B), 0),
                    new GradientStop(System.Windows.Media.Color.FromArgb(5, series.StrokeColor.R, series.StrokeColor.G, series.StrokeColor.B), 1)
                }
            };
            fillBrush.Freeze();
            dc.DrawGeometry(fillBrush, null, areaGeom);

            // Stroke line geometry
            var lineGeom = new StreamGeometry();
            using (var ctx = lineGeom.Open())
            {
                ctx.BeginFigure(pts[0], false, false);
                AppendSmoothCurve(ctx, pts);
            }
            lineGeom.Freeze();

            var strokeBrush = new SolidColorBrush(series.StrokeColor);
            strokeBrush.Freeze();
            var strokePen = new System.Windows.Media.Pen(strokeBrush, 2.2)
            {
                LineJoin = PenLineJoin.Round,
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            strokePen.Freeze();
            dc.DrawGeometry(null, strokePen, lineGeom);
        }

        // Hover crosshair & floating glass tooltip
        if (_hoverX.HasValue && _hoverX.Value >= padLeft && _hoverX.Value <= padLeft + plotW)
        {
            double frac = (_hoverX.Value - padLeft) / plotW;
            int idx = Math.Clamp((int)Math.Round(frac * (maxCount - 1)), 0, maxCount - 1);
            double cx = padLeft + plotW * (idx / (double)(maxCount - 1));

            var hoverPen = new System.Windows.Media.Pen(new SolidColorBrush(System.Windows.Media.Color.FromArgb(110, 255, 255, 255)), 1)
            {
                DashStyle = DashStyles.Dash
            };
            hoverPen.Freeze();
            dc.DrawLine(hoverPen, new System.Windows.Point(cx, padTop), new System.Windows.Point(cx, padTop + plotH));

            var lines = new List<string>();
            if (idx < _xLabels.Count) lines.Add(_xLabels[idx]);

            foreach (var series in _series)
            {
                if (idx >= series.Values.Count) continue;
                double val = series.Values[idx];
                double norm = Math.Clamp((val - minVal) / (maxVal - minVal), 0, 1);
                double cy = padTop + plotH * (1.0 - norm);

                var dotBrush = new SolidColorBrush(series.StrokeColor);
                dotBrush.Freeze();
                dc.DrawEllipse(dotBrush, new System.Windows.Media.Pen(System.Windows.Media.Brushes.White, 1.5), new System.Windows.Point(cx, cy), 4.2, 4.2);

                lines.Add($"{series.Name}: {val:F1} {series.Unit}");
            }

            if (lines.Count > 0)
            {
                string tip = string.Join("\n", lines);
                var tipText = new FormattedText(tip, CultureInfo.CurrentCulture, System.Windows.FlowDirection.LeftToRight, typeface, 11, System.Windows.Media.Brushes.White, dpi);
                double boxW = tipText.Width + 18;
                double boxH = tipText.Height + 12;
                double boxX = cx + 12 + boxW > padLeft + plotW ? cx - boxW - 12 : cx + 12;
                double boxY = padTop + 4;

                var boxBg = new SolidColorBrush(System.Windows.Media.Color.FromArgb(220, 18, 22, 31));
                boxBg.Freeze();
                var boxPen = new System.Windows.Media.Pen(new SolidColorBrush(System.Windows.Media.Color.FromArgb(75, 255, 255, 255)), 1);
                boxPen.Freeze();

                dc.DrawRoundedRectangle(boxBg, boxPen, new Rect(boxX, boxY, boxW, boxH), 10, 10);
                dc.DrawText(tipText, new System.Windows.Point(boxX + 9, boxY + 6));
            }
        }
    }

    private static void AppendSmoothCurve(StreamGeometryContext ctx, List<System.Windows.Point> pts)
    {
        for (int i = 0; i < pts.Count - 1; i++)
        {
            var p0 = pts[i];
            var p1 = pts[i + 1];
            double midX = (p0.X + p1.X) * 0.5;
            ctx.BezierTo(
                new System.Windows.Point(midX, p0.Y),
                new System.Windows.Point(midX, p1.Y),
                p1, true, true);
        }
    }

    private void DrawCenteredEmptyState(DrawingContext dc, double w, double h, string text)
    {
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var typeface = new Typeface("Segoe UI Variable, Microsoft YaHei UI");
        var brush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(130, 203, 213, 225));
        brush.Freeze();
        var ft = new FormattedText(text, CultureInfo.CurrentCulture, System.Windows.FlowDirection.LeftToRight, typeface, 12.5, brush, dpi);
        dc.DrawText(ft, new System.Windows.Point((w - ft.Width) / 2, (h - ft.Height) / 2));
    }
}
