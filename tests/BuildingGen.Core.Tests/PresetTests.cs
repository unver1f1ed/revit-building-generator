using BuildingGen.Core;

namespace BuildingGen.Core.Tests;

public class PresetTests
{
    [Fact]
    public void Presets_have_the_expected_names()
    {
        Assert.Equal(
            [
                "Офіс 6 поверхів", "Житловий L 9 поверхів", "Склад 1 поверх, крок 12 м",
                "Скручена вежа 20 поверхів", "Вежа з терасами", "Кругла вежа 16 поверхів"
            ],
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

    [Fact]
    public void Old_presets_have_a_fitting_facade_and_use()
    {
        var office = Presets.All[0].Parameters;
        var residential = Presets.All[1].Parameters;
        var warehouse = Presets.All[2].Parameters;

        Assert.Equal((FacadeStyle.Mixed, BuildingUse.Office), (office.Facade, office.Use));
        Assert.Equal((FacadeStyle.Windows, BuildingUse.Residential), (residential.Facade, residential.Use));
        Assert.Equal(FacadeStyle.Solid, warehouse.Facade);
        Assert.All(new[] { office, residential, warehouse }, p => Assert.Equal((0.0, 0, 0.0), (p.TaperPercent, p.Ledges, p.TwistPerFloor)));
    }

    [Fact]
    public void Tower_presets_show_the_new_features()
    {
        var twisted = Presets.All[3].Parameters;
        var terraces = Presets.All[4].Parameters;

        Assert.True(twisted.TwistPerFloor > 0 && twisted.TaperPercent > 0 && twisted.Floors >= 20);
        Assert.Equal(FacadeStyle.Glass, twisted.Facade);
        Assert.True(terraces.Ledges > 0 && terraces.TaperPercent > 0);

        var layout = LayoutCalculator.Calculate(terraces);
        var scales = layout.Floors.Select(f => f.Area).Distinct().Count();
        Assert.Equal(terraces.Ledges + 1, scales);
        Assert.True(LayoutCalculator.Calculate(twisted).Floors[^1].Columns.Count > 0);
    }

    [Fact]
    public void Preset_names_are_unique()
    {
        Assert.Equal(Presets.All.Count, Presets.All.Select(p => p.Name).Distinct().Count());
    }
}
