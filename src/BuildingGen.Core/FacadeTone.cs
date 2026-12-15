namespace BuildingGen.Core;

/// <summary>Look of the solid walls.</summary>
public enum FacadeTone
{
    Light,
    Brick,
    Graphite
}

/// <param name="Wall">Walls above the ground floor.</param>
/// <param name="Ground">Walls of the ground floor and the plinth.</param>
/// <param name="Trim">Bands, window surrounds and balcony slabs.</param>
public sealed record ToneColors(Rgb Wall, Rgb Ground, Rgb Trim)
{
    public static ToneColors Of(FacadeTone tone) => tone switch
    {
        FacadeTone.Brick => new(new Rgb(176, 98, 74), new Rgb(104, 92, 86), new Rgb(238, 232, 222)),
        FacadeTone.Graphite => new(new Rgb(104, 111, 120), new Rgb(66, 71, 78), new Rgb(226, 229, 232)),
        _ => new(new Rgb(238, 231, 218), new Rgb(158, 147, 133), new Rgb(248, 247, 243)),
    };
}
