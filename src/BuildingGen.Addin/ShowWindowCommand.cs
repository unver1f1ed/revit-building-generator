using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace BuildingGen.Addin;

[Transaction(TransactionMode.Manual)]
public sealed class ShowWindowCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        try
        {
            App.ShowWindow(commandData.Application);
            return Result.Succeeded;
        }
        catch (Exception ex)
        {
            message = "Не вдалося відкрити вікно: " + ex.Message;
            return Result.Failed;
        }
    }
}
