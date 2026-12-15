namespace BuildingGen.Core;

/// <summary>Point in plan, meters.</summary>
public readonly record struct PlanPoint(double X, double Y);

public sealed record GridAxis(string Name, PlanPoint Start, PlanPoint End);

public enum WallFill
{
    Solid,
    Glass
}

public enum OpeningKind
{
    Window,

    /// <summary>The entrance.</summary>
    Door,

    /// <summary>Leads to a balcony or a terrace.</summary>
    BalconyDoor
}

public enum FloorUse
{
    Retail,
    Office,
    Residential
}

/// <param name="Offset">Distance from the wall start to the opening center, meters.</param>
public sealed record WallOpening(OpeningKind Kind, double Offset);

/// <summary>One straight wall of one floor. The outside is to the right of the Start to End direction.</summary>
/// <param name="Openings">Windows and doors. Always empty for glass walls.</param>
public sealed record WallSegment(PlanPoint Start, PlanPoint End, WallFill Fill, IReadOnlyList<WallOpening> Openings);

/// <summary>Everything that stands on one level.</summary>
/// <param name="Outline">Outline of this floor, counter-clockwise, first vertex not repeated.</param>
/// <param name="Walls">Walls along the outline in the same order. An edge can be split into several walls.</param>
/// <param name="Columns">Columns of this floor. Each one stands on a column of the floor below.</param>
public sealed record FloorPlan(
    double Elevation,
    double Height,
    IReadOnlyList<PlanPoint> Outline,
    IReadOnlyList<WallSegment> Walls,
    IReadOnlyList<PlanPoint> Columns,
    double Area,
    FloorUse Use);

/// <summary>Everything needed to build the model. Meters and square meters.</summary>
/// <param name="Outline">Ground floor outline vertices, counter-clockwise, first vertex not repeated.</param>
/// <param name="LevelElevations">One elevation per floor, starting at 0. No roof level.</param>
/// <param name="Axes">Grid axes with their final names (GEN-1.., GEN-A..).</param>
/// <param name="Columns">Column positions on the ground floor.</param>
/// <param name="FloorArea">Area of the ground floor.</param>
/// <param name="TotalArea">Area of all floors, roof excluded.</param>
public sealed record BuildingLayout(
    IReadOnlyList<PlanPoint> Outline,
    IReadOnlyList<double> LevelElevations,
    IReadOnlyList<GridAxis> Axes,
    IReadOnlyList<PlanPoint> Columns,
    double FloorArea,
    double TotalArea)
{
    /// <summary>One plan per floor, bottom to top.</summary>
    public required IReadOnlyList<FloorPlan> Floors { get; init; }
}
