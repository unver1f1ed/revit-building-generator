using System.Diagnostics;
using BuildingGen.Core;
using static BuildingGen.Core.Tests.TestHelpers;

namespace BuildingGen.Core.Tests;

public class VariantTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static VariantRequest Request(double target = 6000, double w = 60, double l = 48, int floors = 12) =>
        new(target, w, l, floors, 50.45);

    private static readonly string[] Titles = ["Найкомпактніший", "Найсвітліший", "Найбільше двору",
        "Найсвітліша T-подібна", "Найсвітліша H-подібна", "Найсвітліший хрест", "Найсвітліша Z-подібна"];

    private static VariantRequest[] Requests =>
    [
        Request(), Request(2500, 40, 30, 6), Request(12000, 80, 80, 30), Request(900, 30, 30, 3),
        Request(20000, 70, 60, 30), Request(3000, 36, 60, 8), Request(5000, 80, 24, 10),
    ];

    private static bool PlansDiffer(Variant a, Variant b)
    {
        var p = a.Parameters;
        var q = b.Parameters;
        return p.Shape != q.Shape
               || (Footprint.HasWings(p.Shape) && p.WingWidth != q.WingWidth)
               || Math.Abs(p.Width - q.Width) + Math.Abs(p.Length - q.Length) >= 12;
    }

    [Fact]
    public void Gives_all_variants_with_the_expected_titles_for_a_roomy_plot()
    {
        foreach (var other in Requests.Append(Request(10000, 50, 40, 12)).Append(Request(3000, 40, 30, 8)))
            foreach (var v in VariantFinder.Find(other).Variants)
                output.WriteLine($"{other.TargetArea} on {other.SiteWidth}x{other.SiteLength}: {v.Title} {v.Parameters.Shape} " +
                                 $"{v.Parameters.Width}x{v.Parameters.Length} floors {v.Parameters.Floors} cov {v.Coverage:0.00} " +
                                 $"envelope {v.EnvelopeRatio:0.00} daylit {v.DaylitShare:0.00} sun {v.SunHours:0.0}");
        var result = VariantFinder.Find(Request());

        Assert.Null(result.Note);
        Assert.Equal(Titles, result.Variants.Select(v => v.Title));
        foreach (var v in result.Variants)
            output.WriteLine($"{v.Title}: {v.Parameters.Shape} {v.Parameters.Width}x{v.Parameters.Length} wing {v.Parameters.WingWidth} " +
                             $"floors {v.Parameters.Floors} area {v.TotalArea} cov {v.Coverage:0.00} envelope {v.EnvelopeRatio:0.00} daylit {v.DaylitShare:0.00} sun {v.SunHours:0.0}");
    }

    [Fact]
    public void Every_variant_respects_the_limits_the_plot_and_the_tolerance()
    {
        foreach (var request in Requests)
        {
            var result = VariantFinder.Find(request);

            Assert.NotEmpty(result.Variants);
            foreach (var v in result.Variants)
            {
                var p = v.Parameters;
                Assert.Empty(ParameterValidator.Validate(p));
                Assert.InRange(p.Floors, 1, Math.Min(request.MaxFloors, ParameterLimits.MaxFloors));
                Assert.True(p.Width <= request.SiteWidth && p.Length <= request.SiteLength);
                Assert.Equal(0, p.Width % 6);
                Assert.Equal(0, p.Length % 6);
                Assert.Equal(3, p.FloorHeight);
                Assert.Equal(FacadeStyle.Windows, p.Facade);
                Assert.Equal(BuildingUse.Office, p.Use);
                Assert.Equal((0.0, 0, 0.0), (p.TaperPercent, p.Ledges, p.TwistPerFloor));
                if (result.Note is null)
                    Assert.InRange(v.TotalArea, request.TargetArea * 0.95 - 1e-6, request.TargetArea * 1.05 + 1e-6);
            }
        }
    }

    [Fact]
    public void Variant_numbers_agree_with_the_real_layout()
    {
        foreach (var request in Requests)
        foreach (var variant in VariantFinder.Find(request).Variants)
        {
            var layout = LayoutCalculator.Calculate(variant.Parameters);

            Assert.Equal(layout.TotalArea, variant.TotalArea, 6);
            Assert.Equal(layout.FloorArea / (request.SiteWidth * request.SiteLength), variant.Coverage, 9);
            var facade = layout.Floors.Sum(f => f.Walls.Sum(w =>
                Math.Sqrt(Math.Pow(w.End.X - w.Start.X, 2) + Math.Pow(w.End.Y - w.Start.Y, 2)) * f.Height));
            Assert.Equal((facade + 2 * layout.FloorArea) / layout.TotalArea, variant.EnvelopeRatio, 9);
            Assert.Equal(SampledDaylitShare(layout), variant.DaylitShare, 0.03);
        }
    }

    /// <summary>
    /// Share of grid points inside the outline that are within 6 m of a wall. Straight corners: measured along X or Y,
    /// slanted walls: the shortest distance.
    /// </summary>
    private static double SampledDaylitShare(BuildingLayout layout)
    {
        var o = layout.Outline;
        var slanted = o.Zip(o.Skip(1)).Any(e => Math.Abs(e.First.X - e.Second.X) > 1e-6 && Math.Abs(e.First.Y - e.Second.Y) > 1e-6);
        double ToWall(double x, double y) => o.Select((a, i) =>
        {
            var b = o[(i + 1) % o.Count];
            double dx = b.X - a.X, dy = b.Y - a.Y;
            var k = Math.Clamp(((x - a.X) * dx + (y - a.Y) * dy) / (dx * dx + dy * dy), 0, 1);
            return Math.Sqrt(Math.Pow(x - a.X - k * dx, 2) + Math.Pow(y - a.Y - k * dy, 2));
        }).Min();

        bool Inside(double x, double y)
        {
            var inside = false;
            for (int i = 0, j = o.Count - 1; i < o.Count; j = i++)
                if (o[i].Y > y != o[j].Y > y && x < (o[j].X - o[i].X) * (y - o[i].Y) / (o[j].Y - o[i].Y) + o[i].X)
                    inside = !inside;
            return inside;
        }

        int total = 0, lit = 0;
        for (var x = 0.25; x < o.Max(p => p.X); x += 0.5)
        for (var y = 0.25; y < o.Max(p => p.Y); y += 0.5)
        {
            if (!Inside(x, y))
                continue;
            total++;
            double[] shifts = [-6, 0, 6];
            if (slanted ? ToWall(x, y) <= 6 : shifts.Any(dx => shifts.Any(dy => !Inside(x + dx, y + dy))))
                lit++;
        }
        return (double)lit / total;
    }

    [Fact]
    public void Sun_hours_are_close_to_the_full_calculation()
    {
        foreach (var variant in VariantFinder.Find(Request()).Variants)
        {
            var layout = LayoutCalculator.Calculate(variant.Parameters);
            var full = SunCalculator.Calculate(layout, 50.45, new DateOnly(2026, 3, 22)).AverageHours;

            Assert.InRange(variant.SunHours, full - 1.5, full + 1.5);
        }
    }

    [Fact]
    public void Variants_have_different_titles_and_clearly_different_parameters()
    {
        foreach (var request in Requests)
        {
            var variants = VariantFinder.Find(request).Variants;

            Assert.Equal(variants.Count, variants.Select(v => v.Title).Distinct().Count());
            for (var i = 0; i < variants.Count; i++)
            for (var j = i + 1; j < variants.Count; j++)
                Assert.True(PlansDiffer(variants[i], variants[j]), $"{variants[i].Title} and {variants[j].Title} are alike");
        }
    }

    [Fact]
    public void Each_title_is_true_among_the_variants()
    {
        foreach (var request in new[] { Request(), Request(10000, 50, 40, 12) })
        {
            var variants = VariantFinder.Find(request).Variants;

            var compact = variants.Single(v => v.Title == "Найкомпактніший");
            var yard = variants.Single(v => v.Title == "Найбільше двору");
            var sunny = variants.Single(v => v.Title == "Найсвітліший");

            Assert.True(compact.EnvelopeRatio <= Math.Min(sunny.EnvelopeRatio, yard.EnvelopeRatio) + 1e-9);
            Assert.True(sunny.DaylitShare >= compact.DaylitShare - 1e-9);
            Assert.True(yard.Coverage <= Math.Min(compact.Coverage, sunny.Coverage) + 1e-9);
        }
    }

    [Fact]
    public void Several_shapes_appear_when_scores_are_close()
    {
        var shapes = VariantFinder.Find(Request()).Variants.Select(v => v.Parameters.Shape).Distinct().Count();

        Assert.True(shapes >= 2, $"only {shapes} shape(s)");
    }

    [Fact]
    public void New_shapes_are_suggested()
    {
        var shapes = Requests.SelectMany(r => VariantFinder.Find(r).Variants).Select(v => v.Parameters.Shape).ToHashSet();

        Assert.Equal(Footprint.All.Where(s => s != FootprintShape.U).Order(), shapes.Where(s => s != FootprintShape.U).Order());
    }

    [Fact]
    public void Complex_shapes_come_after_the_main_variants_with_their_own_titles()
    {
        foreach (var request in Requests)
        {
            var variants = VariantFinder.Find(request).Variants;
            var complex = variants.Where(v => v.Title.StartsWith("Найсвітліша ") || v.Title.StartsWith("Найсвітліший ")).ToList();

            Assert.Equal(variants.TakeLast(complex.Count), complex);
            Assert.Equal(complex.Count, complex.Select(v => v.Parameters.Shape).Distinct().Count());
            Assert.All(complex, v => Assert.EndsWith(Footprint.Title(v.Parameters.Shape), v.Title, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void Wings_are_twelve_or_eighteen_meters()
    {
        foreach (var request in Requests)
            foreach (var v in VariantFinder.Find(request).Variants.Where(v => Footprint.HasWings(v.Parameters.Shape)))
                Assert.Contains(v.Parameters.WingWidth, new[] { 12.0, 18.0 });
    }

    [Fact]
    public void Max_floors_is_a_hard_limit()
    {
        var result = VariantFinder.Find(Request(target: 6000, w: 60, l: 48, floors: 3));

        Assert.All(result.Variants, v => Assert.True(v.Parameters.Floors <= 3));
    }

    [Fact]
    public void A_target_that_cannot_be_met_gives_the_closest_variants_and_a_note()
    {
        var result = VariantFinder.Find(Request(target: 1_000_000, w: 30, l: 30, floors: 5));

        Assert.NotEmpty(result.Variants);
        Assert.False(string.IsNullOrWhiteSpace(result.Note));
        Assert.Contains("Збільш", result.Note);
        Assert.Equal(result.Variants.Count, result.Variants.Select(v => v.Title).Distinct().Count());
        // the closest has the largest possible area: 5 floors of the biggest plan
        Assert.Equal(result.Variants.Max(v => v.TotalArea), result.Variants[0].TotalArea);
        Assert.All(result.Variants, v => Assert.Empty(ParameterValidator.Validate(v.Parameters)));
    }

    [Fact]
    public void A_target_far_below_the_smallest_building_also_gives_the_closest()
    {
        var result = VariantFinder.Find(Request(target: 50, w: 60, l: 48, floors: 5));

        Assert.NotEmpty(result.Variants);
        Assert.NotNull(result.Note);
        Assert.Equal(144, result.Variants[0].TotalArea); // 12 x 12, one floor
    }

    [Fact]
    public void The_tolerance_is_five_percent_inclusive()
    {
        // 12 x 12 m only: one floor is 144 m2, two floors 288 m2.
        var exact = VariantFinder.Find(new VariantRequest(288, 12, 12, 2, 50.45));
        var at5 = VariantFinder.Find(new VariantRequest(288 / 1.05, 12, 12, 2, 50.45));
        var over5 = VariantFinder.Find(new VariantRequest(288 / 1.0501, 12, 12, 2, 50.45));

        Assert.Null(exact.Note);
        Assert.Null(at5.Note);
        Assert.NotNull(over5.Note);
        Assert.Equal(288, over5.Variants[0].TotalArea);
    }

    [Fact]
    public void A_small_plot_gives_fewer_than_three_variants()
    {
        var result = VariantFinder.Find(new VariantRequest(144 * 4, 12, 12, 8, 50.45));

        Assert.Single(result.Variants);
        Assert.Equal(576, result.Variants[0].TotalArea);
    }

    [Theory]
    [InlineData(double.NaN, 40, 40, 5, 50)]
    [InlineData(double.PositiveInfinity, 40, 40, 5, 50)]
    [InlineData(0, 40, 40, 5, 50)]
    [InlineData(-100, 40, 40, 5, 50)]
    [InlineData(3000, double.NaN, 40, 5, 50)]
    [InlineData(3000, 40, double.PositiveInfinity, 5, 50)]
    [InlineData(3000, 0, 40, 5, 50)]
    [InlineData(3000, 40, -5, 5, 50)]
    [InlineData(3000, 9.9, 40, 5, 50)]
    [InlineData(3000, 40, 9.9, 5, 50)]
    [InlineData(3000, 40, 40, 0, 50)]
    [InlineData(3000, 40, 40, -2, 50)]
    [InlineData(3000, 40, 40, 5, double.NaN)]
    [InlineData(3000, 40, 40, 5, 120)]
    public void Bad_input_gives_an_empty_list_and_a_note_and_never_throws(double target, double w, double l, int floors, double lat)
    {
        var result = VariantFinder.Find(new VariantRequest(target, w, l, floors, lat));

        Assert.Empty(result.Variants);
        Assert.False(string.IsNullOrWhiteSpace(result.Note));
    }

    [Fact]
    public void A_plot_smaller_than_one_bay_building_gives_a_note()
    {
        var result = VariantFinder.Find(new VariantRequest(3000, 11, 40, 5, 50.45));

        Assert.Empty(result.Variants);
        Assert.NotNull(result.Note);
    }

    [Fact]
    public void Find_is_fast_for_the_largest_search()
    {
        var request = Request(target: 20000, w: 80, l: 80, floors: 30);
        VariantFinder.Find(request); // warm up

        var worst = 0L;
        foreach (var r in Requests.Append(request).Append(Request(20000, 120, 120, 30)))
        {
            var watch = Stopwatch.StartNew();
            VariantFinder.Find(r);
            worst = Math.Max(worst, watch.ElapsedMilliseconds);
        }

        output.WriteLine($"slowest Find: {worst} ms");
        Assert.True(worst < 1000, $"took {worst} ms");
    }

    [Fact]
    public void Result_is_the_same_on_every_call()
    {
        var a = VariantFinder.Find(Request());
        var b = VariantFinder.Find(Request());

        Assert.Equal(a.Variants.Select(v => v.Parameters), b.Variants.Select(v => v.Parameters));
    }

    [Fact]
    public void Note_text_has_no_long_dash()
    {
        var notes = new[]
        {
            VariantFinder.Find(Request(1_000_000)).Note,
            VariantFinder.Find(Request(double.NaN)).Note,
            VariantFinder.Find(new VariantRequest(3000, 5, 5, 5, 50)).Note,
        };

        Assert.All(notes, n => Assert.DoesNotContain('—', n!));
    }
}
