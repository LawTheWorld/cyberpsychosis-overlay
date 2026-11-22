using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Cyberpsychosis.App.Controls;

/// <summary>
/// Segmented diagnostic meter (0..1). The displayed value eases toward the bound value; segments shift
/// from cyan through crimson as the level rises.
/// </summary>
public sealed class SegmentMeter : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(SegmentMeter),
        new FrameworkPropertyMetadata(0.0, OnValueChanged));
    private static readonly DependencyProperty DisplayValueProperty = DependencyProperty.Register("DisplayValue", typeof(double), typeof(SegmentMeter),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(nameof(Segments), typeof(int), typeof(SegmentMeter),
        new FrameworkPropertyMetadata(32, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty AnimateProperty = DependencyProperty.Register(nameof(Animate), typeof(bool), typeof(SegmentMeter),
        new FrameworkPropertyMetadata(true));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public int Segments { get => (int)GetValue(SegmentsProperty); set => SetValue(SegmentsProperty, value); }
    public bool Animate { get => (bool)GetValue(AnimateProperty); set => SetValue(AnimateProperty, value); }

    private static readonly Color Low = Color.FromRgb(0x29, 0xF3, 0xFF);
    private static readonly Color Mid = Color.FromRgb(0xFF, 0xB1, 0x3B);
    private static readonly Color High = Color.FromRgb(0xFF, 0x2A, 0x4D);
    private static readonly Brush Off = Freeze(new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x25)));

    private static Brush Freeze(Brush b) { b.Freeze(); return b; }

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var m = (SegmentMeter)d;
        var to = Math.Clamp((double)e.NewValue, 0, 1);
        if (!m.Animate) { m.BeginAnimation(DisplayValueProperty, null); m.SetValue(DisplayValueProperty, to); return; }
        m.BeginAnimation(DisplayValueProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(450)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    protected override Size MeasureOverride(Size availableSize)
        => new(double.IsInfinity(availableSize.Width) ? 200 : availableSize.Width, double.IsInfinity(availableSize.Height) ? 14 : Math.Min(availableSize.Height, 14));

    protected override void OnRender(DrawingContext dc)
    {
        var n = Math.Max(4, Segments);
        var v = (double)GetValue(DisplayValueProperty);
        var gap = 2.0;
        var w = (ActualWidth - gap * (n - 1)) / n;
        var h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        var lit = v * n;
        for (var i = 0; i < n; i++)
        {
            var x = i * (w + gap);
            var f = (double)i / (n - 1);
            Brush brush;
            if (i < Math.Floor(lit))
                brush = new SolidColorBrush(Blend(f));
            else if (i < lit)
                brush = new SolidColorBrush(Blend(f)) { Opacity = lit - Math.Floor(lit) };
            else
                brush = Off;
            dc.DrawRectangle(brush, null, new Rect(x, 0, w, h));
        }
    }

    private static Color Blend(double f)
    {
        static Color Lerp(Color a, Color b, double t) => Color.FromRgb(
            (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
        return f < 0.5 ? Lerp(Low, Mid, f * 2) : Lerp(Mid, High, (f - 0.5) * 2);
    }
}
