using Firefly.Api.Models.Dto;
using Firefly.Api.Models.Dto.Trips;
using Firefly.Api.Services.Results;

namespace Firefly.Api.Services.Interfaces;

public interface ITripService
{
    Task<ServiceResult<TripStatisticsDto>> GetMyStatisticsAsync(int? year, CancellationToken cancellationToken = default);
    Task<ServiceResult<List<TransportModeDto>>> GetTransportModesAsync(CancellationToken cancellationToken = default);
    Task<ServiceResult<PagedResult<TripListItemDto>>> GetMyTripsAsync(PagedQueryDto query, CancellationToken cancellationToken = default);
    Task<ServiceResult<TripDetailsDto>> GetTripByIdAsync(Guid tripId, CancellationToken cancellationToken = default);
    Task<ServiceResult<TripDetailsDto>> CreateTripAsync(CreateTripDto model, CancellationToken cancellationToken = default);
    Task<ServiceResult<TripDetailsDto>> UpdateTripAsync(Guid tripId, UpdateTripDto model, CancellationToken cancellationToken = default);
    Task<ServiceResult> DeleteTripAsync(Guid tripId, CancellationToken cancellationToken = default);
    Task<ServiceResult<List<TripCountryDto>>> GetMyVisitedCountriesAsync(CancellationToken cancellationToken = default);
}
