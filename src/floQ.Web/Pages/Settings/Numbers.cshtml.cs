using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace floQ.Web.Pages.Settings;

/// <summary>Belegnummern. API-First: reiner Consumer von /api/v1/number-configs.</summary>
[Authorize]
public class NumbersModel : PageModel
{
    public void OnGet() { }
}
