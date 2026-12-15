namespace BuildingGen.Core;

public enum FootprintShape
{
    Rectangle,
    L,
    U
}

/// <summary>User input. All lengths are in meters.</summary>
public sealed record BuildingParameters
{
    public int Floors { get; init; } = 5;
    public double FloorHeight { get; init; } = 3.0;
    public FootprintShape Shape { get; init; } = FootprintShape.Rectangle;

    /// <summary>Size along X.</summary>
    public double Width { get; init; } = 30;

    /// <summary>Size along Y.</summary>
    public double Length { get; init; } = 18;

    /// <summary>Wing width, used by L and U shapes only.</summary>
    public double WingWidth { get; init; } = 6;

    public double GridStepX { get; init; } = 6;
    public double GridStepY { get; init; } = 6;
}
