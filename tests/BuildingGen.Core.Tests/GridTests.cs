using BuildingGen.Core;
using static BuildingGen.Core.Tests.TestHelpers;

namespace BuildingGen.Core.Tests;

public class GridTests
{
    private static double[] XPositions(BuildingLayout layout) =>
        layout.Axes.Where(a => a.Name.StartsWith("GEN-") && char.IsDigit(a.Name[4])).Select(a => a.Start.X).ToArray();

    private static double[] YPositions(BuildingLayout layout) =>
        layout.Axes.Where(a => a.Name.StartsWith("GEN-") && char.IsLetter(a.Name[4])).Select(a => a.Start.Y).ToArray();

    [Fact]
    public void Reference_building_has_ten_axes_and_twenty_four_columns()
    {
        var layout = LayoutCalculator.Calculate(Rect(30, 18, 6, 6));

        Assert.Equal(10, layout.Axes.Count);
        Assert.Equal(6, XPositions(layout).Length);
        Assert.Equal(4, YPositions(layout).Length);
        Assert.Equal(24, layout.Columns.Count);
    }

    [Fact]
    public void Axis_names_are_numbers_across_x_and_letters_across_y()
    {
        var layout = LayoutCalculator.Calculate(Rect(30, 18, 6, 6));

        Assert.Equal(
            ["GEN-1", "GEN-2", "GEN-3", "GEN-4", "GEN-5", "GEN-6", "GEN-A", "GEN-B", "GEN-C", "GEN-D"],
            layout.Axes.Select(a => a.Name));
    }

    [Fact]
    public void Axis_lines_stick_out_two_meters_past_the_outline()
    {
        var layout = LayoutCalculator.Calculate(Rect(30, 18, 6, 6));

        var gen1 = layout.Axes.Single(a => a.Name == "GEN-1");
        Assert.Equal(new GridAxis("GEN-1", new PlanPoint(0, -2), new PlanPoint(0, 20)), gen1);
        var genB = layout.Axes.Single(a => a.Name == "GEN-B");
        Assert.Equal(new GridAxis("GEN-B", new PlanPoint(-2, 6), new PlanPoint(32, 6)), genB);
    }

    [Fact]
    public void Axes_are_ordered_by_position()
    {
        var layout = LayoutCalculator.Calculate(Rect(30, 18, 6, 6));

        Assert.Equal([0.0, 6, 12, 18, 24, 30], XPositions(layout));
        Assert.Equal([0.0, 6, 12, 18], YPositions(layout));
    }

    [Fact]
    public void Remainder_above_one_meter_gets_its_own_edge_axis()
    {
        // 30 with step 7: 0 7 14 21 28, remainder 2.
        var layout = LayoutCalculator.Calculate(Rect(30, 18, 7, 6));

        Assert.Equal([0.0, 7, 14, 21, 28, 30], XPositions(layout));
    }

    [Fact]
    public void Remainder_of_exactly_one_meter_keeps_both_axes()
    {
        // 29 with step 7: 0 7 14 21 28, remainder exactly 1.
        var layout = LayoutCalculator.Calculate(Rect(29, 18, 7, 6));

        Assert.Equal([0.0, 7, 14, 21, 28, 29], XPositions(layout));
    }

    [Fact]
    public void Remainder_below_one_meter_moves_the_last_axis_to_the_edge()
    {
        // 28.5 with step 7: 0 7 14 21 28, remainder 0.5, so 28 becomes 28.5.
        var layout = LayoutCalculator.Calculate(Rect(28.5, 18, 7, 6));

        Assert.Equal([0.0, 7, 14, 21, 28.5], XPositions(layout));
    }

    [Fact]
    public void Remainder_rule_applies_to_the_y_direction_too()
    {
        var layout = LayoutCalculator.Calculate(Rect(30, 24.5, 6, 6));

        Assert.Equal([0.0, 6, 12, 18, 24.5], YPositions(layout));
    }

    [Fact]
    public void Step_equal_to_size_gives_two_axes()
    {
        var layout = LayoutCalculator.Calculate(Rect(10, 12, 10, 12));

        Assert.Equal([0.0, 10], XPositions(layout));
        Assert.Equal([0.0, 12], YPositions(layout));
        Assert.Equal(4, layout.Columns.Count);
    }

    [Fact]
    public void Positions_do_not_drift_for_fractional_steps()
    {
        // 0.1 steps would accumulate error if added repeatedly.
        var layout = LayoutCalculator.Calculate(Rect(w: 80, l: 18, stepX: 4.1));

        var xs = XPositions(layout);
        for (var i = 0; i < xs.Length - 1; i++)
            Assert.Equal(i * 4.1, xs[i]);
        Assert.Equal(80, xs[^1]);
    }

    [Fact]
    public void Last_axis_always_sits_on_the_edge()
    {
        foreach (var step in new[] { 4.0, 4.5, 5, 6.3, 7, 9.9, 12 })
        {
            var layout = LayoutCalculator.Calculate(Rect(37.3, 23.1, step, step));

            Assert.Equal(37.3, XPositions(layout)[^1]);
            Assert.Equal(23.1, YPositions(layout)[^1]);
            Assert.Equal(0, XPositions(layout)[0]);
        }
    }

    [Fact]
    public void Wide_building_uses_distinct_letters()
    {
        var layout = LayoutCalculator.Calculate(Rect(w: 80, l: 80, stepX: 4, stepY: 4));

        var names = layout.Axes.Select(a => a.Name).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
        Assert.Equal(42, names.Count);
        Assert.Equal("GEN-A", names[21]);
        Assert.Equal("GEN-U", names[41]);
    }

    [Fact]
    public void Columns_are_ordered_by_y_then_x()
    {
        var layout = LayoutCalculator.Calculate(Rect(30, 18, 6, 6));

        Assert.Equal(new PlanPoint(0, 0), layout.Columns[0]);
        Assert.Equal(new PlanPoint(6, 0), layout.Columns[1]);
        Assert.Equal(new PlanPoint(30, 0), layout.Columns[5]);
        Assert.Equal(new PlanPoint(0, 6), layout.Columns[6]);
        Assert.Equal(new PlanPoint(30, 18), layout.Columns[^1]);
    }

    [Fact]
    public void Columns_on_the_outline_are_included()
    {
        var layout = LayoutCalculator.Calculate(Rect(30, 18, 6, 6));

        Assert.Contains(new PlanPoint(0, 0), layout.Columns);
        Assert.Contains(new PlanPoint(30, 18), layout.Columns);
        Assert.Contains(new PlanPoint(12, 0), layout.Columns);
    }

    [Fact]
    public void L_shape_excludes_columns_in_the_void_and_keeps_the_ones_on_the_edge()
    {
        // 30 x 18, wing 6, step 6: the void is x > 6 and y > 6.
        var layout = LayoutCalculator.Calculate(LShape(30, 18, 6, 6));

        Assert.DoesNotContain(new PlanPoint(12, 12), layout.Columns);
        Assert.DoesNotContain(new PlanPoint(30, 18), layout.Columns);
        Assert.Contains(new PlanPoint(6, 6), layout.Columns); // inner corner
        Assert.Contains(new PlanPoint(6, 18), layout.Columns);
        Assert.Contains(new PlanPoint(30, 6), layout.Columns);
        // two bottom rows of 6, then 2 columns on each of the two upper rows
        Assert.Equal(6 * 2 + 2 * 2, layout.Columns.Count);
    }

    [Fact]
    public void U_shape_excludes_columns_in_the_notch()
    {
        // 30 x 18, wing 6, step 6: the notch is 6 < x < 24 and y > 6.
        var layout = LayoutCalculator.Calculate(UShape(30, 18, 6, 6));

        Assert.DoesNotContain(new PlanPoint(12, 12), layout.Columns);
        Assert.DoesNotContain(new PlanPoint(18, 18), layout.Columns);
        Assert.Contains(new PlanPoint(6, 12), layout.Columns); // wing inner edge
        Assert.Contains(new PlanPoint(24, 12), layout.Columns);
        Assert.Contains(new PlanPoint(12, 6), layout.Columns); // notch floor edge
        Assert.Contains(new PlanPoint(0, 18), layout.Columns);
        // bottom 2 rows of 6, upper 2 rows with 2 wings of 2 columns each
        Assert.Equal(6 * 2 + 4 * 2, layout.Columns.Count);
    }

    [Fact]
    public void Every_column_lies_inside_or_on_the_outline_for_odd_sizes()
    {
        var p = LShape(w: 41.3, l: 27.7, wing: 9.4, step: 5.1);
        var layout = LayoutCalculator.Calculate(p);

        Assert.NotEmpty(layout.Columns);
        foreach (var c in layout.Columns)
            Assert.True(c.X <= 9.4 + 1e-6 || c.Y <= 9.4 + 1e-6, $"{c} is in the void");
        // every grid intersection that is not in the void is a column
        var xs = layout.Axes.Where(a => char.IsDigit(a.Name[4])).Select(a => a.Start.X);
        var ys = layout.Axes.Where(a => char.IsLetter(a.Name[4])).Select(a => a.Start.Y);
        var expected = ys.SelectMany(y => xs.Select(x => new PlanPoint(x, y))).Count(c => c.X <= 9.4 + 1e-6 || c.Y <= 9.4 + 1e-6);
        Assert.Equal(expected, layout.Columns.Count);
    }
}
