using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace floQ.Web.Pages.Settings;

/// <summary>Übersicht der Beleg-Layouts. API-First: reiner Consumer von /api/v1/document-layouts.</summary>
[Authorize]
public class DocumentLayoutsModel : PageModel
{
    public void OnGet() { }
}
