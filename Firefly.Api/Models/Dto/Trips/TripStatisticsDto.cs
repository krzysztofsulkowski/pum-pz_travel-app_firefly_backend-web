using System.ComponentModel.DataAnnotations;

namespace Firefly.Api.Models.Dto.Trips;

public class TripStatisticsQueryDto
{
    /// <summary>Rok 1–9999; brak wartości oznacza całą historię, także podróże bez dat.</summary>
    [Range(1, 9999, ErrorMessage = "Rok musi należeć do zakresu 1–9999.")]
    public int? Year { get; set; }
}

public class TripStatisticsDto
{
    public int? Year { get; init; }
    public int TripCount { get; init; }
    /// <summary>Unikalne kody państw z co najmniej jedną wizytą; bez samego tranzytu.</summary>
    public int VisitedCountryCount { get; init; }
    /// <summary>Liczba zapisanych punktów; powtórne wizyty są liczone osobno.</summary>
    public int PlaceCount { get; init; }
    public double TotalDistanceKilometers { get; init; }
    public TransportDistanceKilometersDto DistanceByTransportKilometers { get; init; } = new();
}

public class TransportDistanceKilometersDto
{
    public double Car { get; init; }
    public double Plane { get; init; }
    public double Train { get; init; }
    /// <summary>Pozostałe i nieznane środki transportu oraz nieprzypisany dystans starszych podróży.</summary>
    public double Other { get; init; }
}
