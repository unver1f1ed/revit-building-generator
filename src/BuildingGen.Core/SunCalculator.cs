namespace BuildingGen.Core;

public sealed record City(string Name, double Latitude);

public static class Cities
{
    public static IReadOnlyList<City> All { get; } =
    [
        new("Київ", 50.45),
        new("Львів", 49.84),
        new("Одеса", 46.48),
        new("Харків", 49.99),
        new("Дніпро", 48.46),
    ];
}

/// <param name="Hours">Hours of direct sun: [floor][wall], in the order of FloorPlan.Walls.</param>
/// <param name="AverageHours">Average over the facade, weighted by wall area.</param>
/// <param name="MaxHours">The sunniest wall.</param>
public sealed record SunResult(IReadOnlyList<IReadOnlyList<double>> Hours, double AverageHours, double MaxHours);

/// <summary>Direct sun on the facade on a clear day. Plan +Y is north. The building shades itself, nothing else does.</summary>
/// <remarks>
/// Approximations: solar time only (no time zone, no equation of time), declination from a one-term formula,
/// no atmosphere. The day is cut into 10 minute steps, each judged at its middle. Every wall is tested at
/// five points at mid height. Roof slabs and window reveals do not shade.
/// </remarks>
public static class SunCalculator
{
    private const double StepHours = 10.0 / 60;
    private const int PointsPerWall = 5;

    /// <summary>Hits closer than this to the start of the ray are the wall itself or its neighbour, meters.</summary>
    private const double MinHitDistance = 0.01;

    public static SunResult Calculate(BuildingLayout layout, double latitude, DateOnly date)
    {
        ArgumentNullException.ThrowIfNull(layout);
        return Calculate(layout, latitude, date, -1);
    }

    /// <summary>Like <see cref="Calculate(BuildingLayout, double, DateOnly)"/>, optionally only for one floor (others stay 0).</summary>
    internal static SunResult Calculate(BuildingLayout layout, double latitude, DateOnly date, int onlyFloor,
        double stepHours = StepHours, int points = PointsPerWall)
    {
        var samples = SunSamples(latitude, date, stepHours);
        var walls = Flatten(layout);

        var hours = new double[layout.Floors.Count][];
        for (var f = 0; f < hours.Length; f++)
            hours[f] = new double[layout.Floors[f].Walls.Count];

        double area = 0, weighted = 0, max = 0;
        foreach (var target in walls)
        {
            if (onlyFloor >= 0 && target.Floor != onlyFloor)
                continue;

            var h = WallHours(target, walls, samples, stepHours, points);
            hours[target.Floor][target.Index] = h;
            var wallArea = target.Length * (target.Top - target.Bottom);
            area += wallArea;
            weighted += wallArea * h;
            max = Math.Max(max, h);
        }

        var average = area > 0 ? weighted / area : 0;
        return new SunResult(hours.Select(r => (IReadOnlyList<double>)r).ToList(), average, max);
    }

    /// <summary>Share of the facade area, 0..1, that gets at least <paramref name="minHours"/> of sun.</summary>
    public static double ShareAtLeast(BuildingLayout layout, SunResult sun, double minHours)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(sun);
        double total = 0, lit = 0;
        for (var f = 0; f < layout.Floors.Count; f++)
        {
            var floor = layout.Floors[f];
            for (var w = 0; w < floor.Walls.Count; w++)
            {
                var wall = floor.Walls[w];
                var area = Distance(wall.Start, wall.End) * floor.Height;
                total += area;
                if (sun.Hours[f][w] >= minHours - 1e-9)
                    lit += area;
            }
        }
        return total > 0 ? lit / total : 0;
    }

    private readonly record struct Sample(double Dx, double Dy, double Tan);

    private sealed class Wall
    {
        public int Floor, Index;
        public double X1, Y1, X2, Y2, Ex, Ey, Nx, Ny, Length, Bottom, Top;
    }

    /// <summary>Sun directions for every 10 minute step while the sun is above the horizon.</summary>
    private static List<Sample> SunSamples(double latitude, DateOnly date, double stepHours)
    {
        var declination = 23.45 * Math.Sin(2 * Math.PI * (284 + date.DayOfYear) / 365) * Math.PI / 180;
        var phi = latitude * Math.PI / 180;
        var result = new List<Sample>();
        for (var k = 0; k < Math.Round(24 / stepHours); k++)
        {
            var solarTime = (k + 0.5) * stepHours;
            var hourAngle = (solarTime - 12) * 15 * Math.PI / 180;
            var east = -Math.Cos(declination) * Math.Sin(hourAngle);
            var north = Math.Sin(declination) * Math.Cos(phi) - Math.Cos(declination) * Math.Sin(phi) * Math.Cos(hourAngle);
            var up = Math.Sin(declination) * Math.Sin(phi) + Math.Cos(declination) * Math.Cos(phi) * Math.Cos(hourAngle);
            var horizontal = Math.Sqrt(east * east + north * north);
            if (up <= 0 || horizontal < 1e-12)
                continue;
            result.Add(new Sample(east / horizontal, north / horizontal, up / horizontal));
        }
        return result;
    }

    private static List<Wall> Flatten(BuildingLayout layout)
    {
        var walls = new List<Wall>();
        for (var f = 0; f < layout.Floors.Count; f++)
        {
            var floor = layout.Floors[f];
            for (var w = 0; w < floor.Walls.Count; w++)
            {
                var s = floor.Walls[w];
                double ex = s.End.X - s.Start.X, ey = s.End.Y - s.Start.Y;
                var length = Math.Sqrt(ex * ex + ey * ey);
                if (length < 1e-9)
                    continue;
                walls.Add(new Wall
                {
                    Floor = f, Index = w,
                    X1 = s.Start.X, Y1 = s.Start.Y, X2 = s.End.X, Y2 = s.End.Y,
                    Ex = ex, Ey = ey, Nx = ey / length, Ny = -ex / length, Length = length,
                    Bottom = floor.Elevation, Top = floor.Elevation + floor.Height,
                });
            }
        }
        return walls;
    }

    private static double WallHours(Wall target, List<Wall> walls, List<Sample> samples, double stepHours, int points)
    {
        var z0 = (target.Bottom + target.Top) / 2;
        var candidates = Candidates(target, walls, z0);
        var lit = 0.0;
        foreach (var sample in samples)
        {
            // The sun must be on the outer side of the wall.
            if (sample.Dx * target.Nx + sample.Dy * target.Ny <= 1e-9)
                continue;

            var free = 0;
            for (var k = 0; k < points; k++)
            {
                var t = (k + 0.5) / points;
                var px = target.X1 + target.Ex * t;
                var py = target.Y1 + target.Ey * t;
                if (!Blocked(candidates, px, py, z0, sample))
                    free++;
            }
            lit += (double)free / points;
        }
        return lit * stepHours;
    }

    /// <summary>
    /// Walls that can possibly stop a ray leaving the target: not the target itself, not ending below the
    /// start height (rays only climb) and not completely behind the target's plane (rays only leave outward).
    /// </summary>
    private static List<Wall> Candidates(Wall target, List<Wall> walls, double z0)
    {
        var result = new List<Wall>();
        foreach (var wall in walls)
        {
            if (wall.Top < z0 || ReferenceEquals(wall, target))
                continue;
            var front1 = (wall.X1 - target.X1) * target.Nx + (wall.Y1 - target.Y1) * target.Ny;
            var front2 = (wall.X2 - target.X1) * target.Nx + (wall.Y2 - target.Y1) * target.Ny;
            if (front1 <= MinHitDistance && front2 <= MinHitDistance)
                continue;
            result.Add(wall);
        }
        return result;
    }

    private static bool Blocked(List<Wall> candidates, double px, double py, double z0, Sample sample)
    {
        foreach (var wall in candidates)
        {
            var denominator = sample.Dx * wall.Ey - sample.Dy * wall.Ex;
            if (Math.Abs(denominator) < 1e-12)
                continue;

            double ax = wall.X1 - px, ay = wall.Y1 - py;
            var distance = (ax * wall.Ey - ay * wall.Ex) / denominator;
            if (distance < MinHitDistance)
                continue;
            var along = (ax * sample.Dy - ay * sample.Dx) / denominator;
            if (along < 0 || along > 1)
                continue;

            var height = z0 + distance * sample.Tan;
            if (height >= wall.Bottom && height <= wall.Top)
                return true;
        }
        return false;
    }

    private static double Distance(PlanPoint a, PlanPoint b) => Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
}
