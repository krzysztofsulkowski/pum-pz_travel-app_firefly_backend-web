using Firefly.Api.Models.Dto.Contact;
using Firefly.Api.Models.Dto.Profile;
using Firefly.Api.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Firefly.Api.Controllers.Mobile;

/// <summary>
/// Zarządzanie profilem użytkownika i formularzem kontaktowym.
/// </summary>
[ApiController]
[Authorize]
[Route("api/profile")]
[Produces("application/json")]
public class ProfileController : FireflyBaseController
{
    private readonly IProfileService _profileService;

    public ProfileController(IProfileService profileService)
    {
        _profileService = profileService;
    }

    /// <summary>
    /// Pobiera dane profilu zalogowanego użytkownika.
    /// </summary>
    /// <remarks>
    /// Zwraca identyfikator, nazwę użytkownika, e-mail, URL awatara, status widoczności (IsPublic)
    /// oraz informację, czy konto ma ustawione lokalne hasło (HasPassword).
    /// </remarks>
    [HttpGet("me")]
    [ProducesResponseType(typeof(UserProfileDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetMyProfile(CancellationToken cancellationToken)
        => HandleServiceResult(await _profileService.GetProfileAsync(cancellationToken));

    /// <summary>
    /// Aktualizuje dane profilu zalogowanego użytkownika (nazwa użytkownika, awatar, widoczność).
    /// </summary>
    /// <remarks>
    /// Wymaga formatu multipart/form-data (maksymalny rozmiar żądania: 6 MB).
    /// Obsługiwane formaty awatara: .jpg, .jpeg, .png, .webp (maks. 5 MB).
    /// </remarks>
    [HttpPut("update-profile")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    [ProducesResponseType(typeof(UpdateProfileResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> UpdateProfile([FromForm] UpdateProfileDto dto, CancellationToken cancellationToken)
        => HandleServiceResult(await _profileService.UpdateProfileAsync(dto, cancellationToken));

    /// <summary>
    /// Przełącza widoczność profilu (publiczny / prywatny).
    /// </summary>
    [HttpPatch("visibility")]
    [ProducesResponseType(typeof(UpdateProfileVisibilityDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateVisibility(
        [FromBody] UpdateProfileVisibilityDto dto,
        CancellationToken cancellationToken)
        => HandleServiceResult(await _profileService.UpdateVisibilityAsync(dto.IsPublic, cancellationToken));

    /// <summary>
    /// Zmienia hasło zalogowanego użytkownika (lub ustawia pierwsze hasło dla konta OAuth) i unieważnia aktywne sesje.
    /// </summary>
    [EnableRateLimiting("LoginPolicy")]
    [HttpPut("change-password")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> ChangePassword(
        [FromBody] ChangePasswordDto dto,
        CancellationToken cancellationToken)
        => HandleServiceResult(await _profileService.ChangePasswordAsync(dto, cancellationToken));

    /// <summary>
    /// Wysyła wiadomość z formularza kontaktowego do administratora.
    /// </summary>
    /// <remarks>
    /// Adres e-mail i nazwa nadawcy pobierane są automatycznie z profilu zalogowanego użytkownika.
    /// Po wysłaniu zgłoszenia użytkownik otrzymuje automatyczne potwierdzenie na swój adres e-mail.
    /// </remarks>
    [EnableRateLimiting("ContactPolicy")]
    [HttpPost("contact")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> SendContactMessage([FromBody] ContactMessageDto dto, CancellationToken cancellationToken)
        => HandleServiceResult(await _profileService.SendContactMessageAsync(dto, cancellationToken));
}