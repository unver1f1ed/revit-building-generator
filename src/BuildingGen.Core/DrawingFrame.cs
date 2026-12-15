namespace BuildingGen.Core;

/// <summary>Part of space that plan and facade drawings must show, meters. Holds the building, its details, the site and the axes.</summary>
public sealed record DrawingFrame(double Left, double South, double Right, double North, double Bottom, double Top)
{
    /// <summary>Free space for axis names and level marks, meters.</summary>
    private const double Margin = 3;

    /// <summary>Facade marks stand this far from the largest possible building, so they never have to move, meters.</summary>
    public const double MarkDistance = 50;

    public static DrawingFrame For(BuildingParameters p, BuildingLayout layout)
    {
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(layout);
        var prisms = BuildingDetails.Calculate(p, layout).SelectMany(g => g.Prisms).ToList();
        var points = layout.Floors.SelectMany(f => f.Outline)
            .Concat(layout.Axes.SelectMany(a => new[] { a.Start, a.End }))
            .Concat(prisms.SelectMany(b => b.Outline))
            .ToList();
        var last = layout.Floors[^1];
        var roof = last.Elevation + last.Height;
        return new DrawingFrame(
            points.Min(v => v.X) - Margin, points.Min(v => v.Y) - Margin,
            points.Max(v => v.X) + Margin, points.Max(v => v.Y) + Margin,
            prisms.Select(b => b.Bottom).Append(0).Min() - Margin,
            prisms.Select(b => b.Top).Append(roof).Max() + Margin);
    }
}
