namespace Firefly.Api.Models.Dto.Profile;

public class UserProfileDto
{
    public Guid Id { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? AvatarUrl { get; set; }
    public bool IsPublic { get; set; }
    public bool HasPassword { get; set; }
}