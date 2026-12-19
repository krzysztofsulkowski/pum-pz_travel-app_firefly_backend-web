using Firefly.Api.Models.Dto;
using Firefly.Api.Models.Dto.Community;
using Firefly.Api.Models.Dto.Trips;
using Firefly.Api.Services.Results;

namespace Firefly.Api.Services.Interfaces;

public interface ICommunityService
{
    Task<ServiceResult<PagedResult<PublicProfileDto>>> SearchAsync(CommunitySearchQueryDto query, CancellationToken cancellationToken);
    Task<ServiceResult<PublicProfileDto>> GetProfileAsync(Guid userId, CancellationToken cancellationToken);
    Task<ServiceResult<PagedResult<TripListItemDto>>> GetTripsAsync(Guid userId, CommunityPageQueryDto query, CancellationToken cancellationToken);
    Task<ServiceResult<TripDetailsDto>> GetTripAsync(Guid userId, Guid tripId, CancellationToken cancellationToken);
    Task<ServiceResult<PublicTripRouteDto>> GetRouteAsync(Guid userId, Guid tripId, CancellationToken cancellationToken);
}
