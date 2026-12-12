using MonocoBot.Services;

namespace MonocoBot.Tests.Services;

public class GroupMentionDetectorTests
{
    [Theory]
    [InlineData("@everyone assemble")]
    [InlineData("hey @here, a duel!")]
    [InlineData("@EVERYONE")]
    [InlineData("summon <@&123456> at once")]
    public void GroupPingsAreSpotted(string message)
        => Assert.True(GroupMentionDetector.ContainsGroupMention(message));

    /// <summary>
    /// A user mention is not a group ping and must not trigger the notice, or every ordinary
    /// errand to a named person would carry a warning about something that did not happen.
    /// </summary>
    [Theory]
    [InlineData("a word for <@123456>")]
    [InlineData("write to duke@everyone.com")]
    [InlineData("@everyonex is not a thing")]
    [InlineData("a plain message")]
    [InlineData("")]
    [InlineData(null)]
    public void OrdinaryTextIsNot(string? message)
        => Assert.False(GroupMentionDetector.ContainsGroupMention(message));

    [Fact]
    public void TheNoticeIsAddedOnlyWhenSomethingWasSuppressed()
    {
        Assert.NotEqual("", GroupMentionDetector.SuppressionNotice("@everyone assemble"));
        Assert.Equal("", GroupMentionDetector.SuppressionNotice("a word for <@123456>"));
    }
}
