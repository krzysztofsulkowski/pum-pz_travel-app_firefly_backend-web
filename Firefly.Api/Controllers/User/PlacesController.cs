using System.ComponentModel.DataAnnotations;
using Firefly.Api.Models.Dto.Trips;
using Firefly.Api.Services.Results;
using Firefly.Api.Services.Routing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Firefly.Api.Controllers;

[ApiController, Authorize, Route("api/places"), Produces("application/json")]
public class PlacesController(IGeoapifyClient geocoding) : FireflyBaseController
{
    /// <summary>Autouzupełnianie miejscowości; użyj debounce po stronie klienta i wyświetl attribution.</summary>
    [HttpGet("search"), EnableRateLimiting("PlacesPolicy")]
    [ProducesResponseType(typeof(PlaceSearchDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType(StatusCodes.Status504GatewayTimeout)]
    public async Task<IActionResult> Search(
        [FromQuery, Required, StringLength(100, MinimumLength = 3)] string query,
        [FromQuery, Range(1, 10)] int limit = 5,
        [FromQuery, RegularExpression("^(pl|en|de)$")] string language = "pl",
        CancellationToken cancellationToken = default)
    {
        if (query.Trim().Length < 3) return BadRequest();
        try
        {
            return Ok(await geocoding.SearchAsync(query.Trim(), limit, language, cancellationToken));
        }
        catch (RoutingException ex)
        {
            return HandleServiceResult(ServiceResult<PlaceSearchDto>.Failure(ex.Error, ex.StatusCode));
        }
    }
}
