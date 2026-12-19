using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Firefly.Api.Controllers;
using Firefly.Api.Extensions;
using Firefly.Api.Models.DatabaseModels;
using Firefly.Api.Models.Dto.Auth;
using Firefly.Api.Models.Settings;
using Firefly.Api.Services.Auth;
using Firefly.Api.Services.Interfaces;
using Firefly.Api.Seeders;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Firefly.Api.Tests;

public class AdminIdentityTests : IAsyncLifetime
{
    private StatisticsTestDatabase _database = null!;
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private readonly Guid _admin = Guid.NewGuid(), _user = Guid.NewGuid();
    private const string Password = "Firefly-Test-Only-123!";

    public async Task InitializeAsync()
    {
        _database = await StatisticsTestDatabase.Create();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.WebHost.UseTestServer(); builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["JWT:Secret"] = "firefly-unit-tests-only-signing-key-not-for-deployments-12345",
            ["JWT:Issuer"] = "https://firefly.test",
            ["JWT:Audience"] = "firefly-tests"
        });
        builder.Services.AddSingleton(_database.Context);
        builder.Services.AddIdentity<ApplicationUser, IdentityRole<Guid>>(options =>
            { options.Lockout.MaxFailedAccessAttempts = 5; options.Lockout.AllowedForNewUsers = true; })
            .AddEntityFrameworkStores<Firefly.Api.Models.FireflyDbContext>().AddDefaultTokenProviders();
        builder.Services.AddCustomAuthentication(builder.Configuration, builder.Environment);
        builder.Services.AddCustomRateLimiter(); builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
        builder.Services.AddScoped<IAuthService>(services => new AuthService(services.GetRequiredService<UserManager<ApplicationUser>>(),
            NullLogger<AuthService>.Instance, builder.Configuration, services.GetRequiredService<SignInManager<ApplicationUser>>(),
            null!, services.GetRequiredService<IOptions<JwtSettings>>(), _database.Context, services.GetRequiredService<ICurrentUserService>()));
        builder.Services.AddControllers().AddApplicationPart(typeof(AuthController).Assembly);
        _app = builder.Build(); _app.UseAuthentication(); _app.UseAuthorization(); _app.UseRateLimiter(); _app.MapControllers();
        await _app.StartAsync(); _client = _app.GetTestClient();
        using var scope = _app.Services.CreateScope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        Assert.True((await roles.CreateAsync(new IdentityRole<Guid>("Administrator"))).Succeeded);
        Assert.True((await roles.CreateAsync(new IdentityRole<Guid>("User"))).Succeeded);
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        foreach (var (id, name, role) in new[] { (_admin, "admin", "Administrator"), (_user, "traveler", "User") })
        {
            var user = new ApplicationUser { Id = id, UserName = name, Email = $"{name}@example.invalid", EmailConfirmed = true };
            Assert.True((await users.CreateAsync(user, Password)).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        }
        _database.Context.ChangeTracker.Clear();
    }

    public async Task DisposeAsync() { _client.Dispose(); await _app.DisposeAsync(); await _database.DisposeAsync(); }
    private async Task<LoginResponse> Login(string path = "admin-login", string name = "admin")
    {
        var response = await _client.PostAsJsonAsync($"/api/authentication/{path}", new { identifier = name, password = Password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
    }
    private void Bearer(string token) => _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

    [Fact]
    public async Task ExistingAdminLoginRejectsOrdinaryUserAndBadPasswordAndHasNoRoleEscalation()
    {
        foreach (var payload in new[] { new { identifier = "traveler", password = Password }, new { identifier = "admin", password = "wrong" } })
            Assert.Equal(HttpStatusCode.Unauthorized, (await _client.PostAsJsonAsync("/api/authentication/admin-login", payload)).StatusCode);
        var user = await Login("login", "traveler"); Bearer(user.Token);
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.GetAsync("/api/authentication/admin-session")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.GetAsync("/api/admin-panel/users/roles")).StatusCode);
    }

    [Fact]
    public async Task RemovedRoleBlocksAlreadyIssuedJwtAndFreshLogin()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.GetAsync("/api/authentication/admin-session")).StatusCode);
        var login = await Login(); Bearer(login.Token);
        var session = await _client.GetAsync("/api/authentication/admin-session");
        Assert.Equal(HttpStatusCode.OK, session.StatusCode); Assert.True(session.Headers.CacheControl!.NoStore);
        Assert.Equal(_admin.ToString(), (await session.Content.ReadFromJsonAsync<AdminSessionDto>())!.Id);
        await _database.Context.UserRoles.Where(role => role.UserId == _admin).ExecuteDeleteAsync();
        _database.Context.ChangeTracker.Clear();
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.GetAsync("/api/authentication/admin-session")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.GetAsync("/api/admin-panel/users/roles")).StatusCode);
        _client.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.PostAsJsonAsync("/api/authentication/admin-login", new { identifier = "admin", password = Password })).StatusCode);
    }

    [Fact]
    public async Task LockoutAndSecurityStampChangesInvalidateCurrentAdminAccess()
    {
        var login = await Login(); Bearer(login.Token);
        await _database.Context.Users.Where(u => u.Id == _admin).ExecuteUpdateAsync(setters => setters
            .SetProperty(u => u.LockoutEnabled, true).SetProperty(u => u.LockoutEnd, DateTimeOffset.UtcNow.AddHours(1)));
        _database.Context.ChangeTracker.Clear();
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.PostAsJsonAsync("/api/authentication/admin-login", new { identifier = "admin", password = Password })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.GetAsync("/api/authentication/admin-session")).StatusCode);
        await _database.Context.Users.Where(u => u.Id == _admin).ExecuteUpdateAsync(setters => setters
            .SetProperty(u => u.LockoutEnd, (DateTimeOffset?)null).SetProperty(u => u.SecurityStamp, "changed-after-password-reset"));
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.GetAsync("/api/authentication/admin-session")).StatusCode);
        _database.Context.ChangeTracker.Clear();
        Bearer((await Login()).Token);
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/api/authentication/admin-session")).StatusCode);
        await _database.Context.Users.Where(u => u.Id == _admin).ExecuteDeleteAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.GetAsync("/api/authentication/admin-session")).StatusCode);
    }

    [Fact]
    public async Task UnconfirmedAndSuspendedAdminsCannotSignInAndLogoutRevokesRefresh()
    {
        await _database.Context.Users.Where(u => u.Id == _admin).ExecuteUpdateAsync(s => s.SetProperty(u => u.EmailConfirmed, false));
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.PostAsJsonAsync("/api/authentication/admin-login", new { identifier = "admin", password = Password })).StatusCode);
        _database.Context.ChangeTracker.Clear();
        await _database.Context.Users.Where(u => u.Id == _admin).ExecuteUpdateAsync(s => s.SetProperty(u => u.EmailConfirmed, true));
        var login = await Login(); Bearer(login.Token);
        Assert.Equal(HttpStatusCode.OK, (await _client.PostAsJsonAsync("/api/authentication/logout", new { refreshToken = login.RefreshToken })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.PostAsJsonAsync("/api/authentication/refresh-token", new { refreshToken = login.RefreshToken })).StatusCode);
    }

    [Fact]
    public async Task AdminSeederReusesExistingAdministratorWithoutCreatingAccounts()
    {
        using var scope = _app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var seeder = new AdminSeeder(users, roles, new ConfigurationBuilder().Build(), NullLogger<AdminSeeder>.Instance);
        await seeder.SeedAdminAsync(); await seeder.SeedAdminAsync();
        Assert.Equal(2, await _database.Context.Users.CountAsync());
        Assert.Single(await users.GetUsersInRoleAsync("Administrator"));
    }
}
