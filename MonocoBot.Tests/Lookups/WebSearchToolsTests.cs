using Flurl.Http.Testing;
using MonocoBot.Lookups;

namespace MonocoBot.Tests.Lookups;

public class WebSearchToolsTests : IDisposable
{
    private const string SearchUrl = "https://html.duckduckgo.com/html/*";

    private readonly HttpTest _httpTest = new();
    private readonly WebSearchTools _tools = new();

    public void Dispose() => _httpTest.Dispose();

    private static string ResultPage(string title, string url, string snippet)
        => $"""
            <html><body>
              <div class="result__body">
                <a class="result__a" href="{url}">{title}</a>
                <a class="result__snippet">{snippet}</a>
              </div>
            </body></html>
            """;

    [Fact]
    public async Task SearchWeb_WithResults_ReturnsFormattedResults()
    {
        _httpTest.ForCallsTo(SearchUrl)
            .RespondWith(ResultPage("Expedition 33", "https://example.com/e33", "A fine game"));

        var result = await _tools.SearchWeb("expedition 33");

        Assert.Contains("[Expedition 33](https://example.com/e33)", result);
        Assert.Contains("A fine game", result);
    }

    [Fact]
    public async Task SearchWeb_DecodesRedirectUrls()
    {
        _httpTest.ForCallsTo(SearchUrl)
            .RespondWith(ResultPage("Target", "//duckduckgo.com/l/?uddg=https%3A%2F%2Fexample.com%2Freal", "snippet"));

        var result = await _tools.SearchWeb("anything");

        Assert.Contains("https://example.com/real", result);
    }

    [Fact]
    public async Task SearchWeb_GenuinelyNoResults_SaysSo()
    {
        _httpTest.ForCallsTo(SearchUrl)
            .RespondWith("<html><body><div class=\"no-results\">No results.</div></body></html>");

        var result = await _tools.SearchWeb("zzzzzzz");

        Assert.Contains("No results found", result);
        Assert.DoesNotContain("not working", result);
    }

    [Fact]
    public async Task SearchWeb_UnparseablePage_ReportsFailureNotEmptiness()
    {
        // The whole point: scraped markup can change under us, and a broken scrape must not look
        // like an empty internet, or the model answers confidently from nothing.
        _httpTest.ForCallsTo(SearchUrl)
            .RespondWith("<html><body><div class=\"brand-new-layout\">results here</div></body></html>");

        var result = await _tools.SearchWeb("anything");

        Assert.Contains("not working", result);
        Assert.Contains("failure rather than an empty result", result);
    }

    [Fact]
    public async Task SearchWeb_RateLimited_ReturnsRateLimitMessage()
    {
        _httpTest.ForCallsTo(SearchUrl).RespondWith("slow down", 429);

        var result = await _tools.SearchWeb("anything");

        Assert.Contains("rate limited", result);
    }

    [Fact]
    public async Task SearchWeb_HttpError_ReturnsErrorMessage()
    {
        _httpTest.ForCallsTo(SearchUrl).RespondWith("boom", 500);

        var result = await _tools.SearchWeb("anything");

        Assert.Contains("Search failed", result);
    }

    [Fact]
    public async Task SearchWeb_EmptyQuery_IsRejectedWithoutCallingOut()
    {
        var result = await _tools.SearchWeb("   ");

        Assert.Contains("No search query", result);
        _httpTest.ShouldNotHaveCalled(SearchUrl);
    }

    [Fact]
    public async Task ReadWebPage_ValidHtml_ReturnsExtractedText()
    {
        _httpTest.RespondWith("<html><body><p>Hello world</p></body></html>");

        var result = await _tools.ReadWebPage("https://example.com");

        Assert.Contains("Hello world", result);
    }

    [Fact]
    public async Task ReadWebPage_LongContent_TruncatesAt4000()
    {
        _httpTest.RespondWith($"<html><body><p>{new string('x', 5000)}</p></body></html>");

        var result = await _tools.ReadWebPage("https://example.com");

        Assert.Contains("content truncated", result);
    }

    [Fact]
    public async Task ReadWebPage_HttpError_ReturnsErrorMessage()
    {
        _httpTest.RespondWith("not found", 404);

        var result = await _tools.ReadWebPage("https://example.com");

        Assert.Contains("Failed to read web page", result);
    }
}
