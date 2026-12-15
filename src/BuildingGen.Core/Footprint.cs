namespace BuildingGen.Core;

/// <summary>
/// Outlines of the ground floor. Every outline is counter-clockwise and lies between (0, 0) and (Width, Length).
/// The first edge faces south and holds the entrance.
/// </summary>
public static class Footprint
{
    /// <summary>The arm of a cross holds the entrance porch, so it cannot be narrower, meters.</summary>
    private const double MinCrossWing = 4;

    /// <summary>Free space between the two parts of an H: the entrance is there, meters.</summary>
    private const double MinCourt = 5;

    private const double RoundEntrance = 5.2;

    /// <summary>A round wall is made of flat parts. Each is at least this long, so it can hold a window, meters.</summary>
    private const double RoundPart = 3.2;

    private const int MaxRoundParts = 28;

    public static IReadOnlyList<FootprintShape> All { get; } = Enum.GetValues<FootprintShape>();

    /// <summary>Name for the user.</summary>
    public static string Title(FootprintShape shape) => shape switch
    {
        FootprintShape.Rectangle => "Прямокутник",
        FootprintShape.L => "L-подібна",
        FootprintShape.U => "U-подібна",
        FootprintShape.T => "T-подібна",
        FootprintShape.H => "H-подібна",
        FootprintShape.Cross => "Хрест",
        FootprintShape.Z => "Z-подібна",
        FootprintShape.Hexagon => "Шестикутник",
        FootprintShape.Round => "Коло або еліпс",
        _ => throw new ArgumentOutOfRangeException(nameof(shape)),
    };

    /// <summary>True when the shape is made of wings, so <see cref="BuildingParameters.WingWidth"/> matters.</summary>
    public static bool HasWings(FootprintShape shape) =>
        shape is not (FootprintShape.Rectangle or FootprintShape.Hexagon or FootprintShape.Round);

    /// <summary>Allowed wing width for the shape and size. The largest value is below the smallest one when the building is too small.</summary>
    public static (double Min, double Max) WingRange(FootprintShape shape, double width, double length)
    {
        const double gap = ParameterLimits.MinWingClearance;
        var max = shape switch
        {
            FootprintShape.L => Math.Min(width, length) - gap,
            FootprintShape.U => Math.Min((width - gap) / 2, length - gap),
            FootprintShape.T => Math.Min(width - 2 * gap, length - gap),
            FootprintShape.H => Math.Min((width - MinCourt) / 2, length - 2 * gap),
            FootprintShape.Cross => Math.Min(width, length) - 2 * gap,
            FootprintShape.Z => Math.Min(width - 2 * gap, (length - gap) / 2),
            _ => Math.Min(width, length),
        };
        return (shape == FootprintShape.Cross ? MinCrossWing : ParameterLimits.MinWingWidth, max);
    }

    public static PlanPoint[] Outline(BuildingParameters p)
    {
        ArgumentNullException.ThrowIfNull(p);
        double w = p.Width, l = p.Length, t = p.WingWidth;
        // Edges of a wing in the middle of the width and of the length.
        double x1 = (w - t) / 2, x2 = (w + t) / 2, y1 = (l - t) / 2, y2 = (l + t) / 2;
        return p.Shape switch
        {
            FootprintShape.Rectangle => [new(0, 0), new(w, 0), new(w, l), new(0, l)],
            FootprintShape.L => [new(0, 0), new(w, 0), new(w, t), new(t, t), new(t, l), new(0, l)],
            FootprintShape.U => [new(0, 0), new(w, 0), new(w, l), new(w - t, l), new(w - t, t), new(t, t), new(t, l), new(0, l)],
            FootprintShape.T => [new(0, 0), new(w, 0), new(w, t), new(x2, t), new(x2, l), new(x1, l), new(x1, t), new(0, t)],
            FootprintShape.H =>
            [
                new(t, y1), new(w - t, y1), new(w - t, 0), new(w, 0), new(w, l), new(w - t, l),
                new(w - t, y2), new(t, y2), new(t, l), new(0, l), new(0, 0), new(t, 0)
            ],
            FootprintShape.Cross =>
            [
                new(x1, 0), new(x2, 0), new(x2, y1), new(w, y1), new(w, y2), new(x2, y2),
                new(x2, l), new(x1, l), new(x1, y2), new(0, y2), new(0, y1), new(x1, y1)
            ],
            FootprintShape.Z =>
            [
                new(0, 0), new(x2, 0), new(x2, l - t), new(w, l - t), new(w, l), new(x1, l), new(x1, t), new(0, t)
            ],
            FootprintShape.Hexagon =>
            [
                new(w / 4, 0), new(w * 3 / 4, 0), new(w, l / 2), new(w * 3 / 4, l), new(w / 4, l), new(0, l / 2)
            ],
            FootprintShape.Round => Round(w / 2, l / 2),
            _ => throw new ArgumentOutOfRangeException(nameof(p)),
        };
    }

    public static double Area(BuildingParameters p)
    {
        ArgumentNullException.ThrowIfNull(p);
        double w = p.Width, l = p.Length, t = p.WingWidth;
        return p.Shape switch
        {
            FootprintShape.Rectangle => w * l,
            FootprintShape.U => w * l - (w - 2 * t) * (l - t),
            FootprintShape.H => 2 * l * t + (w - 2 * t) * t,
            FootprintShape.Hexagon => w * l * 3 / 4,
            FootprintShape.Round => PolygonArea(Outline(p)),
            // L, T, Z and the cross are two crossing bars that share one square.
            _ => (w + l - t) * t,
        };
    }

    internal static double PolygonArea(PlanPoint[] o) =>
        o.Select((a, i) => a.X * o[(i + 1) % o.Length].Y - o[(i + 1) % o.Length].X * a.Y).Sum() / 2;

    /// <summary>Ellipse with equal flat parts, symmetric, with a wider flat part in the south for the entrance.</summary>
    private static PlanPoint[] Round(double a, double b)
    {
        const int steps = 2000;
        var start = -Math.PI / 2 + Math.Asin(RoundEntrance / 2 / a);
        var path = new double[steps + 1];
        var previous = At(0);
        for (var i = 1; i <= steps; i++)
        {
            var next = At(i);
            path[i] = path[i - 1] + Math.Sqrt(Math.Pow(next.X - previous.X, 2) + Math.Pow(next.Y - previous.Y, 2));
            previous = next;
        }

        // The right half goes from the entrance to the north point, the left one mirrors it.
        var half = path[steps];
        var parts = Math.Max(8, (int)(2 * half / Math.Max(RoundPart, 2 * half / MaxRoundParts) + 1e-6));
        var right = new List<PlanPoint>();
        for (int k = 0, i = 0; 2 * k <= parts; k++)
        {
            var target = 2 * half * k / parts;
            while (i < steps && path[i] < target - 1e-9)
                i++;
            right.Add(At(i));
        }

        var left = right.Where((_, k) => 2 * k < parts).Select(p => new PlanPoint(2 * a - p.X, p.Y)).ToList();
        // Starts with the left end of the entrance, so the first edge is the entrance.
        return [left[0], .. right, .. left.Skip(1).Reverse()];

        PlanPoint At(int i)
        {
            var angle = start + (Math.PI / 2 - start) * i / steps;
            return new PlanPoint(a + a * Math.Cos(angle), b + b * Math.Sin(angle));
        }
    }
}
