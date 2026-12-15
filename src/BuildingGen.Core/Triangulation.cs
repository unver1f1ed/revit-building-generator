namespace BuildingGen.Core;

public static class Triangulation
{
    /// <summary>Cuts a simple counter-clockwise polygon into counter-clockwise triangles. Three vertex indices per triangle.</summary>
    public static IReadOnlyList<int> Triangulate(IReadOnlyList<PlanPoint> polygon)
    {
        ArgumentNullException.ThrowIfNull(polygon);
        var left = Enumerable.Range(0, polygon.Count).ToList();
        var result = new List<int>();
        while (left.Count > 3)
        {
            var ear = Enumerable.Range(0, left.Count).FirstOrDefault(i => IsEar(polygon, left, i), -1);
            if (ear < 0)
                return result;
            result.AddRange([left[(ear + left.Count - 1) % left.Count], left[ear], left[(ear + 1) % left.Count]]);
            left.RemoveAt(ear);
        }
        if (left.Count == 3)
            result.AddRange(left);
        return result;
    }

    private static bool IsEar(IReadOnlyList<PlanPoint> polygon, List<int> left, int i)
    {
        int ia = left[(i + left.Count - 1) % left.Count], ib = left[i], ic = left[(i + 1) % left.Count];
        PlanPoint a = polygon[ia], b = polygon[ib], c = polygon[ic];
        if (Cross(a, b, c) <= 1e-9)
            return false;
        return left.All(k => k == ia || k == ib || k == ic
                             || Cross(a, b, polygon[k]) < 0 || Cross(b, c, polygon[k]) < 0 || Cross(c, a, polygon[k]) < 0);
    }

    private static double Cross(PlanPoint a, PlanPoint b, PlanPoint c) =>
        (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
}
