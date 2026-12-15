using BuildingGen.Core;
using static BuildingGen.Core.Tests.TestHelpers;

namespace BuildingGen.Core.Tests;

public class ValidationTests
{
    private static IReadOnlyList<string> Errors(BuildingParameters p) => ParameterValidator.Validate(p);

    [Fact]
    public void Defaults_are_valid()
    {
        Assert.Empty(Errors(new BuildingParameters()));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(30, true)]
    [InlineData(0, false)]
    [InlineData(31, false)]
    [InlineData(-3, false)]
    public void Floors_range(int floors, bool valid)
    {
        Assert.Equal(valid, Errors(Rect(floors: floors)).Count == 0);
    }

    [Theory]
    [InlineData(2.7, true)]
    [InlineData(5.0, true)]
    [InlineData(2.69, false)]
    [InlineData(5.01, false)]
    public void Floor_height_range(double height, bool valid)
    {
        Assert.Equal(valid, Errors(Rect(height: height)).Count == 0);
    }

    [Theory]
    [InlineData(10, true)]
    [InlineData(80, true)]
    [InlineData(9.99, false)]
    [InlineData(80.01, false)]
    public void Width_range(double width, bool valid)
    {
        // Step 6 fits every width in this list, so only the width range is under test.
        Assert.Equal(valid, Errors(Rect(w: width, l: 18)).Count == 0);
    }

    [Theory]
    [InlineData(10, true)]
    [InlineData(80, true)]
    [InlineData(9.99, false)]
    [InlineData(80.01, false)]
    public void Length_range(double length, bool valid)
    {
        Assert.Equal(valid, Errors(Rect(w: 30, l: length)).Count == 0);
    }

    [Theory]
    [InlineData(4, true)]
    [InlineData(12, true)]
    [InlineData(3.99, false)]
    [InlineData(12.01, false)]
    public void Grid_step_range_for_both_directions(double step, bool valid)
    {
        Assert.Equal(valid, Errors(Rect(w: 30, l: 30, stepX: step, stepY: 6)).Count == 0);
        Assert.Equal(valid, Errors(Rect(w: 30, l: 30, stepX: 6, stepY: step)).Count == 0);
    }

    [Fact]
    public void Step_equal_to_size_is_allowed()
    {
        Assert.Empty(Errors(Rect(w: 10, l: 10, stepX: 10, stepY: 10)));
    }

    [Fact]
    public void Step_larger_than_width_names_the_parameter()
    {
        var errors = Errors(Rect(w: 10, l: 30, stepX: 12, stepY: 6));

        var message = Assert.Single(errors);
        Assert.Contains("Крок колон по X", message);
        Assert.Contains("ширину", message);
    }

    [Fact]
    public void Step_larger_than_length_names_the_parameter()
    {
        var errors = Errors(Rect(w: 30, l: 10, stepX: 6, stepY: 12));

        var message = Assert.Single(errors);
        Assert.Contains("Крок колон по Y", message);
        Assert.Contains("довжину", message);
    }

    [Fact]
    public void Wing_width_is_ignored_for_rectangle()
    {
        var p = Rect() with { WingWidth = 0 };

        Assert.Empty(Errors(p));
    }

    [Theory]
    [InlineData(3, true)]
    [InlineData(2.99, false)]
    public void L_wing_minimum(double wing, bool valid)
    {
        Assert.Equal(valid, Errors(LShape(wing: wing)).Count == 0);
    }

    [Theory]
    [InlineData(17, true)] // length 18 minus 1 m
    [InlineData(17.01, false)]
    public void L_wing_must_leave_one_meter_against_length(double wing, bool valid)
    {
        Assert.Equal(valid, Errors(LShape(w: 30, l: 18, wing: wing)).Count == 0);
    }

    [Theory]
    [InlineData(17, true)] // width 18 minus 1 m
    [InlineData(17.01, false)]
    public void L_wing_must_leave_one_meter_against_width(double wing, bool valid)
    {
        Assert.Equal(valid, Errors(LShape(w: 18, l: 30, wing: wing)).Count == 0);
    }

    [Theory]
    [InlineData(3, true)]
    [InlineData(2.99, false)]
    public void U_wing_minimum(double wing, bool valid)
    {
        Assert.Equal(valid, Errors(UShape(wing: wing)).Count == 0);
    }

    [Theory]
    [InlineData(14.5, true)] // (30 - 1) / 2
    [InlineData(14.51, false)]
    public void U_gap_between_wings_is_at_least_one_meter(double wing, bool valid)
    {
        Assert.Equal(valid, Errors(UShape(w: 30, l: 40, wing: wing)).Count == 0);
    }

    [Theory]
    [InlineData(9, true)] // length 10 minus 1 m
    [InlineData(9.01, false)]
    public void U_base_leaves_at_least_one_meter_of_depth(double wing, bool valid)
    {
        Assert.Equal(valid, Errors(UShape(w: 80, l: 10, wing: wing)).Count == 0);
    }

    [Fact]
    public void Wing_message_names_the_wing_and_the_limit()
    {
        var message = Assert.Single(Errors(LShape(w: 30, l: 18, wing: 20)));

        Assert.Contains("Ширина крила", message);
        Assert.Contains("17", message);
    }

    [Fact]
    public void Range_messages_name_the_parameter_and_the_range()
    {
        var message = Assert.Single(Errors(Rect(height: 9)));

        Assert.Contains("Висота поверху", message);
        Assert.Contains("2,7", message);
        Assert.Contains("5", message);
    }

    [Fact]
    public void All_errors_are_reported_together()
    {
        var p = new BuildingParameters { Floors = 0, FloorHeight = 1, Width = 1, Length = 100, GridStepX = 1, GridStepY = 20 };

        Assert.True(Errors(p).Count >= 6);
    }

    public static TheoryData<string> NonFiniteFields() => new() { "height", "width", "length", "stepX", "stepY", "wing" };

    [Theory]
    [MemberData(nameof(NonFiniteFields))]
    public void NaN_and_infinity_are_errors(string field)
    {
        foreach (var bad in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
        {
            var p = new BuildingParameters { Shape = FootprintShape.L };
            p = field switch
            {
                "height" => p with { FloorHeight = bad },
                "width" => p with { Width = bad },
                "length" => p with { Length = bad },
                "stepX" => p with { GridStepX = bad },
                "stepY" => p with { GridStepY = bad },
                _ => p with { WingWidth = bad },
            };

            Assert.NotEmpty(Errors(p));
        }
    }

    [Fact]
    public void NaN_message_asks_for_a_number_and_names_the_field()
    {
        var message = Assert.Single(Errors(Rect(w: double.NaN)));

        Assert.Contains("Ширина", message);
        Assert.Contains("число", message);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(60, true)]
    [InlineData(-0.1, false)]
    [InlineData(60.1, false)]
    public void Taper_range(double taper, bool valid)
    {
        Assert.Equal(valid, Errors(Rect(w: 40, l: 40) with { TaperPercent = taper }).Count == 0);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(5, true)]
    [InlineData(-1, false)]
    [InlineData(6, false)]
    public void Ledges_range(int ledges, bool valid)
    {
        Assert.Equal(valid, Errors(Rect() with { Ledges = ledges }).Count == 0);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(8, true)]
    [InlineData(-0.1, false)]
    [InlineData(8.1, false)]
    public void Twist_range(double twist, bool valid)
    {
        Assert.Equal(valid, Errors(Rect() with { TwistPerFloor = twist }).Count == 0);
    }

    [Theory]
    [InlineData(1.5, true)]
    [InlineData(6, true)]
    [InlineData(1.49, false)]
    [InlineData(6.01, false)]
    public void Window_step_range_when_windows_are_used(double step, bool valid)
    {
        Assert.Equal(valid, Errors(Rect() with { Facade = FacadeStyle.Windows, WindowStep = step }).Count == 0);
        Assert.Equal(valid, Errors(Rect() with { Facade = FacadeStyle.Mixed, WindowStep = step }).Count == 0);
    }

    [Theory]
    [InlineData(FacadeStyle.Solid)]
    [InlineData(FacadeStyle.Glass)]
    public void Window_step_is_ignored_without_windows(FacadeStyle style)
    {
        Assert.Empty(Errors(Rect() with { Facade = style, WindowStep = 0 }));
    }

    [Fact]
    public void Top_floor_of_a_rectangle_must_stay_two_meters_wide()
    {
        // 10 x 80 with 60 % taper: the top is 4 m wide, fine. With 5 % of 10 it would not be.
        Assert.Empty(Errors(Rect(w: 10, l: 80, stepX: 10) with { TaperPercent = 60, Floors = 5 }));
        // wing 3 m, top 0.4: 1.2 m, too narrow
        var message = Assert.Single(Errors(LShape(wing: 3) with { TaperPercent = 60, Floors = 5 }));
        Assert.Contains("Верхній поверх", message);
    }

    [Fact]
    public void Top_width_limit_is_exact_for_the_wing()
    {
        // wing 5, scale 0.6 gives exactly 3 m: fine. wing 3, scale 0.6 gives 1.8 m: too narrow.
        Assert.Empty(Errors(LShape(wing: 5) with { TaperPercent = 40, Floors = 5 }));
        Assert.Single(Errors(LShape(wing: 3) with { TaperPercent = 40, Floors = 5 }));
        // exactly 2 m: wing 4 at 50 %
        Assert.Empty(Errors(LShape(wing: 4) with { TaperPercent = 50, Floors = 5 }));
    }

    [Fact]
    public void Top_width_uses_the_ledge_scale_and_ignores_taper_with_one_floor()
    {
        Assert.Single(Errors(LShape(wing: 3) with { TaperPercent = 60, Floors = 4, Ledges = 1 }));
        Assert.Empty(Errors(LShape(wing: 3) with { TaperPercent = 60, Floors = 1 }));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void New_fields_reject_non_finite_numbers(double bad)
    {
        Assert.NotEmpty(Errors(Rect() with { TaperPercent = bad }));
        Assert.NotEmpty(Errors(Rect() with { TwistPerFloor = bad }));
        Assert.NotEmpty(Errors(Rect() with { WindowStep = bad }));
    }

    [Fact]
    public void Unknown_enum_values_are_errors()
    {
        Assert.NotEmpty(Errors(Rect() with { Facade = (FacadeStyle)99 }));
        Assert.NotEmpty(Errors(Rect() with { Use = (BuildingUse)99 }));
    }

    [Fact]
    public void New_field_messages_name_the_parameter()
    {
        Assert.Contains("Звуження", Assert.Single(Errors(Rect() with { TaperPercent = 70 })));
        Assert.Contains("Уступи", Assert.Single(Errors(Rect() with { Ledges = 9 })));
        Assert.Contains("Поворот поверху", Assert.Single(Errors(Rect() with { TwistPerFloor = 20 })));
        Assert.Contains("Крок вікон", Assert.Single(Errors(Rect() with { WindowStep = 9 })));
    }
}
