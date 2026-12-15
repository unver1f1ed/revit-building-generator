using BuildingGen.Core;
using Xunit;

namespace BuildingGen.Core.Tests;

public class DetailTests
{
    private static readonly BuildingParameters Living = Presets.All[1].Parameters;
    private static readonly BuildingParameters Tower = Presets.All[3].Parameters;
    private static readonly BuildingParameters Terraces = Presets.All[4].Parameters;

    private static IReadOnlyList<DetailGroup> Details(BuildingParameters p) =>
        BuildingDetails.Calculate(p, LayoutCalculator.Calculate(p));

    private static double SignedArea(IReadOnlyList<PlanPoint> o) =>
        Enumerable.Range(0, o.Count).Sum(i => o[i].X * o[(i + 1) % o.Count].Y - o[(i + 1) % o.Count].X * o[i].Y) / 2;

    public static TheoryData<int, FacadeStyle, double, double> Cases()
    {
        var data = new TheoryData<int, FacadeStyle, double, double>();
        for (var i = 0; i < Presets.All.Count; i++)
            foreach (var style in Enum.GetValues<FacadeStyle>())
                foreach (var (taper, twist) in new[] { (0.0, 0.0), (45.0, 0.0), (30.0, 8.0) })
                    data.Add(i, style, taper, twist);
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void EveryBodyCanBeBuilt(int preset, FacadeStyle style, double taper, double twist)
    {
        var p = Presets.All[preset].Parameters with { Facade = style, TaperPercent = taper, TwistPerFloor = twist };
        foreach (var prism in Details(p).SelectMany(g => g.Prisms))
        {
            Assert.True(prism.Top - prism.Bottom > 0.01);
            Assert.True(SignedArea(prism.Outline) > 0);
            // Revit refuses edges shorter than about 0.8 mm.
            Assert.All(Enumerable.Range(0, prism.Outline.Count), i =>
            {
                PlanPoint a = prism.Outline[i], b = prism.Outline[(i + 1) % prism.Outline.Count];
                Assert.True(Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2)) > 0.01);
            });
            if (prism.Hole is null)
                continue;
            Assert.Equal(1, prism.TopScale);
            Assert.Equal(prism.Outline.Count, prism.Hole.Count);
            Assert.InRange(SignedArea(prism.Hole), 1e-6, SignedArea(prism.Outline) - 1e-6);
        }
    }

    [Fact]
    public void SwitchesRemoveDetailsAndSurroundings()
    {
        Assert.Empty(Details(Living with { Details = false, Site = false }));
        Assert.All(Details(Living with { Details = false }), g => Assert.Equal(-1, g.Floor));
        Assert.All(Details(Living with { Site = false }), g => Assert.True(g.Floor >= 0));
        Assert.Equal(0, BuildingDetails.GroundLevel(Living with { Details = false }));
    }

    [Fact]
    public void BalconyDoorsAreOnlyOnUpperResidentialFloors()
    {
        static int Doors(FloorPlan f) => f.Walls.Sum(w => w.Openings.Count(o => o.Kind == OpeningKind.BalconyDoor));

        var floors = LayoutCalculator.Calculate(Living).Floors;
        Assert.Equal(0, Doors(floors[0]));
        Assert.All(floors.Skip(1), f => Assert.True(Doors(f) > 0));
        Assert.All(LayoutCalculator.Calculate(Living with { Use = BuildingUse.Office }).Floors, f => Assert.Equal(0, Doors(f)));
        Assert.All(LayoutCalculator.Calculate(Living with { Details = false }).Floors, f => Assert.Equal(0, Doors(f)));
        Assert.All(LayoutCalculator.Calculate(Living with { WindowStep = 2 }).Floors, f => Assert.Equal(0, Doors(f)));
    }

    [Fact]
    public void BalconiesOfAnLShapeDoNotRunIntoTheOtherWing()
    {
        var layout = LayoutCalculator.Calculate(Living);
        var slabs = Details(Living).Where(g => g.Kind == DetailKind.Balconies)
            .SelectMany(g => g.Prisms.Where(b => b.Material == DetailMaterial.Trim));
        // The two outer corners of a balcony slab come first.
        Assert.All(slabs, b => Assert.All(b.Outline.Take(2),
            c => Assert.False(Polygon.ContainsOrTouches(layout.Outline, c, 0.2))));
    }

    [Fact]
    public void LedgesBecomeTerracesAndReplaceBalconies()
    {
        var groups = Details(Terraces);
        var terraces = groups.Where(g => g.Prisms.Any(b => b.Material == DetailMaterial.Deck)).Select(g => g.Floor).ToList();
        Assert.Equal(Terraces.Ledges, terraces.Count);
        Assert.DoesNotContain(groups, g => g.Kind == DetailKind.Balconies && terraces.Contains(g.Floor));
        Assert.DoesNotContain(Details(Tower), g => g.Prisms.Any(b => b.Material == DetailMaterial.Deck));
    }

    [Fact]
    public void OffsetMovesEveryEdgeByTheDistance()
    {
        PlanPoint[] square = [new(0, 0), new(4, 0), new(4, 4), new(0, 4)];
        Assert.Equal(25, SignedArea(BuildingDetails.Offset(square, 0.5)), 6);
        Assert.Equal(9, SignedArea(BuildingDetails.Offset(square, -0.5)), 6);

        // At an inner corner the outline moves into the notch.
        PlanPoint[] l = [new(0, 0), new(6, 0), new(6, 2), new(2, 2), new(2, 6), new(0, 6)];
        var inner = BuildingDetails.Offset(l, 0.5)[3];
        Assert.Equal(2.5, inner.X, 6);
        Assert.Equal(2.5, inner.Y, 6);
    }

    [Fact]
    public void SetbackIsZeroWhenTheUpperFloorSticksOut()
    {
        PlanPoint[] low = [new(0, 0), new(10, 0), new(10, 10), new(0, 10)];
        Assert.Equal(1, BuildingDetails.Setback(low, [new(1, 1), new(8, 1), new(8, 8), new(1, 8)]), 6);
        Assert.Equal(0, BuildingDetails.Setback(low, [new(1, 1), new(11, 1), new(11, 8), new(1, 8)]));
        Assert.Equal(0, BuildingDetails.Setback(low, low));
    }

    [Fact]
    public void RoofEquipmentStandsInsideTheOutline()
    {
        foreach (var preset in Presets.All)
        {
            var outline = LayoutCalculator.Calculate(preset.Parameters).Floors[^1].Outline;
            var (point, free) = BuildingDetails.WidestPlace(outline);
            Assert.True(Polygon.ContainsOrTouches(outline, point, 0));
            Assert.True(free > 2);
        }
    }

    [Fact]
    public void TreesStandAwayFromEveryFloor()
    {
        foreach (var p in new[] { Living, Tower, Terraces })
        {
            var layout = LayoutCalculator.Calculate(p);
            foreach (var tree in Details(p).Where(g => g.Kind == DetailKind.Trees).SelectMany(g => g.Prisms))
                foreach (var corner in tree.Outline)
                    Assert.All(layout.Floors, f => Assert.False(Polygon.ContainsOrTouches(f.Outline, corner, 1)));
        }
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1.5, 1)]
    [InlineData(1.6, 2)]
    [InlineData(24, 16)]
    public void GlassPanelsAreNeverWiderThanTheLimit(double length, int expected) =>
        Assert.Equal(expected, BuildingDetails.PanelCount(length));
}
