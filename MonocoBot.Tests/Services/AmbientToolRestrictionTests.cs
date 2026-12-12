using Discord.WebSocket;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using MonocoBot.Configuration;
using MonocoBot.Services;
using MonocoBot.Tools;
using NSubstitute;

namespace MonocoBot.Tests.Services;

/// <summary>
/// Every tool withheld on an unprompted turn acts in a person's name: the outbound guardrails
/// attribute a send to whoever happened to speak last and spend their hourly budget, and Forget
/// destroys memories. On a turn nobody asked for, that person asked for nothing.
/// </summary>
public class AmbientToolRestrictionTests
{
    private static readonly string[] RequireBeingAsked =
        ["SendDirectMessage", "SendChannelMessage", "ScheduleMessage", "Forget"];

    private static AiToolRegistry Registry()
        => new(
            new WebSearchTools(),
            new SteamTools(),
            new DateTimeTools(),
            new WeatherTools(),
            new ConversationTools(
                new DiscordSocketClient(),
                Substitute.For<IChannelHistoryProvider>(),
                Substitute.For<IMessageContextAccessor>(),
                Options.Create(new BotOptions())),
            new MemoryTools(
                Substitute.For<IMemoryStore>(),
                Substitute.For<IMessageContextAccessor>(),
                Substitute.For<IUserResolver>()),
            new DirectoryTools(
                Substitute.For<IUserResolver>(),
                Substitute.For<IMessageContextAccessor>()),
            new MessengerTools(
                Substitute.For<IOutboundMessenger>(),
                Substitute.For<IMessageContextAccessor>()));

    private static string[] Names(IReadOnlyList<AITool> tools)
        => [.. tools.Cast<AIFunction>().Select(t => t.Name)];

    [Fact]
    public void AddressedTurn_KeepsEveryTool()
    {
        var names = Names(Registry().GetTools());

        foreach (var withheld in RequireBeingAsked)
            Assert.Contains(withheld, names);
    }

    [Fact]
    public void AmbientTurn_WithholdsEveryToolThatActsInSomeonesName()
    {
        var names = Names(Registry().GetAmbientTools());

        foreach (var withheld in RequireBeingAsked)
            Assert.DoesNotContain(withheld, names);
    }

    [Fact]
    public void AmbientTurn_KeepsTheToolsThatOnlyLookThingsUp()
    {
        var names = Names(Registry().GetAmbientTools());

        Assert.Contains("SearchWeb", names);
        Assert.Contains("GetCurrentWeather", names);
        Assert.Contains("LookupSteamPrice", names);
        Assert.Contains("ReadChannelHistory", names);
        Assert.Contains("FindUser", names);
    }

    /// <summary>
    /// Passive learning is the point of a resident, so Remember survives the restriction even
    /// though it writes.
    /// </summary>
    [Fact]
    public void AmbientTurn_StillRemembers()
    {
        Assert.Contains("Remember", Names(Registry().GetAmbientTools()));
    }

    [Fact]
    public void AmbientSetIsTheFullSetMinusExactlyTheWithheldTools()
    {
        var registry = Registry();

        Assert.Equal(registry.GetTools().Count - RequireBeingAsked.Length, registry.GetAmbientTools().Count);
    }
}
