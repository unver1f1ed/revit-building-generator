using static BuildingGen.Core.Tests.TestHelpers;

namespace BuildingGen.Core.Tests;

public class MetricsTests
{
    private const double Kyiv = 50.45;
    private static readonly DateOnly December = new(2026, 12, 22);

    [Fact]
    public void Glass_box_has_exact_figures()
    {
        var layout = LayoutCalculator.Calculate(Rect(30, 18, floors: 4) with { Facade = FacadeStyle.Glass });
        var m = BuildingMetrics.Calculate(layout);

        Assert.Equal(30 * 18 * 4, m.TotalArea, 6);
        Assert.Equal(12, m.Height, 6);
        Assert.Equal(30 * 18 * 12, m.Volume, 6);
        Assert.Equal(96 * 12, m.FacadeArea, 6);
        Assert.Equal(96 * 12 - 3 * 3, m.GlazedArea, 6); // all but the solid bay with the door
        Assert.Equal(0, m.Windows);
    }

    [Fact]
    public void Solid_walls_have_no_glass_and_windows_count_by_nominal_size()
    {
        var solid = BuildingMetrics.Calculate(LayoutCalculator.Calculate(Rect() with { Facade = FacadeStyle.Solid }));
        Assert.Equal(0, solid.GlazedShare);

        var windows = BuildingMetrics.Calculate(LayoutCalculator.Calculate(Rect()));
        Assert.True(windows.Windows > 0);
        Assert.Equal(windows.Windows * 1.8, windows.GlazedArea, 6);
        Assert.InRange(windows.GlazedShare, 0.05, 0.5);
    }

    [Fact]
    public void Use_areas_add_up_to_the_total()
    {
        var m = BuildingMetrics.Calculate(LayoutCalculator.Calculate(
            Rect(floors: 12) with { Use = BuildingUse.Mixed, TaperPercent = 40, TwistPerFloor = 3 }));
        Assert.Equal(3, m.Uses.Count);
        Assert.Equal(m.TotalArea, m.Uses.Sum(u => u.Area), 6);
    }

    [Fact]
    public void Csv_has_a_header_a_row_per_floor_and_a_total()
    {
        var layout = LayoutCalculator.Calculate(Rect(floors: 3));
        var rows = BuildingMetrics.ToCsv(layout).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(5, rows.Length);
        Assert.All(rows, r => Assert.Equal(7, r.Split(';').Length));
        Assert.StartsWith("Разом;;;1620,0;", rows[^1]);

        var withSun = BuildingMetrics.ToCsv(layout, SunCalculator.Calculate(layout, Kyiv, December));
        Assert.All(withSun.Split("\r\n", StringSplitOptions.RemoveEmptyEntries), r => Assert.Equal(8, r.Split(';').Length));
    }

    [Theory]
    [InlineData(FootprintShape.Rectangle)]
    [InlineData(FootprintShape.L)]
    [InlineData(FootprintShape.U)]
    public void Triangles_cover_the_outline_also_after_a_turn(FootprintShape shape)
    {
        var layout = LayoutCalculator.Calculate(UShape(40, 30, 8) with { Shape = shape, TwistPerFloor = 5, TaperPercent = 20 });
        foreach (var floor in layout.Floors)
        {
            var o = floor.Outline;
            var t = Triangulation.Triangulate(o);
            Assert.Equal((o.Count - 2) * 3, t.Count);
            var areas = Enumerable.Range(0, t.Count / 3)
                .Select(i => SignedArea([o[t[3 * i]], o[t[3 * i + 1]], o[t[3 * i + 2]]])).ToList();
            Assert.All(areas, a => Assert.True(a > 0));
            Assert.Equal(floor.Area, areas.Sum(), 6);
        }
    }

    [Fact]
    public void Sun_is_exactly_south_at_noon_and_below_the_horizon_at_midnight()
    {
        var noon = SunCalculator.Direction(Kyiv, December, 12);
        Assert.Equal(0, noon.East, 9);
        Assert.True(noon.North < 0);
        Assert.InRange(Math.Asin(noon.Up) * 180 / Math.PI, 15.5, 16.7);
        Assert.True(SunCalculator.Direction(Kyiv, December, 9).East > 0);
        Assert.True(SunCalculator.Direction(Kyiv, December, 0).Up < 0);
    }

    [Fact]
    public void Neighbor_in_the_south_shades_low_floors_first()
    {
        var layout = LayoutCalculator.Calculate(Rect(floors: 10) with { Facade = FacadeStyle.Solid });
        var open = SunCalculator.Calculate(layout, Kyiv, December);
        var shaded = SunCalculator.Calculate(layout, Kyiv, December, new Neighbor(20, 20));

        Assert.True(shaded.Hours[0][0] < open.Hours[0][0] - 2);
        Assert.Equal(open.Hours[9][0], shaded.Hours[9][0], 9); // above the neighbor
        for (var f = 1; f < 10; f++)
            Assert.True(shaded.Hours[f][0] >= shaded.Hours[f - 1][0] - 1e-9);
        Assert.Equal(open.Hours[0][2], shaded.Hours[0][2], 9); // north wall
    }

    [Fact]
    public void Farther_neighbor_never_takes_more_sun()
    {
        var layout = LayoutCalculator.Calculate(Rect(floors: 6) with { Facade = FacadeStyle.Solid });
        var averages = new[] { 10.0, 20, 40, 80 }
            .Select(d => SunCalculator.Calculate(layout, Kyiv, December, new Neighbor(d, 25)).AverageHours).ToList();
        Assert.Equal(averages.Order(), averages);
    }

    [Fact]
    public void Neighbor_keeps_its_distance_from_a_twisted_tower()
    {
        var layout = LayoutCalculator.Calculate(Rect(60, 12, floors: 15) with { TwistPerFloor = 6 });
        var south = layout.Floors.SelectMany(f => f.Outline).Min(p => p.Y);
        Assert.Equal(south - 15, new Neighbor(15, 30).Outline(layout).Max(p => p.Y), 9);
    }
}
