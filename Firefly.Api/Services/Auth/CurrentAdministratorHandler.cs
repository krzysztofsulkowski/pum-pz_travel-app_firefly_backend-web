using System.Security.Claims;
using Firefly.Api.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

namespace Firefly.Api.Services.Auth;

public sealed class CurrentAdministratorRequirement : IAuthorizationRequirement
{
    public const string Policy = "CurrentAdministrator";
}

public sealed class CurrentAdministratorHandler(FireflyDbContext database)
    : AuthorizationHandler<CurrentAdministratorRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, CurrentAdministratorRequirement requirement)
    {
        if (!context.User.IsInRole("Administrator") ||
            !Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return;
        var now = DateTimeOffset.UtcNow;
        var cancellation = (context.Resource as HttpContext)?.RequestAborted ?? default;
        var user = await database.Users.AsNoTracking().Where(user => user.Id == id)
            .Select(user => new
            {
                user.EmailConfirmed,
                user.LockoutEnabled,
                user.LockoutEnd,
                user.SecurityStamp,
                IsAdmin = user.UserRoles.Any(role => role.Role.Name == "Administrator")
            })
            .SingleOrDefaultAsync(cancellation);
        if (user is { EmailConfirmed: true, IsAdmin: true } &&
            (context.User.FindFirstValue("AspNet.Identity.SecurityStamp") is not { } stamp || stamp == user.SecurityStamp) &&
            (!user.LockoutEnabled || user.LockoutEnd == null || user.LockoutEnd <= now))
            context.Succeed(requirement);
    }
}
