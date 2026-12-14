using System.Text.RegularExpressions;
using Discord;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MonocoBot.Configuration;

namespace MonocoBot.Participation;

/// <summary>
/// Decides whether a message was aimed at the bot: an @mention, a direct message, a reply to
/// something it said, or its name spoken plainly.
/// </summary>
public class BotAddressDetector : IBotAddressDetector
{
    private static readonly char[] Whitespace = [' ', '\t', '\r', '\n'];

    // Emphasis and sentence punctuation wrapped around a word, trimmed before the word is judged.
    // Without this, "_Monoco_" read as an identifier and "<:monoco:12345>!" slipped past the rule
    // written to catch it, because one trailing character broke the ends-with test.
    private static readonly char[] Decoration =
        ['_', '*', '~', '"', '\'', '(', ')', '[', ']', '{', '}', '!', '?', ',', ';', '.'];

    private static readonly Regex FencedBlock = new("```.*?```", RegexOptions.Singleline | RegexOptions.Compiled);

    // A dot with word characters on both sides: a hostname, a filename, a namespace.
    private static readonly Regex DottedIdentifier = new(@"[\p{L}\p{N}]\.[\p{L}\p{N}]", RegexOptions.Compiled);

    // An underscore *between* word characters: MONOCO_API_KEY, monoco_token. Rejecting any
    // underscore instead threw away "_Monoco_: what now" — trimming only strips the extreme
    // ends, so one trailing character outside the decoration set left the emphasis marker in
    // place and the whole address was dropped.
    private static readonly Regex InteriorUnderscore = new(@"[\p{L}\p{N}]_+[\p{L}\p{N}]", RegexOptions.Compiled);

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
        var pattern = new Regex(
            $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(name)}(?![\p{{L}}\p{{N}}])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        // A name the stripper itself removes — anything with an underscore, a backtick, an
        // embedded dot — can never be matched, and would fail as silently as a blank one.
        if (!pattern.IsMatch(Conversational(name)))
        {
            logger.LogWarning(
                "Bot:Name {Name} reads as an identifier rather than a word, so messages that merely say it "
              + "will not reach the bot. Mentions and direct messages still work.", name);

            return;
        }

        _name = pattern;
    }

    public bool IsAddressed(IUserMessage message, ulong selfUserId)
        => message.Channel is IDMChannel
        || message.MentionedUserIds.Contains(selfUserId)
        || IsReplyToSelf(message, selfUserId)
        || NameIsSpoken(message.Content);

    /// <summary>
    /// A reply to something the bot said is someone talking to it, ping or no ping.
    /// </summary>
    /// <remarks>
    /// Discord only adds the replied-to author to <c>MentionedUserIds</c> when the sender left
    /// the ping toggle alone, but that toggle chooses whether to send a notification, not who is
    /// being spoken to. Without this, turning it off dropped a direct reply into the ambient
    /// gate, where the message threshold usually swallowed it.
    /// </remarks>
    private static bool IsReplyToSelf(IUserMessage message, ulong selfUserId)
        => message.ReferencedMessage?.Author.Id == selfUserId;

    private bool NameIsSpoken(string? content)
    {
        if (_name is null || string.IsNullOrWhiteSpace(content))
            return false;

        return _name.IsMatch(Conversational(content));
    }

    /// <summary>
    /// Reduces a message to the parts of it that are someone talking.
    /// </summary>
    /// <remarks>
    /// Matching raw text made a CI link, a log path, an environment variable and a custom emoji
    /// each read as being addressed — a full-tool reply that skips the participation gate. Doing
    /// this first is what lets the name test stay a plain word match, so "Hey Monoco.",
    /// "_Monoco_", "Monoco: what's the weather" and "Monoco/Esquie" all still reach it.
    /// </remarks>
    private static string Conversational(string content)
    {
        var prose = FencedBlock.Replace(content, " ");

        var words = prose
            .Split(Whitespace, StringSplitOptions.RemoveEmptyEntries)
            .Select(token => token.Trim(Decoration))
            .Where(token => token.Length > 0 && IsSpeech(token));

        return string.Join(' ', words);
    }

    private static bool IsSpeech(string token)
    {
        // Markup rather than speech: custom emoji, mentions, channel links.
        if (token.StartsWith('<') && token.EndsWith('>'))
            return false;

        // A :shortcode: emoji. Only the wrapped form is dropped, because "Monoco: what's the
        // weather" puts a colon after the name and is someone addressing him.
        if (token.Length > 2 && token.StartsWith(':') && token.EndsWith(':'))
            return false;

        if (token.Contains('`') || token.StartsWith('/') || token.StartsWith('\\'))
            return false;

        // An internal colon is a scheme, a port or a tag ("monoco:latest"). A trailing one is
        // address, not markup.
        var colon = token.IndexOf(':');

        if (colon > 0 && colon < token.Length - 1)
            return false;

        if (InteriorUnderscore.IsMatch(token))
            return false;

        // An email address, not a greeting. A leading @ is left alone: someone typing "@monoco"
        // when autocomplete failed to fire is addressing the bot.
        if (token.IndexOf('@') > 0)
            return false;

        if (DottedIdentifier.IsMatch(token))
            return false;

        // A slash marks a path or a URL only alongside a dot. A scheme is not tested for here:
        // its colon is interior and was already refused above, so the only colons that reach
        // this line are the trailing kind — the address form — and testing for them cost
        // "Monoco/Esquie: who wins" instead of catching any URL.
        return !(token.Contains('/') && token.Contains('.'));
    }
}
