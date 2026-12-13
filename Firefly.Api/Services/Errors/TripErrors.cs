namespace Firefly.Api.Services.Errors;

public static class TripErrors
{
    public static ServiceError InvalidDateRange() => new(
        "Trip.InvalidDateRange", "Data zakończenia podróży nie może być wcześniejsza niż data rozpoczęcia.");

    public static ServiceError InvalidStopDateRange(string stopName) => new(
        "Trip.InvalidStopDateRange", $"Dla punktu '{stopName}' data odjazdu nie może być wcześniejsza niż data przyjazdu.");

    public static ServiceError InvalidTransportMode() => new(
        "Trip.InvalidTransportMode", "Wybrany środek transportu nie istnieje lub jest nieaktywny.");
}