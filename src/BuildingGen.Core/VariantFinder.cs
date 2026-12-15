namespace BuildingGen.Core;

/// <param name="TargetArea">Wanted total floor area, square meters.</param>
/// <param name="SiteWidth">Plot size along X, meters.</param>
/// <param name="SiteLength">Plot size along Y, meters.</param>
public sealed record VariantRequest(double TargetArea, double SiteWidth, double SiteLength, int MaxFloors, double Latitude);

/// <param name="Title">Why this one was picked, in Ukrainian: "Найкомпактніший", "Найсвітліший", "Найбільше двору".</param>
/// <param name="Coverage">Ground floor area divided by plot area, 0..1.</param>
/// <param name="FacadeRatio">Facade area divided by total floor area. Lower is cheaper to build and heat.</param>
/// <param name="SunHours">Average hours of direct sun on the facade on March 22.</param>
public sealed record Variant(
    string Title,
    BuildingParameters Parameters,
    double TotalArea,
    double Coverage,
    double FacadeRatio,
    double SunHours);

/// <param name="Note">Text for the user in Ukrainian when the target cannot be met, otherwise null.</param>
public sealed record VariantSearchResult(IReadOnlyList<Variant> Variants, string? Note);

public static class VariantFinder
{
    /// <summary>Up to three different buildings that fit the plot and match the area.</summary>
    public static VariantSearchResult Find(VariantRequest request) => throw new NotImplementedException();
}
