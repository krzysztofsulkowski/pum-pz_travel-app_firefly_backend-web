using Firefly.Api.Models.Dto.Auth;
using Firefly.Api.Services.Results;

namespace Firefly.Api.Services.Interfaces;

public interface IAuthService
{
    Task<ServiceResult> RegisterAsync(RegisterDto registerDto, CancellationToken cancellationToken = default);
    Task<ServiceResult<LoginResponse>> LoginAsync(LoginDto loginDto, CancellationToken cancellationToken = default);
    Task<ServiceResult<LoginResponse>> AdminLoginAsync(LoginDto loginDto, CancellationToken cancellationToken = default);
    Task<ServiceResult<LoginResponse>> RefreshTokenAsync(RefreshTokenRequestDto dto, CancellationToken cancellationToken = default);
    Task<ServiceResult> ForgotPasswordAsync(ForgotPasswordDto forgotPasswordDto, CancellationToken cancellationToken = default);
    Task<ServiceResult> ResetPasswordAsync(ResetPasswordDto resetPasswordDto, CancellationToken cancellationToken = default);
    Task<ServiceResult<LoginResponse>> HandleExternalLoginAsync(CancellationToken cancellationToken = default);
    Task<ServiceResult> LogoutAsync(string? refreshToken = null, CancellationToken cancellationToken = default);
}