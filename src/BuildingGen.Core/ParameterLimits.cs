namespace BuildingGen.Core;

/// <summary>Allowed input ranges, shared by the validator and the window.</summary>
public static class ParameterLimits
{
    public const int MinFloors = 1;
    public const int MaxFloors = 30;

    public const double MinFloorHeight = 2.7;
    public const double MaxFloorHeight = 5.0;

    public const double MinSize = 10;
    public const double MaxSize = 80;

    public const double MinWingWidth = 3;

    /// <summary>The wing must leave at least this much of the footprint free (meters).</summary>
    public const double MinWingClearance = 1;

    public const double MinGridStep = 4;
    public const double MaxGridStep = 12;

    public const double MaxTaperPercent = 60;
    public const int MaxLedges = 5;
    public const double MaxTwistPerFloor = 8;

    public const double MinWindowStep = 1.5;
    public const double MaxWindowStep = 6;

    /// <summary>The narrowest part of the top floor must stay at least this wide (meters).</summary>
    public const double MinTopWidth = 2;

    /// <summary>Tolerance for comparisons, meters.</summary>
    public const double Tolerance = 1e-6;
}
