using Discord.WebSocket;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using MonocoBot.Ai;
using MonocoBot.Configuration;
using MonocoBot.Conversation;
using MonocoBot.Errands;
using MonocoBot.Guilds;
using MonocoBot.Lookups;
using MonocoBot.Memory;
using MonocoBot.Time;
using MonocoBot.Turns;
using NSubstitute;

using MonocoBot.Tests.Support;

namespace MonocoBot.Tests.Ai;

/// <summary>
/// Most tools withheld on an unprompted turn act in a person's name: the outbound guardrails
/// attribute a send to whoever happened to speak last and spend their hourly budget, Forget
/// destroys memories, and Remember keeps something nobody agreed to have kept. On a turn nobody
/// asked for, that person asked for nothing.
/// </summary>
/// <remarks>
/// FindChannel is withheld for a different reason and belongs in the list all the same: it acts
/// in nobody's name, but it lists channels filtered by the permissions of whoever merely spoke
/// last, which on a turn nobody asked for invites naming a channel others present cannot see.
/// It is also refused inside the tool itself, so neither enforcement stands alone.
/// </remarks>
public class AmbientToolRestrictionTests
{
    private static readonly string[] RequireBeingAsked =
        ["SendDirectMessage", "SendChannelMessage", "ScheduleMessage", "Remember", "Forget", "FindChannel"];

    private static AiToolRegistry Registry()
        => new(
            new WebSearchTools(Substitute.For<IMessageContextAccessor>()),
            new SteamTools(),
            new DateTimeTools(),
            new WeatherTools(),
            new ConversationTools(
                new DiscordSocketClient(),
                Substitute.For<IChannelHistoryProvider>(),
                Substitute.For<IMessageContextAccessor>(),
                new FixedTimeZone(),
                Options.Create(new BotOptions())),
            new MemoryTools(
                Substitute.For<IMemoryStore>(),
                Substitute.For<IMessageContextAccessor>(),
                Substitute.For<IUserResolver>(),
                new FixedTimeZone()),
            new DirectoryTools(
                Substitute.For<IUserResolver>(),
                Substitute.For<IChannelResolver>(),
                Substitute.For<IMessageContextAccessor>()),
            new MessengerTools(
                Substitute.For<IOutboundMessenger>(),
                Substitute.For<IMessageContextAccessor>(),
                new FixedTimeZone()));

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

    [Fact]
    public void AmbientSetIsTheFullSetMinusExactlyTheWithheldTools()
    {
        var registry = Registry();

        Assert.Equal(registry.GetTools().Count - RequireBeingAsked.Length, registry.GetAmbientTools().Count);
    }

    private static ChatOptionsFactory OptionsFactory()
        => new(Registry(), Options.Create(new BotOptions()));

    /// <summary>
    /// Asserted on the options the model is actually handed, not only on the registry.
    /// </summary>
    /// <remarks>
    /// Testing the registry alone left the restriction unenforced: CreateAmbient could be pointed
    /// at GetTools and the whole suite stayed green, so an unprompted turn would silently regain
    /// every tool that acts in someone's name.
    /// </remarks>
    [Fact]
    public void AmbientChatOptions_CarryTheRestrictedToolSet()
    {
        var names = Names([.. OptionsFactory().CreateAmbient().Tools!]);

        foreach (var withheld in RequireBeingAsked)
            Assert.DoesNotContain(withheld, names);

        Assert.Contains("SearchWeb", names);
    }

    [Fact]
    public void AddressedChatOptions_CarryEveryTool()
    {
        var names = Names([.. OptionsFactory().Create().Tools!]);

        foreach (var withheld in RequireBeingAsked)
            Assert.Contains(withheld, names);
    }
}
