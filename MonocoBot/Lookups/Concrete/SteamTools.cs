using System.ComponentModel;
using Flurl.Http;

namespace MonocoBot.Lookups;

public class SteamTools
{
    private const string SteamStoreBaseUrl = "https://store.steampowered.com/api";
    private const int MaxGames = 3;

    [Description("Looks up the current price of a game on the Steam store, including any active discount. " +
        "Prices default to South African Rand (ZAR). Specify a different currency code if needed (e.g. USD, EUR, GBP).")]
    public async Task<string> LookupSteamPrice(
        [Description("The name of the game to look up on Steam")] string gameName,
        [Description("Currency code for prices (default: ZAR). Examples: USD, EUR, GBP, CAD, AUD")] string currency = "ZAR")
    {
        try
        {
            currency = currency.ToUpperInvariant();

            var cc = CurrencyHelper.GetSteamCountryCode(currency);

            var searchDoc = await $"{SteamStoreBaseUrl}/storesearch/"
                .WithHeader("User-Agent", Constants.BotUserAgent)
                .WithAutoRedirect(false)
                .SetQueryParams(new { term = gameName, l = "english", cc })
                .GetJsonAsync<SteamSearchResponse>();

            if (searchDoc.Total == 0)
                return $"No games found matching '{gameName}' on Steam.";

            var lines = new List<string>();

            foreach (var item in searchDoc.Items.Take(MaxGames))
                lines.Add(await DescribeAsync(item, cc, currency));

            return $"**Steam prices for \"{gameName}\" ({currency}):**\n{string.Join("\n", lines)}";
        }
        catch (Exception ex)
        {
            return $"Failed to look up Steam price: {ex.Message}";
        }
    }

    private static async Task<string> DescribeAsync(SteamSearchItem item, string cc, string requestedCurrency)
    {
        var storeUrl = $"https://store.steampowered.com/app/{item.Id}";

        var detailsResponse = await $"{SteamStoreBaseUrl}/appdetails"
            .WithHeader("User-Agent", Constants.BotUserAgent)
            .WithAutoRedirect(false)
            .SetQueryParams(new { appids = item.Id, cc })
            .GetJsonAsync<Dictionary<string, SteamAppDetailsResponse>>();

        if (!detailsResponse.TryGetValue(item.Id.ToString(), out var appDetails) || !appDetails.Success || appDetails.Data is null)
            return $"- **{item.Name}** — details unavailable ([Steam]({storeUrl}))";

        if (appDetails.Data.IsFree)
            return $"- **{item.Name}** — **Free to Play** ([Steam]({storeUrl}))";

        if (appDetails.Data.PriceOverview is null)
            return $"- **{item.Name}** — price unavailable ([Steam]({storeUrl}))";

        var priceText = FormatPrice(appDetails.Data.PriceOverview, requestedCurrency, cc);

        return $"- **{item.Name}** — {priceText} ([Steam]({storeUrl}))";
    }

    // Steam sets regional prices independently, so a price returned in one currency cannot be
    // converted into another by exchange rate without inventing a figure Steam would never charge.
    // A currency with no mapped region is queried against the fallback store, so the mismatch is
    // reported as the bot's own substitution rather than blamed on Steam.
    private static string FormatPrice(SteamPriceOverview priceOverview, string requestedCurrency, string countryCode)
    {
        var finalPrice = priceOverview.Final / 100.0;
        var initialPrice = priceOverview.Initial / 100.0;
        var priceCurrency = priceOverview.Currency;

        var priceText = priceOverview.DiscountPercent > 0
            ? $"**{CurrencyHelper.FormatPrice(finalPrice, priceCurrency)}** " +
              $"(~~{CurrencyHelper.FormatPrice(initialPrice, priceCurrency)}~~ -{priceOverview.DiscountPercent}%)"
            : $"**{CurrencyHelper.FormatPrice(finalPrice, priceCurrency)}**";

        if (priceCurrency.Equals(requestedCurrency, StringComparison.OrdinalIgnoreCase))
            return priceText;

        return $"{priceText} — {requestedCurrency} has no Steam region I can query, " +
               $"so this is the {countryCode.ToUpperInvariant()} store priced in {priceCurrency}";
    }
}
