using System.ComponentModel.DataAnnotations;

namespace Firefly.Api.Models.Dto.Trips;

public class RoutePreviewRequestDto
{
    [Required, MaxLength(50)]
    public List<TripStopInputDto> Stops { get; set; } = new();
}

public record RouteGeometryDto(string Type, double[][][] Coordinates);

public record RouteLegDto(
    int FromStopIndex,
    int ToStopIndex,
    string TransportModeCode,
    double DistanceMeters,
    int? DurationSeconds,
    RouteGeometryDto Geometry);

public record RouteStopDto(int OrderIndex, string? CountryCode, string? CountryName,
    double DistanceFromPreviousMeters, int? DurationFromPreviousSeconds);

public class RoutePreviewDto
{
    public double TotalDistanceMeters { get; init; }
    public int? TotalDurationSeconds { get; init; }
    public string? RouteGeometry { get; init; }
    public List<RouteStopDto> Stops { get; init; } = new();
    public List<RouteLegDto> Legs { get; init; } = new();
    public List<TripCountryDto> Countries { get; init; } = new();
    public List<string> Warnings { get; init; } = new();
    public string Attribution => RoutingAttribution.Text;
}

public static class RoutingAttribution
{
    public const string Text = "Powered by Geoapify (https://www.geoapify.com/) | © OpenStreetMap contributors (https://www.openstreetmap.org/copyright) | Made with Natural Earth (https://www.naturalearthdata.com/)";
}

public record PlaceSuggestionDto(string Name, string Formatted, double Latitude, double Longitude,
    string CountryCode, string CountryName, string? ExternalPlaceId);

public record PlaceSearchDto(List<PlaceSuggestionDto> Places)
{
    public string Attribution => RoutingAttribution.Text;
}
