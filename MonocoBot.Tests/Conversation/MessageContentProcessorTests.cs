using Discord;
using MonocoBot.Conversation;
using NSubstitute;

namespace MonocoBot.Tests.Conversation;

public class MessageContentProcessorTests
{
    private readonly MessageContentProcessor _processor = new();

    [Fact]
    public void StripBotMention_RemovesAtMention()
    {
        var result = _processor.StripBotMention("<@123456> hello", 123456);
        Assert.Equal("hello", result);
    }

    [Fact]
    public void StripBotMention_RemovesNicknameMention()
    {
        var result = _processor.StripBotMention("<@!123456> hello", 123456);
        Assert.Equal("hello", result);
    }

    [Fact]
    public void StripBotMention_LeavesOtherMentionsIntact()
    {
        var result = _processor.StripBotMention("<@789> hello", 123456);
        Assert.Equal("<@789> hello", result);
    }

    [Fact]
    public void ResolveUserMentions_ReplacesIdWithDisplayName()
    {
        var mentions = new[] { (Id: 999UL, DisplayName: "Alice") };
        var result = _processor.ResolveUserMentions("hey <@999> what's up", mentions);
        Assert.Equal("hey @Alice what's up", result);
    }

    [Fact]
    public void ResolveUserMentions_ReplacesNicknameFormat()
    {
        var mentions = new[] { (Id: 999UL, DisplayName: "Alice") };
        var result = _processor.ResolveUserMentions("hey <@!999>", mentions);
        Assert.Equal("hey @Alice", result);
    }

    /// <summary>
    /// The bot's own replies are replayed to it as assistant turns, so anything this method adds
    /// is shown to the model in its own voice and comes back imitated. An annotation of the form
    /// "@Alice (Discord mention: &lt;@999&gt;)" did exactly that and appeared verbatim in answers.
    /// </summary>
    [Fact]
    public void ResolveUserMentions_LeavesNoMentionSyntaxForTheModelToCopy()
    {
        var mentions = new[] { (Id: 999UL, DisplayName: "Alice") };
        var result = _processor.ResolveUserMentions("hey <@999> and <@!999>", mentions);

        Assert.DoesNotContain("<@", result);
        Assert.DoesNotContain("Discord mention", result);
    }

    [Fact]
    public void ResolveUserMentions_EmptyMentionsList_ReturnsUnchanged()
    {
        var result = _processor.ResolveUserMentions("hey <@999>", []);
        Assert.Equal("hey <@999>", result);
    }

    /// <summary>
    /// In a direct message the author is never a guild user, so the fallback decides what the
    /// model is told. Dropping straight to the username is what made the same person read as
    /// "Venom" everywhere Discord renders them and "venom2409" inside the bot's own sentence.
    /// </summary>
    [Fact]
    public void GetAuthorDisplayName_OutsideAGuild_PrefersTheGlobalDisplayName()
    {
        var author = Substitute.For<IUser>();

        author.GlobalName.Returns("Venom");
        author.Username.Returns("venom2409");

        Assert.Equal("Venom", _processor.GetAuthorDisplayName(author));
    }

    [Fact]
    public void GetAuthorDisplayName_WithNoGlobalName_FallsBackToTheUsername()
    {
        var author = Substitute.For<IUser>();

        author.GlobalName.Returns((string?)null);
        author.Username.Returns("venom2409");

        Assert.Equal("venom2409", _processor.GetAuthorDisplayName(author));
    }

    [Fact]
    public void GetAuthorDisplayName_InAGuild_PrefersTheServerNickname()
    {
        var author = Substitute.For<IGuildUser>();

        author.DisplayName.Returns("Venom the Bold");
        author.GlobalName.Returns("Venom");
        author.Username.Returns("venom2409");

        Assert.Equal("Venom the Bold", _processor.GetAuthorDisplayName(author));
    }
}
