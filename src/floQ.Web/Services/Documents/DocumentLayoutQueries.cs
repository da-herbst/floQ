using floQ.Domain.Billing;
using floQ.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace floQ.Web.Services.Documents;

/// <summary>Welches Layout gilt: das am Beleg gewählte, sonst der Standard des Tenants.</summary>
public static class DocumentLayoutQueries
{
    public static Task<DocumentLayout> EffectiveLayoutAsync(this AppDbContext db, int? layoutId, CancellationToken ct = default)
        => db.DocumentLayouts.AsNoTracking().Include(l => l.Items)
            .Where(l => layoutId != null ? l.Id == layoutId : db.CompanyProfiles.Any(p => p.DefaultLayoutId == l.Id))
            .SingleAsync(ct);
}
