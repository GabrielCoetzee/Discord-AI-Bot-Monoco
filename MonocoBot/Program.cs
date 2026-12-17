using Discord;
using Discord.WebSocket;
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

builder.Services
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

builder.Services.AddHostedService<DiscordBotService>();
builder.Services.AddHostedService<ScheduledMessageDispatcher>();

var app = builder.Build();

app.MapGet("/health", () => Results.Ok(new { status = "healthy", timestamp = DateTime.UtcNow }));

await app.RunAsync();
