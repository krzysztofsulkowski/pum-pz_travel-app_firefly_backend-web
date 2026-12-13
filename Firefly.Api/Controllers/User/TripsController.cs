using Firefly.Api.Models.Dto;
using Firefly.Api.Models.Dto.Trips;
using Firefly.Api.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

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

    public TripsController(ITripService tripService)
    {
        _tripService = tripService;
    }

    /// <summary>
    /// Pobiera słownik aktywnych środków transportu (wraz z kodem technicznym oraz flagą IsRoadRoutable dla API mapowego).
    /// </summary>
    [HttpGet("transport-modes")]
    [ProducesResponseType(typeof(List<TransportModeDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetTransportModes(CancellationToken cancellationToken)
        => HandleServiceResult(await _tripService.GetTransportModesAsync(cancellationToken));

    /// <summary>
    /// Pobiera unikalną listę wszystkich państw odwiedzonych lub przejechanych przez zalogowanego użytkownika (ISO 3166-1 alpha-2).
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
    /// Tworzy nową podróż wraz z listą punktów.
    /// </summary>
    [HttpPost]
    [ProducesResponseType(typeof(TripDetailsDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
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
    /// Aktualizuje wybraną podróż, jej punkty oraz listę państw.
    /// </summary>
    [HttpPut("{tripId:guid}")]
    [ProducesResponseType(typeof(TripDetailsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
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