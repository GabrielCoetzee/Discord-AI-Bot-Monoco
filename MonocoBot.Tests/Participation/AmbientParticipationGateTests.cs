using Microsoft.Extensions.Options;
using MonocoBot.Configuration;
using MonocoBot.Participation;

namespace MonocoBot.Tests.Participation;

public class AmbientParticipationGateTests
{
    private const ulong Channel = 500;

    private static AmbientParticipationGate Gate(
        int messagesBeforeSpeaking = 4,
        int cooldownMinutes = 0,
        int perHour = 20,
        bool enabled = true,
        params ulong[] denied)
        => new(Options.Create(new BotOptions
        {
            AmbientParticipationEnabled = enabled,
            AmbientMessagesBeforeSpeaking = messagesBeforeSpeaking,
            AmbientCooldownMinutes = cooldownMinutes,
            MaxAmbientRepliesPerHour = perHour,
            AmbientDeniedChannelIds = [.. denied]
        }));

    private static void Activity(AmbientParticipationGate gate, int count, ulong channelId = Channel)
    {
        for (var i = 0; i < count; i++)
            gate.NoteActivity(channelId);
    }

    [Fact]
    public void BelowTheActivityThreshold_StaysShut()
    {
        var gate = Gate();

        Activity(gate, 3);

        Assert.False(gate.TryOpen(Channel));
    }

    [Fact]
    public void AtTheActivityThreshold_Opens()
    {
        var gate = Gate();

        Activity(gate, 4);

        Assert.True(gate.TryOpen(Channel));
    }

    [Fact]
    public void OpeningRestartsTheCount()
    {
        var gate = Gate();

        Activity(gate, 4);

        Assert.True(gate.TryOpen(Channel));
        Assert.False(gate.TryOpen(Channel));

        Activity(gate, 4);

        Assert.True(gate.TryOpen(Channel));
    }

    /// <summary>
    /// The quiet period runs from the last time the bot spoke, however it came to speak — a reply
    /// to someone counts, or it would answer a question and immediately interject on top of itself.
    /// </summary>
    [Fact]
    public void SpeakingStartsTheQuietPeriod()
    {
        var gate = Gate(cooldownMinutes: 10);

        Activity(gate, 10);
        gate.NoteSpoke(Channel);
        Activity(gate, 10);

        Assert.False(gate.TryOpen(Channel));
    }

    [Fact]
    public void DeniedChannel_NeverOpens()
    {
        var gate = Gate(denied: Channel);

        Activity(gate, 50);

        Assert.False(gate.TryOpen(Channel));
    }

    [Fact]
    public void DenylistAppliesPerChannel()
    {
        const ulong other = 501;
        var gate = Gate(denied: Channel);

        Activity(gate, 4, other);

        Assert.True(gate.TryOpen(other));
    }

    [Fact]
    public void Disabled_NeverOpens()
    {
        var gate = Gate(enabled: false);

        Activity(gate, 50);

        Assert.False(gate.TryOpen(Channel));
    }

    [Fact]
    public void HourlyCeilingIsSharedAcrossChannels()
    {
        const ulong other = 501;
        var gate = Gate(perHour: 1);

        Activity(gate, 4);
        Activity(gate, 4, other);

        Assert.True(gate.TryOpen(Channel));
        Assert.False(gate.TryOpen(other));
    }

    [Fact]
    public void ZeroHourlyCeiling_DisablesSpeaking()
    {
        var gate = Gate(perHour: 0);

        Activity(gate, 50);

        Assert.False(gate.TryOpen(Channel));
    }

    /// <summary>
    /// The hourly permit is spent only when the gate actually opens. Were it taken first, the
    /// quiet channels the bot never speaks in would consume the whole budget before a busy one
    /// ever reached its threshold.
    /// </summary>
    [Fact]
    public void RefusalByTheCheapRulesCostsNoBudget()
    {
        var gate = Gate(perHour: 1);

        for (var i = 0; i < 20; i++)
            Assert.False(gate.TryOpen(Channel));

        Activity(gate, 4);

        Assert.True(gate.TryOpen(Channel));
    }

    /// <summary>
    /// A permit buys an inference. When the turn it authorised never reached the model the
    /// permit bought nothing, and a provider outage would otherwise drain the whole hour and
    /// leave the bot mute afterwards having produced nothing.
    /// </summary>
    [Fact]
    public void RefundedPermitCanBeSpentAgain()
    {
        var gate = Gate(perHour: 1);

        Activity(gate, 4);
        Assert.True(gate.TryOpen(Channel));

        gate.RefundPermit();

        Activity(gate, 4);
        Assert.True(gate.TryOpen(Channel));
    }

    [Fact]
    public void WithoutARefund_TheCeilingStaysSpent()
    {
        var gate = Gate(perHour: 1);

        Activity(gate, 4);
        Assert.True(gate.TryOpen(Channel));

        Activity(gate, 4);
        Assert.False(gate.TryOpen(Channel));
    }

    /// <summary>
    /// Only the permit comes back. A channel whose turns keep failing must not retry on every
    /// message and hammer whatever is already broken.
    /// </summary>
    [Fact]
    public void RefundDoesNotReopenTheQuietPeriod()
    {
        var gate = Gate(cooldownMinutes: 10);

        Activity(gate, 4);
        Assert.True(gate.TryOpen(Channel));

        gate.RefundPermit();
        Activity(gate, 4);

        Assert.False(gate.TryOpen(Channel));
    }

    [Fact]
    public void ActivityIsCountedPerChannel()
    {
        const ulong other = 501;
        var gate = Gate();

        Activity(gate, 3);
        Activity(gate, 3, other);

        Assert.False(gate.TryOpen(Channel));
        Assert.False(gate.TryOpen(other));
    }
}
