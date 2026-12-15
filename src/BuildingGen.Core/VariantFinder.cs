namespace BuildingGen.Core;

/// <param name="TargetArea">Wanted total floor area, square meters.</param>
/// <param name="SiteWidth">Plot size along X, meters.</param>
/// <param name="SiteLength">Plot size along Y, meters.</param>
public sealed record VariantRequest(double TargetArea, double SiteWidth, double SiteLength, int MaxFloors, double Latitude);

/// <param name="Title">Why this one was picked, in Ukrainian: "Найкомпактніший", "Найсвітліший", "Найбільше двору" or "Найсвітліша T-подібна".</param>
/// <param name="Coverage">Ground floor area divided by plot area, 0..1.</param>
/// <param name="EnvelopeRatio">Facade, roof and ground slab area divided by total floor area. Lower is cheaper to build and heat.</param>
/// <param name="DaylitShare">Share of the floor area within 6 m of the facade, 0..1: the part that daylight can reach.</param>
/// <param name="SunHours">Average hours of direct sun on the facade on March 22.</param>
public sealed record Variant(
    string Title,
    BuildingParameters Parameters,
    double TotalArea,
    double Coverage,
    double EnvelopeRatio,
    double DaylitShare,
    double SunHours);

/// <param name="Note">Text for the user in Ukrainian when the target cannot be met, otherwise null.</param>
public sealed record VariantSearchResult(IReadOnlyList<Variant> Variants, string? Note);

/// <remarks>
/// Search is a plain enumeration. Areas, plot coverage, envelope ratio and daylit share are exact for a
/// straight building. Sun hours are approximate: they come from one representative floor (the middle one)
/// on March 22, which is slightly too sunny for the lowest floors of a tall U or L shaped building, and the
/// day is sampled every 30 minutes at 3 points per wall instead of every 10 minutes at 5 points.
/// </remarks>
public static class VariantFinder
{
    private const double Bay = 6;
    private const double FloorHeight = 3;
    private const double AreaTolerance = 0.05;

    /// <summary>How deep daylight gets into a floor, meters. A common rule of thumb, not a code requirement.</summary>
    private const double DaylightDepth = 6;

    /// <summary>Scores this close (relative) count as equal, so a different shape may win.</summary>
    private const double CloseScores = 0.05;

    /// <summary>A smaller hexagon or round plan has too little usable space, meters.</summary>
    private const double MinSolidSize = 18;

    private static readonly double[] Wings = [12, 18];
    private static readonly DateOnly Equinox = new(2026, 3, 22);

    private sealed record Plan(FootprintShape Shape, double Width, double Length, double Wing, double Area, double Perimeter)
    {
        public double DaylitShare { get; init; }
    }

    private sealed record Candidate(Plan Plan, int Floors, double Total, double Deviation)
    {
        public double Coverage { get; init; }
        public double EnvelopeRatio { get; init; }
        public double SunHours { get; set; }
    }

    /// <summary>
    /// Up to three best buildings that fit the plot and match the area, then the brightest one for every complex shape.
    /// </summary>
    public static VariantSearchResult Find(VariantRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var problem = CheckInput(request);
        if (problem is not null)
            return new VariantSearchResult([], problem);

        var maxFloors = Math.Min(request.MaxFloors, ParameterLimits.MaxFloors);
        var plans = EnumeratePlans(request).ToList();
        if (plans.Count == 0)
            return new VariantSearchResult([],
                $"На ділянці {Fmt(request.SiteWidth)} на {Fmt(request.SiteLength)} м не поміщається жодна будівля із кроком {Fmt(Bay)} м.");

        var siteArea = request.SiteWidth * request.SiteLength;
        var all = new List<Candidate>();
        foreach (var plan in plans)
            for (var floors = 1; floors <= maxFloors; floors++)
            {
                var total = plan.Area * floors;
                all.Add(new Candidate(plan, floors, total, Math.Abs(total - request.TargetArea) / request.TargetArea)
                {
                    Coverage = plan.Area / siteArea,
                    EnvelopeRatio = plan.Perimeter * FloorHeight / plan.Area + 2.0 / floors,
                });
            }

        var near = all.Where(c => c.Deviation <= AreaTolerance + 1e-9).ToList();
        if (near.Count == 0)
            return Closest(request, all);

        Parallel.ForEach(near, candidate => candidate.SunHours = SunHours(candidate, request.Latitude));

        var picks = new List<Candidate>();
        var variants = new List<Variant>();
        foreach (var (title, score) in Criteria)
        {
            var pick = Pick(near, picks, score);
            if (pick is null)
                continue;
            picks.Add(pick);
            variants.Add(ToVariant(title, pick));
        }

        // Simple plans win every criterion above, so each complex shape also shows its own best plan.
        foreach (var (title, shape) in ComplexShapes)
        {
            if (picks.Any(p => p.Plan.Shape == shape))
                continue;
            var best = near.Where(c => c.Plan.Shape == shape).MinBy(Daylight);
            if (best is not null)
                variants.Add(ToVariant(title, best));
        }
        return new VariantSearchResult(variants, null);
    }

    /// <summary>Lower is better, like every score here.</summary>
    private static double Daylight(Candidate c) => -c.Plan.DaylitShare * c.SunHours;

    private static readonly (string Title, Func<Candidate, double> Score)[] Criteria =
    [
        ("Найкомпактніший", c => c.EnvelopeRatio),
        ("Найсвітліший", Daylight),
        ("Найбільше двору", c => c.Coverage),
    ];

    private static readonly (string Title, FootprintShape Shape)[] ComplexShapes =
    [
        ("Найсвітліша T-подібна", FootprintShape.T),
        ("Найсвітліша H-подібна", FootprintShape.H),
        ("Найсвітліший хрест", FootprintShape.Cross),
        ("Найсвітліша Z-подібна", FootprintShape.Z),
    ];

    /// <summary>Best candidate by score (lower is better) that differs from the picks, preferring a new shape on near ties.</summary>
    private static Candidate? Pick(List<Candidate> pool, List<Candidate> picks, Func<Candidate, double> score)
    {
        var eligible = pool.Where(c => picks.All(p => ClearlyDifferent(p.Plan, c.Plan))).ToList();
        if (eligible.Count == 0)
            return null;

        var best = eligible.MinBy(score)!;
        var bestScore = score(best);
        var margin = Math.Abs(bestScore) * CloseScores;
        var usedShapes = picks.Select(p => p.Plan.Shape).ToHashSet();
        if (!usedShapes.Contains(best.Plan.Shape))
            return best;

        var other = eligible
            .Where(c => !usedShapes.Contains(c.Plan.Shape) && score(c) <= bestScore + margin)
            .MinBy(score);
        return other ?? best;
    }

    /// <summary>Different shape, a different wing, or a footprint that differs by at least two bays.</summary>
    private static bool ClearlyDifferent(Plan a, Plan b) =>
        a.Shape != b.Shape
        || a.Wing != b.Wing
        || Math.Abs(a.Width - b.Width) + Math.Abs(a.Length - b.Length) >= 2 * Bay - 1e-9;

    private static VariantSearchResult Closest(VariantRequest request, List<Candidate> all)
    {
        var picks = new List<Candidate>();
        foreach (var candidate in all.OrderBy(c => c.Deviation))
        {
            if (picks.All(p => ClearlyDifferent(p.Plan, candidate.Plan)))
                picks.Add(candidate);
            if (picks.Count == 3)
                break;
        }

        foreach (var pick in picks)
            pick.SunHours = SunHours(pick, request.Latitude);

        string[] titles = ["Найближчий за площею", "Другий за площею", "Третій за площею"];
        var variants = picks.Select((c, i) => ToVariant(titles[i], c)).ToList();
        var first = picks[0];
        var note = $"Площа {Fmt(request.TargetArea)} м² на ділянці {Fmt(request.SiteWidth)} на {Fmt(request.SiteLength)} м " +
                   $"не виходить із відхиленням до {AreaTolerance * 100:0} %. " +
                   $"Найближчий варіант має {Fmt(first.Total)} м² ({first.Deviation * 100:0.#} % від бажаної). " +
                   "Збільш ділянку чи кількість поверхів або зміни площу.";
        return new VariantSearchResult(variants, note);
    }

    private static Variant ToVariant(string title, Candidate c) =>
        new(title, ToParameters(c), c.Total, c.Coverage, c.EnvelopeRatio, c.Plan.DaylitShare, c.SunHours);

    private static BuildingParameters ToParameters(Candidate c) => new()
    {
        Floors = c.Floors,
        FloorHeight = FloorHeight,
        Shape = c.Plan.Shape,
        Width = c.Plan.Width,
        Length = c.Plan.Length,
        WingWidth = Footprint.HasWings(c.Plan.Shape) ? c.Plan.Wing : new BuildingParameters().WingWidth,
        GridStepX = Bay,
        GridStepY = Bay,
        Facade = FacadeStyle.Windows,
        Use = BuildingUse.Office,
    };

    private static double SunHours(Candidate c, double latitude)
    {
        // Only the middle floor and the floors above it can matter: rays climb. Walls are plain, windows do not shade.
        var outline = Footprint.Outline(ToParameters(c));
        var walls = outline
            .Select((start, i) => new WallSegment(start, outline[(i + 1) % outline.Length], WallFill.Solid, []))
            .ToList();
        var floors = Enumerable.Range(0, c.Floors - c.Floors / 2)
            .Select(i => new FloorPlan(i * FloorHeight, FloorHeight, outline, walls, [], c.Plan.Area, FloorUse.Office))
            .ToList();
        var layout = new BuildingLayout(outline, [], [], [], c.Plan.Area, c.Plan.Area * floors.Count) { Floors = floors };
        return SunCalculator.Calculate(layout, latitude, Equinox, 0, QuickStepHours, QuickPoints).AverageHours;
    }

    private const double QuickStepHours = 0.5;
    private const int QuickPoints = 3;

    private static IEnumerable<Plan> EnumeratePlans(VariantRequest request)
    {
        for (var width = 2 * Bay; width <= request.SiteWidth + 1e-9 && width <= ParameterLimits.MaxSize; width += Bay)
        for (var length = 2 * Bay; length <= request.SiteLength + 1e-9 && length <= ParameterLimits.MaxSize; length += Bay)
        {
            foreach (var shape in Footprint.All)
            {
                if (!Footprint.HasWings(shape))
                {
                    if (shape == FootprintShape.Rectangle || Math.Min(width, length) >= MinSolidSize)
                        yield return Make(shape, width, length, 0);
                    continue;
                }

                foreach (var wing in Wings)
                {
                    var probe = new BuildingParameters
                    {
                        Shape = shape, Width = width, Length = length, WingWidth = wing, GridStepX = Bay, GridStepY = Bay
                    };
                    // Wings shorter than one bay give no useful rooms.
                    if (ParameterValidator.Validate(probe).Count == 0 && Edges(Footprint.Outline(probe)).Min() >= Bay - 1e-9)
                        yield return Make(shape, width, length, wing);
                }
            }
        }
    }

    private static Plan Make(FootprintShape shape, double width, double length, double wing)
    {
        var parameters = new BuildingParameters { Shape = shape, Width = width, Length = length, WingWidth = wing };
        var outline = Footprint.Outline(parameters);
        var area = Footprint.Area(parameters);
        return new Plan(shape, width, length, wing, area, Edges(outline).Sum())
        {
            DaylitShare = 1 - DarkCore(parameters, outline) / area,
        };
    }

    private static IEnumerable<double> Edges(PlanPoint[] outline) =>
        outline.Select((a, i) =>
        {
            var b = outline[(i + 1) % outline.Length];
            return Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
        });

    /// <summary>Area farther from the facade than the daylight depth.</summary>
    private static double DarkCore(BuildingParameters p, PlanPoint[] outline)
    {
        const double inset = 2 * DaylightDepth;
        if (p.Shape is FootprintShape.Hexagon or FootprintShape.Round)
            return Footprint.PolygonArea(MoveInwards(outline, DaylightDepth));

        // For straight corners the core is the same shape moved inwards from every side.
        var thinnest = Footprint.HasWings(p.Shape) ? p.WingWidth : Math.Min(p.Width, p.Length);
        return thinnest <= inset
            ? 0
            : Footprint.Area(p with { Width = p.Width - inset, Length = p.Length - inset, WingWidth = p.WingWidth - inset });
    }

    /// <summary>Cuts a strip of the given depth along every edge of a convex counter-clockwise outline.</summary>
    private static PlanPoint[] MoveInwards(PlanPoint[] outline, double depth)
    {
        var rest = outline.ToList();
        for (var i = 0; i < outline.Length && rest.Count > 0; i++)
        {
            var a = outline[i];
            var b = outline[(i + 1) % outline.Length];
            double dx = b.X - a.X, dy = b.Y - a.Y, edge = Math.Sqrt(dx * dx + dy * dy);
            double Distance(PlanPoint q) => (dx * (q.Y - a.Y) - dy * (q.X - a.X)) / edge - depth;

            var next = new List<PlanPoint>();
            for (var k = 0; k < rest.Count; k++)
            {
                var from = rest[k];
                var to = rest[(k + 1) % rest.Count];
                double d1 = Distance(from), d2 = Distance(to);
                if (d1 >= 0)
                    next.Add(from);
                if (d1 >= 0 != d2 >= 0)
                    next.Add(new PlanPoint(from.X + (to.X - from.X) * d1 / (d1 - d2), from.Y + (to.Y - from.Y) * d1 / (d1 - d2)));
            }
            rest = next;
        }
        return [.. rest];
    }

    private static string? CheckInput(VariantRequest r)
    {
        if (!double.IsFinite(r.TargetArea) || r.TargetArea <= 0)
            return "Бажана площа: введіть додатне число.";
        if (!double.IsFinite(r.SiteWidth) || !double.IsFinite(r.SiteLength) || r.SiteWidth <= 0 || r.SiteLength <= 0)
            return "Розміри ділянки: введіть додатні числа.";
        if (r.SiteWidth < ParameterLimits.MinSize || r.SiteLength < ParameterLimits.MinSize)
            return $"Ділянка замала: сторони щонайменше {Fmt(ParameterLimits.MinSize)} м.";
        if (r.MaxFloors < ParameterLimits.MinFloors)
            return "Кількість поверхів: щонайменше 1.";
        if (!double.IsFinite(r.Latitude) || Math.Abs(r.Latitude) > 90)
            return "Широта: від -90 до 90 градусів.";
        return null;
    }

    private static string Fmt(double value) => ParameterValidator.Fmt(value);
}
