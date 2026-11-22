using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace Cyberpsychosis.App.Controls;

/// <summary>Label · slider · formatted value, in one row. Value binds two-way by default.</summary>
public sealed class SliderRow : Grid
{
    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(nameof(Label), typeof(string), typeof(SliderRow), new PropertyMetadata("", (d, e) => ((SliderRow)d)._label.Text = (string)e.NewValue));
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
    private readonly TextBlock _value = new();

    public SliderRow()
    {
        Margin = new Thickness(0, 4, 0, 4);
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });

        _label.SetResourceReference(StyleProperty, "T.Label");
        _label.VerticalAlignment = VerticalAlignment.Center;
        _label.TextTrimming = TextTrimming.CharacterEllipsis;
        Children.Add(_label);

        var slider = new Slider { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 12, 0) };
        slider.SetBinding(RangeBase_ValueProperty, new Binding(nameof(Value)) { Source = this, Mode = BindingMode.TwoWay });
        slider.SetBinding(System.Windows.Controls.Primitives.RangeBase.MinimumProperty, new Binding(nameof(Minimum)) { Source = this });
        slider.SetBinding(System.Windows.Controls.Primitives.RangeBase.MaximumProperty, new Binding(nameof(Maximum)) { Source = this });
        slider.SetBinding(System.Windows.Controls.Primitives.RangeBase.SmallChangeProperty, new Binding(nameof(Step)) { Source = this });
        slider.SetBinding(System.Windows.Controls.Primitives.RangeBase.LargeChangeProperty, new Binding(nameof(Step)) { Source = this, Converter = new MultiplyConverter(5) });
        slider.SetBinding(Slider.TickFrequencyProperty, new Binding(nameof(Step)) { Source = this });
        slider.IsSnapToTickEnabled = true;
        SetColumn(slider, 1);
        Children.Add(slider);

        _value.SetResourceReference(StyleProperty, "T.Mono");
        _value.VerticalAlignment = VerticalAlignment.Center;
        _value.HorizontalAlignment = HorizontalAlignment.Right;
        SetColumn(_value, 2);
        Children.Add(_value);
        UpdateText();
    }

    private static readonly DependencyProperty RangeBase_ValueProperty = System.Windows.Controls.Primitives.RangeBase.ValueProperty;

    private void UpdateText()
    {
        var unit = Unit ?? "";
        _value.Text = Value.ToString(Format ?? "0", CultureInfo.InvariantCulture) + (unit.Length > 0 && unit != "%" ? " " : "") + unit;
    }

    private sealed class MultiplyConverter(double factor) : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => (double)value * factor;
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => (double)value / factor;
    }
}
