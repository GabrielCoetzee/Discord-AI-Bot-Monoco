using System.ComponentModel;
using System.Net;
using System.Text.RegularExpressions;
using Flurl.Http;
using HtmlAgilityPack;

namespace MonocoBot.Lookups;

public class WebSearchTools
{
    private const string DuckDuckGoUrl = "https://html.duckduckgo.com/html/";
    private const int MaxResults = 10;
    private const int MaxSnippetLength = 200;
    private const int MaxPageLength = 4000;

    [Description("Searches the web and returns top results with titles, URLs, and descriptions.")]
    public async Task<string> SearchWeb([Description("The search query")] string query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return "No search query was given.";

        try
        {
            var html = await DuckDuckGoUrl
                .WithHeader("User-Agent", Constants.BrowserUserAgent)
                .WithHeader("Accept", "text/html")
                .WithHeader("Accept-Language", "en-US,en;q=0.9")
                .WithHeader("Referer", "https://html.duckduckgo.com/")
                .PostUrlEncodedAsync(new { q = query })
                .ReceiveString();

            var doc = new HtmlDocument();
            doc.LoadHtml(html);

            var resultBodies = doc.DocumentNode.SelectNodes("//div[contains(@class, 'result__body')]");

            // This scrapes HTML, so the layout can change under us. A missing results container
            // means the scrape broke, which must read differently from a search that genuinely
            // found nothing — otherwise a silently broken tool looks like an empty internet.
            if (resultBodies is null)
                return NoResultsDetected(doc);

            var lines = resultBodies.Take(MaxResults).Select(FormatResult).OfType<string>().ToList();

            if (lines.Count == 0)
                return NoResultsDetected(doc);

            return $"**Search results for:** {query}\n\n{string.Join("\n", lines)}";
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
        "Useful for reading articles, documentation, or any public web content.")]
    public async Task<string> ReadWebPage([Description("The full URL of the web page to read (e.g., 'https://example.com')")] string url)
    {
        try
        {
            var html = await url
                .WithHeader("User-Agent", Constants.BrowserUserAgent)
                .GetStringAsync();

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

    private static string? FormatResult(HtmlNode body)
    {
        var titleNode = body.SelectSingleNode(".//a[contains(@class, 'result__a')]");

        if (titleNode is null)
            return null;

        var title = WebUtility.HtmlDecode(titleNode.InnerText.Trim());
        var actualUrl = ExtractDdgUrl(titleNode.GetAttributeValue("href", ""));

        if (string.IsNullOrEmpty(title) || string.IsNullOrEmpty(actualUrl))
            return null;

        var snippetNode = body.SelectSingleNode(".//a[contains(@class, 'result__snippet')]");
        var snippet = snippetNode is not null
            ? WebUtility.HtmlDecode(snippetNode.InnerText.Trim())
            : "";

        if (snippet.Length > MaxSnippetLength)
            snippet = snippet[..MaxSnippetLength] + "...";

        var line = $"- [{title}]({actualUrl})";

        return string.IsNullOrEmpty(snippet) ? line : $"{line}\n  {snippet}";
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
