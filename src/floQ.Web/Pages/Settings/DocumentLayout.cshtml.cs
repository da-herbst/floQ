using floQ.Web.Data;
using floQ.Web.Pages.Print;
using floQ.Web.Services.Storage;
using floQ.Web.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace floQ.Web.Pages.Settings;

/// <summary>Layout-Editor („Minimal"). Zeigt die echte Druckvorlage mit einer
/// Musterrechnung; Laden/Speichern läuft über /api/v1/document-layout.</summary>
[Authorize]
public class DocumentLayoutModel(AppDbContext db, ITenantContext tenantContext, LogoStorage logos) : PageModel
{
    /// <summary>Beleg, aus dessen Vorschau der Editor geöffnet wurde (Rücksprung).</summary>
    [BindProperty(SupportsGet = true)]
    public int? DocumentId { get; set; }

    public BillingDocumentModel Sample { get; } = new(db, tenantContext, logos);

    public Task OnGetAsync() => Sample.LoadSampleAsync();
}
