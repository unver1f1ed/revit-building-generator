namespace BuildingGen.Core;

public sealed record Preset(string Name, BuildingParameters Parameters);

public static class Presets
{
    public static IReadOnlyList<Preset> All { get; } =
    [
        new("Офіс 6 поверхів", new BuildingParameters
        {
            Floors = 6,
            FloorHeight = 3.6,
            Shape = FootprintShape.Rectangle,
            Width = 42,
            Length = 24,
            GridStepX = 6,
            GridStepY = 6,
        }),
        new("Житловий L 9 поверхів", new BuildingParameters
        {
            Floors = 9,
            FloorHeight = 3.0,
            Shape = FootprintShape.L,
            Width = 48,
            Length = 36,
            WingWidth = 12,
            GridStepX = 6,
            GridStepY = 6,
        }),
        new("Склад 1 поверх, крок 12 м", new BuildingParameters
        {
            Floors = 1,
            FloorHeight = 5.0,
            Shape = FootprintShape.Rectangle,
            Width = 60,
            Length = 36,
            GridStepX = 12,
            GridStepY = 12,
        }),
    ];
}
