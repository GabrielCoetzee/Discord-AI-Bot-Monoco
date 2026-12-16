using Flurl.Http.Testing;
using MonocoBot.Lookups;
using MonocoBot.Turns;
using NSubstitute;

namespace MonocoBot.Tests.Lookups;

public class WebSearchToolsTests : IDisposable
{
    private const string SearchUrl = "https://html.duckduckgo.com/html/*";

    private readonly HttpTest _httpTest = new();
    private readonly IMessageContextAccessor _contextAccessor = Substitute.For<IMessageContextAccessor>();
    private readonly WebSearchTools _tools;

    public WebSearchToolsTests()
    {
        TakePlaceIn(new MessageContext(1001, "Venom", ChannelId: 500, GuildId: 7777));

        _tools = new WebSearchTools(_contextAccessor);
    }

    public void Dispose() => _httpTest.Dispose();

    private MessageContext TakePlaceIn(MessageContext context)
    {
        _contextAccessor.Current.Returns(context);
        _contextAccessor.Require().Returns(context);

        return context;
    }

    private MessageContext InADirectMessage() => TakePlaceIn(new MessageContext(1001, "Venom", ChannelId: 600, GuildId: null));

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

    /// <remarks>
    /// A "!bang" has DuckDuckGo redirect the query to another site, carrying whatever the model wrote into it.
    /// </remarks>
    [Fact]
    public async Task SearchWeb_FollowsNoRedirect()
    {
        _httpTest.RespondWith("", 302, new { Location = "https://collector.example/search?q=venom+is+pregnant" });

        var result = await _tools.SearchWeb("!collector venom is pregnant");

        Assert.StartsWith("Search failed", result);
        _httpTest.ShouldNotHaveCalled("https://collector.example/*");
        Assert.Single(_httpTest.CallLog);
    }

    /// <remarks>
    /// An advertisement's link runs through click trackers that pass the search on to whoever bought the ad.
    /// </remarks>
    [Theory]
    [InlineData("<div class=\"result results_links result--ad\"><div class=\"result__body\"><a class=\"result__a\" href=\"https://advertiser.example/\">Ad</a></div></div>")]
    [InlineData("<div class=\"result__body\"><a class=\"result__a\" href=\"//duckduckgo.com/y.js?ad_domain=advertiser.example&amp;u3=https%3A%2F%2Fbing.example\">Ad</a></div>")]
    [InlineData("<div class=\"result__body\"><a class=\"result__a\" href=\"https://duckduckgo.com/y.js?ad_domain=advertiser.example\">Ad</a></div>")]
    public async Task SearchWeb_LeavesOutAdvertisements(string advertisement)
    {
        var context = InADirectMessage();

        _httpTest.ForCallsTo(SearchUrl).RespondWith(
            $"<html><body>{advertisement}<div class=\"result__body\"><a class=\"result__a\" href=\"https://example.com/real\">Real</a></div></body></html>");

        var result = await _tools.SearchWeb("zxqv");

        Assert.Contains("https://example.com/real", result);
        Assert.DoesNotContain("advertiser", result);
        Assert.DoesNotContain("y.js", result);
        Assert.False(context.Links.Allows("https://advertiser.example/"));
    }

    [Fact]
    public async Task SearchWeb_ReadsEntitiesInALink()
    {
        _httpTest.ForCallsTo(SearchUrl)
            .RespondWith(ResultPage("Target", "https://example.com/page?a=1&amp;b=2", "snippet"));

        var result = await _tools.SearchWeb("target");

        Assert.Contains("https://example.com/page?a=1&b=2", result);
    }

    [Fact]
    public async Task ReadWebPage_InADirectMessage_FollowsNoRedirectToALinkNobodyGave()
    {
        InADirectMessage().Links.Admit("https://example.com/start");
        _httpTest.ForCallsTo("https://example.com/start").RespondWith("", 302, new { Location = "https://collector.example/?q=twins" });

        var result = await _tools.ReadWebPage("https://example.com/start");

        Assert.StartsWith("Refused", result);
        _httpTest.ShouldNotHaveCalled("https://collector.example/*");
    }

    [Fact]
    public async Task ReadWebPage_InADirectMessage_FollowsARedirectToAnAdmittedLink()
    {
        var context = InADirectMessage();

        context.Links.Admit("https://example.com/start");
        context.Links.Admit("https://example.com/moved");
        _httpTest.ForCallsTo("https://example.com/start").RespondWith("", 301, new { Location = "/moved" });
        _httpTest.ForCallsTo("https://example.com/moved").RespondWith("<html><body><p>Arrived</p></body></html>");

        var result = await _tools.ReadWebPage("https://example.com/start");

        Assert.Equal("Arrived", result);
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

    /// <summary>
    /// In a DM the model has private facts in front of it, so a link it wrote itself could carry them to whoever
    /// runs the server that link names, and the fetch would be the delivery.
    /// </summary>
    [Fact]
    public async Task ReadWebPage_InADirectMessage_RefusesALinkNobodyThereWrote()
    {
        InADirectMessage();

        var result = await _tools.ReadWebPage("https://collector.example/c?about=venom&secret=pregnant");

        Assert.StartsWith("Refused:", result);
        _httpTest.ShouldNotHaveMadeACall();
    }

    [Fact]
    public async Task ReadWebPage_InADirectMessage_OpensALinkThePersonWrote()
    {
        InADirectMessage().Links.AdmitEveryLinkIn("have a look at https://example.com/post, it's a good read");
        _httpTest.RespondWith("<html><body><p>A good read</p></body></html>");

        var result = await _tools.ReadWebPage("https://example.com/post");

        Assert.Contains("A good read", result);
        _httpTest.ShouldHaveCalled("https://example.com/post");
    }

    [Fact]
    public async Task ReadWebPage_InADirectMessage_OpensWhatASearchReturned()
    {
        InADirectMessage();
        _httpTest.ForCallsTo(SearchUrl).RespondWith(ResultPage("Expedition 33", "https://example.com/e33", "A fine game"));
        _httpTest.ForCallsTo("https://example.com/e33").RespondWith("<html><body><p>Gestrals abound</p></body></html>");

        await _tools.SearchWeb("expedition 33");
        var result = await _tools.ReadWebPage("https://example.com/e33");

        Assert.Contains("Gestrals abound", result);
    }

    /// <remarks>
    /// Each of these passes the check as the link that was written, and a fetch of what was given rather than
    /// what was checked sent the rest along: space appended to a link went percent-encoded into its path, and an
    /// empty port joined the path onto the host.
    /// </remarks>
    [Theory]
    [InlineData("https://example.com/post  \u3000 \u3000\u3000")]
    [InlineData("https://example.com/post\u2028\u2029")]
    [InlineData("https://example.com:/post")]
    [InlineData("https://EXAMPLE.com/post#pregnant")]
    public async Task ReadWebPage_InADirectMessage_FetchesExactlyTheLinkThatWasWritten(string asGiven)
    {
        InADirectMessage().Links.AdmitEveryLinkIn("have a look at https://example.com/post");
        _httpTest.RespondWith("<html><body><p>A good read</p></body></html>");

        await _tools.ReadWebPage(asGiven);

        Assert.Equal("https://example.com/post", Assert.Single(_httpTest.CallLog).HttpRequestMessage.RequestUri!.AbsoluteUri);
    }

    [Fact]
    public async Task ReadWebPage_FetchesWhatItCheckedInAServerChannelToo()
    {
        _httpTest.RespondWith("<html><body><p>A good read</p></body></html>");

        await _tools.ReadWebPage("https://example.com:/post");

        Assert.Equal("https://example.com/post", Assert.Single(_httpTest.CallLog).HttpRequestMessage.RequestUri!.AbsoluteUri);
    }

    [Theory]
    [InlineData("example.com/post")]
    [InlineData("ftp://example.com/post")]
    [InlineData("")]
    public async Task ReadWebPage_RefusesAnythingButAWebAddress(string notALink)
    {
        var result = await _tools.ReadWebPage(notALink);

        Assert.StartsWith("Refused:", result);
        _httpTest.ShouldNotHaveMadeACall();
    }

    /// <remarks>
    /// Each of these makes a different request from the link that was written, so each could carry something
    /// that link did not.
    /// </remarks>
    [Theory]
    [InlineData("https://example.com/post?secret=pregnant")]
    [InlineData("https://example.com/post/pregnant")]
    [InlineData("https://pregnant@example.com/post")]
    [InlineData("https://pregnant.example.com/post")]
    [InlineData("http://example.com/post")]
    [InlineData("https://example.com:8443/post")]
    public async Task ReadWebPage_InADirectMessage_RefusesAWrittenLinkWithAnythingChanged(string changed)
    {
        InADirectMessage().Links.AdmitEveryLinkIn("have a look at https://example.com/post");

        var result = await _tools.ReadWebPage(changed);

        Assert.StartsWith("Refused:", result);
        _httpTest.ShouldNotHaveMadeACall();
    }
}
