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

        var xs = AxisPositions(parameters.Width, parameters.GridStepX);
        var ys = AxisPositions(parameters.Length, parameters.GridStepY);

        var axes = new List<GridAxis>();
        for (var i = 0; i < xs.Count; i++)
            axes.Add(new GridAxis($"GEN-{i + 1}",
                new PlanPoint(xs[i], -AxisOverhang), new PlanPoint(xs[i], parameters.Length + AxisOverhang)));
        for (var j = 0; j < ys.Count; j++)
            axes.Add(new GridAxis($"GEN-{Letters(j)}",
                new PlanPoint(-AxisOverhang, ys[j]), new PlanPoint(parameters.Width + AxisOverhang, ys[j])));

        var columns = new List<PlanPoint>();
        foreach (var y in ys)
        foreach (var x in xs)
        {
            var point = new PlanPoint(x, y);
            if (Polygon.ContainsOrTouches(outline, point, ParameterLimits.Tolerance))
                columns.Add(point);
        }

        var floorArea = Area(parameters);
        // Stub: straight building with solid walls. Taper, ledges, twist, facade and use come next.
        var walls = outline.Select((start, i) =>
            new WallSegment(start, outline[(i + 1) % outline.Length], WallFill.Solid, [])).ToList();
        var floors = elevations.Select(z =>
            new FloorPlan(z, parameters.FloorHeight, outline, walls, columns, floorArea, FloorUse.Office)).ToList();
        return new BuildingLayout(outline, elevations, axes, columns, floorArea, floorArea * parameters.Floors)
        {
            Floors = floors
        };
    }

    /// <summary>Grid lines stick out of the outline by this much, meters.</summary>
    private const double AxisOverhang = 2;

    /// <summary>Remainder shorter than this is merged into the last grid bay, meters.</summary>
    private const double MinEdgeBay = 1;

    /// <summary>Positions 0, s, 2s.. up to the edge; the edge always gets an axis.</summary>
    private static List<double> AxisPositions(double size, double step)
    {
        const double tol = ParameterLimits.Tolerance;
        var positions = new List<double>();
        for (var i = 0; i * step <= size + tol; i++)
            positions.Add(i * step);

        var last = positions.Count - 1;
        var gap = size - positions[last];
        if (gap <= tol)
            positions[last] = size;
        else if (last > 0 && gap < MinEdgeBay - tol)
            positions[last] = size;
        else
            positions.Add(size);
        return positions;
    }

    /// <summary>A, B, .. Z, AA, AB, ..</summary>
    private static string Letters(int index)
    {
        var name = "";
        for (var n = index + 1; n > 0; n = (n - 1) / 26)
            name = (char)('A' + (n - 1) % 26) + name;
        return name;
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
