namespace Firefly.Api.Models.Dto.Trips;

public class TripDetailsDto
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    public double? TotalDistanceMeters { get; set; }
    public double? TotalDistanceKm => TotalDistanceMeters.HasValue
        ? Math.Round(TotalDistanceMeters.Value / 1000.0, 2)
        : null;
    public int? TotalDurationSeconds { get; set; }
    public string? RouteGeometry { get; set; }
    public string RoutingAttribution => global::Firefly.Api.Models.Dto.Trips.RoutingAttribution.Text;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public List<TripStopDto> Stops { get; set; } = new();
    public List<TripCountryDto> Countries { get; set; } = new();
}
