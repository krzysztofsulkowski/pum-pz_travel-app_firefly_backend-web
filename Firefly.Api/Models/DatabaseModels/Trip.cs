using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Firefly.Api.Models.DatabaseModels;

[Table("Trips")]
public class Trip
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required]
    public Guid UserId { get; set; }

    [ForeignKey(nameof(UserId))]
    public ApplicationUser User { get; set; } = null!;

    [Required]
    [MaxLength(150)]
    public string Title { get; set; } = string.Empty;

    [MaxLength(2000)]
    public string? Description { get; set; }

    public DateTime? StartDate { get; set; }

    public DateTime? EndDate { get; set; }

    public double? TotalDistanceMeters { get; set; }

    public int? TotalDurationSeconds { get; set; }

    public string? RouteGeometry { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public virtual ICollection<TripStop> Stops { get; set; } = new List<TripStop>();
    public virtual ICollection<TripCountry> Countries { get; set; } = new List<TripCountry>();
}