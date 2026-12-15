namespace BuildingGen.Core;

public enum ColorMode
{
    /// <summary>Plain model colors.</summary>
    None,
    ByFloor,
    ByUse,
    BySun
}

public readonly record struct Rgb(byte R, byte G, byte B);

/// <summary>How the GEN 3D view is colored. Does not change the geometry.</summary>
public sealed record DisplayOptions(ColorMode Mode, double Latitude, DateOnly Date, Neighbor? Neighbor = null)
{
    public static DisplayOptions Plain { get; } = new(ColorMode.None, Cities.All[0].Latitude, new DateOnly(2026, 3, 22));
}

public static class FacadePalette
{
    /// <summary>Hours of sun shown in the hottest color. The same for every date, so winter looks colder than summer.</summary>
    public const double FullSunHours = 12;

    private static readonly Rgb Retail = new(232, 131, 58);
    private static readonly Rgb Office = new(59, 130, 196);
    private static readonly Rgb Residential = new(95, 173, 86);

    /// <summary>Sun scale stops, cold to hot: blue, green, yellow, red.</summary>
    private static readonly Rgb[] SunStops = [new(40, 90, 220), new(60, 180, 75), new(250, 220, 40), new(220, 40, 40)];

    /// <summary>Colors of all walls: [floor][wall], in the order of FloorPlan.Walls. Null for <see cref="ColorMode.None"/>.</summary>
    public static IReadOnlyList<IReadOnlyList<Rgb>>? Colors(BuildingLayout layout, DisplayOptions display) =>
        Colors(layout, display, null);

    /// <summary>Same, with a sun result that was already calculated for the same layout and options.</summary>
    public static IReadOnlyList<IReadOnlyList<Rgb>>? Colors(BuildingLayout layout, DisplayOptions display, SunResult? sun)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(display);
        switch (display.Mode)
        {
            case ColorMode.ByFloor:
                return PerFloor(layout, (i, _) => FloorColor(i, layout.Floors.Count));
            case ColorMode.ByUse:
                return PerFloor(layout, (i, _) => UseColor(layout.Floors[i].Use));
            case ColorMode.BySun:
                sun ??= SunCalculator.Calculate(layout, display.Latitude, display.Date, display.Neighbor);
                return layout.Floors
                    .Select((floor, i) => (IReadOnlyList<Rgb>)floor.Walls
                        .Select((_, w) => SunColor(sun.Hours[i][w] / FullSunHours)).ToList())
                    .ToList();
            default:
                return null;
        }
    }

    private static IReadOnlyList<IReadOnlyList<Rgb>> PerFloor(BuildingLayout layout, Func<int, int, Rgb> color) =>
        layout.Floors
            .Select((floor, i) => (IReadOnlyList<Rgb>)floor.Walls.Select((_, w) => color(i, w)).ToList())
            .ToList();

    /// <summary>Smooth gradient from blue at the bottom through green and yellow to orange at the top.</summary>
    public static Rgb FloorColor(int floor, int floorCount)
    {
        var t = floorCount <= 1 ? 0 : Math.Clamp((double)floor / (floorCount - 1), 0, 1);
        return FromHsv(215 - 190 * t, 0.72, 0.92);
    }

    public static Rgb UseColor(FloorUse use) => use switch
    {
        FloorUse.Retail => Retail,
        FloorUse.Office => Office,
        _ => Residential,
    };

    /// <summary>0 is the coldest color (no sun), 1 is the hottest.</summary>
    public static Rgb SunColor(double share)
    {
        var position = Math.Clamp(double.IsNaN(share) ? 0 : share, 0, 1) * (SunStops.Length - 1);
        var index = Math.Min((int)position, SunStops.Length - 2);
        var t = position - index;
        Rgb a = SunStops[index], b = SunStops[index + 1];
        return new Rgb(Mix(a.R, b.R, t), Mix(a.G, b.G, t), Mix(a.B, b.B, t));
    }

    private static byte Mix(byte a, byte b, double t) => (byte)Math.Round(a + (b - a) * t);

    private static Rgb FromHsv(double hue, double saturation, double value)
    {
        var c = value * saturation;
        var x = c * (1 - Math.Abs(hue / 60 % 2 - 1));
        var m = value - c;
        var (r, g, b) = hue switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        return new Rgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }
}
