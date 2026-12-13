using Firefly.Api.Models.Dto;
using Firefly.Api.Models.Dto.Users;
using Firefly.Api.Services.Results;

namespace Firefly.Api.Services.Interfaces;

public interface IUserManagementService
{
    Task<ServiceResult<List<RoleDto>>> GetAllRolesAsync(CancellationToken cancellationToken = default);
    Task<ServiceResult<PagedResult<UserDto>>> GetAllUsersAsync(PagedQueryDto query, CancellationToken cancellationToken = default);
    Task<ServiceResult<UserDto>> GetUserByIdAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<ServiceResult<UserDto>> CreateUserAsync(CreateUserDto model, CancellationToken cancellationToken = default);
    Task<ServiceResult> UpdateUserAsync(Guid userId, UpdateUserDto model, CancellationToken cancellationToken = default);
    Task<ServiceResult> LockUserAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<ServiceResult> UnlockUserAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<ServiceResult> ResendSetupLinkAsync(Guid userId, CancellationToken cancellationToken = default);
}