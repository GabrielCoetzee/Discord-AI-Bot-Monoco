using Flurl.Http.Testing;
using MonocoBot.Lookups;

namespace MonocoBot.Tests.Lookups;

public class CurrencyHelperTests : IDisposable
{
    private readonly HttpTest _httpTest = new();

    public void Dispose() => _httpTest.Dispose();

    [Theory]
    [InlineData("ZAR", 100.0, "R100.00")]
    [InlineData("USD", 9.99, "$9.99")]
    [InlineData("EUR", 5.5, "€5.50")]
    [InlineData("GBP", 3.0, "£3.00")]
    [InlineData("XXX", 1.0, "XXX 1.00")]
    public void FormatPrice_ReturnsCorrectSymbol(string currency, double amount, string expected)
    {
        var result = CurrencyHelper.FormatPrice(amount, currency);
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("ZAR", "za")]
    [InlineData("USD", "us")]
    [InlineData("EUR", "de")]
    [InlineData("GBP", "gb")]
    [InlineData("XYZ", "za")] // unknown defaults to za
    public void GetSteamCountryCode_ReturnsCorrectCode(string currency, string expected)
    {
        var result = CurrencyHelper.GetSteamCountryCode(currency);
        Assert.Equal(expected, result);
    }
}
