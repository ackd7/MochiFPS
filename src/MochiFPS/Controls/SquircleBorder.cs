using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MochiFPS.Controls;

/// <summary>
/// A lightweight WPF Decorator implementing G2 continuous corners (squircle curvature)
/// and Liquid Glass specular rim lighting inspired by feice11/mochi-compose and miuix.
/// </summary>
public sealed class SquircleBorder : Decorator
{
    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(double), typeof(SquircleBorder),
            new FrameworkPropertyMetadata(20.0, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty BackgroundProperty =
        DependencyProperty.Register(nameof(Background), typeof(System.Windows.Media.Brush), typeof(SquircleBorder),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BorderBrushProperty =
        DependencyProperty.Register(nameof(BorderBrush), typeof(System.Windows.Media.Brush), typeof(SquircleBorder),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BorderThicknessProperty =
        DependencyProperty.Register(nameof(BorderThickness), typeof(double), typeof(SquircleBorder),
            new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty PaddingProperty =
        DependencyProperty.Register(nameof(Padding), typeof(Thickness), typeof(SquircleBorder),
            new FrameworkPropertyMetadata(new Thickness(0), FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty EnableSpecularRimProperty =
        DependencyProperty.Register(nameof(EnableSpecularRim), typeof(bool), typeof(SquircleBorder),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public double CornerRadius
    {
        get => (double)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public System.Windows.Media.Brush? Background
    {
        get => (System.Windows.Media.Brush?)GetValue(BackgroundProperty);
        set => SetValue(BackgroundProperty, value);
    }

    public System.Windows.Media.Brush? BorderBrush
    {
        get => (System.Windows.Media.Brush?)GetValue(BorderBrushProperty);
        set => SetValue(BorderBrushProperty, value);
    }

    public double BorderThickness
    {
        get => (double)GetValue(BorderThicknessProperty);
        set => SetValue(BorderThicknessProperty, value);
    }

    public Thickness Padding
    {
        get => (Thickness)GetValue(PaddingProperty);
        set => SetValue(PaddingProperty, value);
    }

    public bool EnableSpecularRim
    {
        get => (bool)GetValue(EnableSpecularRimProperty);
        set => SetValue(EnableSpecularRimProperty, value);
    }

    protected override System.Windows.Size MeasureOverride(System.Windows.Size constraint)
    {
        var pad = Padding;
        double padW = pad.Left + pad.Right;
        double padH = pad.Top + pad.Bottom;

        if (Child == null)
            return new System.Windows.Size(padW, padH);

        var childConstraint = new System.Windows.Size(
            Math.Max(0, constraint.Width - padW),
            Math.Max(0, constraint.Height - padH));

        Child.Measure(childConstraint);
        return new System.Windows.Size(
            Child.DesiredSize.Width + padW,
            Child.DesiredSize.Height + padH);
    }

    protected override System.Windows.Size ArrangeOverride(System.Windows.Size arrangeSize)
    {
        var pad = Padding;
        if (Child != null)
        {
            var rect = new Rect(
                pad.Left,
                pad.Top,
                Math.Max(0, arrangeSize.Width - pad.Left - pad.Right),
                Math.Max(0, arrangeSize.Height - pad.Top - pad.Bottom));
            Child.Arrange(rect);
        }

        if (arrangeSize.Width > 0 && arrangeSize.Height > 0)
        {
            Clip = BuildSquircleGeometry(arrangeSize.Width, arrangeSize.Height, CornerRadius);
        }

        return arrangeSize;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 0 || h <= 0) return;

        var geom = BuildSquircleGeometry(w, h, CornerRadius);

        if (Background != null)
        {
            dc.DrawGeometry(Background, null, geom);
        }

        // Liquid Glass specular top-left rim highlight & subtle inner refraction sheen
        if (EnableSpecularRim)
        {
            var topSheen = new LinearGradientBrush
            {
                StartPoint = new System.Windows.Point(0, 0),
                EndPoint = new System.Windows.Point(0, 1),
                GradientStops = new GradientStopCollection
                {
                    new GradientStop(System.Windows.Media.Color.FromArgb(20, 255, 255, 255), 0.0),
                    new GradientStop(System.Windows.Media.Color.FromArgb(0, 255, 255, 255), 0.28)
                }
            };
            topSheen.Freeze();
            dc.DrawGeometry(topSheen, null, geom);

            var specularBrush = new LinearGradientBrush
            {
                StartPoint = new System.Windows.Point(0, 0),
                EndPoint = new System.Windows.Point(1, 1),
                GradientStops = new GradientStopCollection
                {
                    new GradientStop(System.Windows.Media.Color.FromArgb(105, 255, 255, 255), 0.0),
                    new GradientStop(System.Windows.Media.Color.FromArgb(32, 255, 255, 255), 0.30),
                    new GradientStop(System.Windows.Media.Color.FromArgb(12, 255, 255, 255), 0.68),
                    new GradientStop(System.Windows.Media.Color.FromArgb(46, 130, 195, 255), 1.0)
                }
            };
            specularBrush.Freeze();
            var rimPen = new System.Windows.Media.Pen(specularBrush, Math.Max(1.0, BorderThickness));
            rimPen.Freeze();
            dc.DrawGeometry(null, rimPen, BuildSquircleGeometry(w - 1, h - 1, Math.Max(0, CornerRadius - 0.5), 0.5, 0.5));
        }
        else if (BorderBrush != null && BorderThickness > 0)
        {
            var pen = new System.Windows.Media.Pen(BorderBrush, BorderThickness);
            pen.Freeze();
            dc.DrawGeometry(null, pen, BuildSquircleGeometry(w - 1, h - 1, Math.Max(0, CornerRadius - 0.5), 0.5, 0.5));
        }
    }

    /// <summary>
    /// Builds a G2-continuous squircle path using extended cubic Bezier smoothing (iOS / HyperOS style).
    /// </summary>
    public static StreamGeometry BuildSquircleGeometry(double width, double height, double radius, double offsetX = 0, double offsetY = 0)
    {
        var g = new StreamGeometry();
        if (width <= 0 || height <= 0)
        {
            g.Freeze();
            return g;
        }

        double maxR = Math.Min(width, height) * 0.5;
        double r = Math.Clamp(radius, 0, maxR);
        // Smoothness factor (1.28 approximates Apple/HyperOS G2 continuous corners)
        double p = Math.Min(r * 1.28, maxR);
        double c = r * 0.14; // Tight inner control offset for continuous curvature

        double x0 = offsetX;
        double y0 = offsetY;
        double x1 = offsetX + width;
        double y1 = offsetY + height;

        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new System.Windows.Point(x0 + p, y0), true, true);

            // Top edge -> Top-Right G2 corner
            ctx.LineTo(new System.Windows.Point(x1 - p, y0), true, false);
            ctx.BezierTo(
                new System.Windows.Point(x1 - c, y0),
                new System.Windows.Point(x1, y0 + c),
                new System.Windows.Point(x1, y0 + p), true, false);

            // Right edge -> Bottom-Right G2 corner
            ctx.LineTo(new System.Windows.Point(x1, y1 - p), true, false);
            ctx.BezierTo(
                new System.Windows.Point(x1, y1 - c),
                new System.Windows.Point(x1 - c, y1),
                new System.Windows.Point(x1 - p, y1), true, false);

            // Bottom edge -> Bottom-Left G2 corner
            ctx.LineTo(new System.Windows.Point(x0 + p, y1), true, false);
            ctx.BezierTo(
                new System.Windows.Point(x0 + c, y1),
                new System.Windows.Point(x0, y1 - c),
                new System.Windows.Point(x0, y1 - p), true, false);

            // Left edge -> Top-Left G2 corner
            ctx.LineTo(new System.Windows.Point(x0, y0 + p), true, false);
            ctx.BezierTo(
                new System.Windows.Point(x0, y0 + c),
                new System.Windows.Point(x0 + c, y0),
                new System.Windows.Point(x0 + p, y0), true, false);
        }

        g.Freeze();
        return g;
    }
}
