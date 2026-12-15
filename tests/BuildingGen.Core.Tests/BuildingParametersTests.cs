using BuildingGen.Core;

namespace BuildingGen.Core.Tests;

public class BuildingParametersTests
{
    [Fact]
    public void Defaults_describe_the_reference_building()
    {
        var p = new BuildingParameters();

        Assert.Equal((5, 30.0, 18.0, 6.0, 6.0), (p.Floors, p.Width, p.Length, p.GridStepX, p.GridStepY));
        Assert.Equal(FootprintShape.Rectangle, p.Shape);
    }
}
