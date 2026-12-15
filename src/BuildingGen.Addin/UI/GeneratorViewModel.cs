using System.Globalization;
using System.Windows;
using System.Windows.Media;
using BuildingGen.Core;

namespace BuildingGen.Addin.UI;

/// <param name="Points">Small plan for the button.</param>
public sealed record ShapeOption(FootprintShape Shape, string Title, PointCollection Points)
{
    private const double IconWidth = 26;
    private const double IconHeight = 20;

    public static ShapeOption Create(FootprintShape shape)
    {
        var outline = Footprint.Outline(new BuildingParameters
        {
            Shape = shape, Width = IconWidth, Length = IconHeight, WingWidth = 6.5
        });
        var points = new PointCollection(outline.Select(p => new Point(p.X, IconHeight - p.Y)));
        points.Freeze();
        return new ShapeOption(shape, Footprint.Title(shape), points);
    }

    /// <summary>Read by screen readers.</summary>
    public override string ToString() => Title;
}

public sealed record FacadeOption(FacadeStyle Style, string Title);

public sealed record UseOption(BuildingUse Use, string Title);

public sealed record ToneOption(FacadeTone Tone, string Title);

public sealed partial class GeneratorViewModel : NotifyObject, IDisposable
{
    private readonly IBuildingService _service;
    private const int LiveDelayMs = 500;

    private readonly BuildingParameters _defaults = new();
    private readonly System.Windows.Threading.DispatcherTimer _liveTimer;
    private int _suspend;
    private bool _liveMode;
    private Preset? _selectedPreset;
    private bool _disposed;
    private FootprintShape _shape;
    private FacadeStyle _facade;
    private BuildingUse _use;
    private FacadeTone _tone;
    private bool _hasDetails;
    private bool _hasSite;
    private BuildingParameters? _lastInput;
    private bool _lastIsDraft;
    private IReadOnlyList<string> _validationErrors = [];
    private string? _buildError;
    private IReadOnlyList<string> _warnings = [];
    private bool _isBusy;
    private bool _hasResult;
    private string _floorsText = "-";
    private string _areaText = "-";
    private string _elementsText = "-";
    private string _elapsedText = "-";
    private string _statusText = "Задай параметри і натисни «Побудувати».";

    public GeneratorViewModel(IBuildingService service)
    {
        _service = service;
        _shape = _defaults.Shape;
        _facade = _defaults.Facade;
        _use = _defaults.Use;
        _tone = _defaults.Tone;
        _hasDetails = _defaults.Details;
        _hasSite = _defaults.Site;

        Floors = new NumberField("Поверхів", "", ParameterLimits.MinFloors, ParameterLimits.MaxFloors, 1, 0,
            _defaults.Floors, isEditable: false);
        FloorHeight = new NumberField("Висота поверху", "м", ParameterLimits.MinFloorHeight, ParameterLimits.MaxFloorHeight,
            0.1, 1, _defaults.FloorHeight);
        Width = new NumberField("Ширина (X)", "м", ParameterLimits.MinSize, ParameterLimits.MaxSize, 1, 1, _defaults.Width);
        Length = new NumberField("Довжина (Y)", "м", ParameterLimits.MinSize, ParameterLimits.MaxSize, 1, 1, _defaults.Length);
        WingWidth = new NumberField("Ширина крила", "м", ParameterLimits.MinWingWidth, 30, 1, 1, _defaults.WingWidth);
        GridStepX = new NumberField("Крок колон по X", "м", ParameterLimits.MinGridStep, ParameterLimits.MaxGridStep,
            0.5, 1, _defaults.GridStepX);
        GridStepY = new NumberField("Крок колон по Y", "м", ParameterLimits.MinGridStep, ParameterLimits.MaxGridStep,
            0.5, 1, _defaults.GridStepY);
        WingWidth.IsVisible = false;

        TaperPercent = new NumberField("Звуження", "%", 0, ParameterLimits.MaxTaperPercent, 1, 0, _defaults.TaperPercent);
        Ledges = new NumberField("Уступи", "", 0, ParameterLimits.MaxLedges, 1, 0, _defaults.Ledges, isEditable: false);
        TwistPerFloor = new NumberField("Поворот поверху", "°", 0, ParameterLimits.MaxTwistPerFloor, 0.5, 1,
            _defaults.TwistPerFloor);
        WindowStep = new NumberField("Крок вікон", "м", ParameterLimits.MinWindowStep, ParameterLimits.MaxWindowStep,
            0.5, 1, _defaults.WindowStep);
        WindowStep.IsVisible = FacadeUsesWindows(_facade);

        foreach (var field in Fields)
            field.Changed += OnParameterChanged;

        BuildCommand = new RelayCommand(Build, () => !HasErrors);
        ClearCommand = new RelayCommand(Clear);

        _liveTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(LiveDelayMs) };
        _liveTimer.Tick += OnLiveTick;

        InitializeDisplay();
        InitializePreview();
        InitializeVariants();

        _service.Completed += OnCompleted;
        Revalidate();
    }

    public NumberField Floors { get; }
    public NumberField FloorHeight { get; }
    public NumberField Width { get; }
    public NumberField Length { get; }
    public NumberField WingWidth { get; }
    public NumberField GridStepX { get; }
    public NumberField GridStepY { get; }
    public NumberField TaperPercent { get; }
    public NumberField Ledges { get; }
    public NumberField TwistPerFloor { get; }
    public NumberField WindowStep { get; }

    public IReadOnlyList<FacadeOption> FacadeOptions { get; } =
    [
        new(FacadeStyle.Solid, "Глухий"),
        new(FacadeStyle.Windows, "Вікна"),
        new(FacadeStyle.Glass, "Скло"),
        new(FacadeStyle.Mixed, "Змішаний"),
    ];

    public IReadOnlyList<UseOption> UseOptions { get; } =
    [
        new(BuildingUse.Office, "Офіс"),
        new(BuildingUse.Residential, "Житло"),
        new(BuildingUse.Mixed, "Змішане"),
    ];

    public IReadOnlyList<ToneOption> ToneOptions { get; } =
    [
        new(FacadeTone.Light, "Світлий"),
        new(FacadeTone.Brick, "Цегла"),
        new(FacadeTone.Graphite, "Графіт"),
    ];

    public FacadeTone Tone
    {
        get => _tone;
        set
        {
            if (Set(ref _tone, value))
                OnLookChanged();
        }
    }

    public bool HasDetails
    {
        get => _hasDetails;
        set
        {
            if (Set(ref _hasDetails, value))
                OnLookChanged();
        }
    }

    public bool HasSite
    {
        get => _hasSite;
        set
        {
            if (Set(ref _hasSite, value))
                OnLookChanged();
        }
    }

    public FacadeStyle Facade
    {
        get => _facade;
        set
        {
            if (!Set(ref _facade, value))
                return;
            WindowStep.IsVisible = FacadeUsesWindows(value);
            OnParameterChanged();
        }
    }

    public BuildingUse Use
    {
        get => _use;
        set
        {
            if (Set(ref _use, value))
                OnParameterChanged();
        }
    }

    private static bool FacadeUsesWindows(FacadeStyle style) => style is FacadeStyle.Windows or FacadeStyle.Mixed;

    public IReadOnlyList<ShapeOption> ShapeOptions { get; } = Footprint.All.Select(ShapeOption.Create).ToList();

    public string ShapeTitle => Footprint.Title(_shape);

    public FootprintShape Shape
    {
        get => _shape;
        set
        {
            if (!Set(ref _shape, value))
                return;
            Raise(nameof(ShapeTitle));
            WingWidth.IsVisible = Footprint.HasWings(value);
            if (_suspend == 0)
                FitWing();
            OnParameterChanged();
        }
    }

    /// <summary>A wing that suits one shape can be too wide for another one: a new shape must be valid at once.</summary>
    private void FitWing()
    {
        var (min, max) = Footprint.WingRange(_shape, Width.Value, Length.Value);
        if (!Footprint.HasWings(_shape) || !(min <= max) || (WingWidth.Value >= min && WingWidth.Value <= max))
            return;
        _suspend++;
        try
        {
            WingWidth.Value = WingWidth.Value < min ? min : Math.Max(min, Math.Floor(max));
        }
        finally
        {
            _suspend--;
        }
    }

    public IReadOnlyList<Preset> PresetOptions => Presets.All;

    /// <summary>Choosing a preset fills all fields. Editing a field afterwards clears the choice.</summary>
    public Preset? SelectedPreset
    {
        get => _selectedPreset;
        set
        {
            if (!Set(ref _selectedPreset, value) || value is null)
                return;
            ApplyParameters(value.Parameters);
            Revalidate();
            ScheduleLiveBuild();
            Growth++;
        }
    }

    /// <summary>When on, every parameter change rebuilds the model after a short pause.</summary>
    public bool LiveMode
    {
        get => _liveMode;
        set
        {
            if (!Set(ref _liveMode, value))
                return;
            if (value)
                ScheduleLiveBuild();
            else
                _liveTimer.Stop();
        }
    }

    public RelayCommand BuildCommand { get; }
    public RelayCommand ClearCommand { get; }

    public IReadOnlyList<string> ValidationErrors
    {
        get => _validationErrors;
        private set
        {
            _validationErrors = value;
            Raise();
            Raise(nameof(HasErrors));
        }
    }

    public bool HasErrors => _validationErrors.Count > 0;

    /// <summary>Error text from the last request, null when it succeeded.</summary>
    public string? BuildError
    {
        get => _buildError;
        private set
        {
            if (!Set(ref _buildError, value))
                return;
            Raise(nameof(HasBuildError));
        }
    }

    public bool HasBuildError => _buildError is not null;

    /// <summary>Notes from the last request, for example skipped columns.</summary>
    public IReadOnlyList<string> Warnings
    {
        get => _warnings;
        private set
        {
            _warnings = value;
            Raise();
            Raise(nameof(HasWarnings));
        }
    }

    public bool HasWarnings => _warnings.Count > 0;

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (Set(ref _isBusy, value))
                Raise(nameof(BuildButtonText));
        }
    }

    public string BuildButtonText => _isBusy ? "Працюю..." : "Побудувати";

    public bool HasResult
    {
        get => _hasResult;
        private set => Set(ref _hasResult, value);
    }

    public string FloorsText { get => _floorsText; private set => Set(ref _floorsText, value); }
    public string AreaText { get => _areaText; private set => Set(ref _areaText, value); }
    public string ElementsText { get => _elementsText; private set => Set(ref _elementsText, value); }
    public string ElapsedText { get => _elapsedText; private set => Set(ref _elapsedText, value); }
    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }

    /// <summary>Current input as parameters. May be invalid, see <see cref="ValidationErrors"/>.</summary>
    public BuildingParameters Parameters => new()
    {
        Floors = (int)Math.Round(Floors.Value),
        FloorHeight = FloorHeight.Value,
        Shape = _shape,
        Width = Width.Value,
        Length = Length.Value,
        WingWidth = WingWidth.Value,
        GridStepX = GridStepX.Value,
        GridStepY = GridStepY.Value,
        TaperPercent = TaperPercent.Value,
        Ledges = (int)Math.Round(Ledges.Value),
        TwistPerFloor = TwistPerFloor.Value,
        Facade = _facade,
        WindowStep = WindowStep.Value,
        Use = _use,
        Tone = _tone,
        Details = _hasDetails,
        Site = _hasSite,
    };

    private IEnumerable<NumberField> Fields =>
        [Floors, FloorHeight, Width, Length, WingWidth, GridStepX, GridStepY, TaperPercent, Ledges, TwistPerFloor, WindowStep];

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _liveTimer.Stop();
        _liveTimer.Tick -= OnLiveTick;
        DisposeDisplay();
        DisposePreview();
        _service.Completed -= OnCompleted;
    }

    private void OnParameterChanged()
    {
        if (_suspend > 0)
            return;
        if (_selectedPreset is not null)
        {
            _selectedPreset = null;
            Raise(nameof(SelectedPreset));
        }
        Revalidate();
        ScheduleLiveBuild();
    }

    /// <summary>The look is not a part of a preset or a variant, so the chosen one stays chosen.</summary>
    private void OnLookChanged()
    {
        Revalidate();
        ScheduleLiveBuild();
    }

    /// <summary>Fills every input at once. Raises no change handling until all fields are set.</summary>
    private void ApplyParameters(BuildingParameters p)
    {
        _suspend++;
        try
        {
            Floors.Value = p.Floors;
            FloorHeight.Value = p.FloorHeight;
            Shape = p.Shape;
            Width.Value = p.Width;
            Length.Value = p.Length;
            WingWidth.Value = p.WingWidth;
            GridStepX.Value = p.GridStepX;
            GridStepY.Value = p.GridStepY;
            TaperPercent.Value = p.TaperPercent;
            Ledges.Value = p.Ledges;
            TwistPerFloor.Value = p.TwistPerFloor;
            Facade = p.Facade;
            WindowStep.Value = p.WindowStep;
            Use = p.Use;
        }
        finally
        {
            _suspend--;
        }
    }

    /// <summary>Restarts the pause. The build runs once, after the last change.</summary>
    private void ScheduleLiveBuild()
    {
        _liveTimer.Stop();
        if (_liveMode && !HasErrors)
            _liveTimer.Start();
    }

    private void OnLiveTick(object? sender, EventArgs e)
    {
        _liveTimer.Stop();
        if (!_liveMode || HasErrors)
            return;

        // Cutting windows takes most of the build time, so moving a slider shows a draft with plain walls.
        // A change of the facade or its look is always built in full.
        var p = Parameters;
        if (p == _lastInput)
            return;
        var sameFacade = _lastInput is { } last && last.Facade == p.Facade && last.WindowStep == p.WindowStep
                         && last.Tone == p.Tone && last.Details == p.Details && last.Site == p.Site;
        Build(draft: sameFacade && p.Facade != FacadeStyle.Solid);
    }

    private void Revalidate()
    {
        ValidationErrors = ParameterValidator.Validate(Parameters);
        BuildCommand.RaiseCanExecuteChanged();
        QueuePreview();
        if (_hasBuilt && !_liveMode && Parameters != _lastInput)
            StatusText = "Параметри змінено. Натисни «Побудувати», щоб оновити модель у Revit.";
    }

    private void Build() => Build(draft: false);

    private void Build(bool draft)
    {
        _liveTimer.Stop();
        _displayTimer.Stop();
        if (HasErrors)
            return;
        var parameters = Parameters;
        var display = CurrentDisplay;
        _lastInput = parameters;
        if (draft)
            parameters = parameters with { Facade = FacadeStyle.Solid };
        _lastIsDraft = draft;
        StatusText = draft ? "Оновлюю чернетку..." : "Будую в Revit. Багато вікон може зайняти до пів хвилини.";
        Send(() => _service.RequestBuild(parameters, display));
    }

    private void Clear()
    {
        _liveTimer.Stop();
        _lastInput = null;
        Send(_service.RequestClear);
    }

    private void Send(Action request)
    {
        IsBusy = true;
        try
        {
            request();
        }
        catch (Exception ex)
        {
            IsBusy = false;
            BuildError = "Не вдалося надіслати запит у Revit: " + ex.Message;
        }
    }

    private void OnCompleted(BuildResult result)
    {
        if (_disposed)
            return;
        IsBusy = false;

        // Recoloring answers carry no floors or area and must not touch the build notes.
        if (result.Action == BuildAction.Display)
        {
            BuildError = result.Error;
            StatusText = result.Error is not null
                ? "Кольори не змінено."
                : string.Join(" ", ["Кольори оновлено.", .. result.Warnings ?? []]);
            return;
        }

        BuildError = result.Error;
        Warnings = result.Warnings ?? [];
        if (result.Error is not null)
        {
            _lastInput = null;
            StatusText = result.Action == BuildAction.Clear
                ? "Очищення не виконано."
                : "Будівлю не побудовано. Попередня модель лишилась без змін.";
            return;
        }

        if (result.Action == BuildAction.Clear)
        {
            FloorsText = "0";
            AreaText = "0 м²";
            ElementsText = "0";
            StatusText = $"Будівлю очищено, видалено елементів: {result.ElementCount}.";
            _hasBuilt = false;
            _displayTimer.Stop();
        }
        else
        {
            FloorsText = result.Floors.ToString(CultureInfo.InvariantCulture);
            AreaText = result.TotalArea.ToString("N0", Uk) + " м²";
            ElementsText = result.ElementCount.ToString(CultureInfo.InvariantCulture);
            StatusText = _lastIsDraft
                ? "Чернетка без вікон і скла. Натисни «Побудувати» для повного фасаду."
                : "Будівлю побудовано.";
            _hasBuilt = true;
            // The finished model matters more now than the preview that covers it.
            if (!_lastIsDraft)
                IsPreviewVisible = false;
        }
        ElapsedText = (result.ElapsedMs / 1000.0).ToString(result.ElapsedMs < 9950 ? "0.0" : "0", Uk) + " с";
        HasResult = true;
    }

    internal static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("uk-UA");
}
