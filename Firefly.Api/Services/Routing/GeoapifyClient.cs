using System.Net;
using System.Text.Json;
using Firefly.Api.Models.Dto.Trips;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Firefly.Api.Services.Routing;

public record RoadRoute(double DistanceMeters, int DurationSeconds, RouteGeometryDto Geometry);

public interface IGeoapifyClient
{
    Task<PlaceSearchDto> SearchAsync(string query, int limit, string language, CancellationToken cancellationToken);
    Task<RoadRoute> DriveAsync(double[] start, double[] end, CancellationToken cancellationToken);
}

public sealed class GeoapifyClient(IHttpClientFactory clients, IOptions<RoutingSettings> settings) : IGeoapifyClient, IDisposable
{
    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = 32 * 1024 * 1024 });
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTimeOffset _nextRequest;
    private DateTimeOffset _blockedUntil;

    public Task<PlaceSearchDto> SearchAsync(string query, int limit, string language, CancellationToken cancellationToken)
        => GetAsync("geocode/autocomplete", $"text={Uri.EscapeDataString(query)}&type=city&format=json&limit={limit}&lang={language}",
            root => new PlaceSearchDto(root.GetProperty("results").EnumerateArray().Select(p =>
            {
                var countryCode = RequiredText(p.GetProperty("country_code")).ToUpperInvariant();
                if (countryCode.Length != 2 || !countryCode.All(char.IsAsciiLetter)) throw new JsonException();
                return new PlaceSuggestionDto(
                    RequiredText(p.TryGetProperty("city", out var city) ? city : p.GetProperty("name")),
                    RequiredText(p.GetProperty("formatted")),
                    Coordinate(p.GetProperty("lat"), 90), Coordinate(p.GetProperty("lon"), 180), countryCode,
                    RequiredText(p.GetProperty("country")), p.TryGetProperty("place_id", out var id) ? id.GetString() : null);
            }).ToList()), cancellationToken);

    public Task<RoadRoute> DriveAsync(double[] start, double[] end, CancellationToken cancellationToken)
    {
        var waypoints = FormattableString.Invariant($"{start[1]:R},{start[0]:R}|{end[1]:R},{end[0]:R}");
        return GetAsync("routing", $"waypoints={Uri.EscapeDataString(waypoints)}&mode=drive&units=metric", root =>
        {
            var features = root.GetProperty("features");
            if (features.GetArrayLength() == 0)
                throw new RoutingException("Routing.NoRoadRoute", "Nie znaleziono trasy drogowej.", HttpStatusCode.UnprocessableEntity);
            var feature = features[0];
            var properties = feature.GetProperty("properties");
            var distance = properties.GetProperty("distance").GetDouble();
            var time = properties.GetProperty("time").GetDouble();
            if (!double.IsFinite(distance) || distance < 0 || distance > 100_000_000
                || !double.IsFinite(time) || time < 0 || time > int.MaxValue)
                throw new JsonException();
            var geometry = feature.GetProperty("geometry");
            if (geometry.GetProperty("type").GetString() != "MultiLineString") throw new JsonException();
            var lines = geometry.GetProperty("coordinates").EnumerateArray()
                .Select(line => line.EnumerateArray().Select(p => p.GetArrayLength() >= 2 ? new[]
                {
                    Coordinate(p[0], 180), Coordinate(p[1], 90)
                } : throw new JsonException()).ToArray()).ToArray();
            if (lines.Length == 0 || lines.Any(line => line.Length < 2) || lines.Sum(line => line.Length) > 100000)
                throw new JsonException();
            var split = lines.SelectMany(line => RouteGeometry.SplitDateLine(line).Coordinates).ToArray();
            return new RoadRoute(distance, checked((int)Math.Ceiling(time)), new("MultiLineString", split));
        }, cancellationToken);
    }

    private async Task<T> GetAsync<T>(string endpoint, string query, Func<JsonElement, T> parse, CancellationToken cancellationToken)
        where T : class
    {
        var key = endpoint + "?" + query;
        if (_cache.TryGetValue<T>(key, out var cached)) return cached!;
        if (string.IsNullOrWhiteSpace(settings.Value.ApiKey))
            throw new RoutingException("Routing.NotConfigured", "Brak konfiguracji usługi geokodowania/tras drogowych.", HttpStatusCode.ServiceUnavailable);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(settings.Value.TimeoutSeconds, 1, 30)));
        var acquired = false;
        try
        {
            await _gate.WaitAsync(timeout.Token);
            acquired = true;
            if (_cache.TryGetValue<T>(key, out cached)) return cached!;
            if (_blockedUntil > DateTimeOffset.UtcNow)
                throw new RoutingException("Routing.ProviderLimited", "Limit usługi mapowej. Spróbuj ponownie później.", HttpStatusCode.ServiceUnavailable);
            var delay = _nextRequest - DateTimeOffset.UtcNow;
            if (delay > TimeSpan.Zero) await Task.Delay(delay, timeout.Token);
            _nextRequest = DateTimeOffset.UtcNow.AddMilliseconds(250);

            using var client = clients.CreateClient("Geoapify");
            using var response = await client.GetAsync(key + "&apiKey=" + Uri.EscapeDataString(settings.Value.ApiKey), timeout.Token);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var retry = response.Headers.RetryAfter?.Delta
                    ?? (response.Headers.RetryAfter?.Date - DateTimeOffset.UtcNow) ?? TimeSpan.FromMinutes(1);
                _blockedUntil = DateTimeOffset.UtcNow.AddSeconds(Math.Clamp(retry.TotalSeconds, 1, 3600));
                throw new RoutingException("Routing.ProviderLimited", "Limit usługi mapowej. Spróbuj ponownie później.", HttpStatusCode.ServiceUnavailable);
            }

            if (endpoint == "routing" && response.StatusCode == HttpStatusCode.BadRequest)
                throw new RoutingException("Routing.NoRoadRoute", "Nie można wyznaczyć trasy dla wskazanych punktów.", HttpStatusCode.UnprocessableEntity);
            if (!response.IsSuccessStatusCode)
                throw new RoutingException("Routing.ProviderUnavailable", "Usługa mapowa jest niedostępna.", HttpStatusCode.BadGateway);

            var payload = await response.Content.ReadAsStringAsync(timeout.Token);
            using var document = JsonDocument.Parse(payload);
            var result = parse(document.RootElement);
            _cache.Set(key, result, new MemoryCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(Math.Clamp(settings.Value.CacheMinutes, 1, 1440)),
                Size = Math.Max(1024, payload.Length * 4L)
            });
            return result;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new RoutingException("Routing.Timeout", "Przekroczono czas oczekiwania na usługę mapową.", HttpStatusCode.GatewayTimeout);
        }
        catch (HttpRequestException)
        {
            throw new RoutingException("Routing.ProviderUnavailable", "Nie udało się połączyć z usługą mapową.", HttpStatusCode.BadGateway);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException)
        {
            throw new RoutingException("Routing.InvalidResponse", "Usługa mapowa zwróciła nieprawidłową odpowiedź.", HttpStatusCode.BadGateway);
        }
        finally
        {
            if (acquired) _gate.Release();
        }
    }

    private static double Coordinate(JsonElement value, int bound)
    {
        var number = value.GetDouble();
        if (!double.IsFinite(number) || Math.Abs(number) > bound) throw new JsonException();
        return number;
    }

    private static string RequiredText(JsonElement value)
    {
        var text = value.GetString();
        return string.IsNullOrWhiteSpace(text) ? throw new JsonException() : text;
    }

    public void Dispose()
    {
        _cache.Dispose();
        _gate.Dispose();
    }
}
