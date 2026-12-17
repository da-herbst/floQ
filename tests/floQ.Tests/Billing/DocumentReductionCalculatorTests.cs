using floQ.Domain.Billing;
using static floQ.Domain.Billing.DocumentReductionCalculator;

namespace floQ.Tests.Billing;

/// <summary>DIE Minderungsformel (Port batOS, Festlegung 2026-11-24): Positionsrabatt je
/// Einheit, Gesamtrabatt auf das Netto nach Positionsrabatten, Festbetrag ohne Basis.</summary>
public class DocumentReductionCalculatorTests
{
    private static Definition Line(ReductionMode mode, decimal value, int baseIndex) =>
        new(mode, mode == ReductionMode.Percent ? value : null, mode == ReductionMode.Fixed ? value : null, null, [baseIndex]);

    [Fact]
    public void Positionsrabatt_Euro_gilt_je_Einheit()
    {
        // 3 × 40,00 €, Rabatt 6,00 € je Einheit → Preis nach Rabatt 34,00 € → Netto 102,00 €.
        var result = MaterializeAll([new Position(3, 40m, 20)], [Line(ReductionMode.Fixed, 6m, 0)]);

        var line = Assert.Single(result[0]);
        Assert.Equal(-18m, line.Amount);
        Assert.Equal(20m, line.VatRate);
    }

    [Fact]
    public void Positionsrabatt_Prozent_rundet_je_Einheit_auf_den_Cent()
    {
        // 7 × 9,99 €, 15 % → 1,4985 → 1,50 € je Einheit; Betrag = R(7 × 8,49) − R(7 × 9,99) = 59,43 − 69,93.
        var result = MaterializeAll([new Position(7, 9.99m, 20)], [Line(ReductionMode.Percent, 15m, 0)]);

        Assert.Equal(-10.50m, Assert.Single(result[0]).Amount);
    }

    [Fact]
    public void Mehrere_Positionsrabatte_mindern_nacheinander()
    {
        // 2 × 100 €: −10 % (→ 90 €), dann −5 € je Einheit (→ 85 €).
        var result = MaterializeAll([new Position(2, 100m, 20)],
            [Line(ReductionMode.Percent, 10m, 0), Line(ReductionMode.Fixed, 5m, 0)]);

        Assert.Equal(-20m, Assert.Single(result[0]).Amount);
        Assert.Equal(-10m, Assert.Single(result[1]).Amount);
    }

    [Fact]
    public void Gesamtrabatt_je_USt_Satz_auf_Netto_nach_Positionsrabatten()
    {
        Position[] positions = [new(1, 100m, 20), new(1, 50m, 10), new(2, 25m, 20)];
        Definition[] reductions =
        [
            new(ReductionMode.Percent, 10m, null, null, [0, 1, 2]),
            Line(ReductionMode.Fixed, 20m, 0) // läuft trotz Reihenfolge zuerst
        ];

        var result = MaterializeAll(positions, reductions);

        // Netto 20 %: (100 − 20) + 50 = 130 → −13,00; Netto 10 %: 50 → −5,00. Absteigend nach Satz.
        Assert.Collection(result[0],
            l => { Assert.Equal(20m, l.VatRate); Assert.Equal(-13m, l.Amount); },
            l => { Assert.Equal(10m, l.VatRate); Assert.Equal(-5m, l.Amount); });
        Assert.Equal(-20m, Assert.Single(result[1]).Amount);
    }

    [Fact]
    public void Festbetrag_ohne_Basis_zum_angegebenen_Satz()
    {
        var result = MaterializeAll([new Position(1, 100m, 20)],
            [new Definition(ReductionMode.Fixed, null, 12.345m, 10m, [])]);

        var line = Assert.Single(result[0]);
        Assert.Equal(-12.35m, line.Amount);
        Assert.Equal(10m, line.VatRate);
    }

    [Fact]
    public void Nullrabatt_erzeugt_keine_Zeile()
    {
        var result = MaterializeAll([new Position(1, 100m, 20)], [Line(ReductionMode.Percent, 0m, 0)]);
        Assert.Empty(result[0]);
    }
}

/// <summary>Summen: USt je Satz auf den Cent, Brutto = Netto + Σ USt — Summenblock geht immer auf.</summary>
public class DocumentTotalsTests
{
    [Fact]
    public void Brutto_ist_Netto_plus_gerundete_USt_je_Satz()
    {
        (decimal, decimal, decimal)[] lines = [(1m, 10.005m, 20m), (1m, 3.333m, 10m), (1m, -1m, 20m)];

        var groups = DocumentTotals.VatGroups(lines, ReverseChargeMode.None);

        Assert.Equal(12.34m, DocumentTotals.Net(lines));
        Assert.Collection(groups,
            g => { Assert.Equal(20m, g.Rate); Assert.Equal(1.80m, g.Vat); },
            g => { Assert.Equal(10m, g.Rate); Assert.Equal(0.33m, g.Vat); });
        Assert.Equal(12.34m + 1.80m + 0.33m, DocumentTotals.Gross(lines, ReverseChargeMode.None));
    }

    [Fact]
    public void Steuerbefreiung_ohne_USt()
    {
        (decimal, decimal, decimal)[] lines = [(2m, 50m, 20m)];
        Assert.Empty(DocumentTotals.VatGroups(lines, ReverseChargeMode.EuReverseCharge));
        Assert.Equal(100m, DocumentTotals.Gross(lines, ReverseChargeMode.SmallBusiness));
    }
}

/// <summary>Zahlungsstand gegen den Saldo (Brutto − wirksame Gutschriften).</summary>
public class InvoiceSettlementTests
{
    [Theory]
    [InlineData(100, 0, 0, InvoicePaymentState.Open)]
    [InlineData(100, 0, 40, InvoicePaymentState.PartiallyPaid)]
    [InlineData(100, 20, 80, InvoicePaymentState.Paid)]
    [InlineData(100, 20, 100, InvoicePaymentState.Overpaid)]
    public void Zustand_gegen_den_Saldo(decimal gross, decimal credit, decimal paid, InvoicePaymentState expected)
        => Assert.Equal(expected, InvoiceSettlement.StateOf(InvoiceSettlement.Saldo(gross, credit), paid));

    [Fact]
    public void Skonto_ist_kein_Geld()
    {
        Assert.False(InvoiceSettlement.IsMoney(PaymentMethod.CashDiscount));
        Assert.True(InvoiceSettlement.IsMoney(PaymentMethod.BankTransfer));
    }
}
