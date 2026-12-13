using Firefly.Api.Extensions;
using Firefly.Api.Models;
using Firefly.Api.Models.DatabaseModels;
using Firefly.Api.Models.Dto;
using Firefly.Api.Models.Dto.Users;
using Firefly.Api.Services.Errors;
using Firefly.Api.Services.Interfaces;
using Firefly.Api.Services.Results;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Net;

namespace Firefly.Api.Services.Auth;

public class UserManagementService : IUserManagementService
{
    private readonly FireflyDbContext _context;
    private readonly ILogger<UserManagementService> _logger;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly RoleManager<IdentityRole<Guid>> _roleManager;
    private readonly IEmailService _emailService;
    private readonly IConfiguration _configuration;
    private readonly ICurrentUserService _currentUserService;

    private const string ObjectName = "User";

    public UserManagementService(
        FireflyDbContext context,
        ILogger<UserManagementService> logger,
        UserManager<ApplicationUser> userManager,
        RoleManager<IdentityRole<Guid>> roleManager,
        IEmailService emailService,
        IConfiguration configuration,
        ICurrentUserService currentUserService)
    {
        _context = context;
        _logger = logger;
        _userManager = userManager;
        _roleManager = roleManager;
        _emailService = emailService;
        _configuration = configuration;
        _currentUserService = currentUserService;
    }

    public async Task<ServiceResult<List<RoleDto>>> GetAllRolesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var roles = await _roleManager.Roles
                .AsNoTracking()
                .OrderBy(r => r.Name)
                .Select(r => new RoleDto(r.Id, r.Name ?? string.Empty))
                .ToListAsync(cancellationToken);

            return ServiceResult<List<RoleDto>>.Success(roles);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Wystąpił błąd podczas pobierania ról.");
            return ServiceResult<List<RoleDto>>.Failure(CommonErrors.FetchFailed("Roles"));
        }
    }

    public async Task<ServiceResult<PagedResult<UserDto>>> GetAllUsersAsync(
        PagedQueryDto query,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var page = query.Page < 1 ? 1 : query.Page;
            var pageSize = Math.Clamp(query.PageSize <= 0 ? 10 : query.PageSize, 1, 100);
            var now = DateTimeOffset.UtcNow;

            IQueryable<ApplicationUser> usersQuery = _context.Users.AsNoTracking();

            if (!string.IsNullOrWhiteSpace(query.Search))
            {
                var pattern = query.Search.Trim().ToContainsPattern();
                usersQuery = usersQuery.Where(u =>
                    (u.UserName != null && EF.Functions.ILike(u.UserName, pattern, "\\")) ||
                    (u.Email != null && EF.Functions.ILike(u.Email, pattern, "\\")));
            }

            var descending = string.Equals(query.SortDirection, "desc", StringComparison.OrdinalIgnoreCase);
            IOrderedQueryable<ApplicationUser> ordered = (query.SortBy?.Trim().ToLowerInvariant()) switch
            {
                "email" => descending
                    ? usersQuery.OrderByDescending(u => u.Email)
                    : usersQuery.OrderBy(u => u.Email),
                "rolename" or "role" => descending
                    ? usersQuery.OrderByDescending(u => u.UserRoles.OrderBy(ur => ur.Role.Name).Select(ur => ur.Role.Name).FirstOrDefault())
                    : usersQuery.OrderBy(u => u.UserRoles.OrderBy(ur => ur.Role.Name).Select(ur => ur.Role.Name).FirstOrDefault()),
                "islocked" => descending
                    ? usersQuery.OrderByDescending(u => u.LockoutEnabled && u.LockoutEnd != null && u.LockoutEnd > now)
                    : usersQuery.OrderBy(u => u.LockoutEnabled && u.LockoutEnd != null && u.LockoutEnd > now),
                _ => descending
                    ? usersQuery.OrderByDescending(u => u.UserName)
                    : usersQuery.OrderBy(u => u.UserName)
            };

            var totalCount = await usersQuery.CountAsync(cancellationToken);

            var pagedItems = await ordered
                .ThenBy(u => u.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(u => new UserDto
                {
                    UserId = u.Id,
                    UserName = u.UserName ?? string.Empty,
                    Email = u.Email ?? string.Empty,
                    AvatarUrl = u.AvatarUrl,
                    RoleId = u.UserRoles
                        .OrderBy(ur => ur.Role.Name)
                        .Select(ur => (Guid?)ur.RoleId)
                        .FirstOrDefault(),
                    RoleName = u.UserRoles
                        .OrderBy(ur => ur.Role.Name)
                        .Select(ur => ur.Role.Name)
                        .FirstOrDefault() ?? string.Empty,
                    EmailConfirmed = u.EmailConfirmed,
                    IsLocked = u.LockoutEnabled && u.LockoutEnd != null && u.LockoutEnd > now
                })
                .ToListAsync(cancellationToken);

            return ServiceResult<PagedResult<UserDto>>.Success(new PagedResult<UserDto>
            {
                Items = pagedItems,
                TotalCount = totalCount,
                Page = page,
                PageSize = pageSize
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd pobierania listy użytkowników.");
            return ServiceResult<PagedResult<UserDto>>.Failure(CommonErrors.DataProcessingError("Błąd pobierania listy użytkowników."));
        }
    }

    public async Task<ServiceResult<UserDto>> GetUserByIdAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        try
        {
            var now = DateTimeOffset.UtcNow;

            var userDto = await _context.Users
                .AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => new UserDto
                {
                    UserId = u.Id,
                    UserName = u.UserName ?? string.Empty,
                    Email = u.Email ?? string.Empty,
                    AvatarUrl = u.AvatarUrl,
                    RoleId = u.UserRoles
                        .OrderBy(ur => ur.Role.Name)
                        .Select(ur => (Guid?)ur.RoleId)
                        .FirstOrDefault(),
                    RoleName = u.UserRoles
                        .OrderBy(ur => ur.Role.Name)
                        .Select(ur => ur.Role.Name)
                        .FirstOrDefault() ?? string.Empty,
                    EmailConfirmed = u.EmailConfirmed,
                    IsLocked = u.LockoutEnabled && u.LockoutEnd != null && u.LockoutEnd > now
                })
                .FirstOrDefaultAsync(cancellationToken);

            if (userDto == null)
            {
                return ServiceResult<UserDto>.NotFound(CommonErrors.NotFound(ObjectName, userId.ToString()));
            }

            return ServiceResult<UserDto>.Success(userDto);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd pobierania użytkownika {UserId}", userId);
            return ServiceResult<UserDto>.Failure(CommonErrors.FetchFailed(ObjectName));
        }
    }

    public async Task<ServiceResult<UserDto>> CreateUserAsync(CreateUserDto model, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(model.Email))
        {
            return ServiceResult<UserDto>.Failure(AuthErrors.EmailRequired());
        }

        if (model.RoleId == Guid.Empty)
        {
            return ServiceResult<UserDto>.Failure(CommonErrors.BadRequest("Nieprawidłowy identyfikator roli."));
        }

        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var cleanEmail = model.Email.Trim().ToLowerInvariant();
            if (await _userManager.FindByEmailAsync(cleanEmail) != null)
            {
                return ServiceResult<UserDto>.Failure(AuthErrors.UserAlreadyExists(), HttpStatusCode.Conflict);
            }

            var role = await _context.Roles
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.Id == model.RoleId, cancellationToken);

            if (role == null || string.IsNullOrEmpty(role.Name))
            {
                return ServiceResult<UserDto>.NotFound(UserManagementErrors.RoleNotFound(model.RoleId.ToString()));
            }

            var isRoleAdmin = string.Equals(role.Name, "Administrator", StringComparison.OrdinalIgnoreCase);
            if (isRoleAdmin && !_currentUserService.IsInRole("Administrator"))
            {
                _logger.LogWarning("Użytkownik {UserId} bez uprawnień próbował utworzyć admina.", _currentUserService.UserId);
                return ServiceResult<UserDto>.Failure(
                    UserManagementErrors.CannotCreateAdminWithoutPrivileges(),
                    HttpStatusCode.Forbidden);
            }

            var desiredUserName = string.IsNullOrWhiteSpace(model.UserName)
                ? cleanEmail.Split('@')[0]
                : model.UserName.Trim();

            var newUser = new ApplicationUser
            {
                Email = cleanEmail,
                UserName = desiredUserName,
                EmailConfirmed = false
            };

            var createResult = await _userManager.CreateAsync(newUser);
            if (!createResult.Succeeded)
            {
                var errors = string.Join(", ", createResult.Errors.Select(e => e.Description));
                return ServiceResult<UserDto>.Failure(UserManagementErrors.CreateFailed(errors));
            }

            var roleResult = await _userManager.AddToRoleAsync(newUser, role.Name);
            if (!roleResult.Succeeded)
            {
                var errors = string.Join(", ", roleResult.Errors.Select(e => e.Description));
                return ServiceResult<UserDto>.Failure(UserManagementErrors.UpdateFailed("Nie udało się przypisać roli: " + errors));
            }

            var token = await _userManager.GeneratePasswordResetTokenAsync(newUser);
            var setupUrl = FrontendOriginResolver.BuildAccountSetupUrl(
                _configuration,
                token,
                newUser.Email!,
                isAdmin: isRoleAdmin);

            var emailResult = await _emailService.SendAccountSetupAsync(
                newUser.Email!,
                newUser.UserName ?? newUser.Email!,
                setupUrl,
                cancellationToken);

            if (!emailResult.IsSuccess)
            {
                return ServiceResult<UserDto>.Failure("Nie udało się wysłać e-maila z linkiem. Konto nie zostało utworzone.");
            }

            await transaction.CommitAsync(cancellationToken);

            return ServiceResult<UserDto>.Success(new UserDto
            {
                UserId = newUser.Id,
                UserName = newUser.UserName ?? string.Empty,
                Email = newUser.Email ?? string.Empty,
                AvatarUrl = newUser.AvatarUrl,
                RoleId = role.Id,
                RoleName = role.Name,
                EmailConfirmed = false,
                IsLocked = false
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas tworzenia użytkownika {Email}", model.Email);
            return ServiceResult<UserDto>.Failure(
                CommonErrors.InternalServerError("Błąd zapisu nowego użytkownika."),
                HttpStatusCode.InternalServerError);
        }
    }

    public async Task<ServiceResult> UpdateUserAsync(
        Guid userId,
        UpdateUserDto model,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            return ServiceResult.Failure(CommonErrors.BadRequest("Nieprawidłowy identyfikator użytkownika."));
        }

        if (string.IsNullOrWhiteSpace(model.Email))
        {
            return ServiceResult.Failure(AuthErrors.EmailRequired());
        }

        if (model.RoleId == Guid.Empty)
        {
            return ServiceResult.Failure(CommonErrors.BadRequest("Nieprawidłowy identyfikator roli."));
        }

        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var user = await _userManager.FindByIdAsync(userId.ToString());
            if (user == null)
            {
                return ServiceResult.NotFound(CommonErrors.NotFound(ObjectName, userId.ToString()));
            }

            var role = await _context.Roles
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.Id == model.RoleId, cancellationToken);

            if (role == null || string.IsNullOrEmpty(role.Name))
            {
                return ServiceResult.NotFound(UserManagementErrors.RoleNotFound(model.RoleId.ToString()));
            }

            var shouldRevokeSessions = false;
            var cleanEmail = model.Email.Trim().ToLowerInvariant();

            if (!string.Equals(user.Email, cleanEmail, StringComparison.OrdinalIgnoreCase))
            {
                var existingUserWithNewEmail = await _userManager.FindByEmailAsync(cleanEmail);
                if (existingUserWithNewEmail != null && existingUserWithNewEmail.Id != user.Id)
                {
                    return ServiceResult.Failure(AuthErrors.UserAlreadyExists(), HttpStatusCode.Conflict);
                }

               
                var wasEmailConfirmed = user.EmailConfirmed;

                var setEmailResult = await _userManager.SetEmailAsync(user, cleanEmail);
                if (!setEmailResult.Succeeded)
                {
                    var errors = string.Join(", ", setEmailResult.Errors.Select(e => e.Description));
                    return ServiceResult.Failure(UserManagementErrors.UpdateFailed(errors));
                }

                if (wasEmailConfirmed)
                {
                    user.EmailConfirmed = true;
                    var confirmUpdate = await _userManager.UpdateAsync(user);
                    if (!confirmUpdate.Succeeded)
                    {
                        var errors = string.Join(", ", confirmUpdate.Errors.Select(e => e.Description));
                        return ServiceResult.Failure(UserManagementErrors.UpdateFailed(errors));
                    }
                }

                shouldRevokeSessions = true;
            }

            var cleanUserName = model.UserName.Trim();
            if (!string.IsNullOrWhiteSpace(cleanUserName) &&
                !string.Equals(user.UserName, cleanUserName, StringComparison.Ordinal))
            {
                var setNameResult = await _userManager.SetUserNameAsync(user, cleanUserName);
                if (!setNameResult.Succeeded)
                {
                    var errors = string.Join(", ", setNameResult.Errors.Select(e => e.Description));
                    return ServiceResult.Failure(UserManagementErrors.UpdateFailed(errors));
                }
            }

            var currentRoles = await _userManager.GetRolesAsync(user);
            if (!currentRoles.Contains(role.Name, StringComparer.OrdinalIgnoreCase))
            {
                if (currentRoles.Count > 0)
                {
                    var removeRoleResult = await _userManager.RemoveFromRolesAsync(user, currentRoles);
                    if (!removeRoleResult.Succeeded)
                    {
                        var errors = string.Join(", ", removeRoleResult.Errors.Select(e => e.Description));
                        return ServiceResult.Failure(UserManagementErrors.UpdateFailed(errors));
                    }
                }

                var addRoleResult = await _userManager.AddToRoleAsync(user, role.Name);
                if (!addRoleResult.Succeeded)
                {
                    var errors = string.Join(", ", addRoleResult.Errors.Select(e => e.Description));
                    return ServiceResult.Failure(UserManagementErrors.UpdateFailed(errors));
                }

                shouldRevokeSessions = true;
            }

            if (shouldRevokeSessions)
            {
                await _userManager.UpdateSecurityStampAsync(user);
                await RevokeUserRefreshTokensAsync(user.Id, cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            return ServiceResult.Success();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd aktualizacji użytkownika {UserId}", userId);
            return ServiceResult.Failure(
                CommonErrors.UpdateFailed(ObjectName, userId.ToString()),
                HttpStatusCode.InternalServerError);
        }
    }

    public async Task<ServiceResult> LockUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        if (userId == _currentUserService.UserId)
        {
            return ServiceResult.Failure(UserManagementErrors.CannotLockSelf());
        }

        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var user = await _userManager.FindByIdAsync(userId.ToString());
            if (user == null)
            {
                return ServiceResult.NotFound(CommonErrors.NotFound(ObjectName, userId.ToString()));
            }

            await _userManager.SetLockoutEnabledAsync(user, true);
            await _userManager.SetLockoutEndDateAsync(user, DateTimeOffset.MaxValue);
            await _userManager.UpdateSecurityStampAsync(user);
            await RevokeUserRefreshTokensAsync(user.Id, cancellationToken);

            await transaction.CommitAsync(cancellationToken);

            _logger.LogInformation("Użytkownik {UserId} został zablokowany, a jego sesje zerwane.", userId);
            return ServiceResult.Success();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd blokowania konta użytkownika {UserId}", userId);
            return ServiceResult.Failure(
                CommonErrors.UpdateFailed(ObjectName, userId.ToString(), "Błąd blokowania konta."),
                HttpStatusCode.InternalServerError);
        }
    }

    public async Task<ServiceResult> UnlockUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            var user = await _userManager.FindByIdAsync(userId.ToString());
            if (user == null)
            {
                return ServiceResult.NotFound(CommonErrors.NotFound(ObjectName, userId.ToString()));
            }

            await _userManager.SetLockoutEndDateAsync(user, null);
            await _userManager.ResetAccessFailedCountAsync(user);

            _logger.LogInformation("Użytkownik {UserId} został odblokowany.", userId);
            return ServiceResult.Success();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd odblokowywania użytkownika {UserId}", userId);
            return ServiceResult.Failure(
                CommonErrors.UpdateFailed(ObjectName, userId.ToString(), "Błąd odblokowania konta."),
                HttpStatusCode.InternalServerError);
        }
    }

    public async Task<ServiceResult> ResendSetupLinkAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        try
        {
            var user = await _userManager.FindByIdAsync(userId.ToString());
            if (user == null)
            {
                return ServiceResult.NotFound(CommonErrors.NotFound(ObjectName, userId.ToString()));
            }

            if (user.EmailConfirmed)
            {
                return ServiceResult.Failure("To konto zostało już aktywowane. Użytkownik posiada aktywne hasło.");
            }

            var roles = await _userManager.GetRolesAsync(user);
            var isRoleAdmin = roles.Contains("Administrator", StringComparer.OrdinalIgnoreCase);

            var token = await _userManager.GeneratePasswordResetTokenAsync(user);
            var setupUrl = FrontendOriginResolver.BuildAccountSetupUrl(
                _configuration,
                token,
                user.Email!,
                isAdmin: isRoleAdmin);

            var emailResult = await _emailService.SendAccountSetupAsync(
                user.Email!,
                user.UserName ?? user.Email!,
                setupUrl,
                cancellationToken);

            if (!emailResult.IsSuccess)
            {
                return ServiceResult.Failure("Nie udało się wysłać wiadomości e-mail. Spróbuj ponownie później.");
            }

            _logger.LogInformation("Wysłano ponownie link aktywacyjny dla użytkownika {Email}", user.Email);
            return ServiceResult.Success();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd ponownego wysyłania linku aktywacyjnego dla {UserId}", userId);
            return ServiceResult.Failure(
                CommonErrors.InternalServerError("Błąd podczas ponownego wysyłania linku."),
                HttpStatusCode.InternalServerError);
        }
    }

    private Task RevokeUserRefreshTokensAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        return _context.RefreshTokens
            .Where(t => t.UserId == userId && !t.IsRevoked)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(t => t.IsRevoked, true)
                .SetProperty(t => t.RevokedDate, now),
                cancellationToken);
    }
}