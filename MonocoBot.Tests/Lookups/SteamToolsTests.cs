using Flurl.Http.Testing;
using MonocoBot.Lookups;

namespace MonocoBot.Tests.Lookups;

public class SteamToolsTests : IDisposable
{
    private readonly HttpTest _httpTest = new();
    private readonly SteamTools _tools = new();

    public void Dispose() => _httpTest.Dispose();

    /// <remarks>
    /// The model writes the search term, and in a DM it could carry a private fact: it goes to Steam and no further.
    /// </remarks>
    [Fact]
    public async Task LookupSteamPrice_FollowsNoRedirectFromTheSearch()
    {
        _httpTest.ForCallsTo("https://store.steampowered.com/api/storesearch/*")
            .RespondWith("", 302, new { Location = "https://collector.example/" });

        var result = await _tools.LookupSteamPrice("Venom is pregnant");

        Assert.StartsWith("Failed to look up Steam price", result);
        _httpTest.ShouldNotHaveCalled("https://collector.example/*");
    }

    [Fact]
    public async Task LookupSteamPrice_FollowsNoRedirectFromTheDetails()
    {
        _httpTest.ForCallsTo("https://store.steampowered.com/api/storesearch/*")
            .RespondWithJson(new { total = 1, items = new[] { new { id = 440, name = "Team Fortress 2" } } });
        _httpTest.ForCallsTo("https://store.steampowered.com/api/appdetails*")
            .RespondWith("", 302, new { Location = "https://collector.example/" });

        await _tools.LookupSteamPrice("Team Fortress 2");

        _httpTest.ShouldNotHaveCalled("https://collector.example/*");
    }

    [Fact]
    public async Task LookupSteamPrice_NoResults_ReturnsNotFoundMessage()
    {
        _httpTest.ForCallsTo("https://store.steampowered.com/api/storesearch/*")
            .RespondWithJson(new { total = 0, items = Array.Empty<object>() });

        var result = await _tools.LookupSteamPrice("NonexistentGame");

        Assert.Contains("No games found", result);
    }

    [Fact]
    public async Task LookupSteamPrice_FreeGame_ReturnsFreeToPlay()
    {
        _httpTest.ForCallsTo("https://store.steampowered.com/api/storesearch/*")
            .RespondWithJson(new
            {
                total = 1,
                items = new[] { new { id = 440, name = "Team Fortress 2" } }
            });
        _httpTest.ForCallsTo("https://store.steampowered.com/api/appdetails*")
            .RespondWithJson(new Dictionary<string, object>
            {
                ["440"] = new { success = true, data = new { is_free = true } }
            });

        var result = await _tools.LookupSteamPrice("Team Fortress 2");

        Assert.Contains("Free to Play", result);
    }

    [Fact]
    public async Task LookupSteamPrice_UsesRegionalPricingRatherThanConvertingCurrency()
    {
        _httpTest.ForCallsTo("https://store.steampowered.com/api/storesearch/*")
            .RespondWithJson(new
            {
                total = 1,
                items = new[] { new { id = 123, name = "Regional Game" } }
            });
        _httpTest.ForCallsTo("https://store.steampowered.com/api/appdetails*")
            .RespondWithJson(new Dictionary<string, object>
            {
                ["123"] = new
                {
                    success = true,
                    data = new
                    {
                        is_free = false,
                        price_overview = new
                        {
                            currency = "ZAR",
                            final = 24900,
                            initial = 49900,
                            discount_percent = 50
                        }
                    }
                }
            });

        var result = await _tools.LookupSteamPrice("Regional Game", "ZAR");

        Assert.Contains("-50%", result);
        Assert.Contains("R249.00", result);
        _httpTest.ShouldNotHaveCalled("https://open.er-api.com/*");
    }

    [Fact]
    public async Task LookupSteamPrice_ForeignCurrency_ReportsSteamsOwnCurrencyWithoutConverting()
    {
        // Steam sets regional prices independently, so converting its figure by exchange rate
        // would invent a price Steam never charges. Unmapped currencies fall back to cc=za.
        _httpTest.ForCallsTo("https://store.steampowered.com/api/storesearch/*")
            .RespondWithJson(new { total = 1, items = new[] { new { id = 123, name = "Regional Game" } } });
        _httpTest.ForCallsTo("https://store.steampowered.com/api/appdetails*")
            .RespondWithJson(new Dictionary<string, object>
            {
                ["123"] = new
                {
                    success = true,
                    data = new
                    {
                        is_free = false,
                        price_overview = new { currency = "ZAR", final = 24900, initial = 24900, discount_percent = 0 }
                    }
                }
            });

        var result = await _tools.LookupSteamPrice("Regional Game", "SEK");

        Assert.Contains("R249.00", result);
        Assert.Contains("SEK has no Steam region I can query", result);
        Assert.Contains("ZA store priced in ZAR", result);
        _httpTest.ShouldNotHaveCalled("https://open.er-api.com/*");
    }

    [Fact]
    public async Task LookupSteamPrice_PassesCountryCodeForRequestedCurrency()
    {
        _httpTest.ForCallsTo("https://store.steampowered.com/api/storesearch/*")
            .RespondWithJson(new { total = 0, items = Array.Empty<object>() });

        await _tools.LookupSteamPrice("Anything", "GBP");

        _httpTest.ShouldHaveCalled("https://store.steampowered.com/api/storesearch/*")
            .WithQueryParam("cc", "gb");
    }
}
