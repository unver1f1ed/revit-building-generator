using Autodesk.Revit.DB;
using BuildingGen.Core;

namespace BuildingGen.Addin;

/// <summary>
/// Own plan of the first floor and four facades. They are created once, every build only fits their borders to the building,
/// so changes made by the user are kept. The views of the template have fixed borders and cut larger buildings.
/// </summary>
internal static class Drawings
{
    private const string PlanName = "GEN План першого поверху";
    private const int Scale = 100;

    /// <summary>The plan is cut here: through the windows and doors of the first floor, meters.</summary>
    private const double CutHeight = 1.2;

    private sealed record Facade(string Name, double ToViewerX, double ToViewerY);

    private static readonly Facade[] Facades =
    [
        new("GEN Фасад південний", 0, -1),
        new("GEN Фасад північний", 0, 1),
        new("GEN Фасад західний", -1, 0),
        new("GEN Фасад східний", 1, 0),
    ];

    public static void Ensure(Document doc, DrawingFrame frame)
    {
        var views = Views(doc);
        var plan = views.OfType<ViewPlan>().FirstOrDefault(v => IsOwn(v, PlanName)) ?? CreatePlan(doc, views);
        FitCrop(plan, frame);

        foreach (var facade in Facades)
        {
            var view = views.OfType<ViewSection>().FirstOrDefault(v => IsOwn(v, facade.Name))
                       ?? CreateFacade(doc, plan, facade, views);
            FitCrop(view, frame);
        }
    }

    public static bool Contains(View? view) => view is ViewPlan or ViewSection
        && (IsOwn(view, PlanName) || Facades.Any(f => IsOwn(view, f.Name)));

    /// <summary>Deletes the own views. The open one and the views placed on a sheet stay.</summary>
    public static void Delete(Document doc, ElementId? activeView)
    {
        var placed = new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>().Select(v => v.ViewId).ToHashSet();
        var ids = Views(doc).Where(Contains).Select(v => v.Id).Where(id => id != activeView && !placed.Contains(id)).ToHashSet();
        if (ids.Count == 0)
        {
            return;
        }

        var marks = new FilteredElementCollector(doc)
            .OfClass(typeof(ElevationMarker))
            .Cast<ElevationMarker>()
            .Where(m => Enumerable.Range(0, m.MaximumViewCount).Any(i => ids.Contains(m.GetViewId(i))))
            .Select(m => m.Id)
            .ToList();
        doc.Delete(ids);
        foreach (var id in marks)
        {
            if (doc.GetElement(id) is ElevationMarker { CurrentViewCount: 0 })
            {
                doc.Delete(id);
            }
        }
    }

    private static List<View> Views(Document doc) =>
        new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(v => !v.IsTemplate).ToList();

    /// <summary>The name itself or the name with a number, which is used when the name was taken.</summary>
    private static bool IsOwn(View view, string name) =>
        view.Name == name
        || (view.Name.StartsWith(name + " ", StringComparison.Ordinal) && int.TryParse(view.Name.AsSpan(name.Length + 1), out _));

    private static string FreeName(List<View> views, string name)
    {
        var result = name;
        for (var n = 2; views.Any(v => v.Name == result); n++)
        {
            result = name + " " + n;
        }

        return result;
    }

    private static ViewPlan CreatePlan(Document doc, List<View> views)
    {
        // The own levels are created again by every build and would take the view with them.
        var level = new FilteredElementCollector(doc)
            .OfClass(typeof(Level))
            .Cast<Level>()
            .Where(l => !RevitBuilder.IsOwnLevel(l))
            .MinBy(l => Math.Abs(l.Elevation))
            ?? throw new BuildFailure("у проєкті немає власного рівня");
        var view = ViewPlan.Create(doc, FindType(doc, ViewFamily.FloorPlan, "Architect"), level.Id);
        view.Name = FreeName(views, PlanName);
        Style(view, DisplayStyle.HLR);
        Quietly(() =>
        {
            var range = view.GetViewRange();
            SetHeight(PlanViewPlane.TopClipPlane, CutHeight + 1);
            SetHeight(PlanViewPlane.CutPlane, CutHeight);
            // Below the ground, so the site is visible too.
            SetHeight(PlanViewPlane.BottomClipPlane, -1);
            SetHeight(PlanViewPlane.ViewDepthPlane, -1);
            view.SetViewRange(range);

            void SetHeight(PlanViewPlane plane, double meters)
            {
                range.SetLevelId(plane, level.Id);
                range.SetOffset(plane, RevitBuilder.Feet(meters) - level.Elevation);
            }
        });
        return view;
    }

    private static ViewSection CreateFacade(Document doc, ViewPlan plan, Facade facade, List<View> views)
    {
        const double middle = ParameterLimits.MaxSize / 2, distance = middle + DrawingFrame.MarkDistance;
        var place = new XYZ(
            RevitBuilder.Feet(middle + facade.ToViewerX * distance), RevitBuilder.Feet(middle + facade.ToViewerY * distance), 0);
        var mark = ElevationMarker.CreateElevationMarker(doc, FindType(doc, ViewFamily.Elevation, "Building"), place, Scale);

        var view = mark.CreateElevation(doc, plan.Id, Enumerable.Range(0, mark.MaximumViewCount).First(mark.IsAvailableIndex));
        doc.Regenerate();

        // The first direction depends on the mark type and on the walls nearby, so the mark is turned to the wanted one.
        var direction = view.ViewDirection;
        var angle = Math.Atan2(facade.ToViewerY, facade.ToViewerX) - Math.Atan2(direction.Y, direction.X);
        if (Math.Abs(Math.Sin(angle / 2)) > 1e-6)
        {
            ElementTransformUtils.RotateElement(doc, mark.Id, Line.CreateUnbound(place, XYZ.BasisZ), angle);
            doc.Regenerate();
        }

        direction = view.ViewDirection;
        if (direction.X * facade.ToViewerX + direction.Y * facade.ToViewerY < 0.999)
        {
            throw new BuildFailure("не вдалося повернути фасад у потрібний бік");
        }

        view.Name = FreeName(views, facade.Name);
        Style(view, DisplayStyle.ShadingWithEdges);
        Quietly(() => view.get_Parameter(BuiltInParameter.VIEWER_BOUND_FAR_CLIPPING)?.Set(0));
        Quietly(() =>
        {
            var levels = new FilteredElementCollector(doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .Where(l => !RevitBuilder.IsOwnLevel(l) && l.CanBeHidden(view))
                .Select(l => l.Id)
                .ToList();
            if (levels.Count > 0)
            {
                view.HideElements(levels);
            }
        });
        return view;
    }

    private static void Style(View view, DisplayStyle style)
    {
        // A default template or a scope box would keep control over the borders and the look.
        Quietly(() => view.ViewTemplateId = ElementId.InvalidElementId);
        Quietly(() => view.get_Parameter(BuiltInParameter.VIEWER_VOLUME_OF_INTEREST_CROP)?.Set(ElementId.InvalidElementId));
        Quietly(() => view.Scale = Scale);
        Quietly(() => view.Discipline = ViewDiscipline.Architectural);
        Quietly(() => view.DetailLevel = ViewDetailLevel.Medium);
        Quietly(() => view.DisplayStyle = style);
        foreach (var category in new[]
                 {
                     BuiltInCategory.OST_VolumeOfInterest, BuiltInCategory.OST_CLines, BuiltInCategory.OST_Elev, BuiltInCategory.OST_Sections
                 })
        {
            Hide(view, category);
        }
    }

    private static void FitCrop(View view, DrawingFrame frame)
    {
        var box = view.CropBox;
        var toView = box.Transform.Inverse;
        var corners =
            (from x in new[] { frame.Left, frame.Right }
             from y in new[] { frame.South, frame.North }
             from z in new[] { frame.Bottom, frame.Top }
             select toView.OfPoint(new XYZ(RevitBuilder.Feet(x), RevitBuilder.Feet(y), RevitBuilder.Feet(z)))).ToList();
        box.Min = new XYZ(corners.Min(c => c.X), corners.Min(c => c.Y), box.Min.Z);
        box.Max = new XYZ(corners.Max(c => c.X), corners.Max(c => c.Y), box.Max.Z);
        view.CropBox = box;
        view.CropBoxActive = true;
        view.CropBoxVisible = false;
    }

    /// <summary>The wanted type by a part of its name, otherwise the first one of the family.</summary>
    private static ElementId FindType(Document doc, ViewFamily family, string preferred)
    {
        var types = new FilteredElementCollector(doc)
            .OfClass(typeof(ViewFamilyType))
            .Cast<ViewFamilyType>()
            .Where(t => t.ViewFamily == family)
            .ToList();
        return (types.FirstOrDefault(t => t.Name.Contains(preferred, StringComparison.OrdinalIgnoreCase)) ?? types.FirstOrDefault())?.Id
               ?? throw new BuildFailure("у проєкті немає типу плану або фасаду");
    }

    internal static void Hide(View view, BuiltInCategory category) => Quietly(() =>
    {
        var id = new ElementId(category);
        if (view.CanCategoryBeHidden(id))
        {
            view.SetCategoryHidden(id, true);
        }
    });

    /// <summary>For the look of a view only: a view template may forbid the change.</summary>
    internal static void Quietly(Action action)
    {
        try
        {
            action();
        }
        catch (Exception)
        {
            // The view stays usable without this setting.
        }
    }
}
