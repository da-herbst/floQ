namespace floQ.Domain.Settings;

/// <summary>IBAN-Schreibweise: gespeichert ohne Trennzeichen, gedruckt in Vierergruppen.</summary>
public static class Iban
{
    /// <summary>Nur Buchstaben und Ziffern, groß. Beim Einfügen aus Webseiten oder PDFs
    /// kommen auch geschützte und schmale Leerzeichen mit — nicht nur das normale.</summary>
    public static string? Normalize(string? iban)
    {
        var chars = (iban ?? "").Where(char.IsAsciiLetterOrDigit).Select(char.ToUpperInvariant).ToArray();
        return chars.Length == 0 ? null : new string(chars);
    }

    public static string Format(string? iban)
        => string.Join(" ", (Normalize(iban) ?? "").Chunk(4).Select(c => new string(c)));
}
