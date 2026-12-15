using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using BuildingGen.Core;

namespace BuildingGen.Addin;

/// <summary>One generated wall. Panels are filled for curtain walls only.</summary>
internal sealed class WallRecord(ElementId id)
{
    public ElementId Id { get; } = id;

    public List<ElementId> Panels { get; } = [];
}

/// <param name="Sizes">Real sizes of the wall and window types, for the details around them.</param>
internal sealed record FacadeResult(int Count, List<List<WallRecord>> Walls, DetailSizes Sizes);

/// <summary>Walls of all floors with their glass type, windows and doors.</summary>
internal static class FacadeBuilder
{
    internal const string GlassTypeName = "GEN Скло";
    private const string WallTypeName = "GEN Стіна";
    private const string GroundWallTypeName = "GEN Стіна першого поверху";

    internal static readonly string[] OwnTypeNames = [GlassTypeName, WallTypeName, GroundWallTypeName];

    private const double WindowWidthTarget = 1.35;
    private const double DoorWidthTarget = 1.0;
    private const double WindowSill = 0.9;

    private static readonly BuiltInParameter[] WidthParameters =
    [
        BuiltInParameter.WINDOW_WIDTH, BuiltInParameter.DOOR_WIDTH,
        BuiltInParameter.FAMILY_WIDTH_PARAM, BuiltInParameter.FAMILY_ROUGH_WIDTH_PARAM
    ];

    private static readonly BuiltInParameter[] HeightParameters =
    [
        BuiltInParameter.WINDOW_HEIGHT, BuiltInParameter.DOOR_HEIGHT,
        BuiltInParameter.FAMILY_HEIGHT_PARAM, BuiltInParameter.FAMILY_ROUGH_HEIGHT_PARAM
    ];

    private static readonly BuiltInParameter[] MullionParameters =
    [
        BuiltInParameter.AUTO_MULLION_INTERIOR_VERT, BuiltInParameter.AUTO_MULLION_INTERIOR_HORIZ,
        BuiltInParameter.AUTO_MULLION_BORDER1_VERT, BuiltInParameter.AUTO_MULLION_BORDER1_HORIZ,
        BuiltInParameter.AUTO_MULLION_BORDER2_VERT, BuiltInParameter.AUTO_MULLION_BORDER2_HORIZ
    ];

    private sealed record OpeningRequest(Wall Wall, WallSegment Segment, WallOpening Opening, Level Level);

    public static FacadeResult Build(Document doc, BuildingParameters p, BuildingLayout layout,
        IReadOnlyList<Level> levels, WallType template, IReadOnlyDictionary<DetailMaterial, ElementId> materials,
        List<string> warnings)
    {
        var watch = BuildTrace.Start();
        var solidType = EnsureWallType(doc, template, WallTypeName, materials[DetailMaterial.Wall]);
        var groundType = EnsureWallType(doc, template, GroundWallTypeName, materials[DetailMaterial.Plinth]);
        var floors = layout.Floors;
        var needGlass = floors.Any(f => f.Walls.Any(w => w.Fill == WallFill.Glass));
        WallType? glassType = null;
        if (needGlass)
        {
            glassType = EnsureGlassType(doc);
            if (glassType is null)
            {
                warnings.Add("Скляні стіни замінено суцільними: у проєкті немає типу навісної стіни");
            }
        }

        BuildTrace.Phase("glass type", watch);

        var count = 0;
        var walls = new List<List<WallRecord>>(floors.Count);
        var glassWalls = new List<(Wall Wall, WallRecord Record)>();
        var solidWalls = new List<(Wall Wall, WallSegment Segment)>();
        var requests = new List<OpeningRequest>();
        for (var i = 0; i < floors.Count; i++)
        {
            var floor = floors[i];
            var records = new List<WallRecord>(floor.Walls.Count);
            walls.Add(records);
            foreach (var segment in floor.Walls)
            {
                var glass = segment.Fill == WallFill.Glass && glassType is not null;
                var wall = CreateWall(doc, segment, glass ? glassType! : i == 0 ? groundType : solidType, levels[i],
                    RevitBuilder.Feet(floor.Height));
                var record = new WallRecord(wall.Id);
                records.Add(record);
                count++;
                if (glass)
                {
                    glassWalls.Add((wall, record));
                }
                else
                {
                    solidWalls.Add((wall, segment));
                }

                foreach (var opening in segment.Openings)
                {
                    requests.Add(new OpeningRequest(wall, segment, opening, levels[i]));
                }
            }
        }

        BuildTrace.Phase("walls", watch);

        var windowSymbol = requests.Any(r => r.Opening.Kind == OpeningKind.Window)
            ? PickWindow(doc, p) : null;
        var doorSymbol = requests.Any(r => r.Opening.Kind == OpeningKind.Door)
            ? PickDoor(doc, p) : null;
        var balconySymbol = requests.Any(r => r.Opening.Kind == OpeningKind.BalconyDoor)
            ? PickBalconyDoor(doc, p) : null;
        windowSymbol = OwnSymbol(windowSymbol, materials);
        doorSymbol = OwnSymbol(doorSymbol, materials);
        balconySymbol = OwnSymbol(balconySymbol, materials);
        var needWindows = requests.Any(r => r.Opening.Kind == OpeningKind.Window);
        var needDoors = requests.Any(r => r.Opening.Kind == OpeningKind.Door);
        if (needWindows && windowSymbol is null)
        {
            warnings.Add(needDoors && doorSymbol is null
                ? "Вікна й двері пропущено: у проєкті немає сімейств вікон і дверей"
                : "Вікна пропущено: у проєкті немає сімейства вікон");
        }
        else if (needDoors && doorSymbol is null)
        {
            warnings.Add("Двері пропущено: у проєкті немає сімейства дверей");
        }

        // One regeneration is enough for activated symbols, curtain grids and hosting.
        foreach (var symbol in new[] { windowSymbol, doorSymbol, balconySymbol })
        {
            if (symbol is { IsActive: false })
            {
                symbol.Activate();
            }
        }

        if (glassWalls.Count > 0 || requests.Count > 0)
        {
            doc.Regenerate();
            foreach (var (wall, segment) in solidWalls)
            {
                FaceOutside(wall, Outward(segment));
            }

            BuildTrace.Phase("regenerate", watch);
        }

        CollectPanels(glassWalls, warnings);

        var sill = SillHeight(p, windowSymbol);
        if (windowSymbol is not null || doorSymbol is not null || balconySymbol is not null)
        {
            count += CreateOpenings(doc, requests, windowSymbol, doorSymbol, balconySymbol, sill, warnings);
            BuildTrace.Phase("openings", watch);
        }

        return new FacadeResult(count, walls, Sizes(solidType, windowSymbol, sill));
    }

    /// <summary>
    /// Copy of a window or door type with own glass and dark frames, when the family has material parameters.
    /// Template glass is almost white in a shaded view.
    /// </summary>
    private static FamilySymbol? OwnSymbol(FamilySymbol? source, IReadOnlyDictionary<DetailMaterial, ElementId> materials)
    {
        if (source is null)
        {
            return null;
        }

        var name = Materials.Prefix + source.Name;
        var own = source.Family.GetFamilySymbolIds()
            .Select(id => source.Document.GetElement(id))
            .OfType<FamilySymbol>()
            .FirstOrDefault(s => s.Name == name);
        if (own is not null)
        {
            return own;
        }

        own = (FamilySymbol)source.Duplicate(name);
        foreach (Parameter parameter in own.Parameters)
        {
            if (parameter.IsReadOnly || parameter.StorageType != StorageType.ElementId
                || parameter.Definition.GetDataType() != SpecTypeId.Reference.Material)
            {
                continue;
            }

            var glass = new[] { "Glass", "Glazing", "Pane ", "Скл" }
                .Any(part => parameter.Definition.Name.Contains(part, StringComparison.OrdinalIgnoreCase))
                && !parameter.Definition.Name.Contains("Stop", StringComparison.OrdinalIgnoreCase);
            BuildTrace.Note($"{own.FamilyName}: {parameter.Definition.Name} = {(glass ? "glass" : "frame")}");
            parameter.Set(materials[glass ? DetailMaterial.Glazing : DetailMaterial.Metal]);
        }

        return own;
    }

    internal static bool HasOwnSymbols(Document doc) =>
        new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol))
            .Any(s => s.Name.StartsWith(Materials.Prefix, StringComparison.Ordinal));

    /// <summary>Own window and door types without instances. A type that the user placed somewhere stays.</summary>
    internal static IEnumerable<ElementId> UnusedOwnSymbols(Document doc)
    {
        foreach (var category in new[] { BuiltInCategory.OST_Windows, BuiltInCategory.OST_Doors })
        {
            var used = new FilteredElementCollector(doc).OfCategory(category).OfClass(typeof(FamilyInstance))
                .Select(i => i.GetTypeId())
                .ToHashSet();
            foreach (var symbol in new FilteredElementCollector(doc).OfCategory(category).OfClass(typeof(FamilySymbol)))
            {
                if (symbol.Name.StartsWith(Materials.Prefix, StringComparison.Ordinal) && !used.Contains(symbol.Id))
                {
                    yield return symbol.Id;
                }
            }
        }
    }

    private static DetailSizes Sizes(WallType wallType, FamilySymbol? window, double sill)
    {
        var nominal = new DetailSizes();
        double width = 0, height = 0;
        if (window is not null)
        {
            width = SizeMeters(window, WidthParameters);
            height = SizeMeters(window, HeightParameters);
        }

        return new DetailSizes(
            UnitUtils.ConvertFromInternalUnits(wallType.Width, UnitTypeId.Meters) / 2,
            width > 0 ? width : nominal.WindowWidth,
            height > 0 ? height : nominal.WindowHeight,
            sill);
    }

    private static double SillHeight(BuildingParameters p, FamilySymbol? window)
    {
        var height = window is null ? 0 : SizeMeters(window, HeightParameters);
        return height > 0
            ? Math.Clamp(WindowSill, 0.1, Math.Max(0.1, p.FloorHeight - 0.2 - height))
            : WindowSill;
    }

    /// <summary>Copy of a project wall type in the own material. The type of the user is not changed.</summary>
    private static WallType EnsureWallType(Document doc, WallType template, string name, ElementId material)
    {
        var type = new FilteredElementCollector(doc).OfClass(typeof(WallType)).Cast<WallType>()
                       .FirstOrDefault(t => t.Name == name)
                   ?? (WallType)template.Duplicate(name);
        if (type.GetCompoundStructure() is not { } structure)
        {
            return type;
        }

        var changed = false;
        for (var i = 0; i < structure.LayerCount; i++)
        {
            if (structure.GetMaterialId(i) != material)
            {
                structure.SetMaterialId(i, material);
                changed = true;
            }
        }

        if (changed)
        {
            type.SetCompoundStructure(structure);
        }

        return type;
    }

    private static Wall CreateWall(Document doc, WallSegment segment, WallType type, Level level, double height)
    {
        var z = level.Elevation;
        var line = Line.CreateBound(RevitBuilder.Point(segment.Start, z), RevitBuilder.Point(segment.End, z));
        // Revit puts the exterior side to the left of the line, the outside of a segment is to the right.
        var wall = Wall.Create(doc, line, type.Id, level.Id, height, 0, true, false);
        RevitBuilder.MarkElement(wall);
        return wall;
    }

    /// <summary>The outside of a segment is to the right of Start to End.</summary>
    private static XYZ Outward(WallSegment segment)
    {
        var dx = segment.End.X - segment.Start.X;
        var dy = segment.End.Y - segment.Start.Y;
        return new XYZ(dy, -dx, 0).Normalize();
    }

    /// <summary>Needs regenerated walls: the orientation of a new wall is not available before that.</summary>
    private static void FaceOutside(Wall wall, XYZ outward)
    {
        // Curtain and stacked walls have no exterior face: Orientation does not change when they are flipped.
        if (wall.WallType.Kind == WallKind.Basic && wall.Orientation.DotProduct(outward) < 0)
        {
            wall.Flip();
        }
    }

    private static void CollectPanels(List<(Wall Wall, WallRecord Record)> glassWalls, List<string> warnings)
    {
        var lines = 0;
        foreach (var (wall, record) in glassWalls)
        {
            var grid = wall.CurtainGrid;
            if (grid is null)
            {
                continue;
            }

            lines += grid.NumULines + grid.NumVLines;
            record.Panels.AddRange(grid.GetPanelIds());
        }

        if (glassWalls.Count > 0 && lines == 0)
        {
            warnings.Add("Скляні стіни без сітки: тип навісної стіни в проєкті не дозволив задати кроки сітки");
        }
    }

    // ---- glass wall type ----

    private static WallType? EnsureGlassType(Document doc)
    {
        var types = new FilteredElementCollector(doc).OfClass(typeof(WallType)).Cast<WallType>().ToList();
        var glass = types.FirstOrDefault(t => t.Name == GlassTypeName);
        if (glass is null)
        {
            var curtain = types.Where(t => t.Kind == WallKind.Curtain).ToList();
            var source = curtain.FirstOrDefault(t => t.Name.Contains("Curtain", StringComparison.OrdinalIgnoreCase))
                         ?? curtain.FirstOrDefault();
            if (source is null)
            {
                return null;
            }

            glass = (WallType)source.Duplicate(GlassTypeName);
        }

        // One panel per floor height: vertical lines only and no mullions. Mullions multiply the build time.
        // Maximum spacing makes the panels of a wall equal, the detail fins rely on that.
        SetInteger(glass, BuiltInParameter.SPACING_LAYOUT_VERT, (int)SpacingRuleLayout.MaximumSpacing);
        SetDouble(glass, BuiltInParameter.SPACING_LENGTH_VERT, RevitBuilder.Feet(BuildingDetails.GlassPanel));
        SetInteger(glass, BuiltInParameter.SPACING_LAYOUT_HORIZ, (int)SpacingRuleLayout.None);
        foreach (var mullion in MullionParameters)
        {
            SetElement(glass, mullion, ElementId.InvalidElementId);
        }

        if (EnsurePanelType(doc) is { } panel)
        {
            SetElement(glass, BuiltInParameter.AUTO_PANEL_WALL, panel.Id);
        }

        return glass;
    }

    /// <summary>Own panel type with a tinted material: template glass is colorless and hides the color overrides.</summary>
    private static PanelType? EnsurePanelType(Document doc)
    {
        var types = new FilteredElementCollector(doc).OfClass(typeof(PanelType)).Cast<PanelType>().ToList();
        if (types.FirstOrDefault(t => t.Name == GlassTypeName) is { } existing)
        {
            return existing;
        }

        // Only system panels have a material parameter on the type.
        var source = types.FirstOrDefault(t => t.get_Parameter(BuiltInParameter.MATERIAL_ID_PARAM) is { IsReadOnly: false });
        if (source is null)
        {
            return null;
        }

        var material = new FilteredElementCollector(doc).OfClass(typeof(Material)).Cast<Material>()
                           .FirstOrDefault(m => m.Name == GlassTypeName)
                       ?? (Material)doc.GetElement(Material.Create(doc, GlassTypeName));
        material.UseRenderAppearanceForShading = false;
        material.Color = new Color(96, 156, 200);
        // Opaque, so that color maps look exactly like the legend. The plain look adds transparency in the view.
        material.Transparency = 0;

        var panel = (PanelType)source.Duplicate(GlassTypeName);
        SetElement(panel, BuiltInParameter.MATERIAL_ID_PARAM, material.Id);
        return panel;
    }

    private static void SetInteger(Element type, BuiltInParameter parameter, int value)
    {
        if (type.get_Parameter(parameter) is { IsReadOnly: false, StorageType: StorageType.Integer } p)
        {
            p.Set(value);
        }
    }

    private static void SetDouble(Element type, BuiltInParameter parameter, double value)
    {
        if (type.get_Parameter(parameter) is { IsReadOnly: false, StorageType: StorageType.Double } p)
        {
            p.Set(value);
        }
    }

    private static void SetElement(Element type, BuiltInParameter parameter, ElementId value)
    {
        if (type.get_Parameter(parameter) is { IsReadOnly: false, StorageType: StorageType.ElementId } p)
        {
            p.Set(value);
        }
    }

    // ---- windows and doors ----

    private static FamilySymbol? PickWindow(Document doc, BuildingParameters p) =>
        Pick(doc, BuiltInCategory.OST_Windows, (symbol, width, height) =>
        {
            var score = width > 0 ? Math.Abs(width - WindowWidthTarget) : 5;
            // A window must be narrower than the step. When none is, the narrowest wins.
            var limit = p.WindowStep - 0.6;
            if (width > limit)
            {
                score += 3 + (width - limit);
            }

            if (height > 0 && WindowSill + height > p.FloorHeight - 0.2)
            {
                score += 3;
            }

            // Fixed windows look cleaner on a generated facade.
            return IsNamed(symbol, "Fixed") ? score - 0.4 : score;
        });

    private static FamilySymbol? PickDoor(Document doc, BuildingParameters p) =>
        Pick(doc, BuiltInCategory.OST_Doors, (symbol, width, height) =>
        {
            var score = width > 0 ? Math.Abs(width - DoorWidthTarget) : 5;
            if (height > 0 && height > p.FloorHeight - 0.1)
            {
                score += 3;
            }

            return IsNamed(symbol, "Exterior", "Entrance", "Entry", "External") ? score - 1 : score;
        });

    /// <summary>A glass door if the project has one that fits between the windows, otherwise the usual one.</summary>
    private static FamilySymbol? PickBalconyDoor(Document doc, BuildingParameters p) =>
        Pick(doc, BuiltInCategory.OST_Doors, (symbol, width, height) =>
        {
            var score = width > 0 ? Math.Abs(width - DoorWidthTarget) : 5;
            if (width > p.WindowStep - 1 || height > p.FloorHeight - 0.1)
            {
                score += 5;
            }

            return IsNamed(symbol, "Glass", "Sliding", "Patio", "French") ? score - 2 : score;
        });

    /// <summary>Lowest score wins. Size is read from the type, meters, 0 when unknown.</summary>
    private static FamilySymbol? Pick(Document doc, BuiltInCategory category, Func<FamilySymbol, double, double, double> score)
    {
        FamilySymbol? best = null;
        var bestScore = double.MaxValue;
        foreach (var element in new FilteredElementCollector(doc).OfCategory(category).OfClass(typeof(FamilySymbol)))
        {
            var symbol = (FamilySymbol)element;
            if (symbol.Name.StartsWith(Materials.Prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var value = score(symbol, SizeMeters(symbol, WidthParameters), SizeMeters(symbol, HeightParameters));
            if (value < bestScore)
            {
                best = symbol;
                bestScore = value;
            }
        }

        return best;
    }

    private static bool IsNamed(FamilySymbol symbol, params string[] parts) =>
        parts.Any(part => symbol.Name.Contains(part, StringComparison.OrdinalIgnoreCase)
                          || symbol.FamilyName.Contains(part, StringComparison.OrdinalIgnoreCase));

    private static double SizeMeters(FamilySymbol symbol, BuiltInParameter[] candidates)
    {
        foreach (var candidate in candidates)
        {
            if (symbol.get_Parameter(candidate) is { StorageType: StorageType.Double } parameter && parameter.AsDouble() > 0)
            {
                return UnitUtils.ConvertFromInternalUnits(parameter.AsDouble(), UnitTypeId.Meters);
            }
        }

        return 0;
    }

    private static int CreateOpenings(Document doc, List<OpeningRequest> requests, FamilySymbol? windowSymbol,
        FamilySymbol? doorSymbol, FamilySymbol? balconySymbol, double sill, List<string> warnings)
    {
        var items = new List<(XYZ Location, FamilySymbol Symbol, OpeningRequest Request)>(requests.Count);
        var outward = new Dictionary<ElementId, XYZ>();
        foreach (var request in requests)
        {
            var window = request.Opening.Kind == OpeningKind.Window;
            var symbol = request.Opening.Kind switch
            {
                OpeningKind.Window => windowSymbol,
                OpeningKind.Door => doorSymbol,
                _ => balconySymbol,
            };
            if (symbol is null)
            {
                continue;
            }

            var segment = request.Segment;
            var dx = segment.End.X - segment.Start.X;
            var dy = segment.End.Y - segment.Start.Y;
            var length = Math.Sqrt(dx * dx + dy * dy);
            var t = request.Opening.Offset / length;
            var location = RevitBuilder.Point(
                new PlanPoint(segment.Start.X + dx * t, segment.Start.Y + dy * t),
                request.Level.Elevation + (window ? RevitBuilder.Feet(sill) : 0));
            var direction = Outward(segment);
            items.Add((location, symbol, request));
            outward[request.Wall.Id] = direction;
        }

        if (items.Count == 0)
        {
            return 0;
        }

        var watch = BuildTrace.Start();
        ICollection<ElementId> created;
        try
        {
            created = doc.Create.NewFamilyInstances2(items.Select(item =>
                new Autodesk.Revit.Creation.FamilyInstanceCreationData(item.Location, item.Symbol, item.Request.Wall,
                    item.Request.Level, StructuralType.NonStructural)).ToList());
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // One bad opening must not fail the whole batch: place them one by one.
            created = [];
            var failed = 0;
            foreach (var item in items)
            {
                try
                {
                    var instance = doc.Create.NewFamilyInstance(item.Location, item.Symbol, item.Request.Wall,
                        item.Request.Level, StructuralType.NonStructural);
                    created.Add(instance.Id);
                }
                catch (Exception single) when (single is ArgumentException or InvalidOperationException)
                {
                    failed++;
                }
            }

            if (failed > 0)
            {
                warnings.Add($"Не вдалося створити вікон або дверей: {failed}");
            }
        }

        BuildTrace.Phase("openings create", watch);

        // The facing direction and the sill height are known only after a regeneration.
        doc.Regenerate();
        BuildTrace.Phase("openings regenerate", watch);
        var sillFeet = RevitBuilder.Feet(sill);
        foreach (var id in created)
        {
            if (doc.GetElement(id) is not FamilyInstance instance)
            {
                continue;
            }

            RevitBuilder.MarkElement(instance);
            if (FacesInside(instance, outward))
            {
                instance.flipFacing();
            }

            if (instance.Symbol.Category?.BuiltInCategory == BuiltInCategory.OST_Windows
                && instance.get_Parameter(BuiltInParameter.INSTANCE_SILL_HEIGHT_PARAM) is { IsReadOnly: false } sillParameter
                && Math.Abs(sillParameter.AsDouble() - sillFeet) > RevitBuilder.Feet(0.001))
            {
                sillParameter.Set(sillFeet);
            }
        }

        BuildTrace.Phase("openings adjust", watch);
        return created.Count;
    }

    private static bool FacesInside(FamilyInstance instance, Dictionary<ElementId, XYZ> outward) =>
        instance.CanFlipFacing && instance.Host is { } host && outward.TryGetValue(host.Id, out var direction)
        && instance.FacingOrientation.DotProduct(direction) < 0;
}
