using System.Net;
using System.Text;
using Firefly.Api.Services.Routing;
using Microsoft.Extensions.Options;

namespace Firefly.Api.Tests;

public class GeoapifyClientTests
{
    private const string SearchJson = """
        {"results":[{"city":"Wrocław","formatted":"Wrocław, Poland","lat":51.1079,"lon":17.0385,
        "country_code":"pl","country":"Poland","place_id":"id"}]}
        """;
    private const string RoadJson = """
        {"features":[{"properties":{"distance":123456.7,"time":3600.2},
        "geometry":{"type":"MultiLineString","coordinates":[[[17,51],[18,52]]]}}]}
        """;

    [Fact]
    public async Task AutocompleteEncodesQueryAndCachesConcurrentRequests()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(Json(SearchJson)));
        using var client = Create(handler);
        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => client.SearchAsync("Łódź &x=1", 5, "pl", default)));
        Assert.Equal(1, handler.Calls);
        Assert.Contains("type=city", handler.LastUri!.Query);
        Assert.Contains("%26x%3D1", handler.LastUri.Query);
        Assert.Equal("PL", results[0].Places[0].CountryCode);
        Assert.Equal(51.1079, results[0].Places[0].Latitude);
        Assert.Contains("Geoapify", results[0].Attribution);
    }

    [Fact]
    public async Task RoadMetricsGeometryAndCoordinateOrderAreParsed()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(Json(RoadJson)));
        using var client = Create(handler);
        var result = await client.DriveAsync([17, 51], [18, 52], default);
        Assert.Contains("51%2C17%7C52%2C18", handler.LastUri!.Query);
        Assert.Equal(123456.7, result.DistanceMeters);
        Assert.Equal(3601, result.DurationSeconds);
        Assert.Equal(17, result.Geometry.Coordinates[0][0][0]);
    }

    [Theory]
    [InlineData(429, 503, "Routing.ProviderLimited")]
    [InlineData(500, 502, "Routing.ProviderUnavailable")]
    [InlineData(403, 502, "Routing.ProviderUnavailable")]
    public async Task ProviderErrorsAreSafeAndNotCached(int upstream, int expected, string code)
    {
        var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage((HttpStatusCode)upstream)
        {
            Content = new StringContent("secret-provider-details")
        }));
        using var client = Create(handler);
        var error = await Assert.ThrowsAsync<RoutingException>(() => client.SearchAsync("Warszawa", 5, "pl", default));
        Assert.Equal((HttpStatusCode)expected, error.StatusCode);
        Assert.Equal(code, error.Error.Code);
        Assert.DoesNotContain("secret", error.Message);
        if (upstream == 429)
        {
            await Assert.ThrowsAsync<RoutingException>(() => client.SearchAsync("Berlin", 5, "pl", default));
            Assert.Equal(1, handler.Calls);
        }
        else
        {
            await Assert.ThrowsAsync<RoutingException>(() => client.SearchAsync("Warszawa", 5, "pl", default));
            Assert.Equal(2, handler.Calls);
        }
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("{\"results\":[{\"country_code\":\"invalid\"}]}")]
    public async Task MalformedResponsesAreRejected(string payload)
    {
        using var client = Create(new StubHandler((_, _) => Task.FromResult(Json(payload))));
        var error = await Assert.ThrowsAsync<RoutingException>(() => client.SearchAsync("Warszawa", 5, "pl", default));
        Assert.Equal("Routing.InvalidResponse", error.Error.Code);
    }

    [Theory]
    [InlineData("{\"features\":[{\"properties\":{\"distance\":1,\"time\":1},\"geometry\":{\"type\":\"MultiLineString\",\"coordinates\":[[[],[]]]}}]}")]
    [InlineData("{\"features\":[{\"properties\":{\"distance\":1e300,\"time\":1},\"geometry\":{\"type\":\"MultiLineString\",\"coordinates\":[[[17,51],[18,52]]]}}]}")]
    public async Task MalformedRoadGeometryAndUnreasonableDistanceAreRejected(string payload)
    {
        using var client = Create(new StubHandler((_, _) => Task.FromResult(Json(payload))));
        var error = await Assert.ThrowsAsync<RoutingException>(() => client.DriveAsync([17, 51], [18, 52], default));
        Assert.Equal("Routing.InvalidResponse", error.Error.Code);
    }

    [Fact]
    public async Task MissingConfigurationAndNoRoadRouteAreExplicitErrors()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(Json("{\"features\":[]}")));
        using var missing = Create(handler, "");
        var configuration = await Assert.ThrowsAsync<RoutingException>(() => missing.SearchAsync("Warszawa", 5, "pl", default));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, configuration.StatusCode);
        Assert.Equal(0, handler.Calls);
        using var client = Create(handler);
        var noRoute = await Assert.ThrowsAsync<RoutingException>(() => client.DriveAsync([0, 0], [1, 1], default));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, noRoute.StatusCode);
    }

    [Fact]
    public async Task TimeoutMapsTo504AndCallerCancellationPropagates()
    {
        var handler = new StubHandler(async (_, token) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return Json(SearchJson);
        });
        using var client = Create(handler);
        var timeout = await Assert.ThrowsAsync<RoutingException>(() => client.SearchAsync("Warszawa", 5, "pl", default));
        Assert.Equal(HttpStatusCode.GatewayTimeout, timeout.StatusCode);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.SearchAsync("Warszawa", 5, "pl", cancelled.Token));
    }

    private static HttpResponseMessage Json(string content) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(content, Encoding.UTF8, "application/json")
    };

    private static GeoapifyClient Create(StubHandler handler, string key = "test-key")
        => new(new Factory(handler), Options.Create(new RoutingSettings { ApiKey = key, TimeoutSeconds = 1 }));

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false)
        {
            BaseAddress = new Uri("https://api.geoapify.com/v1/")
        };
    }

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public Uri? LastUri { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            LastUri = request.RequestUri;
            return send(request, cancellationToken);
        }
    }
}
