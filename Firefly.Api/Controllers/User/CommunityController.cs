using Firefly.Api.Models.Dto;
using Firefly.Api.Models.Dto.Community;
using Firefly.Api.Models.Dto.Trips;
using Firefly.Api.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Firefly.Api.Controllers;

/// <summary>Publiczne profile i zapisane podróże w trybie do odczytu.</summary>
/// <remarks>Wszystkie odczyty wymagają JWT. Profil prywatny: 403 Community.ProfilePrivate bez danych; brak profilu/podróży: 404. Dane nie są cache'owane.</remarks>
[ApiController, Authorize, Route("api/community/users"), Produces("application/json")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(StatusCodes.Status400BadRequest)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
[ProducesResponseType(StatusCodes.Status404NotFound)]
[ProducesResponseType(StatusCodes.Status429TooManyRequests)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
public class CommunityController(ICommunityService community) : FireflyBaseController
{
    /// <summary>Wyszukuje wyłącznie profile publiczne po nazwie, bez rozróżniania wielkości liter.</summary>
    /// <remarks>Query: 2–100 znaków po trim; znaki % i _ są dosłowne. Page: 1–1000000, PageSize: 1–100 (domyślnie 20). Limit 30/min/użytkownika.</remarks>
    [HttpGet, EnableRateLimiting("CommunitySearchPolicy")]
    [ProducesResponseType(typeof(PagedResult<PublicProfileDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Search([FromQuery] CommunitySearchQueryDto request, CancellationToken cancellationToken)
        => HandleServiceResult(await community.SearchAsync(request, cancellationToken));

    /// <summary>Pobiera publiczną nazwę i awatar użytkownika, bez prywatnych danych konta.</summary>
    [HttpGet("{userId:guid}"), EnableRateLimiting("CommunityReadPolicy")]
    [ProducesResponseType(typeof(PublicProfileDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Profile(Guid userId, CancellationToken cancellationToken)
        => HandleServiceResult(await community.GetProfileAsync(userId, cancellationToken));

    /// <summary>Pobiera stronę zapisanych podróży publicznego użytkownika.</summary>
    /// <remarks>Sortowanie: createdAt malejąco, następnie id. Lista nie zawiera geometrii. Profil jest sprawdzany ponownie w każdym żądaniu.</remarks>
    [HttpGet("{userId:guid}/trips"), EnableRateLimiting("CommunityReadPolicy")]
    [ProducesResponseType(typeof(PagedResult<TripListItemDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Trips(Guid userId, [FromQuery] CommunityPageQueryDto query, CancellationToken cancellationToken)
        => HandleServiceResult(await community.GetTripsAsync(userId, query, cancellationToken));

    /// <summary>Pobiera szczegóły podróży należącej do wskazanego publicznego użytkownika.</summary>
    /// <remarks>TripDetailsDto zawiera zapisane punkty i routeGeometry: nullable JSON-string FeatureCollection, WGS84 [longitude, latitude]. Brak ponownego trasowania.</remarks>
    [HttpGet("{userId:guid}/trips/{tripId:guid}"), EnableRateLimiting("CommunityReadPolicy")]
    [ProducesResponseType(typeof(TripDetailsDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Trip(Guid userId, Guid tripId, CancellationToken cancellationToken)
        => HandleServiceResult(await community.GetTripAsync(userId, tripId, cancellationToken));

    /// <summary>Pobiera samą zapisaną geometrię podróży i atrybucję do mapy.</summary>
    /// <remarks>Brak geometrii: 200 z routeGeometry=null. Punkty są dostępne w szczegółach. Widoczność i właściciel są sprawdzane także dla tego URL.</remarks>
    [HttpGet("{userId:guid}/trips/{tripId:guid}/route"), EnableRateLimiting("CommunityReadPolicy")]
    [ProducesResponseType(typeof(PublicTripRouteDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Route(Guid userId, Guid tripId, CancellationToken cancellationToken)
        => HandleServiceResult(await community.GetRouteAsync(userId, tripId, cancellationToken));
}
