using floQ.Domain.Tenants;

namespace floQ.Domain.Billing;

/// <summary>Art einer Belegzeile: Leistung oder materialisierte Minderungszeile.</summary>
public enum DocumentEntryKind
{
    Position = 0,
    Reduction = 1
}

/// <summary>
/// Belegzeile — EINE Tabelle für alle Belegtypen. Positionen sind Freitext-fähig
/// — kein Artikel-Zwang (floQ-Entscheidung: Onboarding ohne Stammdaten-Pflicht).
///
/// <see cref="Kind"/> trennt Leistung (<see cref="DocumentEntryKind.Position"/>) und
/// materialisierte Minderungszeile (<see cref="DocumentEntryKind.Reduction"/>, je
/// USt-Satz der Basen eine, Betrag eingefroren). Die Definition der Minderung
/// (Prozent/Festbetrag, Basen) steht in <see cref="DocumentReduction"/> — Beziehungen
/// sind Fremdschlüssel, keine Array-Indizes (batOS-Belegmodell 2026-10/11).
/// Reihenfolge am Beleg ist <see cref="SortOrder"/>, nie die Id.
///
/// Tenant-scoped (denormalisiert zusätzlich zum Parent): Direktabfragen auf
/// Zeilen sind damit ebenfalls automatisch tenant-isoliert.
/// </summary>
public class DocumentEntry : TenantScopedEntity
{
    public const int MaxDetailsLength = 4000;

    public int Id { get; set; }

    public int DocumentId { get; set; }
    public Document Document { get; set; } = null!;

    public DocumentEntryKind Kind { get; set; } = DocumentEntryKind.Position;

    /// <summary>Artikel: kurze Zeile (Pflicht), Freitext.</summary>
    public string Description { get; set; } = "";

    /// <summary>Bezeichnung unter dem Artikel, mehrzeilig; "" = keine.</summary>
    public string Details { get; set; } = "";
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }

    /// <summary>USt-Satz in Prozent (20 = 20 %). Bleibt bei Reverse Charge
    /// gespeichert, wird dort nur nicht ausgewiesen.</summary>
    public decimal VatRate { get; set; }

    /// <summary>Einheit als Freitext ("Std.", "Stk.", "pauschal", …).</summary>
    public string Unit { get; set; } = "";

    /// <summary>Nur <see cref="DocumentEntryKind.Reduction"/>: die Minderung, die diese Zeile materialisiert.</summary>
    public int? ReductionId { get; set; }
    public DocumentReduction? Reduction { get; set; }

    public int SortOrder { get; set; }

    public decimal Net => Quantity * UnitPrice;
    public bool IsReduction => Kind == DocumentEntryKind.Reduction;
}
