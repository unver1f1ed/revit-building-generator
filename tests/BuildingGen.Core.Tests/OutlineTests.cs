using BuildingGen.Core;
using static BuildingGen.Core.Tests.TestHelpers;

namespace BuildingGen.Core.Tests;

public class OutlineTests
{
    [Fact]
    public void Rectangle_has_four_vertices_perimeter_and_area()
    {
        var layout = LayoutCalculator.Calculate(Rect(30, 18));

        Assert.Equal(4, layout.Outline.Count);
        Assert.Equal(96, Perimeter(layout.Outline), 9);
        Assert.Equal(540, layout.FloorArea, 9);
        Assert.Equal(540, SignedArea(layout.Outline), 9);
    }

    [Fact]
    public void Rectangle_starts_at_origin_and_runs_counter_clockwise()
    {
        var o = LayoutCalculator.Calculate(Rect(30, 18)).Outline;

        Assert.Equal(new PlanPoint(0, 0), o[0]);
        Assert.Equal(new PlanPoint(30, 0), o[1]);
        Assert.Equal(new PlanPoint(30, 18), o[2]);
        Assert.Equal(new PlanPoint(0, 18), o[3]);
    }

    [Fact]
    public void L_shape_has_six_vertices_and_expected_area_and_perimeter()
    {
        var layout = LayoutCalculator.Calculate(LShape(30, 18, 6));

        Assert.Equal(6, layout.Outline.Count);
        Assert.Equal(30 * 6 + 12 * 6, layout.FloorArea, 9);
        Assert.Equal(layout.FloorArea, SignedArea(layout.Outline), 9);
        // An L has the perimeter of its bounding box.
        Assert.Equal(2 * (30 + 18), Perimeter(layout.Outline), 9);
    }

    [Fact]
    public void L_shape_wings_run_along_the_bottom_and_the_left_edge()
    {
        var o = LayoutCalculator.Calculate(LShape(30, 18, 6)).Outline;

        Assert.Equal(
            [new PlanPoint(0, 0), new PlanPoint(30, 0), new PlanPoint(30, 6), new PlanPoint(6, 6), new PlanPoint(6, 18), new PlanPoint(0, 18)],
            o);
    }

    [Fact]
    public void U_shape_has_eight_vertices_and_expected_area_and_perimeter()
    {
        var layout = LayoutCalculator.Calculate(UShape(30, 18, 6));

        Assert.Equal(8, layout.Outline.Count);
        Assert.Equal(30 * 18 - (30 - 12) * (18 - 6), layout.FloorArea, 9);
        Assert.Equal(layout.FloorArea, SignedArea(layout.Outline), 9);
        // The notch adds twice its depth to the bounding box perimeter.
        Assert.Equal(2 * (30 + 18) + 2 * 12, Perimeter(layout.Outline), 9);
    }

    [Fact]
    public void U_shape_has_base_at_the_bottom_and_two_wings_up()
    {
        var o = LayoutCalculator.Calculate(UShape(30, 18, 6)).Outline;

        Assert.Equal(
            [
                new PlanPoint(0, 0), new PlanPoint(30, 0), new PlanPoint(30, 18), new PlanPoint(24, 18),
                new PlanPoint(24, 6), new PlanPoint(6, 6), new PlanPoint(6, 18), new PlanPoint(0, 18)
            ],
            o);
    }

    [Theory]
    [InlineData(FootprintShape.Rectangle)]
    [InlineData(FootprintShape.L)]
    [InlineData(FootprintShape.U)]
    public void Outline_is_counter_clockwise_and_not_closed_for_every_shape(FootprintShape shape)
    {
        var p = new BuildingParameters { Shape = shape, Width = 40, Length = 25, WingWidth = 8 };
        var o = LayoutCalculator.Calculate(p).Outline;

        Assert.True(SignedArea(o) > 0);
        Assert.NotEqual(o[0], o[^1]);
    }

    [Fact]
    public void Total_area_is_floor_area_times_floors()
    {
        var layout = LayoutCalculator.Calculate(Rect(30, 18, floors: 5));

        Assert.Equal(540 * 5, layout.TotalArea, 9);
    }

    [Fact]
    public void Level_elevations_are_floor_index_times_height_with_no_roof_level()
    {
        var layout = LayoutCalculator.Calculate(Rect(floors: 5, height: 3.3));

        Assert.Equal(5, layout.LevelElevations.Count);
        for (var i = 0; i < 5; i++)
            Assert.Equal(i * 3.3, layout.LevelElevations[i], 9);
        Assert.Equal(0, layout.LevelElevations[0]);
    }

    [Fact]
    public void One_floor_gives_one_level_at_zero()
    {
        var layout = LayoutCalculator.Calculate(Rect(floors: 1));

        Assert.Equal([0.0], layout.LevelElevations);
    }

    [Fact]
    public void Calculate_throws_ArgumentException_with_validation_messages()
    {
        var bad = Rect(w: 5, stepX: 20);

        var ex = Assert.Throws<ArgumentException>(() => LayoutCalculator.Calculate(bad));

        foreach (var message in ParameterValidator.Validate(bad))
            Assert.Contains(message, ex.Message);
    }

    [Fact]
    public void Calculate_throws_for_NaN()
    {
        Assert.Throws<ArgumentException>(() => LayoutCalculator.Calculate(Rect(w: double.NaN)));
    }
}
