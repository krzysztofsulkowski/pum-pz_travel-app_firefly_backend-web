using System.Text.Json;
using Firefly.Api.Models;
using Firefly.Api.Models.Dto.Trips;
using Firefly.Api.Services.Errors;
using Firefly.Api.Services.Interfaces;
using Firefly.Api.Services.Results;
using Microsoft.EntityFrameworkCore;

namespace Firefly.Api.Services.Routing;

public sealed class RouteService(FireflyDbContext context, IGeoapifyClient geoapify, CountryLookup countries) : IRouteService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<ServiceResult<RoutePreviewDto>> CalculateAsync(List<TripStopInputDto>? stops,
        CancellationToken cancellationToken = default)
    {
        if (stops == null || stops.Count > 50 || stops.Any(s => s == null || !double.IsFinite(s.Latitude)
            || !double.IsFinite(s.Longitude) || Math.Abs(s.Latitude) > 90 || Math.Abs(s.Longitude) > 180))
            return ServiceResult<RoutePreviewDto>.Failure(new ServiceError("Routing.InvalidStops", "Podaj maksymalnie 50 punktów z poprawnymi współrzędnymi."));

        var ids = stops.Where(s => s.TransportModeId.HasValue).Select(s => s.TransportModeId!.Value).Distinct().ToList();
        var modes = ids.Count == 0 ? new Dictionary<Guid, string>() : await context.TransportModes.AsNoTracking()
            .Where(m => m.IsActive && ids.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.Code, cancellationToken);
        if (ids.Any(id => !modes.ContainsKey(id))) return ServiceResult<RoutePreviewDto>.Failure(TripErrors.InvalidTransportMode());

        var legs = new List<RouteLegDto>();
        var routeStops = new List<RouteStopDto>();
        var detected = new Dictionary<string, TripCountryDto>(StringComparer.OrdinalIgnoreCase);
        var warnings = new List<string>();
        try
        {
            for (var i = 0; i < stops.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var stop = stops[i];
                var country = countries.At(stop.Latitude, stop.Longitude);
                if (country != null) detected[country.CountryCode] = country;
                else warnings.Add($"CountryUnknown:{i}");

                var distance = 0.0;
                int? duration = i == 0 ? 0 : null;
                if (i > 0)
                {
                    var previous = stops[i - 1];
                    double[] start = [previous.Longitude, previous.Latitude];
                    double[] end = [stop.Longitude, stop.Latitude];
                    var mode = stop.TransportModeId.HasValue ? modes[stop.TransportModeId.Value].ToLowerInvariant() : "other";
                    RouteGeometryDto geometry;
                    if (mode == "car" && RouteGeometry.Distance(start, end) > 0.01)
                    {
                        var road = await geoapify.DriveAsync(start, end, cancellationToken);
                        distance = road.DistanceMeters;
                        duration = road.DurationSeconds;
                        geometry = road.Geometry;
                    }
                    else
                    {
                        distance = RouteGeometry.Distance(start, end);
                        duration = distance < 0.01 ? 0 : null;
                        geometry = RouteGeometry.Connection(start, end, mode == "plane");
                        if (mode != "plane") warnings.Add($"SimplifiedConnection:{i - 1}:{i}");
                    }

                    legs.Add(new(i - 1, i, mode, distance, duration, geometry));
                    if (mode != "plane")
                        foreach (var transit in countries.Along(geometry))
                            detected.TryAdd(transit.CountryCode, transit);
                }

                routeStops.Add(new(i, country?.CountryCode, country?.CountryName, distance, duration));
            }
        }
        catch (RoutingException ex)
        {
            return ServiceResult<RoutePreviewDto>.Failure(ex.Error, ex.StatusCode);
        }

        var totalTime = legs.All(l => l.DurationSeconds.HasValue) ? legs.Sum(l => (long)l.DurationSeconds!.Value) : (long?)null;
        var geometryJson = legs.Count == 0 ? null : JsonSerializer.Serialize(new
        {
            type = "FeatureCollection",
            features = legs.Select(l => new
            {
                type = "Feature",
                properties = new { l.FromStopIndex, l.ToStopIndex, l.TransportModeCode, l.DistanceMeters, l.DurationSeconds },
                geometry = l.Geometry
            })
        }, JsonOptions);

        return ServiceResult<RoutePreviewDto>.Success(new()
        {
            TotalDistanceMeters = legs.Sum(l => l.DistanceMeters),
            TotalDurationSeconds = totalTime is >= 0 and <= int.MaxValue ? (int)totalTime : null,
            RouteGeometry = geometryJson,
            Legs = legs,
            Stops = routeStops,
            Countries = detected.Values.OrderBy(c => c.IsTransitOnly).ThenBy(c => c.CountryCode).ToList(),
            Warnings = warnings
        });
    }
}
