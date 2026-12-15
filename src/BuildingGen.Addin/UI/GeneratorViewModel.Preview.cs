using System.IO;
using System.Text;
using System.Windows.Media;
using System.Windows.Threading;
using BuildingGen.Core;

namespace BuildingGen.Addin.UI;

public sealed record UseRow(string Text, string Area, string Share, Brush Brush);

/// <summary>The 3D preview, the sun figures and the key figures. All follow the input at once, without Revit.</summary>
public sealed partial class GeneratorViewModel
{
    private const int PlayStepMs = 40;
    private const double FirstHour = 4;
    private const double LastHour = 21;

    private DispatcherTimer _playTimer = null!;
    private bool _playingDay;
    private bool _playingYear;
    private bool _isPreviewVisible = true;
    private bool _isCompact;
    private bool _previewQueued;
    private bool _sunRunning;
    private bool _sunAgain;
    private int _growth;
    private double _hour = 14;
    private PreviewScene? _scene;
    private BuildingParameters? _layoutParameters;
    private BuildingLayout? _layout;
    private BuildingMetrics? _metrics;
    private IReadOnlyList<DetailGroup> _details = [];
    private (BuildingLayout Layout, DisplayOptions Display)? _sunInput;
    private IReadOnlyList<IReadOnlyList<Rgb>>? _sunColors;

    public RelayCommand GrowCommand { get; private set; } = null!;
    public RelayCommand PlayDayCommand { get; private set; } = null!;
    public RelayCommand PlayYearCommand { get; private set; } = null!;

    public PreviewScene? Scene { get => _scene; private set => Set(ref _scene, value); }

    /// <summary>Counts the plays of the growth animation.</summary>
    public int Growth { get => _growth; private set => Set(ref _growth, value); }

    public bool IsPreviewVisible
    {
        get => _isPreviewVisible;
        set
        {
            if (Set(ref _isPreviewVisible, value))
                Raise(nameof(ShowPreviewPanel));
        }
    }

    /// <summary>Only the buttons and the result stay visible, so the model in Revit can be seen.</summary>
    public bool IsCompact
    {
        get => _isCompact;
        set
        {
            if (!Set(ref _isCompact, value))
                return;
            Raise(nameof(ShowPreviewPanel));
            Raise(nameof(ShowTabs));
            Raise(nameof(CompactText));
        }
    }

    public bool ShowPreviewPanel => _isPreviewVisible && !_isCompact;
    public bool ShowTabs => !_isCompact;
    public string CompactText => _isCompact ? "Розгорнути" : "Згорнути";

    /// <summary>Solar time of the shadow in the preview.</summary>
    public double Hour
    {
        get => _hour;
        set
        {
            if (!Set(ref _hour, Math.Clamp(Math.Round(value * 4) / 4, FirstHour, LastHour)))
                return;
            Raise(nameof(HourText));
            QueuePreview();
        }
    }

    public string HourText => $"{(int)_hour}:{(int)Math.Round(_hour % 1 * 60):00}";
    public string PlayDayText => _playingDay ? "Зупинити" : "Прокрутити день";
    public string PlayYearText => _playingYear ? "Зупинити" : "Прокрутити рік";

    public string MetricArea => Metric(m => m.TotalArea.ToString("N0", Uk) + " м²");
    public string MetricHeight => Metric(m => m.Height.ToString("0.#", Uk) + " м");
    public string MetricVolume => Metric(m => m.Volume.ToString("N0", Uk) + " м³");
    public string MetricFacade => Metric(m => m.FacadeArea.ToString("N0", Uk) + " м²");
    public string MetricGlass => Metric(m => (m.GlazedShare * 100).ToString("0", Uk) + " %");
    public string MetricRatio => Metric(m => m.FacadeRatio.ToString("0.00", Uk));

    public IReadOnlyList<UseRow> UseRows => _metrics is null
        ? []
        : _metrics.Uses.Select(u => new UseRow(
            BuildingMetrics.UseName(u.Use),
            u.Area.ToString("N0", Uk) + " м²",
            (u.Area / _metrics.TotalArea * 100).ToString("0", Uk) + " %",
            Solid(FacadePalette.UseColor(u.Use)))).ToList();

    private string Metric(Func<BuildingMetrics, string> text) => _metrics is null ? "-" : text(_metrics);

    private void InitializePreview()
    {
        GrowCommand = new RelayCommand(() => Growth++);
        PlayDayCommand = new RelayCommand(() => Play(day: !_playingDay, year: false));
        PlayYearCommand = new RelayCommand(() => Play(day: false, year: !_playingYear));
        _playTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(PlayStepMs) };
        _playTimer.Tick += OnPlayTick;
    }

    private void DisposePreview()
    {
        _playTimer.Stop();
        _playTimer.Tick -= OnPlayTick;
    }

    private void Play(bool day, bool year)
    {
        (_playingDay, _playingYear) = (day, year);
        if (day)
            Hour = FirstHour;
        Raise(nameof(PlayDayText));
        Raise(nameof(PlayYearText));
        _playTimer.Stop();
        if (day || year)
            _playTimer.Start();
    }

    private void OnPlayTick(object? sender, EventArgs e)
    {
        if (_playingYear)
            DayOfYear = DayOfYear >= 363 ? 1 : DayOfYear + 2;
        else if (_hour >= LastHour)
            Play(day: false, year: false);
        else
            Hour = _hour + 0.25;
    }

    /// <summary>Several changes in one go draw only once.</summary>
    private void QueuePreview()
    {
        if (_previewQueued || _disposed)
            return;
        _previewQueued = true;
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Render, () =>
        {
            _previewQueued = false;
            if (!_disposed)
                UpdatePreview();
        });
    }

    /// <summary>Keeps the last picture while the input is invalid.</summary>
    private void UpdatePreview()
    {
        if (HasErrors)
            return;
        var parameters = Parameters;
        if (_layout is null || parameters != _layoutParameters)
        {
            _layoutParameters = parameters;
            _layout = LayoutCalculator.Calculate(parameters);
            _metrics = BuildingMetrics.Calculate(_layout);
            _details = BuildingDetails.Calculate(parameters, _layout, BuildingPreview.Sizes);
            RaiseMetrics();
        }

        var display = CurrentDisplay;
        var bySun = display.Mode == ColorMode.BySun;
        if (bySun)
            RequestSun(_layout, display);
        var colors = bySun ? _sunColors : FacadePalette.Colors(_layout, display);
        Scene = new PreviewScene(parameters, _layout, _details, colors, display.Neighbor,
            SunCalculator.Direction(display.Latitude, display.Date, _hour));
    }

    /// <summary>Counts the sun off the UI thread. One calculation at a time: the latest input is counted next.</summary>
    private async void RequestSun(BuildingLayout layout, DisplayOptions display)
    {
        if (_sunRunning)
        {
            _sunAgain = true;
            return;
        }
        if (_sunInput is { } last && ReferenceEquals(last.Layout, layout) && last.Display == display)
            return;

        _sunInput = (layout, display);
        _sunRunning = true;
        try
        {
            var (sun, colors) = await Task.Run(() =>
            {
                var s = SunCalculator.Calculate(layout, display.Latitude, display.Date, display.Neighbor);
                return (s, FacadePalette.Colors(layout, display, s));
            });
            if (_disposed)
                return;
            (_sunLayout, _sunResult, _sunColors) = (layout, sun, colors);
            ShowSunNumbers();
            if (_colorMode == ColorMode.BySun && Scene is { } scene)
                Scene = scene with { Colors = colors };
        }
        catch (Exception ex)
        {
            if (!_disposed)
                SunAverageText = "Не вдалося порахувати сонце: " + ex.Message;
        }
        finally
        {
            _sunRunning = false;
            if (_sunAgain)
            {
                _sunAgain = false;
                QueuePreview();
            }
        }
    }

    private void RaiseMetrics()
    {
        string[] names =
        [
            nameof(MetricArea), nameof(MetricHeight), nameof(MetricVolume), nameof(MetricFacade),
            nameof(MetricGlass), nameof(MetricRatio), nameof(UseRows)
        ];
        foreach (var name in names)
            Raise(name);
    }

    /// <summary>Writes the figures of the previewed building and tells the result in the status line.</summary>
    public void SaveTable(string path)
    {
        if (_layout is null)
            return;
        try
        {
            var display = CurrentDisplay;
            var sun = SunCalculator.Calculate(_layout, display.Latitude, display.Date, display.Neighbor);
            // The byte order mark makes Excel read Ukrainian letters right.
            File.WriteAllText(path, BuildingMetrics.ToCsv(_layout, sun), new UTF8Encoding(true));
            StatusText = $"Таблицю збережено: {Path.GetFileName(path)}. Сонце пораховано на {DateText}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusText = "Таблицю не збережено: " + ex.Message;
        }
    }
}
