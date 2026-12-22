using floQ.Domain.Settings;

namespace floQ.Tests.Settings;

public class IbanTests
{
    [Theory]
    [InlineData("AT611904300234573201")]
    [InlineData("AT61 1904 3002 3457 3201")]
    [InlineData("AT61\u00A01904\u00A03002\u00A03457\u00A03201")]
    [InlineData(" at61\u202F1904\u20093002-3457\t3201\u200B")]
    public void Jede_Schreibweise_ergibt_saubere_Vierergruppen(string input)
    {
        Assert.Equal("AT611904300234573201", Iban.Normalize(input));
        Assert.Equal("AT61 1904 3002 3457 3201", Iban.Format(input));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" \u00A0 ")]
    public void Leer_bleibt_leer(string? input)
    {
        Assert.Null(Iban.Normalize(input));
        Assert.Equal("", Iban.Format(input));
    }
}
