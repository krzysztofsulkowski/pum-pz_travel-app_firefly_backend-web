using Firefly.Api.Models;
using Firefly.Api.Models.DatabaseModels;
using Firefly.Api.Models.Dto.Auth;
using Firefly.Api.Models.Settings;
using Firefly.Api.Services.Errors;
using Firefly.Api.Services.Interfaces;
using Firefly.Api.Services.Results;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

namespace Firefly.Api.Services.Auth;

public class AuthService : IAuthService
{
    private static readonly TimeSpan AccessTokenLifetime = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan UserRefreshTokenLifetime = TimeSpan.FromDays(14);
    private static readonly TimeSpan AdminRefreshTokenLifetime = TimeSpan.FromHours(4);
    private static readonly TimeSpan ConcurrentRefreshGraceWindow = TimeSpan.FromSeconds(5);

    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ILogger<AuthService> _logger;
    private readonly IConfiguration _configuration;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly IEmailService _emailService;
    private readonly JwtSettings _jwtSettings;
    private readonly FireflyDbContext _context;
    private readonly ICurrentUserService _currentUserService;

    public AuthService(
        UserManager<ApplicationUser> userManager,
        ILogger<AuthService> logger,
        IConfiguration configuration,
        SignInManager<ApplicationUser> signInManager,
        IEmailService emailService,
        IOptions<JwtSettings> jwtOptions,
        FireflyDbContext context,
        ICurrentUserService currentUserService)
    {
        _userManager = userManager;
        _logger = logger;
        _configuration = configuration;
        _signInManager = signInManager;
        _emailService = emailService;
        _jwtSettings = jwtOptions.Value;
        _context = context;
        _currentUserService = currentUserService;
    }

    public async Task<ServiceResult> RegisterAsync(RegisterDto registerDto, CancellationToken cancellationToken = default)
    {
        var cleanEmail = registerDto.Email.Trim().ToLowerInvariant();
        var cleanUsername = registerDto.Username.Trim();

        if (await _userManager.FindByEmailAsync(cleanEmail) != null)
        {
            return ServiceResult.Failure(AuthErrors.UserAlreadyExists(), HttpStatusCode.Conflict);
        }

        if (await _userManager.FindByNameAsync(cleanUsername) != null)
        {
            return ServiceResult.Failure(AuthErrors.UsernameTaken(), HttpStatusCode.Conflict);
        }

        var newUser = new ApplicationUser
        {
            Email = cleanEmail,
            UserName = cleanUsername,
            EmailConfirmed = true
        };

        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

        var createResult = await _userManager.CreateAsync(newUser, registerDto.Password);
        if (!createResult.Succeeded)
        {
            var details = string.Join(", ", createResult.Errors.Select(e => e.Description));
            return ServiceResult.Failure(AuthErrors.UserCreationFailed(details));
        }

        var roleResult = await _userManager.AddToRoleAsync(newUser, "User");
        if (!roleResult.Succeeded)
        {
            return ServiceResult.Failure(AuthErrors.UserCreationFailed("Nie udało się przypisać roli użytkownika."));
        }

        await transaction.CommitAsync(cancellationToken);

        _logger.LogInformation("Zarejestrowano użytkownika {Email} ({Username}).", cleanEmail, cleanUsername);
        return ServiceResult.Success();
    }

    public async Task<ServiceResult<LoginResponse>> LoginAsync(LoginDto loginDto, CancellationToken cancellationToken = default)
    {
        var user = await FindByIdentifierAsync(loginDto.Identifier);
        if (user == null)
        {
            return ServiceResult<LoginResponse>.Failure(AuthErrors.InvalidCredentials(), HttpStatusCode.Unauthorized);
        }

        var result = await _signInManager.CheckPasswordSignInAsync(user, loginDto.Password, lockoutOnFailure: true);
        if (result.IsLockedOut)
        {
            return ServiceResult<LoginResponse>.Failure(
                CommonErrors.Forbidden("Konto zostało tymczasowo zablokowane. Spróbuj ponownie później."),
                HttpStatusCode.Forbidden);
        }

        if (!result.Succeeded)
        {
            return ServiceResult<LoginResponse>.Failure(AuthErrors.InvalidCredentials(), HttpStatusCode.Unauthorized);
        }

        if (!user.EmailConfirmed)
        {
            return ServiceResult<LoginResponse>.Failure(
                CommonErrors.Forbidden("Konto wymaga dokończenia konfiguracji hasła z linku aktywacyjnego."),
                HttpStatusCode.Forbidden);
        }

        var response = await IssueTokensAsync(user, cancellationToken);
        return ServiceResult<LoginResponse>.Success(response);
    }

    public async Task<ServiceResult<LoginResponse>> AdminLoginAsync(LoginDto loginDto, CancellationToken cancellationToken = default)
    {
        var user = await FindByIdentifierAsync(loginDto.Identifier);
        if (user == null)
        {
            return ServiceResult<LoginResponse>.Failure(AuthErrors.InvalidCredentials(), HttpStatusCode.Unauthorized);
        }

        var result = await _signInManager.CheckPasswordSignInAsync(user, loginDto.Password, lockoutOnFailure: true);
        if (result.IsLockedOut)
        {
            return ServiceResult<LoginResponse>.Failure(
                CommonErrors.Forbidden("Konto zostało tymczasowo zablokowane. Spróbuj ponownie później."),
                HttpStatusCode.Forbidden);
        }

        if (!result.Succeeded)
        {
            return ServiceResult<LoginResponse>.Failure(AuthErrors.InvalidCredentials(), HttpStatusCode.Unauthorized);
        }

        if (!await _userManager.IsInRoleAsync(user, "Administrator"))
        {
            _logger.LogWarning("Odmowa dostępu do panelu administratora dla {Identifier}.", loginDto.Identifier);
            return ServiceResult<LoginResponse>.Failure(AuthErrors.InvalidCredentials(), HttpStatusCode.Unauthorized);
        }

        if (!user.EmailConfirmed)
        {
            return ServiceResult<LoginResponse>.Failure(
                CommonErrors.Forbidden("Konto administratora wymaga dokończenia konfiguracji hasła."),
                HttpStatusCode.Forbidden);
        }

        var response = await IssueTokensAsync(user, cancellationToken);
        _logger.LogInformation("Administrator {Email} zalogował się do panelu.", user.Email);
        return ServiceResult<LoginResponse>.Success(response);
    }

    public async Task<ServiceResult<LoginResponse>> RefreshTokenAsync(RefreshTokenRequestDto dto, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(dto.RefreshToken))
        {
            return ServiceResult<LoginResponse>.Failure(
                CommonErrors.Unauthorized(),
                HttpStatusCode.Unauthorized);
        }

        var hashedToken = HashToken(dto.RefreshToken);
        var now = DateTime.UtcNow;

        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

        var updatedRows = await _context.RefreshTokens
            .Where(r => r.Token == hashedToken && !r.IsRevoked && r.ExpiryDate > now)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(r => r.IsRevoked, true)
                .SetProperty(r => r.RevokedDate, now),
                cancellationToken);

        if (updatedRows == 0)
        {
            await transaction.RollbackAsync(cancellationToken);

            var existingToken = await _context.RefreshTokens
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.Token == hashedToken, cancellationToken);

            if (existingToken == null)
            {
                return ServiceResult<LoginResponse>.Failure(
                    new ServiceError("Auth.InvalidRefreshToken", "Nieprawidłowy token odświeżający."),
                    HttpStatusCode.Unauthorized);
            }

            if (existingToken.IsRevoked)
            {
                var isConcurrentDuplicate = existingToken.RevokedDate.HasValue &&
                                            (now - existingToken.RevokedDate.Value) <= ConcurrentRefreshGraceWindow;

                if (!isConcurrentDuplicate)
                {
                    _logger.LogWarning(
                        "Wykryto próbę ponownego użycia unieważnionego Refresh Tokena! User ID: {UserId}. Unieważniam wszystkie sesje użytkownika.",
                        existingToken.UserId);
                    await RevokeAllUserRefreshTokensAsync(existingToken.UserId, cancellationToken);

                    return ServiceResult<LoginResponse>.Failure(
                        new ServiceError("Auth.TokenReuseDetected", "Wykryto naruszenie bezpieczeństwa sesji. Zaloguj się ponownie."),
                        HttpStatusCode.Unauthorized);
                }

                return ServiceResult<LoginResponse>.Failure(
                    new ServiceError("Auth.TokenAlreadyRotated", "Token odświeżający został już wykorzystany."),
                    HttpStatusCode.Unauthorized);
            }

            await _context.RefreshTokens
                .Where(r => r.Id == existingToken.Id && !r.IsRevoked)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(r => r.IsRevoked, true)
                    .SetProperty(r => r.RevokedDate, now),
                    cancellationToken);

            return ServiceResult<LoginResponse>.Failure(
                new ServiceError("Auth.SessionExpired", "Sesja wygasła. Zaloguj się ponownie."),
                HttpStatusCode.Unauthorized);
        }

        var tokenOwner = await _context.RefreshTokens
            .AsNoTracking()
            .Where(r => r.Token == hashedToken)
            .Select(r => r.User)
            .FirstOrDefaultAsync(cancellationToken);

        if (tokenOwner == null || await _userManager.IsLockedOutAsync(tokenOwner))
        {
            await transaction.RollbackAsync(cancellationToken);
            return ServiceResult<LoginResponse>.Failure(
                CommonErrors.Forbidden("Konto użytkownika jest zablokowane."),
                HttpStatusCode.Forbidden);
        }

        var response = await IssueTokensAsync(tokenOwner, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return ServiceResult<LoginResponse>.Success(response);
    }

    public async Task<ServiceResult> ForgotPasswordAsync(ForgotPasswordDto forgotPasswordDto, CancellationToken cancellationToken = default)
    {
        if (FrontendOriginResolver.Resolve(_configuration, forgotPasswordDto.FrontendOrigin) is null)
        {
            return ServiceResult.Failure(CommonErrors.BadRequest("Nieprawidłowy adres frontendu."));
        }

        if (string.IsNullOrWhiteSpace(forgotPasswordDto.Email))
        {
            return ServiceResult.Success();
        }

        var user = await _userManager.FindByEmailAsync(forgotPasswordDto.Email.Trim().ToLowerInvariant());
        if (user == null)
        {
            return ServiceResult.Success();
        }

        var token = await _userManager.GeneratePasswordResetTokenAsync(user);
        var callbackUrl = FrontendOriginResolver.BuildResetPasswordUrl(_configuration, token, user.Email!, forgotPasswordDto.FrontendOrigin);

        await _emailService.SendPasswordResetEmailAsync(user.Email!, user.UserName ?? "użytkowniku", callbackUrl, cancellationToken);
        return ServiceResult.Success();
    }

    public async Task<ServiceResult> ResetPasswordAsync(ResetPasswordDto resetPasswordDto, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(resetPasswordDto.Email) ||
            string.IsNullOrWhiteSpace(resetPasswordDto.Token) ||
            string.IsNullOrWhiteSpace(resetPasswordDto.NewPassword))
        {
            return ServiceResult.Failure(CommonErrors.BadRequest("Brak wymaganych danych do zmiany hasła."));
        }

        var user = await _userManager.FindByEmailAsync(resetPasswordDto.Email.Trim().ToLowerInvariant());
        if (user == null)
        {
            return ServiceResult.Failure(CommonErrors.BadRequest("Nieudana próba resetu hasła."));
        }

        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

        var resetResult = await _userManager.ResetPasswordAsync(user, resetPasswordDto.Token, resetPasswordDto.NewPassword);
        if (!resetResult.Succeeded)
        {
            var errorMessage = string.Join(", ", resetResult.Errors.Select(e => e.Description));
            return ServiceResult.Failure(errorMessage);
        }

        if (!string.IsNullOrWhiteSpace(resetPasswordDto.Username))
        {
            var cleanUsername = resetPasswordDto.Username.Trim();
            if (!string.Equals(user.UserName, cleanUsername, StringComparison.OrdinalIgnoreCase))
            {
                var setNameResult = await _userManager.SetUserNameAsync(user, cleanUsername);
                if (!setNameResult.Succeeded)
                {
                    var nameErrors = string.Join(", ", setNameResult.Errors.Select(e => e.Description));
                    return ServiceResult.Failure(nameErrors);
                }
            }
        }

        if (!user.EmailConfirmed)
        {
            user.EmailConfirmed = true;
            await _userManager.UpdateAsync(user);
        }

        await RevokeAllUserRefreshTokensAsync(user.Id, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        _logger.LogInformation("Hasło i profil dla {Email} zostały pomyślnie zaktualizowane.", user.Email);
        return ServiceResult.Success();
    }

    public async Task<ServiceResult<LoginResponse>> HandleExternalLoginAsync(CancellationToken cancellationToken = default)
    {
        var info = await _signInManager.GetExternalLoginInfoAsync();
        if (info == null)
        {
            _logger.LogWarning("Brak informacji od zewnętrznego dostawcy OAuth.");
            return ServiceResult<LoginResponse>.Failure(AuthErrors.ExternalAuthFailed("Unknown"));
        }

        var signInResult = await _signInManager.ExternalLoginSignInAsync(info.LoginProvider, info.ProviderKey, isPersistent: false, bypassTwoFactor: true);
        if (signInResult.IsLockedOut)
        {
            return ServiceResult<LoginResponse>.Failure(
                CommonErrors.Forbidden("Konto użytkownika jest zablokowane."),
                HttpStatusCode.Forbidden);
        }

        ApplicationUser? user;
        if (signInResult.Succeeded)
        {
            user = await _userManager.FindByLoginAsync(info.LoginProvider, info.ProviderKey);
            if (user == null)
            {
                return ServiceResult<LoginResponse>.Failure(AuthErrors.ExternalAuthFailed(info.LoginProvider));
            }
        }
        else
        {
            var email = info.Principal.FindFirstValue(ClaimTypes.Email);
            if (string.IsNullOrEmpty(email))
            {
                return ServiceResult<LoginResponse>.Failure(AuthErrors.EmailRequired());
            }

            var cleanEmail = email.Trim().ToLowerInvariant();

            await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

            user = await _userManager.FindByEmailAsync(cleanEmail);
            if (user == null)
            {
                var uniqueUsername = await GenerateUniqueUsernameAsync(cleanEmail.Split('@')[0]);
                user = new ApplicationUser
                {
                    UserName = uniqueUsername,
                    Email = cleanEmail,
                    EmailConfirmed = true
                };

                var createUserResult = await _userManager.CreateAsync(user);
                if (!createUserResult.Succeeded)
                {
                    return ServiceResult<LoginResponse>.Failure(AuthErrors.UserCreationFailed());
                }

                var roleResult = await _userManager.AddToRoleAsync(user, "User");
                if (!roleResult.Succeeded)
                {
                    return ServiceResult<LoginResponse>.Failure(AuthErrors.UserCreationFailed("Nie udało się przypisać roli użytkownika."));
                }
            }
            else
            {
                if (await _userManager.IsLockedOutAsync(user))
                {
                    return ServiceResult<LoginResponse>.Failure(
                        CommonErrors.Forbidden("Konto użytkownika jest zablokowane."),
                        HttpStatusCode.Forbidden);
                }

                if (!user.EmailConfirmed)
                {
                    user.EmailConfirmed = true;
                    await _userManager.UpdateAsync(user);
                }
            }

            var addLoginResult = await _userManager.AddLoginAsync(user, info);
            if (!addLoginResult.Succeeded)
            {
                return ServiceResult<LoginResponse>.Failure(AuthErrors.AccountLinkingFailed());
            }

            await transaction.CommitAsync(cancellationToken);
        }

        if (await _userManager.IsLockedOutAsync(user))
        {
            return ServiceResult<LoginResponse>.Failure(
                CommonErrors.Forbidden("Konto użytkownika jest zablokowane."),
                HttpStatusCode.Forbidden);
        }

        var response = await IssueTokensAsync(user, cancellationToken);
        return ServiceResult<LoginResponse>.Success(response);
    }

    public async Task<ServiceResult> LogoutAsync(string? refreshToken = null, CancellationToken cancellationToken = default)
    {
        await _signInManager.SignOutAsync();

        if (!string.IsNullOrWhiteSpace(refreshToken))
        {
            var hashedToken = HashToken(refreshToken);
            var now = DateTime.UtcNow;

            await _context.RefreshTokens
                .Where(r => r.Token == hashedToken && !r.IsRevoked)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(r => r.IsRevoked, true)
                    .SetProperty(r => r.RevokedDate, now),
                    cancellationToken);
        }
        else if (_currentUserService.IsAuthenticated)
        {
            await RevokeAllUserRefreshTokensAsync(_currentUserService.UserId, cancellationToken);
        }

        return ServiceResult.Success();
    }

    private async Task<LoginResponse> IssueTokensAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        var isAdmin = await _userManager.IsInRoleAsync(user, "Administrator");
        var refreshLifetime = isAdmin ? AdminRefreshTokenLifetime : UserRefreshTokenLifetime;

        var accessToken = await GenerateJwtTokenAsync(user, AccessTokenLifetime);
        var refreshToken = await CreateAndSaveRefreshTokenAsync(user.Id, refreshLifetime, cancellationToken);

        return new LoginResponse(accessToken, refreshToken);
    }

    private async Task<string> CreateAndSaveRefreshTokenAsync(Guid userId, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        var randomBytes = RandomNumberGenerator.GetBytes(64);
        var rawToken = Convert.ToBase64String(randomBytes);

        var refreshToken = new RefreshToken
        {
            Id = Guid.NewGuid(),
            Token = HashToken(rawToken),
            UserId = userId,
            CreationDate = DateTime.UtcNow,
            ExpiryDate = DateTime.UtcNow.Add(lifetime),
            IsRevoked = false
        };

        _context.RefreshTokens.Add(refreshToken);
        await _context.SaveChangesAsync(cancellationToken);

        return rawToken;
    }

    private Task RevokeAllUserRefreshTokensAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        return _context.RefreshTokens
            .Where(r => r.UserId == userId && !r.IsRevoked)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(r => r.IsRevoked, true)
                .SetProperty(r => r.RevokedDate, now),
                cancellationToken);
    }

    private static string HashToken(string rawToken)
    {
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
        return Convert.ToHexString(hashBytes);
    }

    private async Task<string> GenerateUniqueUsernameAsync(string baseUsername)
    {
        var candidate = baseUsername;
        var counter = 1;
        while (await _userManager.FindByNameAsync(candidate) != null)
        {
            candidate = $"{baseUsername}{counter++}";
        }
        return candidate;
    }

    private async Task<ApplicationUser?> FindByIdentifierAsync(string identifier)
    {
        if (string.IsNullOrWhiteSpace(identifier)) return null;

        var clean = identifier.Trim();
        return clean.Contains('@')
            ? await _userManager.FindByEmailAsync(clean.ToLowerInvariant())
            : await _userManager.FindByNameAsync(clean);
    }

    private async Task<string> GenerateJwtTokenAsync(ApplicationUser user, TimeSpan lifetime)
    {
        var userIdString = user.Id.ToString();

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, userIdString),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new(ClaimTypes.Name, user.UserName ?? string.Empty),
            new(ClaimTypes.Email, user.Email ?? string.Empty)
        };

        var userRoles = await _userManager.GetRolesAsync(user);
        if (userRoles.Contains("Administrator") && user.SecurityStamp != null)
            claims.Add(new Claim("AspNet.Identity.SecurityStamp", user.SecurityStamp));
        foreach (var role in userRoles)
        {
            claims.Add(new Claim(ClaimTypes.Role, role));
        }

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwtSettings.Secret));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: _jwtSettings.Issuer,
            audience: _jwtSettings.Audience,
            claims: claims,
            expires: DateTime.UtcNow.Add(lifetime),
            signingCredentials: creds
        );

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
