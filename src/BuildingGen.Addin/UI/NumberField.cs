using System.Globalization;

namespace BuildingGen.Addin.UI;

/// <summary>One numeric input: a slider and a text box over the same value.</summary>
public sealed class NumberField : NotifyObject
{
    private readonly int _decimals;
    private readonly bool _strictRange;
    private double _value;
    private string _text;
    private bool _isVisible = true;

    public NumberField(string label, string unit, double minimum, double maximum, double step, int decimals,
        double value, bool isEditable = true, bool strictRange = true)
    {
        _strictRange = strictRange;
        Label = label;
        Unit = unit;
        Minimum = minimum;
        Maximum = maximum;
        Step = step;
        IsEditable = isEditable;
        _decimals = decimals;
        _value = value;
        _text = Format(value);
    }

    /// <summary>Raised when the value changes.</summary>
    public event Action? Changed;

    public string Label { get; }
    public string Unit { get; }
    public double Minimum { get; }
    public double Maximum { get; }
    public double Step { get; }
    public bool IsEditable { get; }

    public bool IsVisible
    {
        get => _isVisible;
        set => Set(ref _isVisible, value);
    }

    /// <summary>The real value. NaN when the text is not a number. Never clamped.</summary>
    public double Value
    {
        get => _value;
        set => SetValue(value, updateText: true);
    }

    /// <summary>What the user typed. Accepts both comma and dot.</summary>
    public string Text
    {
        get => _text;
        set
        {
            _text = value;
            Raise();
            SetValue(Parse(value), updateText: false);
        }
    }

    /// <summary>Slider position. Shows the nearest end for out of range values, without changing them.</summary>
    public double SliderValue
    {
        get => double.IsFinite(_value) ? Math.Clamp(_value, Minimum, Maximum) : Minimum;
        set
        {
            // Ignore the slider echoing back its own clamped position.
            if (Math.Abs(value - SliderValue) < 1e-9)
                return;
            SetValue(Math.Round(value, _decimals), updateText: true);
        }
    }

    /// <summary>
    /// True when the value is not a number or is outside the slider range. With a loose range only
    /// values that are not positive count, the slider range is then just a convenience.
    /// </summary>
    public bool HasError => !double.IsFinite(_value)
        || (_strictRange ? _value < Minimum - 1e-9 || _value > Maximum + 1e-9 : _value <= 0);

    private void SetValue(double value, bool updateText)
    {
        if (updateText)
        {
            _text = Format(value);
            Raise(nameof(Text));
        }

        if (_value.Equals(value))
            return;

        _value = value;
        Raise(nameof(Value));
        Raise(nameof(SliderValue));
        Raise(nameof(HasError));
        Changed?.Invoke();
    }

    private string Format(double value) =>
        double.IsFinite(value)
            ? Math.Round(value, _decimals).ToString("0.##", CultureInfo.InvariantCulture).Replace('.', ',')
            : "";

    private static double Parse(string? text)
    {
        var normalized = (text ?? "").Trim().Replace(',', '.');
        return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
               && double.IsFinite(number)
            ? number
            : double.NaN;
    }
}
