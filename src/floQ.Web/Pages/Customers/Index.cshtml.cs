using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace floQ.Web.Pages.Customers;

/// <summary>Kundenstamm — Liste + Bearbeiten. API-First: reiner Consumer von
/// /api/v1/customers, das Model bleibt leer.</summary>
[Authorize]
public class IndexModel : PageModel
{
    public void OnGet() { }
}
