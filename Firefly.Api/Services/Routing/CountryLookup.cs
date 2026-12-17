using System.IO.Compression;
using System.Text.Json;
using Firefly.Api.Models.Dto.Trips;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.Index.Strtree;

namespace Firefly.Api.Services.Routing;

public sealed class CountryLookup
{
    private readonly GeometryFactory _factory = new(new PrecisionModel(), 4326);
    private readonly STRtree<CountryPolygon> _index = new();

    public CountryLookup()
    {
        using var resource = typeof(CountryLookup).Assembly.GetManifestResourceStream("Firefly.Api.Data.countries.geojson.gz")
            ?? throw new InvalidOperationException("Missing embedded country boundaries.");
        using var gzip = new GZipStream(resource, CompressionMode.Decompress);
        using var document = JsonDocument.Parse(gzip);
        foreach (var feature in document.RootElement.GetProperty("features").EnumerateArray())
        {
            var properties = feature.GetProperty("properties");
            var country = new TripCountryDto(properties.GetProperty("code").GetString()!,
                properties.GetProperty("name").GetString(), false);
            var geometry = feature.GetProperty("geometry");
            var coordinates = geometry.GetProperty("coordinates");
            if (geometry.GetProperty("type").GetString() == "Polygon") AddPolygon(coordinates, country);
            else foreach (var polygon in coordinates.EnumerateArray()) AddPolygon(polygon, country);
        }

        _index.Build();
    }

    public TripCountryDto? At(double latitude, double longitude)
    {
        var point = _factory.CreatePoint(new Coordinate(longitude, latitude));
        return _index.Query(point.EnvelopeInternal)
            .Where(p => p.Prepared.Covers(point))
            .OrderBy(p => p.Country.CountryCode, StringComparer.Ordinal)
            .Select(p => p.Country).FirstOrDefault();
    }

    public IEnumerable<TripCountryDto> Along(RouteGeometryDto geometry)
    {
        var found = new Dictionary<string, TripCountryDto>();
        foreach (var coordinates in geometry.Coordinates)
        {
            var line = _factory.CreateLineString(coordinates.Select(p => new Coordinate(p[0], p[1])).ToArray());
            if (line.Length == 0) continue;
            foreach (var polygon in _index.Query(line.EnvelopeInternal))
            {
                if (found.ContainsKey(polygon.Country.CountryCode) || !polygon.Prepared.Intersects(line)) continue;
                // A mere corner touch does not constitute passage through a country.
                if (polygon.Shape.Intersection(line).Length > 1e-8)
                    found[polygon.Country.CountryCode] = polygon.Country with { IsTransitOnly = true };
            }
        }

        return found.Values;
    }

    private void AddPolygon(JsonElement rings, TripCountryDto country)
    {
        LinearRing Ring(JsonElement ring) => _factory.CreateLinearRing(ring.EnumerateArray()
            .Select(p => new Coordinate(p[0].GetDouble(), p[1].GetDouble())).ToArray());
        var parts = rings.EnumerateArray().ToArray();
        var polygon = _factory.CreatePolygon(Ring(parts[0]), parts.Skip(1).Select(Ring).ToArray());
        Geometry shape = polygon.IsValid ? polygon : polygon.Buffer(0);
        _index.Insert(shape.EnvelopeInternal, new(country, shape, PreparedGeometryFactory.Prepare(shape)));
    }

    private sealed record CountryPolygon(TripCountryDto Country, Geometry Shape, IPreparedGeometry Prepared);
}
