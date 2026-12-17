namespace floQ.Domain.Billing;

/// <summary>
/// DIE Formel für Minderungsbeträge — serverseitig, eine Stelle (Port von batOS
/// <c>DocumentReductionCalculator</c>, Festlegung 2026-11-24). Der Editor sendet nur
/// Definitionen, die Engine materialisiert daraus die Minderungszeilen (Beträge
/// negativ, Menge 1). Das JS des Editors zeigt die Vorschau mit derselben Formel
/// (<c>materializeAll</c> in <c>billing-document.js</c>).
/// <list type="bullet">
/// <item><b>Positionsrabatt</b> (genau eine Basis): Rabatt je Einheit in Euro — direkt
/// eingegeben oder <c>Round(Einzelpreis × Satz)</c>. Preis nach Rabatt = Einzelpreis −
/// Rabatt; Betrag = <c>Round(Menge × Preis nach Rabatt) − Round(Menge × Einzelpreis)</c>,
/// damit Preis nach Rabatt × Menge = Netto der Zeile aufgeht. Mehrere Positionsrabatte
/// einer Position mindern nacheinander.</item>
/// <item><b>Gesamtrabatt</b> (mehrere Basen, Prozent): je USt-Satz
/// <c>Round(Σ Netto nach Positionsrabatten × Satz)</c>.</item>
/// <item><b>Festbetrag</b> ohne Basis: eine Zeile mit dem Betrag zum angegebenen USt-Satz.</item>
/// </list>
/// </summary>
public static class DocumentReductionCalculator
{
    /// <summary>Eine materialisierte Minderungszeile: USt-Satz und Betrag (negativ).</summary>
    public readonly record struct ReductionLine(decimal VatRate, decimal Amount);

    /// <summary>Leistungszeile des Belegs: Menge, Einzelpreis und USt-Satz.</summary>
    public readonly record struct Position(decimal Quantity, decimal UnitPrice, decimal VatRate);

    /// <summary>Definition einer Minderung; <see cref="BaseIndexes"/> = Index in der Positionsliste.</summary>
    public sealed record Definition(
        ReductionMode Mode,
        decimal? Percent,
        decimal? FixedAmount,
        decimal? FixedVatRate,
        IReadOnlyList<int> BaseIndexes)
    {
        /// <summary>Genau eine Basis = Positionsrabatt (Prozent wie Euro).</summary>
        public bool IsLineReduction => BaseIndexes.Count == 1;
    }

    public const string DefaultLabel = "Rabatt";

    /// <summary>Prozentwert als Faktor (10 → 0,10).</summary>
    public static decimal AsRate(decimal percent) => percent / 100m;

    /// <summary>Rabatt je Einheit eines Positionsrabatts in Euro (positiv): direkt der
    /// Eurobetrag oder Einzelpreis × Satz, auf den Cent.</summary>
    public static decimal UnitDiscount(ReductionMode mode, decimal? percent, decimal? fixedAmount, decimal unitPrice)
        => mode == ReductionMode.Fixed
            ? Money.Round(Math.Abs(fixedAmount ?? 0m))
            : Money.Round(unitPrice * AsRate(percent ?? 0m));

    /// <summary>Alle Minderungen eines Belegs in einem Zug: erst die Positionsrabatte (in
    /// Belegreihenfolge), dann die Gesamtrabatte auf das Netto nach Positionsrabatten.
    /// Ergebnis je Definition in derselben Reihenfolge.</summary>
    public static IReadOnlyList<IReadOnlyList<ReductionLine>> MaterializeAll(
        IReadOnlyList<Position> positions, IReadOnlyList<Definition> reductions)
    {
        var result = new IReadOnlyList<ReductionLine>[reductions.Count];
        var priceAfter = positions.Select(p => p.UnitPrice).ToArray();
        var netAfter = positions.Select(p => p.Quantity * p.UnitPrice).ToArray();

        for (var k = 0; k < reductions.Count; k++)
        {
            var r = reductions[k];
            if (!r.IsLineReduction) continue;
            var i = r.BaseIndexes[0];
            var p = positions[i];
            var before = priceAfter[i];
            var after = before - UnitDiscount(r.Mode, r.Percent, r.FixedAmount, p.UnitPrice);
            var amount = Money.Round(p.Quantity * after) - Money.Round(p.Quantity * before);
            priceAfter[i] = after;
            netAfter[i] += amount;
            result[k] = amount == 0m ? [] : [new ReductionLine(p.VatRate, amount)];
        }

        for (var k = 0; k < reductions.Count; k++)
        {
            var r = reductions[k];
            if (r.IsLineReduction) continue;
            result[k] = Materialize(r.Mode, r.Percent, r.FixedAmount, r.FixedVatRate,
                r.BaseIndexes.Select(i => (netAfter[i], positions[i].VatRate)));
        }

        return result;
    }

    /// <summary>Gesamtrabatt bzw. Festbetrag aus fertigen Basis-Nettowerten.</summary>
    private static IReadOnlyList<ReductionLine> Materialize(ReductionMode mode, decimal? percent,
        decimal? fixedAmount, decimal? fixedVatRate, IEnumerable<(decimal Net, decimal VatRate)> bases)
    {
        if (mode == ReductionMode.Fixed)
        {
            var amount = Money.Round(Math.Abs(fixedAmount ?? 0m));
            return amount == 0m ? [] : [new ReductionLine(fixedVatRate ?? 0m, -amount)];
        }

        var rate = AsRate(percent ?? 0m);
        return bases
            .GroupBy(b => b.VatRate)
            .OrderByDescending(g => g.Key)
            .Select(g => new ReductionLine(g.Key, -Money.Round(g.Sum(b => b.Net) * rate)))
            .Where(l => l.Amount != 0m)
            .ToList();
    }
}
