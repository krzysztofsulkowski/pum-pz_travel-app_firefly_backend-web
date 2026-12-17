using System.ComponentModel.DataAnnotations;

namespace Firefly.Api.Models.Dto.Trips;

public class CreateTripDto
{
    [Required(ErrorMessage = "Tytuł podróży jest wymagany.")]
    [MaxLength(150)]
    public string Title { get; set; } = string.Empty;

    [MaxLength(2000)]
    public string? Description { get; set; }

    public DateTime? StartDate { get; set; }

    public DateTime? EndDate { get; set; }

    [Range(0, double.MaxValue, ErrorMessage = "Dystans nie może być ujemny.")]
    public double? TotalDistanceMeters { get; set; }

    [Range(0, int.MaxValue, ErrorMessage = "Czas podróży nie może być ujemny.")]
    public int? TotalDurationSeconds { get; set; }

    public string? RouteGeometry { get; set; }

    [Required, MaxLength(50)]
    public List<TripStopInputDto> Stops { get; set; } = new();

    public List<TripCountryInputDto>? Countries { get; set; }
}

public class UpdateTripDto
{
    [Required(ErrorMessage = "Tytuł podróży jest wymagany.")]
    [MaxLength(150)]
    public string Title { get; set; } = string.Empty;

    [MaxLength(2000)]
    public string? Description { get; set; }

    public DateTime? StartDate { get; set; }

    public DateTime? EndDate { get; set; }

    [Range(0, double.MaxValue, ErrorMessage = "Dystans nie może być ujemny.")]
    public double? TotalDistanceMeters { get; set; }

    [Range(0, int.MaxValue, ErrorMessage = "Czas podróży nie może być ujemny.")]
    public int? TotalDurationSeconds { get; set; }

    public string? RouteGeometry { get; set; }

    [Required, MaxLength(50)]
    public List<TripStopInputDto> Stops { get; set; } = new();

    public List<TripCountryInputDto>? Countries { get; set; }
}
