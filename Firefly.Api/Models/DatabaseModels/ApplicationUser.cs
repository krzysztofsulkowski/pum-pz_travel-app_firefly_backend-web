using Microsoft.AspNetCore.Identity;

namespace Firefly.Api.Models.DatabaseModels;

public class ApplicationUser : IdentityUser<Guid>
{
    public string? AvatarUrl { get; set; }
    public bool IsPublic { get; set; } = true;

    public virtual ICollection<ApplicationUserRole> UserRoles { get; set; } = new List<ApplicationUserRole>();
    public virtual ICollection<Trip> Trips { get; set; } = new List<Trip>();
}