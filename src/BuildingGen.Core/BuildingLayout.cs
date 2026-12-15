namespace BuildingGen.Core;

/// <summary>Point in plan, meters.</summary>
public readonly record struct PlanPoint(double X, double Y);

public sealed record GridAxis(string Name, PlanPoint Start, PlanPoint End);

/// <summary>Everything needed to build the model. Meters and square meters.</summary>
/// <param name="Outline">Outline vertices, counter-clockwise, first vertex not repeated.</param>
/// <param name="LevelElevations">One elevation per floor, starting at 0. No roof level.</param>
/// <param name="Axes">Grid axes with their final names (GEN-1.., GEN-A..).</param>
/// <param name="Columns">Column positions on one floor.</param>
/// <param name="FloorArea">Area of one floor.</param>
/// <param name="TotalArea">Area of all floors, roof excluded.</param>
public sealed record BuildingLayout(
    IReadOnlyList<PlanPoint> Outline,
    IReadOnlyList<double> LevelElevations,
    IReadOnlyList<GridAxis> Axes,
    IReadOnlyList<PlanPoint> Columns,
    double FloorArea,
    double TotalArea);
