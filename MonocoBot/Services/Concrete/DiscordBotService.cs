using Discord;
using Discord.WebSocket;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MonocoBot.Configuration;
using MonocoBot.Models;
using MonocoBot.Models.Memory;

namespace MonocoBot.Services;

public class DiscordBotService : IHostedService
{
    private static readonly Dictionary<LogSeverity, LogLevel> SeverityToLogLevel = new()
    {
        [LogSeverity.Critical] = LogLevel.Critical,
        [LogSeverity.Error] = LogLevel.Error,
        [LogSeverity.Warning] = LogLevel.Warning,
        [LogSeverity.Info] = LogLevel.Information,
        [LogSeverity.Verbose] = LogLevel.Debug,
        [LogSeverity.Debug] = LogLevel.Trace
    };

    private readonly DiscordSocketClient _discord;
    private readonly IChatClient _chatClient;
    private readonly BotOptions _options;
    private readonly ILogger<DiscordBotService> _logger;
    private readonly IConversationBuilder _conversationBuilder;
    private readonly IChatOptionsFactory _chatOptionsFactory;
    private readonly IMessageContentProcessor _contentProcessor;
    private readonly IMessageContextAccessor _contextAccessor;
    private readonly IMessageSender _messageSender;
    private readonly IMemoryStore _memoryStore;
    private readonly IUsageReporter _usageReporter;

    public DiscordBotService(
        DiscordSocketClient discord,
        IChatClient chatClient,
        IOptions<BotOptions> options,
        ILogger<DiscordBotService> logger,
        IConversationBuilder conversationBuilder,
        IChatOptionsFactory chatOptionsFactory,
        IMessageContentProcessor contentProcessor,
        IMessageContextAccessor contextAccessor,
        IMessageSender messageSender,
        IMemoryStore memoryStore,
        IUsageReporter usageReporter)
    {
        _discord = discord;
        _chatClient = chatClient;
        _options = options.Value;
        _logger = logger;
        _conversationBuilder = conversationBuilder;
        _chatOptionsFactory = chatOptionsFactory;
        _contentProcessor = contentProcessor;
        _contextAccessor = contextAccessor;
        _messageSender = messageSender;
        _memoryStore = memoryStore;
        _usageReporter = usageReporter;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _discord.Log += OnLogAsync;
        _discord.MessageReceived += OnMessageReceivedAsync;
        _discord.Ready += OnReadyAsync;

        await _discord.LoginAsync(TokenType.Bot, _options.DiscordToken);
        await _discord.StartAsync();
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _discord.MessageReceived -= OnMessageReceivedAsync;
        _discord.Ready -= OnReadyAsync;
        _discord.Log -= OnLogAsync;

        await _discord.StopAsync();
    }

    private Task OnReadyAsync()
    {
        _logger.LogInformation("{Name} is online — connected to {Count} server(s).", _options.Name, _discord.Guilds.Count);

        return Task.CompletedTask;
    }

    private Task OnLogAsync(LogMessage log)
    {
        var level = SeverityToLogLevel.GetValueOrDefault(log.Severity, LogLevel.Trace);

        _logger.Log(level, log.Exception, "[Discord] {Message}", log.Message);

        return Task.CompletedTask;
    }

    private async Task OnMessageReceivedAsync(SocketMessage message)
    {
        if (message is not SocketUserMessage userMessage || message.Author.IsBot)
            return;

        var isMentioned = userMessage.MentionedUsers.Any(u => u.Id == _discord.CurrentUser.Id);
        var isDm = message.Channel is IDMChannel;

        if (!isMentioned && !isDm)
            return;

        var content = _contentProcessor.StripBotMention(userMessage.Content, _discord.CurrentUser.Id);
        var context = BuildContext(message);

        if (string.IsNullOrWhiteSpace(content) && userMessage.Attachments.Count == 0)
        {
            await message.Channel.SendMessageAsync(
                $"Owowow! You have my attention. Speak, and {_options.Name} shall answer.");

            return;
        }

        if (IsForgetCommand(content))
        {
            await ForgetEverythingAsync(message, context);

            return;
        }

        await RespondAsync(message, userMessage, context);
    }

    private async Task RespondAsync(SocketMessage message, SocketUserMessage userMessage, MessageContext context)
    {
        try
        {
            using var typing = message.Channel.EnterTypingState();

            _contextAccessor.Current = context;

            var conversation = await _conversationBuilder.BuildAsync(context, message.Channel, userMessage);
            var response = await _chatClient.GetResponseAsync(conversation, _chatOptionsFactory.Create());

            _usageReporter.Report(response, context);

            var responseText = string.IsNullOrWhiteSpace(response.Text)
                ? "Words fail me. A rare and troubling defeat."
                : response.Text;

            await _messageSender.SendResponseAsync(message.Channel, responseText, message.Id);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error processing message from {User}", message.Author.Username);

            await message.Channel.SendMessageAsync(
                "❌ Something struck me down mid-thought. The details are in my logs, where they belong.",
                messageReference: new MessageReference(message.Id));
        }
        finally
        {
            _contextAccessor.Current = null;
        }
    }

    private async Task ForgetEverythingAsync(SocketMessage message, MessageContext context)
    {
        try
        {
            var removed = await _memoryStore.ClearAsync(MemoryScope.User, context.RequesterId);

            await message.Channel.SendMessageAsync(
                $"\U0001f9f9 Struck {removed} memory(ies) of you from my mind. The channel's own record remains, as it always will.",
                messageReference: new MessageReference(message.Id));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to clear memories for {User}", context.RequesterId);

            await message.Channel.SendMessageAsync(
                "❌ I could not clear my memory. The details are in my logs.",
                messageReference: new MessageReference(message.Id));
        }
    }

    private MessageContext BuildContext(SocketMessage message)
        => new(
            message.Author.Id,
            _contentProcessor.GetAuthorDisplayName(message.Author),
            message.Channel.Id,
            (message.Channel as SocketGuildChannel)?.Guild.Id);

    private static bool IsForgetCommand(string content)
        => content.Equals("clear", StringComparison.OrdinalIgnoreCase)
        || content.Equals("reset", StringComparison.OrdinalIgnoreCase)
        || content.Equals("forget me", StringComparison.OrdinalIgnoreCase);
}
