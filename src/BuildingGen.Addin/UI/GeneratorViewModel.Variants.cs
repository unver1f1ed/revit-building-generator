using BuildingGen.Core;

namespace BuildingGen.Addin.UI;

/// <summary>The "Підбір" tab: suggests buildings for an area and a plot.</summary>
public sealed partial class GeneratorViewModel
{
    private bool _isSearching;
    private int _searchVersion;
    private IReadOnlyList<VariantCard> _variantCards = [];
    private string? _variantNote;

    public NumberField TargetArea { get; private set; } = null!;
    public NumberField PlotWidth { get; private set; } = null!;
    public NumberField PlotLength { get; private set; } = null!;
    public NumberField MaxFloors { get; private set; } = null!;
    public RelayCommand FindCommand { get; private set; } = null!;

    public bool IsSearching
    {
        get => _isSearching;
        private set
        {
            if (!Set(ref _isSearching, value))
                return;
            FindCommand.RaiseCanExecuteChanged();
        }
    }

    public IReadOnlyList<VariantCard> VariantCards
    {
        get => _variantCards;
        private set
        {
            _variantCards = value;
            Raise();
            Raise(nameof(HasVariantCards));
        }
    }

    public bool HasVariantCards => _variantCards.Count > 0;

    /// <summary>Why the target cannot be met, or why nothing was found. Null when there is nothing to say.</summary>
    public string? VariantNote
    {
        get => _variantNote;
        private set
        {
            if (Set(ref _variantNote, value))
                Raise(nameof(HasVariantNote));
        }
    }

    public bool HasVariantNote => _variantNote is not null;

    private void InitializeVariants()
    {
        TargetArea = new NumberField("Бажана площа", "м²", 500, 20000, 100, 0, 6000, strictRange: false);
        PlotWidth = new NumberField("Ділянка, ширина", "м", 20, 120, 5, 0, 60, strictRange: false);
        PlotLength = new NumberField("Ділянка, довжина", "м", 20, 120, 5, 0, 48, strictRange: false);
        MaxFloors = new NumberField("Макс. поверхів", "", 1, ParameterLimits.MaxFloors, 1, 0, 12, isEditable: false);

        FindCommand = new RelayCommand(Find, () => !_isSearching);
        foreach (var field in new[] { TargetArea, PlotWidth, PlotLength, MaxFloors })
            field.Changed += () => FindCommand.RaiseCanExecuteChanged();
    }

    /// <summary>Runs the search off the UI thread and shows a card for every variant.</summary>
    private async void Find()
    {
        if (_isSearching)
            return;

        var request = new VariantRequest(TargetArea.Value, PlotWidth.Value, PlotLength.Value,
            (int)Math.Round(MaxFloors.Value), _city.Latitude);
        var version = ++_searchVersion;
        IsSearching = true;
        VariantNote = null;
        try
        {
            var result = await Task.Run(() => VariantFinder.Find(request));
            if (_disposed || version != _searchVersion)
                return;

            VariantCards = result.Variants
                .Select(v => new VariantCard(v, request.SiteWidth, request.SiteLength,
                    new RelayCommand(() => ShowVariant(v)), new RelayCommand(() => BuildVariant(v))))
                .ToList();
            VariantNote = result.Note;
        }
        catch (Exception ex)
        {
            if (!_disposed && version == _searchVersion)
            {
                VariantCards = [];
                VariantNote = "Не вдалося підібрати варіанти: " + ex.Message;
            }
        }
        finally
        {
            if (!_disposed && version == _searchVersion)
                IsSearching = false;
        }
    }

    private void ShowVariant(Variant variant)
    {
        ApplyVariant(variant);
        ScheduleLiveBuild();
        IsPreviewVisible = true;
        Growth++;
    }

    private void BuildVariant(Variant variant)
    {
        ApplyVariant(variant);
        Build();
    }

    /// <summary>Fills all fields. The chosen facade and use stay, because the search does not decide them.</summary>
    private void ApplyVariant(Variant variant)
    {
        if (_selectedPreset is not null)
        {
            _selectedPreset = null;
            Raise(nameof(SelectedPreset));
        }
        ApplyParameters(variant.Parameters with
        {
            Facade = _facade,
            WindowStep = WindowStep.HasError ? variant.Parameters.WindowStep : WindowStep.Value,
            Use = _use,
        });
        Revalidate();
    }
}
