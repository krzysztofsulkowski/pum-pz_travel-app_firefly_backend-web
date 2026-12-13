using Microsoft.AspNetCore.Identity;

namespace Firefly.Api.Models.DatabaseModels;

public class ApplicationUserRole : IdentityUserRole<Guid>
{
    public virtual ApplicationUser User { get; set; } = null!;
    public virtual IdentityRole<Guid> Role { get; set; } = null!;
}