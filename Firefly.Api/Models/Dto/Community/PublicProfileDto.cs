using System.ComponentModel.DataAnnotations;

namespace Firefly.Api.Models.Dto.Community;

public class CommunityPageQueryDto
{
    [Range(1, 1000000)]
    public int Page { get; set; } = 1;
    [Range(1, 100)]
    public int PageSize { get; set; } = 20;
}

public class CommunitySearchQueryDto : CommunityPageQueryDto
{
    [Required, StringLength(100, MinimumLength = 2)]
    public string Query { get; set; } = string.Empty;
}

/// <summary>Wyłącznie publiczna tożsamość; bez e-maila, danych logowania i ról.</summary>
public class PublicProfileDto
{
    public Guid Id { get; init; }
    public string UserName { get; init; } = string.Empty;
    public string? AvatarUrl { get; init; }
    public bool IsPublic => true;
}

public class PublicTripRouteDto
{
    public Guid TripId { get; init; }
    /// <summary>Zapisany GeoJSON FeatureCollection jako JSON-string; null dla starszych podróży bez geometrii.</summary>
    public string? RouteGeometry { get; init; }
    public string RoutingAttribution => global::Firefly.Api.Models.Dto.Trips.RoutingAttribution.Text;
}
