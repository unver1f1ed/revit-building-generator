using System.Globalization;
using BuildingGen.Core;

namespace BuildingGen.Addin.UI;

public sealed record ShapeOption(FootprintShape Shape, string Title);

public sealed class GeneratorViewModel : NotifyObject, IDisposable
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

        foreach (var field in Fields)
            field.Changed += OnParameterChanged;

        BuildCommand = new RelayCommand(Build, () => !HasErrors);
        ClearCommand = new RelayCommand(Clear);

        _liveTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(LiveDelayMs) };
        _liveTimer.Tick += OnLiveTick;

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

    public IReadOnlyList<ShapeOption> ShapeOptions { get; } =
    [
        new(FootprintShape.Rectangle, "Прямокутник"),
        new(FootprintShape.L, "L-подібна"),
        new(FootprintShape.U, "U-подібна"),
    ];

    public FootprintShape Shape
    {
        get => _shape;
        set
        {
            if (!Set(ref _shape, value))
                return;
            WingWidth.IsVisible = value != FootprintShape.Rectangle;
            OnParameterChanged();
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
            ApplyPreset(value.Parameters);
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
                Build();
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
        private set => Set(ref _isBusy, value);
    }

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
    };

    private IEnumerable<NumberField> Fields => [Floors, FloorHeight, Width, Length, WingWidth, GridStepX, GridStepY];

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _liveTimer.Stop();
        _liveTimer.Tick -= OnLiveTick;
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

    private void ApplyPreset(BuildingParameters p)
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
        }
        finally
        {
            _suspend--;
        }
        Revalidate();
        ScheduleLiveBuild();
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
        if (_liveMode && !HasErrors)
            Build();
    }

    private void Revalidate()
    {
        ValidationErrors = ParameterValidator.Validate(Parameters);
        BuildCommand.RaiseCanExecuteChanged();
    }

    private void Build()
    {
        _liveTimer.Stop();
        if (HasErrors)
            return;
        Send(() => _service.RequestBuild(Parameters, DisplayOptions.Plain));
    }

    private void Clear()
    {
        _liveTimer.Stop();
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
        BuildError = result.Error;
        Warnings = result.Warnings ?? [];
        if (result.Error is not null)
        {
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
        }
        else
        {
            FloorsText = result.Floors.ToString(CultureInfo.InvariantCulture);
            AreaText = result.TotalArea.ToString("N0", Uk) + " м²";
            ElementsText = result.ElementCount.ToString(CultureInfo.InvariantCulture);
            StatusText = "Будівлю побудовано.";
        }
        ElapsedText = result.ElapsedMs.ToString(CultureInfo.InvariantCulture) + " мс";
        HasResult = true;
    }

    private static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("uk-UA");
}
