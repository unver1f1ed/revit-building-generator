using BuildingGen.Core;

namespace BuildingGen.Core.Tests;

internal static class TestHelpers
{
    public static BuildingParameters Rect(double w = 30, double l = 18, double stepX = 6, double stepY = 6, int floors = 5, double height = 3) =>
        new() { Shape = FootprintShape.Rectangle, Width = w, Length = l, GridStepX = stepX, GridStepY = stepY, Floors = floors, FloorHeight = height };

    public static BuildingParameters LShape(double w = 30, double l = 18, double wing = 6, double step = 6) =>
        new() { Shape = FootprintShape.L, Width = w, Length = l, WingWidth = wing, GridStepX = step, GridStepY = step };

    public static BuildingParameters UShape(double w = 30, double l = 18, double wing = 6, double step = 6) =>
        new() { Shape = FootprintShape.U, Width = w, Length = l, WingWidth = wing, GridStepX = step, GridStepY = step };

    /// <summary>Signed polygon area, positive for counter-clockwise order.</summary>
    public static double SignedArea(IReadOnlyList<PlanPoint> pts)
    {
        double sum = 0;
        for (var i = 0; i < pts.Count; i++)
        {
            var a = pts[i];
            var b = pts[(i + 1) % pts.Count];
            sum += a.X * b.Y - b.X * a.Y;
        }
        return sum / 2;
    }

    public static double Perimeter(IReadOnlyList<PlanPoint> pts)
    {
        double sum = 0;
        for (var i = 0; i < pts.Count; i++)
        {
            var a = pts[i];
            var b = pts[(i + 1) % pts.Count];
            sum += Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
        }
        return sum;
    }
}
