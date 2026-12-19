using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Firefly.Admin.Pages;

[AllowAnonymous]
public class ErrorModel : PageModel
{
    public void OnGet() { Response.StatusCode = 500; }
}
