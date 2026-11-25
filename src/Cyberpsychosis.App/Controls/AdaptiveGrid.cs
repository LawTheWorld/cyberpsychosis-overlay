using System.Windows;
using System.Windows.Controls;

namespace Cyberpsychosis.App.Controls;

/// <summary>
/// Responsive card grid. Picks the largest allowed column count whose columns are at least
/// <see cref="MinColumnWidth"/> wide, flows children row by row (a child spans <see cref="GetSpan"/> columns) and
/// stretches every child in a row to the row's tallest child, so cards line up. Collapsed children take no slot.
/// <see cref="ColumnSteps"/> (e.g. "5,1" or "4,2,1") restricts the counts it may use; empty means Columns…1.
/// </summary>
public sealed class AdaptiveGrid : Panel
{
    public static readonly DependencyProperty MinColumnWidthProperty = DependencyProperty.Register(nameof(MinColumnWidth), typeof(double), typeof(AdaptiveGrid),
        new FrameworkPropertyMetadata(240.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty ColumnsProperty = DependencyProperty.Register(nameof(Columns), typeof(int), typeof(AdaptiveGrid),
        new FrameworkPropertyMetadata(3, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty ColumnStepsProperty = DependencyProperty.Register(nameof(ColumnSteps), typeof(string), typeof(AdaptiveGrid),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty GapProperty = DependencyProperty.Register(nameof(Gap), typeof(double), typeof(AdaptiveGrid),
        new FrameworkPropertyMetadata(16.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty RowGapProperty = DependencyProperty.Register(nameof(RowGap), typeof(double), typeof(AdaptiveGrid),
        new FrameworkPropertyMetadata(16.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty SpanProperty = DependencyProperty.RegisterAttached("Span", typeof(int), typeof(AdaptiveGrid),
        new FrameworkPropertyMetadata(1, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public double MinColumnWidth { get => (double)GetValue(MinColumnWidthProperty); set => SetValue(MinColumnWidthProperty, value); }
    public int Columns { get => (int)GetValue(ColumnsProperty); set => SetValue(ColumnsProperty, value); }
    public string ColumnSteps { get => (string)GetValue(ColumnStepsProperty); set => SetValue(ColumnStepsProperty, value); }
    public double Gap { get => (double)GetValue(GapProperty); set => SetValue(GapProperty, value); }
    public double RowGap { get => (double)GetValue(RowGapProperty); set => SetValue(RowGapProperty, value); }
    public static int GetSpan(UIElement e) => (int)e.GetValue(SpanProperty);
    public static void SetSpan(UIElement e, int value) => e.SetValue(SpanProperty, value);

    /// <summary>Column count actually used at the last measure (exposed for QA).</summary>
    public int ResolvedColumns { get; private set; } = 1;

    internal static int Resolve(double width, int columns, double minColumn, double gap, string steps)
    {
        var options = ParseSteps(steps, columns);
        foreach (var c in options)
            if ((width - gap * (c - 1)) / c >= minColumn) return c;
        return options[^1];
    }

    private static int[] ParseSteps(string steps, int columns)
    {
        if (!string.IsNullOrWhiteSpace(steps))
        {
            var parsed = steps.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(s => int.TryParse(s, out var v) ? v : 0).Where(v => v > 0).OrderByDescending(v => v).ToArray();
            if (parsed.Length > 0) return parsed;
        }
        return Enumerable.Range(1, Math.Max(1, columns)).Reverse().ToArray();
    }

    private double ColumnWidth(double width, int cols) => Math.Max(0, (width - Gap * (cols - 1)) / cols);
    private double SpanWidth(double colWidth, int span) => colWidth * span + Gap * (span - 1);

    protected override Size MeasureOverride(Size available)
    {
        var width = double.IsInfinity(available.Width) ? Columns * MinColumnWidth + Gap * (Columns - 1) : available.Width;
        var cols = Resolve(width, Columns, MinColumnWidth, Gap, ColumnSteps);
        ResolvedColumns = cols;
        var colWidth = ColumnWidth(width, cols);
        double total = 0, rowHeight = 0;
        var col = 0;
        var any = false;
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed) { child.Measure(new Size(0, 0)); continue; }
            var span = Math.Clamp(GetSpan(child), 1, cols);
            if (col + span > cols) { total += rowHeight + RowGap; col = 0; rowHeight = 0; }
            child.Measure(new Size(SpanWidth(colWidth, span), double.PositiveInfinity));
            rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
            col += span;
            any = true;
        }
        if (any) total += rowHeight;
        return new Size(width, total);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var cols = Resolve(finalSize.Width, Columns, MinColumnWidth, Gap, ColumnSteps);
        var colWidth = ColumnWidth(finalSize.Width, cols);
        // First pass: group visible children into rows and find each row's height.
        var rows = new List<(List<(UIElement Child, int Span)> Items, double Height)>();
        var current = new List<(UIElement, int)>();
        double height = 0;
        var col = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed) { child.Arrange(new Rect(0, 0, 0, 0)); continue; }
            var span = Math.Clamp(GetSpan(child), 1, cols);
            if (col + span > cols) { rows.Add((current, height)); current = new(); height = 0; col = 0; }
            current.Add((child, span));
            height = Math.Max(height, child.DesiredSize.Height);
            col += span;
        }
        if (current.Count > 0) rows.Add((current, height));

        double y = 0;
        foreach (var (items, rowHeight) in rows)
        {
            double x = 0;
            foreach (var (child, span) in items)
            {
                var w = SpanWidth(colWidth, span);
                child.Arrange(new Rect(x, y, w, rowHeight));
                x += w + Gap;
            }
            y += rowHeight + RowGap;
        }
        return finalSize;
    }
}
