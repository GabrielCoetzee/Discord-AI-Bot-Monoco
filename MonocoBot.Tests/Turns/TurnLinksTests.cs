using MonocoBot.Turns;

namespace MonocoBot.Tests.Turns;

/// <summary>
/// A link is let through only as it was written: anything the model changes could carry what it was told in
/// private, while what never reaches the server it names may differ freely.
/// </summary>
public class TurnLinksTests
{
    private readonly TurnLinks _links = new();

    [Fact]
    public void ALinkWrittenInTextIsAdmitted()
    {
        _links.AdmitEveryLinkIn("look at https://example.com/a?b=1 and tell me what you think");

        Assert.True(_links.Allows("https://example.com/a?b=1"));
    }

    [Fact]
    public void EveryLinkInTheTextIsAdmitted()
    {
        _links.AdmitEveryLinkIn("compare https://one.example/x with http://two.example/y");

        Assert.True(_links.Allows("https://one.example/x"));
        Assert.True(_links.Allows("http://two.example/y"));
    }

    [Fact]
    public void NothingIsAdmittedUntilItIsWritten()
    {
        Assert.False(_links.Allows("https://example.com/a"));
    }

    [Theory]
    [InlineData("see https://example.com/page.")]
    [InlineData("see https://example.com/page, then reply")]
    [InlineData("is it https://example.com/page?")]
    [InlineData("(https://example.com/page)")]
    [InlineData("[the page](https://example.com/page)")]
    [InlineData("**https://example.com/page**")]
    [InlineData("<https://example.com/page>")]
    [InlineData("||https://example.com/page||")]
    [InlineData("[https://example.com/page]")]
    [InlineData("(see https://example.com/page.)")]
    public void PunctuationAroundALinkIsNotPartOfIt(string text)
    {
        _links.AdmitEveryLinkIn(text);

        Assert.True(_links.Allows("https://example.com/page"));
    }

    [Fact]
    public void ALinkIsFoundWhateverTheCaseOfItsScheme()
    {
        _links.AdmitEveryLinkIn("see HTTPS://EXAMPLE.COM/page");

        Assert.True(_links.Allows("https://example.com/page"));
    }

    [Fact]
    public void ABracketTheLinkOpenedItselfIsKept()
    {
        _links.AdmitEveryLinkIn("read https://en.wikipedia.org/wiki/Mime_(artist) first");

        Assert.True(_links.Allows("https://en.wikipedia.org/wiki/Mime_(artist)"));
    }

    [Theory]
    [InlineData("https://example.com/a#section")]
    [InlineData("https://EXAMPLE.com/a")]
    [InlineData("https://example.com:443/a")]
    [InlineData("  https://example.com/a\u3000")]
    public void WhatNeverReachesTheServerMakesNoDifference(string asOpened)
    {
        _links.Admit("https://example.com/a");

        Assert.True(_links.Allows(asOpened));
    }

    [Theory]
    [InlineData("https://example.com/a?secret=1")]
    [InlineData("https://example.com/a/secret")]
    [InlineData("https://example.com/A")]
    [InlineData("https://secret@example.com/a")]
    [InlineData("https://secret.example.com/a")]
    [InlineData("http://example.com/a")]
    [InlineData("https://example.com:8443/a")]
    public void WhatReachesTheServerMustMatch(string asOpened)
    {
        _links.Admit("https://example.com/a");

        Assert.False(_links.Allows(asOpened));
    }

    [Theory]
    [InlineData("ftp://example.com/a")]
    [InlineData("file:///etc/passwd")]
    [InlineData("not a link")]
    [InlineData("")]
    public void OnlyWebLinksAreAdmitted(string candidate)
    {
        _links.Admit(candidate);

        Assert.False(_links.Allows(candidate));
    }

    [Fact]
    public void NoLinkIsAllowedWhenNoneIsGiven()
    {
        _links.AdmitEveryLinkIn(null);

        Assert.False(_links.Allows(null));
    }
}
