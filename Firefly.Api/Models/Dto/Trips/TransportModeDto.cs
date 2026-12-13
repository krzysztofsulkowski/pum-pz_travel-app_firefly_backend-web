namespace Firefly.Api.Models.Dto.Trips;

public record TransportModeDto(
    Guid Id,
    string Code,
    string Name,
    bool IsRoadRoutable);