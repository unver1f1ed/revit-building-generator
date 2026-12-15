using System.Windows;

namespace BuildingGen.Addin.UI;

public partial class GeneratorWindow : Window
{
    private const double ScreenMargin = 16;

    public GeneratorWindow(IBuildingService service)
    {
        InitializeComponent();
        PlaceInWorkArea();
        var viewModel = new GeneratorViewModel(service);
        DataContext = viewModel;
        Closed += (_, _) => viewModel.Dispose();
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
}
