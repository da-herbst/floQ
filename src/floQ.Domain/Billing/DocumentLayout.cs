using floQ.Domain.Settings;
using floQ.Domain.Tenants;

namespace floQ.Domain.Billing;

/// <summary>
/// Gespeichertes Beleg-Layout eines Tenants. Eines davon ist der Standard
/// (<see cref="CompanyProfile.DefaultLayoutId"/>), jeder Beleg kann ein anderes wählen
/// (<see cref="Document.LayoutId"/>). Das klassische Layout gibt es genau einmal und es ist
/// nicht gestaltbar; „Minimal"-Layouts legt der Tenant beliebig viele an.
/// </summary>
public class DocumentLayout : TenantScopedEntity
{
    public const int MaxNameLength = 60;

    public int Id { get; set; }

    /// <summary>Vom Tenant vergebener Name, je Tenant eindeutig.</summary>
    public string Name { get; set; } = "";

    /// <summary>Druckvorlage, auf der das Layout aufbaut.</summary>
    public DocumentTemplate Template { get; set; } = DocumentTemplate.Minimal;

    /// <summary>Abweichungen von den Vorgaben der Druckvorlage.</summary>
    public List<BillingLayoutItem> Items { get; set; } = [];

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>Layouts eines neuen Tenants; das erste ist sein Standard.</summary>
    public static List<DocumentLayout> CreateDefaults(Guid tenantId) =>
    [
        new() { TenantId = tenantId, Name = "Klassisch", Template = DocumentTemplate.Classic },
        new() { TenantId = tenantId, Name = "Minimal", Template = DocumentTemplate.Minimal }
    ];
}
