using Firefly.Api.Models;
using Firefly.Api.Models.DatabaseModels;
using Firefly.Api.Models.Dto.Contact;
using Firefly.Api.Models.Dto.Profile;
using Firefly.Api.Services.Auth;
using Firefly.Api.Services.Errors;
using Firefly.Api.Services.Interfaces;
using Firefly.Api.Services.Results;
using Firefly.Api.Services.Storage;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Firefly.Api.Services;

public class ProfileService : IProfileService
{
    private readonly FireflyDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IFileStorageService _fileStorageService;
    private readonly IEmailService _emailService;
    private readonly ILogger<ProfileService> _logger;
    private readonly ICurrentUserService _currentUserService;

    public ProfileService(
        FireflyDbContext context,
        UserManager<ApplicationUser> userManager,
        IFileStorageService fileStorageService,
        IEmailService emailService,
        ILogger<ProfileService> logger,
        ICurrentUserService currentUserService)
    {
        _context = context;
        _userManager = userManager;
        _fileStorageService = fileStorageService;
        _emailService = emailService;
        _logger = logger;
        _currentUserService = currentUserService;
    }

    public async Task<ServiceResult<UserProfileDto>> GetProfileAsync(CancellationToken cancellationToken = default)
    {
        var userId = _currentUserService.UserId;

        var dto = await _context.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new UserProfileDto
            {
                Id = u.Id,
                UserName = u.UserName ?? string.Empty,
                Email = u.Email ?? string.Empty,
                AvatarUrl = u.AvatarUrl,
                IsPublic = u.IsPublic,
                HasPassword = u.PasswordHash != null
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (dto == null)
        {
            return ServiceResult<UserProfileDto>.NotFound(CommonErrors.NotFound("User", userId));
        }

        return ServiceResult<UserProfileDto>.Success(dto);
    }

    public async Task<ServiceResult<UpdateProfileResponseDto>> UpdateProfileAsync(
        UpdateProfileDto dto,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var userId = _currentUserService.UserId;
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user == null)
        {
            return ServiceResult<UpdateProfileResponseDto>.NotFound(CommonErrors.NotFound("User", userId));
        }

        string? uploadedAvatarUrl = null;
        var previousAvatarUrl = user.AvatarUrl;

        if (dto.Avatar != null && dto.Avatar.Length > 0)
        {
            uploadedAvatarUrl = await _fileStorageService.SaveFileAsync(dto.Avatar, "avatars");
            if (string.IsNullOrWhiteSpace(uploadedAvatarUrl))
            {
                return ServiceResult<UpdateProfileResponseDto>.Failure(
                    "Nie udało się zapisać przesłanego zdjęcia profilowego (sprawdź format lub rozmiar maks. 5 MB).");
            }
        }

        if (!string.IsNullOrWhiteSpace(dto.Username) && dto.Username.Trim() != user.UserName)
        {
            var setUserNameResult = await _userManager.SetUserNameAsync(user, dto.Username.Trim());
            if (!setUserNameResult.Succeeded)
            {
                if (!string.IsNullOrWhiteSpace(uploadedAvatarUrl))
                {
                    await _fileStorageService.DeleteFileAsync(uploadedAvatarUrl);
                }

                var errors = string.Join(", ", setUserNameResult.Errors.Select(e => e.Description));
                return ServiceResult<UpdateProfileResponseDto>.Failure($"Błąd zmiany nazwy: {errors}");
            }
        }

        var requiresUserUpdate = false;

        if (!string.IsNullOrWhiteSpace(uploadedAvatarUrl))
        {
            user.AvatarUrl = uploadedAvatarUrl;
            requiresUserUpdate = true;
        }

        if (dto.IsPublic.HasValue && dto.IsPublic.Value != user.IsPublic)
        {
            user.IsPublic = dto.IsPublic.Value;
            requiresUserUpdate = true;
        }

        if (requiresUserUpdate)
        {
            var updateResult = await _userManager.UpdateAsync(user);
            if (!updateResult.Succeeded)
            {
                if (!string.IsNullOrWhiteSpace(uploadedAvatarUrl))
                {
                    await _fileStorageService.DeleteFileAsync(uploadedAvatarUrl);
                }

                var errors = string.Join(", ", updateResult.Errors.Select(e => e.Description));
                return ServiceResult<UpdateProfileResponseDto>.Failure($"Nie udało się zaktualizować profilu: {errors}");
            }

            if (!string.IsNullOrWhiteSpace(uploadedAvatarUrl) && !string.IsNullOrWhiteSpace(previousAvatarUrl))
            {
                await _fileStorageService.DeleteFileAsync(previousAvatarUrl);
            }
        }

        _logger.LogInformation("Zaktualizowano profil użytkownika {UserId}", userId);

        return ServiceResult<UpdateProfileResponseDto>.Success(
            new UpdateProfileResponseDto(user.AvatarUrl, user.UserName, user.IsPublic));
    }

    public async Task<ServiceResult<UpdateProfileVisibilityDto>> UpdateVisibilityAsync(
        bool isPublic,
        CancellationToken cancellationToken = default)
    {
        var userId = _currentUserService.UserId;

        var updatedRows = await _context.Users
            .Where(u => u.Id == userId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(u => u.IsPublic, isPublic),
                cancellationToken);

        if (updatedRows == 0)
        {
            return ServiceResult<UpdateProfileVisibilityDto>.NotFound(CommonErrors.NotFound("User", userId));
        }

        _logger.LogInformation("Zmieniono widoczność profilu użytkownika {UserId} na {IsPublic}", userId, isPublic);
        return ServiceResult<UpdateProfileVisibilityDto>.Success(new UpdateProfileVisibilityDto(isPublic));
    }

    public async Task<ServiceResult> ChangePasswordAsync(
        ChangePasswordDto dto,
        CancellationToken cancellationToken = default)
    {
        var userId = _currentUserService.UserId;
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user == null)
        {
            return ServiceResult.NotFound(CommonErrors.NotFound("User", userId));
        }

        var hasPassword = await _userManager.HasPasswordAsync(user);

        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

        IdentityResult passwordResult;
        if (hasPassword)
        {
            if (string.IsNullOrWhiteSpace(dto.CurrentPassword))
            {
                return ServiceResult.Failure(CommonErrors.BadRequest("Aktualne hasło jest wymagane."));
            }

            if (string.Equals(dto.CurrentPassword, dto.NewPassword, StringComparison.Ordinal))
            {
                return ServiceResult.Failure(CommonErrors.BadRequest("Nowe hasło musi być inne niż aktualne."));
            }

            passwordResult = await _userManager.ChangePasswordAsync(user, dto.CurrentPassword, dto.NewPassword);
        }
        else
        {          
            passwordResult = await _userManager.AddPasswordAsync(user, dto.NewPassword);
        }

        if (!passwordResult.Succeeded)
        {
            var errors = string.Join(", ", passwordResult.Errors.Select(e => e.Description));
            return ServiceResult.Failure(errors);
        }

        await _userManager.UpdateSecurityStampAsync(user);

        var now = DateTime.UtcNow;
        await _context.RefreshTokens
            .Where(t => t.UserId == user.Id && !t.IsRevoked)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(t => t.IsRevoked, true)
                .SetProperty(t => t.RevokedDate, now),
                cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        _logger.LogInformation("Użytkownik {UserId} zmienił hasło i odświeżył sesje.", userId);
        return ServiceResult.Success();
    }

    public async Task<ServiceResult> SendContactMessageAsync(
        ContactMessageDto dto,
        CancellationToken cancellationToken = default)
    {
        var userId = _currentUserService.UserId;

        var sender = await _context.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.Email, u.UserName })
            .FirstOrDefaultAsync(cancellationToken);

        if (sender == null)
        {
            return ServiceResult.NotFound(CommonErrors.NotFound("User", userId));
        }

        if (string.IsNullOrWhiteSpace(sender.Email))
        {
            return ServiceResult.Failure(AuthErrors.EmailRequired());
        }

        return await _emailService.SendContactMessageToAdminAsync(
            sender.Email,
            sender.UserName ?? "Użytkownik",
            dto,
            cancellationToken);
    }
}