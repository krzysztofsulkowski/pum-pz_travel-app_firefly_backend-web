using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Firefly.Api.Controllers;
using Firefly.Api.Extensions;
using Firefly.Api.Models.DatabaseModels;
using Firefly.Api.Models.Dto.Trips;
using Firefly.Api.Services.Auth;
using Firefly.Api.Services.Interfaces;
using Firefly.Api.Services.Results;
using Firefly.Api.Services.Trips;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Firefly.Api.Tests;

public class StatisticsTests : IAsyncLifetime
{
    private StatisticsTestDatabase _database = null!;
    private readonly Guid _owner = Guid.NewGuid(), _stranger = Guid.NewGuid();
    private readonly Dictionary<string, Guid> _modes = [];
    private readonly ILoggerFactory _logging = LoggerFactory.Create(b => b.AddConsole());
    private TripService Service => new(_database.Context, new TestUser(_owner), _logging.CreateLogger<TripService>(), new NoRouting());

    public async Task InitializeAsync()
    {
        _database = await StatisticsTestDatabase.Create();
        _database.Context.Users.AddRange(new ApplicationUser { Id = _owner, UserName = "owner" },
            new ApplicationUser { Id = _stranger, UserName = "stranger", IsPublic = true });
        foreach (var code in new[] { "car", "plane", "train", "bus", "walk", "bike", "ferry", "other", "hovercraft" })
        {
            var mode = new TransportMode { Code = code, Name = code, IsActive = code != "car" };
            _modes.Add(code, mode.Id);
            _database.Context.TransportModes.Add(mode);
        }
        await Save();
    }

    public async Task DisposeAsync()
    {
        await _database.DisposeAsync();
        _logging.Dispose();
    }

    private Trip AddTrip(int? start = 2026, int? end = 2026, double? total = null, Guid? owner = null,
        params (string? Code, double? Meters)[] points)
    {
        var trip = new Trip
        {
            UserId = owner ?? _owner,
            Title = "Trip",
            StartDate = start.HasValue ? new DateTime(start.Value, 1, 1, 0, 0, 0, DateTimeKind.Utc) : null,
            EndDate = end.HasValue ? new DateTime(end.Value, 12, 31, 0, 0, 0, DateTimeKind.Utc) : null,
            TotalDistanceMeters = total,
            RouteGeometry = "Large geometry must not be fetched by statistics",
            Stops = points.Select((point, index) => new TripStop
            {
                Name = "Repeated place",
                ExternalPlaceId = "same-place",
                Latitude = 51,
                Longitude = 16,
                OrderIndex = index,
                DistanceFromPreviousMeters = point.Meters,
                TransportModeId = point.Code == null ? null : _modes[point.Code]
            }).ToList()
        };
        _database.Context.Trips.Add(trip);
        return trip;
    }

    private async Task Save()
    {
        await _database.Context.SaveChangesAsync();
        _database.Context.ChangeTracker.Clear();
        _database.Commands.Sql.Clear();
    }

    private static void Country(Trip trip, string code, bool transit = false) =>
        trip.Countries.Add(new TripCountry { CountryCode = code, IsTransitOnly = transit });

    [Fact]
    public async Task AggregatesStoredLegsAndLegacyRemaindersWithoutLoadingTripsOrCallingRouting()
    {
        AddTrip(total: 5000, points: [(null, 99999), ("car", 1000), ("plane", 1500), ("train", 500),
            ("bus", 400), ("walk", 100), ("bike", 100), ("ferry", 200), ("other", 100), ("hovercraft", 100), (null, 100)]);
        AddTrip(total: 2000);
        AddTrip(points: [(null, 99999), ("car", 2000)]);
        AddTrip(total: 500, points: [(null, 0), ("car", 1000)]);
        AddTrip();
        AddTrip(owner: _stranger, total: 999999, points: [(null, 0), ("plane", 999999)]);
        await Save();
        var result = await Service.GetMyStatisticsAsync(null);
        Assert.True(result.IsSuccess, result.Error.Description);
        var data = result.Data;
        Assert.Equal(5, data.TripCount);
        Assert.Equal(15, data.PlaceCount);
        Assert.Equal(10, data.TotalDistanceKilometers);
        Assert.Equal(4, data.DistanceByTransportKilometers.Car);
        Assert.Equal(1.5, data.DistanceByTransportKilometers.Plane);
        Assert.Equal(0.5, data.DistanceByTransportKilometers.Train);
        Assert.Equal(4, data.DistanceByTransportKilometers.Other);
        Assert.Empty(_database.Context.ChangeTracker.Entries());
        Assert.Equal(3, _database.Commands.Sql.Count);
        Assert.All(_database.Commands.Sql, sql => Assert.DoesNotContain("RouteGeometry", sql));
        Assert.Contains(_database.Commands.Sql, sql => sql.Contains("GROUP BY"));
    }

    [Fact]
    public async Task CompleteHistoryIsAggregatedWithThreeQueriesBeyondListPageLimits()
    {
        for (var i = 0; i < 205; i++)
            Country(AddTrip(points: [(null, 0), ("car", 1000)]), i % 2 == 0 ? "PL" : "DE");
        await Save();
        var result = await Service.GetMyStatisticsAsync(2026);
        Assert.True(result.IsSuccess, result.Error.Description);
        Assert.Equal(205, result.Data.TripCount);
        Assert.Equal(410, result.Data.PlaceCount);
        Assert.Equal(205, result.Data.TotalDistanceKilometers);
        Assert.Equal(2, result.Data.VisitedCountryCount);
        Assert.Equal(3, _database.Commands.Sql.Count);
        Assert.Empty(_database.Context.ChangeTracker.Entries());
    }

    [Fact]
    public async Task CountryCountIsUniqueNormalizedAndExcludesTransitAndOtherUsers()
    {
        var a = AddTrip();
        Country(a, "PL"); Country(a, "DE", true); Country(a, "CZ");
        var b = AddTrip(start: 2025, end: 2025);
        Country(b, "pl"); Country(b, "DE"); Country(b, "FR", true);
        Country(AddTrip(), "");
        Country(AddTrip(owner: _stranger), "US");
        await Save();
        Assert.Equal(3, (await Service.GetMyStatisticsAsync(null)).Data.VisitedCountryCount);
        Assert.Equal(2, (await Service.GetMyStatisticsAsync(2026)).Data.VisitedCountryCount);
        Assert.Equal(2, (await Service.GetMyStatisticsAsync(2025)).Data.VisitedCountryCount);
    }

    [Fact]
    public async Task YearRulesMatchGlobalMapIncludingPartialMissingAndReversedDates()
    {
        AddTrip(2025, 2027); AddTrip(2026, null); AddTrip(null, 2024);
        AddTrip(null, null); AddTrip(2027, 2027); AddTrip(2027, 2025);
        await Save();
        Assert.Equal(6, (await Service.GetMyStatisticsAsync(null)).Data.TripCount);
        foreach (var (year, expected) in new[] { (2024, 1), (2025, 1), (2026, 2), (2027, 2), (1, 0), (9999, 0) })
        {
            var result = await Service.GetMyStatisticsAsync(year);
            Assert.True(result.IsSuccess, result.Error.Description);
            Assert.Equal(year, result.Data.Year);
            Assert.Equal(expected, result.Data.TripCount);
        }
    }

    [Fact]
    public async Task YearBoundariesIncludeTheWholeTripAndDistancesAreNotProrated()
    {
        var trip = AddTrip(2025, 2026, points: [(null, 0), ("car", 1234.5)]);
        trip.StartDate = new DateTime(2025, 12, 31, 23, 59, 59, DateTimeKind.Utc);
        trip.EndDate = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Country(trip, "PL");
        AddTrip(2027, 2027, total: 9999);
        await Save();
        foreach (var year in new[] { 2025, 2026 })
        {
            var result = await Service.GetMyStatisticsAsync(year);
            Assert.True(result.IsSuccess, result.Error.Description);
            Assert.Equal(1, result.Data.TripCount);
            Assert.Equal(2, result.Data.PlaceCount);
            Assert.Equal(1, result.Data.VisitedCountryCount);
            Assert.Equal(1.2345, result.Data.TotalDistanceKilometers);
        }
    }

    [Fact]
    public async Task EmptyHistoryAndLegacyMissingOrInvalidMetricsReturnFiniteZeros()
    {
        var empty = await Service.GetMyStatisticsAsync(null);
        Assert.True(empty.IsSuccess, empty.Error.Description);
        Assert.Equal(0, empty.Data.TripCount);
        Assert.Equal(0, empty.Data.PlaceCount);
        Assert.Equal(0, empty.Data.VisitedCountryCount);
        Assert.Equal(0, empty.Data.TotalDistanceKilometers);
        AddTrip(start: null, end: null, total: -1, points: [(null, 500), ("car", null), ("plane", -500), (null, 0)]);
        await Save();
        var result = await Service.GetMyStatisticsAsync(null);
        Assert.True(result.IsSuccess, result.Error.Description);
        Assert.Equal(1, result.Data.TripCount);
        Assert.Equal(4, result.Data.PlaceCount);
        Assert.Equal(0, result.Data.TotalDistanceKilometers);
        Assert.Equal(0, result.Data.DistanceByTransportKilometers.Other);
    }

    [Fact]
    public async Task InvalidYearsAndAuthenticationDoNotAccessDatabaseAndCancellationPropagates()
    {
        foreach (var year in new[] { 0, -1, 10000 })
            Assert.Equal(HttpStatusCode.BadRequest, (await Service.GetMyStatisticsAsync(year)).StatusCode);
        foreach (var user in new[] { new TestUser(_owner, false), new TestUser(Guid.Empty) })
        {
            var service = new TripService(_database.Context, user, _logging.CreateLogger<TripService>(), new NoRouting());
            Assert.Equal(HttpStatusCode.Unauthorized, (await service.GetMyStatisticsAsync(null)).StatusCode);
        }
        Assert.Empty(_database.Commands.Sql);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service.GetMyStatisticsAsync(null, cancel.Token));
    }

    [Fact]
    public async Task HttpContractEnforcesAuthValidationOwnershipAndDocumentsMobileResponse()
    {
        AddTrip(total: 1000);
        AddTrip(owner: _stranger, total: 9000); AddTrip(owner: _stranger);
        await Save();
        await using var app = await Host();
        using var client = app.GetTestClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/trips/statistics")).StatusCode);
        client.DefaultRequestHeaders.Add("X-Test-User", _owner.ToString());
        foreach (var year in new[] { "0", "10000", "-1", "bad", "2026.5" })
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/api/trips/statistics?year={year}")).StatusCode);
        Assert.Empty(_database.Commands.Sql);
        var response = await client.GetAsync($"/api/trips/statistics?userId={_stranger}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("year").ValueKind);
        Assert.Equal(1, json.RootElement.GetProperty("tripCount").GetInt32());
        Assert.Equal(1, json.RootElement.GetProperty("totalDistanceKilometers").GetDouble());
        Assert.Equal(1, json.RootElement.GetProperty("distanceByTransportKilometers").GetProperty("other").GetDouble());
        client.DefaultRequestHeaders.Remove("X-Test-User");
        client.DefaultRequestHeaders.Add("X-Test-User", _stranger.ToString());
        Assert.Equal(2, (await client.GetFromJsonAsync<TripStatisticsDto>("/api/trips/statistics?year=2026"))!.TripCount);
        client.DefaultRequestHeaders.Remove("X-Test-User");
        client.DefaultRequestHeaders.Add("X-Test-User", "invalid-claim");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/trips/statistics")).StatusCode);

        using var swagger = JsonDocument.Parse(await client.GetStringAsync("/swagger/v1/swagger.json"));
        var operation = swagger.RootElement.GetProperty("paths").GetProperty("/api/trips/statistics").GetProperty("get");
        Assert.Contains("statystyki", operation.GetProperty("summary").GetString());
        foreach (var status in new[] { "200", "400", "401", "500" })
            Assert.True(operation.GetProperty("responses").TryGetProperty(status, out _));
        var parameter = operation.GetProperty("parameters").EnumerateArray().Single(p => p.GetProperty("name").GetString()!.Equals("year", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(1, parameter.GetProperty("schema").GetProperty("minimum").GetInt32());
        Assert.Equal(9999, parameter.GetProperty("schema").GetProperty("maximum").GetInt32());
    }

    [Fact]
    public async Task DatabaseErrorsUseProblemDetailsWithoutInternalDetails()
    {
        await using var app = await Host();
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Test-User", _owner.ToString());
        _database.Commands.Fail = true;
        var response = await client.GetAsync("/api/trips/statistics");
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("/errors/Server.DataProcessingError", problem.RootElement.GetProperty("type").GetString());
        Assert.DoesNotContain("Simulated", problem.RootElement.GetProperty("detail").GetString());
    }

    private async Task<WebApplication> Host()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.Logging.ClearProviders();
        builder.WebHost.UseTestServer();
        builder.Services.AddControllers().AddApplicationPart(typeof(TripsController).Assembly);
        builder.Services.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions, TestAuth>("Test", _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
        builder.Services.AddSingleton(_database.Context);
        builder.Services.AddSingleton<IRouteService, NoRouting>();
        builder.Services.AddScoped<ITripService, TripService>();
        builder.Services.AddCustomSwagger();
        var app = builder.Build();
        app.UseSwagger(); app.UseAuthentication(); app.UseAuthorization(); app.MapControllers();
        await app.StartAsync();
        return app;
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
            => throw new InvalidOperationException("Statistics must not call routing.");
    }

    private sealed class TestAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Test-User", out var user))
                return Task.FromResult(AuthenticateResult.NoResult());
            var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user.ToString())], Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }
}
