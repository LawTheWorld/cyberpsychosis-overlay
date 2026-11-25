using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace Cyberpsychosis.App.Controls;

/// <summary>
/// Label · slider · editable value + unit, in one row. Value binds two-way by default.
/// The value box accepts a typed number: Enter or leaving the box applies it (clamped to the range and snapped to
/// the step), Escape restores the current value. Dragging and the keyboard work as on any slider.
/// </summary>
public sealed class SliderRow : Grid
{
    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(nameof(Label), typeof(string), typeof(SliderRow), new PropertyMetadata("", (d, e) => ((SliderRow)d).OnLabelChanged((string)e.NewValue)));
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(SliderRow),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((SliderRow)d).UpdateText()));
    public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(nameof(Minimum), typeof(double), typeof(SliderRow), new PropertyMetadata(0.0));
    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(nameof(Maximum), typeof(double), typeof(SliderRow), new PropertyMetadata(100.0));
    public static readonly DependencyProperty StepProperty = DependencyProperty.Register(nameof(Step), typeof(double), typeof(SliderRow), new PropertyMetadata(1.0));
    public static readonly DependencyProperty FormatProperty = DependencyProperty.Register(nameof(Format), typeof(string), typeof(SliderRow), new PropertyMetadata("0", (d, _) => ((SliderRow)d).UpdateText()));
    public static readonly DependencyProperty UnitProperty = DependencyProperty.Register(nameof(Unit), typeof(string), typeof(SliderRow), new PropertyMetadata("", (d, _) => ((SliderRow)d).UpdateText()));
    public static readonly DependencyProperty HintProperty = DependencyProperty.Register(nameof(Hint), typeof(string), typeof(SliderRow), new PropertyMetadata(null, (d, e) => ((SliderRow)d).ToolTip = e.NewValue));
    public static readonly DependencyProperty LabelWidthProperty = DependencyProperty.Register(nameof(LabelWidth), typeof(double), typeof(SliderRow), new PropertyMetadata(150.0, (d, e) => ((SliderRow)d).ColumnDefinitions[0].Width = new GridLength((double)e.NewValue)));

    public string Label { get => (string)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Minimum { get => (double)GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public double Step { get => (double)GetValue(StepProperty); set => SetValue(StepProperty, value); }
    public string Format { get => (string)GetValue(FormatProperty); set => SetValue(FormatProperty, value); }
    public string Unit { get => (string)GetValue(UnitProperty); set => SetValue(UnitProperty, value); }
    public string? Hint { get => (string?)GetValue(HintProperty); set => SetValue(HintProperty, value); }
    public double LabelWidth { get => (double)GetValue(LabelWidthProperty); set => SetValue(LabelWidthProperty, value); }

    private readonly TextBlock _label = new();
    private readonly Slider _slider = new();
    private readonly TextBox _value = new();
    private readonly TextBlock _unit = new();

    public SliderRow()
    {
        Margin = new Thickness(0, 4, 0, 4);
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 80 });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = 76 });

        _label.SetResourceReference(StyleProperty, "T.Label");
        _label.VerticalAlignment = VerticalAlignment.Center;
        _label.TextTrimming = TextTrimming.CharacterEllipsis;
        Children.Add(_label);

        _slider.VerticalAlignment = VerticalAlignment.Center;
        _slider.Margin = new Thickness(8, 0, 12, 0);
        _slider.SetBinding(RangeBase_ValueProperty, new Binding(nameof(Value)) { Source = this, Mode = BindingMode.TwoWay });
        _slider.SetBinding(System.Windows.Controls.Primitives.RangeBase.MinimumProperty, new Binding(nameof(Minimum)) { Source = this });
        _slider.SetBinding(System.Windows.Controls.Primitives.RangeBase.MaximumProperty, new Binding(nameof(Maximum)) { Source = this });
        _slider.SetBinding(System.Windows.Controls.Primitives.RangeBase.SmallChangeProperty, new Binding(nameof(Step)) { Source = this });
        _slider.SetBinding(System.Windows.Controls.Primitives.RangeBase.LargeChangeProperty, new Binding(nameof(Step)) { Source = this, Converter = new MultiplyConverter(5) });
        _slider.SetBinding(Slider.TickFrequencyProperty, new Binding(nameof(Step)) { Source = this });
        _slider.IsSnapToTickEnabled = true;
        SetColumn(_slider, 1);
        Children.Add(_slider);

        var valuePanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        _value.SetResourceReference(StyleProperty, "Input.Value");
        _value.MinWidth = 40;
        _value.KeyDown += OnValueKeyDown;
        _value.LostKeyboardFocus += (_, _) => Commit();
        _value.GotKeyboardFocus += (_, _) => _value.SelectAll();
        valuePanel.Children.Add(_value);
        _unit.SetResourceReference(StyleProperty, "T.Meta");
        _unit.VerticalAlignment = VerticalAlignment.Center;
        _unit.Margin = new Thickness(3, 0, 0, 0);
        valuePanel.Children.Add(_unit);
        SetColumn(valuePanel, 2);
        Children.Add(valuePanel);
        UpdateText();
    }

    private static readonly DependencyProperty RangeBase_ValueProperty = System.Windows.Controls.Primitives.RangeBase.ValueProperty;

    private void OnLabelChanged(string text)
    {
        _label.Text = text;
        AutomationProperties.SetName(_slider, text);
        AutomationProperties.SetName(_value, text + " value");
    }

    private void OnValueKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { Commit(); _value.SelectAll(); e.Handled = true; }
        else if (e.Key == Key.Escape) { UpdateText(force: true); _value.SelectAll(); e.Handled = true; }
    }

    /// <summary>Applies a typed value: tolerant of a trailing unit or a comma decimal, clamped and snapped.</summary>
    private void Commit()
    {
        if (TryParse(_value.Text, out var typed))
        {
            var step = Step > 0 ? Step : 1;
            var snapped = Minimum + Math.Round((typed - Minimum) / step) * step;
            var clamped = Math.Clamp(snapped, Minimum, Maximum);
            if (Math.Abs(clamped - Value) > 1e-9) Value = clamped;
        }
        UpdateText(force: true);
    }

    internal static bool TryParse(string? text, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var span = text.Trim().Replace(',', '.');
        var end = 0;
        while (end < span.Length && (char.IsDigit(span[end]) || span[end] is '.' or '-' or '+')) end++;
        return end > 0 && double.TryParse(span[..end], NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
    }

    private void UpdateText() => UpdateText(force: false);

    private void UpdateText(bool force)
    {
        var unit = Unit?.Trim() ?? "";
        _unit.Text = unit;
        _unit.Visibility = unit.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        // Never overwrite what the user is typing; the box resyncs when it loses focus.
        if (force || !_value.IsKeyboardFocused)
            _value.Text = Value.ToString(Format ?? "0", CultureInfo.InvariantCulture);
    }

    private sealed class MultiplyConverter(double factor) : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => (double)value * factor;
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => (double)value / factor;
    }
}
