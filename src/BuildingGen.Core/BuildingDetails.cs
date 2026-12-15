namespace BuildingGen.Core;

public enum DetailMaterial
{
    /// <summary>Same as the upper walls.</summary>
    Wall,
    Trim,
    Plinth,
    Metal,
    Aluminium,
    Railing,

    /// <summary>Panes of windows and doors. Not used for bodies.</summary>
    Glazing,
    Roof,
    Deck,
    Paving,
    Lawn,
    Foliage,
    Bark
}

public enum DetailKind
{
    /// <summary>Bands, plinth, window surrounds, mullions and the entrance.</summary>
    Facade,
    Balconies,

    /// <summary>Parapet, terraces and equipment.</summary>
    Roof,
    Ground,
    Trees
}

/// <summary>An upright body. All lengths are in meters.</summary>
/// <param name="Outline">Counter-clockwise, first vertex not repeated.</param>
/// <param name="Hole">Inner outline of a ring. Always has as many vertices as the outline, in the same order.</param>
/// <param name="TopScale">Size of the top relative to the bottom. Never used together with a hole.</param>
public sealed record DetailPrism(
    DetailMaterial Material,
    IReadOnlyList<PlanPoint> Outline,
    double Bottom,
    double Top,
    IReadOnlyList<PlanPoint>? Hole = null,
    double TopScale = 1)
{
    /// <summary>Outline at the top, scaled around the middle of the bottom.</summary>
    public IReadOnlyList<PlanPoint> TopOutline
    {
        get
        {
            if (TopScale == 1)
                return Outline;
            double cx = Outline.Average(p => p.X), cy = Outline.Average(p => p.Y);
            return Outline.Select(p => new PlanPoint(cx + (p.X - cx) * TopScale, cy + (p.Y - cy) * TopScale)).ToList();
        }
    }
}

/// <param name="Floor">Index of the floor, -1 for the surroundings.</param>
public sealed record DetailGroup(DetailKind Kind, int Floor, IReadOnlyList<DetailPrism> Prisms);

/// <summary>Sizes that depend on the types found in the Revit project. Defaults are nominal.</summary>
/// <param name="WallHalf">Half of the solid wall thickness. The outline runs in the middle of the wall.</param>
public sealed record DetailSizes(
    double WallHalf = 0.1,
    double WindowWidth = BuildingMetrics.WindowWidth,
    double WindowHeight = BuildingMetrics.WindowHeight,
    double WindowSill = 0.9);

/// <summary>Architectural details around the plain walls and slabs.</summary>
public static class BuildingDetails
{
    /// <summary>The ground lies below the first floor when the building has a plinth, meters.</summary>
    public const double PlinthHeight = 0.45;

    /// <summary>Largest distance between glass panel lines, meters. The panels of a wall are equal.</summary>
    public const double GlassPanel = 1.5;

    public const double BalconyDepth = 1.3;

    /// <summary>The entrance keeps this much of the wall on both sides of the door free, meters.</summary>
    private const double PorchHalf = 1.8;

    /// <summary>A step back of the floor above at least this deep becomes a terrace, meters.</summary>
    internal const double MinTerrace = 0.6;

    private const double GlassHalf = 0.04;
    private const double SiteMargin = 9;

    public static double GroundLevel(BuildingParameters p) => p.Details ? -PlinthHeight : 0;

    public static IReadOnlyList<DetailGroup> Calculate(BuildingParameters p, BuildingLayout layout, DetailSizes? sizes = null)
    {
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(layout);
        var s = sizes ?? new DetailSizes();
        var groups = new List<DetailGroup>();
        var floors = layout.Floors;
        if (p.Details)
        {
            for (var i = 0; i < floors.Count; i++)
            {
                Add(DetailKind.Facade, i, Facade(floors[i], i, i == floors.Count - 1, s));
                var terrace = i > 0 && Setback(floors[i - 1].Outline, floors[i].Outline) >= MinTerrace;
                Add(DetailKind.Balconies, i, terrace ? [] : Balconies(floors[i], s));
                if (terrace)
                    Add(DetailKind.Roof, i, Terrace(floors[i - 1], floors[i], s));
            }
            Add(DetailKind.Roof, floors.Count - 1, Roof(floors[^1], floors.Count, s));
        }
        if (p.Site)
        {
            Add(DetailKind.Ground, -1, Ground(p, layout, s));
            Add(DetailKind.Trees, -1, Trees(p, layout));
        }
        return groups;

        void Add(DetailKind kind, int floor, List<DetailPrism> prisms)
        {
            if (prisms.Count > 0)
                groups.Add(new DetailGroup(kind, floor, prisms));
        }
    }

    // ---- facade ----

    private static List<DetailPrism> Facade(FloorPlan floor, int index, bool last, DetailSizes s)
    {
        var result = new List<DetailPrism>();
        var outline = floor.Outline;
        double bottom = floor.Elevation, top = bottom + floor.Height;
        var glass = IsGlass(floor);

        if (index == 0)
            result.Add(Ring(DetailMaterial.Plinth, outline, 0, s.WallHalf + 0.08, -PlinthHeight, 0));
        if (glass)
            result.Add(Ring(DetailMaterial.Metal, outline, 0, 0.1, top - 0.45, top));
        else if (last)
            result.Add(Ring(DetailMaterial.Trim, outline, 0, s.WallHalf + 0.22, top - 0.3, top));
        else
            result.Add(Ring(DetailMaterial.Trim, outline, 0, s.WallHalf + 0.06, top - 0.25, top));

        foreach (var wall in floor.Walls)
        {
            var line = new WallLine(wall);
            if (wall.Fill == WallFill.Glass)
            {
                // The lines of the panels are in the same places in the Revit curtain wall.
                var parts = PanelCount(line.Length);
                for (var k = 1; k < parts; k++)
                {
                    var at = line.Length * k / parts;
                    result.Add(line.Box(DetailMaterial.Aluminium, at - 0.035, at + 0.035, -0.03, 0.16, bottom, top));
                }
                continue;
            }

            foreach (var opening in wall.Openings)
            {
                if (opening.Kind == OpeningKind.Window)
                    Surround(result, line, opening.Offset, bottom, s);
                else if (opening.Kind == OpeningKind.Door)
                    Entrance(result, line, opening.Offset, floor.Height, s);
            }
        }

        if (glass)
            for (var k = 0; k < outline.Count; k++)
                result.Add(new WallLine(outline[k], outline[(k + 1) % outline.Count])
                    .Box(DetailMaterial.Aluminium, -0.09, 0.09, -0.09, 0.09, bottom, top));
        return result;
    }

    public static int PanelCount(double length) => Math.Max(1, (int)Math.Ceiling(length / GlassPanel - 1e-6));

    private static bool IsGlass(FloorPlan floor) => floor.Walls.Any(w => w.Fill == WallFill.Glass);

    private static void Surround(List<DetailPrism> result, WallLine line, double at, double bottom, DetailSizes s)
    {
        const double frame = 0.1;
        double half = s.WindowWidth / 2, low = bottom + s.WindowSill, high = low + s.WindowHeight;
        double back = s.WallHalf - 0.02, front = s.WallHalf + 0.05;
        result.Add(line.Box(DetailMaterial.Trim, at - half - frame, at + half + frame, back, front, high, high + frame));
        result.Add(line.Box(DetailMaterial.Trim, at - half - frame, at - half, back, front, low, high));
        result.Add(line.Box(DetailMaterial.Trim, at + half, at + half + frame, back, front, low, high));
        result.Add(line.Box(DetailMaterial.Trim, at - half - 0.14, at + half + 0.14, back, s.WallHalf + 0.12, low - 0.07, low));
    }

    /// <summary>Porch with steps, two posts and a canopy.</summary>
    private static void Entrance(List<DetailPrism> result, WallLine line, double at, double height, DetailSizes s)
    {
        const int steps = 3;
        const double tread = 0.35, depth = 1.8;
        var edge = s.WallHalf + depth;
        for (var k = 0; k < steps; k++)
        {
            var top = -0.02 - k * (PlinthHeight - 0.02) / steps;
            var from = k == 0 ? 0 : edge + (k - 1) * tread;
            result.Add(line.Box(DetailMaterial.Paving, at - PorchHalf, at + PorchHalf, from, edge + k * tread, -PlinthHeight, top));
        }

        var canopy = Math.Min(2.6, height - 0.5);
        result.Add(line.Box(DetailMaterial.Metal, at - PorchHalf, at + PorchHalf, 0, edge - 0.1, canopy, canopy + 0.16));
        foreach (var side in new[] { -1, 1 })
        {
            var post = at + side * (PorchHalf - 0.15);
            result.Add(line.Box(DetailMaterial.Metal, post - 0.05, post + 0.05, edge - 0.35, edge - 0.25, -0.02, canopy));
        }
    }

    private static List<DetailPrism> Balconies(FloorPlan floor, DetailSizes s)
    {
        var result = new List<DetailPrism>();
        var z = floor.Elevation;
        foreach (var wall in floor.Walls)
        {
            var line = new WallLine(wall);
            foreach (var opening in wall.Openings.Where(o => o.Kind == OpeningKind.BalconyDoor))
            {
                double a = opening.Offset - LayoutCalculator.BalconyWidth / 2, b = opening.Offset + LayoutCalculator.BalconyWidth / 2;
                var edge = s.WallHalf + BalconyDepth;
                result.Add(line.Box(DetailMaterial.Trim, a, b, 0, edge, z - 0.2, z - 0.02));
                // Glass on three sides, a rail on top and a post in every corner.
                result.Add(line.Box(DetailMaterial.Railing, a + 0.06, b - 0.06, edge - 0.06, edge - 0.03, z + 0.06, z + 0.98));
                result.Add(line.Box(DetailMaterial.Railing, a + 0.03, a + 0.06, s.WallHalf, edge - 0.06, z + 0.06, z + 0.98));
                result.Add(line.Box(DetailMaterial.Railing, b - 0.06, b - 0.03, s.WallHalf, edge - 0.06, z + 0.06, z + 0.98));
                result.Add(line.Box(DetailMaterial.Metal, a, b, edge - 0.08, edge - 0.01, z + 1, z + 1.05));
                result.Add(line.Box(DetailMaterial.Metal, a, a + 0.07, s.WallHalf, edge - 0.08, z + 1, z + 1.05));
                result.Add(line.Box(DetailMaterial.Metal, b - 0.07, b, s.WallHalf, edge - 0.08, z + 1, z + 1.05));
                result.Add(line.Box(DetailMaterial.Metal, a + 0.01, a + 0.06, edge - 0.07, edge - 0.02, z - 0.02, z + 1));
                result.Add(line.Box(DetailMaterial.Metal, b - 0.06, b - 0.01, edge - 0.07, edge - 0.02, z - 0.02, z + 1));
            }
        }
        return result;
    }

    // ---- roof ----

    /// <summary>Paving and a railing on the part of the lower floor that the upper one leaves free.</summary>
    private static List<DetailPrism> Terrace(FloorPlan below, FloorPlan floor, DetailSizes s)
    {
        var z = floor.Elevation;
        var result = new List<DetailPrism>
        {
            new(DetailMaterial.Deck, Offset(below.Outline, -0.15), z, z + 0.04, Offset(floor.Outline, s.WallHalf)),
            Ring(DetailMaterial.Railing, below.Outline, -0.065, -0.035, z + 0.06, z + 0.98),
            Ring(DetailMaterial.Metal, below.Outline, -0.09, -0.01, z + 1, z + 1.05),
        };
        for (var k = 0; k < below.Outline.Count; k++)
        {
            var line = new WallLine(below.Outline[k], below.Outline[(k + 1) % below.Outline.Count]);
            var parts = Math.Max(1, (int)Math.Ceiling(line.Length / 2));
            for (var j = 0; j < parts; j++)
            {
                var at = Math.Max(0.05, line.Length * j / parts);
                result.Add(line.Box(DetailMaterial.Metal, at - 0.025, at + 0.025, -0.075, -0.025, z, z + 1));
            }
        }
        return result;
    }

    private static List<DetailPrism> Roof(FloorPlan floor, int floorCount, DetailSizes s)
    {
        var z = floor.Elevation + floor.Height;
        var face = IsGlass(floor) ? GlassHalf : s.WallHalf;
        var outline = floor.Outline;
        var result = new List<DetailPrism>
        {
            new(DetailMaterial.Roof, Offset(outline, face - 0.2), z, z + 0.04),
            Ring(IsGlass(floor) ? DetailMaterial.Metal : DetailMaterial.Wall, outline, face - 0.25, face, z, z + 0.7),
            Ring(DetailMaterial.Trim, outline, face - 0.3, face + 0.05, z + 0.7, z + 0.76),
        };

        // Stair and lift house with a couple of air conditioners, in the widest place of the roof.
        var (center, free) = WidestPlace(outline);
        if (free < 2.2)
            return result;
        PlanPoint a = outline[0], b = outline[1];
        var direction = Math.Atan2(b.Y - a.Y, b.X - a.X);
        double halfX = Math.Min(2.4, free * 0.5), halfY = Math.Min(1.7, free * 0.4);
        z += 0.04;
        result.Add(Block(DetailMaterial.Wall, 0, 0, halfX, halfY, z, z + 2.5));
        result.Add(Block(DetailMaterial.Metal, 0, 0, halfX + 0.15, halfY + 0.15, z + 2.5, z + 2.65));
        result.Add(Block(DetailMaterial.Metal, -halfX * 0.4, -halfY - 0.02, 0.45, 0.04, z, z + 2.1));
        if (halfX + 2.2 < free)
        {
            foreach (var side in new[] { -1, 1 })
            {
                var x = side * (halfX + 1.3);
                result.Add(Block(DetailMaterial.Metal, x, 0, 0.65, 0.65, z, z + 0.2));
                result.Add(Block(DetailMaterial.Aluminium, x, 0, 0.7, 0.7, z + 0.2, z + 1.2));
                var c = Turn(x, 0);
                result.Add(new DetailPrism(DetailMaterial.Metal, Circle(c.X, c.Y, 0.5, 12), z + 1.2, z + 1.3));
            }
        }
        if (floorCount >= 12)
        {
            var mast = Turn(halfX * 0.5, 0);
            result.Add(new DetailPrism(DetailMaterial.Aluminium, Circle(mast.X, mast.Y, 0.14, 8), z + 2.65, z + 8, null, 0.35));
        }
        return result;

        DetailPrism Block(DetailMaterial material, double x, double y, double hx, double hy, double bottom, double top) =>
            new(material, [Turn(x - hx, y - hy), Turn(x + hx, y - hy), Turn(x + hx, y + hy), Turn(x - hx, y + hy)], bottom, top);

        PlanPoint Turn(double x, double y) => new(
            center.X + x * Math.Cos(direction) - y * Math.Sin(direction),
            center.Y + x * Math.Sin(direction) + y * Math.Cos(direction));
    }

    /// <summary>Point of the polygon farthest from its edges, found on a grid, and that distance.</summary>
    internal static (PlanPoint Point, double Distance) WidestPlace(IReadOnlyList<PlanPoint> outline)
    {
        const int cells = 40;
        double left = outline.Min(p => p.X), right = outline.Max(p => p.X);
        double south = outline.Min(p => p.Y), north = outline.Max(p => p.Y);
        var best = outline[0];
        var distance = 0.0;
        for (var i = 1; i < cells; i++)
        for (var j = 1; j < cells; j++)
        {
            var p = new PlanPoint(left + (right - left) * i / cells, south + (north - south) * j / cells);
            if (!Polygon.ContainsOrTouches(outline, p, 0))
                continue;
            var d = Polygon.DistanceToEdge(outline, p);
            if (d > distance + 1e-6)
                (best, distance) = (p, d);
        }
        return (best, distance);
    }

    /// <summary>Smallest distance between the two outlines when the upper one lies inside the lower one, otherwise 0.</summary>
    internal static double Setback(IReadOnlyList<PlanPoint> below, IReadOnlyList<PlanPoint> outline)
    {
        if (below.Count != outline.Count
            || outline.Any(p => !Polygon.ContainsOrTouches(below, p, 0))
            || below.Any(p => Polygon.ContainsOrTouches(outline, p, 0)))
            return 0;
        return Math.Min(outline.Min(p => Polygon.DistanceToEdge(below, p)), below.Min(p => Polygon.DistanceToEdge(outline, p)));
    }

    // ---- surroundings ----

    private static (double Left, double South, double Right, double North) SiteBounds(BuildingLayout layout)
    {
        var points = layout.Floors.SelectMany(f => f.Outline).ToList();
        return (points.Min(p => p.X) - SiteMargin, points.Min(p => p.Y) - SiteMargin,
            points.Max(p => p.X) + SiteMargin, points.Max(p => p.Y) + SiteMargin);
    }

    private static List<DetailPrism> Ground(BuildingParameters p, BuildingLayout layout, DetailSizes s)
    {
        var z = GroundLevel(p);
        var (left, south, right, north) = SiteBounds(layout);
        var outline = layout.Outline;
        var result = new List<DetailPrism>
        {
            new(DetailMaterial.Lawn, Rectangle(left, south, right, north), z - 0.2, z),
            new(DetailMaterial.Paving, Offset(outline, 1.4), z, z + 0.05),
        };

        // The entrance is in the middle of the first edge, which faces south. The path starts at the last step.
        var door = (outline[0].X + outline[1].X) / 2;
        var start = outline[0].Y - 1.4;
        // Slightly higher than the paving: in the court of an H they overlap.
        result.Add(new DetailPrism(DetailMaterial.Paving, Rectangle(door - 1.5, south, door + 1.5, start), z, z + 0.06));
        var hedge = start - 2.2;
        var side = outline.Any(v => v.Y < hedge) ? 1.8 : 0;
        foreach (var (a, b) in new[] { (outline[0].X + side, door - 2.6), (door + 2.6, outline[1].X - side) })
            if (b - a > 1)
                result.Add(new DetailPrism(DetailMaterial.Foliage, Rectangle(a, hedge - 0.35, b, hedge + 0.35), z, z + 0.8));
        return result;
    }

    /// <summary>Two rows of trees behind the building and one tree in each front corner, so the main view stays open.</summary>
    private static List<DetailPrism> Trees(BuildingParameters p, BuildingLayout layout)
    {
        const double inset = 3, step = 7.5;
        var z = GroundLevel(p);
        var (left, south, right, north) = SiteBounds(layout);
        var places = new List<PlanPoint> { new(left + inset, south + inset), new(right - inset, south + inset) };
        var count = Math.Max(1, (int)((right - left - 2 * inset) / step));
        for (var i = 0; i <= count; i++)
            places.Add(new PlanPoint(left + inset + (right - left - 2 * inset) * i / count, north - inset));
        count = Math.Max(1, (int)((north - south - 2 * inset) / step));
        for (var i = 1; i < count; i++)
            places.Add(new PlanPoint(left + inset, south + inset + (north - south - 2 * inset) * i / count));

        var result = new List<DetailPrism>();
        for (var i = 0; i < places.Count; i++)
        {
            var (x, y) = places[i];
            // Sizes vary, but the same input always gives the same trees.
            var size = 0.85 + i * 37 % 10 * 0.035;
            result.Add(new DetailPrism(DetailMaterial.Bark, Circle(x, y, 0.16 * size, 6), z, z + 1.7 * size));
            Crown(1.0, 1.9, 1.5, 2.6);
            Crown(1.9, 1.75, 2.6, 3.7);
            Crown(1.75, 0.6, 3.7, 5.2);

            void Crown(double low, double high, double from, double to) =>
                result.Add(new DetailPrism(DetailMaterial.Foliage, Circle(x, y, low * size, 8), z + from * size, z + to * size, null, high / low));
        }
        return result;
    }

    // ---- shapes ----

    /// <summary>Band along the outline between two distances from it. Positive distances are outside.</summary>
    private static DetailPrism Ring(DetailMaterial material, IReadOnlyList<PlanPoint> outline, double inner, double outer,
        double bottom, double top) =>
        new(material, Offset(outline, outer), bottom, top, Offset(outline, inner));

    /// <summary>Moves every edge of a counter-clockwise outline outwards by the distance, or inwards when it is negative.</summary>
    internal static IReadOnlyList<PlanPoint> Offset(IReadOnlyList<PlanPoint> outline, double distance)
    {
        if (distance == 0)
            return outline;
        var result = new PlanPoint[outline.Count];
        for (var i = 0; i < outline.Count; i++)
        {
            var before = Outward(outline[(i + outline.Count - 1) % outline.Count], outline[i]);
            var after = Outward(outline[i], outline[(i + 1) % outline.Count]);
            var k = distance / (1 + before.X * after.X + before.Y * after.Y);
            result[i] = new PlanPoint(outline[i].X + (before.X + after.X) * k, outline[i].Y + (before.Y + after.Y) * k);
        }
        return result;
    }

    private static PlanPoint Outward(PlanPoint a, PlanPoint b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        var length = Math.Sqrt(dx * dx + dy * dy);
        return new PlanPoint(dy / length, -dx / length);
    }

    private static PlanPoint[] Rectangle(double left, double south, double right, double north) =>
        [new(left, south), new(right, south), new(right, north), new(left, north)];

    private static PlanPoint[] Circle(double x, double y, double radius, int sides) =>
        Enumerable.Range(0, sides).Select(i => 2 * Math.PI * i / sides)
            .Select(a => new PlanPoint(x + radius * Math.Cos(a), y + radius * Math.Sin(a))).ToArray();

    /// <summary>Places boxes by the distance along a wall and the distance out of it.</summary>
    private readonly struct WallLine
    {
        private readonly PlanPoint _start;
        private readonly PlanPoint _along;

        public WallLine(WallSegment wall) : this(wall.Start, wall.End)
        {
        }

        public WallLine(PlanPoint start, PlanPoint end)
        {
            double dx = end.X - start.X, dy = end.Y - start.Y;
            Length = Math.Sqrt(dx * dx + dy * dy);
            _start = start;
            _along = new PlanPoint(dx / Length, dy / Length);
        }

        public double Length { get; }

        public DetailPrism Box(DetailMaterial material, double from, double to, double back, double front, double bottom, double top) =>
            new(material, [At(from, front), At(to, front), At(to, back), At(from, back)], bottom, top);

        private PlanPoint At(double along, double outwards) => new(
            _start.X + _along.X * along + _along.Y * outwards,
            _start.Y + _along.Y * along - _along.X * outwards);
    }
}
