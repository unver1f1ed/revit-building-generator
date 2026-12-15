using BuildingGen.Core;
using static BuildingGen.Core.Tests.TestHelpers;

namespace BuildingGen.Core.Tests;

public class FootprintTests
{
    private static readonly (double W, double L, double Wing)[] Sizes =
        [(30, 18, 6), (48, 36, 12), (80, 80, 25), (12, 10, 3.5), (11, 60, 3), (80, 10, 4), (24, 24, 8)];

    /// <summary>Every shape in every size that the validator accepts.</summary>
    public static TheoryData<FootprintShape, double, double, double> Cases()
    {
        var data = new TheoryData<FootprintShape, double, double, double>();
        foreach (var shape in Footprint.All)
            foreach (var (w, l, wing) in Sizes)
                if (ParameterValidator.Validate(Make(shape, w, l, wing)).Count == 0)
                    data.Add(shape, w, l, wing);
        return data;
    }

    private static BuildingParameters Make(FootprintShape shape, double w, double l, double wing) =>
        new() { Shape = shape, Width = w, Length = l, WingWidth = wing, GridStepX = 6, GridStepY = 6, Floors = 4 };

    private static double Length(PlanPoint a, PlanPoint b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    [Fact]
    public void Every_shape_is_covered_by_several_sizes()
    {
        var shapes = Sizes.SelectMany(s => Footprint.All.Where(f => ParameterValidator.Validate(Make(f, s.W, s.L, s.Wing)).Count == 0));
        Assert.All(Footprint.All, f => Assert.True(shapes.Count(x => x == f) >= 4));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Outline_fits_the_size_and_matches_the_area(FootprintShape shape, double w, double l, double wing)
    {
        var p = Make(shape, w, l, wing);
        var o = Footprint.Outline(p);

        Assert.Equal(Footprint.Area(p), SignedArea(o), 6);
        // Flat parts of the round shape do not always touch the bounding rectangle, above all next to the entrance.
        var gap = shape == FootprintShape.Round ? 0.08 : 0;
        Assert.InRange(o.Min(v => v.X), 0, w * gap);
        Assert.InRange(o.Max(v => v.X), w * (1 - gap), w);
        Assert.InRange(o.Min(v => v.Y), 0, l * gap);
        Assert.InRange(o.Max(v => v.Y), l * (1 - gap), l);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Entrance_is_the_first_edge_and_faces_south(FootprintShape shape, double w, double l, double wing)
    {
        var o = Footprint.Outline(Make(shape, w, l, wing));

        Assert.Equal(o[0].Y, o[1].Y, 9);
        // The porch is 3.6 m wide.
        Assert.True(o[1].X - o[0].X >= 4 - 1e-9);
        Assert.All(Enumerable.Range(0, o.Length), i => Assert.True(Length(o[i], o[(i + 1) % o.Length]) >= 0.99));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Triangles_and_details_work_for_every_shape(FootprintShape shape, double w, double l, double wing)
    {
        foreach (var style in Enum.GetValues<FacadeStyle>())
            foreach (var (ledges, twist) in new[] { (0, 0.0), (2, 0.0), (0, 5.0) })
            {
                var p = Make(shape, w, l, wing) with
                {
                    Facade = style, Ledges = ledges, TwistPerFloor = twist, TaperPercent = 20, Use = BuildingUse.Residential
                };
                var layout = LayoutCalculator.Calculate(p);
                foreach (var floor in layout.Floors)
                {
                    var t = Triangulation.Triangulate(floor.Outline);
                    Assert.Equal((floor.Outline.Count - 2) * 3, t.Count);
                    Assert.Equal(floor.Area, SignedArea(floor.Outline), 5);
                }
                foreach (var prism in BuildingDetails.Calculate(p, layout).SelectMany(g => g.Prisms))
                {
                    Assert.True(SignedArea(prism.Outline) > 0);
                    Assert.All(Enumerable.Range(0, prism.Outline.Count),
                        i => Assert.True(Length(prism.Outline[i], prism.Outline[(i + 1) % prism.Outline.Count]) > 0.01));
                    if (prism.Hole is not null)
                        Assert.InRange(SignedArea(prism.Hole), 1e-6, SignedArea(prism.Outline) - 1e-6);
                }
            }
    }

    [Fact]
    public void Round_shape_is_symmetric_and_has_walls_wide_enough_for_windows()
    {
        foreach (var (w, l) in new[] { (30.0, 30.0), (60.0, 24.0), (10.0, 10.0), (80.0, 80.0) })
        {
            var o = Footprint.Outline(Make(FootprintShape.Round, w, l, 6));
            Assert.InRange(o.Length, 9, 29);
            Assert.All(o, v => Assert.Contains(o, m => Math.Abs(m.X - (w - v.X)) < 1e-9 && Math.Abs(m.Y - v.Y) < 1e-9));
            Assert.All(Enumerable.Range(0, o.Length), i => Assert.True(Length(o[i], o[(i + 1) % o.Length]) > 2));
        }
    }

    [Fact]
    public void Small_H_gets_a_clear_message()
    {
        var errors = ParameterValidator.Validate(Make(FootprintShape.H, 10, 20, 3));
        Assert.Contains(errors, e => e.Contains("не вміщається"));
    }

    [Fact]
    public void Wing_range_is_exactly_what_the_validator_accepts()
    {
        foreach (var shape in Footprint.All.Where(Footprint.HasWings))
        {
            var (min, max) = Footprint.WingRange(shape, 40, 30);
            Assert.Empty(ParameterValidator.Validate(Make(shape, 40, 30, min)));
            Assert.Empty(ParameterValidator.Validate(Make(shape, 40, 30, max)));
            Assert.NotEmpty(ParameterValidator.Validate(Make(shape, 40, 30, min - 0.1)));
            Assert.NotEmpty(ParameterValidator.Validate(Make(shape, 40, 30, max + 0.1)));
        }
    }
}
