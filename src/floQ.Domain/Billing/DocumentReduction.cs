using floQ.Domain.Tenants;

namespace floQ.Domain.Billing;

/// <summary>Eingabemodus einer Minderung: Prozent der Basen oder fester Betrag.</summary>
public enum ReductionMode
{
    Percent = 1,
    Fixed = 2
}

/// <summary>
/// Minderung (Rabatt) eines Belegs als Definition — getrennt von ihren
/// materialisierten Zeilen (<see cref="Entries"/>). Mit genau einer Basis ist sie
/// ein Positionsrabatt (gedruckt unter der Position), mit mehreren ein
/// Gesamtrabatt (Summenblock), ohne Basis ein Festbetrag. Das ist reine
/// Darstellung, kein Datenunterschied (batOS-Belegmodell).
/// </summary>
public class DocumentReduction : TenantScopedEntity
{
    public int Id { get; set; }

    public int DocumentId { get; set; }
    public Document Document { get; set; } = null!;

    public ReductionMode Mode { get; set; }

    /// <summary>Prozentsatz (10 = 10 %) — Pflicht bei <see cref="ReductionMode.Percent"/>.</summary>
    public decimal? Percent { get; set; }

    /// <summary>Fester Nettobetrag (positiv) — Pflicht bei <see cref="ReductionMode.Fixed"/>.
    /// Positionsrabatt: Betrag je Einheit; Festbetrag ohne Basis: Gesamtbetrag.</summary>
    public decimal? FixedAmount { get; set; }

    /// <summary>USt-Satz des Festbetrags ohne Basis; Prozent- und Positionsrabatte
    /// folgen den Sätzen ihrer Basen.</summary>
    public decimal? VatRate { get; set; }

    /// <summary>Bezeichnung am Beleg (Freitext); leer = „Rabatt".</summary>
    public string? Label { get; set; }

    /// <summary>Reihenfolge der Minderungen am Beleg.</summary>
    public int SortOrder { get; set; }

    public List<DocumentReductionBase> Bases { get; set; } = [];

    public List<DocumentEntry> Entries { get; set; } = [];
}

/// <summary>Basis einer Minderung: eine Leistungszeile desselben Belegs —
/// belegtreu über Composite-FKs (Minderung und Basis gehören zum selben Beleg).</summary>
public class DocumentReductionBase : TenantScopedEntity
{
    public int ReductionId { get; set; }
    public DocumentReduction Reduction { get; set; } = null!;

    public int BaseEntryId { get; set; }
    public DocumentEntry BaseEntry { get; set; } = null!;

    /// <summary>Beleg beider Seiten — erzwingt, dass Minderung und Basis zum selben Beleg gehören.</summary>
    public int DocumentId { get; set; }
}
