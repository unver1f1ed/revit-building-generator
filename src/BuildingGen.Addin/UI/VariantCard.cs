using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using BuildingGen.Core;

namespace BuildingGen.Addin.UI;

/// <summary>One suggested building: texts and a small plan of the outline on the plot.</summary>
public sealed class VariantCard
{
    public const double CanvasWidth = 132;
    public const double CanvasHeight = 94;
    private const double Padding = 4;

    private static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("uk-UA");

    public VariantCard(Variant variant, double siteWidth, double siteLength, ICommand show, ICommand build)
    {
        Variant = variant;
        ShowCommand = show;
        BuildCommand = build;
        var p = variant.Parameters;

        Title = variant.Title;
        ShapeText = p.Shape switch
        {
            FootprintShape.Rectangle => $"Прямокутник {Num(p.Width)} на {Num(p.Length)} м",
            FootprintShape.L => $"L-подібна {Num(p.Width)} на {Num(p.Length)} м, крило {Num(p.WingWidth)} м",
            _ => $"U-подібна {Num(p.Width)} на {Num(p.Length)} м, крило {Num(p.WingWidth)} м",
        };
        FloorsText = $"{p.Floors} {FloorsWord(p.Floors)}, {variant.TotalArea.ToString("N0", Uk)} м²";
        DetailsText = $"Займає {variant.Coverage * 100:0} % ділянки, денне світло на {variant.DaylitShare * 100:0} % площі";

        var scale = Math.Min((CanvasWidth - 2 * Padding) / siteWidth, (CanvasHeight - 2 * Padding) / siteLength);
        var offsetX = (CanvasWidth - siteWidth * scale) / 2;
        var offsetY = (CanvasHeight - siteLength * scale) / 2;
        Point ToCanvas(double x, double y) => new(offsetX + x * scale, CanvasHeight - offsetY - y * scale);

        PlotPoints = new PointCollection([ToCanvas(0, 0), ToCanvas(siteWidth, 0), ToCanvas(siteWidth, siteLength), ToCanvas(0, siteLength)]);
        var outline = LayoutCalculator.Calculate(p).Outline;
        OutlinePoints = new PointCollection(outline.Select(o => ToCanvas(o.X, o.Y)));
        PlotPoints.Freeze();
        OutlinePoints.Freeze();
    }

    public Variant Variant { get; }
    public string Title { get; }
    public string ShapeText { get; }
    public string FloorsText { get; }
    public string DetailsText { get; }
    public PointCollection PlotPoints { get; }
    public PointCollection OutlinePoints { get; }
    public ICommand ShowCommand { get; }
    public ICommand BuildCommand { get; }

    private static string Num(double value) => value.ToString("0.##", Uk);

    private static string FloorsWord(int n) =>
        n % 100 is >= 11 and <= 14 ? "поверхів" : (n % 10) switch { 1 => "поверх", >= 2 and <= 4 => "поверхи", _ => "поверхів" };
}
