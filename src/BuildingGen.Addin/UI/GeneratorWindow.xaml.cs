using System.Windows;

namespace BuildingGen.Addin.UI;

public partial class GeneratorWindow : Window
{
    public GeneratorWindow(IBuildingService service)
    {
        InitializeComponent();
        var viewModel = new GeneratorViewModel(service);
        DataContext = viewModel;
        Closed += (_, _) => viewModel.Dispose();
    }
}
