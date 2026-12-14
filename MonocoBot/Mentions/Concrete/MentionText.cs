using System.Text;
using System.Text.RegularExpressions;

namespace MonocoBot.Mentions;

/// <summary>
/// Reads and writes the mention syntax inside a message the model wrote.
/// </summary>
/// <remarks>
/// Discord notifies on a <c>&lt;@id&gt;</c> token and on nothing else, so a plain "@Duke" is dead
/// text that reads as a tag and summons nobody. The model is handed mention syntax by the live
/// context roster and writes the bare name anyway.
/// <para>
/// A shared static utility because two callers need the same scanning and must not drift:
/// <see cref="SalutationStripper"/>, which knows from the errand's own parameter who the message
/// is for, and <see cref="GuildMentionRewriter"/>, which has to work it out from the channel.
/// Who counts as named is theirs to decide; where a tag starts and ends is settled here.
/// </para>
/// </remarks>
public static partial class MentionText
{
    /// <summary>
    /// Punctuation that ends a name rather than belonging to it.
    /// </summary>
    public static readonly char[] Separators = ['—', '–', '-', ',', ':', ';', '.', '!', '?', '\'', '"'];

    /// <summary>
    /// The message with every tag the caller recognises turned into one that notifies.
    /// </summary>
    /// <param name="identify">
    /// Given the text at the start of a word and whether an "@" opened it, how many characters of
    /// it name somebody and who they are, or null if none of it does. Callers that accept a bare
    /// name must render the mention as that same word, or the sentence loses one.
    /// </param>
    /// <remarks>
    /// **Only the tag itself is replaced, never the text up to the punctuation after it.** That is
    /// what makes a shortened name safe to accept: "@Duke Monday is a coward" for a "DukeMonday"
    /// gives up the "@Duke" and keeps every other word, so the worst case is a duplicate left in
    /// rather than a word taken out.
    /// <para>
    /// An "@" has to open the message or follow whitespace, which keeps an email address out of
    /// it, and code is skipped because Discord renders a mention there as literal text.
    /// </para>
    /// </remarks>
    public static string Promote(string message, Func<string, bool, (int Length, ulong Id)?> identify)
    {
        var code = CodeSpan().Matches(message);
        var promoted = new StringBuilder(message.Length);
        var index = 0;

        while (index < message.Length)
        {
            var tagged = message[index] == '@';
            var start = tagged ? index + 1 : index;

            var found = OpensAWord(message, index) && !InsideCode(code, index) && !IsGroupPing(message, index)
                ? identify(message[start..], tagged)
                : null;

            if (found is null or { Length: <= 0 })
            {
                // A zero-length match would leave the index where it is. No caller returns one
                // today, but identify is a contract and a hang is not a reasonable way to find out.
                promoted.Append(message[index++]);
                continue;
            }

            promoted.Append($"<@{found.Value.Id}>");
            index = start + found.Value.Length;
        }

        return promoted.ToString();
    }

    /// <summary>
    /// Whether the text summons someone somewhere Discord will actually deliver.
    /// </summary>
    /// <param name="within">
    /// How many leading characters are certain to reach Discord; a mention that ends past this is
    /// cut off by the caller's own truncation and notifies nobody.
    /// </param>
    /// <remarks>
    /// **The position is measured in the real string, not with code removed.** Measuring against a
    /// stripped copy puts every index after a fenced block too early, so a mention truncation would
    /// cut reads as surviving — and the caller then reports a summons that never happened.
    /// </remarks>
    public static bool Summons(string text, ulong userId, int within = int.MaxValue)
    {
        var code = CodeSpan().Matches(text);

        return Forms(userId).Any(form => Occurrences(text, form).Any(at =>
            !InsideCode(code, at) && at + form.Length <= within));
    }

    /// <summary>
    /// Both forms of a mention, because a model that writes one sometimes writes the legacy other.
    /// </summary>
    public static IEnumerable<string> Forms(ulong userId)
        => [$"<@{userId}>", $"<@!{userId}>"];

    private static IEnumerable<int> Occurrences(string text, string value)
    {
        for (var at = text.IndexOf(value, StringComparison.Ordinal); at >= 0;
             at = text.IndexOf(value, at + 1, StringComparison.Ordinal))
            yield return at;
    }

    /// <remarks>
    /// A member nicknamed "everyone" would otherwise turn "@everyone assemble" into a tag for one
    /// person. Guardrail 5 suppresses the group ping either way, so promoting it does not escalate
    /// anything — it redirects a summons the writer aimed at the room, and makes
    /// <c>GroupMentionDetector</c> disagree with the text that was actually sent.
    /// </remarks>
    private static bool IsGroupPing(string message, int index)
        => message[index] == '@'
        && (Rest(message, index).StartsWith("everyone", StringComparison.OrdinalIgnoreCase)
            || Rest(message, index).StartsWith("here", StringComparison.OrdinalIgnoreCase));

    private static string Rest(string message, int index)
        => message[(index + 1)..];

    /// <summary>
    /// Whether <paramref name="name"/> is at the front of <paramref name="rest"/> and ends there.
    /// </summary>
    /// <remarks>
    /// The terminator check is what stops a short name matching the front of a longer one: without
    /// it a member called "Duke" is found inside "@DukeMonday" and tagged in his place.
    /// <para>
    /// Punctuation only counts as a terminator when it closes the word rather than sitting inside
    /// one. A hyphen does both: "DukeMonday, Venom says" ends a name and "T-shirt weather" does
    /// not, so without the distinction a member called T is tagged by a garment.
    /// </para>
    /// </remarks>
    public static bool NamesTheWholeToken(string rest, string name)
    {
        if (name.Length == 0 || !rest.StartsWith(name, StringComparison.OrdinalIgnoreCase))
            return false;

        var after = rest[name.Length..];

        if (after.Length == 0 || char.IsWhiteSpace(after[0]))
            return true;

        var beyond = after.TrimStart(Separators);

        return beyond.Length < after.Length && (beyond.Length == 0 || char.IsWhiteSpace(beyond[0]));
    }

    public static int TokenLength(string rest)
    {
        var length = 0;

        while (length < rest.Length && !EndsAName(rest[length]))
            length++;

        return length;
    }

    private static bool EndsAName(char character)
        => char.IsWhiteSpace(character) || Separators.Contains(character);

    /// <remarks>
    /// A word has to open the message or follow whitespace. That is what keeps an email address
    /// from reading as a tag, and a name from being found inside a longer word.
    /// </remarks>
    private static bool OpensAWord(string message, int index)
        => index == 0 || char.IsWhiteSpace(message[index - 1]);

    private static bool InsideCode(MatchCollection code, int index)
        => code.Any(span => index >= span.Index && index < span.Index + span.Length);

    [GeneratedRegex(@"```[\s\S]*?```|`[^`\n]*`")]
    private static partial Regex CodeSpan();
}
