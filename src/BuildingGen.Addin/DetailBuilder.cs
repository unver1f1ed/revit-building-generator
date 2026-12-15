using Autodesk.Revit.DB;
using BuildingGen.Core;

namespace BuildingGen.Addin;

/// <summary>
/// Details of the building as DirectShape elements: one per floor and kind.
/// Families would look the same but take many times longer to place.
/// </summary>
internal static class DetailBuilder
{
    public static int Build(Document doc, BuildingParameters p, BuildingLayout layout, DetailSizes sizes,
        IReadOnlyDictionary<DetailMaterial, ElementId> materials, List<string> warnings)
    {
        var watch = BuildTrace.Start();
        var options = materials.ToDictionary(m => m.Key, m => new SolidOptions(m.Value, ElementId.InvalidElementId));
        var count = 0;
        var skipped = 0;
        foreach (var group in BuildingDetails.Calculate(p, layout, sizes))
        {
            var solids = new List<GeometryObject>(group.Prisms.Count);
            foreach (var prism in group.Prisms)
            {
                try
                {
                    solids.Add(CreateSolid(prism, options[prism.Material]));
                }
                catch (Autodesk.Revit.Exceptions.ApplicationException)
                {
                    // One bad shape must not cost the whole building.
                    skipped++;
                }
            }

            if (solids.Count == 0)
            {
                continue;
            }

            var shape = DirectShape.CreateElement(doc, Category(doc, group.Kind));
            shape.ApplicationId = RevitBuilder.Mark;
            shape.SetShape(solids);
            shape.SetName(Title(group));
            RevitBuilder.MarkElement(shape);
            count++;
        }

        if (skipped > 0)
        {
            warnings.Add($"Не вдалося створити деталей: {skipped}");
        }

        BuildTrace.Phase("details", watch);
        return count;
    }

    private static Solid CreateSolid(DetailPrism prism, SolidOptions options)
    {
        double bottom = RevitBuilder.Feet(prism.Bottom), top = RevitBuilder.Feet(prism.Top);
        if (prism.TopScale != 1)
        {
            return GeometryCreationUtilities.CreateBlendGeometry(
                RevitBuilder.OutlineLoop(prism.Outline, bottom), RevitBuilder.OutlineLoop(prism.TopOutline, top), null, options);
        }

        List<CurveLoop> loops = [RevitBuilder.OutlineLoop(prism.Outline, bottom)];
        if (prism.Hole is not null)
        {
            loops.Add(RevitBuilder.OutlineLoop(prism.Hole, bottom));
        }

        return GeometryCreationUtilities.CreateExtrusionGeometry(loops, XYZ.BasisZ, top - bottom, options);
    }

    /// <summary>The surroundings get their own categories, so they can be hidden in a view with one click.</summary>
    private static ElementId Category(Document doc, DetailKind kind)
    {
        var wanted = new ElementId(kind switch
        {
            DetailKind.Ground => BuiltInCategory.OST_Site,
            DetailKind.Trees => BuiltInCategory.OST_Planting,
            _ => BuiltInCategory.OST_GenericModel,
        });
        return DirectShape.IsValidCategoryId(wanted, doc) ? wanted : new ElementId(BuiltInCategory.OST_GenericModel);
    }

    private static string Title(DetailGroup group)
    {
        var name = group.Kind switch
        {
            DetailKind.Facade => "GEN Фасад",
            DetailKind.Balconies => "GEN Балкони",
            DetailKind.Roof => "GEN Дах",
            DetailKind.Ground => "GEN Ділянка",
            _ => "GEN Дерева",
        };
        return group.Floor < 0 ? name : $"{name}, поверх {group.Floor + 1}";
    }
}
