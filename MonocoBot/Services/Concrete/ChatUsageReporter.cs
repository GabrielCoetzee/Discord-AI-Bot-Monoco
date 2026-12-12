using Microsoft.Extensions.AI;
using MonocoBot.Models;

namespace MonocoBot.Services;

/// <summary>
/// Records token consumption per reply so cost can be measured rather than estimated.
/// </summary>
/// <remarks>
/// Deliberately logs counts and no prices. Rates change and vary by region, so a hardcoded price
/// would quietly produce confident wrong figures; the counts are what stay true. Values are emitted
/// as structured properties so a log platform can aggregate them.
/// </remarks>
public class ChatUsageReporter : IUsageReporter
{
    private readonly ILogger<ChatUsageReporter> _logger;

    private bool _warnedAboutMissingUsage;

    public ChatUsageReporter(ILogger<ChatUsageReporter> logger)
    {
        _logger = logger;
    }

    public void Report(ChatResponse response, MessageContext context, ReplyTrigger trigger)
    {
        // Measurement must never cost a reply. By the time this runs the inference is paid for and
        // the answer is in hand, and the caller treats any throw here as a failed reply.
        try
        {
            Record(response, context, trigger);
        }
        catch (Exception)
        {
            // Swallowed deliberately: a failing logging pipeline has nowhere to report itself.
        }
    }

    private void Record(ChatResponse response, MessageContext context, ReplyTrigger trigger)
    {
        var usage = response.Usage;

        if (usage is null)
        {
            WarnOnceAboutMissingUsage();

            return;
        }

        // Cached input is a subset of InputTokenCount and reasoning a subset of OutputTokenCount,
        // not additions to them. A null means the provider did not report that detail, which is
        // not the same as zero — so neither is coerced.
        //
        // Trigger separates what answering people costs from what unprompted participation costs,
        // which are the two figures that move independently. An ambient turn is recorded even when
        // the model chose to stay silent: it was still paid for.
        _logger.LogInformation(
            "Reply usage: trigger={Trigger} input={InputTokens} cachedInput={CachedInputTokens} output={OutputTokens} "
          + "reasoning={ReasoningTokens} total={TotalTokens} requester={RequesterId} channel={ChannelId}",
            trigger,
            usage.InputTokenCount,
            usage.CachedInputTokenCount,
            usage.OutputTokenCount,
            usage.ReasoningTokenCount,
            usage.TotalTokenCount,
            context.RequesterId,
            context.ChannelId);
    }

    private void WarnOnceAboutMissingUsage()
    {
        if (_warnedAboutMissingUsage)
            return;

        _warnedAboutMissingUsage = true;

        _logger.LogWarning(
            "The chat provider reported no token usage, so cost cannot be measured from these logs.");
    }
}
