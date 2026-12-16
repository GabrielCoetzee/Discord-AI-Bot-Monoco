using Discord;
using Discord.WebSocket;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MonocoBot.Ai;
using MonocoBot.Configuration;
using MonocoBot.Conversation;
using MonocoBot.Participation;
using MonocoBot.Turns;

namespace MonocoBot.Replies;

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
    private readonly IReplyDelivery _replyDelivery;
    private readonly IAddressedCommands _commands;
    private readonly IUsageReporter _usageReporter;
    private readonly IBotAddressDetector _addressDetector;
    private readonly IAmbientParticipationGate _participationGate;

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
        IReplyDelivery replyDelivery,
        IAddressedCommands commands,
        IUsageReporter usageReporter,
        IBotAddressDetector addressDetector,
        IAmbientParticipationGate participationGate)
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
        _replyDelivery = replyDelivery;
        _commands = commands;
        _usageReporter = usageReporter;
        _addressDetector = addressDetector;
        _participationGate = participationGate;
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

        // A thread's own id would escape a denied parent channel and earn its own quiet period.
        var participationChannelId = ParticipationChannel.IdOf(message.Channel);

        if (_addressDetector.IsAddressed(userMessage, _discord.CurrentUser.Id))
        {
            await HandleAddressedAsync(message, userMessage);

            // Hoisted out of the three paths below, all of which say something — including the
            // error notice posted when a reply fails. Leaving it to those paths meant a failed
            // reply did not restart the quiet period, so the bot could apologise and then
            // interject unprompted on the very next message.
            _participationGate.NoteSpoke(participationChannelId);

            return;
        }

        await ConsiderChimingInAsync(message, userMessage, participationChannelId);
    }

    private async Task HandleAddressedAsync(SocketMessage message, SocketUserMessage userMessage)
    {
        var content = _contentProcessor.StripBotMention(userMessage.Content, _discord.CurrentUser.Id);
        var context = BuildContext(message);

        // Before the greeting, so that even a bare mention answers whatever waits on the requester.
        if (await TryAnswerCommandAsync(message, context, content))
            return;

        if (string.IsNullOrWhiteSpace(content) && userMessage.Attachments.Count == 0)
        {
            await message.Channel.SendMessageAsync(
                $"Owowow! You have my attention. Speak, and {_options.Name} shall answer.");

            return;
        }

        await RespondAsync(message, userMessage, context);
    }

    /// <remarks>
    /// Guarded like the reply itself: what a release did has already happened by the time its report is sent, so a
    /// failure here must still reach the logs and the requester rather than escape into Discord.Net's dispatcher.
    /// </remarks>
    private async Task<bool> TryAnswerCommandAsync(SocketMessage message, MessageContext context, string content)
    {
        try
        {
            var repliesTo = message.Reference?.MessageId is { IsSpecified: true } replied ? replied.Value : (ulong?)null;
            var command = await _commands.TryHandleAsync(context, message.Id, content, repliesTo);

            if (command.Text is { } text)
                await _replyDelivery.DeliverAsync(message.Channel, text, message.Id, context);

            return command.IsAnswered;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error answering what waited on {User}", message.Author.Username);

            await message.Channel.SendMessageAsync(
                "❌ Something struck me down mid-thought. The details are in my logs, where they belong.",
                messageReference: new MessageReference(message.Id));

            return true;
        }
    }

    private async Task RespondAsync(SocketMessage message, SocketUserMessage userMessage, MessageContext context)
    {
        try
        {
            using var typing = message.Channel.EnterTypingState();

            _contextAccessor.Current = context;

            var conversation = await _conversationBuilder.BuildAddressedAsync(context, message.Channel, userMessage);
            var response = await _chatClient.GetResponseAsync(conversation, _chatOptionsFactory.Create());

            _usageReporter.Report(response, context, ReplyTrigger.Addressed);

            var responseText = string.IsNullOrWhiteSpace(response.Text)
                ? "Words fail me. A rare and troubling defeat."
                : response.Text;

            await _replyDelivery.DeliverAsync(message.Channel, responseText, message.Id, context);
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

    /// <summary>
    /// Handles a message nobody aimed at the bot: counts it, and only occasionally pays for an
    /// opinion about it.
    /// </summary>
    /// <remarks>
    /// Nothing is said back to the channel when this fails. Nobody asked for an answer here, so an
    /// error notice would be the bot interrupting a conversation to complain — the log is the right
    /// place for it. No typing indicator either: staying silent is the common outcome, and showing
    /// the bot typing before it says nothing is a tell.
    /// </remarks>
    private async Task ConsiderChimingInAsync(
        SocketMessage message,
        SocketUserMessage userMessage,
        ulong participationChannelId)
    {
        if (message.Channel is IDMChannel)
            return;

        _participationGate.NoteActivity(participationChannelId);

        if (!_participationGate.TryOpen(participationChannelId))
            return;

        var inferenceCompleted = false;

        try
        {
            // Inside the try: the permit is already spent, so anything that throws from here on
            // has to reach the refund rather than escape into Discord.Net's dispatcher.
            var context = BuildContext(message, isUnprompted: true);

            _contextAccessor.Current = context;

            var conversation = await _conversationBuilder.BuildAmbientAsync(context, message.Channel, userMessage);
            var response = await _chatClient.GetResponseAsync(conversation, _chatOptionsFactory.CreateAmbient());

            inferenceCompleted = true;

            _usageReporter.Report(response, context, ReplyTrigger.Ambient);

            if (SilenceDetector.IsSilence(response.Text))
                return;

            await _messageSender.SendResponseAsync(message.Channel, response.Text);

            _participationGate.NoteSpoke(participationChannelId);
        }
        catch (Exception ex)
        {
            // Only when nothing was inferred. A turn the model declined was paid for and keeps
            // its permit; one that threw before answering produced nothing, and a provider
            // outage would otherwise drain the whole hour and leave the bot mute afterwards.
            if (!inferenceCompleted)
                _participationGate.RefundPermit();

            _logger.LogError(ex, "Failed while considering an unprompted reply in channel {ChannelId}", participationChannelId);
        }
        finally
        {
            _contextAccessor.Current = null;
        }
    }

    private MessageContext BuildContext(SocketMessage message, bool isUnprompted = false)
        => new(
            message.Author.Id,
            _contentProcessor.GetAuthorDisplayName(message.Author),
            message.Channel.Id,
            (message.Channel as SocketGuildChannel)?.Guild.Id,
            isUnprompted);
}
