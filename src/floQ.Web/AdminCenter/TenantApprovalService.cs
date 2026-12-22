using floQ.Web.Data;

namespace floQ.Web.AdminCenter;

/// <summary>
/// In-Memory-Cache der freigeschalteten Mandanten (Spiegel von
/// <see cref="floQ.Domain.Tenants.Tenant.ApprovedAtUtc"/>). Singleton — die
/// <see cref="TenantApprovalMiddleware"/> liest pro Request hieraus.
/// Quelle der Wahrheit ist OPS, Schreiber der <see cref="AdminCenterSyncService"/>.
///
/// Gehalten werden die FREIGESCHALTETEN Mandanten: wer nicht in der Liste
/// steht (neu, gelöscht, Cache leer), ist gesperrt.
/// </summary>
public class TenantApprovalService(IServiceScopeFactory scopeFactory)
{
    private volatile IReadOnlySet<Guid> _approved = new HashSet<Guid>();

    public bool IsApproved(Guid tenantId) => _approved.Contains(tenantId);

    /// <summary>Beim App-Start und nach jeder Änderung aufrufen.</summary>
    public void Reload()
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        _approved = db.Tenants.Where(t => t.ApprovedAtUtc != null).Select(t => t.Id).ToHashSet();
    }
}
