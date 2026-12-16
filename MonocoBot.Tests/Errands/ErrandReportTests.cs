using MonocoBot.Errands;

namespace MonocoBot.Tests.Errands;

/// <summary>
/// A released errand reports to the requester, who released it, what happened, not what to say about it.
/// </summary>
public class ErrandReportTests
{
    [Theory]
    [InlineData("Refused: Duke is a bot, and I do not carry messages to bots.", "\u274c Not sent: Duke is a bot, and I do not carry messages to bots.")]
    [InlineData("the gateway is down", "\u274c Not sent: the gateway is down")]
    public void ARefusalTellsTheRequesterWhyInTheirOwnTerms(string refusal, string told)
    {
        var report = ErrandReport.Refused(refusal);

        Assert.Equal(refusal, report.ForModel);
        Assert.Equal(told, report.ForRequester);
    }
}
