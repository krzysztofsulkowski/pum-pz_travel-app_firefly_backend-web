namespace Firefly.Api.Models.Dto.Users;

public class UserDto
{
    public Guid UserId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? AvatarUrl { get; set; }
    public Guid? RoleId { get; set; }
    public string RoleName { get; set; } = string.Empty;
    public bool IsLocked { get; set; }
    public bool EmailConfirmed { get; set; }
}