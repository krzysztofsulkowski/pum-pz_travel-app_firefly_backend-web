using Firefly.Api.Models.Dto.Contact;
using Firefly.Api.Services.Results;

namespace Firefly.Api.Services.Interfaces;

public interface IEmailService
{
    Task<ServiceResult> SendContactMessageToAdminAsync(
        string senderEmail,
        string senderName,
        ContactMessageDto message,
        CancellationToken cancellationToken = default);

    Task<ServiceResult> SendAccountSetupAsync(
        string recipientEmail,
        string userName,
        string setupUrl,
        CancellationToken cancellationToken = default);

    Task<ServiceResult> SendPasswordResetEmailAsync(
        string recipientEmail,
        string userName,
        string resetUrl,
        CancellationToken cancellationToken = default);
}