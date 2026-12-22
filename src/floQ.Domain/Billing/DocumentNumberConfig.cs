using floQ.Domain.Tenants;

namespace floQ.Domain.Billing;

/// <summary>
/// Nummernkreis pro Tenant, Beleg und Jahr: Format plus Zähler.
/// Aufbau: <c>{Prefix}{Jahr}{Separator}{Zähler}</c>, z.B. <c>2026-0042</c>,
/// <c>RE-26/042</c> oder ohne Jahr <c>RE-42</c>. Vom Tenant einstellbar.
///
/// Lückenlosigkeit: Der Zähler wird ausschließlich beim Abschluss (Finalize)
/// in einer Transaktion mit SELECT … FOR UPDATE auf diese Zeile inkrementiert —
/// parallele Abschlüsse werden serialisiert, keine Nummer doppelt, keine Lücke.
/// </summary>
public class DocumentNumberConfig : TenantScopedEntity
{
    public const int MaxPrefixLength = 10, MaxSeparatorLength = 10, MaxPadding = 8, MaxSequence = 99_999_999;

    public int Id { get; set; }

    public DocumentType DocumentType { get; set; }
    public int Year { get; set; }

    /// <summary>Letzte vergebene Sequenz (0 = noch keine).</summary>
    public int CurrentCounter { get; set; }

    /// <summary>Fester Text am Anfang ("" = keiner).</summary>
    public string Prefix { get; set; } = "";

    /// <summary>Jahr in der Nummer: 4 = 2026, 2 = 26, 0 = ohne Jahr
    /// (dann läuft der Zähler über den Jahreswechsel weiter).</summary>
    public int YearDigits { get; set; } = 4;

    /// <summary>Trenner zwischen Jahr und Zähler; ohne Jahr nicht gedruckt.</summary>
    public string Separator { get; set; } = "-";

    /// <summary>Stellen des Zählers (links genullt), 1–8.</summary>
    public int SequencePadding { get; set; } = 4;

    /// <summary>Alles vor dem Zähler.</summary>
    public string Stem => Prefix + YearDigits switch
    {
        0 => "",
        2 => $"{Year % 100:D2}{Separator}",
        _ => $"{Year}{Separator}"
    };

    /// <summary>Kanonisches Nummern-Format — Single Source of Truth.</summary>
    public string Format(int sequence)
        => Stem + sequence.ToString().PadLeft(SequencePadding < 1 ? 4 : SequencePadding, '0');

    /// <summary>Zählerstand einer Nummer dieses Formats; null = anderes Format.</summary>
    public int? ParseSequence(string number)
        => number.StartsWith(Stem, StringComparison.Ordinal)
           && number.Length > Stem.Length
           && number.AsSpan(Stem.Length).IndexOfAnyExceptInRange('0', '9') < 0
           && int.TryParse(number.AsSpan(Stem.Length), out var sequence)
            ? sequence : null;

    /// <summary>Startwerte: Rechnungen tragen die nackte Nummer, alles andere ein
    /// Kürzel davor — sonst gäbe es dieselbe Nummer zweimal.</summary>
    public static DocumentNumberConfig CreateDefault(DocumentType type, int year) => new()
    {
        DocumentType = type,
        Year = year,
        Prefix = type switch
        {
            DocumentType.Quote => "AN-",
            DocumentType.CreditNote => "GS-",
            DocumentType.CancellationInvoice => "SR-",
            DocumentType.PaymentReminder => "MA-",
            _ => ""
        }
    };

    /// <summary>Nummernkreis eines späteren Jahres: gleiches Format, Zähler ab 1 —
    /// außer das Jahr fehlt in der Nummer, dann zählt er weiter.</summary>
    public DocumentNumberConfig ForYear(int year) => new()
    {
        DocumentType = DocumentType,
        Year = year,
        Prefix = Prefix,
        YearDigits = YearDigits,
        Separator = Separator,
        SequencePadding = SequencePadding,
        CurrentCounter = YearDigits == 0 ? CurrentCounter : 0
    };

    /// <summary>Eingaben des Tenants prüfen; leer = gültig.</summary>
    public List<string> Validate()
    {
        var errors = new List<string>();
        if (Prefix.Length > MaxPrefixLength || !IsPrintable(Prefix))
            errors.Add($"Der Text davor darf höchstens {MaxPrefixLength} Zeichen haben: Buchstaben, Ziffern und - / . _");
        if (Separator.Length > MaxSeparatorLength || !IsPrintable(Separator))
            errors.Add($"Der Trenner darf höchstens {MaxSeparatorLength} Zeichen haben: Buchstaben, Ziffern und - / . _");
        if (YearDigits is not (0 or 2 or 4)) errors.Add("Das Jahr kann vierstellig, zweistellig oder gar nicht gedruckt werden.");
        if (SequencePadding is < 1 or > MaxPadding) errors.Add($"Die Stellen müssen zwischen 1 und {MaxPadding} liegen.");
        if (CurrentCounter is < 0 or >= MaxSequence) errors.Add($"Die nächste Nummer muss zwischen 1 und {MaxSequence} liegen.");
        return errors;
    }

    private static bool IsPrintable(string value) => value.All(c => char.IsLetterOrDigit(c) || c is '-' or '/' or '.' or '_');

    /// <summary>Belegnummer für Dateinamen („2026/001" → „2026-001").</summary>
    public static string ToFileName(string number) => number.Replace('/', '-');
}
