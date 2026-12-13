using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Firefly.Api.Models.DatabaseModels;

[Table("TripCountries")]
public class TripCountry
{
    [Required]
    public Guid TripId { get; set; }

    [ForeignKey(nameof(TripId))]
    public Trip Trip { get; set; } = null!;

    [Required]
    [MaxLength(2)]
    public string CountryCode { get; set; } = string.Empty;

    [MaxLength(100)]
    public string? CountryName { get; set; }

    public bool IsTransitOnly { get; set; }
}