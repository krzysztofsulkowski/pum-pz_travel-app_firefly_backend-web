using Firefly.Api.Models.Dto.Trips;
using Firefly.Api.Services.Results;

namespace Firefly.Api.Services.Interfaces;

public interface IRouteService
{
    Task<ServiceResult<RoutePreviewDto>> CalculateAsync(List<TripStopInputDto>? stops,
        CancellationToken cancellationToken = default);
}
