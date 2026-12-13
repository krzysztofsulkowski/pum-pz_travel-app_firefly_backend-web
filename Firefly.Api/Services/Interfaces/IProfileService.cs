using Firefly.Api.Models.Dto.Contact;
using Firefly.Api.Models.Dto.Profile;
using Firefly.Api.Services.Results;

namespace Firefly.Api.Services.Interfaces;

public interface IProfileService
{
    Task<ServiceResult<UserProfileDto>> GetProfileAsync(CancellationToken cancellationToken = default);
    Task<ServiceResult<UpdateProfileResponseDto>> UpdateProfileAsync(UpdateProfileDto dto, CancellationToken cancellationToken = default);
    Task<ServiceResult> SendContactMessageAsync(ContactMessageDto dto, CancellationToken cancellationToken = default);
}