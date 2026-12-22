using floQ.Web.Data;
using floQ.Web.Pages.Print;
using floQ.Web.Services.Documents;
using floQ.Web.Services.Storage;
using floQ.Web.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace floQ.Web.Pages.Settings;

/// <summary>Layout-Editor („Minimal"). Zeigt die echte Druckvorlage mit
/// einem echten Beleg des Tenants; Laden/Speichern läuft über /api/v1/document-layout.</summary>
[Authorize]
public class DocumentLayoutModel(AppDbContext db, ITenantContext tenantContext, LogoStorage logos,
    IDocumentEngine engine) : PageModel
{
    /// <summary>Beleg, aus dessen Vorschau der Editor geöffnet wurde (Anzeige und Rücksprung).</summary>
    [BindProperty(SupportsGet = true)]
    public int? DocumentId { get; set; }

    public BillingDocumentModel Print { get; } = new(db, tenantContext, logos, engine);

    public Task OnGetAsync() => Print.LoadForEditorAsync(DocumentId);
}
