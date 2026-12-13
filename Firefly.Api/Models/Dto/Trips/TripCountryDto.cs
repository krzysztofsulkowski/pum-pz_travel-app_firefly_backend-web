using System.ComponentModel.DataAnnotations;

namespace Firefly.Api.Models.Dto.Trips;

public record TripCountryDto(
    string CountryCode,
    string? CountryName,
    bool IsTransitOnly);

public class TripCountryInputDto
{
    [Required(ErrorMessage = "Kod państwa jest wymagany.")]
    [RegularExpression(@"^[A-Za-z]{2}$", ErrorMessage = "Kod państwa musi składać się z 2 liter (ISO 3166-1 alpha-2, np. PL).")]
    public string CountryCode { get; set; } = string.Empty;

    [MaxLength(100)]
    public string? CountryName { get; set; }

    public bool IsTransitOnly { get; set; }
}