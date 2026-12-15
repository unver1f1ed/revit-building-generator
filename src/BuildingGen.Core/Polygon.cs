namespace BuildingGen.Core;

internal static class Polygon
{
    /// <summary>True when the point is inside the polygon or within <paramref name="tolerance"/> of its edge.</summary>
    public static bool ContainsOrTouches(IReadOnlyList<PlanPoint> polygon, PlanPoint p, double tolerance)
    {
        var inside = false;
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
        {
            var a = polygon[j];
            var b = polygon[i];
            if (DistanceToSegment(p, a, b) <= tolerance)
                return true;

            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X)
                inside = !inside;
        }
        return inside;
    }

    public static double DistanceToEdge(IReadOnlyList<PlanPoint> polygon, PlanPoint p)
    {
        var best = double.MaxValue;
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            best = Math.Min(best, DistanceToSegment(p, polygon[j], polygon[i]));
        return best;
    }

    private static double DistanceToSegment(PlanPoint p, PlanPoint a, PlanPoint b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        var lengthSquared = dx * dx + dy * dy;
        var t = lengthSquared == 0 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lengthSquared, 0, 1);
        double cx = a.X + t * dx, cy = a.Y + t * dy;
        return Math.Sqrt((p.X - cx) * (p.X - cx) + (p.Y - cy) * (p.Y - cy));
    }
}
