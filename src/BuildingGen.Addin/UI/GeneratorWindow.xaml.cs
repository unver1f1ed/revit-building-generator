using System.Windows;

namespace BuildingGen.Addin.UI;

public partial class GeneratorWindow : Window
{
    public GeneratorWindow(IBuildingService service)
    {
        InitializeComponent();
    }
}
