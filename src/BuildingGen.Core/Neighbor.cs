namespace BuildingGen.Core;

/// <summary>A plain box south of the building that takes sun away from it. Never built in the model.</summary>
/// <param name="Distance">Free space between the two buildings, meters.</param>
/// <param name="Height">Meters above the ground.</param>
public sealed record Neighbor(double Distance, double Height)
{
    public const double Depth = 15;

    /// <summary>Counter-clockwise outline. As wide as the building, measured over all its floors.</summary>
    public PlanPoint[] Outline(BuildingLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        var points = layout.Floors.SelectMany(f => f.Outline).ToList();
        double left = points.Min(p => p.X), right = points.Max(p => p.X);
        var north = points.Min(p => p.Y) - Distance;
        return [new(left, north - Depth), new(right, north - Depth), new(right, north), new(left, north)];
    }
}
