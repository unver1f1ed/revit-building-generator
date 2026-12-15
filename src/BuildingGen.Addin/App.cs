using Autodesk.Revit.UI;

namespace BuildingGen.Addin;

public sealed class App : IExternalApplication
{
    public Result OnStartup(UIControlledApplication application) => Result.Succeeded;

    public Result OnShutdown(UIControlledApplication application) => Result.Succeeded;
}
