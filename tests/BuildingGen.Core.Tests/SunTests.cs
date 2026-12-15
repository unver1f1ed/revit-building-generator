using System.Diagnostics;
using BuildingGen.Core;
using static BuildingGen.Core.Tests.TestHelpers;

namespace BuildingGen.Core.Tests;

public class SunTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const double Kyiv = 50.45;
    private static readonly DateOnly Equinox = new(2026, 3, 22);
    private static readonly DateOnly June = new(2026, 6, 21);
    private static readonly DateOnly December = new(2026, 12, 21);

    private static BuildingLayout Solid(BuildingParameters p) =>
        LayoutCalculator.Calculate(p with { Facade = FacadeStyle.Solid });

    /// <summary>Average hours of one wall over all floors.</summary>
    private static double WallHours(BuildingLayout layout, SunResult sun, int wall) =>
        sun.Hours.Average(floor => floor[wall]);

    /// <summary>A layout made of loose walls. Each wall is its own "floor" with its own height range.</summary>
    private static BuildingLayout Loose(params (double X1, double Y1, double X2, double Y2, double Bottom, double Top)[] walls)
    {
        var floors = walls.Select(w => new FloorPlan(
            w.Bottom, w.Top - w.Bottom, [],
            [new WallSegment(new PlanPoint(w.X1, w.Y1), new PlanPoint(w.X2, w.Y2), WallFill.Solid, [])],
            [], 0, FloorUse.Office)).ToList();
        return new BuildingLayout([], [0], [], [], 0, 0) { Floors = floors };
    }

    [Fact]
    public void Open_south_wall_gets_about_twelve_hours_at_the_equinox_and_the_north_wall_none()
    {
        var layout = Solid(Rect(30, 18, floors: 1));
        var sun = SunCalculator.Calculate(layout, Kyiv, Equinox);

        Assert.InRange(sun.Hours[0][0], 11.7, 12.3); // south
        Assert.InRange(sun.Hours[0][1], 5.7, 6.3);   // east: morning
        Assert.InRange(sun.Hours[0][2], 0, 0.2);     // north
        Assert.InRange(sun.Hours[0][3], 5.7, 6.3);   // west: afternoon
    }

    [Fact]
    public void Average_is_weighted_by_wall_area_and_max_is_the_sunniest_wall()
    {
        var layout = Solid(Rect(30, 18, floors: 1));
        var sun = SunCalculator.Calculate(layout, Kyiv, Equinox);

        // south and north walls are 30 m long, east and west 18 m
        var expected = (30 * sun.Hours[0][0] + 18 * sun.Hours[0][1] + 30 * sun.Hours[0][2] + 18 * sun.Hours[0][3]) / 96;
        Assert.Equal(expected, sun.AverageHours, 9);
        Assert.Equal(sun.Hours[0].Max(), sun.MaxHours, 9);
    }

    [Fact]
    public void Inner_walls_of_a_u_get_less_sun_than_open_walls_facing_the_same_way()
    {
        var layout = Solid(UShape(30, 18, 6, 6) with { Floors = 10 });
        var sun = SunCalculator.Calculate(layout, Kyiv, Equinox);

        // walls: 1 east outer, 3 right wing inner (faces west), 5 left wing inner (faces east), 7 west outer
        var openEast = WallHours(layout, sun, 1);
        var innerEast = WallHours(layout, sun, 5);
        var openWest = WallHours(layout, sun, 7);
        var innerWest = WallHours(layout, sun, 3);

        Assert.InRange(openEast, 5.7, 6.3);
        Assert.True(innerEast < openEast - 1, $"{innerEast} vs {openEast}");
        Assert.True(innerWest < openWest - 1, $"{innerWest} vs {openWest}");
    }

    [Fact]
    public void Wings_of_an_l_do_not_shade_the_walls_that_face_away_from_them()
    {
        var layout = Solid(LShape(30, 18, 6, 6) with { Floors = 10 });
        var sun = SunCalculator.Calculate(layout, Kyiv, Equinox);

        // wall 0 is the south edge, nothing is south of it
        Assert.InRange(WallHours(layout, sun, 0), 11.7, 12.3);
    }

    [Fact]
    public void December_is_shorter_than_june_on_the_south_wall()
    {
        var layout = Solid(Rect(30, 18, floors: 1));

        var june = SunCalculator.Calculate(layout, Kyiv, June).Hours[0][0];
        var december = SunCalculator.Calculate(layout, Kyiv, December).Hours[0][0];

        Assert.True(december < june, $"{december} vs {june}");
        Assert.InRange(december, 7.4, 8.2);
    }

    [Fact]
    public void North_wall_gets_morning_and_evening_sun_in_june()
    {
        var layout = Solid(Rect(30, 18, floors: 1));

        Assert.True(SunCalculator.Calculate(layout, Kyiv, June).Hours[0][2] > 3);
    }

    [Fact]
    public void Lower_latitude_gives_the_south_wall_more_sun_in_december()
    {
        var layout = Solid(Rect(30, 18, floors: 1));

        var odesa = SunCalculator.Calculate(layout, 46.48, December).Hours[0][0];
        var kyiv = SunCalculator.Calculate(layout, Kyiv, December).Hours[0][0];

        Assert.True(odesa > kyiv);
    }

    [Fact]
    public void Polar_night_gives_no_sun()
    {
        var layout = Solid(Rect(30, 18, floors: 1));

        var sun = SunCalculator.Calculate(layout, 80, December);

        Assert.Equal(0, sun.MaxHours);
        Assert.Equal(0, sun.AverageHours);
    }

    [Fact]
    public void A_tall_wall_in_front_blocks_the_sun()
    {
        // target faces east, a 100 m high wall 5 m east of it covers every direction of the morning sun
        var target = (0.0, 0.0, 0.0, 10.0, 0.0, 3.0); // direction +y, outside to the right = +x
        var open = Loose(target);
        var blocker = (5.0, 10000.0, 5.0, -10000.0, 0.0, 100000.0); // direction -y, faces west
        var shaded = Loose(target, blocker);

        var openHours = SunCalculator.Calculate(open, Kyiv, Equinox).Hours[0][0];
        var shadedHours = SunCalculator.Calculate(shaded, Kyiv, Equinox).Hours[0][0];

        Assert.InRange(openHours, 5.7, 6.3);
        Assert.Equal(0, shadedHours);
    }

    [Fact]
    public void A_low_wall_does_not_block_a_ray_that_starts_above_it()
    {
        var target = (0.0, 0.0, 0.0, 10.0, 0.0, 3.0);
        var low = (5.0, 10000.0, 5.0, -10000.0, 0.0, 1.0); // top below the mid height of 1.5 m

        var hours = SunCalculator.Calculate(Loose(target, low), Kyiv, Equinox).Hours[0][0];

        Assert.InRange(hours, 5.7, 6.3);
    }

    [Fact]
    public void A_wall_blocks_only_while_the_ray_is_inside_its_height_range()
    {
        // The blocker sits 5 m away between 2 and 3 m: it stops rays that climb 0.5..1.5 m over 5 m,
        // that is a sun altitude of about 5.7 to 16.7 degrees, the early and late part of the day.
        var target = (0.0, 0.0, 0.0, 10.0, 0.0, 3.0);
        var band = (5.0, 10000.0, 5.0, -10000.0, 2.0, 3.0);

        var open = SunCalculator.Calculate(Loose(target), Kyiv, Equinox).Hours[0][0];
        var partial = SunCalculator.Calculate(Loose(target, band), Kyiv, Equinox).Hours[0][0];

        Assert.InRange(partial, 0.5, open - 0.5);
    }

    [Fact]
    public void A_wall_behind_the_target_does_not_block()
    {
        var target = (0.0, 0.0, 0.0, 10.0, 0.0, 3.0);
        var behind = (-5.0, -10000.0, -5.0, 10000.0, 0.0, 100.0);

        var hours = SunCalculator.Calculate(Loose(target, behind), Kyiv, Equinox).Hours[0][0];

        Assert.InRange(hours, 5.7, 6.3);
    }

    [Fact]
    public void A_collinear_neighbour_does_not_shade_the_wall()
    {
        // glass ground floors split one edge into several walls on the same line
        var target = (0.0, 0.0, 0.0, 10.0, 0.0, 3.0);
        var neighbour = (0.0, 10.0, 0.0, 20.0, 0.0, 3.0);

        var hours = SunCalculator.Calculate(Loose(target, neighbour), Kyiv, Equinox).Hours[0][0];

        Assert.InRange(hours, 5.7, 6.3);
    }

    [Fact]
    public void Upper_floors_that_stick_out_shade_the_floors_below()
    {
        // A tower with a 45 degree step per floor shades its own lower walls more than a straight one.
        var straight = Solid(Rect(20, 20, stepX: 10, stepY: 10, floors: 12));
        var twisted = Solid(Rect(20, 20, stepX: 10, stepY: 10, floors: 12) with { TwistPerFloor = 8 });

        var straightSun = SunCalculator.Calculate(straight, Kyiv, Equinox);
        var twistedSun = SunCalculator.Calculate(twisted, Kyiv, Equinox);

        // hours stay within the daylight and the square twisted tower still gets sun everywhere
        Assert.All(twistedSun.Hours.SelectMany(f => f), h => Assert.InRange(h, 0, 12.4));
        Assert.True(twistedSun.AverageHours > 0);
        Assert.True(twistedSun.AverageHours < straightSun.MaxHours);
    }

    [Fact]
    public void Share_at_least_is_one_for_zero_hours_and_zero_for_an_impossible_target()
    {
        var layout = Solid(Rect(30, 18, floors: 3));
        var sun = SunCalculator.Calculate(layout, Kyiv, Equinox);

        Assert.Equal(1, SunCalculator.ShareAtLeast(layout, sun, 0));
        Assert.Equal(0, SunCalculator.ShareAtLeast(layout, sun, 20));
    }

    [Fact]
    public void Share_at_least_is_weighted_by_area()
    {
        var layout = Solid(Rect(30, 18, floors: 1));
        var sun = SunCalculator.Calculate(layout, Kyiv, Equinox);

        // only the south wall has 10+ hours: 30 of 96 m of wall
        Assert.Equal(30.0 / 96, SunCalculator.ShareAtLeast(layout, sun, 10), 9);
        // east, west and south have 5+ hours
        Assert.Equal(66.0 / 96, SunCalculator.ShareAtLeast(layout, sun, 5), 9);
    }

    [Fact]
    public void Share_at_least_counts_a_wall_with_exactly_the_minimum()
    {
        var layout = Solid(Rect(30, 18, floors: 1));
        var sun = SunCalculator.Calculate(layout, Kyiv, Equinox);

        Assert.Equal(30.0 / 96, SunCalculator.ShareAtLeast(layout, sun, sun.Hours[0][0]), 9);
    }

    [Fact]
    public void Walls_split_by_the_door_each_get_their_own_hours()
    {
        var layout = LayoutCalculator.Calculate(Rect(30, 18, floors: 2) with { Facade = FacadeStyle.Glass });

        var sun = SunCalculator.Calculate(layout, Kyiv, Equinox);

        Assert.Equal(layout.Floors[0].Walls.Count, sun.Hours[0].Count);
        Assert.Equal(layout.Floors[1].Walls.Count, sun.Hours[1].Count);
        Assert.InRange(sun.Hours[0][1], 11.7, 12.3); // the solid door wall is on the south edge
    }

    [Fact]
    public void Thirty_floors_u_twisted_is_fast()
    {
        var layout = LayoutCalculator.Calculate(UShape(60, 50, 12, 6) with
        {
            Floors = 30, TwistPerFloor = 3, TaperPercent = 20, Facade = FacadeStyle.Mixed
        });
        SunCalculator.Calculate(layout, Kyiv, Equinox); // warm up

        var watch = Stopwatch.StartNew();
        var sun = SunCalculator.Calculate(layout, Kyiv, Equinox);
        watch.Stop();

        output.WriteLine($"30 floors U twisted: {watch.ElapsedMilliseconds} ms");
        Assert.True(watch.ElapsedMilliseconds < 1000, $"took {watch.ElapsedMilliseconds} ms");
        Assert.True(sun.AverageHours > 0);
    }
}
