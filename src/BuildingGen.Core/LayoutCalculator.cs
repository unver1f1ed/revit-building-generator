namespace BuildingGen.Core;

public static class LayoutCalculator
{
    /// <exception cref="ArgumentException">Parameters do not pass <see cref="ParameterValidator"/>.</exception>
    public static BuildingLayout Calculate(BuildingParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var errors = ParameterValidator.Validate(parameters);
        if (errors.Count > 0)
            throw new ArgumentException(string.Join(Environment.NewLine, errors), nameof(parameters));

        var outline = BuildOutline(parameters);
        var elevations = new double[parameters.Floors];
        for (var i = 0; i < elevations.Length; i++)
            elevations[i] = i * parameters.FloorHeight;

        var floorArea = Area(parameters);
        return new BuildingLayout(
            outline,
            elevations,
            Array.Empty<GridAxis>(),
            Array.Empty<PlanPoint>(),
            floorArea,
            floorArea * parameters.Floors);
    }

    private static PlanPoint[] BuildOutline(BuildingParameters p)
    {
        double w = p.Width, l = p.Length, t = p.WingWidth;
        return p.Shape switch
        {
            FootprintShape.Rectangle => [new(0, 0), new(w, 0), new(w, l), new(0, l)],
            FootprintShape.L => [new(0, 0), new(w, 0), new(w, t), new(t, t), new(t, l), new(0, l)],
            _ => [new(0, 0), new(w, 0), new(w, l), new(w - t, l), new(w - t, t), new(t, t), new(t, l), new(0, l)],
        };
    }

    private static double Area(BuildingParameters p) => p.Shape switch
    {
        FootprintShape.Rectangle => p.Width * p.Length,
        FootprintShape.L => p.Width * p.WingWidth + (p.Length - p.WingWidth) * p.WingWidth,
        _ => p.Width * p.Length - (p.Width - 2 * p.WingWidth) * (p.Length - p.WingWidth),
    };
}
