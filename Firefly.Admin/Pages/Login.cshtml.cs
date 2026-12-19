using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Security.Claims;
using Firefly.Admin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Firefly.Admin.Pages;

[AllowAnonymous]
public class LoginModel(AdminApiClient api, AdminSessions sessions, TimeProvider clock) : PageModel
{
    public class Credentials
    {
        [Required(ErrorMessage = "Podaj adres e-mail lub nazwę użytkownika."), StringLength(256)]
        public string Identifier { get; set; } = string.Empty;
        [Required(ErrorMessage = "Podaj hasło."), StringLength(1024), DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;
    }
    [BindProperty] public Credentials Input { get; set; } = new();
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }
    public IActionResult OnGet() => User.Identity?.IsAuthenticated == true ? RedirectToPage("/Users/Index") : Page();

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) { ClearPassword(); return Page(); }
        try
        {
            var tokens = await api.LoginAsync(Input.Identifier.Trim(), Input.Password, cancellationToken);
            Administrator user;
            try { user = await api.CurrentAsync(tokens.Token, cancellationToken); }
            catch { await api.LogoutAsync(tokens, cancellationToken); throw; }
            await sessions.LogoutAsync(User.FindFirstValue(AdminApplication.SessionClaim), api, cancellationToken);
            var id = sessions.Create(tokens, user);
            var principal = new ClaimsPrincipal(new ClaimsIdentity([
                new Claim(ClaimTypes.NameIdentifier, user.Id), new Claim(ClaimTypes.Name, user.UserName),
                new Claim(ClaimTypes.Role, "Administrator"), new Claim(AdminApplication.SessionClaim, id)
            ], AdminApplication.Scheme));
            await HttpContext.SignInAsync(AdminApplication.Scheme, principal,
                new AuthenticationProperties { IsPersistent = false, ExpiresUtc = clock.GetUtcNow().AddHours(4) });
            return LocalRedirect(Url.IsLocalUrl(ReturnUrl) ? ReturnUrl! : Url.Page("/Users/Index")!);
        }
        catch (AdminApiFailure error)
        {
            ModelState.AddModelError(string.Empty, error.Status switch
            {
                HttpStatusCode.Unauthorized => "Nieprawidłowy login lub hasło albo brak uprawnień administratora.",
                HttpStatusCode.Forbidden => "Konto jest zablokowane lub nie ma aktualnych uprawnień administratora.",
                HttpStatusCode.TooManyRequests => "Przekroczono limit prób logowania. Spróbuj ponownie później.",
                _ => "API jest chwilowo niedostępne. Spróbuj ponownie później."
            });
            return Page();
        }
        finally { ClearPassword(); }
    }

    private void ClearPassword() { Input.Password = string.Empty; ModelState.SetModelValue("Input.Password", string.Empty, string.Empty); }
}
