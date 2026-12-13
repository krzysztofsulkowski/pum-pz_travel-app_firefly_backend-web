using System.ComponentModel.DataAnnotations;

namespace Firefly.Api.Models.Dto.Users;

public class CreateUserDto
{
    [MaxLength(50)]
    public string? UserName { get; set; }

    [Required(ErrorMessage = "Adres e-mail jest wymagany.")]
    [EmailAddress(ErrorMessage = "Nieprawidłowy format adresu e-mail.")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Rola jest wymagana.")]
    public Guid RoleId { get; set; }
}