using System.ComponentModel.DataAnnotations;

namespace Firefly.Api.Models.Dto.Profile;

public class ChangePasswordDto
{
    public string? CurrentPassword { get; set; }

    [Required(ErrorMessage = "Nowe hasło jest wymagane.")]
    [MinLength(8, ErrorMessage = "Nowe hasło musi mieć co najmniej 8 znaków.")]
    public string NewPassword { get; set; } = string.Empty;
}