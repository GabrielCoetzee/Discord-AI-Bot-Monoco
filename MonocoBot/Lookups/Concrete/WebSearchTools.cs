using System.ComponentModel;
using System.Net;
using System.Text.RegularExpressions;
using Flurl.Http;
using HtmlAgilityPack;
using MonocoBot.Turns;

namespace MonocoBot.Lookups;

public class WebSearchTools
{
    private const string DuckDuckGoUrl = "https://html.duckduckgo.com/html/";
    private const int MaxResults = 10;
    private const int MaxSnippetLength = 200;
    private const int MaxPageLength = 4000;
    private const int MostRedirects = 5;

    private readonly IMessageContextAccessor _contextAccessor;

    public WebSearchTools(IMessageContextAccessor contextAccessor)
    {
        _contextAccessor = contextAccessor;
    }

    [Description("Searches the web and returns top results with titles, URLs, and descriptions.")]
    public async Task<string> SearchWeb([Description("The search query")] string query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return "No search query was given.";

        try
        {
            // No redirect is followed: a "!bang" or a leading "\" has DuckDuckGo send the query on to another site,
            // which in a DM would carry whatever the model put in it to a server nobody chose.
            var response = await DuckDuckGoUrl
                .WithHeader("User-Agent", Constants.BrowserUserAgent)
                .WithHeader("Accept", "text/html")
                .WithHeader("Accept-Language", "en-US,en;q=0.9")
                .WithHeader("Referer", "https://html.duckduckgo.com/")
                .WithAutoRedirect(false)
                .PostUrlEncodedAsync(new { q = query });

            if (response.StatusCode is >= 300 and < 400)
                return "Search failed: the search engine tried to send the query on to another site, and I search nowhere else. "
                     + "Search again without a \"!\" shortcut or a leading \"\\\".";

            var html = await response.GetStringAsync();

            var doc = new HtmlDocument();
            doc.LoadHtml(html);

            var resultBodies = doc.DocumentNode.SelectNodes("//div[contains(@class, 'result__body')]");

            // This scrapes HTML, so the layout can change under us. A missing results container
            // means the scrape broke, which must read differently from a search that genuinely
            // found nothing — otherwise a silently broken tool looks like an empty internet.
            if (resultBodies is null)
                return NoResultsDetected(doc);

            var results = resultBodies.Take(MaxResults).Select(ParseResult).OfType<SearchResult>().ToList();

            if (results.Count == 0)
                return NoResultsDetected(doc);

            foreach (var result in results)
                _contextAccessor.Current?.Links.Admit(result.Url);

            return $"**Search results for:** {query}\n\n{string.Join("\n", results.Select(Format))}";
        }
        catch (FlurlHttpException ex) when (ex.StatusCode == 429)
        {
            return "Search is rate limited right now. Try again shortly.";
        }
        catch (Exception ex)
        {
            return $"Search failed: {ex.Message}";
        }
    }

    [Description("Fetches and extracts the text content of a web page at the given URL. " +
        "Useful for reading articles, documentation, or any public web content. " +
        "In a private conversation it opens only a link written in the conversation you were shown, or one a search returned during this reply.")]
    public async Task<string> ReadWebPage([Description("The full URL of the web page to read (e.g., 'https://example.com')")] string url)
    {
        var context = _contextAccessor.Require();
        var link = TurnLinks.Canonical(url);

        if (link is null)
            return "Refused: that is not a web address I can open. Give the whole address on its own, beginning http:// or https://.";

        // A link the model wrote could carry what it was told in private to whoever runs the server it names.
        // Checked as written and fetched as checked, so nothing added to an admitted link reaches that server.
        if (context.IsDirectMessage && !context.Links.Allows(url))
            return "Refused: in a private conversation I open only a link written in the conversation I was shown, or one a search returned during this reply. "
                 + "To open a result from an earlier search, search for it again.";

        try
        {
            var html = context.IsDirectMessage
                ? await ReadAdmittedAsync(link, context.Links)
                : await link.WithHeader("User-Agent", Constants.BrowserUserAgent).GetStringAsync();

            if (html is null)
                return "Refused: that page sends readers on to another address, and in a private conversation I follow it only to a link "
                     + "written in the conversation I was shown, or one a search returned during this reply.";

            var doc = new HtmlDocument();
            doc.LoadHtml(html);

            foreach (var node in doc.DocumentNode.SelectNodes("//script|//style|//nav|//footer|//header|//aside|//noscript") ?? Enumerable.Empty<HtmlNode>())
                node.Remove();

            var text = doc.DocumentNode.InnerText;
            text = WebUtility.HtmlDecode(text);
            text = Regex.Replace(text, @"[ \t]+", " ");
            text = Regex.Replace(text, @"\n\s*\n+", "\n\n");
            text = text.Trim();

            if (text.Length > MaxPageLength)
                text = text[..MaxPageLength] + "\n\n... (content truncated)";

            return string.IsNullOrEmpty(text) ? "Could not extract text content from the page." : text;
        }
        catch (Exception ex)
        {
            return $"Failed to read web page: {ex.Message}";
        }
    }

    /// <summary>
    /// The page at an admitted link, following a redirect only to another admitted link, or null where it would go
    /// anywhere else.
    /// </summary>
    /// <remarks>
    /// A redirect is the server's choice of where the request goes next, and an advertiser's click link sends it on
    /// with whatever it was given. Checking the first link and following the rest unchecked would let a link that
    /// passed carry the request anywhere.
    /// </remarks>
    private static async Task<string?> ReadAdmittedAsync(string link, TurnLinks admitted)
    {
        for (var hop = 0; hop <= MostRedirects; hop++)
        {
            var response = await link
                .WithHeader("User-Agent", Constants.BrowserUserAgent)
                .WithAutoRedirect(false)
                .GetAsync();

            if (response.StatusCode is < 300 or >= 400)
                return await response.GetStringAsync();

            var next = response.Headers.TryGetFirst("Location", out var location)
                ? new Uri(new Uri(link), location).AbsoluteUri
                : null;

            if (!admitted.Allows(next))
                return null;

            link = TurnLinks.Canonical(next)!;
        }

        return null;
    }

    private static string NoResultsDetected(HtmlDocument doc)
    {
        // DuckDuckGo renders an explicit "no results" block, so its presence distinguishes a real
        // empty result set from a page we failed to parse.
        var noResults = doc.DocumentNode.SelectSingleNode("//div[contains(@class, 'no-results')]");

        if (noResults is not null)
            return "No results found. Try a different query.";

        return "Search is not working right now — the results page could not be read, "
             + "so treat this as a failure rather than an empty result. Do not guess at an answer.";
    }

    /// <remarks>
    /// An advertisement is left out: its link goes through DuckDuckGo's and the advertiser's click trackers, which
    /// pass on where the reader came from and what they searched for.
    /// </remarks>
    private static SearchResult? ParseResult(HtmlNode body)
    {
        var titleNode = body.SelectSingleNode(".//a[contains(@class, 'result__a')]");

        if (titleNode is null || IsAdvertisement(body))
            return null;

        var title = WebUtility.HtmlDecode(titleNode.InnerText.Trim());
        var actualUrl = ExtractDdgUrl(WebUtility.HtmlDecode(titleNode.GetAttributeValue("href", "")));

        if (actualUrl is not null && IsDuckDuckGo(actualUrl))
            return null;

        if (string.IsNullOrEmpty(title) || string.IsNullOrEmpty(actualUrl))
            return null;

        var snippetNode = body.SelectSingleNode(".//a[contains(@class, 'result__snippet')]");
        var snippet = snippetNode is not null
            ? WebUtility.HtmlDecode(snippetNode.InnerText.Trim())
            : "";

        if (snippet.Length > MaxSnippetLength)
            snippet = snippet[..MaxSnippetLength] + "...";

        return new SearchResult(title, actualUrl, snippet);
    }

    private static bool IsAdvertisement(HtmlNode body)
        => body.AncestorsAndSelf().Any(node => node.GetAttributeValue("class", "").Contains("result--ad"));

    private static bool IsDuckDuckGo(string url)
        => Uri.TryCreate(url.StartsWith("//") ? "https:" + url : url, UriKind.Absolute, out var uri)
            && (uri.Host == "duckduckgo.com" || uri.Host.EndsWith(".duckduckgo.com"));

    private static string Format(SearchResult result)
    {
        var line = $"- [{result.Title}]({result.Url})";

        return string.IsNullOrEmpty(result.Snippet) ? line : $"{line}\n  {result.Snippet}";
    }

    private static string? ExtractDdgUrl(string href)
    {
        if (string.IsNullOrEmpty(href))
            return null;

        if (href.Contains("uddg="))
        {
            try
            {
                var fullUrl = href.StartsWith("//") ? "https:" + href : href;
                var uri = new Uri(fullUrl);

                foreach (var param in uri.Query.TrimStart('?').Split('&'))
                {
                    var parts = param.Split('=', 2);

                    if (parts.Length == 2 && parts[0] == "uddg")
                        return WebUtility.UrlDecode(parts[1]);
                }
            }
            catch
            {
                return null;
            }
        }

        return href.StartsWith("http") ? href : null;
    }
}
