using System.ComponentModel;
using System.Windows;
using Microsoft.Win32;

namespace BuildingGen.Addin.UI;

public partial class GeneratorWindow : Window
{
    private const double ScreenMargin = 16;

    /// <summary>Same as the width of the preview panel in the markup.</summary>
    private const double PreviewWidth = 380;

    private readonly GeneratorViewModel _viewModel;
    private readonly double _fullMinHeight;
    private double _fullHeight;
    private bool _previewShown = true;

    public GeneratorWindow(IBuildingService service)
    {
        InitializeComponent();
        _fullMinHeight = MinHeight;
        PlaceInWorkArea();
        _viewModel = new GeneratorViewModel(service);
        DataContext = _viewModel;
        _viewModel.PropertyChanged += OnViewModelChanged;
        Closed += (_, _) =>
        {
            _viewModel.PropertyChanged -= OnViewModelChanged;
            _viewModel.Dispose();
        };
    }

    /// <summary>Fits the window to the work area and docks it to the right, leaving the model view free.</summary>
    private void PlaceInWorkArea()
    {
        var area = SystemParameters.WorkArea;
        Width = Math.Min(Width, area.Width - 2 * ScreenMargin);
        Height = Math.Min(Height, area.Height - 2 * ScreenMargin);
        MaxHeight = area.Height;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = area.Right - Width - ScreenMargin;
        Top = area.Top + ScreenMargin;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (WindowState != WindowState.Normal)
            return;
        if (e.PropertyName == nameof(GeneratorViewModel.ShowPreviewPanel))
            ResizeForPreview(_viewModel.ShowPreviewPanel);
        else if (e.PropertyName == nameof(GeneratorViewModel.ShowTabs))
            ResizeForTabs(_viewModel.ShowTabs);
    }

    /// <summary>The panel opens to the left: the controls stay under the mouse.</summary>
    private void ResizeForPreview(bool visible)
    {
        if (visible == _previewShown)
            return;
        _previewShown = visible;
        var right = Left + ActualWidth;
        Width = Math.Max(MinWidth, ActualWidth + (visible ? PreviewWidth : -PreviewWidth));
        Left = Math.Max(SystemParameters.WorkArea.Left, right - Width);
    }

    private void ResizeForTabs(bool visible)
    {
        if (visible)
        {
            SizeToContent = SizeToContent.Manual;
            MinHeight = _fullMinHeight;
            Height = _fullHeight;
            // A compact window is often kept at the bottom of the screen.
            Top = Math.Max(SystemParameters.WorkArea.Top, Math.Min(Top, SystemParameters.WorkArea.Bottom - _fullHeight));
            return;
        }
        _fullHeight = ActualHeight;
        MinHeight = 0;
        SizeToContent = SizeToContent.Height;
    }

    private void OnSaveTable(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Зберегти таблицю поверхів",
            Filter = "Таблиця CSV (*.csv)|*.csv",
            FileName = "Будівля.csv",
        };
        if (dialog.ShowDialog(this) == true)
            _viewModel.SaveTable(dialog.FileName);
    }
}
