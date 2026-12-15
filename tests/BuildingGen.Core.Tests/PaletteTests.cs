using BuildingGen.Core;
using static BuildingGen.Core.Tests.TestHelpers;

namespace BuildingGen.Core.Tests;

public class PaletteTests
{
    private static readonly DateOnly Equinox = new(2026, 3, 22);

    private static DisplayOptions Mode(ColorMode mode, double latitude = 50.45) => new(mode, latitude, Equinox);

    private static double Distance(Rgb a, Rgb b) =>
        Math.Sqrt(Math.Pow(a.R - b.R, 2) + Math.Pow(a.G - b.G, 2) + Math.Pow(a.B - b.B, 2));

    private static int Spread(Rgb c) => Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B));

    [Fact]
    public void None_returns_null()
    {
        var layout = LayoutCalculator.Calculate(Rect());

        Assert.Null(FacadePalette.Colors(layout, Mode(ColorMode.None)));
        Assert.Null(FacadePalette.Colors(layout, DisplayOptions.Plain));
    }

    [Theory]
    [InlineData(ColorMode.ByFloor)]
    [InlineData(ColorMode.ByUse)]
    [InlineData(ColorMode.BySun)]
    public void Colors_match_the_floors_and_walls_of_the_layout(ColorMode mode)
    {
        var layout = LayoutCalculator.Calculate(Rect(floors: 4) with { Facade = FacadeStyle.Mixed, Use = BuildingUse.Mixed });

        var colors = FacadePalette.Colors(layout, Mode(mode))!;

        Assert.Equal(layout.Floors.Count, colors.Count);
        for (var i = 0; i < colors.Count; i++)
            Assert.Equal(layout.Floors[i].Walls.Count, colors[i].Count);
    }

    [Fact]
    public void By_floor_is_a_smooth_gradient_with_all_walls_of_a_floor_alike()
    {
        var layout = LayoutCalculator.Calculate(Rect(floors: 20));

        var colors = FacadePalette.Colors(layout, Mode(ColorMode.ByFloor))!;

        Assert.All(colors, floor => Assert.Single(floor.Distinct()));
        var floorColors = colors.Select(f => f[0]).ToArray();
        Assert.True(Distance(floorColors[0], floorColors[^1]) > 200);
        for (var i = 1; i < floorColors.Length; i++)
            Assert.True(Distance(floorColors[i - 1], floorColors[i]) < 45, $"jump at floor {i}");
        Assert.All(floorColors, c => Assert.True(Spread(c) >= 90, "colors must be saturated"));
    }

    [Fact]
    public void By_floor_with_one_floor_has_a_color()
    {
        var layout = LayoutCalculator.Calculate(Rect(floors: 1));

        var colors = FacadePalette.Colors(layout, Mode(ColorMode.ByFloor))!;

        Assert.True(Spread(colors[0][0]) >= 90);
    }

    [Fact]
    public void By_use_has_three_clearly_different_colors()
    {
        var uses = new[] { FloorUse.Retail, FloorUse.Office, FloorUse.Residential };

        for (var i = 0; i < 3; i++)
        for (var j = i + 1; j < 3; j++)
            Assert.True(Distance(FacadePalette.UseColor(uses[i]), FacadePalette.UseColor(uses[j])) > 100);
    }

    [Fact]
    public void By_use_colors_every_floor_by_its_use()
    {
        var layout = LayoutCalculator.Calculate(Rect(floors: 5) with { Use = BuildingUse.Mixed });

        var colors = FacadePalette.Colors(layout, Mode(ColorMode.ByUse))!;

        for (var i = 0; i < 5; i++)
            Assert.All(colors[i], c => Assert.Equal(FacadePalette.UseColor(layout.Floors[i].Use), c));
    }

    [Fact]
    public void Sun_scale_goes_blue_green_yellow_red()
    {
        var cold = FacadePalette.SunColor(0);
        var cool = FacadePalette.SunColor(1.0 / 3);
        var warm = FacadePalette.SunColor(2.0 / 3);
        var hot = FacadePalette.SunColor(1);

        Assert.True(cold.B > cold.R && cold.B > cold.G);
        Assert.True(cool.G > cool.R && cool.G > cool.B);
        Assert.True(warm.R > 200 && warm.G > 180 && warm.B < 100); // yellow
        Assert.True(hot.R > hot.G && hot.R > hot.B);
    }

    [Fact]
    public void Sun_scale_is_clamped_and_steps_are_distinct()
    {
        Assert.Equal(FacadePalette.SunColor(0), FacadePalette.SunColor(-3));
        Assert.Equal(FacadePalette.SunColor(1), FacadePalette.SunColor(5));
        Assert.Equal(FacadePalette.SunColor(0), FacadePalette.SunColor(double.NaN));
        for (var i = 1; i <= 8; i++)
            Assert.True(Distance(FacadePalette.SunColor((i - 1) / 8.0), FacadePalette.SunColor(i / 8.0)) > 20);
    }

    [Fact]
    public void By_sun_colors_the_sunniest_wall_hot_and_shaded_walls_cold()
    {
        var layout = LayoutCalculator.Calculate(Rect(30, 18, floors: 1) with { Facade = FacadeStyle.Solid });

        var colors = FacadePalette.Colors(layout, Mode(ColorMode.BySun))![0];

        // south is the sunniest, north gets nothing
        Assert.Equal(FacadePalette.SunColor(1), colors[0]);
        Assert.Equal(FacadePalette.SunColor(0), colors[2]);
        Assert.Equal(colors[1], colors[3]); // east and west are alike
    }

    [Fact]
    public void By_sun_in_polar_night_is_all_cold()
    {
        var layout = LayoutCalculator.Calculate(Rect(floors: 2));

        var colors = FacadePalette.Colors(layout, new DisplayOptions(ColorMode.BySun, 80, new DateOnly(2026, 12, 21)))!;

        Assert.All(colors.SelectMany(f => f), c => Assert.Equal(FacadePalette.SunColor(0), c));
    }

    [Fact]
    public void A_ready_sun_result_gives_the_same_colors()
    {
        var layout = LayoutCalculator.Calculate(UShape() with { Floors = 3 });
        var display = Mode(ColorMode.BySun);

        var sun = SunCalculator.Calculate(layout, display.Latitude, display.Date);

        Assert.Equal(
            FacadePalette.Colors(layout, display)!.SelectMany(f => f),
            FacadePalette.Colors(layout, display, sun)!.SelectMany(f => f));
    }
}
