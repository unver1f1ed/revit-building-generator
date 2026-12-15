using System.Globalization;
using System.Text;

namespace BuildingGen.Core;

public sealed record UseArea(FloorUse Use, double Area);

/// <summary>Key figures of a building. Meters, square and cubic meters.</summary>
/// <param name="FacadeArea">Area of all outer walls, openings included.</param>
/// <param name="GlazedArea">Glass walls plus windows of a nominal size. Revit may use a window of another size.</param>
/// <param name="Uses">Floor area per use, in the order of <see cref="FloorUse"/>. Unused ones are left out.</param>
public sealed record BuildingMetrics(
    double TotalArea,
    double Height,
    double Volume,
    double FacadeArea,
    double GlazedArea,
    int Windows,
    IReadOnlyList<UseArea> Uses)
{
    /// <summary>Nominal window, meters.</summary>
    public const double WindowWidth = 1.2;
    public const double WindowHeight = 1.5;

    /// <summary>Glass of a nominal balcony door, square meters.</summary>
    private const double BalconyDoorGlass = 1.6;

    /// <summary>0..1.</summary>
    public double GlazedShare => FacadeArea > 0 ? GlazedArea / FacadeArea : 0;

    /// <summary>Facade area per square meter of floors. Lower is cheaper to build and heat.</summary>
    public double FacadeRatio => TotalArea > 0 ? FacadeArea / TotalArea : 0;

    public static BuildingMetrics Calculate(BuildingLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        double facade = 0, glazed = 0;
        var windows = 0;
        foreach (var floor in layout.Floors)
        {
            facade += FacadeOf(floor);
            glazed += GlazedOf(floor);
            windows += WindowsOf(floor);
        }

        return new BuildingMetrics(
            layout.TotalArea,
            layout.Floors.Sum(f => f.Height),
            layout.Floors.Sum(f => f.Area * f.Height),
            facade,
            glazed,
            windows,
            layout.Floors.GroupBy(f => f.Use).OrderBy(g => g.Key)
                .Select(g => new UseArea(g.Key, g.Sum(f => f.Area))).ToList());
    }

    /// <summary>One row per floor and a total. Semicolons and decimal commas: opens in Excel with Ukrainian settings.</summary>
    /// <param name="sun">Adds a column with the average hours of sun when given. Must belong to the same layout.</param>
    public static string ToCsv(BuildingLayout layout, SunResult? sun = null)
    {
        ArgumentNullException.ThrowIfNull(layout);
        var csv = new StringBuilder();
        Row("Поверх", "Призначення", "Відмітка, м", "Площа, м²", "Фасад, м²", "Скло, м²", "Вікна, шт.", sun is null ? null : "Сонце, год");
        for (var i = 0; i < layout.Floors.Count; i++)
        {
            var floor = layout.Floors[i];
            Row((i + 1).ToString(CultureInfo.InvariantCulture), UseName(floor.Use), Num(floor.Elevation), Num(floor.Area),
                Num(FacadeOf(floor)), Num(GlazedOf(floor)), WindowsOf(floor).ToString(CultureInfo.InvariantCulture),
                sun is null ? null : Num(SunOf(floor, sun.Hours[i])));
        }

        var total = Calculate(layout);
        Row("Разом", "", "", Num(total.TotalArea), Num(total.FacadeArea), Num(total.GlazedArea),
            total.Windows.ToString(CultureInfo.InvariantCulture), sun is null ? null : Num(sun.AverageHours));
        return csv.ToString();

        void Row(params string?[] cells) => csv.Append(string.Join(';', cells.Where(c => c is not null))).Append("\r\n");
    }

    public static string UseName(FloorUse use) => use switch
    {
        FloorUse.Retail => "Торгівля",
        FloorUse.Office => "Офіси",
        _ => "Житло",
    };

    private static double FacadeOf(FloorPlan floor) => floor.Walls.Sum(w => Length(w) * floor.Height);

    private static double GlazedOf(FloorPlan floor) =>
        floor.Walls.Where(w => w.Fill == WallFill.Glass).Sum(w => Length(w) * floor.Height)
        + WindowsOf(floor) * WindowWidth * WindowHeight
        + floor.Walls.Sum(w => w.Openings.Count(o => o.Kind == OpeningKind.BalconyDoor)) * BalconyDoorGlass;

    private static int WindowsOf(FloorPlan floor) =>
        floor.Walls.Sum(w => w.Openings.Count(o => o.Kind == OpeningKind.Window));

    private static double SunOf(FloorPlan floor, IReadOnlyList<double> hours)
    {
        var length = floor.Walls.Sum(Length);
        return length > 0 ? floor.Walls.Select((w, i) => Length(w) * hours[i]).Sum() / length : 0;
    }

    private static double Length(WallSegment w) =>
        Math.Sqrt(Math.Pow(w.End.X - w.Start.X, 2) + Math.Pow(w.End.Y - w.Start.Y, 2));

    private static string Num(double value) =>
        Math.Round(value, 1).ToString("0.0", CultureInfo.InvariantCulture).Replace('.', ',');
}
