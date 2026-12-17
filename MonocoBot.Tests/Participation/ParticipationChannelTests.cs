using Discord;
using MonocoBot.Participation;
using NSubstitute;

namespace MonocoBot.Tests.Participation;

/// <summary>
/// Only the ordinary-channel path is covered. A thread's parent is exposed solely on
/// <c>SocketThreadChannel</c>, which has no public constructor and cannot be substituted, so the
/// thread branch is reasoned from the Discord.Net 3.19 API and needs checking against a real
/// thread rather than here.
/// </summary>
public class ParticipationChannelTests
{
    [Fact]
    public void OrdinaryChannel_IsItsOwnParticipationChannel()
    {
        var channel = Substitute.For<IMessageChannel>();
        channel.Id.Returns(500UL);

        Assert.Equal(500UL, ParticipationChannel.IdOf(channel));
    }
}
