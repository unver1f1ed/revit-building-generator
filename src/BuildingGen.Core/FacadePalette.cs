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
public sealed record DisplayOptions(ColorMode Mode, double Latitude, DateOnly Date)
{
    public static DisplayOptions Plain { get; } = new(ColorMode.None, Cities.All[0].Latitude, new DateOnly(2026, 3, 22));
}

public static class FacadePalette
{
    /// <summary>Colors of all walls: [floor][wall], in the order of FloorPlan.Walls. Null for <see cref="ColorMode.None"/>.</summary>
    public static IReadOnlyList<IReadOnlyList<Rgb>>? Colors(BuildingLayout layout, DisplayOptions display) =>
        throw new NotImplementedException();

    public static Rgb UseColor(FloorUse use) => throw new NotImplementedException();

    /// <summary>0 is the coldest color (no sun), 1 is the hottest.</summary>
    public static Rgb SunColor(double share) => throw new NotImplementedException();
}
