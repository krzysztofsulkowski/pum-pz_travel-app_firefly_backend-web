using Firefly.Api.Extensions;
using Firefly.Api.Models;
using Firefly.Api.Models.DatabaseModels;
using Firefly.Api.Models.Dto;
using Firefly.Api.Models.Dto.Trips;
using Firefly.Api.Services.Auth;
using Firefly.Api.Services.Errors;
using Firefly.Api.Services.Interfaces;
using Firefly.Api.Services.Results;
using Microsoft.EntityFrameworkCore;
using System.Net;

namespace Firefly.Api.Services.Trips;

public class TripService : ITripService
{
    private readonly FireflyDbContext _context;
    private readonly ICurrentUserService _currentUserService;
    private readonly ILogger<TripService> _logger;

    private const string ObjectName = "Trip";

    public TripService(
        FireflyDbContext context,
        ICurrentUserService currentUserService,
        ILogger<TripService> logger)
    {
        _context = context;
        _currentUserService = currentUserService;
        _logger = logger;
    }

    public async Task<ServiceResult<List<TransportModeDto>>> GetTransportModesAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            var modes = await _context.TransportModes
                .AsNoTracking()
                .Where(t => t.IsActive)
                .OrderBy(t => t.SortOrder)
                .Select(t => new TransportModeDto(t.Id, t.Code, t.Name, t.IsRoadRoutable))
                .ToListAsync(cancellationToken);

            return ServiceResult<List<TransportModeDto>>.Success(modes);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas pobierania środków transportu.");
            return ServiceResult<List<TransportModeDto>>.Failure(CommonErrors.FetchFailed("TransportModes"));
        }
    }

    public async Task<ServiceResult<PagedResult<TripListItemDto>>> GetMyTripsAsync(
        PagedQueryDto query,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var userId = _currentUserService.UserId;
            var page = query.Page < 1 ? 1 : query.Page;
            var pageSize = Math.Clamp(query.PageSize <= 0 ? 10 : query.PageSize, 1, 100);

            IQueryable<Trip> tripsQuery = _context.Trips
                .AsNoTracking()
                .Where(t => t.UserId == userId);

            if (!string.IsNullOrWhiteSpace(query.Search))
            {
                var pattern = query.Search.Trim().ToContainsPattern();
                tripsQuery = tripsQuery.Where(t =>
                    EF.Functions.ILike(t.Title, pattern, "\\") ||
                    (t.Description != null && EF.Functions.ILike(t.Description, pattern, "\\")));
            }

            var descending = string.Equals(query.SortDirection, "desc", StringComparison.OrdinalIgnoreCase);
            IOrderedQueryable<Trip> ordered = (query.SortBy?.Trim().ToLowerInvariant()) switch
            {
                "title" => descending
                    ? tripsQuery.OrderByDescending(t => t.Title)
                    : tripsQuery.OrderBy(t => t.Title),
                "startdate" => descending
                    ? tripsQuery.OrderByDescending(t => t.StartDate)
                    : tripsQuery.OrderBy(t => t.StartDate),
                "enddate" => descending
                    ? tripsQuery.OrderByDescending(t => t.EndDate)
                    : tripsQuery.OrderBy(t => t.EndDate),
                "distance" or "totaldistancemeters" => descending
                    ? tripsQuery.OrderByDescending(t => t.TotalDistanceMeters)
                    : tripsQuery.OrderBy(t => t.TotalDistanceMeters),
                _ => descending
                    ? tripsQuery.OrderByDescending(t => t.CreatedAt)
                    : tripsQuery.OrderBy(t => t.CreatedAt)
            };

            var totalCount = await tripsQuery.CountAsync(cancellationToken);

            var items = await ordered
                .ThenBy(t => t.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(t => new TripListItemDto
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
                })
                .ToListAsync(cancellationToken);

            return ServiceResult<PagedResult<TripListItemDto>>.Success(new PagedResult<TripListItemDto>
            {
                Items = items,
                TotalCount = totalCount,
                Page = page,
                PageSize = pageSize
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas pobierania listy podróży.");
            return ServiceResult<PagedResult<TripListItemDto>>.Failure(
                CommonErrors.DataProcessingError("Błąd pobierania listy podróży."));
        }
    }

    public async Task<ServiceResult<TripDetailsDto>> GetTripByIdAsync(
        Guid tripId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var userId = _currentUserService.UserId;
            var trip = await FetchTripDetailsAsync(tripId, userId, cancellationToken);

            if (trip == null)
            {
                return ServiceResult<TripDetailsDto>.NotFound(CommonErrors.NotFound(ObjectName, tripId));
            }

            return ServiceResult<TripDetailsDto>.Success(trip);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas pobierania podróży {TripId}", tripId);
            return ServiceResult<TripDetailsDto>.Failure(CommonErrors.FetchFailed(ObjectName));
        }
    }

    public async Task<ServiceResult<TripDetailsDto>> CreateTripAsync(
        CreateTripDto model,
        CancellationToken cancellationToken = default)
    {
        var userId = _currentUserService.UserId;

        var validationError = await ValidateTripInputAsync(
            model.StartDate,
            model.EndDate,
            model.Stops,
            cancellationToken);

        if (validationError != null)
        {
            return ServiceResult<TripDetailsDto>.Failure(validationError);
        }

        var now = DateTime.UtcNow;
        var tripId = Guid.NewGuid();

        var totalDistance = model.TotalDistanceMeters
            ?? (model.Stops.Any(s => s.DistanceFromPreviousMeters.HasValue)
                ? model.Stops.Where(s => s.DistanceFromPreviousMeters.HasValue)
                    .Sum(s => s.DistanceFromPreviousMeters!.Value)
                : null);

        var totalDuration = model.TotalDurationSeconds
            ?? (model.Stops.Any(s => s.DurationFromPreviousSeconds.HasValue)
                ? model.Stops.Where(s => s.DurationFromPreviousSeconds.HasValue)
                    .Sum(s => s.DurationFromPreviousSeconds!.Value)
                : null);

        var trip = new Trip
        {
            Id = tripId,
            UserId = userId,
            Title = model.Title.Trim(),
            Description = string.IsNullOrWhiteSpace(model.Description) ? null : model.Description.Trim(),
            StartDate = NormalizeUtc(model.StartDate),
            EndDate = NormalizeUtc(model.EndDate),
            TotalDistanceMeters = totalDistance,
            TotalDurationSeconds = totalDuration,
            RouteGeometry = string.IsNullOrWhiteSpace(model.RouteGeometry) ? null : model.RouteGeometry.Trim(),
            CreatedAt = now,
            UpdatedAt = now
        };

        var stops = BuildTripStops(tripId, model.Stops, existingStopIds: null);
        var countries = BuildTripCountries(tripId, stops, model.Countries);

        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            _context.Trips.Add(trip);
            if (stops.Count > 0) _context.TripStops.AddRange(stops);
            if (countries.Count > 0) _context.TripCountries.AddRange(countries);

            await _context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            var created = await FetchTripDetailsAsync(tripId, userId, cancellationToken);
            return ServiceResult<TripDetailsDto>.Success(created!);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas tworzenia podróży dla użytkownika {UserId}", userId);
            return ServiceResult<TripDetailsDto>.Failure(
                CommonErrors.CreateFailed(ObjectName),
                HttpStatusCode.InternalServerError);
        }
    }

    public async Task<ServiceResult<TripDetailsDto>> UpdateTripAsync(
        Guid tripId,
        UpdateTripDto model,
        CancellationToken cancellationToken = default)
    {
        var userId = _currentUserService.UserId;

        var validationError = await ValidateTripInputAsync(
            model.StartDate,
            model.EndDate,
            model.Stops,
            cancellationToken);

        if (validationError != null)
        {
            return ServiceResult<TripDetailsDto>.Failure(validationError);
        }

        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var trip = await _context.Trips
                .FirstOrDefaultAsync(t => t.Id == tripId && t.UserId == userId, cancellationToken);

            if (trip == null)
            {
                return ServiceResult<TripDetailsDto>.NotFound(CommonErrors.NotFound(ObjectName, tripId));
            }

            var existingStopIds = await _context.TripStops
                .Where(s => s.TripId == tripId)
                .Select(s => s.Id)
                .ToHashSetAsync(cancellationToken);

            await _context.TripStops
                .Where(s => s.TripId == tripId)
                .ExecuteDeleteAsync(cancellationToken);

            await _context.TripCountries
                .Where(c => c.TripId == tripId)
                .ExecuteDeleteAsync(cancellationToken);

            trip.Title = model.Title.Trim();
            trip.Description = string.IsNullOrWhiteSpace(model.Description) ? null : model.Description.Trim();
            trip.StartDate = NormalizeUtc(model.StartDate);
            trip.EndDate = NormalizeUtc(model.EndDate);
            trip.TotalDistanceMeters = model.TotalDistanceMeters
                ?? (model.Stops.Any(s => s.DistanceFromPreviousMeters.HasValue)
                    ? model.Stops.Where(s => s.DistanceFromPreviousMeters.HasValue)
                        .Sum(s => s.DistanceFromPreviousMeters!.Value)
                    : null);
            trip.TotalDurationSeconds = model.TotalDurationSeconds
                ?? (model.Stops.Any(s => s.DurationFromPreviousSeconds.HasValue)
                    ? model.Stops.Where(s => s.DurationFromPreviousSeconds.HasValue)
                        .Sum(s => s.DurationFromPreviousSeconds!.Value)
                    : null);
            trip.RouteGeometry = string.IsNullOrWhiteSpace(model.RouteGeometry) ? null : model.RouteGeometry.Trim();
            trip.UpdatedAt = DateTime.UtcNow;

            var newStops = BuildTripStops(tripId, model.Stops, existingStopIds);
            var newCountries = BuildTripCountries(tripId, newStops, model.Countries);

            if (newStops.Count > 0) _context.TripStops.AddRange(newStops);
            if (newCountries.Count > 0) _context.TripCountries.AddRange(newCountries);

            await _context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            var updated = await FetchTripDetailsAsync(tripId, userId, cancellationToken);
            return ServiceResult<TripDetailsDto>.Success(updated!);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas aktualizacji podróży {TripId}", tripId);
            return ServiceResult<TripDetailsDto>.Failure(
                CommonErrors.UpdateFailed(ObjectName, tripId),
                HttpStatusCode.InternalServerError);
        }
    }

    public async Task<ServiceResult> DeleteTripAsync(
        Guid tripId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var userId = _currentUserService.UserId;

            var deletedRows = await _context.Trips
                .Where(t => t.Id == tripId && t.UserId == userId)
                .ExecuteDeleteAsync(cancellationToken);

            if (deletedRows == 0)
            {
                return ServiceResult.NotFound(CommonErrors.NotFound(ObjectName, tripId));
            }

            _logger.LogInformation("Użytkownik {UserId} usunął podróż {TripId}.", userId, tripId);
            return ServiceResult.Success();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas usuwania podróży {TripId}", tripId);
            return ServiceResult.Failure(
                CommonErrors.DeleteFailed(ObjectName, tripId),
                HttpStatusCode.InternalServerError);
        }
    }

    public async Task<ServiceResult<List<TripCountryDto>>> GetMyVisitedCountriesAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            var userId = _currentUserService.UserId;

            var rawCountries = await _context.TripCountries
                .AsNoTracking()
                .Where(tc => tc.Trip.UserId == userId)
                .Select(tc => new { tc.CountryCode, tc.CountryName, tc.IsTransitOnly })
                .Distinct()
                .ToListAsync(cancellationToken);

            var countries = rawCountries
                .GroupBy(tc => tc.CountryCode, StringComparer.OrdinalIgnoreCase)
                .Select(g => new TripCountryDto(
                    g.Key,
                    g.Select(x => x.CountryName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)),
                    g.All(x => x.IsTransitOnly)))
                .OrderBy(c => c.IsTransitOnly)
                .ThenBy(c => c.CountryCode)
                .ToList();

            return ServiceResult<List<TripCountryDto>>.Success(countries);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas pobierania odwiedzonych państw.");
            return ServiceResult<List<TripCountryDto>>.Failure(CommonErrors.FetchFailed("VisitedCountries"));
        }
    }

    private async Task<TripDetailsDto?> FetchTripDetailsAsync(
        Guid tripId,
        Guid userId,
        CancellationToken cancellationToken)
    {
        return await _context.Trips
            .AsNoTracking()
            .Where(t => t.Id == tripId && t.UserId == userId)
            .Select(t => new TripDetailsDto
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
            })
            .FirstOrDefaultAsync(cancellationToken);
    }

    private async Task<ServiceError?> ValidateTripInputAsync(
        DateTime? startDate,
        DateTime? endDate,
        List<TripStopInputDto> stops,
        CancellationToken cancellationToken)
    {
        var startUtc = NormalizeUtc(startDate);
        var endUtc = NormalizeUtc(endDate);

        if (startUtc.HasValue && endUtc.HasValue && endUtc.Value < startUtc.Value)
        {
            return TripErrors.InvalidDateRange();
        }

        foreach (var stop in stops)
        {
            var arrival = NormalizeUtc(stop.ArrivalDate);
            var departure = NormalizeUtc(stop.DepartureDate);

            if (arrival.HasValue && departure.HasValue && departure.Value < arrival.Value)
            {
                return TripErrors.InvalidStopDateRange(stop.Name);
            }
        }

        var requestedTransportIds = stops
            .Where(s => s.TransportModeId.HasValue)
            .Select(s => s.TransportModeId!.Value)
            .Distinct()
            .ToList();

        if (requestedTransportIds.Count > 0)
        {
            var validTransportCount = await _context.TransportModes
                .AsNoTracking()
                .CountAsync(tm => tm.IsActive && requestedTransportIds.Contains(tm.Id), cancellationToken);

            if (validTransportCount != requestedTransportIds.Count)
            {
                return TripErrors.InvalidTransportMode();
            }
        }

        return null;
    }

    private static List<TripStop> BuildTripStops(
        Guid tripId,
        List<TripStopInputDto> stopInputs,
        HashSet<Guid>? existingStopIds)
    {
        var result = new List<TripStop>(stopInputs.Count);
        var usedIds = new HashSet<Guid>();

        for (var i = 0; i < stopInputs.Count; i++)
        {
            var input = stopInputs[i];

            var stopId = input.Id.HasValue
                && input.Id.Value != Guid.Empty
                && existingStopIds != null
                && existingStopIds.Contains(input.Id.Value)
                && usedIds.Add(input.Id.Value)
                    ? input.Id.Value
                    : Guid.NewGuid();

            result.Add(new TripStop
            {
                Id = stopId,
                TripId = tripId,
                OrderIndex = i,
                Name = input.Name.Trim(),
                Description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim(),
                LocationName = string.IsNullOrWhiteSpace(input.LocationName) ? null : input.LocationName.Trim(),
                Latitude = input.Latitude,
                Longitude = input.Longitude,
                CountryCode = string.IsNullOrWhiteSpace(input.CountryCode)
                    ? null
                    : input.CountryCode.Trim().ToUpperInvariant(),
                CountryName = string.IsNullOrWhiteSpace(input.CountryName) ? null : input.CountryName.Trim(),
                ExternalPlaceId = string.IsNullOrWhiteSpace(input.ExternalPlaceId) ? null : input.ExternalPlaceId.Trim(),
                ArrivalDate = NormalizeUtc(input.ArrivalDate),
                DepartureDate = NormalizeUtc(input.DepartureDate),
                TransportModeId = input.TransportModeId,
                DistanceFromPreviousMeters = input.DistanceFromPreviousMeters,
                DurationFromPreviousSeconds = input.DurationFromPreviousSeconds
            });
        }

        return result;
    }

    private static List<TripCountry> BuildTripCountries(
        Guid tripId,
        List<TripStop> stops,
        List<TripCountryInputDto>? explicitCountries)
    {
        var countriesByCode = new Dictionary<string, TripCountry>(StringComparer.OrdinalIgnoreCase);

        // Kraje wynikające bezpośrednio z przystanków 
        foreach (var stop in stops)
        {
            if (string.IsNullOrWhiteSpace(stop.CountryCode)) continue;

            var code = stop.CountryCode.Trim().ToUpperInvariant();
            if (!countriesByCode.TryGetValue(code, out var existing))
            {
                countriesByCode[code] = new TripCountry
                {
                    TripId = tripId,
                    CountryCode = code,
                    CountryName = stop.CountryName,
                    IsTransitOnly = false
                };
            }
            else if (string.IsNullOrWhiteSpace(existing.CountryName) && !string.IsNullOrWhiteSpace(stop.CountryName))
            {
                existing.CountryName = stop.CountryName;
            }
        }

        // Dodatkowe kraje przekazane z integracji mapowej 
        if (explicitCountries != null)
        {
            foreach (var country in explicitCountries)
            {
                if (string.IsNullOrWhiteSpace(country.CountryCode)) continue;

                var code = country.CountryCode.Trim().ToUpperInvariant();
                if (!countriesByCode.TryGetValue(code, out var existing))
                {
                    countriesByCode[code] = new TripCountry
                    {
                        TripId = tripId,
                        CountryCode = code,
                        CountryName = string.IsNullOrWhiteSpace(country.CountryName) ? null : country.CountryName.Trim(),
                        IsTransitOnly = country.IsTransitOnly
                    };
                }
                else
                {
                    if (!country.IsTransitOnly)
                    {
                        existing.IsTransitOnly = false;
                    }

                    if (string.IsNullOrWhiteSpace(existing.CountryName) && !string.IsNullOrWhiteSpace(country.CountryName))
                    {
                        existing.CountryName = country.CountryName.Trim();
                    }
                }
            }
        }

        return countriesByCode.Values.ToList();
    }

    private static DateTime? NormalizeUtc(DateTime? value)
    {
        if (!value.HasValue) return null;

        return value.Value.Kind switch
        {
            DateTimeKind.Utc => value.Value,
            DateTimeKind.Local => value.Value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value.Value, DateTimeKind.Utc)
        };
    }
}