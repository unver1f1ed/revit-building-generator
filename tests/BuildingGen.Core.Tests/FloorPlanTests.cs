using BuildingGen.Core;
using static BuildingGen.Core.Tests.TestHelpers;

namespace BuildingGen.Core.Tests;

public class FloorPlanTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static BuildingLayout Calc(BuildingParameters p) => LayoutCalculator.Calculate(p);

    private static double ScaleOf(BuildingLayout layout, int floor)
    {
        // Rectangle only: width of the floor outline divided by the ground width.
        var o = layout.Floors[floor].Outline;
        var g = layout.Floors[0].Outline;
        return (o.Max(p => p.X) - o.Min(p => p.X)) / (g.Max(p => p.X) - g.Min(p => p.X));
    }

    // scale and twist

    [Fact]
    public void Straight_building_repeats_the_ground_floor_exactly()
    {
        var layout = Calc(Rect(floors: 4));

        Assert.Equal(4, layout.Floors.Count);
        foreach (var floor in layout.Floors)
        {
            Assert.Equal(layout.Outline, floor.Outline);
            Assert.Equal(layout.Columns, floor.Columns);
            Assert.Equal(540, floor.Area);
        }
        Assert.Equal(540 * 4, layout.TotalArea);
    }

    [Fact]
    public void Floor_elevations_and_heights_follow_the_parameters()
    {
        var layout = Calc(Rect(floors: 3, height: 3.3));

        Assert.Equal(layout.LevelElevations, layout.Floors.Select(f => f.Elevation));
        Assert.All(layout.Floors, f => Assert.Equal(3.3, f.Height));
    }

    [Fact]
    public void Taper_without_ledges_shrinks_evenly_up_to_the_top()
    {
        var layout = Calc(Rect(floors: 5) with { TaperPercent = 40 });

        double[] expected = [1, 0.9, 0.8, 0.7, 0.6];
        for (var i = 0; i < 5; i++)
            Assert.Equal(expected[i], ScaleOf(layout, i), 9);
    }

    [Fact]
    public void Taper_is_centered_on_the_bounding_rectangle()
    {
        var top = Calc(Rect(30, 18, floors: 2) with { TaperPercent = 50 }).Floors[1].Outline;

        Assert.Equal(7.5, top.Min(p => p.X), 9);
        Assert.Equal(22.5, top.Max(p => p.X), 9);
        Assert.Equal(4.5, top.Min(p => p.Y), 9);
        Assert.Equal(13.5, top.Max(p => p.Y), 9);
    }

    [Fact]
    public void One_floor_ignores_taper()
    {
        var layout = Calc(Rect(floors: 1) with { TaperPercent = 50, Ledges = 2 });

        Assert.Equal(1, ScaleOf(layout, 0));
        Assert.Equal(540, layout.TotalArea);
    }

    [Fact]
    public void Ledges_group_the_floors_with_one_scale_per_group()
    {
        // 6 floors, 2 ledges: 3 groups of 2.
        var layout = Calc(Rect(floors: 6) with { TaperPercent = 40, Ledges = 2 });

        double[] expected = [1, 1, 0.8, 0.8, 0.6, 0.6];
        for (var i = 0; i < 6; i++)
            Assert.Equal(expected[i], ScaleOf(layout, i), 9);
    }

    [Fact]
    public void Uneven_groups_differ_by_at_most_one_floor_and_first_and_last_scales_are_fixed()
    {
        // 7 floors, 2 ledges: groups of 3, 2, 2.
        var layout = Calc(Rect(floors: 7) with { TaperPercent = 30, Ledges = 2 });

        var scales = Enumerable.Range(0, 7).Select(i => Math.Round(ScaleOf(layout, i), 9)).ToArray();
        Assert.Equal(1, scales[0]);
        Assert.Equal(0.7, scales[6], 9);
        var sizes = scales.GroupBy(s => s).Select(g => g.Count()).ToArray();
        Assert.Equal(3, sizes.Length);
        Assert.True(sizes.Max() - sizes.Min() <= 1);
    }

    [Fact]
    public void Ledges_above_floor_count_minus_one_act_as_floors_minus_one()
    {
        var many = Calc(Rect(floors: 3) with { TaperPercent = 30, Ledges = 5 });

        double[] expected = [1, 0.85, 0.7];
        for (var i = 0; i < 3; i++)
            Assert.Equal(expected[i], ScaleOf(many, i), 9);
    }

    [Fact]
    public void Twist_turns_every_floor_by_its_index_times_the_angle_around_the_center()
    {
        var layout = Calc(Rect(30, 18, floors: 3) with { TwistPerFloor = 5 });

        var first = layout.Floors[0].Outline[0];
        var third = layout.Floors[2].Outline[0];
        double dx = first.X - 15, dy = first.Y - 9;
        var angle = 10 * Math.PI / 180;
        Assert.Equal(15 + dx * Math.Cos(angle) - dy * Math.Sin(angle), third.X, 9);
        Assert.Equal(9 + dx * Math.Sin(angle) + dy * Math.Cos(angle), third.Y, 9);
        // the first floor is untouched
        Assert.Equal(layout.Outline, layout.Floors[0].Outline);
    }

    [Fact]
    public void Twist_keeps_the_floor_area()
    {
        var layout = Calc(LShape() with { Floors = 6, TwistPerFloor = 7 });

        foreach (var floor in layout.Floors)
            Assert.Equal(layout.FloorArea, SignedArea(floor.Outline), 6);
        Assert.Equal(layout.FloorArea * 6, layout.TotalArea, 6);
    }

    [Fact]
    public void Total_area_is_the_sum_of_floor_areas_for_a_tapered_building()
    {
        var layout = Calc(Rect(30, 18, floors: 3) with { TaperPercent = 20 });

        // scales 1, 0.9, 0.8
        Assert.Equal(540 * (1 + 0.81 + 0.64), layout.TotalArea, 6);
        Assert.Equal(layout.TotalArea, layout.Floors.Sum(f => f.Area), 9);
        Assert.Equal(540, layout.FloorArea);
        for (var i = 0; i < 3; i++)
            Assert.Equal(layout.Floors[i].Area, SignedArea(layout.Floors[i].Outline), 6);
    }

    // columns

    [Fact]
    public void Columns_of_a_floor_are_the_columns_below_that_stay_inside_the_outline()
    {
        var layout = Calc(Rect(30, 18, floors: 3) with { TaperPercent = 60 });

        // top scale 0.4: x 9..21, y 5.4..12.6; grid x 12 18 inside, y 6 12 inside.
        Assert.Equal(24, layout.Floors[0].Columns.Count);
        Assert.Equal(4, layout.Floors[2].Columns.Count);
        for (var i = 1; i < 3; i++)
            foreach (var c in layout.Floors[i].Columns)
                Assert.Contains(c, layout.Floors[i - 1].Columns);
    }

    [Fact]
    public void A_column_that_left_the_outline_never_comes_back()
    {
        // Rotation brings corners in and out, a lost column must stay lost.
        var layout = Calc(Rect(30, 18, floors: 12) with { TwistPerFloor = 8 });

        for (var i = 1; i < 12; i++)
        {
            Assert.True(layout.Floors[i].Columns.Count <= layout.Floors[i - 1].Columns.Count);
            foreach (var c in layout.Floors[i].Columns)
                Assert.Contains(c, layout.Floors[i - 1].Columns);
        }
    }

    [Fact]
    public void Every_column_stands_inside_or_on_its_floor_outline()
    {
        var layout = Calc(UShape(40, 30, 10, 6) with { Floors = 8, TaperPercent = 30, TwistPerFloor = 4 });

        foreach (var floor in layout.Floors)
        foreach (var c in floor.Columns)
            Assert.True(InsideOrOn(floor.Outline, c));
    }

    // facade

    private static WallSegment[] SouthWalls(FloorPlan floor) =>
        floor.Walls.Where(w => w.Start.Y == 0 && w.End.Y == 0 && w.Start.X < w.End.X).ToArray();

    [Fact]
    public void Solid_facade_has_solid_walls_with_only_the_entrance_door()
    {
        var layout = Calc(Rect(30, 18, floors: 3) with { Facade = FacadeStyle.Solid });

        Assert.All(layout.Floors, f => Assert.Equal(4, f.Walls.Count));
        Assert.All(layout.Floors, f => Assert.All(f.Walls, w => Assert.Equal(WallFill.Solid, w.Fill)));
        var door = Assert.Single(layout.Floors[0].Walls[0].Openings);
        Assert.Equal(new WallOpening(OpeningKind.Door, 15), door);
        Assert.All(layout.Floors.Skip(1), f => Assert.All(f.Walls, w => Assert.Empty(w.Openings)));
        Assert.All(layout.Floors[0].Walls.Skip(1), w => Assert.Empty(w.Openings));
    }

    [Fact]
    public void Walls_follow_the_outline_in_order_with_the_outside_on_the_right()
    {
        var layout = Calc(Rect(floors: 2) with { Facade = FacadeStyle.Solid });

        var floor = layout.Floors[1];
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(floor.Outline[i], floor.Walls[i].Start);
            Assert.Equal(floor.Outline[(i + 1) % 4], floor.Walls[i].End);
        }
    }

    [Fact]
    public void Windows_facade_spreads_windows_centered_with_the_step_and_one_meter_margins()
    {
        var layout = Calc(Rect(30, 18, floors: 2) with { Facade = FacadeStyle.Windows, WindowStep = 3 });

        // east wall is 18 m long: span 16, 6 windows, centers 1.5 .. 16.5.
        var east = layout.Floors[1].Walls[1];
        Assert.Equal(WallFill.Solid, east.Fill);
        Assert.Equal([1.5, 4.5, 7.5, 10.5, 13.5, 16.5], east.Openings.Select(o => o.Offset));
        Assert.All(east.Openings, o => Assert.Equal(OpeningKind.Window, o.Kind));
    }

    [Fact]
    public void Window_group_is_symmetric_and_never_closer_than_one_meter_to_a_wall_end()
    {
        foreach (var step in new[] { 1.5, 2.5, 4, 6 })
        {
            var layout = Calc(Rect(31.3, 17.7, floors: 2) with { Facade = FacadeStyle.Windows, WindowStep = step });

            foreach (var wall in layout.Floors[1].Walls)
            {
                var length = Math.Sqrt(Math.Pow(wall.End.X - wall.Start.X, 2) + Math.Pow(wall.End.Y - wall.Start.Y, 2));
                var offsets = wall.Openings.Select(o => o.Offset).ToArray();
                Assert.NotEmpty(offsets);
                Assert.All(offsets, o => Assert.InRange(o, 1 - 1e-9, length - 1 + 1e-9));
                Assert.Equal(length / 2, (offsets[0] + offsets[^1]) / 2, 9);
                for (var i = 1; i < offsets.Length; i++)
                    Assert.Equal(step, offsets[i] - offsets[i - 1], 9);
            }
        }
    }

    [Fact]
    public void Windows_keep_away_from_the_door()
    {
        var layout = Calc(Rect(30, 18, floors: 1) with { Facade = FacadeStyle.Windows, WindowStep = 3 });

        var south = layout.Floors[0].Walls[0];
        var door = south.Openings.Single(o => o.Kind == OpeningKind.Door);
        Assert.Equal(15, door.Offset);
        foreach (var window in south.Openings.Where(o => o.Kind == OpeningKind.Window))
            Assert.True(Math.Abs(window.Offset - door.Offset) >= 1.8);
        // 10 windows at 1.5, 4.5 .. 28.5: the two next to the door (1.5 m away) are dropped
        Assert.DoesNotContain(south.Openings, o => o.Kind == OpeningKind.Window && Math.Abs(o.Offset - 13.5) < 1e-9);
        Assert.DoesNotContain(south.Openings, o => o.Kind == OpeningKind.Window && Math.Abs(o.Offset - 16.5) < 1e-9);
        Assert.Contains(south.Openings, o => o.Kind == OpeningKind.Window && Math.Abs(o.Offset - 10.5) < 1e-9);
        Assert.Contains(south.Openings, o => o.Kind == OpeningKind.Window && Math.Abs(o.Offset - 19.5) < 1e-9);
        Assert.Equal(8, south.Openings.Count(o => o.Kind == OpeningKind.Window));
    }

    [Fact]
    public void A_window_exactly_at_the_minimum_gap_from_the_door_stays()
    {
        // step 1.8, wall 30.8: 17 windows, one on the door (dropped), the ones 1.8 m away stay.
        var layout = Calc(Rect(30.8, 18, floors: 1) with { Facade = FacadeStyle.Windows, WindowStep = 1.8 });

        var windows = layout.Floors[0].Walls[0].Openings.Where(o => o.Kind == OpeningKind.Window).ToArray();
        Assert.Contains(windows, o => Math.Abs(o.Offset - 13.6) < 1e-9);
        Assert.Contains(windows, o => Math.Abs(o.Offset - 17.2) < 1e-9);
        Assert.DoesNotContain(windows, o => Math.Abs(o.Offset - 15.4) < 1e-9);
        Assert.Equal(16, windows.Length);
    }

    [Fact]
    public void Openings_are_ordered_by_offset()
    {
        var layout = Calc(Rect(floors: 1) with { Facade = FacadeStyle.Windows });

        var offsets = layout.Floors[0].Walls[0].Openings.Select(o => o.Offset).ToArray();
        Assert.Equal(offsets.OrderBy(o => o), offsets);
    }

    [Fact]
    public void Glass_facade_has_glass_walls_without_openings_except_the_door_wall()
    {
        var layout = Calc(Rect(30, 18, floors: 2) with { Facade = FacadeStyle.Glass });

        // ground floor: south edge split into three, three more edges
        var ground = layout.Floors[0];
        Assert.Equal(6, ground.Walls.Count);
        Assert.Equal([WallFill.Glass, WallFill.Solid, WallFill.Glass, WallFill.Glass, WallFill.Glass, WallFill.Glass],
            ground.Walls.Select(w => w.Fill));
        Assert.Equal(4, layout.Floors[1].Walls.Count);
        Assert.All(layout.Floors[1].Walls, w => Assert.Equal(WallFill.Glass, w.Fill));
        Assert.All(layout.Floors[1].Walls, w => Assert.Empty(w.Openings));
    }

    [Fact]
    public void Glass_ground_floor_entrance_is_a_three_meter_solid_wall_in_the_middle_with_the_door()
    {
        var walls = Calc(Rect(30, 18, floors: 1) with { Facade = FacadeStyle.Glass }).Floors[0].Walls;

        Assert.Equal(new PlanPoint(0, 0), walls[0].Start);
        Assert.Equal(13.5, walls[0].End.X, 9);
        Assert.Equal(13.5, walls[1].Start.X, 9);
        Assert.Equal(16.5, walls[1].End.X, 9);
        Assert.Equal(16.5, walls[2].Start.X, 9);
        Assert.Equal(new PlanPoint(30, 0), walls[2].End);
        Assert.Empty(walls[0].Openings);
        Assert.Empty(walls[2].Openings);
        Assert.Equal(WallFill.Solid, walls[1].Fill);
        Assert.Equal([new WallOpening(OpeningKind.Door, 1.5)], walls[1].Openings);
    }

    [Fact]
    public void Mixed_facade_is_glass_on_the_ground_floor_and_windows_above()
    {
        var layout = Calc(Rect(30, 18, floors: 3) with { Facade = FacadeStyle.Mixed });

        Assert.Contains(layout.Floors[0].Walls, w => w.Fill == WallFill.Glass);
        foreach (var floor in layout.Floors.Skip(1))
        {
            Assert.All(floor.Walls, w => Assert.Equal(WallFill.Solid, w.Fill));
            Assert.All(floor.Walls, w => Assert.NotEmpty(w.Openings));
            Assert.All(floor.Walls, w => Assert.All(w.Openings, o => Assert.Equal(OpeningKind.Window, o.Kind)));
        }
    }

    [Fact]
    public void Mixed_with_one_floor_is_glass()
    {
        var layout = Calc(Rect(floors: 1) with { Facade = FacadeStyle.Mixed });

        Assert.Contains(layout.Floors[0].Walls, w => w.Fill == WallFill.Glass);
        Assert.DoesNotContain(layout.Floors[0].Walls, w => w.Openings.Any(o => o.Kind == OpeningKind.Window));
    }

    [Theory]
    [InlineData(FacadeStyle.Solid)]
    [InlineData(FacadeStyle.Windows)]
    [InlineData(FacadeStyle.Glass)]
    [InlineData(FacadeStyle.Mixed)]
    public void There_is_exactly_one_door_in_the_middle_of_the_south_edge_for_every_style(FacadeStyle style)
    {
        var layout = Calc(Rect(30, 18, floors: 3) with { Facade = style });

        var doors = layout.Floors.SelectMany((f, i) => f.Walls.SelectMany(w => w.Openings.Where(o => o.Kind == OpeningKind.Door)
            .Select(o => (Floor: i, Wall: w, Opening: o)))).ToArray();
        var door = Assert.Single(doors);
        Assert.Equal(0, door.Floor);
        var x = door.Wall.Start.X + (door.Wall.End.X - door.Wall.Start.X) * door.Opening.Offset
                / Math.Abs(door.Wall.End.X - door.Wall.Start.X);
        Assert.Equal(15, x, 9);
        Assert.Equal(0, door.Wall.Start.Y);
        Assert.Equal(0, door.Wall.End.Y);
    }

    [Fact]
    public void Windows_and_walls_work_for_l_and_u_shapes_and_twisted_floors()
    {
        foreach (var p in new[] { LShape(), UShape() })
        {
            var layout = Calc(p with { Floors = 6, TwistPerFloor = 5, TaperPercent = 20, Facade = FacadeStyle.Mixed });

            Assert.Equal(6, layout.Floors.Count);
            foreach (var floor in layout.Floors.Skip(1))
                Assert.Equal(floor.Outline.Count, floor.Walls.Count);
            Assert.True(layout.Floors[0].Walls.Count == layout.Outline.Count + 2);
        }
    }

    // use

    private static FloorUse[] Uses(BuildingUse use, int floors) =>
        Calc(Rect(floors: floors) with { Use = use }).Floors.Select(f => f.Use).ToArray();

    [Fact]
    public void Office_use_is_office_on_every_floor()
    {
        Assert.All(Uses(BuildingUse.Office, 5), u => Assert.Equal(FloorUse.Office, u));
    }

    [Fact]
    public void Residential_has_retail_below_and_apartments_above()
    {
        Assert.Equal([FloorUse.Retail, FloorUse.Residential, FloorUse.Residential, FloorUse.Residential],
            Uses(BuildingUse.Residential, 4));
    }

    [Fact]
    public void Residential_with_one_floor_is_residential()
    {
        Assert.Equal([FloorUse.Residential], Uses(BuildingUse.Residential, 1));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 1)]
    [InlineData(4, 1)]
    [InlineData(5, 2)]
    [InlineData(10, 3)]
    [InlineData(30, 10)]
    public void Mixed_use_gives_the_lower_third_of_the_upper_floors_to_offices(int floors, int offices)
    {
        var uses = Uses(BuildingUse.Mixed, floors);

        Assert.Equal(FloorUse.Retail, uses[0]);
        Assert.Equal(offices, uses.Count(u => u == FloorUse.Office));
        Assert.Equal(floors - 1 - offices, uses.Count(u => u == FloorUse.Residential));
        // retail, then offices, then apartments
        Assert.Equal(uses.OrderBy(u => (int)u == 0 ? 0 : (int)u == 1 ? 1 : 2), uses);
    }

    [Fact]
    public void Calculate_is_fast_for_the_largest_building()
    {
        var p = UShape(80, 80, 20, 4) with
        {
            Floors = 30, GridStepX = 4, GridStepY = 4, TaperPercent = 30, TwistPerFloor = 5,
            Facade = FacadeStyle.Mixed, Use = BuildingUse.Mixed, WindowStep = 1.5
        };
        Calc(p); // warm up

        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 10; i++)
            Calc(p);
        watch.Stop();

        output.WriteLine($"Calculate, 30 floors, 80 x 80 U, twisted: {watch.ElapsedMilliseconds / 10.0:0.0} ms");
        Assert.True(watch.ElapsedMilliseconds / 10.0 < 100);
    }
}
