using BuildingGen.Core;

namespace BuildingGen.Core.Tests;

public class DrawingFrameTests
{
    public static TheoryData<FootprintShape> Shapes => new(Footprint.All);

    [Theory]
    [MemberData(nameof(Shapes))]
    public void Holds_every_floor_detail_and_axis(FootprintShape shape)
    {
        var p = new BuildingParameters { Shape = shape, Width = 48, Length = 36, WingWidth = 12, Floors = 14, TwistPerFloor = 4, TaperPercent = 20 };
        var layout = LayoutCalculator.Calculate(p);

        var frame = DrawingFrame.For(p, layout);

        var prisms = BuildingDetails.Calculate(p, layout).SelectMany(g => g.Prisms).ToList();
        var points = layout.Floors.SelectMany(f => f.Outline)
            .Concat(prisms.SelectMany(b => b.Outline))
            .Concat(layout.Axes.SelectMany(a => new[] { a.Start, a.End }));
        Assert.All(points, v =>
        {
            Assert.InRange(v.X, frame.Left + 1, frame.Right - 1);
            Assert.InRange(v.Y, frame.South + 1, frame.North - 1);
        });
        Assert.True(frame.Top > prisms.Max(b => b.Top) && frame.Top > layout.Floors[^1].Elevation + layout.Floors[^1].Height);
        Assert.True(frame.Bottom < prisms.Min(b => b.Bottom));
    }

    [Fact]
    public void A_plain_building_without_details_and_site_still_has_a_frame()
    {
        var p = new BuildingParameters { Details = false, Site = false };
        var layout = LayoutCalculator.Calculate(p);

        var frame = DrawingFrame.For(p, layout);

        Assert.True(frame.Left < 0 && frame.South < 0 && frame.Bottom < 0);
        Assert.True(frame.Right > p.Width && frame.North > p.Length && frame.Top > p.Floors * p.FloorHeight);
    }

    [Fact]
    public void The_largest_twisted_building_stays_inside_the_places_of_the_facade_marks()
    {
        var p = new BuildingParameters
        {
            Width = ParameterLimits.MaxSize, Length = ParameterLimits.MaxSize, Floors = ParameterLimits.MaxFloors, TwistPerFloor = 8
        };

        var frame = DrawingFrame.For(p, LayoutCalculator.Calculate(p));

        Assert.True(Math.Min(frame.Left, frame.South) > -DrawingFrame.MarkDistance);
        Assert.True(Math.Max(frame.Right, frame.North) < ParameterLimits.MaxSize + DrawingFrame.MarkDistance);
    }
}
