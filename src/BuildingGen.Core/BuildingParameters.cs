namespace BuildingGen.Core;

public enum FootprintShape
{
    Rectangle,
    L,
    U,
    T,
    H,
    Cross,
    Z,
    Hexagon,

    /// <summary>Circle or ellipse made of flat walls.</summary>
    Round
}

public enum FacadeStyle
{
    /// <summary>Walls without openings.</summary>
    Solid,

    /// <summary>Solid walls with windows every <see cref="BuildingParameters.WindowStep"/> meters.</summary>
    Windows,

    /// <summary>Curtain walls on every floor.</summary>
    Glass,

    /// <summary>Glass ground floor, windows above.</summary>
    Mixed
}

/// <summary>What the building is for. Decides the use of each floor.</summary>
public enum BuildingUse
{
    /// <summary>Offices on every floor.</summary>
    Office,

    /// <summary>Retail on the ground floor, apartments above. One floor means apartments only.</summary>
    Residential,

    /// <summary>Retail on the ground floor, offices on the lower third of the rest, apartments above.</summary>
    Mixed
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

    /// <summary>Wing width, used only by the shapes that have wings.</summary>
    public double WingWidth { get; init; } = 6;

    public double GridStepX { get; init; } = 6;
    public double GridStepY { get; init; } = 6;

    /// <summary>How much smaller the top floor is than the ground floor, percent. 0 means straight walls.</summary>
    public double TaperPercent { get; init; }

    /// <summary>0 spreads the taper over all floors. N groups it into N ledges (terraces).</summary>
    public int Ledges { get; init; }

    /// <summary>Each floor is turned by this angle relative to the floor below, counter-clockwise, degrees.</summary>
    public double TwistPerFloor { get; init; }

    public FacadeStyle Facade { get; init; } = FacadeStyle.Windows;

    /// <summary>Distance between window centers, meters.</summary>
    public double WindowStep { get; init; } = 3;

    public BuildingUse Use { get; init; } = BuildingUse.Office;

    public FacadeTone Tone { get; init; } = FacadeTone.Light;

    /// <summary>Bands, window surrounds, balconies, terraces, entrance, parapet and roof equipment.</summary>
    public bool Details { get; init; } = true;

    /// <summary>Lawn, paving and trees around the building.</summary>
    public bool Site { get; init; } = true;
}
