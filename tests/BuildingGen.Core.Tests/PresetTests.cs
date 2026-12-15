using BuildingGen.Core;

namespace BuildingGen.Core.Tests;

public class PresetTests
{
    [Fact]
    public void Presets_have_the_expected_names()
    {
        Assert.Equal(
            ["Офіс 6 поверхів", "Житловий L 9 поверхів", "Склад 1 поверх, крок 12 м"],
            Presets.All.Select(p => p.Name));
    }

    [Fact]
    public void Every_preset_is_valid_and_calculates()
    {
        foreach (var preset in Presets.All)
        {
            Assert.Empty(ParameterValidator.Validate(preset.Parameters));
            var layout = LayoutCalculator.Calculate(preset.Parameters);
            Assert.NotEmpty(layout.Columns);
        }
    }

    [Fact]
    public void Presets_match_their_descriptions()
    {
        var office = Presets.All[0].Parameters;
        var residential = Presets.All[1].Parameters;
        var warehouse = Presets.All[2].Parameters;

        Assert.Equal((6, FootprintShape.Rectangle), (office.Floors, office.Shape));
        Assert.Equal((9, FootprintShape.L), (residential.Floors, residential.Shape));
        Assert.Equal((1, 12.0, 12.0), (warehouse.Floors, warehouse.GridStepX, warehouse.GridStepY));
    }
}
