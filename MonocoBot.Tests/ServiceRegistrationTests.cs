using Discord.WebSocket;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MonocoBot.Ai;
using MonocoBot.Configuration;
using MonocoBot.Conversation;
using MonocoBot.Errands;
using MonocoBot.Guilds;
using MonocoBot.Lookups;
using MonocoBot.Memory;
using MonocoBot.Mentions;
using MonocoBot.Participation;
using MonocoBot.Replies;
using MonocoBot.Time;
using MonocoBot.Turns;
using NSubstitute;

namespace MonocoBot.Tests;

/// <summary>
/// Pins the wiring that each feature's <c>AddX</c> method registers, which nothing else exercises:
/// a dependency left out of a feature otherwise surfaces only when the bot fails to start.
/// </summary>
/// <remarks>
/// It repeats the feature list in <c>Program.cs</c> rather than building the host that file builds,
/// because that host loads the user secrets holding the live bot's token, and once started it logs in
/// as that bot. A feature dropped from <c>Program.cs</c> itself is not caught here.
/// </remarks>
public class ServiceRegistrationTests
{
    private const string DevelopmentStorage = "UseDevelopmentStorage=true";

    /// <summary>
    /// Every registration is resolved outright because <c>ValidateOnBuild</c> cannot see what a factory
    /// registration resolves, and under both storage settings because the store factories branch on it.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData(DevelopmentStorage)]
    public void EveryRegisteredServiceCanBeConstructed(string storageConnectionString)
    {
        var services = RegisterEverything(storageConnectionString);

        using var provider = Build(services);
        using var scope = provider.CreateScope();

        var failures = services
            .Select(descriptor => descriptor.ServiceType)
            .Where(type => !type.IsGenericTypeDefinition)
            .Distinct()
            .Select(type => (Type: type, Error: Record.Exception(() => scope.ServiceProvider.GetServices(type).ToList())))
            .Where(result => result.Error is not null)
            .Select(result => $"{result.Type.Name}: {result.Error!.Message}")
            .ToList();

        Assert.Empty(failures);
    }

    [Theory]
    [InlineData("", typeof(UnconfiguredMemoryStore), typeof(UnconfiguredScheduledMessageStore))]
    [InlineData(DevelopmentStorage, typeof(BlobMemoryStore), typeof(BlobScheduledMessageStore))]
    public void TheConnectionStringDecidesWhichStoresAreBuilt(
        string storageConnectionString,
        Type memoryStore,
        Type scheduledMessageStore)
    {
        using var provider = Build(RegisterEverything(storageConnectionString));

        Assert.IsType(memoryStore, provider.GetRequiredService<IMemoryStore>());
        Assert.IsType(scheduledMessageStore, provider.GetRequiredService<IScheduledMessageStore>());
    }

    /// <remarks>
    /// The messenger holds an errand where the forget command holds its question, and the requester's next
    /// message answers both: a second instance would hold what no answer ever reaches.
    /// </remarks>
    [Fact]
    public async Task WhatWaitsOnTheRequesterIsHeldInOnePlace()
    {
        using var provider = Build(RegisterEverything(""));
        var context = new MessageContext(1001, "Venom", ChannelId: 600, GuildId: null);

        provider.GetRequiredService<IPendingConfirmations>().Hold(context, "send", 100, () => Task.FromResult("Delivered."));

        var reply = await provider.GetRequiredService<IAddressedCommands>().TryHandleAsync(context, 101, "send");

        Assert.Same(provider.GetRequiredService<IPendingConfirmations>(), provider.GetRequiredService<IPendingConfirmations>());
        Assert.Equal("Delivered.", reply.Text);
    }

    private static ServiceCollection RegisterEverything(string storageConnectionString)
    {
        var services = new ServiceCollection();

        services.AddLogging();
        services.Configure<BotOptions>(options =>
        {
            options.AiProvider = "openai";
            options.AiModel = "test-model";
            options.AiApiKey = "test-key";
            options.StorageConnectionString = storageConnectionString;
        });
        services.AddSingleton(_ => new DiscordSocketClient());

        services
            .AddReplies()
            .AddTurns()
            .AddConversation()
            .AddParticipation()
            .AddAi()
            .AddMentions()
            .AddErrands()
            .AddMemory()
            .AddGuilds()
            .AddTime()
            .AddLookups();

        services.AddHostedService<DiscordBotService>();
        services.AddHostedService<ScheduledMessageDispatcher>();

        // The real provider reads the prompt file on construction, which SystemPromptProviderTests
        // rewrites in place while running in parallel. Only its registration is checked here.
        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(ISystemPromptProvider));

        services.Replace(ServiceDescriptor.Singleton(Substitute.For<ISystemPromptProvider>()));

        return services;
    }

    private static ServiceProvider Build(ServiceCollection services)
        => services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true
        });
}
