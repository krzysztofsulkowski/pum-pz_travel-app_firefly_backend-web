using System.Linq.Expressions;
using Firefly.Api.Models.DatabaseModels;
using Firefly.Api.Models.Dto.Trips;

namespace Firefly.Api.Services.Trips;

internal static class TripProjections
{
    public static readonly Expression<Func<Trip, TripListItemDto>> ListItem =
        t => new TripListItemDto
        {
            Id = t.Id,
            Title = t.Title,
            Description = t.Description,
            StartDate = t.StartDate,
            EndDate = t.EndDate,
            TotalDistanceMeters = t.TotalDistanceMeters,
            TotalDurationSeconds = t.TotalDurationSeconds,
            StopsCount = t.Stops.Count(),
            Countries = t.Countries
                        .OrderBy(c => c.IsTransitOnly)
                        .ThenBy(c => c.CountryCode)
                        .Select(c => new TripCountryDto(c.CountryCode, c.CountryName, c.IsTransitOnly))
                        .ToList(),
            CreatedAt = t.CreatedAt,
            UpdatedAt = t.UpdatedAt
        };

    public static readonly Expression<Func<Trip, TripDetailsDto>> Details =
        t => new TripDetailsDto
        {
            Id = t.Id,
            Title = t.Title,
            Description = t.Description,
            StartDate = t.StartDate,
            EndDate = t.EndDate,
            TotalDistanceMeters = t.TotalDistanceMeters,
            TotalDurationSeconds = t.TotalDurationSeconds,
            RouteGeometry = t.RouteGeometry,
            CreatedAt = t.CreatedAt,
            UpdatedAt = t.UpdatedAt,
            Stops = t.Stops
                    .OrderBy(s => s.OrderIndex)
                    .Select(s => new TripStopDto
                    {
                        Id = s.Id,
                        OrderIndex = s.OrderIndex,
                        Name = s.Name,
                        Description = s.Description,
                        LocationName = s.LocationName,
                        Latitude = s.Latitude,
                        Longitude = s.Longitude,
                        CountryCode = s.CountryCode,
                        CountryName = s.CountryName,
                        ExternalPlaceId = s.ExternalPlaceId,
                        ArrivalDate = s.ArrivalDate,
                        DepartureDate = s.DepartureDate,
                        TransportModeId = s.TransportModeId,
                        TransportModeCode = s.TransportMode != null ? s.TransportMode.Code : null,
                        TransportModeName = s.TransportMode != null ? s.TransportMode.Name : null,
                        DistanceFromPreviousMeters = s.DistanceFromPreviousMeters,
                        DurationFromPreviousSeconds = s.DurationFromPreviousSeconds
                    })
                    .ToList(),
            Countries = t.Countries
                    .OrderBy(c => c.IsTransitOnly)
                    .ThenBy(c => c.CountryCode)
                    .Select(c => new TripCountryDto(c.CountryCode, c.CountryName, c.IsTransitOnly))
                    .ToList()
        };
}
