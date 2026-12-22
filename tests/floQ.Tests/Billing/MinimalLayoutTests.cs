using floQ.Domain.Billing;

namespace floQ.Tests.Billing;

public class MinimalLayoutTests
{
    private static MinimalLayout Default => MinimalLayout.From([]);

    [Fact]
    public void Standard_ist_gueltig_und_erzeugt_keine_Zeilen()
    {
        var (items, errors) = MinimalLayout.ToItems(Default.Blocks, Default.Texts);
        Assert.Empty(errors);
        Assert.Empty(items);
    }

    [Fact]
    public void Nur_Abweichungen_werden_gespeichert_und_wieder_geladen()
    {
        var blocks = Default.Blocks.Select(b => b.Key == "Recipient" ? b with { Top = 60, Left = 25 } : b).ToList();
        var texts = Default.Texts.Select(t => t.Key == "TitleInvoice" ? t with { Value = " faktura " } : t).ToList();

        var (items, errors) = MinimalLayout.ToItems(blocks, texts);
        var layout = MinimalLayout.From(items);

        Assert.Empty(errors);
        Assert.Equal(2, items.Count);
        Assert.Equal("faktura", layout.Text("TitleInvoice"));
        Assert.Equal("angebot", layout.Text("TitleQuote"));
        Assert.Equal((60d, 25d), (layout.Block("Recipient").Top, layout.Block("Recipient").Left));
        Assert.False(layout.IsFoot(layout.Block("Recipient")));
        Assert.True(layout.IsFoot(layout.Block("Sender")));
    }

    [Fact]
    public void Pflichtbloecke_lassen_sich_nicht_ausblenden()
    {
        var blocks = Default.Blocks.Select(b => b with { IsVisible = false }).ToList();
        var layout = MinimalLayout.From(MinimalLayout.ToItems(blocks, []).Items);
        Assert.Equal(["Logo", "Title", "Line", "Payment", "Bank", "Thanks"], layout.Blocks.Where(b => !b.IsVisible).Select(b => b.Key));
    }

    [Theory]
    [InlineData("Table", 10, 90, 97, 10)]       // über dem Kopfrand
    [InlineData("Table", 93, 150, 97, 10)]      // rechts über das Blatt
    [InlineData("Sender", 260, -5, 36, 8)]
    [InlineData("Sender", 260, 23, 36, 500)]
    [InlineData("Sender", double.NaN, 23, 36, 8)]
    [InlineData("Gibtsnicht", 10, 10, 10, 10)]
    public void Ungueltige_Werte_werden_abgelehnt(string key, double top, double left, double width, double fontSize)
        => Assert.NotEmpty(MinimalLayout.ToItems([new LayoutBlock(key, "", top, left, width, fontSize)], []).Errors);

    [Fact]
    public void Lange_Titel_werden_verkleinert()
    {
        Assert.Equal(60, Default.TitleFontSize("rechnung"));
        Assert.InRange(Default.TitleFontSize("zahlungserinnerung"), 40, 59);
    }

    [Fact]
    public void Jeder_feste_Text_gehoert_zu_einem_Block()
        => Assert.All(Default.Texts, t => Assert.Contains(MinimalLayout.DefaultBlocks, b => b.Key == t.Block));
}
