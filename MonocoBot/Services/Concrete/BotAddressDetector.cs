using System.Text.RegularExpressions;
using Discord;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MonocoBot.Configuration;

namespace MonocoBot.Services;

/// <summary>
/// Decides whether a message was aimed at the bot: an @mention, a direct message, or its name
/// spoken plainly.
/// </summary>
public class BotAddressDetector : IBotAddressDetector
{
    private static readonly char[] Whitespace = [' ', '\t', '\r', '\n'];

    // A dot with word characters on both sides: a hostname, a filename, a namespace.
    private static readonly Regex DottedIdentifier = new(@"[\p{L}\p{N}]\.[\p{L}\p{N}]", RegexOptions.Compiled);

    private readonly Regex? _name;

    public BotAddressDetector(IOptions<BotOptions> options, ILogger<BotAddressDetector> logger)
    {
        var name = options.Value.Name;

        // Regex.Escape("") is "", which would leave a pattern of nothing but lookarounds and
        // match the empty string between almost any two characters — every message with
        // punctuation would read as addressed, with the full tool set and no gate in front of it.
        // Being unreachable by name is the safe failure; being reachable by everything is not.
        if (string.IsNullOrWhiteSpace(name))
        {
            logger.LogWarning(
                "Bot:Name is not configured, so messages that merely say the bot's name will not reach it. "
              + "Mentions and direct messages still work.");

            return;
        }

        // Not \b: a configured name could begin or end with a non-word character, and \b would
        // then anchor against the wrong side. Explicit lookarounds hold whatever the name is.
        _name = new Regex(
            $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(name)}(?![\p{{L}}\p{{N}}])",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
    }

    public bool IsAddressed(IMessage message, ulong selfUserId)
        => message.Channel is IDMChannel
        || message.MentionedUserIds.Contains(selfUserId)
        || NameIsSpoken(message.Content);

    private bool NameIsSpoken(string? content)
    {
        if (_name is null || string.IsNullOrWhiteSpace(content))
            return false;

        return _name.IsMatch(StripNonConversationalTokens(content));
    }

    /// <summary>
    /// Drops the parts of a message that are not someone talking.
    /// </summary>
    /// <remarks>
    /// Matching the raw text made a CI link, a log path, an environment variable or a custom
    /// emoji named after the bot read as being addressed — each one a full-tool reply that skips
    /// the gate entirely. Removing those tokens first is what lets the name test itself stay a
    /// plain word match, so "Hey Monoco." and "well...Monoco would know" still reach it.
    /// </remarks>
    private static string StripNonConversationalTokens(string content)
        => string.Join(' ', content.Split(Whitespace, StringSplitOptions.RemoveEmptyEntries).Where(IsConversational));

    private static bool IsConversational(string token)
    {
        // Markup rather than speech: custom emoji, mentions, channel links.
        if (token.StartsWith('<') && token.EndsWith('>'))
            return false;

        // A :shortcode: emoji. Only the wrapped form is dropped: "Monoco: what's the weather"
        // puts a colon after the name and is someone addressing him.
        if (token.Length > 2 && token.StartsWith(':') && token.EndsWith(':'))
            return false;

        // Paths, URLs, identifiers and code spans.
        if (token.AsSpan().IndexOfAny('/', '\\', '_') >= 0 || token.Contains('`'))
            return false;

        // An address, not a greeting. A leading @ is left alone: someone typing "@monoco" when
        // autocomplete failed to fire is addressing the bot.
        if (token.IndexOf('@') > 0)
            return false;

        return !DottedIdentifier.IsMatch(token);
    }
}
