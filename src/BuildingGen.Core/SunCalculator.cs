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
public static class SunCalculator
{
    public static SunResult Calculate(BuildingLayout layout, double latitude, DateOnly date) =>
        throw new NotImplementedException();

    /// <summary>Share of the facade area, 0..1, that gets at least <paramref name="minHours"/> of sun.</summary>
    public static double ShareAtLeast(BuildingLayout layout, SunResult sun, double minHours) =>
        throw new NotImplementedException();
}
