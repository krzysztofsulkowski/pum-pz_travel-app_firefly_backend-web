using Firefly.Api.Models.Dto.Trips;

namespace Firefly.Api.Services.Routing;

public static class RouteGeometry
{
    private const double EarthRadiusMeters = 6371008.8;

    public static double Distance(double[] start, double[] end)
    {
        var a = Vector(start);
        var b = Vector(end);
        var cross = Cross(a, b);
        return EarthRadiusMeters * Math.Atan2(Math.Sqrt(Dot(cross, cross)), Math.Clamp(Dot(a, b), -1, 1));
    }

    public static RouteGeometryDto Connection(double[] start, double[] end, bool flight)
    {
        if (!flight) return SplitDateLine([start, end]);

        var a = Vector(start);
        var b = Vector(end);
        var angle = Distance(start, end) / EarthRadiusMeters;
        if (angle < 1e-10) return SplitDateLine([start, end]);

        var tangent = b.Zip(a, (y, x) => y - x * Math.Cos(angle)).ToArray();
        var length = Math.Sqrt(Dot(tangent, tangent));
        if (length < 1e-10)
        {
            tangent = Cross(a, Math.Abs(a[2]) < 0.9 ? [0, 0, 1] : [0, 1, 0]);
            length = Math.Sqrt(Dot(tangent, tangent));
        }

        tangent = tangent.Select(v => v / length).ToArray();
        var count = Math.Max(2, (int)Math.Ceiling(angle * EarthRadiusMeters / 50000));
        var points = new List<double[]> { start };
        for (var i = 1; i < count; i++)
        {
            var t = angle * i / count;
            var v = a.Zip(tangent, (x, y) => x * Math.Cos(t) + y * Math.Sin(t)).ToArray();
            points.Add([Math.Atan2(v[1], v[0]) * 180 / Math.PI,
                Math.Atan2(v[2], Math.Sqrt(v[0] * v[0] + v[1] * v[1])) * 180 / Math.PI]);
        }

        points.Add(end);
        return SplitDateLine(points);
    }

    public static RouteGeometryDto SplitDateLine(IEnumerable<double[]> points)
    {
        var lines = new List<double[][]>();
        var line = new List<double[]>();
        foreach (var point in points)
        {
            if (line.Count > 0)
            {
                var previous = line[^1];
                var delta = point[0] - previous[0];
                if (Math.Abs(delta) > 180)
                {
                    var adjusted = point[0] + (delta > 0 ? -360 : 360);
                    var edge = delta > 0 ? -180.0 : 180.0;
                    var lat = previous[1] + (point[1] - previous[1]) * (edge - previous[0]) / (adjusted - previous[0]);
                    line.Add([edge, lat]);
                    lines.Add(line.ToArray());
                    line = [[-edge, lat]];
                }
            }

            line.Add(point);
        }

        if (line.Count >= 2) lines.Add(line.ToArray());
        return new("MultiLineString", lines.ToArray());
    }

    private static double[] Vector(double[] point)
    {
        var lat = point[1] * Math.PI / 180;
        var lon = point[0] * Math.PI / 180;
        return [Math.Cos(lat) * Math.Cos(lon), Math.Cos(lat) * Math.Sin(lon), Math.Sin(lat)];
    }

    private static double Dot(double[] a, double[] b) => a.Zip(b, (x, y) => x * y).Sum();
    private static double[] Cross(double[] a, double[] b) =>
        [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
}
