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
        var floors = BuildFloors(parameters, outline, columns, elevations, floorArea);
        return new BuildingLayout(outline, elevations, axes, columns, floorArea, floors.Sum(f => f.Area))
        {
            Floors = floors
        };
    }

    /// <summary>Plain scale of floor <paramref name="index"/>: 1 at the bottom, 1 - taper at the top.</summary>
    internal static double FloorScale(BuildingParameters p, int index)
    {
        var count = p.Floors;
        if (count <= 1)
            return 1;
        var taper = p.TaperPercent / 100;
        if (p.Ledges <= 0)
            return 1 - taper * index / (count - 1);

        var groups = Math.Min(p.Ledges, count - 1) + 1;
        var group = index * groups / count;
        return 1 - taper * group / (groups - 1);
    }

    private static List<FloorPlan> BuildFloors(BuildingParameters p, PlanPoint[] baseOutline,
        IReadOnlyList<PlanPoint> groundColumns, double[] elevations, double groundArea)
    {
        double cx = p.Width / 2, cy = p.Length / 2;
        var floors = new List<FloorPlan>(p.Floors);
        var columns = groundColumns;
        for (var i = 0; i < p.Floors; i++)
        {
            var scale = FloorScale(p, i);
            var outline = Transform(baseOutline, cx, cy, scale, i * p.TwistPerFloor);
            if (i > 0)
                columns = columns.Where(c => Polygon.ContainsOrTouches(outline, c, ParameterLimits.Tolerance)).ToList();

            var use = UseOf(p.Use, i, p.Floors);
            floors.Add(new FloorPlan(
                elevations[i],
                p.FloorHeight,
                outline,
                BuildWalls(outline, p.Facade, i, p.WindowStep, p.Details && use == FloorUse.Residential),
                columns,
                scale == 1 ? groundArea : groundArea * scale * scale,
                use));
        }
        return floors;
    }

    /// <summary>Scales and turns the outline around the center of the bounding rectangle. Exact when nothing changes.</summary>
    private static PlanPoint[] Transform(PlanPoint[] outline, double cx, double cy, double scale, double angleDegrees)
    {
        if (scale == 1 && angleDegrees == 0)
            return outline;

        var angle = angleDegrees * Math.PI / 180;
        double cos = Math.Cos(angle), sin = Math.Sin(angle);
        return outline.Select(v =>
        {
            double dx = v.X - cx, dy = v.Y - cy;
            return new PlanPoint(cx + scale * (dx * cos - dy * sin), cy + scale * (dx * sin + dy * cos));
        }).ToArray();
    }

    private static FloorUse UseOf(BuildingUse use, int floor, int floorCount)
    {
        switch (use)
        {
            case BuildingUse.Office:
                return FloorUse.Office;
            case BuildingUse.Residential:
                return floorCount == 1 ? FloorUse.Residential : floor == 0 ? FloorUse.Retail : FloorUse.Residential;
            default:
                if (floor == 0)
                    return FloorUse.Retail;
                var upper = floorCount - 1;
                var offices = (upper + 2) / 3;
                return floor <= offices ? FloorUse.Office : FloorUse.Residential;
        }
    }

    /// <summary>Length of the solid wall that holds the entrance door in a glass ground floor, meters.</summary>
    private const double DoorBay = 3;

    /// <summary>A window center is never closer than this to a wall end, meters.</summary>
    private const double WindowEdgeMargin = 1;

    /// <summary>A window center is never closer than this to the door, meters.</summary>
    private const double DoorWindowGap = 1.8;

    internal const double BalconyWidth = 2.6;

    /// <summary>A balcony next to an inner corner must not run into the other wall, meters.</summary>
    private const double BalconyEdgeMargin = BalconyWidth / 2 + BuildingDetails.BalconyDepth + 0.3;

    /// <summary>With windows closer than this a balcony would cover the windows next to it, meters.</summary>
    private const double MinBalconyStep = 2.4;

    private static List<WallSegment> BuildWalls(PlanPoint[] outline, FacadeStyle style, int floor, double windowStep, bool balconies)
    {
        var glass = style == FacadeStyle.Glass || (style == FacadeStyle.Mixed && floor == 0);
        var windows = style == FacadeStyle.Windows || (style == FacadeStyle.Mixed && floor > 0);
        var walls = new List<WallSegment>();

        for (var k = 0; k < outline.Length; k++)
        {
            PlanPoint a = outline[k], b = outline[(k + 1) % outline.Length];
            var length = Distance(a, b);
            var entrance = floor == 0 && k == 0;

            if (glass)
            {
                if (!entrance)
                {
                    walls.Add(new WallSegment(a, b, WallFill.Glass, []));
                    continue;
                }
                var before = (length - DoorBay) / 2;
                var p1 = Lerp(a, b, before / length);
                var p2 = Lerp(a, b, (before + DoorBay) / length);
                walls.Add(new WallSegment(a, p1, WallFill.Glass, []));
                walls.Add(new WallSegment(p1, p2, WallFill.Solid, [new WallOpening(OpeningKind.Door, DoorBay / 2)]));
                walls.Add(new WallSegment(p2, b, WallFill.Glass, []));
                continue;
            }

            var openings = new List<WallOpening>();
            if (entrance)
                openings.Add(new WallOpening(OpeningKind.Door, length / 2));
            if (windows)
            {
                var index = 0;
                foreach (var offset in WindowOffsets(length, windowStep))
                {
                    // Every second window above the ground floor of a residential building is a balcony door.
                    var balcony = balconies && floor > 0 && windowStep >= MinBalconyStep && index++ % 2 == 1
                                  && offset >= BalconyEdgeMargin && length - offset >= BalconyEdgeMargin;
                    if (!entrance || Math.Abs(offset - length / 2) >= DoorWindowGap - 1e-9)
                        openings.Add(new WallOpening(balcony ? OpeningKind.BalconyDoor : OpeningKind.Window, offset));
                }
            }
            openings.Sort((x, y) => x.Offset.CompareTo(y.Offset));
            walls.Add(new WallSegment(a, b, WallFill.Solid, openings));
        }
        return walls;
    }

    /// <summary>Evenly spread window centers, the group centered on the wall.</summary>
    private static IEnumerable<double> WindowOffsets(double length, double step)
    {
        var span = length - 2 * WindowEdgeMargin;
        if (span < -ParameterLimits.Tolerance)
            yield break;
        var count = (int)Math.Floor(span / step + 1e-9) + 1;
        for (var j = 0; j < count; j++)
            yield return length / 2 + (j - (count - 1) / 2.0) * step;
    }

    private static double Distance(PlanPoint a, PlanPoint b) => Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));

    private static PlanPoint Lerp(PlanPoint a, PlanPoint b, double t) => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);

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

    internal static PlanPoint[] BuildOutline(BuildingParameters p)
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
