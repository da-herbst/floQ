using floQ.Domain.Billing;

namespace floQ.Tests.Billing;

/// <summary>Kanonisches Nummern-Format — Single Source of Truth für alle
/// vergebenen Belegnummern (Zug UND Vorschau).</summary>
public class DocumentNumberConfigTests
{
    [Theory]
    [InlineData("", 4, "-", 4, 42, "2026-0042")]
    [InlineData("", 4, "", 4, 1, "20260001")]
    [InlineData("RE-", 2, "/", 3, 7, "RE-26/007")]
    [InlineData("RE-", 0, "-", 1, 15, "RE-15")]
    [InlineData("", 4, "-", 2, 123, "2026-123")]
    [InlineData("", 4, "-", 0, 1, "2026-0001")]
    [InlineData("", 4, "-11-", 4, 3, "2026-11-0003")] // Bestand vor der Einstellbarkeit
    public void Format(string prefix, int yearDigits, string separator, int padding, int sequence, string expected)
    {
        var config = new DocumentNumberConfig
        {
            Year = 2026, Prefix = prefix, YearDigits = yearDigits, Separator = separator, SequencePadding = padding
        };
        Assert.Equal(expected, config.Format(sequence));
        Assert.Equal(sequence, config.ParseSequence(expected));
    }

    [Theory]
    [InlineData("2026-11-0001")]
    [InlineData("2027-0001")]
    [InlineData("2026-")]
    [InlineData("AN-2026-0001")]
    public void Fremdes_Format_wird_nicht_gelesen(string number)
        => Assert.Null(DocumentNumberConfig.CreateDefault(DocumentType.Invoice, 2026).ParseSequence(number));

    [Fact]
    public void Standard_vergibt_keine_Nummer_doppelt()
    {
        var configs = Enum.GetValues<DocumentType>().Select(t => DocumentNumberConfig.CreateDefault(t, 2026)).ToList();
        Assert.All(configs, c => Assert.Empty(c.Validate()));
        Assert.Equal(configs.Count, configs.Select(c => c.Format(1)).Distinct().Count());
        Assert.Equal("2026-0001", configs.Single(c => c.DocumentType == DocumentType.Invoice).Format(1));
    }

    [Fact]
    public void Jahreswechsel_behaelt_Format_und_zaehlt_nur_ohne_Jahr_weiter()
    {
        var config = new DocumentNumberConfig { Year = 2026, Prefix = "R", SequencePadding = 3, CurrentCounter = 17 };
        Assert.Equal("R2027-001", Next(config.ForYear(2027)));
        config.YearDigits = 0;
        Assert.Equal("R018", Next(config.ForYear(2027)));

        static string Next(DocumentNumberConfig c) => c.Format(c.CurrentCounter + 1);
    }

    [Fact]
    public void Ungueltige_Eingaben_werden_abgelehnt()
    {
        var config = new DocumentNumberConfig
        {
            Year = 2026, Prefix = "<b>", Separator = "           ", YearDigits = 3, SequencePadding = 9, CurrentCounter = -1
        };
        Assert.Equal(5, config.Validate().Count);
    }
}

/// <summary>Geld-Rundung: kaufmännisch, 2 Stellen, weg von Null.</summary>
public class MoneyTests
{
    [Theory]
    [InlineData("1.005", "1.01")]
    [InlineData("1.004", "1.00")]
    [InlineData("-1.005", "-1.01")]
    [InlineData("2.675", "2.68")]
    public void Round_KaufmaennischWegVonNull(string input, string expected)
    {
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        Assert.Equal(decimal.Parse(expected, invariant), Money.Round(decimal.Parse(input, invariant)));
    }
}
