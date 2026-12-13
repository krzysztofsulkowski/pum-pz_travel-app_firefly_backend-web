using System.ComponentModel.DataAnnotations;

namespace Firefly.Api.Models.Dto.Trips;

public class TripStopDto
{
    public Guid Id { get; set; }
    public int OrderIndex { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? LocationName { get; set; }
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public string? CountryCode { get; set; }
    public string? CountryName { get; set; }
    public string? ExternalPlaceId { get; set; }
    public DateTime? ArrivalDate { get; set; }
    public DateTime? DepartureDate { get; set; }
    public Guid? TransportModeId { get; set; }
    public string? TransportModeCode { get; set; }
    public string? TransportModeName { get; set; }
    public double? DistanceFromPreviousMeters { get; set; }
    public int? DurationFromPreviousSeconds { get; set; }
}

public class TripStopInputDto
{
    public Guid? Id { get; set; }

    [Required(ErrorMessage = "Nazwa punktu jest wymagana.")]
    [MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(1000)]
    public string? Description { get; set; }

    [MaxLength(250)]
    public string? LocationName { get; set; }

    [Range(-90.0, 90.0, ErrorMessage = "Szerokość geograficzna (Latitude) musi być w zakresie od -90 do 90.")]
    public double Latitude { get; set; }

    [Range(-180.0, 180.0, ErrorMessage = "Długość geograficzna (Longitude) musi być w zakresie od -180 do 180.")]
    public double Longitude { get; set; }

    [RegularExpression(@"^[A-Za-z]{2}$", ErrorMessage = "Kod państwa musi składać się z 2 liter (ISO 3166-1 alpha-2, np. PL).")]
    public string? CountryCode { get; set; }

    [MaxLength(100)]
    public string? CountryName { get; set; }

    [MaxLength(200)]
    public string? ExternalPlaceId { get; set; }

    public DateTime? ArrivalDate { get; set; }

    public DateTime? DepartureDate { get; set; }

    public Guid? TransportModeId { get; set; }

    [Range(0, double.MaxValue, ErrorMessage = "Dystans nie może być ujemny.")]
    public double? DistanceFromPreviousMeters { get; set; }

    [Range(0, int.MaxValue, ErrorMessage = "Czas przejazdu nie może być ujemny.")]
    public int? DurationFromPreviousSeconds { get; set; }
}