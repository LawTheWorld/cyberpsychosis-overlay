using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Cyberpsychosis.App.Controls;

/// <summary>
/// A border with cut (chamfered) top-right and bottom-left corners and small accent ticks on the other
/// two corners — the basic "cyberware panel" shape used throughout the UI.
/// </summary>
public sealed class ChamferBorder : Decorator
{
    public static readonly DependencyProperty BackgroundProperty = DependencyProperty.Register(nameof(Background), typeof(Brush), typeof(ChamferBorder),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty BorderBrushProperty = DependencyProperty.Register(nameof(BorderBrush), typeof(Brush), typeof(ChamferBorder),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty AccentBrushProperty = DependencyProperty.Register(nameof(AccentBrush), typeof(Brush), typeof(ChamferBorder),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty BorderThicknessProperty = DependencyProperty.Register(nameof(BorderThickness), typeof(double), typeof(ChamferBorder),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty ChamferProperty = DependencyProperty.Register(nameof(Chamfer), typeof(double), typeof(ChamferBorder),
        new FrameworkPropertyMetadata(10.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty PaddingProperty = DependencyProperty.Register(nameof(Padding), typeof(Thickness), typeof(ChamferBorder),
        new FrameworkPropertyMetadata(new Thickness(0), FrameworkPropertyMetadataOptions.AffectsMeasure));

    public Brush? Background { get => (Brush?)GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }
    public Brush? BorderBrush { get => (Brush?)GetValue(BorderBrushProperty); set => SetValue(BorderBrushProperty, value); }
    public Brush? AccentBrush { get => (Brush?)GetValue(AccentBrushProperty); set => SetValue(AccentBrushProperty, value); }
    public double BorderThickness { get => (double)GetValue(BorderThicknessProperty); set => SetValue(BorderThicknessProperty, value); }
    public double Chamfer { get => (double)GetValue(ChamferProperty); set => SetValue(ChamferProperty, value); }
    public Thickness Padding { get => (Thickness)GetValue(PaddingProperty); set => SetValue(PaddingProperty, value); }

    public ChamferBorder() { SnapsToDevicePixels = true; }

    protected override Size MeasureOverride(Size constraint)
    {
        var p = Padding;
        var b = BorderThickness * 2;
        var inner = new Size(Math.Max(0, constraint.Width - p.Left - p.Right - b), Math.Max(0, constraint.Height - p.Top - p.Bottom - b));
        if (Child is null) return new Size(p.Left + p.Right + b, p.Top + p.Bottom + b);
        Child.Measure(inner);
        return new Size(Child.DesiredSize.Width + p.Left + p.Right + b, Child.DesiredSize.Height + p.Top + p.Bottom + b);
    }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        var p = Padding;
        var b = BorderThickness;
        Child?.Arrange(new Rect(p.Left + b, p.Top + b,
            Math.Max(0, arrangeSize.Width - p.Left - p.Right - 2 * b), Math.Max(0, arrangeSize.Height - p.Top - p.Bottom - 2 * b)));
        return arrangeSize;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        var t = BorderThickness;
        var half = t / 2;
        var c = Math.Min(Chamfer, Math.Min(w, h) / 2);

        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(new Point(half, half), true, true);
            g.LineTo(new Point(w - c, half), true, false);
            g.LineTo(new Point(w - half, c), true, false);
            g.LineTo(new Point(w - half, h - half), true, false);
            g.LineTo(new Point(c, h - half), true, false);
            g.LineTo(new Point(half, h - c), true, false);
        }
        geo.Freeze();
        var pen = BorderBrush is null || t <= 0 ? null : new Pen(BorderBrush, t);
        dc.DrawGeometry(Background, pen, geo);

        if (AccentBrush is { } accent && c > 2)
        {
            var len = Math.Min(c * 1.6, Math.Min(w, h) / 3);
            var ap = new Pen(accent, Math.Max(2, t * 2));
            dc.DrawLine(ap, new Point(half, half), new Point(len, half));
            dc.DrawLine(ap, new Point(half, half), new Point(half, len * 0.6));
            dc.DrawLine(ap, new Point(w - len, h - half), new Point(w - half, h - half));
            dc.DrawLine(ap, new Point(w - half, h - len * 0.6), new Point(w - half, h - half));
        }
    }
}
