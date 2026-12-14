using MonocoBot.Memory;

namespace MonocoBot.Tests.Memory;

/// <summary>
/// The forget command clears facts learned in DMs too, so outside a DM its reply must not reveal how
/// many there were: the same disclosure <c>Forget</c> refuses to make.
/// </summary>
public class ForgetConfirmationTests
{
    [Fact]
    public void ADirectMessageIsToldHowManyFactsWereStruck()
    {
        var reply = ForgetConfirmation.Describe(removed: 42, isDirectMessage: true);

        Assert.Contains("42", reply);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(42)]
    public void AChannelIsToldTheSameWhetherAnythingWasStruckOrNot(int removed)
    {
        var nothing = ForgetConfirmation.Describe(removed: 0, isDirectMessage: false);

        var something = ForgetConfirmation.Describe(removed, isDirectMessage: false);

        Assert.Equal(nothing, something);
    }
}
