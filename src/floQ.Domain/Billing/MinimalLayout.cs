using floQ.Domain.Settings;

namespace floQ.Domain.Billing;

/// <summary>Positionierter Block: Oberkante/links/Breite in mm vom Blattrand (A4), Schrift in pt.
/// Breite null = so breit wie der Inhalt, Schrift null = Block ohne Text (Linie).</summary>
public sealed record LayoutBlock(
    string Key, string Label, double Top, double Left, double? Width, double? FontSize,
    bool IsVisible = true, bool CanHide = false);

/// <summary>Fester, vom Tenant änderbarer Text („rechnung" → „faktura").
/// <paramref name="Block"/> = Block, in dem er gedruckt wird.</summary>
public sealed record LayoutText(string Key, string Label, string Block, string Value);

/// <summary>
/// Layout „Minimal" eines Tenants: Blockpositionen und feste Texte. Gespeichert werden
/// nur Abweichungen vom Standard (<see cref="BillingLayoutItem"/>-Zeilen), alles andere
/// kommt aus den Defaults hier.
///
/// Die Linie trennt Inhalt und Fuß: Blöcke ab ihrer Höhe stehen auf JEDER Seite,
/// Blöcke darüber nur auf Seite 1. Die Positionstabelle endet immer vor der Linie.
/// </summary>
public sealed class MinimalLayout
{
    public const double PageWidth = 210, PageHeight = 297;
    /// <summary>Kopfrand der Folgeseiten — höher kann die Tabelle nicht beginnen.</summary>
    public const double TableMinTop = 24;
    public const int MaxTextLength = 60;

    public const string Table = "Table", Line = "Line", Title = "Title", Logo = "Logo";

    public static readonly IReadOnlyList<LayoutBlock> DefaultBlocks =
    [
        // Wird nur gedruckt, wenn ein Logo hochgeladen ist; die Höhe folgt der Breite.
        new(Logo, "Logo", 10, 147, 40, null, CanHide: true),
        new(Title, "Titel", 25, 22, null, 60, CanHide: true),
        new("Number", "Belegnummer", 50, 23, null, 10),
        new("Date", "Datum", 50, 62, null, 10),
        new("Meta", "Leistungszeitraum", 50, 107, 80, 10),
        new(Table, "Positionstabelle", 93, 90, 97, 10),
        new(Line, "Linie", 255, 23, 164, null, CanHide: true),
        new("Sender", "Absender", 260, 23, 36, 7.8),
        new("Recipient", "Empfänger", 260, 62, 41, 7.8),
        // Pflichtangabe bei Steuerbefreiung, daher nicht ausblendbar.
        new("TaxNote", "Steuerhinweis", 260, 107, 80, 7.8),
        new("Payment", "Zahlungsziel", 267.4, 107, 80, 7.8, CanHide: true),
        new("Bank", "Bankverbindung", 273.7, 107, 80, 7.8, CanHide: true),
        new("Thanks", "Schlusszeile", 286, 107, null, 7.8, CanHide: true),
    ];

    public static readonly IReadOnlyList<LayoutText> DefaultTexts =
    [
        new("TitleInvoice", "Titel Rechnung", Title, "rechnung"),
        new("TitleQuote", "Titel Angebot", Title, "angebot"),
        new("TitleCreditNote", "Titel Gutschrift", Title, "gutschrift"),
        new("TitleCancellation", "Titel Storno", Title, "stornorechnung"),
        new("TitleReminder", "Titel Zahlungserinnerung", Title, "zahlungserinnerung"),
        new("TitleDunning", "Titel Mahnung", Title, "mahnung"),
        new("NumberPrefix", "Vor der Nummer", "Number", "Nr."),
        new("PeriodPrefix", "Vor dem Leistungszeitraum", "Meta", "Leistung:"),
        new("ColDescription", "Spalte Artikel", Table, "Artikel."),
        new("ColQuantity", "Spalte Menge", Table, "Menge."),
        new("ColPrice", "Spalte Preis", Table, "Preis."),
        new("ColUnitPrice", "Spalte Preis (mit Betrag)", Table, "Preis / Einheit."),
        new("ColTotal", "Spalte Betrag", Table, "Betrag."),
        new("Subtotal", "Zwischensumme", Table, "Zwischensumme"),
        new("Total", "Summenzeile", Table, "Gesamt"),
        new("Thanks", "Schlusszeile", "Thanks", "Vielen Dank."),
    ];

    // Unbekannte Elemente schickt nur ein Editor, der vor einem Update geöffnet wurde.
    private const string StalePage = "floq wurde aktualisiert. Bitte die Seite neu laden und das Layout noch einmal speichern.";

    private const string TextKeyPrefix = "Text.";

    private readonly Dictionary<string, LayoutBlock> _blocks;
    private readonly Dictionary<string, LayoutText> _texts;

    private MinimalLayout(IEnumerable<LayoutBlock> blocks, IEnumerable<LayoutText> texts)
    {
        _blocks = blocks.ToDictionary(b => b.Key);
        _texts = texts.ToDictionary(t => t.Key);
    }

    public IReadOnlyList<LayoutBlock> Blocks => DefaultBlocks.Select(d => _blocks[d.Key]).ToList();
    public IReadOnlyList<LayoutText> Texts => DefaultTexts.Select(d => _texts[d.Key]).ToList();

    public LayoutBlock Block(string key) => _blocks[key];
    public string Text(string key) => _texts[key].Value;

    /// <summary>Fuß-Block: steht auf jeder Seite.</summary>
    public bool IsFoot(LayoutBlock block) => block.Key != Table && block.Top >= _blocks[Line].Top;

    /// <summary>Titelgröße: lange Titel werden verkleinert, damit sie auf das Blatt passen
    /// (gleiche Formel in document-layout.js).</summary>
    public double TitleFontSize(string title)
    {
        var block = _blocks[Title];
        var size = block.FontSize!.Value;
        var estimatedWidth = title.Length * 0.52 * size * 25.4 / 72;
        var available = PageWidth - 10 - block.Left;
        return estimatedWidth <= available ? size : Math.Round(size * available / estimatedWidth, 1);
    }

    /// <summary>Gespeicherte Abweichungen über die Defaults legen.</summary>
    public static MinimalLayout From(IEnumerable<BillingLayoutItem> items)
    {
        var byKey = items.Where(i => i.Template == DocumentTemplate.Minimal)
            .GroupBy(i => i.Key).ToDictionary(g => g.Key, g => g.First());
        return new MinimalLayout(
            DefaultBlocks.Select(d => byKey.TryGetValue(d.Key, out var i)
                ? d with
                {
                    Top = i.Top ?? d.Top,
                    Left = i.Left ?? d.Left,
                    Width = d.Width is null ? null : i.Width ?? d.Width,
                    FontSize = d.FontSize is null ? null : i.FontSize ?? d.FontSize,
                    IsVisible = !d.CanHide || i.IsVisible
                }
                : d),
            DefaultTexts.Select(d => byKey.TryGetValue(TextKeyPrefix + d.Key, out var i) && !string.IsNullOrWhiteSpace(i.Text)
                ? d with { Value = i.Text }
                : d));
    }

    /// <summary>Editor-Stand → speicherbare Zeilen (nur Abweichungen). Leerer Text = Standard.</summary>
    public static (List<BillingLayoutItem> Items, List<string> Errors) ToItems(
        IReadOnlyCollection<LayoutBlock> blocks, IReadOnlyCollection<LayoutText> texts)
    {
        var errors = new List<string>();
        var items = new List<BillingLayoutItem>();
        var sort = 0;

        foreach (var b in blocks)
        {
            var d = DefaultBlocks.FirstOrDefault(x => x.Key == b.Key);
            if (d is null) { errors.Add(StalePage); continue; }

            var width = d.Width is null ? null : b.Width ?? d.Width;
            var fontSize = d.FontSize is null ? null : b.FontSize ?? d.FontSize;
            var isVisible = b.IsVisible || !d.CanHide;
            var minTop = b.Key switch { Table => TableMinTop, Line => 150, _ => 0 };
            var maxTop = b.Key == Table ? 200 : 292;

            if (!(b.Top >= minTop && b.Top <= maxTop))
                errors.Add($"{d.Label}: Position von oben muss zwischen {minTop:0} und {maxTop:0} mm liegen.");
            if (!(b.Left >= 0 && b.Left <= PageWidth - 5))
                errors.Add($"{d.Label}: Position von links liegt außerhalb des Blatts.");
            if (width is { } w && !(w >= (b.Key == Table ? 60 : 10) && b.Left + w <= PageWidth))
                errors.Add($"{d.Label}: Breite passt nicht auf das Blatt.");
            if (fontSize is { } f && !(f >= 5 && f <= 120))
                errors.Add($"{d.Label}: Schriftgröße muss zwischen 5 und 120 pt liegen.");

            if (d == d with { Top = b.Top, Left = b.Left, Width = width, FontSize = fontSize, IsVisible = isVisible })
                continue;
            items.Add(new BillingLayoutItem
            {
                Template = DocumentTemplate.Minimal, Key = d.Key, Label = d.Label, Group = "Blöcke",
                Top = b.Top, Left = b.Left, Width = width, FontSize = fontSize, IsVisible = isVisible, SortOrder = ++sort
            });
        }

        foreach (var t in texts)
        {
            var d = DefaultTexts.FirstOrDefault(x => x.Key == t.Key);
            if (d is null) { errors.Add(StalePage); continue; }
            var value = t.Value?.Trim() ?? "";
            if (value.Length > MaxTextLength)
                errors.Add($"{d.Label}: höchstens {MaxTextLength} Zeichen.");
            if (value.Length == 0 || value == d.Value) continue;
            items.Add(new BillingLayoutItem
            {
                Template = DocumentTemplate.Minimal, Key = TextKeyPrefix + d.Key, Label = d.Label, Group = "Texte",
                Text = value, SortOrder = ++sort
            });
        }

        if (items.GroupBy(i => i.Key).Any(g => g.Count() > 1))
            errors.Add("Ein Element ist doppelt enthalten.");
        return (items, errors.Distinct().ToList());
    }
}
