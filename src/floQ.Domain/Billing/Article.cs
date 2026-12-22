using floQ.Domain.Tenants;

namespace floQ.Domain.Billing;

/// <summary>
/// Artikelstamm (Leistungen und Produkte) — reine Vorlage für Belegpositionen:
/// die Werte werden beim Auswählen in die Position kopiert. Es gibt bewusst keinen
/// Bezug von der Position zum Artikel (Autark-Prinzip, siehe <see cref="Document"/>):
/// Ändern oder Löschen wirkt nie auf bestehende Belege, Freitext bleibt möglich.
/// </summary>
public class Article : TenantScopedEntity
{
    public const int MaxNameLength = 256;
    public const int MaxUnitLength = 32;

    public int Id { get; set; }

    /// <summary>Artikel: kurze Zeile (Pflicht) → <see cref="DocumentEntry.Description"/>.</summary>
    public string Name { get; set; } = "";

    /// <summary>Bezeichnung, mehrzeilig; "" = keine → <see cref="DocumentEntry.Details"/>.</summary>
    public string Details { get; set; } = "";

    public string Unit { get; set; } = "";

    /// <summary>Netto-Einzelpreis; 0 = wird erst am Beleg festgelegt.</summary>
    public decimal UnitPrice { get; set; }

    /// <summary>USt-Satz in Prozent. Bei Kleinunternehmern gespeichert, aber nicht ausgewiesen.</summary>
    public decimal VatRate { get; set; } = 20m;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
