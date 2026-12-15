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

internal sealed record FacadeResult(int Count, List<List<WallRecord>> Walls);

/// <summary>Walls of all floors with their glass type, windows and doors.</summary>
internal static class FacadeBuilder
{
    internal const string GlassTypeName = "GEN Скло";

    /// <summary>Vertical grid lines of the glass type, meters.</summary>
    private const double GlassSpacing = 1.5;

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

    private sealed record OpeningRequest(Wall Wall, WallSegment Segment, WallOpening Opening, Level Level);

    public static FacadeResult Build(Document doc, BuildingParameters p, BuildingLayout layout,
        IReadOnlyList<Level> levels, WallType solidType, List<string> warnings)
    {
        var watch = BuildTrace.Start();
        var floors = layout.Floors;
        var needGlass = floors.Any(f => f.Walls.Any(w => w.Fill == WallFill.Glass));
        WallType? glassType = null;
        if (needGlass)
        {
            glassType = EnsureGlassType(doc, p.FloorHeight);
            if (glassType is null)
            {
                warnings.Add("Скляні стіни замінено суцільними: у проєкті немає типу навісної стіни");
            }
        }

        BuildTrace.Phase("glass type", watch);

        var count = 0;
        var walls = new List<List<WallRecord>>(floors.Count);
        var glassWalls = new List<(Wall Wall, WallRecord Record)>();
        var requests = new List<OpeningRequest>();
        for (var i = 0; i < floors.Count; i++)
        {
            var floor = floors[i];
            var records = new List<WallRecord>(floor.Walls.Count);
            walls.Add(records);
            foreach (var segment in floor.Walls)
            {
                var glass = segment.Fill == WallFill.Glass && glassType is not null;
                var wall = CreateWall(doc, segment, glass ? glassType! : solidType, levels[i],
                    RevitBuilder.Feet(floor.Height));
                var record = new WallRecord(wall.Id);
                records.Add(record);
                count++;
                if (glass)
                {
                    glassWalls.Add((wall, record));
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
        if (windowSymbol is { IsActive: false })
        {
            windowSymbol.Activate();
        }

        if (doorSymbol is { IsActive: false })
        {
            doorSymbol.Activate();
        }

        if (glassWalls.Count > 0 || requests.Count > 0)
        {
            doc.Regenerate();
            BuildTrace.Phase("regenerate", watch);
        }

        CollectPanels(glassWalls, warnings);

        if (windowSymbol is not null || doorSymbol is not null)
        {
            count += CreateOpenings(doc, p, requests, windowSymbol, doorSymbol, warnings);
            BuildTrace.Phase("openings", watch);
        }

        return new FacadeResult(count, walls);
    }

    private static Wall CreateWall(Document doc, WallSegment segment, WallType type, Level level, double height)
    {
        var z = level.Elevation;
        var line = Line.CreateBound(RevitBuilder.Point(segment.Start, z), RevitBuilder.Point(segment.End, z));
        var wall = Wall.Create(doc, line, type.Id, level.Id, height, 0, false, false);
        RevitBuilder.MarkElement(wall);
        FaceOutside(wall, Outward(segment));
        return wall;
    }

    /// <summary>The outside of a segment is to the right of Start to End.</summary>
    private static XYZ Outward(WallSegment segment)
    {
        var dx = segment.End.X - segment.Start.X;
        var dy = segment.End.Y - segment.Start.Y;
        return new XYZ(dy, -dx, 0).Normalize();
    }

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

    private static WallType? EnsureGlassType(Document doc, double floorHeight)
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

        // Vertical lines (spaced along the wall) and horizontal lines (spaced up the wall).
        SetInteger(glass, BuiltInParameter.SPACING_LAYOUT_VERT, 1);
        SetDouble(glass, BuiltInParameter.SPACING_LENGTH_VERT, RevitBuilder.Feet(GlassSpacing));
        SetInteger(glass, BuiltInParameter.SPACING_LAYOUT_HORIZ, 1);
        SetDouble(glass, BuiltInParameter.SPACING_LENGTH_HORIZ, RevitBuilder.Feet(floorHeight / 2));

        var mullion = new FilteredElementCollector(doc).OfClass(typeof(MullionType)).FirstOrDefault();
        if (mullion is not null)
        {
            SetElement(glass, BuiltInParameter.AUTO_MULLION_INTERIOR_VERT, mullion.Id);
            SetElement(glass, BuiltInParameter.AUTO_MULLION_INTERIOR_HORIZ, mullion.Id);
        }

        return glass;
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

    /// <summary>Lowest score wins. Size is read from the type, meters, 0 when unknown.</summary>
    private static FamilySymbol? Pick(Document doc, BuiltInCategory category, Func<FamilySymbol, double, double, double> score)
    {
        FamilySymbol? best = null;
        var bestScore = double.MaxValue;
        foreach (var element in new FilteredElementCollector(doc).OfCategory(category).OfClass(typeof(FamilySymbol)))
        {
            var symbol = (FamilySymbol)element;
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

    private static int CreateOpenings(Document doc, BuildingParameters p, List<OpeningRequest> requests,
        FamilySymbol? windowSymbol, FamilySymbol? doorSymbol, List<string> warnings)
    {
        var windowHeight = windowSymbol is null ? 0 : SizeMeters(windowSymbol, HeightParameters);
        var sill = windowHeight > 0
            ? Math.Clamp(WindowSill, 0.1, Math.Max(0.1, p.FloorHeight - 0.2 - windowHeight))
            : WindowSill;

        var items = new List<(XYZ Location, FamilySymbol Symbol, OpeningRequest Request)>(requests.Count);
        var outward = new Dictionary<ElementId, XYZ>();
        foreach (var request in requests)
        {
            var window = request.Opening.Kind == OpeningKind.Window;
            var symbol = window ? windowSymbol : doorSymbol;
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
            items.Add((location, symbol, request));
            outward[request.Wall.Id] = Outward(segment);
        }

        if (items.Count == 0)
        {
            return 0;
        }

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

        foreach (var id in created)
        {
            if (doc.GetElement(id) is not FamilyInstance instance)
            {
                continue;
            }

            RevitBuilder.MarkElement(instance);
            if (instance.Host is { } host && outward.TryGetValue(host.Id, out var direction)
                && instance.CanFlipFacing && instance.FacingOrientation.DotProduct(direction) < 0)
            {
                instance.flipFacing();
            }

            if (instance.Symbol.Category?.BuiltInCategory == BuiltInCategory.OST_Windows
                && instance.get_Parameter(BuiltInParameter.INSTANCE_SILL_HEIGHT_PARAM) is { IsReadOnly: false } sillParameter)
            {
                sillParameter.Set(RevitBuilder.Feet(sill));
            }
        }

        return created.Count;
    }
}
