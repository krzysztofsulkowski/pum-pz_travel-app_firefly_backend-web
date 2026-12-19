using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Firefly.Api.Controllers;
using Firefly.Api.Extensions;
using Firefly.Api.Models.DatabaseModels;
using Firefly.Api.Models.Dto;
using Firefly.Api.Models.Dto.Community;
using Firefly.Api.Models.Dto.Profile;
using Firefly.Api.Models.Dto.Trips;
using Firefly.Api.Services;
using Firefly.Api.Services.Auth;
using Firefly.Api.Services.Interfaces;
using Firefly.Api.Services.Results;
using Firefly.Api.Services.Trips;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Firefly.Api.Tests;

public class CommunityTests : IAsyncLifetime
{
    private StatisticsTestDatabase _database = null!;
    private readonly Guid _viewer = Guid.NewGuid(), _public = Guid.NewGuid(), _private = Guid.NewGuid(), _empty = Guid.NewGuid();
    private Guid _trip, _privateTrip;
    private const string Geometry = "{\"type\":\"FeatureCollection\",\"features\":[]}";
    private CommunityService Service => new(_database.Context, new TestUser(_viewer), NullLogger<CommunityService>.Instance);

    public async Task InitializeAsync()
    {
        _database = await StatisticsTestDatabase.Create();
        _database.Context.Users.AddRange(User(_viewer, "Viewer", false), User(_public, "Trail_Alice", true),
            User(_private, "Trail_Private", false), User(_empty, "Trail_Bob", true));
        var trip = new Trip
        {
            UserId = _public,
            Title = "Public trip",
            Description = "Travel description",
            RouteGeometry = Geometry,
            Stops = [new TripStop { OrderIndex = 1, Name = "Second", Latitude = 51, Longitude = 16 },
                new TripStop { OrderIndex = 0, Name = "First", Latitude = 52, Longitude = 17 }],
            Countries = [new TripCountry { CountryCode = "PL" }]
        };
        var hidden = new Trip { UserId = _private, Title = "hidden-trip-marker", RouteGeometry = "hidden-route-marker" };
        _database.Context.Trips.AddRange(trip, hidden);
        _trip = trip.Id; _privateTrip = hidden.Id;
        await Save();
    }

    public async Task DisposeAsync() => await _database.DisposeAsync();
    private static ApplicationUser User(Guid id, string name, bool visible) => new()
    {
        Id = id,
        UserName = name,
        NormalizedUserName = name.ToUpperInvariant(),
        IsPublic = visible,
        Email = $"private-email-{id}@example.invalid",
        NormalizedEmail = "private-normalized-email",
        PhoneNumber = "private-phone-marker",
        PasswordHash = "private-password-marker",
        SecurityStamp = "private-stamp-marker",
        AvatarUrl = visible ? "https://example.test/avatar.png" : "https://example.test/hidden-avatar-marker"
    };
    private async Task Save()
    {
        await _database.Context.SaveChangesAsync(); _database.Context.ChangeTracker.Clear(); _database.Commands.Sql.Clear();
    }

    [PostgresFact]
    public async Task SearchOnlyMatchesPublicNamesAndNeverSearchesOrLoadsEmail()
    {
        var result = await Service.SearchAsync(new() { Query = "  tRaIL_  ", PageSize = 1 }, default);
        Assert.True(result.IsSuccess, result.Error.Description);
        Assert.Equal(2, result.Data.TotalCount);
        Assert.Equal(_public, Assert.Single(result.Data.Items).Id);
        Assert.True(result.Data.HasMore);
        var second = await Service.SearchAsync(new() { Query = "trail_", Page = 2, PageSize = 1 }, default);
        Assert.Equal(_empty, Assert.Single(second.Data.Items).Id);
        Assert.False(second.Data.HasMore);
        Assert.Empty((await Service.SearchAsync(new() { Query = "private-email" }, default)).Data.Items);
        Assert.Empty(_database.Context.ChangeTracker.Entries());
        Assert.All(_database.Commands.Sql, sql =>
        {
            Assert.DoesNotContain("Email", sql); Assert.DoesNotContain("PasswordHash", sql);
            Assert.Contains("IsPublic", sql);
        });
        var profile = new ProfileService(_database.Context, null!, null!, null!, NullLogger<ProfileService>.Instance, new TestUser(_public));
        await profile.UpdateVisibilityAsync(false);
        Assert.Equal(_empty, Assert.Single((await Service.SearchAsync(new() { Query = "trail_" }, default)).Data.Items).Id);
        await profile.UpdateVisibilityAsync(true);
        Assert.Equal(2, (await Service.SearchAsync(new() { Query = "trail_" }, default)).Data.TotalCount);
    }

    [PostgresFact]
    public async Task SearchTreatsLikeWildcardsAndBackslashAsLiteralCharacters()
    {
        foreach (var name in new[] { "RateA%100", "RateA_100", "RateA\\100", "RateAxx100" })
            _database.Context.Users.Add(User(Guid.NewGuid(), name, true));
        await Save();
        foreach (var literal in new[] { "A%", "A_", "A\\" })
        {
            var result = await Service.SearchAsync(new() { Query = literal }, default);
            Assert.True(result.IsSuccess, result.Error.Description);
            Assert.Contains(literal, Assert.Single(result.Data.Items).UserName);
        }
    }

    [Fact]
    public async Task PublicTripsArePagedDeterministicallyAndDetailsReuseTheOwnerContract()
    {
        for (var i = 0; i < 104; i++) _database.Context.Trips.Add(new Trip { UserId = _public, Title = $"Trip {i}" });
        await Save();
        var first = await Service.GetTripsAsync(_public, new() { PageSize = 100 }, default);
        Assert.True(first.IsSuccess, first.Error.Description);
        Assert.Equal(105, first.Data.TotalCount);
        var second = await Service.GetTripsAsync(_public, new() { Page = 2, PageSize = 100 }, default);
        Assert.Equal(5, second.Data.Items.Count());
        Assert.Equal(105, first.Data.Items.Concat(second.Data.Items).Select(t => t.Id).Distinct().Count());
        Assert.Equal(first.Data.Items.Select(t => t.Id), (await Service.GetTripsAsync(_public, new() { PageSize = 100 }, default)).Data.Items.Select(t => t.Id));
        Assert.All(_database.Commands.Sql, sql => Assert.DoesNotContain("RouteGeometry", sql));
        _database.Commands.Sql.Clear();
        var details = await Service.GetTripAsync(_public, _trip, default);
        Assert.True(details.IsSuccess, details.Error.Description);
        Assert.Equal(new[] { "First", "Second" }, details.Data.Stops.Select(s => s.Name));
        Assert.Equal(Geometry, details.Data.RouteGeometry);
        Assert.Equal("PL", Assert.Single(details.Data.Countries).CountryCode);
        var own = new TripService(_database.Context, new TestUser(_public), NullLogger<TripService>.Instance, new NoRouting());
        Assert.Equal(JsonSerializer.Serialize((await own.GetTripByIdAsync(_trip)).Data), JsonSerializer.Serialize(details.Data));
        Assert.Empty(_database.Context.ChangeTracker.Entries());
    }

    [Fact]
    public async Task EmptyProfilesAndLegacyGeometryHaveSuccessfulEmptyResponses()
    {
        Assert.Empty((await Service.GetTripsAsync(_empty, new(), default)).Data.Items);
        Assert.Equal(HttpStatusCode.NotFound, (await Service.GetProfileAsync(Guid.NewGuid(), default)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Service.GetTripsAsync(Guid.NewGuid(), new(), default)).StatusCode);
        var legacy = new Trip { UserId = _public, Title = "Legacy" };
        _database.Context.Trips.Add(legacy); await Save();
        var route = await Service.GetRouteAsync(_public, legacy.Id, default);
        Assert.True(route.IsSuccess, route.Error.Description);
        Assert.Null(route.Data.RouteGeometry);
        Assert.Equal(legacy.Id, route.Data.TripId);
        Assert.Contains("Natural Earth", route.Data.RoutingAttribution);
    }

    [Fact]
    public async Task PrivateProfilesAndGuessedOrMismatchedTripIdsCannotExposeAnyData()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await Service.GetProfileAsync(_private, default)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Service.GetTripsAsync(_private, new(), default)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Service.GetTripAsync(_private, _privateTrip, default)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Service.GetTripAsync(_private, Guid.NewGuid(), default)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Service.GetRouteAsync(_private, _privateTrip, default)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Service.GetTripAsync(_public, _privateTrip, default)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Service.GetRouteAsync(_public, _privateTrip, default)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Service.GetTripAsync(_empty, _trip, default)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Service.GetRouteAsync(_public, Guid.NewGuid(), default)).StatusCode);
    }

    [Fact]
    public async Task VisibilityChangesUseDatabaseStateEvenWhenTheUserEntityIsTracked()
    {
        var tracked = await _database.Context.Users.SingleAsync(u => u.Id == _public);
        var profile = new ProfileService(_database.Context, null!, null!, null!, NullLogger<ProfileService>.Instance, new TestUser(_public));
        Assert.True((await Service.GetTripAsync(_public, _trip, default)).IsSuccess);
        await profile.UpdateVisibilityAsync(false);
        Assert.True(tracked.IsPublic);
        Assert.Equal(HttpStatusCode.Forbidden, (await Service.GetProfileAsync(_public, default)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Service.GetTripsAsync(_public, new(), default)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Service.GetTripAsync(_public, _trip, default)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Service.GetRouteAsync(_public, _trip, default)).StatusCode);
        var owner = new CommunityService(_database.Context, new TestUser(_public), NullLogger<CommunityService>.Instance);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetTripAsync(_public, _trip, default)).StatusCode);
        var ownTrips = new TripService(_database.Context, new TestUser(_public), NullLogger<TripService>.Instance, new NoRouting());
        Assert.True((await ownTrips.GetTripByIdAsync(_trip)).IsSuccess);
        await profile.UpdateVisibilityAsync(true);
        Assert.True((await Service.GetProfileAsync(_public, default)).IsSuccess);
        Assert.True((await Service.GetTripAsync(_public, _trip, default)).IsSuccess);
        Assert.Equal(Geometry, (await Service.GetRouteAsync(_public, _trip, default)).Data.RouteGeometry);
    }

    [Fact]
    public async Task ValidationAuthenticationCancellationAndDatabaseFailuresAreHandled()
    {
        foreach (var query in new[] { new CommunitySearchQueryDto { Query = "a" }, new() { Query = "  x  " },
            new() { Query = "name", Page = 0 }, new() { Query = "name", PageSize = 101 }, new() { Query = "name", Page = int.MaxValue } })
            Assert.Equal(HttpStatusCode.BadRequest, (await Service.SearchAsync(query, default)).StatusCode);
        Assert.Empty(_database.Commands.Sql);
        var anonymous = new CommunityService(_database.Context, new TestUser(Guid.Empty, false), NullLogger<CommunityService>.Instance);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetProfileAsync(_public, default)).StatusCode);
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service.GetTripAsync(_public, _trip, cancel.Token));
        _database.Commands.Fail = true;
        var failure = await Service.GetProfileAsync(_public, default);
        Assert.Equal(HttpStatusCode.InternalServerError, failure.StatusCode);
        Assert.DoesNotContain("Simulated", failure.Error.Description);
    }

    [Fact]
    public async Task HttpResponsesAreWhitelistedNoStoreAndPrivateDataDisappearAfterVisibilityChange()
    {
        await using var app = await Host(); using var client = app.GetTestClient();
        foreach (var path in PublicPaths(_public, _trip))
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(path)).StatusCode);
        client.DefaultRequestHeaders.Add("X-Test-User", _viewer.ToString());
        var response = await client.GetAsync($"/api/community/users/{_public}");
        Assert.True(response.Headers.CacheControl!.NoStore);
        using (var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync()))
            Assert.Equal(new[] { "avatarUrl", "id", "isPublic", "userName" }, json.RootElement.EnumerateObject().Select(p => p.Name).Order());
        foreach (var path in PublicPaths(_public, _trip))
        {
            var read = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
            AssertNoSecrets(await read.Content.ReadAsStringAsync());
        }
        client.DefaultRequestHeaders.Remove("X-Test-User"); client.DefaultRequestHeaders.Add("X-Test-User", _public.ToString());
        Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync("/api/profile/visibility", new { isPublic = false })).StatusCode);
        client.DefaultRequestHeaders.Remove("X-Test-User"); client.DefaultRequestHeaders.Add("X-Test-User", _viewer.ToString());
        foreach (var path in PublicPaths(_public, _trip))
        {
            var blocked = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);
            using var json = JsonDocument.Parse(await blocked.Content.ReadAsStringAsync());
            Assert.Equal("/errors/Community.ProfilePrivate", json.RootElement.GetProperty("type").GetString());
            AssertNoSecrets(await blocked.Content.ReadAsStringAsync());
            Assert.DoesNotContain("Public trip", await blocked.Content.ReadAsStringAsync());
        }
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/trips/{_trip}")).StatusCode);
    }

    [Fact]
    public async Task PublicRoutesAreReadOnlyAndExistingOwnerMutationsStillRejectOtherUsers()
    {
        await using var app = await Host(); using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Test-User", _viewer.ToString());
        var path = $"/api/community/users/{_public}/trips/{_trip}";
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.PutAsJsonAsync(path, new { title = "Changed" })).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.DeleteAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.PostAsJsonAsync(path, new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync($"/api/trips/{_trip}", new { title = "Changed", stops = Array.Empty<object>() })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/trips/{_trip}")).StatusCode);
        Assert.Equal("Public trip", (await _database.Context.Trips.SingleAsync(t => t.Id == _trip)).Title);
    }

    [PostgresFact]
    public async Task HttpSearchValidatesInputLimitsRequestsPerUserAndDocumentsAllContracts()
    {
        await using var app = await Host(); using var client = app.GetTestClient();
        const string search = "/api/community/users?query=trail";
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(search)).StatusCode);
        client.DefaultRequestHeaders.Add("X-Test-User", _viewer.ToString());
        foreach (var query in new[] { "", "?query=a", "?query=trail&page=0", "?query=trail&pageSize=101", "?query=trail&pageSize=no" })
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/community/users" + query)).StatusCode);
        var result = await client.GetAsync(search);
        Assert.True(result.IsSuccessStatusCode, $"{result.StatusCode}: {await result.Content.ReadAsStringAsync()}");
        Assert.True(result.Headers.CacheControl!.NoStore);
        AssertNoSecrets(await result.Content.ReadAsStringAsync());
        for (var i = 0; i < 24; i++) Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(search)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.GetAsync(search)).StatusCode);
        client.DefaultRequestHeaders.Remove("X-Test-User"); client.DefaultRequestHeaders.Add("X-Test-User", _empty.ToString());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(search)).StatusCode);
        using var swagger = JsonDocument.Parse(await client.GetStringAsync("/swagger/v1/swagger.json"));
        var paths = swagger.RootElement.GetProperty("paths");
        foreach (var path in new[] { "/api/community/users", "/api/community/users/{userId}", "/api/community/users/{userId}/trips",
            "/api/community/users/{userId}/trips/{tripId}", "/api/community/users/{userId}/trips/{tripId}/route" })
        {
            var operation = paths.GetProperty(path).GetProperty("get");
            foreach (var status in new[] { "200", "401", "403", "404", "429", "500" }) Assert.True(operation.GetProperty("responses").TryGetProperty(status, out _));
        }
    }

    private static string[] PublicPaths(Guid userId, Guid tripId) => [$"/api/community/users/{userId}", $"/api/community/users/{userId}/trips",
        $"/api/community/users/{userId}/trips/{tripId}", $"/api/community/users/{userId}/trips/{tripId}/route"];
    private static void AssertNoSecrets(string json)
    {
        foreach (var name in new[] { "email", "password", "phoneNumber", "securityStamp", "concurrencyStamp", "roles", "hasPassword", "refreshToken", "hidden-" })
            Assert.DoesNotContain(name, json, StringComparison.OrdinalIgnoreCase);
    }
    private async Task<WebApplication> Host()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.Logging.ClearProviders(); builder.WebHost.UseTestServer();
        builder.Services.AddControllers().AddApplicationPart(typeof(CommunityController).Assembly);
        builder.Services.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions, TestAuth>("Test", _ => { });
        builder.Services.AddAuthorization(); builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<ICurrentUserService, CurrentUserService>(); builder.Services.AddSingleton(_database.Context);
        builder.Services.AddScoped<ICommunityService, CommunityService>(); builder.Services.AddScoped<ITripService, TripService>();
        builder.Services.AddSingleton<IRouteService, NoRouting>();
        builder.Services.AddScoped<IProfileService>(s => new ProfileService(_database.Context, null!, null!, null!,
            NullLogger<ProfileService>.Instance, s.GetRequiredService<ICurrentUserService>()));
        builder.Services.AddCustomRateLimiter(); builder.Services.AddCustomSwagger();
        var app = builder.Build(); app.UseSwagger(); app.UseAuthentication(); app.UseAuthorization(); app.UseRateLimiter(); app.MapControllers();
        await app.StartAsync(); return app;
    }
    private sealed class TestUser(Guid id, bool authenticated = true) : ICurrentUserService
    {
        public Guid UserId => id;
        public bool IsAuthenticated => authenticated;
        public bool IsInRole(string role) => false;
    }
    private sealed class NoRouting : IRouteService
    {
        public Task<ServiceResult<RoutePreviewDto>> CalculateAsync(List<TripStopInputDto>? stops, CancellationToken cancellationToken)
            => throw new InvalidOperationException("Community must not invoke routing.");
    }
    private sealed class TestAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Test-User", out var user)) return Task.FromResult(AuthenticateResult.NoResult());
            var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user.ToString())], Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }
}

public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("FIREFLY_TEST_POSTGRES")))
            Skip = "Wymaga izolowanego PostgreSQL przez FIREFLY_TEST_POSTGRES (ILIKE/GIN).";
    }
}
