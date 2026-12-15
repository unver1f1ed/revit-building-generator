using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using BuildingGen.Core;

namespace BuildingGen.Addin;

/// <summary>A problem the user can understand. The message is shown in the window as is.</summary>
internal sealed class BuildFailure(string message) : Exception(message);

internal sealed record BuildOutcome(int ElementCount, IReadOnlyList<string> Warnings, List<List<WallRecord>> Walls);

/// <summary>All Revit API calls that create or delete the generated building.</summary>
internal static class RevitBuilder
{
    internal const string Mark = "AECGEN";
    private const string LevelPrefix = "GEN Поверх ";
    private const string GridPrefix = "GEN-";
    private const string ViewName = "GEN 3D";

    /// <summary>The top columns end inside the roof slab, so their edges do not show through the roof, meters.</summary>
    private const double ColumnTopGap = 0.1;

    // Base level, top level, base offset, top offset. Structural columns normally use the first set.
    private static readonly (BuiltInParameter BaseLevel, BuiltInParameter TopLevel, BuiltInParameter BaseOffset, BuiltInParameter TopOffset)[] ColumnParameterSets =
    [
        (BuiltInParameter.FAMILY_BASE_LEVEL_PARAM, BuiltInParameter.FAMILY_TOP_LEVEL_PARAM,
            BuiltInParameter.FAMILY_BASE_LEVEL_OFFSET_PARAM, BuiltInParameter.FAMILY_TOP_LEVEL_OFFSET_PARAM),
        (BuiltInParameter.SCHEDULE_BASE_LEVEL_PARAM, BuiltInParameter.SCHEDULE_TOP_LEVEL_PARAM,
            BuiltInParameter.SCHEDULE_BASE_LEVEL_OFFSET_PARAM, BuiltInParameter.SCHEDULE_TOP_LEVEL_OFFSET_PARAM)
    ];

    public static BuildOutcome Build(UIDocument uiDoc, BuildingParameters p, BuildingLayout layout, DisplayOptions display)
    {
        var doc = uiDoc.Document;
        var warnings = new List<string>();
        var walls = new List<List<WallRecord>>();
        var count = 0;
        ElementId viewId = ElementId.InvalidElementId;

        IReadOnlyList<IReadOnlyList<Rgb>>? colors = null;
        try
        {
            colors = Coloring.Palette(layout, display);
        }
        catch (Exception ex)
        {
            warnings.Add("Кольори не застосовано: " + ex.Message);
        }

        InGroup(doc, "Генератор будівлі: побудова", () =>
        {
            InTransaction(doc, "Видалення попередньої будівлі", () => DeleteGenerated(doc, false));
            InTransaction(doc, "Побудова будівлі", () => count = Create(doc, p, layout, warnings, walls));
            InTransaction(doc, "Вид GEN 3D", () =>
            {
                viewId = EnsureView(doc);
                Coloring.SetLook((View)doc.GetElement(viewId), colors is not null);
            });
            if (colors is not null)
            {
                // Inside the group, so one undo step removes the building together with its colors.
                var record = new BuildRecord(doc.CreationGUID, layout, walls, viewId);
                InTransaction(doc, "Кольори GEN 3D", () => Coloring.Apply(doc, (View)doc.GetElement(viewId), record, colors));
            }

            try
            {
                var watch = BuildTrace.Start();
                InTransaction(doc, "План і фасади", () => Drawings.Ensure(doc, DrawingFrame.For(p, layout)));
                BuildTrace.Phase("drawings", watch);
            }
            catch (Exception ex)
            {
                // The transaction is rolled back, the building stays.
                warnings.Add("План і фасади не створено: " + ex.Message);
            }

            return 0;
        });

        Coloring.Remember(doc, layout, walls, viewId);

        // The active view can change only when no transaction is open, so this runs after the group is closed.
        try
        {
            ShowView(uiDoc, viewId);
        }
        catch (Exception ex)
        {
            warnings.Add("Будівлю побудовано, але вид GEN 3D не вдалося відкрити: " + ex.Message);
        }

        return new BuildOutcome(count, warnings, walls);
    }

    public static int Clear(UIDocument uiDoc)
    {
        var doc = uiDoc.Document;
        // Revit does not delete the open view, so the 3D view is shown first.
        if (Drawings.Contains(uiDoc.ActiveView) && Find3DView(doc) is { } view)
        {
            uiDoc.ActiveView = view;
        }

        var active = uiDoc.ActiveView?.Id;
        var count = InGroup(doc, "Генератор будівлі: очищення", () =>
        {
            var deleted = 0;
            InTransaction(doc, "Видалення будівлі", () =>
            {
                Drawings.Delete(doc, active);
                deleted = DeleteGenerated(doc, true);
            });
            return deleted;
        });
        Coloring.Forget();
        return count;
    }

    /// <summary>Recolors the last build in GEN 3D. A separate undo step. Does not switch or zoom the view.</summary>
    public static int Recolor(Document doc, DisplayOptions display)
    {
        var record = Coloring.Require(doc);
        var colors = Coloring.Palette(record.Layout, display);
        var count = 0;
        InTransaction(doc, "Кольори GEN 3D",
            () => count = Coloring.Apply(doc, (View)doc.GetElement(record.ViewId), record, colors));
        return count;
    }

    private static View3D? Find3DView(Document doc) =>
        new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<View3D>().FirstOrDefault(v => !v.IsTemplate && v.Name == ViewName);

    private static ElementId EnsureView(Document doc)
    {
        var views = new FilteredElementCollector(doc)
            .OfCategory(BuiltInCategory.OST_Views)
            .WhereElementIsNotElementType()
            .Cast<View>()
            .ToList();

        for (var n = 1;; n++)
        {
            var name = n == 1 ? ViewName : ViewName + " " + n;
            var existing = views.FirstOrDefault(v => v.Name == name);
            if (existing is View3D { IsTemplate: false, IsPerspective: false } own)
            {
                UpdateBackground(own);
                return existing.Id;
            }

            if (existing is not null)
            {
                continue;
            }

            var viewType = new FilteredElementCollector(doc)
                .OfClass(typeof(ViewFamilyType))
                .Cast<ViewFamilyType>()
                .FirstOrDefault(t => t.ViewFamily == ViewFamily.ThreeDimensional)
                ?? throw new BuildFailure("У проєкті немає типу 3D-виду.");
            var view = View3D.CreateIsometric(doc, viewType.Id);
            view.Name = name;
            StyleView(view);
            return view.Id;
        }
    }

    /// <summary>Demo look for a new view. Each setting is skipped if a view template controls it.</summary>
    private static void StyleView(View3D view)
    {
        Drawings.Quietly(() => view.DisplayStyle = DisplayStyle.ShadingWithEdges);
        Drawings.Quietly(() => view.DetailLevel = ViewDetailLevel.Medium);
        // Long level lines and template scope boxes would make the zoom too wide.
        Drawings.Hide(view, BuiltInCategory.OST_Levels);
        Drawings.Hide(view, BuiltInCategory.OST_VolumeOfInterest);
        Drawings.Hide(view, BuiltInCategory.OST_Grids);
        Drawings.Quietly(() => view.SetBackground(Background(UIThemeManager.CurrentCanvasTheme)));
        Drawings.Quietly(() =>
        {
            var model = view.GetViewDisplayModel();
            model.SmoothEdges = true;
            view.SetViewDisplayModel(model);
        });
        Drawings.Quietly(() =>
        {
            // Light from the viewer side: the default light leaves the front facade almost black.
            var sun = view.SunAndShadowSettings;
            sun.SunAndShadowType = SunAndShadowType.Lighting;
            sun.RelativeToView = true;
            sun.Azimuth = 195 * Math.PI / 180;
            sun.Altitude = 35 * Math.PI / 180;
        });
        Drawings.Quietly(() =>
        {
            // Shadows may be read-only in this view: then they are skipped silently.
            if (view.get_Parameter(BuiltInParameter.GRAPHIC_DISPLAY_OPTIONS_SHADOWS) is { IsReadOnly: false } shadows)
            {
                shadows.Set(1);
            }
        });
    }

    /// <summary>Revit draws edges white on a dark canvas and black on a light one: the background must keep them visible.</summary>
    private static ViewDisplayBackground Background(UITheme theme) => theme == UITheme.Dark
        ? ViewDisplayBackground.CreateGradient(new Color(30, 44, 66), new Color(84, 106, 130), new Color(52, 58, 64))
        : ViewDisplayBackground.CreateGradient(new Color(190, 218, 243), new Color(245, 248, 252), new Color(226, 226, 220));

    /// <summary>Follows a change of the canvas theme. A background set by the user is kept.</summary>
    private static void UpdateBackground(View3D view)
    {
        var theme = UIThemeManager.CurrentCanvasTheme;
        var other = Background(theme == UITheme.Dark ? UITheme.Light : UITheme.Dark);
        try
        {
            if (view.GetBackground() is { Type: ViewDisplayBackgroundType.Gradient } current
                && Same(current.SkyColor, other.SkyColor) && Same(current.GroundColor, other.GroundColor))
            {
                view.SetBackground(Background(theme));
            }
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            // Cosmetic only: a view template may forbid the change.
        }

        static bool Same(Color a, Color b) => a.IsValid && b.IsValid && a.Red == b.Red && a.Green == b.Green && a.Blue == b.Blue;
    }

    private static void ShowView(UIDocument uiDoc, ElementId viewId)
    {
        if (uiDoc.Document.GetElement(viewId) is not View view)
        {
            return;
        }

        if (uiDoc.ActiveView?.Id != viewId)
        {
            uiDoc.ActiveView = view;
        }

        uiDoc.RefreshActiveView();
        foreach (var uiView in uiDoc.GetOpenUIViews())
        {
            // Open drawings have got new borders too.
            if (uiView.ViewId == viewId || Drawings.Contains(uiDoc.Document.GetElement(uiView.ViewId) as View))
            {
                uiView.ZoomToFit();
            }
        }
    }

    private static int Create(Document doc, BuildingParameters p, BuildingLayout layout, List<string> warnings,
        List<List<WallRecord>> walls)
    {
        var watch = BuildTrace.Start();
        var wallType = FindWallType(doc);
        var floorType = FindFloorType(doc);
        var column = FindColumnSymbol(doc);
        var floors = layout.Floors;
        var count = 0;

        var levels = new List<Level>(floors.Count);
        for (var i = 0; i < floors.Count; i++)
        {
            var level = Level.Create(doc, Feet(floors[i].Elevation));
            level.Name = LevelPrefix + (i + 1);
            levels.Add(level);
        }

        count += levels.Count;
        BuildTrace.Phase("levels", watch);

        var materials = Materials.Ensure(doc, p.Tone);
        var facade = FacadeBuilder.Build(doc, p, layout, levels, wallType, materials, warnings);
        count += facade.Count;
        walls.AddRange(facade.Walls);
        watch.Restart();

        for (var i = 0; i < floors.Count; i++)
        {
            MarkElement(CreateFloorSlab(doc, layout, floorType, levels[i], i));
            count++;
        }

        BuildTrace.Phase("slabs", watch);

        // Roof slab sits on the last level, one floor height above it.
        var last = floors[^1];
        MarkElement(CreateSlab(doc, floorType, levels[^1], [OutlineLoop(last.Outline, levels[^1].Elevation)], Feet(last.Height)));
        count++;

        var topElevation = levels[^1].Elevation + Feet(last.Height);
        foreach (var axis in layout.Axes)
        {
            var line = Line.CreateBound(Point(axis.Start, 0), Point(axis.End, 0));
            var grid = Grid.Create(doc, line);
            grid.Name = axis.Name;
            try
            {
                grid.SetVerticalExtents(-Feet(1), topElevation + Feet(1));
            }
            catch (Exception)
            {
                // Extents only affect how far the grid shows in elevations.
            }

            count++;
        }

        BuildTrace.Phase("roof and grids", watch);

        if (column is null)
        {
            warnings.Add("Колони пропущено: у проєкті немає сімейства колон");
        }
        else
        {
            count += CreateColumns(doc, layout, column, levels, warnings);
        }

        BuildTrace.Phase("columns", watch);
        return count + DetailBuilder.Build(doc, p, layout, facade.Sizes, materials, warnings);
    }

    /// <summary>
    /// Slab of floor i must cover the floor below and the floor itself, because their outlines can differ.
    /// Same outline: used as is. Otherwise the union of both, and the outline of the floor below if that fails.
    /// </summary>
    private static Floor CreateFloorSlab(Document doc, BuildingLayout layout, FloorType type, Level level, int index)
    {
        var z = level.Elevation;
        var outline = layout.Floors[index].Outline;
        if (index == 0 || SameOutline(outline, layout.Floors[index - 1].Outline))
        {
            return CreateSlab(doc, type, level, [OutlineLoop(outline, z)], 0);
        }

        var below = layout.Floors[index - 1].Outline;
        try
        {
            var union = UnionLoops(below, outline, z);
            if (union.Count > 0)
            {
                return CreateSlab(doc, type, level, union, 0);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // Fall back to the outline of the floor below.
        }

        return CreateSlab(doc, type, level, [OutlineLoop(below, z)], 0);
    }

    private static List<CurveLoop> UnionLoops(IReadOnlyList<PlanPoint> below, IReadOnlyList<PlanPoint> outline, double z)
    {
        // Two thin solids ending at z, so the top face of the union lies in the plane z.
        var thickness = Feet(0.5);
        var lower = GeometryCreationUtilities.CreateExtrusionGeometry(
            [OutlineLoop(below, z - thickness)], XYZ.BasisZ, thickness);
        var upper = GeometryCreationUtilities.CreateExtrusionGeometry(
            [OutlineLoop(outline, z - thickness)], XYZ.BasisZ, thickness);
        var union = BooleanOperationsUtils.ExecuteBooleanOperation(lower, upper, BooleanOperationsType.Union);

        foreach (Face face in union.Faces)
        {
            if (face is PlanarFace { FaceNormal.Z: > 0.99 } top && Math.Abs(top.Origin.Z - z) < Feet(0.001))
            {
                return top.GetEdgesAsCurveLoops().ToList();
            }
        }

        return [];
    }

    private static bool SameOutline(IReadOnlyList<PlanPoint> a, IReadOnlyList<PlanPoint> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        for (var i = 0; i < a.Count; i++)
        {
            if (Math.Abs(a[i].X - b[i].X) > ParameterLimits.Tolerance || Math.Abs(a[i].Y - b[i].Y) > ParameterLimits.Tolerance)
            {
                return false;
            }
        }

        return true;
    }

    private static Floor CreateSlab(Document doc, FloorType type, Level level, IList<CurveLoop> loops, double offset)
    {
        var floor = Floor.Create(doc, loops, type.Id, level.Id);
        if (offset != 0)
        {
            var parameter = floor.get_Parameter(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM);
            if (parameter is not { IsReadOnly: false })
            {
                throw new BuildFailure("Не вдалося підняти покрівельну плиту: параметр зміщення недоступний.");
            }

            parameter.Set(offset);
        }

        return floor;
    }

    internal static CurveLoop OutlineLoop(IReadOnlyList<PlanPoint> outline, double z)
    {
        var loop = new CurveLoop();
        for (var i = 0; i < outline.Count; i++)
        {
            loop.Append(Line.CreateBound(Point(outline[i], z), Point(outline[(i + 1) % outline.Count], z)));
        }

        return loop;
    }

    private static int CreateColumns(Document doc, BuildingLayout layout, FamilySymbol symbol, List<Level> levels,
        List<string> warnings)
    {
        if (!symbol.IsActive)
        {
            symbol.Activate();
            doc.Regenerate();
        }

        var structural = symbol.Category?.BuiltInCategory == BuiltInCategory.OST_StructuralColumns;
        var structuralType = structural ? StructuralType.Column : StructuralType.NonStructural;
        var constrained = true;
        var count = 0;

        for (var i = 0; i < levels.Count; i++)
        {
            var level = levels[i];
            // The top storey has no level above it: the top is the same level plus one floor height.
            var topLevel = i + 1 < levels.Count ? levels[i + 1] : level;
            var topOffset = i + 1 < levels.Count ? 0 : Feet(layout.Floors[i].Height - ColumnTopGap);
            foreach (var position in layout.Floors[i].Columns)
            {
                var column = doc.Create.NewFamilyInstance(Point(position, level.Elevation), symbol, level, structuralType);
                MarkElement(column);
                constrained &= SetColumnHeight(column, level.Id, topLevel.Id, topOffset);
                count++;
            }
        }

        if (!constrained)
        {
            warnings.Add("Висоту колон не вдалося задати через рівні: колони мають висоту за замовчуванням");
        }

        return count;
    }

    private static bool SetColumnHeight(FamilyInstance column, ElementId baseLevel, ElementId topLevel, double topOffset)
    {
        foreach (var set in ColumnParameterSets)
        {
            var top = column.get_Parameter(set.TopLevel);
            var topShift = column.get_Parameter(set.TopOffset);
            if (top is null || top.IsReadOnly || topShift is null || topShift.IsReadOnly)
            {
                continue;
            }

            var baseParameter = column.get_Parameter(set.BaseLevel);
            if (baseParameter is { IsReadOnly: false })
            {
                baseParameter.Set(baseLevel);
            }

            var baseShift = column.get_Parameter(set.BaseOffset);
            if (baseShift is { IsReadOnly: false })
            {
                baseShift.Set(0.0);
            }

            top.Set(topLevel);
            topShift.Set(topOffset);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Deletes everything generated earlier and returns how many elements it found.
    /// Own types and materials are kept for rebuilds and removed only by Clear.
    /// </summary>
    private static int DeleteGenerated(Document doc, bool deleteTypes)
    {
        var commentsId = new ElementId(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
        var marked = new FilteredElementCollector(doc)
            .WhereElementIsNotElementType()
            .WherePasses(new ElementParameterFilter(ParameterFilterRuleFactory.CreateEqualsRule(commentsId, Mark)))
            .ToElementIds()
            .ToList();
        var levels = new FilteredElementCollector(doc)
            .OfClass(typeof(Level))
            .Cast<Level>()
            .Where(IsOwnLevel)
            .Select(e => e.Id)
            .ToList();

        var grids = new FilteredElementCollector(doc)
            .OfClass(typeof(Grid))
            .Where(e => e.Name.StartsWith(GridPrefix, StringComparison.Ordinal))
            .Select(e => e.Id)
            .ToList();

        // Deleting a level can remove dependent elements, so each step skips ids that are already gone.
        DeleteExisting(doc, marked);
        DeleteExisting(doc, levels);
        DeleteExisting(doc, grids);
        if (deleteTypes)
        {
            DeleteTypes(doc);
        }

        return marked.Count + levels.Count + grids.Count;
    }

    private static void DeleteTypes(Document doc)
    {
        var types = new FilteredElementCollector(doc)
            .OfClass(typeof(WallType))
            .Where(t => FacadeBuilder.OwnTypeNames.Contains(t.Name))
            .Select(t => t.Id)
            .ToList();

        // Deleting a type deletes its instances, so nothing is removed while walls of the user need it.
        var used = new FilteredElementCollector(doc).OfClass(typeof(Wall)).Any(w => types.Contains(w.GetTypeId()));
        if (used)
        {
            return;
        }

        types.AddRange(new FilteredElementCollector(doc)
            .OfClass(typeof(PanelType))
            .Where(t => t.Name == FacadeBuilder.GlassTypeName)
            .Select(t => t.Id));
        types.AddRange(FacadeBuilder.UnusedOwnSymbols(doc));
        DeleteExisting(doc, types);

        // A window or door that the user placed with an own type still needs its materials.
        if (!FacadeBuilder.HasOwnSymbols(doc))
        {
            Materials.Delete(doc);
        }
    }

    private static void DeleteExisting(Document doc, List<ElementId> ids)
    {
        var alive = ids.Where(id => doc.GetElement(id) is not null).ToList();
        if (alive.Count > 0)
        {
            doc.Delete(alive);
        }
    }

    private static WallType FindWallType(Document doc)
    {
        var types = new FilteredElementCollector(doc)
            .OfClass(typeof(WallType))
            .Cast<WallType>()
            .Where(t => t.Kind == WallKind.Basic)
            .ToList();
        return types.FirstOrDefault(t => t.Name.Contains("Generic", StringComparison.OrdinalIgnoreCase))
               ?? types.FirstOrDefault()
               ?? throw new BuildFailure("У проєкті немає типу стіни. Додай базовий тип стіни і спробуй ще раз.");
    }

    private static FloorType FindFloorType(Document doc) =>
        new FilteredElementCollector(doc)
            .OfClass(typeof(FloorType))
            .Cast<FloorType>()
            .FirstOrDefault(t => !t.IsFoundationSlab)
        ?? throw new BuildFailure("У проєкті немає типу перекриття. Додай тип перекриття і спробуй ще раз.");

    /// <summary>First activated structural column symbol, then any structural one, then architectural columns.</summary>
    private static FamilySymbol? FindColumnSymbol(Document doc)
    {
        foreach (var category in new[] { BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Columns })
        {
            var symbols = new FilteredElementCollector(doc)
                .OfCategory(category)
                .OfClass(typeof(FamilySymbol))
                .Cast<FamilySymbol>()
                .ToList();
            var symbol = symbols.FirstOrDefault(s => s.IsActive) ?? symbols.FirstOrDefault();
            if (symbol is not null)
            {
                return symbol;
            }
        }

        return null;
    }

    internal static bool IsOwnLevel(Level level) => level.Name.StartsWith(LevelPrefix, StringComparison.Ordinal);

    internal static void MarkElement(Element element)
    {
        var comments = element.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
        if (comments is not { IsReadOnly: false })
        {
            throw new BuildFailure("Не вдалося позначити елемент: параметр Comments недоступний.");
        }

        comments.Set(Mark);
    }

    internal static double Feet(double meters) => UnitUtils.ConvertToInternalUnits(meters, UnitTypeId.Meters);

    internal static XYZ Point(PlanPoint p, double z) => new(Feet(p.X), Feet(p.Y), z);

    private static T InGroup<T>(Document doc, string name, Func<T> work)
    {
        using var group = new TransactionGroup(doc, name);
        group.Start();
        try
        {
            var result = work();
            if (group.Assimilate() != TransactionStatus.Committed)
            {
                throw new BuildFailure("Revit не зміг зафіксувати зміни. Модель не змінено.");
            }

            return result;
        }
        catch (Exception)
        {
            if (group.GetStatus() == TransactionStatus.Started)
            {
                try
                {
                    group.RollBack();
                }
                catch (Exception)
                {
                    // Keep the original error.
                }
            }

            throw;
        }
    }

    private static void InTransaction(Document doc, string name, Action action)
    {
        var cleaner = new FailureCleaner();
        using var transaction = new Transaction(doc, name);
        var options = transaction.GetFailureHandlingOptions();
        options.SetFailuresPreprocessor(cleaner);
        options.SetClearAfterRollback(true);
        options.SetForcedModalHandling(false);
        transaction.SetFailureHandlingOptions(options);
        transaction.Start();
        try
        {
            action();
        }
        catch (Exception)
        {
            if (transaction.GetStatus() == TransactionStatus.Started)
            {
                transaction.RollBack();
            }

            throw;
        }

        if (transaction.Commit() != TransactionStatus.Committed)
        {
            throw new BuildFailure(cleaner.ErrorText is null
                ? "Revit відхилив зміни. Модель не змінено."
                : "Revit відхилив побудову: " + cleaner.ErrorText + ". Модель не змінено.");
        }
    }
}
