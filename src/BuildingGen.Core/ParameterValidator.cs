using System.Globalization;

namespace BuildingGen.Core;

public static class ParameterValidator
{
    private const double Tol = ParameterLimits.Tolerance;

    /// <summary>Returns error messages in Ukrainian. An empty list means the parameters are valid.</summary>
    public static IReadOnlyList<string> Validate(BuildingParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var errors = new List<string>();
        var p = parameters;

        if (p.Floors < ParameterLimits.MinFloors || p.Floors > ParameterLimits.MaxFloors)
            errors.Add($"Кількість поверхів: від {ParameterLimits.MinFloors} до {ParameterLimits.MaxFloors}.");

        CheckRange(errors, "Висота поверху", p.FloorHeight, ParameterLimits.MinFloorHeight, ParameterLimits.MaxFloorHeight);
        CheckRange(errors, "Ширина", p.Width, ParameterLimits.MinSize, ParameterLimits.MaxSize);
        CheckRange(errors, "Довжина", p.Length, ParameterLimits.MinSize, ParameterLimits.MaxSize);
        CheckRange(errors, "Крок колон по X", p.GridStepX, ParameterLimits.MinGridStep, ParameterLimits.MaxGridStep);
        CheckRange(errors, "Крок колон по Y", p.GridStepY, ParameterLimits.MinGridStep, ParameterLimits.MaxGridStep);

        if (IsFinite(p.GridStepX) && IsFinite(p.Width) && p.GridStepX > p.Width + Tol)
            errors.Add($"Крок колон по X ({Fmt(p.GridStepX)} м) більший за ширину будівлі ({Fmt(p.Width)} м).");
        if (IsFinite(p.GridStepY) && IsFinite(p.Length) && p.GridStepY > p.Length + Tol)
            errors.Add($"Крок колон по Y ({Fmt(p.GridStepY)} м) більший за довжину будівлі ({Fmt(p.Length)} м).");

        if (!Enum.IsDefined(p.Shape))
        {
            errors.Add("Форма контуру: невідоме значення.");
            return errors;
        }
        if (Footprint.HasWings(p.Shape))
            CheckWing(errors, p);

        CheckRange(errors, "Звуження", p.TaperPercent, 0, ParameterLimits.MaxTaperPercent, " %");
        if (p.Ledges < 0 || p.Ledges > ParameterLimits.MaxLedges)
            errors.Add($"Уступи: від 0 до {ParameterLimits.MaxLedges}.");
        CheckRange(errors, "Поворот поверху", p.TwistPerFloor, 0, ParameterLimits.MaxTwistPerFloor, " °");
        if (p.Facade is FacadeStyle.Windows or FacadeStyle.Mixed)
            CheckRange(errors, "Крок вікон", p.WindowStep, ParameterLimits.MinWindowStep, ParameterLimits.MaxWindowStep);
        if (!Enum.IsDefined(p.Facade))
            errors.Add("Стиль фасаду: невідоме значення.");
        if (!Enum.IsDefined(p.Use))
            errors.Add("Призначення: невідоме значення.");

        CheckTopWidth(errors, p);

        return errors;
    }

    private static void CheckWing(List<string> errors, BuildingParameters p)
    {
        if (!IsFinite(p.WingWidth))
        {
            errors.Add("Ширина крила: введіть число.");
            return;
        }

        var (min, max) = Footprint.WingRange(p.Shape, p.Width, p.Length);
        if (p.WingWidth < min - Tol)
        {
            errors.Add($"Ширина крила: не менше {Fmt(min)} м.");
            return;
        }

        if (!IsFinite(p.Width) || !IsFinite(p.Length))
            return;

        var clearance = ParameterLimits.MinWingClearance;
        if (p.WingWidth <= max + Tol)
            return;

        if (max < min - Tol)
            errors.Add($"{Footprint.Title(p.Shape)} форма не вміщається в ці розміри. Збільш ширину або довжину.");
        else if (p.Shape == FootprintShape.L)
            errors.Add($"Ширина крила для L-подібної форми: не більше {Fmt(max)} м " +
                       $"(на {Fmt(clearance)} м менша за ширину і довжину).");
        else if (p.Shape == FootprintShape.U)
            errors.Add($"Ширина крила для U-подібної форми: не більше {Fmt(max)} м " +
                       $"(між крилами лишається щонайменше {Fmt(clearance)} м).");
        else
            errors.Add($"Ширина крила для форми \"{Footprint.Title(p.Shape)}\": не більше {Fmt(max)} м за цих розмірів.");
    }

    private static void CheckRange(List<string> errors, string name, double value, double min, double max,
        string unit = " м")
    {
        if (!IsFinite(value))
            errors.Add($"{name}: введіть число.");
        else if (value < min - Tol || value > max + Tol)
            errors.Add($"{name}: від {Fmt(min)} до {Fmt(max)}{unit}.");
    }

    /// <summary>The narrowest part of the top floor must not become a sliver.</summary>
    private static void CheckTopWidth(List<string> errors, BuildingParameters p)
    {
        if (!IsFinite(p.TaperPercent) || p.TaperPercent < 0 || p.TaperPercent > ParameterLimits.MaxTaperPercent
            || !IsFinite(p.Width) || !IsFinite(p.Length) || p.Floors < 1)
            return;

        double narrow;
        if (!Footprint.HasWings(p.Shape))
            narrow = Math.Min(p.Width, p.Length);
        else if (IsFinite(p.WingWidth))
            narrow = p.WingWidth;
        else
            return;

        var top = narrow * LayoutCalculator.FloorScale(p with { Ledges = Math.Clamp(p.Ledges, 0, ParameterLimits.MaxLedges) }, p.Floors - 1);
        if (top < ParameterLimits.MinTopWidth - Tol)
            errors.Add($"Верхній поверх надто вузький ({Fmt(top)} м), потрібно щонайменше {Fmt(ParameterLimits.MinTopWidth)} м. " +
                       "Зменш звуження або збільш розміри.");
    }

    private static bool IsFinite(double value) => double.IsFinite(value);

    /// <summary>Formats a number with a decimal comma.</summary>
    internal static string Fmt(double value) =>
        Math.Round(value, 2).ToString("0.##", CultureInfo.InvariantCulture).Replace('.', ',');
}
