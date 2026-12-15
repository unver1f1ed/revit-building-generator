using BuildingGen.Core;

namespace BuildingGen.Addin;

/// <summary>
/// Boundary between the window and Revit. Requests return immediately, the work runs later
/// in Revit's API context. Only the latest pending request is executed.
/// </summary>
public interface IBuildingService
{
    void RequestBuild(BuildingParameters parameters, DisplayOptions display);

    /// <summary>Recolors the building made by the last build, without rebuilding it.</summary>
    void RequestDisplay(DisplayOptions display);

    void RequestClear();

    /// <summary>Raised on the UI thread after every executed request, successful or not.</summary>
    event Action<BuildResult>? Completed;
}

public enum BuildAction
{
    Build,
    Clear,
    Display
}

/// <param name="Error">User-facing text in Ukrainian, null on success.</param>
/// <param name="Warnings">User-facing notes in Ukrainian, for example skipped columns.</param>
/// <param name="Floors">Number of floors built, 0 for Clear and Display.</param>
/// <param name="TotalArea">Square meters, 0 for Clear and Display.</param>
/// <param name="ElementCount">Elements created by Build, deleted by Clear or recolored by Display.</param>
public sealed record BuildResult(
    BuildAction Action,
    string? Error,
    IReadOnlyList<string> Warnings,
    int Floors,
    double TotalArea,
    int ElementCount,
    long ElapsedMs)
{
    public bool Success => Error is null;
}
