using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http;

namespace Firefly.Api.Models.Dto.Profile;

public class UpdateProfileDto
{
    [MaxLength(50)]
    public string? Username { get; set; }

    public IFormFile? Avatar { get; set; }

    public bool? IsPublic { get; set; }
}

public record UpdateProfileResponseDto(string? AvatarUrl, string? Username = null, bool IsPublic = true);