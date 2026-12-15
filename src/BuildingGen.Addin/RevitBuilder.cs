using Autodesk.Revit.DB;
using BuildingGen.Core;

namespace BuildingGen.Addin;

/// <summary>A problem the user can understand. The message is shown in the window as is.</summary>
internal sealed class BuildFailure(string message) : Exception(message);

internal sealed record BuildOutcome(int ElementCount, IReadOnlyList<string> Warnings);

/// <summary>All Revit API calls that create or delete the generated building.</summary>
internal static class RevitBuilder
{
    internal const string Mark = "AECGEN";
    private const string LevelPrefix = "GEN Поверх ";

    public static BuildOutcome Build(Autodesk.Revit.UI.UIDocument uiDoc, BuildingParameters p, BuildingLayout layout)
    {
        var doc = uiDoc.Document;
        return InGroup(doc, "Генератор будівлі: побудова", () =>
        {
            InTransaction(doc, "Видалення попередньої будівлі", () => DeleteGenerated(doc));
            var count = 0;
            var warnings = new List<string>();
            InTransaction(doc, "Побудова будівлі", () => count = Create(doc, p, layout, warnings));
            return new BuildOutcome(count, warnings);
        });
    }

    public static int Clear(Document doc) =>
        InGroup(doc, "Генератор будівлі: очищення", () =>
        {
            var count = 0;
            InTransaction(doc, "Видалення будівлі", () => count = DeleteGenerated(doc));
            return count;
        });

    private static int Create(Document doc, BuildingParameters p, BuildingLayout layout, List<string> warnings)
    {
        var wallType = FindWallType(doc);
        var height = Feet(p.FloorHeight);
        var count = 0;

        var levels = new List<Level>(layout.LevelElevations.Count);
        for (var i = 0; i < layout.LevelElevations.Count; i++)
        {
            var level = Level.Create(doc, Feet(layout.LevelElevations[i]));
            level.Name = LevelPrefix + (i + 1);
            levels.Add(level);
        }

        count += levels.Count;

        foreach (var level in levels)
        {
            for (var i = 0; i < layout.Outline.Count; i++)
            {
                var a = layout.Outline[i];
                var b = layout.Outline[(i + 1) % layout.Outline.Count];
                var line = Line.CreateBound(Point(a, level.Elevation), Point(b, level.Elevation));
                var wall = Wall.Create(doc, line, wallType.Id, level.Id, height, 0, false, false);
                MarkElement(wall);
                count++;
            }
        }

        return count;
    }

    /// <summary>Deletes everything generated earlier and returns how many elements it found.</summary>
    private static int DeleteGenerated(Document doc)
    {
        var commentsId = new ElementId(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
        var marked = new FilteredElementCollector(doc)
            .WhereElementIsNotElementType()
            .WherePasses(new ElementParameterFilter(ParameterFilterRuleFactory.CreateEqualsRule(commentsId, Mark)))
            .ToElementIds()
            .ToList();
        var levels = new FilteredElementCollector(doc)
            .OfClass(typeof(Level))
            .Where(e => e.Name.StartsWith(LevelPrefix, StringComparison.Ordinal))
            .Select(e => e.Id)
            .ToList();

        // Deleting a level can remove dependent elements, so each step skips ids that are already gone.
        DeleteExisting(doc, marked);
        DeleteExisting(doc, levels);
        return marked.Count + levels.Count;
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

    private static void MarkElement(Element element) =>
        element.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.Set(Mark);

    private static double Feet(double meters) => UnitUtils.ConvertToInternalUnits(meters, UnitTypeId.Meters);

    private static XYZ Point(PlanPoint p, double z) => new(Feet(p.X), Feet(p.Y), z);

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
        using var transaction = new Transaction(doc, name);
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
            throw new BuildFailure("Revit відхилив зміни. Модель не змінено.");
        }
    }
}
