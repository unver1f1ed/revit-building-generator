using System.Windows.Media;
using System.Windows.Threading;
using BuildingGen.Core;

namespace BuildingGen.Addin.UI;

public sealed record ColorOption(ColorMode Mode, string Title);

public sealed record LegendSwatch(string Text, Brush Brush);

/// <summary>Coloring of the 3D view and the sun figures. Coloring never rebuilds the model.</summary>
public sealed partial class GeneratorViewModel
{
    private const int DisplayDelayMs = 500;
    private const int Year = 2026;

    private static readonly string[] MonthsGenitive =
    [
        "січня", "лютого", "березня", "квітня", "травня", "червня",
        "липня", "серпня", "вересня", "жовтня", "листопада", "грудня"
    ];

    private DispatcherTimer _displayTimer = null!;
    private ColorMode _colorMode = ColorMode.None;
    private City _city = Cities.All[0];
    private int _dayOfYear = DisplayOptions.Plain.Date.DayOfYear;
    private bool _hasBuilt;
    private bool _hasNeighbor;
    private BuildingLayout? _sunLayout;
    private SunResult? _sunResult;
    private string _sunAverageText = "Рахую сонце...";
    private string _sunShareText = "";

    public IReadOnlyList<ColorOption> ColorOptions { get; } =
    [
        new(ColorMode.None, "Без кольору"),
        new(ColorMode.ByFloor, "Поверхи"),
        new(ColorMode.ByUse, "Функція"),
        new(ColorMode.BySun, "Сонце"),
    ];

    public IReadOnlyList<City> CityOptions => Cities.All;

    /// <summary>Hours of sun a wall needs to count as sunny in the share below. Does not affect colors.</summary>
    public NumberField MinHours { get; private set; } = null!;

    public NumberField NeighborDistance { get; private set; } = null!;
    public NumberField NeighborHeight { get; private set; } = null!;

    /// <summary>A building in the south that only takes part in the sun calculation and the preview.</summary>
    public bool HasNeighbor
    {
        get => _hasNeighbor;
        set
        {
            if (!Set(ref _hasNeighbor, value))
                return;
            NeighborDistance.IsVisible = value;
            NeighborHeight.IsVisible = value;
            OnDisplayChanged();
        }
    }

    public RelayCommand SetMarchCommand { get; private set; } = null!;
    public RelayCommand SetJuneCommand { get; private set; } = null!;
    public RelayCommand SetDecemberCommand { get; private set; } = null!;

    public ColorMode ColorMode
    {
        get => _colorMode;
        set
        {
            if (!Set(ref _colorMode, value))
                return;
            // The buttons that stop the animation are visible only in the sun mode.
            Play(day: false, year: false);
            Raise(nameof(IsSunVisible));
            OnDisplayChanged();
        }
    }

    public City City
    {
        get => _city;
        set
        {
            if (value is null || !Set(ref _city, value))
                return;
            OnDisplayChanged();
        }
    }

    /// <summary>Day of the year for the slider, 1..365.</summary>
    public double DayOfYear
    {
        get => _dayOfYear;
        set
        {
            var day = (int)Math.Clamp(Math.Round(value), 1, 365);
            if (day == _dayOfYear)
                return;
            _dayOfYear = day;
            Raise();
            Raise(nameof(DateText));
            OnDisplayChanged();
        }
    }

    public DateOnly Date => new DateOnly(Year, 1, 1).AddDays(_dayOfYear - 1);

    /// <summary>The date in words, for example "22 березня".</summary>
    public string DateText => $"{Date.Day} {MonthsGenitive[Date.Month - 1]}";

    public bool IsSunVisible => _colorMode == ColorMode.BySun;

    public DisplayOptions CurrentDisplay => new(_colorMode, _city.Latitude, Date,
        _hasNeighbor && !NeighborDistance.HasError && !NeighborHeight.HasError
            ? new Neighbor(NeighborDistance.Value, NeighborHeight.Value)
            : null);

    public string SunAverageText { get => _sunAverageText; private set => Set(ref _sunAverageText, value); }
    public string SunShareText { get => _sunShareText; private set => Set(ref _sunShareText, value); }

    public Brush? LegendGradient { get; private set; }
    public string LegendLeft { get; private set; } = "";
    public string LegendRight { get; private set; } = "";
    public IReadOnlyList<LegendSwatch> LegendSwatches { get; private set; } = [];
    public bool HasLegendGradient => LegendGradient is not null;
    public bool HasLegendSwatches => LegendSwatches.Count > 0;

    private void InitializeDisplay()
    {
        MinHours = new NumberField("Мінімум сонця", "год", 0, 12, 0.5, 1, 4);
        MinHours.Changed += ShowSunNumbers;

        NeighborDistance = new NumberField("Відстань", "м", 5, 80, 1, 0, 20) { IsVisible = false };
        NeighborHeight = new NumberField("Висота", "м", 3, 100, 1, 0, 25) { IsVisible = false };
        NeighborDistance.Changed += OnDisplayChanged;
        NeighborHeight.Changed += OnDisplayChanged;

        SetMarchCommand = new RelayCommand(() => SetDate(3, 22));
        SetJuneCommand = new RelayCommand(() => SetDate(6, 22));
        SetDecemberCommand = new RelayCommand(() => SetDate(12, 22));

        _displayTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(DisplayDelayMs) };
        _displayTimer.Tick += OnDisplayTick;
        UpdateLegend();
    }

    private void DisposeDisplay()
    {
        _displayTimer.Stop();
        _displayTimer.Tick -= OnDisplayTick;
    }

    private void SetDate(int month, int day)
    {
        Play(day: false, year: false);
        DayOfYear = new DateOnly(Year, month, day).DayOfYear;
    }

    /// <summary>Color mode, city or date changed. Recolors after the pause, never rebuilds.</summary>
    private void OnDisplayChanged()
    {
        UpdateLegend();
        QueuePreview();
        _displayTimer.Stop();
        if (_hasBuilt)
            _displayTimer.Start();
    }

    private void OnDisplayTick(object? sender, EventArgs e)
    {
        _displayTimer.Stop();
        if (!_hasBuilt)
            return;
        var display = CurrentDisplay;
        Send(() => _service.RequestDisplay(display));
    }

    private void ShowSunNumbers()
    {
        if (_sunLayout is null || _sunResult is null)
            return;

        SunAverageText = $"У середньому {_sunResult.AverageHours.ToString("0.0", Uk)} год, " +
                         $"найсонячніша стіна {_sunResult.MaxHours.ToString("0.0", Uk)} год";
        SunShareText = double.IsFinite(MinHours.Value)
            ? $"Фасаду з сонцем від {MinHours.Value.ToString("0.##", Uk)} год: " +
              $"{SunCalculator.ShareAtLeast(_sunLayout, _sunResult, MinHours.Value) * 100:0} %"
            : "Мінімум сонця: введи число.";
    }

    private void UpdateLegend()
    {
        LegendGradient = null;
        LegendSwatches = [];
        switch (_colorMode)
        {
            case ColorMode.ByFloor:
                LegendGradient = Gradient(Enumerable.Range(0, 7).Select(i => FacadePalette.FloorColor(i, 7)));
                LegendLeft = "Нижній поверх";
                LegendRight = "Верхній поверх";
                break;
            case ColorMode.ByUse:
                LegendSwatches =
                [
                    new("Торгівля", Solid(FacadePalette.UseColor(FloorUse.Retail))),
                    new("Офіси", Solid(FacadePalette.UseColor(FloorUse.Office))),
                    new("Житло", Solid(FacadePalette.UseColor(FloorUse.Residential))),
                ];
                break;
            case ColorMode.BySun:
                LegendGradient = Gradient(Enumerable.Range(0, 4).Select(i => FacadePalette.SunColor(i / 3.0)));
                LegendLeft = "0 год";
                LegendRight = $"{FacadePalette.FullSunHours:0} год";
                break;
        }
        Raise(nameof(LegendGradient));
        Raise(nameof(LegendLeft));
        Raise(nameof(LegendRight));
        Raise(nameof(LegendSwatches));
        Raise(nameof(HasLegendGradient));
        Raise(nameof(HasLegendSwatches));
    }

    private static SolidColorBrush Solid(Rgb c)
    {
        var brush = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush Gradient(IEnumerable<Rgb> colors)
    {
        var list = colors.ToList();
        var brush = new LinearGradientBrush { StartPoint = new(0, 0.5), EndPoint = new(1, 0.5) };
        for (var i = 0; i < list.Count; i++)
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(list[i].R, list[i].G, list[i].B), (double)i / (list.Count - 1)));
        brush.Freeze();
        return brush;
    }
}
