using Autodesk.Revit.DB;

namespace BuildingGen.Addin;

/// <summary>Removes warnings silently and rolls the transaction back on errors, so Revit shows no dialogs.</summary>
internal sealed class FailureCleaner : IFailuresPreprocessor
{
    /// <summary>Text of the errors that caused a roll back, null if there were none.</summary>
    public string? ErrorText { get; private set; }

    public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
    {
        failuresAccessor.DeleteAllWarnings();

        var errors = failuresAccessor.GetFailureMessages()
            .Select(m => m.GetDescriptionText())
            .Where(text => !string.IsNullOrWhiteSpace(text))
            .Distinct()
            .ToList();
        if (failuresAccessor.GetFailureMessages().Count == 0)
        {
            return FailureProcessingResult.Continue;
        }

        ErrorText = errors.Count > 0 ? string.Join("; ", errors) : "Revit повідомив про помилку без опису";
        return FailureProcessingResult.ProceedWithRollBack;
    }
}
