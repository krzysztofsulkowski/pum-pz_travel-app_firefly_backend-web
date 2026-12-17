using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Firefly.Api.Controllers;
using Firefly.Api.Extensions;
using Firefly.Api.Models.Dto.Trips;
using Firefly.Api.Services.Interfaces;
using Firefly.Api.Services.Results;
using Firefly.Api.Services.Routing;
using Firefly.Api.Services.Trips;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Firefly.Api.Tests;

public class HttpContractTests
{
    [Fact]
    public async Task EndpointsRequireAuthenticationAndValidateInput()
    {
        await using var app = await Host();
        using var client = app.GetTestClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/places/search?query=Warszawa")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/trips/route-preview", new { stops = new object[0] })).StatusCode);
        client.DefaultRequestHeaders.Add("X-Test-User", "yes");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/places/search?query=Wa")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/places/search?query=Warszawa&limit=11")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/places/search?query=Warszawa&language=bad")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/trips/route-preview", new { stops = (object?)null })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/trips/route-preview", new
        {
            stops = new[] { new { name = "Invalid", latitude = 91, longitude = 0 } }
        })).StatusCode);
        var empty = await client.PostAsJsonAsync("/api/trips/route-preview", new { stops = new object[0] });
        Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
        var result = await empty.Content.ReadFromJsonAsync<RoutePreviewDto>();
        Assert.Equal(0, result!.TotalDistanceMeters);
        Assert.Contains("Geoapify", result.Attribution);
    }

    [Fact]
    public async Task PreviewRateLimitAndProviderProblemDetailsAreExposed()
    {
        await using var app = await Host();
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Test-User", "yes");
        var error = await client.GetAsync("/api/places/search?query=Warszawa");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, error.StatusCode);
        using var problem = JsonDocument.Parse(await error.Content.ReadAsStringAsync());
        Assert.Equal("/errors/Routing.NotConfigured", problem.RootElement.GetProperty("type").GetString());
        for (var i = 0; i < 10; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/trips/route-preview", new { stops = new object[0] })).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests,
            (await client.PostAsJsonAsync("/api/trips/route-preview", new { stops = new object[0] })).StatusCode);
    }

    [Fact]
    public async Task OpenApiIncludesRoutingPlaceContractsAndFailures()
    {
        await using var app = await Host();
        using var client = app.GetTestClient();
        using var schema = JsonDocument.Parse(await client.GetStringAsync("/swagger/v1/swagger.json"));
        var paths = schema.RootElement.GetProperty("paths");
        var preview = paths.GetProperty("/api/trips/route-preview").GetProperty("post");
        Assert.Contains("Oblicza", preview.GetProperty("summary").GetString());
        Assert.True(preview.GetProperty("responses").TryGetProperty("504", out _));
        Assert.True(paths.GetProperty("/api/places/search").GetProperty("get").GetProperty("responses").TryGetProperty("429", out _));
        Assert.True(schema.RootElement.GetProperty("components").GetProperty("schemas").TryGetProperty("RoutePreviewDto", out _));
    }

    // TestServer hosts only controllers and middleware: no Program, database startup, seeds or external HTTP.
    private static async Task<WebApplication> Host()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.Logging.ClearProviders();
        builder.WebHost.UseTestServer();
        builder.Services.AddControllers().AddApplicationPart(typeof(PlacesController).Assembly);
        builder.Services.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions, TestAuth>("Test", _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddCustomRateLimiter();
        builder.Services.AddCustomSwagger();
        builder.Services.AddSingleton<IRouteService, EmptyRoute>();
        builder.Services.AddSingleton<IGeoapifyClient, UnconfiguredProvider>();
        // Preview only invokes IRouteService; no persistence dependency is used by these HTTP tests.
        builder.Services.AddSingleton<ITripService>(services => new TripService(null!, null!,
            NullLogger<TripService>.Instance, services.GetRequiredService<IRouteService>()));
        var app = builder.Build();
        app.UseSwagger();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRateLimiter();
        app.MapControllers();
        await app.StartAsync();
        return app;
    }

    private sealed class EmptyRoute : IRouteService
    {
        public Task<ServiceResult<RoutePreviewDto>> CalculateAsync(List<TripStopInputDto>? stops, CancellationToken cancellationToken)
            => Task.FromResult(ServiceResult<RoutePreviewDto>.Success(new()));
    }

    private sealed class UnconfiguredProvider : IGeoapifyClient
    {
        public Task<PlaceSearchDto> SearchAsync(string query, int limit, string language, CancellationToken cancellationToken)
            => throw new RoutingException("Routing.NotConfigured", "Not configured", HttpStatusCode.ServiceUnavailable);
        public Task<RoadRoute> DriveAsync(double[] start, double[] end, CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }

    private sealed class TestAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.ContainsKey("X-Test-User")) return Task.FromResult(AuthenticateResult.NoResult());
            var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,
                "e79e06a4-f202-4411-a639-754ae752a23a")], "Test"));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, "Test")));
        }
    }
}
