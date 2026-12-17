using System.Net;
using System.Text.Json;
using Firefly.Api.Models;
using Firefly.Api.Models.DatabaseModels;
using Firefly.Api.Models.Dto.Trips;
using Firefly.Api.Services.Auth;
using Firefly.Api.Services.Routing;
using Firefly.Api.Services.Trips;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Firefly.Api.Tests;

public class RoutingTests : IDisposable
{
    private static readonly Lazy<CountryLookup> Countries = new(() => new CountryLookup());
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly FireflyDbContext _context;
    private readonly FakeGeoapify _provider = new();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _car = Guid.NewGuid();
    private readonly Guid _plane = Guid.NewGuid();

    public RoutingTests()
    {
        _connection.Open();
        _context = new(new DbContextOptionsBuilder<FireflyDbContext>().UseSqlite(_connection).Options);
        _context.Database.EnsureCreated();
        _context.Users.Add(new ApplicationUser { Id = _userId, UserName = "test" });
        _context.TransportModes.AddRange(new TransportMode { Id = _car, Code = "car", Name = "Car" },
            new TransportMode { Id = _plane, Code = "plane", Name = "Plane" });
        _context.SaveChanges();
        _context.ChangeTracker.Clear();
    }

    private RouteService Routes => new(_context, _provider, Countries.Value);
    private TripService Trips => new(_context, new TestUser(_userId), NullLogger<TripService>.Instance, Routes);

    private static TripStopInputDto Stop(double lat, double lon, Guid? mode = null) => new()
    {
        Name = "Point",
        Latitude = lat,
        Longitude = lon,
        TransportModeId = mode,
        CountryCode = "US",
        CountryName = "Forged",
        DistanceFromPreviousMeters = 1,
        DurationFromPreviousSeconds = 1
    };

    [Fact]
    public async Task RoadUsesProviderGeometryAndDetectsTransitCountry()
    {
        // Mocked road geometry Berlin -> Vienna through Czechia.
        _provider.Route = new(450000, 18000, new("MultiLineString",
            [[[13.405, 52.52], [14.438, 50.075], [16.373, 48.208]]]));
        var result = await Routes.CalculateAsync([Stop(52.52, 13.405), Stop(48.208, 16.373, _car)]);
        Assert.True(result.IsSuccess);
        Assert.Equal(450000, result.Data.TotalDistanceMeters);
        Assert.Equal(18000, result.Data.TotalDurationSeconds);
        Assert.Equal(1, _provider.Calls);
        Assert.Contains(result.Data.Countries, c => c.CountryCode == "DE" && !c.IsTransitOnly);
        Assert.Contains(result.Data.Countries, c => c.CountryCode == "AT" && !c.IsTransitOnly);
        Assert.Contains(result.Data.Countries, c => c.CountryCode == "CZ" && c.IsTransitOnly);
        using var geometry = JsonDocument.Parse(result.Data.RouteGeometry!);
        Assert.Equal("FeatureCollection", geometry.RootElement.GetProperty("type").GetString());
        Assert.Equal(13.405, geometry.RootElement.GetProperty("features")[0].GetProperty("geometry")
            .GetProperty("coordinates")[0][0][0].GetDouble());
    }

    [Theory]
    [InlineData("train")]
    [InlineData("other")]
    [InlineData("bus")]
    public async Task NonFlightNonCarTransportUsesSimplifiedConnection(string code)
    {
        var mode = new TransportMode { Id = Guid.NewGuid(), Code = code, Name = code };
        _context.TransportModes.Add(mode);
        await _context.SaveChangesAsync();
        var result = await Routes.CalculateAsync([Stop(52.52, 13.405), Stop(48.208, 16.373, mode.Id)]);
        Assert.True(result.IsSuccess);
        Assert.Equal(code, result.Data.Legs[0].TransportModeCode);
        Assert.Equal(2, result.Data.Legs[0].Geometry.Coordinates[0].Length);
        Assert.Equal(0, _provider.Calls);
    }

    [Fact]
    public async Task GroundCrossingsIncludeTransitButFlightOverCountriesDoesNot()
    {
        var ground = await Routes.CalculateAsync([Stop(52.52, 13.405), Stop(48.208, 16.373)]);
        Assert.Contains(ground.Data.Countries, c => c.CountryCode == "CZ" && c.IsTransitOnly);
        var flight = await Routes.CalculateAsync([Stop(52.52, 13.405), Stop(48.208, 16.373, _plane)]);
        Assert.DoesNotContain(flight.Data.Countries, c => c.CountryCode == "CZ");
        Assert.Equal(2, flight.Data.Countries.Count);
        Assert.Null(flight.Data.TotalDurationSeconds);
        Assert.True(flight.Data.Legs[0].Geometry.Coordinates[0].Length > 2);
        Assert.InRange(flight.Data.TotalDistanceMeters, 500000, 550000);
        Assert.Equal(0, _provider.Calls);
    }

    [Fact]
    public async Task VisitedCountryOverridesEarlierTransit()
    {
        var result = await Routes.CalculateAsync([Stop(52.52, 13.405), Stop(48.208, 16.373), Stop(50.075, 14.438)]);
        Assert.Contains(result.Data.Countries, c => c.CountryCode == "CZ" && !c.IsTransitOnly);
    }

    [Fact]
    public async Task EmptySingleAndRepeatedStopsAreSupported()
    {
        var empty = await Routes.CalculateAsync([]);
        Assert.True(empty.IsSuccess);
        Assert.Empty(empty.Data.Legs);
        Assert.Null(empty.Data.RouteGeometry);
        var single = await Routes.CalculateAsync([Stop(52.2297, 21.0122)]);
        Assert.Equal("PL", Assert.Single(single.Data.Countries).CountryCode);
        Assert.Equal(0, single.Data.TotalDistanceMeters);
        var repeat = await Routes.CalculateAsync([Stop(52.2297, 21.0122), Stop(52.2297, 21.0122, _car)]);
        Assert.Equal(0, repeat.Data.TotalDistanceMeters);
        Assert.Equal(0, _provider.Calls);
    }

    [Fact]
    public async Task UnknownOceanPointDoesNotTrustClientCountry()
    {
        var result = await Routes.CalculateAsync([Stop(0, -30)]);
        Assert.Empty(result.Data.Countries);
        Assert.Null(result.Data.Stops[0].CountryCode);
        Assert.Contains("CountryUnknown:0", result.Data.Warnings);
    }

    [Fact]
    public async Task InvalidCoordinatesModesAndOversizedInputsAreRejected()
    {
        Assert.True((await Routes.CalculateAsync(null)).IsFailure);
        Assert.True((await Routes.CalculateAsync([null!])).IsFailure);
        Assert.True((await Routes.CalculateAsync([Stop(double.NaN, 0)])).IsFailure);
        Assert.True((await Routes.CalculateAsync([Stop(91, 0)])).IsFailure);
        Assert.True((await Routes.CalculateAsync([Stop(0, 181)])).IsFailure);
        Assert.True((await Routes.CalculateAsync([Stop(0, 0, Guid.NewGuid())])).IsFailure);
        Assert.True((await Routes.CalculateAsync(Enumerable.Range(0, 51).Select(_ => Stop(0, 0)).ToList())).IsFailure);
        Assert.Equal(0, _provider.Calls);
    }

    [Fact]
    public async Task ProviderFailureDoesNotSaveOrModifyTrips()
    {
        var created = await Trips.CreateTripAsync(new() { Title = "Original" });
        Assert.True(created.IsSuccess);
        _context.ChangeTracker.Clear();
        _provider.Error = new("Routing.Timeout", "Timeout", HttpStatusCode.GatewayTimeout);
        var stops = new List<TripStopInputDto> { Stop(52.52, 13.405), Stop(48.208, 16.373, _car) };
        var failedCreate = await Trips.CreateTripAsync(new() { Title = "Should not save", Stops = stops });
        var failedUpdate = await Trips.UpdateTripAsync(created.Data.Id, new() { Title = "Changed", Stops = stops });
        Assert.Equal(HttpStatusCode.GatewayTimeout, failedCreate.StatusCode);
        Assert.Equal(HttpStatusCode.GatewayTimeout, failedUpdate.StatusCode);
        Assert.Equal("Original", (await _context.Trips.SingleAsync()).Title);
        Assert.Empty(await _context.TripStops.ToListAsync());
    }

    [Fact]
    public async Task CreateAndEditRecalculateAllClientSuppliedFields()
    {
        var created = await Trips.CreateTripAsync(new()
        {
            Title = "Test",
            Stops = [Stop(52.52, 13.405), Stop(48.208, 16.373)],
            TotalDistanceMeters = 1,
            RouteGeometry = "forged",
            Countries = [new() { CountryCode = "US" }],
            TotalDurationSeconds = 1
        });
        Assert.True(created.IsSuccess, created.Error.Description);
        Assert.True(created.Data.TotalDistanceMeters > 500000);
        Assert.Null(created.Data.TotalDurationSeconds);
        Assert.DoesNotContain(created.Data.Countries, c => c.CountryCode == "US");
        Assert.Equal("DE", created.Data.Stops[0].CountryCode);
        var id = created.Data.Id;
        _context.ChangeTracker.Clear();
        var edited = await Trips.UpdateTripAsync(id, new()
        {
            Title = "Edited",
            Stops = [Stop(52.2297, 21.0122)],
            TotalDistanceMeters = 9999,
            RouteGeometry = "forged"
        });
        Assert.True(edited.IsSuccess, edited.Error.Description);
        Assert.Equal(0, edited.Data.TotalDistanceMeters);
        Assert.Null(edited.Data.RouteGeometry);
        Assert.Equal("PL", Assert.Single(edited.Data.Countries).CountryCode);
        _context.ChangeTracker.Clear();
        var empty = await Trips.UpdateTripAsync(id, new() { Title = "Empty" });
        Assert.True(empty.IsSuccess);
        Assert.Empty(empty.Data.Stops);
        Assert.Empty(empty.Data.Countries);
        Assert.Null(empty.Data.TotalDistanceMeters);
    }

    [Fact]
    public async Task ForeignTripCannotTriggerProviderOrBeEdited()
    {
        var created = await Trips.CreateTripAsync(new() { Title = "Private" });
        _context.ChangeTracker.Clear();
        var stranger = new TripService(_context, new TestUser(Guid.NewGuid()), NullLogger<TripService>.Instance, Routes);
        var result = await stranger.UpdateTripAsync(created.Data.Id, new()
        {
            Title = "No",
            Stops = [Stop(52.52, 13.405), Stop(48.208, 16.373, _car)]
        });
        Assert.Equal(HttpStatusCode.NotFound, result.StatusCode);
        Assert.Equal(0, _provider.Calls);
    }

    [Theory]
    [InlineData(179, 10, -179, 15, false)]
    [InlineData(179, 10, -179, 15, true)]
    [InlineData(0, 0, 180, 0, true)]
    [InlineData(0, 90, 180, -90, true)]
    [InlineData(0, 0, 0, 0, true)]
    public void GeometryHandlesDateLineAntipodesAndCoincidentPoints(double lon1, double lat1, double lon2, double lat2, bool flight)
    {
        var geometry = RouteGeometry.Connection([lon1, lat1], [lon2, lat2], flight);
        Assert.NotEmpty(geometry.Coordinates);
        foreach (var line in geometry.Coordinates)
        {
            Assert.True(line.Length >= 2);
            foreach (var point in line)
            {
                Assert.InRange(point[0], -180, 180);
                Assert.InRange(point[1], -90, 90);
            }
            for (var i = 1; i < line.Length; i++) Assert.InRange(Math.Abs(line[i][0] - line[i - 1][0]), 0, 180);
        }
    }

    public void Dispose()
    {
        _context.Dispose();
        _connection.Dispose();
    }

    private sealed class TestUser(Guid id) : ICurrentUserService
    {
        public Guid UserId => id;
        public bool IsAuthenticated => true;
        public bool IsInRole(string role) => false;
    }

    private sealed class FakeGeoapify : IGeoapifyClient
    {
        public int Calls { get; private set; }
        public RoadRoute Route { get; set; } = new(1, 1, new("MultiLineString", [[[0, 0], [1, 1]]]));
        public RoutingException? Error { get; set; }
        public Task<RoadRoute> DriveAsync(double[] start, double[] end, CancellationToken cancellationToken)
        {
            Calls++;
            if (Error != null) throw Error;
            return Task.FromResult(Route);
        }
        public Task<PlaceSearchDto> SearchAsync(string query, int limit, string language, CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }
}
