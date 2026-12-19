using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Firefly.Admin.Pages;

public class IndexModel : PageModel
{
    public IActionResult OnGet() => RedirectToPage("/Users/Index");
}
