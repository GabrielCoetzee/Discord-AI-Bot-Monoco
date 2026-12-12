using Discord;
using Discord.WebSocket;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using MonocoBot.Configuration;
using MonocoBot.Models;
using MonocoBot.Models.Memory;
using MonocoBot.Services;
using MonocoBot.Tools;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddUserSecrets<Program>();

var botSection = builder.Configuration.GetSection("Bot");
var healthPort = botSection.GetValue<int?>("HealthPort") ?? 8080;
builder.WebHost.UseUrls($"http://*:{healthPort}");

builder.Services.Configure<BotOptions>(botSection);

builder.Services.AddSingleton(_ => new DiscordSocketClient(new DiscordSocketConfig
{
    GatewayIntents = GatewayIntents.Guilds
                   | GatewayIntents.GuildMessages
                   | GatewayIntents.GuildMembers
                   | GatewayIntents.MessageContent
                   | GatewayIntents.DirectMessages,

    AlwaysDownloadUsers = true
}));

builder.Services.AddSingleton<IChatClient>(sp =>
    ChatClientFactory.Create(sp.GetRequiredService<IOptions<BotOptions>>().Value));

builder.Services.AddSingleton<ISystemPromptProvider>(sp =>
    new SystemPromptProvider(sp.GetRequiredService<IOptions<BotOptions>>().Value.Name));

builder.Services.AddSingleton<IDiscordGateway, DiscordGateway>();
builder.Services.AddSingleton<IMessageContentProcessor, MessageContentProcessor>();
builder.Services.AddSingleton<IBotAddressDetector, BotAddressDetector>();

// Singleton because it is the bot's memory of when it last spoke in each channel; a shorter
// lifetime would reset every quiet period and remove the only bound on unprompted replies.
builder.Services.AddSingleton<IAmbientParticipationGate, AmbientParticipationGate>();
builder.Services.AddSingleton<IMessageContextAccessor, MessageContextAccessor>();
builder.Services.AddSingleton<IBotTimeZone, BotTimeZone>();
builder.Services.AddSingleton<IMentionRewriter, GuildMentionRewriter>();
builder.Services.AddSingleton<IMessageSender, DiscordMessageSender>();
builder.Services.AddSingleton<IChannelHistoryProvider, DiscordChannelHistoryProvider>();
builder.Services.AddSingleton<IAttachmentImageLoader, AttachmentImageLoader>();
builder.Services.AddSingleton<IConversationBuilder, ConversationBuilder>();
builder.Services.AddSingleton<IGuildDirectory, DiscordGuildDirectory>();
builder.Services.AddSingleton<IUserResolver, DiscordUserResolver>();
builder.Services.AddSingleton<IChannelResolver, DiscordChannelResolver>();
builder.Services.AddSingleton<IOutboundRateLimiter, SlidingWindowRateLimiter>();
builder.Services.AddSingleton<IOutboundMessenger, DiscordOutboundMessenger>();
builder.Services.AddSingleton<IAiToolRegistry, AiToolRegistry>();
builder.Services.AddSingleton<IChatOptionsFactory, ChatOptionsFactory>();
builder.Services.AddSingleton<IUsageReporter, ChatUsageReporter>();

// Blob-backed persistence is optional: with no connection string the bot still runs, and the
// memory and scheduling tools report that they are unconfigured rather than failing at startup.
builder.Services.AddSingleton<IMemoryStore>(sp =>
{
    var settings = sp.GetRequiredService<IOptions<BotOptions>>().Value;

    if (string.IsNullOrWhiteSpace(settings.StorageConnectionString))
        return new UnconfiguredMemoryStore();

    return new BlobMemoryStore(
        BlobDocument<MemoryDocument>(settings, "memories.json"),
        settings.MaxMemoriesPerSubject);
});

builder.Services.AddSingleton<IScheduledMessageStore>(sp =>
{
    var settings = sp.GetRequiredService<IOptions<BotOptions>>().Value;

    if (string.IsNullOrWhiteSpace(settings.StorageConnectionString))
        return new UnconfiguredScheduledMessageStore();

    return new BlobScheduledMessageStore(
        BlobDocument<ScheduledMessageDocument>(settings, "scheduled-messages.json"));
});

builder.Services.AddSingleton<WebSearchTools>();
builder.Services.AddSingleton<SteamTools>();
builder.Services.AddSingleton<DateTimeTools>();
builder.Services.AddSingleton<WeatherTools>();
builder.Services.AddSingleton<ConversationTools>();
builder.Services.AddSingleton<MemoryTools>();
builder.Services.AddSingleton<DirectoryTools>();
builder.Services.AddSingleton<MessengerTools>();

builder.Services.AddHostedService<DiscordBotService>();
builder.Services.AddHostedService<ScheduledMessageDispatcher>();

var app = builder.Build();

app.MapGet("/health", () => Results.Ok(new { status = "healthy", timestamp = DateTime.UtcNow }));

await app.RunAsync();

static BlobJsonDocumentStore<TDocument> BlobDocument<TDocument>(BotOptions settings, string blobName)
    where TDocument : class, new()
    => new(settings.StorageConnectionString, settings.StorageContainerName, blobName, maxAttempts: 5);
