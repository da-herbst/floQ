namespace floQ.Domain.Billing;

/// <summary>
/// Beleg-Summen — EIN Rechenweg für Engine, Liste, Druck und Editor-Vorschau.
/// Eingang sind alle Zeilen (Leistungen und Minderungszeilen). USt wird je Satz
/// auf den Cent gerundet; Brutto = Netto + Σ USt, damit der Summenblock am PDF
/// immer aufgeht. Bei Steuerbefreiung (<see cref="ReverseChargeMode"/> ≠ None)
/// fällt die USt weg; die Positions-Sätze bleiben gespeichert.
/// </summary>
public static class DocumentTotals
{
    public readonly record struct VatGroup(decimal Rate, decimal Net, decimal Vat);

    public static decimal Net(IEnumerable<(decimal Quantity, decimal UnitPrice, decimal VatRate)> lines)
        => Money.Round(lines.Sum(l => l.Quantity * l.UnitPrice));

    /// <summary>USt je Satz (absteigend), nur Sätze &gt; 0; bei Steuerbefreiung leer.</summary>
    public static IReadOnlyList<VatGroup> VatGroups(
        IEnumerable<(decimal Quantity, decimal UnitPrice, decimal VatRate)> lines, ReverseChargeMode mode)
    {
        if (mode != ReverseChargeMode.None) return [];
        return lines
            .GroupBy(l => l.VatRate)
            .Where(g => g.Key > 0)
            .OrderByDescending(g => g.Key)
            .Select(g =>
            {
                var net = g.Sum(l => l.Quantity * l.UnitPrice);
                return new VatGroup(g.Key, Money.Round(net), Money.Round(net * g.Key / 100m));
            })
            .ToList();
    }

    public static decimal Vat(IEnumerable<(decimal Quantity, decimal UnitPrice, decimal VatRate)> lines,
        ReverseChargeMode mode)
        => VatGroups(lines, mode).Sum(g => g.Vat);

    public static decimal Gross(IEnumerable<(decimal Quantity, decimal UnitPrice, decimal VatRate)> lines,
        ReverseChargeMode mode)
    {
        var list = lines as IReadOnlyCollection<(decimal, decimal, decimal)> ?? lines.ToList();
        return Net(list) + Vat(list, mode);
    }
}
