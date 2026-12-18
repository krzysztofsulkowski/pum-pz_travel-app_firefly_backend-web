using Firefly.Api.Models.Dto;
using Firefly.Api.Models.Dto.Trips;
using Firefly.Api.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Firefly.Api.Controllers;

/// <summary>
/// Zarządzanie podróżami, przystankami, środkami transportu oraz odwiedzonymi państwami.
/// </summary>
[ApiController]
[Authorize]
[Route("api/trips")]
[Produces("application/json")]
public class TripsController : FireflyBaseController
{
    private readonly ITripService _tripService;
    private readonly IRouteService _routeService;

    public TripsController(ITripService tripService, IRouteService routeService)
    {
        _tripService = tripService;
        _routeService = routeService;
    }

    /// <summary>Pobiera statystyki podróży zalogowanego użytkownika dla całej historii lub roku.</summary>
    /// <remarks>
    /// Rok obejmuje pełne podróże przecinające ten rok, zgodnie z globalną mapą mobilną.
    /// Przy jednej dacie używany jest jej rok; podróże bez dat są tylko w całej historii.
    /// Miejsca oznaczają zapisane punkty, także powtórne wizyty. Kraje wyłącznie tranzytowe są pomijane.
    /// Dystanse w kilometrach pochodzą z zapisu, bez ponownego trasowania i proporcjonalnego podziału między lata.
    /// Pozostałe obejmują także nieznany transport i nieprzypisany dystans starszych rekordów.
    /// </remarks>
    [HttpGet("statistics")]
    [ProducesResponseType(typeof(TripStatisticsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetMyStatistics([FromQuery] TripStatisticsQueryDto query, CancellationToken cancellationToken)
        => HandleServiceResult(await _tripService.GetMyStatisticsAsync(query.Year, cancellationToken));

    /// <summary>Oblicza trasę bez zapisu. Transport punktu opisuje odcinek od poprzedniego punktu.</summary>
    /// <remarks>GeoJSON WGS84 używa kolejności longitude, latitude. Dane są ponownie obliczane przy zapisie.</remarks>
    [HttpPost("route-preview"), EnableRateLimiting("RoutePreviewPolicy")]
    [ProducesResponseType(typeof(RoutePreviewDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType(StatusCodes.Status504GatewayTimeout)]
    public async Task<IActionResult> PreviewRoute([FromBody] RoutePreviewRequestDto model, CancellationToken cancellationToken)
        => HandleServiceResult(await _routeService.CalculateAsync(model.Stops, cancellationToken));

    /// <summary>
    /// Pobiera słownik aktywnych środków transportu.
    /// </summary>
    [HttpGet("transport-modes")]
    [ProducesResponseType(typeof(List<TransportModeDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetTransportModes(CancellationToken cancellationToken)
        => HandleServiceResult(await _tripService.GetTransportModesAsync(cancellationToken));

    /// <summary>
    /// Pobiera unikalną listę wszystkich państw odwiedzonych lub przejechanych przez zalogowanego użytkownika.
    /// </summary>
    [HttpGet("visited-countries")]
    [ProducesResponseType(typeof(List<TripCountryDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetMyVisitedCountries(CancellationToken cancellationToken)
        => HandleServiceResult(await _tripService.GetMyVisitedCountriesAsync(cancellationToken));

    /// <summary>
    /// Pobiera listę podróży zalogowanego użytkownika (wyszukiwanie, sortowanie, stronicowanie).
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<TripListItemDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetMyTrips([FromQuery] PagedQueryDto query, CancellationToken cancellationToken)
        => HandleServiceResult(await _tripService.GetMyTripsAsync(query, cancellationToken));

    /// <summary>
    /// Pobiera szczegóły wybranej podróży wraz z posortowaną listą punktów i państw.
    /// </summary>
    [HttpGet("{tripId:guid}")]
    [ProducesResponseType(typeof(TripDetailsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetTripById([FromRoute] Guid tripId, CancellationToken cancellationToken)
        => HandleServiceResult(await _tripService.GetTripByIdAsync(tripId, cancellationToken));

    /// <summary>
    /// Tworzy podróż. Dystans, czas, geometria i państwa są obliczane przez backend.
    /// </summary>
    [HttpPost]
    [ProducesResponseType(typeof(TripDetailsDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType(StatusCodes.Status504GatewayTimeout)]
    public async Task<IActionResult> CreateTrip([FromBody] CreateTripDto model, CancellationToken cancellationToken)
    {
        var result = await _tripService.CreateTripAsync(model, cancellationToken);
        if (result.IsSuccess)
        {
            return CreatedAtAction(nameof(GetTripById), new { tripId = result.Data.Id }, result.Data);
        }

        return HandleServiceResult(result);
    }

    /// <summary>
    /// Aktualizuje podróż i ponownie oblicza metryki, geometrię oraz państwa przed zapisem.
    /// </summary>
    [HttpPut("{tripId:guid}")]
    [ProducesResponseType(typeof(TripDetailsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType(StatusCodes.Status504GatewayTimeout)]
    public async Task<IActionResult> UpdateTrip(
        [FromRoute] Guid tripId,
        [FromBody] UpdateTripDto model,
        CancellationToken cancellationToken)
        => HandleServiceResult(await _tripService.UpdateTripAsync(tripId, model, cancellationToken));

    /// <summary>
    /// Usuwa wybraną podróż (wraz z punktami i powiązanymi państwami).
    /// </summary>
    [HttpDelete("{tripId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteTrip([FromRoute] Guid tripId, CancellationToken cancellationToken)
        => HandleServiceResult(await _tripService.DeleteTripAsync(tripId, cancellationToken));
}
