using System.Security.Claims;
using Firefly.Admin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Firefly.Admin.Pages;

public class LogoutModel(AdminSessions sessions, AdminApiClient api) : PageModel
{
    public void OnGet() { }
    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        try { await sessions.LogoutAsync(User.FindFirstValue(AdminApplication.SessionClaim), api, cancellationToken); }
        finally { await HttpContext.SignOutAsync(AdminApplication.Scheme); }
        return RedirectToPage("/Login");
    }
}
