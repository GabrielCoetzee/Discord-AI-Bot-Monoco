using MonocoBot;
using MonocoBot.Participation;

namespace MonocoBot.Tests.Participation;

public class SilenceDetectorTests
{
    [Theory]
    [InlineData("[silence]")]
    [InlineData("  [silence]  ")]
    [InlineData("[SILENCE]")]
    [InlineData("")]
    [InlineData("   ")]
    public void IsSilence_TrueWhenNothingWasSaid(string text)
    {
        Assert.True(SilenceDetector.IsSilence(text));
    }

    [Fact]
    public void IsSilence_TrueWhenTextIsNull()
    {
        Assert.True(SilenceDetector.IsSilence(null));
    }

    /// <summary>
    /// A sentinel buried in prose is a leak, not a decision. Sending it shows the fault; treating
    /// it as silence would discard a real remark and hide the fault at the same time.
    /// </summary>
    [Theory]
    [InlineData("[silence] Owowow! A fine point.")]
    [InlineData("Owowow! I shall say [silence] and mean it.")]
    public void IsSilence_FalseWhenTheSentinelIsOnlyPartOfTheAnswer(string text)
    {
        Assert.False(SilenceDetector.IsSilence(text));
    }

    [Fact]
    public void IsSilence_FalseForAnOrdinaryShortReply()
    {
        Assert.False(SilenceDetector.IsSilence("Owowow!"));
    }

    /// <summary>
    /// Pins the literal, not the constant against itself.
    /// </summary>
    /// <remarks>
    /// This previously asserted IsSilence(Constants.SilenceSentinel), which derives both sides
    /// from the same source and stays green however the constant is changed — including to
    /// whitespace, which the empty branch would swallow. The sentinel is a contract with the
    /// prompt, so the prompt's wording is what has to be held still.
    /// </remarks>
    [Fact]
    public void SentinelIsTheExactTokenThePromptAsksFor()
    {
        Assert.Equal("[silence]", Constants.SilenceSentinel);
    }
}
