using Firefly.Api.Models.Dto;
using Firefly.Api.Models.Dto.Users;
using Firefly.Api.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Firefly.Api.Controllers.Admin;

[ApiController]
[Authorize(Policy = Firefly.Api.Services.Auth.CurrentAdministratorRequirement.Policy)]
[Route("api/admin-panel/users")]
[Produces("application/json")]
public class UserManagementController : FireflyBaseController
{
    private readonly IUserManagementService _userManagementService;

    public UserManagementController(IUserManagementService userManagementService)
    {
        _userManagementService = userManagementService;
    }

    /// <summary>
    /// Pobiera listę wszystkich dostępnych ról w systemie (np. User, Administrator).
    /// </summary>
    [HttpGet("roles")]
    [ProducesResponseType(typeof(List<RoleDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetAllRoles(CancellationToken cancellationToken)
        => HandleServiceResult(await _userManagementService.GetAllRolesAsync(cancellationToken));

    /// <summary>
    /// Pobiera listę użytkowników w formacie tabelarycznym.
    /// </summary>
    /// <param name="query">Parametry tabeli (wyszukiwanie, sortowanie, stronicowanie).</param>
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<UserDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetAllUsers([FromQuery] PagedQueryDto query, CancellationToken cancellationToken)
        => HandleServiceResult(await _userManagementService.GetAllUsersAsync(query, cancellationToken));

    /// <summary>
    /// Pobiera szczegóły pojedynczego użytkownika.
    /// </summary>
    [HttpGet("{userId:guid}")]
    [ProducesResponseType(typeof(UserDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetUserById([FromRoute] Guid userId, CancellationToken cancellationToken)
        => HandleServiceResult(await _userManagementService.GetUserByIdAsync(userId, cancellationToken));

    /// <summary>
    /// Tworzy nowego użytkownika administracyjnie.
    /// </summary>
    /// <remarks>
    /// Konto powstaje bez ustawionego hasła (nieaktywne), a użytkownik dostaje e-mail z linkiem do ustawienia własnego hasła (ważnym 24 h).
    /// Jeśli wysyłka e-maila się nie powiedzie, konto nie zostaje utworzone. Przypisuje wskazaną rolę.
    /// </remarks>
    [HttpPost]
    [ProducesResponseType(typeof(UserDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateUser([FromBody] CreateUserDto model, CancellationToken cancellationToken)
    {
        var result = await _userManagementService.CreateUserAsync(model, cancellationToken);
        if (result.IsSuccess)
        {
            return CreatedAtAction(nameof(GetUserById), new { userId = result.Data.UserId }, result.Data);
        }

        return HandleServiceResult(result);
    }

    /// <summary>
    /// Aktualizuje dane istniejącego użytkownika (Nazwa, Email, Rola).
    /// </summary>
    [HttpPut("{userId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateUser(
        [FromRoute] Guid userId,
        [FromBody] UpdateUserDto model,
        CancellationToken cancellationToken)
        => HandleServiceResult(await _userManagementService.UpdateUserAsync(userId, model, cancellationToken));

    /// <summary>
    /// Blokuje użytkownika.
    /// </summary>
    /// <remarks>
    /// Nie można zablokować własnego konta.
    /// </remarks>
    [HttpPost("{userId:guid}/lock")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> LockUser([FromRoute] Guid userId, CancellationToken cancellationToken)
        => HandleServiceResult(await _userManagementService.LockUserAsync(userId, cancellationToken));

    /// <summary>
    /// Odblokowuje użytkownika.
    /// </summary>
    [HttpPost("{userId:guid}/unlock")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UnlockUser([FromRoute] Guid userId, CancellationToken cancellationToken)
        => HandleServiceResult(await _userManagementService.UnlockUserAsync(userId, cancellationToken));

    /// <summary>
    /// Wysyła ponownie link aktywacyjny (do ustawienia hasła) dla nieaktywnego konta.
    /// </summary>
    [HttpPost("{userId:guid}/resend-setup-link")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ResendSetupLink([FromRoute] Guid userId, CancellationToken cancellationToken)
        => HandleServiceResult(await _userManagementService.ResendSetupLinkAsync(userId, cancellationToken));
}
