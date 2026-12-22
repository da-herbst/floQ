using floQ.Domain.Settings;
using floQ.Web.Data;
using floQ.Web.Pages.Print;
using floQ.Web.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace floQ.Web.Pages.Settings;

/// <summary>Layout-Editor („Minimal"). Zeigt die echte Druckvorlage mit einer
/// Musterrechnung; Laden/Speichern läuft über /api/v1/document-layout.</summary>
[Authorize]
public class DocumentLayoutModel(AppDbContext db, ITenantContext tenantContext) : PageModel
{
    public BillingDocumentModel Sample { get; } = new(db, tenantContext);
    public bool IsActive => Sample.Template == DocumentTemplate.Minimal;

    public Task OnGetAsync() => Sample.LoadSampleAsync();
}
