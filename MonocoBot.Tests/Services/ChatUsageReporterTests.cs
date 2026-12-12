using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using MonocoBot.Models;
using MonocoBot.Services;
using MonocoBot.Tests.Support;

namespace MonocoBot.Tests.Services;

public class ChatUsageReporterTests
{
    private static readonly MessageContext Context = new(1001, "Venom", ChannelId: 500, GuildId: 7777);

    private readonly RecordingLogger<ChatUsageReporter> _logger = new();
    private readonly ChatUsageReporter _reporter;

    public ChatUsageReporterTests()
    {
        _reporter = new ChatUsageReporter(_logger);
    }

    private sealed class ThrowingLogger<T> : ILogger<T>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => throw new InvalidOperationException("the log sink is broken");
    }

    private static ChatResponse Response(UsageDetails? usage)
        => new(new ChatMessage(ChatRole.Assistant, "ok")) { Usage = usage };

    private static object? PropertyOf(RecordedLogEntry entry, string name)
        => entry.Properties.First(p => p.Key == name).Value;

    /// <summary>
    /// The trigger is the whole point of the field: it separates what answering people costs
    /// from what unprompted participation costs, and those move independently.
    /// </summary>
    [Fact]
    public void Report_RecordsAnUnpromptedTurnAsAmbient()
    {
        _reporter.Report(Response(new UsageDetails { InputTokenCount = 10 }), Context, ReplyTrigger.Ambient);

        Assert.Equal(ReplyTrigger.Ambient, PropertyOf(_logger.Entries.Single(), "Trigger"));
    }

    [Fact]
    public void Report_RecordsAnAnsweredTurnAsAddressed()
    {
        _reporter.Report(Response(new UsageDetails { InputTokenCount = 10 }), Context, ReplyTrigger.Addressed);

        Assert.Equal(ReplyTrigger.Addressed, PropertyOf(_logger.Entries.Single(), "Trigger"));
    }

    [Fact]
    public void Report_LogsEveryTokenCount()
    {
        _reporter.Report(Response(new UsageDetails
        {
            InputTokenCount = 5000,
            CachedInputTokenCount = 3550,
            OutputTokenCount = 450,
            ReasoningTokenCount = 300,
            TotalTokenCount = 5450
        }), Context, ReplyTrigger.Addressed);

        var entry = Assert.Single(_logger.Entries);

        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Equal(5000L, entry.Property("InputTokens"));
        Assert.Equal(3550L, entry.Property("CachedInputTokens"));
        Assert.Equal(450L, entry.Property("OutputTokens"));
        Assert.Equal(300L, entry.Property("ReasoningTokens"));
        Assert.Equal(5450L, entry.Property("TotalTokens"));
    }

    [Fact]
    public void Report_AttributesUsageToTheRequesterAndChannel()
    {
        _reporter.Report(Response(new UsageDetails { InputTokenCount = 10 }), Context, ReplyTrigger.Addressed);

        var entry = Assert.Single(_logger.Entries);

        Assert.Equal(1001UL, entry.Property("RequesterId"));
        Assert.Equal(500UL, entry.Property("ChannelId"));
    }

    [Fact]
    public void Report_UnreportedDetailStaysNullRatherThanBecomingZero()
    {
        // A provider that omits cached or reasoning detail is not the same as one reporting zero.
        // Coercing to 0 would make "caching is off" indistinguishable from "caching never ran".
        _reporter.Report(Response(new UsageDetails { InputTokenCount = 5000, OutputTokenCount = 450 }), Context, ReplyTrigger.Addressed);

        var entry = Assert.Single(_logger.Entries);

        // HasProperty on both: Property() returns null for an absent key too, so without this a
        // renamed or deleted placeholder would satisfy the null assertion just as happily.
        Assert.True(entry.HasProperty("CachedInputTokens"));
        Assert.True(entry.HasProperty("ReasoningTokens"));
        Assert.Null(entry.Property("CachedInputTokens"));
        Assert.Null(entry.Property("ReasoningTokens"));
    }

    [Fact]
    public void Report_NoUsageAtAll_WarnsOnce()
    {
        _reporter.Report(Response(usage: null), Context, ReplyTrigger.Addressed);
        _reporter.Report(Response(usage: null), Context, ReplyTrigger.Addressed);
        _reporter.Report(Response(usage: null), Context, ReplyTrigger.Addressed);

        var entry = Assert.Single(_logger.Entries);

        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Contains("no token usage", entry.Message);
    }

    [Fact]
    public void Report_LoggingFailureIsSwallowedSoTheReplyStillGoesOut()
    {
        // Report runs after the inference is paid for and before the reply is sent, inside the
        // caller's try/catch. A throw here would cost the user an answer they already paid for.
        var reporter = new ChatUsageReporter(new ThrowingLogger<ChatUsageReporter>());

        reporter.Report(Response(new UsageDetails { InputTokenCount = 10 }), Context, ReplyTrigger.Addressed);
    }

    [Fact]
    public void Report_MissingUsageWithABrokenSink_DoesNotThrowEither()
    {
        var reporter = new ChatUsageReporter(new ThrowingLogger<ChatUsageReporter>());

        reporter.Report(Response(usage: null), Context, ReplyTrigger.Addressed);
    }

    [Fact]
    public void Report_NoUsage_DoesNotEmitAnInformationEntry()
    {
        _reporter.Report(Response(usage: null), Context, ReplyTrigger.Addressed);

        Assert.DoesNotContain(_logger.Entries, e => e.Level == LogLevel.Information);
    }
}
