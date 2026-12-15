using Autodesk.Revit.DB;
using BuildingGen.Core;

namespace BuildingGen.Addin;

/// <summary>What the last successful build made, so that Display can recolor it without rebuilding.</summary>
internal sealed record BuildRecord(
    Guid DocumentId,
    BuildingLayout Layout,
    List<List<WallRecord>> Walls,
    ElementId ViewId);

/// <summary>Per-wall colors in the GEN 3D view through element graphic overrides. The geometry is not touched.</summary>
internal static class Coloring
{
    private const string NoBuildMessage = "Спершу побудуй будівлю.";

    private const int GlassTransparency = 20;

    private static readonly BuiltInCategory[] ThinCategories =
    [
        BuiltInCategory.OST_Walls, BuiltInCategory.OST_Floors, BuiltInCategory.OST_Windows, BuiltInCategory.OST_Doors,
        BuiltInCategory.OST_GenericModel, BuiltInCategory.OST_Site, BuiltInCategory.OST_Planting,
        BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Columns
    ];

    private static BuildRecord? _last;

    public static void Remember(Document doc, BuildingLayout layout, List<List<WallRecord>> walls, ElementId viewId) =>
        _last = new BuildRecord(doc.CreationGUID, layout, walls, viewId);

    public static void Forget() => _last = null;

    /// <summary>The last build, if it belongs to this document and its walls still exist (not undone or deleted).</summary>
    public static BuildRecord Require(Document doc)
    {
        var record = _last;
        if (record is null || record.DocumentId != doc.CreationGUID)
        {
            throw new BuildFailure(NoBuildMessage);
        }

        foreach (var floor in record.Walls)
        {
            foreach (var wall in floor)
            {
                if (doc.GetElement(wall.Id) is null)
                {
                    throw new BuildFailure(NoBuildMessage);
                }
            }
        }

        if (doc.GetElement(record.ViewId) is not View3D)
        {
            throw new BuildFailure("Вид GEN 3D не знайдено. Побудуй будівлю ще раз.");
        }

        return record;
    }

    /// <summary>Palette colors, or null for plain mode. Never calls the palette for <see cref="ColorMode.None"/>.</summary>
    public static IReadOnlyList<IReadOnlyList<Rgb>>? Palette(BuildingLayout layout, DisplayOptions display) =>
        display.Mode == ColorMode.None ? null : FacadePalette.Colors(layout, display);

    /// <summary>Recolors the walls of the record. Null colors remove the overrides. Returns the number of walls colored.</summary>
    public static int Apply(Document doc, View view, BuildRecord record, IReadOnlyList<IReadOnlyList<Rgb>>? colors)
    {
        var watch = BuildTrace.Start();
        var plain = new OverrideGraphicSettings();
        ElementId? solid = null;
        if (colors is not null)
        {
            solid = FindSolidFill(doc)
                    ?? throw new BuildFailure("У проєкті немає суцільної заливки для розфарбування.");
        }

        SetLook(view, colors is not null);

        var count = 0;
        for (var i = 0; i < record.Walls.Count; i++)
        {
            for (var j = 0; j < record.Walls[i].Count; j++)
            {
                var wall = record.Walls[i][j];
                if (colors is null || i >= colors.Count || j >= colors[i].Count)
                {
                    view.SetElementOverrides(wall.Id, plain);
                    foreach (var panel in wall.Panels)
                    {
                        view.SetElementOverrides(panel, plain);
                    }

                    continue;
                }

                var rgb = colors[i][j];
                var color = new Color(rgb.R, rgb.G, rgb.B);
                var settings = Overrides(solid!, color);
                view.SetElementOverrides(wall.Id, settings);
                // The wall override does not reach curtain panels.
                foreach (var panel in wall.Panels)
                {
                    view.SetElementOverrides(panel, settings);
                }

                count++;
            }
        }

        BuildTrace.Phase("colors", watch);
        return count;
    }

    /// <summary>
    /// Color maps use flat opaque colors: shading and glass reflections would change them,
    /// and a wall could not be compared with the legend. The plain look is shaded with clear glass.
    /// </summary>
    public static void SetLook(View view, bool colored)
    {
        try
        {
            view.DisplayStyle = colored ? DisplayStyle.FlatColors : DisplayStyle.ShadingWithEdges;
            // Thin edges: with the default weights the lines of small details merge into dark spots.
            foreach (var category in ThinCategories)
            {
                view.SetCategoryOverrides(new ElementId(category), new OverrideGraphicSettings().SetProjectionLineWeight(1));
            }

            var glass = new OverrideGraphicSettings().SetProjectionLineWeight(1);
            if (!colored)
            {
                glass.SetSurfaceTransparency(GlassTransparency);
            }

            view.SetCategoryOverrides(new ElementId(BuiltInCategory.OST_CurtainWallPanels), glass);
        }
        catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException)
        {
            // A view template can control these settings. The colors themselves still work.
        }
    }

    private static OverrideGraphicSettings Overrides(ElementId solid, Color color) =>
        new OverrideGraphicSettings()
            .SetSurfaceForegroundPatternId(solid)
            .SetSurfaceForegroundPatternColor(color)
            .SetSurfaceForegroundPatternVisible(true);

    private static ElementId? FindSolidFill(Document doc)
    {
        FillPatternElement? any = null;
        foreach (var element in new FilteredElementCollector(doc).OfClass(typeof(FillPatternElement)))
        {
            var pattern = ((FillPatternElement)element).GetFillPattern();
            if (!pattern.IsSolidFill)
            {
                continue;
            }

            if (pattern.Target == FillPatternTarget.Drafting)
            {
                return element.Id;
            }

            any ??= (FillPatternElement)element;
        }

        return any?.Id;
    }
}
