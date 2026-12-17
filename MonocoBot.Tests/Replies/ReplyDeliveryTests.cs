using Discord.WebSocket;
using MonocoBot.Replies;
using MonocoBot.Turns;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace MonocoBot.Tests.Replies;

/// <summary>
/// What a turn left, such as the forget command's question, comes after the reply and never before it.
/// </summary>
public class ReplyDeliveryTests
{
    private const ulong LastMessageOfTheReply = 77;

    private readonly List<string> _happened = [];
    private readonly IMessageSender _sender = Substitute.For<IMessageSender>();
    private readonly ISocketMessageChannel _channel = Substitute.For<ISocketMessageChannel>();
    private readonly MessageContext _context = new(1001, "Venom", ChannelId: 600, GuildId: null);

    public ReplyDeliveryTests()
    {
        _sender.SendResponseAsync(_channel, Arg.Any<string>(), Arg.Any<ulong?>())
            .Returns(_ =>
            {
                _happened.Add("reply");

                return Task.FromResult(LastMessageOfTheReply);
            });

        _context.FollowUps.Get(() => new Recorded(_happened));
    }

    private sealed class Recorded(List<string> happened) : IFollowUp
    {
        public Task<ulong> RunAsync(ulong lastShown)
        {
            happened.Add($"follow-up after {lastShown}");

            return Task.FromResult(lastShown);
        }
    }

    [Fact]
    public async Task WhatTheTurnLeftFollowsTheReply()
    {
        await new ReplyDelivery(_sender).DeliverAsync(_channel, "Done.", 42, _context);

        Assert.Equal(["reply", $"follow-up after {LastMessageOfTheReply}"], _happened);
        await _sender.Received(1).SendResponseAsync(_channel, "Done.", 42);
    }

    [Fact]
    public async Task NothingFollowsAReplyThatFailed()
    {
        _sender.SendResponseAsync(_channel, Arg.Any<string>(), Arg.Any<ulong?>())
            .ThrowsAsync(new HttpRequestException("Discord is unreachable"));

        await Assert.ThrowsAsync<HttpRequestException>(() => new ReplyDelivery(_sender).DeliverAsync(_channel, "Done.", 42, _context));

        Assert.Empty(_happened);
    }
}
