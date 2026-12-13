using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Firefly.Api.Models.DatabaseModels;

[Table("TransportModes")]
public class TransportMode
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required]
    [MaxLength(32)]
    public string Code { get; set; } = string.Empty;

    [Required]
    [MaxLength(64)]
    public string Name { get; set; } = string.Empty;

    public bool IsRoadRoutable { get; set; }

    public int SortOrder { get; set; }

    public bool IsActive { get; set; } = true;
}