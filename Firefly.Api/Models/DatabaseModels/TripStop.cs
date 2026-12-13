using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Firefly.Api.Models.DatabaseModels;

[Table("TripStops")]
public class TripStop
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required]
    public Guid TripId { get; set; }

    [ForeignKey(nameof(TripId))]
    public Trip Trip { get; set; } = null!;

    public int OrderIndex { get; set; }

    [Required]
    [MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(1000)]
    public string? Description { get; set; }

    [MaxLength(250)]
    public string? LocationName { get; set; }

    // Współrzędne WGS84 
    public double Latitude { get; set; }

    public double Longitude { get; set; }

    // ISO 3166-1 alpha-2 (np. "PL", "DE", "IT")
    [MaxLength(2)]
    public string? CountryCode { get; set; }

    [MaxLength(100)]
    public string? CountryName { get; set; }

    [MaxLength(200)]
    public string? ExternalPlaceId { get; set; }

    public DateTime? ArrivalDate { get; set; }

    public DateTime? DepartureDate { get; set; }

    // Środek transportu 
    public Guid? TransportModeId { get; set; }

    [ForeignKey(nameof(TransportModeId))]
    public TransportMode? TransportMode { get; set; }

    // Metryki odcinka od poprzedniego punktu
    public double? DistanceFromPreviousMeters { get; set; }

    public int? DurationFromPreviousSeconds { get; set; }
}