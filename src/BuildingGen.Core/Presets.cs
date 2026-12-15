namespace BuildingGen.Core;

/// <param name="ShortName">Text for a small button.</param>
public sealed record Preset(string ShortName, string Name, BuildingParameters Parameters);

public static class Presets
{
    public static IReadOnlyList<Preset> All { get; } =
    [
        new("Офіс", "Офіс 6 поверхів", new BuildingParameters
        {
            Floors = 6,
            FloorHeight = 3.6,
            Shape = FootprintShape.Rectangle,
            Width = 42,
            Length = 24,
            GridStepX = 6,
            GridStepY = 6,
            Facade = FacadeStyle.Mixed,
            WindowStep = 3,
            Use = BuildingUse.Office,
        }),
        new("Житло L", "Житловий L 9 поверхів", new BuildingParameters
        {
            Floors = 9,
            FloorHeight = 3.0,
            Shape = FootprintShape.L,
            Width = 48,
            Length = 36,
            WingWidth = 12,
            GridStepX = 6,
            GridStepY = 6,
            Facade = FacadeStyle.Windows,
            WindowStep = 3,
            Use = BuildingUse.Residential,
        }),
        new("Склад", "Склад 1 поверх, крок 12 м", new BuildingParameters
        {
            Floors = 1,
            FloorHeight = 5.0,
            Shape = FootprintShape.Rectangle,
            Width = 60,
            Length = 36,
            GridStepX = 12,
            GridStepY = 12,
            Facade = FacadeStyle.Solid,
            Use = BuildingUse.Office,
        }),
        new("Вежа", "Скручена вежа 20 поверхів", new BuildingParameters
        {
            Floors = 20,
            FloorHeight = 3.4,
            Shape = FootprintShape.Rectangle,
            Width = 24,
            Length = 24,
            GridStepX = 6,
            GridStepY = 6,
            TaperPercent = 25,
            TwistPerFloor = 4,
            Facade = FacadeStyle.Glass,
            Use = BuildingUse.Mixed,
        }),
        new("Тераси", "Вежа з терасами", new BuildingParameters
        {
            Floors = 12,
            FloorHeight = 3.2,
            Shape = FootprintShape.Rectangle,
            Width = 36,
            Length = 24,
            GridStepX = 6,
            GridStepY = 6,
            TaperPercent = 45,
            Ledges = 3,
            Facade = FacadeStyle.Windows,
            WindowStep = 3,
            Use = BuildingUse.Residential,
        }),
        new("Кругла", "Кругла вежа 16 поверхів", new BuildingParameters
        {
            Floors = 16,
            FloorHeight = 3.4,
            Shape = FootprintShape.Round,
            Width = 30,
            Length = 30,
            GridStepX = 6,
            GridStepY = 6,
            Facade = FacadeStyle.Glass,
            Use = BuildingUse.Mixed,
        }),
    ];
}
