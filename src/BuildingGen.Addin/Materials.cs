using Autodesk.Revit.DB;
using BuildingGen.Core;

namespace BuildingGen.Addin;

/// <summary>Own materials of the generated building. Kept between builds and removed by Clear.</summary>
internal static class Materials
{
    internal const string Prefix = "GEN ";

    /// <summary>Walls of the ground floor and the plinth.</summary>
    internal const string GroundWall = Prefix + "Стіна першого поверху";

    /// <summary>Surface lines of a material, meters. A zero second step gives parallel lines.</summary>
    private sealed record Lines(string Name, double Step, double Cross = 0);

    private static readonly Lines Panels = new("GEN Плити 120x60", 0.6, 1.2);
    private static readonly Lines Courses = new("GEN Ряди 20", 0.2);
    private static readonly Lines Tiles = new("GEN Плитка 60x60", 0.6, 0.6);
    private static readonly Lines Boards = new("GEN Дошка 15", 0.15);

    public static string Name(DetailMaterial material) => material switch
    {
        DetailMaterial.Wall => Prefix + "Стіна",
        DetailMaterial.Trim => Prefix + "Пояси й обрамлення",
        DetailMaterial.Plinth => GroundWall,
        DetailMaterial.Metal => Prefix + "Темний метал",
        DetailMaterial.Aluminium => Prefix + "Алюміній",
        DetailMaterial.Railing => Prefix + "Скло огорожі",
        DetailMaterial.Glazing => Prefix + "Віконне скло",
        DetailMaterial.Roof => Prefix + "Покрівля",
        DetailMaterial.Deck => Prefix + "Терасна дошка",
        DetailMaterial.Paving => Prefix + "Бруківка",
        DetailMaterial.Lawn => Prefix + "Газон",
        DetailMaterial.Foliage => Prefix + "Листя",
        _ => Prefix + "Кора",
    };

    /// <summary>Creates the missing materials and sets the colors of the chosen tone.</summary>
    public static Dictionary<DetailMaterial, ElementId> Ensure(Document doc, FacadeTone tone)
    {
        var colors = ToneColors.Of(tone);
        var existing = new FilteredElementCollector(doc).OfClass(typeof(Material)).Cast<Material>()
            .Where(m => m.Name.StartsWith(Prefix, StringComparison.Ordinal))
            .ToDictionary(m => m.Name);
        var wallLines = tone == FacadeTone.Brick ? Courses : Panels;
        return new Dictionary<DetailMaterial, ElementId>
        {
            [DetailMaterial.Wall] = Set(DetailMaterial.Wall, colors.Wall, wallLines),
            [DetailMaterial.Plinth] = Set(DetailMaterial.Plinth, colors.Ground, Courses),
            [DetailMaterial.Trim] = Set(DetailMaterial.Trim, colors.Trim),
            [DetailMaterial.Metal] = Set(DetailMaterial.Metal, new Rgb(66, 73, 82)),
            [DetailMaterial.Aluminium] = Set(DetailMaterial.Aluminium, new Rgb(206, 212, 218)),
            [DetailMaterial.Railing] = Set(DetailMaterial.Railing, new Rgb(150, 196, 220), null, 55),
            [DetailMaterial.Glazing] = Set(DetailMaterial.Glazing, new Rgb(84, 122, 156)),
            [DetailMaterial.Roof] = Set(DetailMaterial.Roof, new Rgb(122, 126, 132)),
            [DetailMaterial.Deck] = Set(DetailMaterial.Deck, new Rgb(158, 124, 92), Boards),
            [DetailMaterial.Paving] = Set(DetailMaterial.Paving, new Rgb(186, 186, 182), Tiles),
            [DetailMaterial.Lawn] = Set(DetailMaterial.Lawn, new Rgb(122, 150, 96)),
            [DetailMaterial.Foliage] = Set(DetailMaterial.Foliage, new Rgb(88, 136, 74)),
            [DetailMaterial.Bark] = Set(DetailMaterial.Bark, new Rgb(112, 84, 62)),
        };

        ElementId Set(DetailMaterial kind, Rgb rgb, Lines? lines = null, int transparency = 0)
        {
            var name = Name(kind);
            if (!existing.TryGetValue(name, out var material))
            {
                material = (Material)doc.GetElement(Material.Create(doc, name));
            }

            material.UseRenderAppearanceForShading = false;
            material.Color = new Color(rgb.R, rgb.G, rgb.B);
            material.Transparency = transparency;
            material.SurfaceForegroundPatternId = lines is null ? ElementId.InvalidElementId : Pattern(doc, lines);
            if (lines is not null)
            {
                material.SurfaceForegroundPatternColor = Darker(rgb);
            }

            return material.Id;
        }
    }

    /// <summary>Removes the materials and their patterns. Call it after the elements and types that use them are gone.</summary>
    public static void Delete(Document doc)
    {
        foreach (var owner in new[] { typeof(Material), typeof(FillPatternElement) })
        {
            var own = new FilteredElementCollector(doc).OfClass(owner)
                .Where(e => e.Name.StartsWith(Prefix, StringComparison.Ordinal))
                .Select(e => e.Id)
                .ToList();
            if (own.Count > 0)
            {
                doc.Delete(own);
            }
        }
    }

    private static ElementId Pattern(Document doc, Lines lines)
    {
        if (FillPatternElement.GetFillPatternElementByName(doc, FillPatternTarget.Model, lines.Name) is { } existing)
        {
            return existing.Id;
        }

        var step = RevitBuilder.Feet(lines.Step);
        var pattern = lines.Cross > 0
            ? new FillPattern(lines.Name, FillPatternTarget.Model, FillPatternHostOrientation.ToHost, 0, step, RevitBuilder.Feet(lines.Cross))
            : new FillPattern(lines.Name, FillPatternTarget.Model, FillPatternHostOrientation.ToHost, 0, step);
        return FillPatternElement.Create(doc, pattern).Id;
    }

    private static Color Darker(Rgb rgb)
    {
        const double factor = 0.76;
        return new Color((byte)(rgb.R * factor), (byte)(rgb.G * factor), (byte)(rgb.B * factor));
    }
}
