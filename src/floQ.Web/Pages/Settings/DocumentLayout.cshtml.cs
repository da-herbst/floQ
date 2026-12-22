using floQ.Domain.Billing;
using floQ.Domain.Settings;
using floQ.Web.Data;
using floQ.Web.Pages.Print;
using floQ.Web.Services.Documents;
using floQ.Web.Services.Storage;
using floQ.Web.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace floQ.Web.Pages.Settings;

/// <summary>Layout-Editor. Zeigt die echte Druckvorlage mit
/// einem echten Beleg des Tenants; Laden/Speichern läuft über /api/v1/document-layouts.</summary>
[Authorize]
public class DocumentLayoutModel(AppDbContext db, ITenantContext tenantContext, LogoStorage logos,
    IDocumentEngine engine) : PageModel
{
    /// <summary>Zu bearbeitendes Layout; ohne Angabe das des Belegs bzw. der Standard.</summary>
    [BindProperty(SupportsGet = true)]
    public int? Id { get; set; }

    /// <summary>Beleg, aus dessen Vorschau der Editor geöffnet wurde (Anzeige und Rücksprung).</summary>
    [BindProperty(SupportsGet = true)]
    public int? DocumentId { get; set; }

    public DocumentLayout Current { get; private set; } = null!;
    public BillingDocumentModel Print { get; } = new(db, tenantContext, logos, engine);

    public async Task<IActionResult> OnGetAsync()
    {
        var wanted = Id
            ?? await db.Documents.Where(d => d.Id == DocumentId).Select(d => d.LayoutId).FirstOrDefaultAsync()
            ?? await db.CompanyProfiles.Select(p => p.DefaultLayoutId).FirstOrDefaultAsync();
        var layout = await db.DocumentLayouts.AsNoTracking().Include(l => l.Items)
            .FirstOrDefaultAsync(l => l.Id == wanted && l.Template == DocumentTemplate.Minimal);
        // Das klassische Layout hat feste Positionen: in der Übersicht ein gestaltbares wählen.
        if (layout is null) return RedirectToPage("/Settings/DocumentLayouts");

        Current = layout;
        await Print.LoadForEditorAsync(DocumentId, layout);
        return Page();
    }
}
