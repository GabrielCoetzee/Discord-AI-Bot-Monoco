namespace MonocoBot.Mentions;

/// <summary>
/// Summons the person an errand names exactly once, removing the greeting the model wrote for
/// someone it is already summoning.
/// </summary>
/// <remarks>
/// Enforced in code after five prompt-side attempts failed. The messenger places the mention, and
/// the model went on opening with the name anyway — "@DukeMonday DukeMonday — Venom bade me…" —
/// through the errand paragraph in the system prompt, the scoping of "You address people by their
/// display name" and the either/or sentence beside it, the roster line that blessed the bare name,
/// and both tool descriptions. It then reproduced in a second server for a second recipient. The
/// project's own rule already said where this belonged: guardrails live in the service so the
/// model cannot be talked out of them.
/// <para>
/// A separate static utility rather than private methods on the messenger, following
/// <see cref="MonocoBot.Replies.MessageSplitter"/> and <see cref="GroupMentionDetector"/>: this is pure string
/// logic, and buried in the messenger every input costs a full guild-channel-permission scaffold
/// to exercise. That is not hypothetical — nine mutants survived the suite while it lived there.
/// </para>
/// <para>
/// **The tag is itself the address.** "@DukeMonday, you suck" is already speaking to him, so only
/// the repeated name goes and the punctuation written after it stays. A comma or colon closes up
/// against the mention; a dash keeps its space.
/// </para>
/// </remarks>
public static class SalutationStripper
{
    /// <summary>
    /// Punctuation that can close a greeting.
    /// </summary>
    /// <remarks>
    /// Narrower than <see cref="MentionText.Separators"/>, which also ends a name inside a tag: a
    /// question mark or a quote marks the end of "@Duke" without being how a greeting is written.
    /// </remarks>
    private static readonly char[] GreetingSeparators = ['—', '–', '-', ',', ':', ';', '.', '!'];

    /// <summary>
    /// Punctuation that sits against the name rather than apart from it.
    /// </summary>
    private static readonly char[] TightSeparators = [',', ':', ';', '.', '!'];

    /// <summary>
    /// The message, carrying exactly one summons for the person it is addressed to.
    /// </summary>
    /// <param name="guaranteedWithin">
    /// How many leading characters are certain to reach Discord. A mention past that is cut off by
    /// the caller's own truncation and notifies nobody, so it cannot be counted on.
    /// </param>
    /// <remarks>
    /// **Only the display name is matched, deliberately.** The mention renders as the display name,
    /// so removing that same word and putting the mention in its place leaves the sentence reading
    /// as written — "Well, Venom says you owe him." becomes "@Well, Venom says you owe him." even
    /// when the addressee is actually called Well. Matching the *username* has no such safety: the
    /// rendered name differs from the word removed, so an addressee whose username is an ordinary
    /// word turns that sentence into "@Steve, Venom says you owe him." and a word is genuinely
    /// gone. The model is given display names by the roster and greets with them; the cost of
    /// ignoring usernames is that a greeting written as one keeps its duplicate, the cheap failure.
    /// </remarks>
    public static string Address(ulong summonedId, string message, string? displayName, int guaranteedWithin = int.MaxValue)
    {
        var written = message.Trim();

        // Nothing is promoted once they are already summoned: the invariant is one summons, and a
        // message that both greets them by name and mentions them later would otherwise carry two.
        var resolved = SummonsWithin(written, summonedId, guaranteedWithin)
            ? written
            : Promote(written, summonedId, displayName);

        var (text, summoned) = WithoutLeadingSummons(resolved, summonedId);

        // Decided before the greeting is removed, not after. A message that summons them in its
        // own words — "DukeMonday, Venom says <@id> owes him." — keeps its greeting as well,
        // because stripping it and then declining to prepend sends a stranded comma, and a leading
        // "- " is rendered by Discord as a bullet list.
        if (SummonsWithin(text, summonedId, guaranteedWithin))
            return text.Trim();

        var (body, greeted) = WithoutGreeting(text.Trim(), displayName);

        // Punctuation closes up only where something was taken from in front of it — a greeting,
        // or a mention standing where one was. A message that merely opens with punctuation of
        // its own keeps the space a sentence would have.
        var joiner = (greeted || summoned) && body.Length > 0 && TightSeparators.Contains(body[0]) ? "" : " ";

        return $"<@{summonedId}>{joiner}{body}".TrimEnd();
    }

    /// <summary>
    /// A plain "@Duke" written for the addressee, turned into a tag that notifies them.
    /// </summary>
    /// <remarks>
    /// **The mention goes where the name is, which is the whole reason this runs before anything
    /// else.** Prepending one to a message that greets them by name in its own words produced
    /// "@DukeMonday Hey DukeMonday, Venom says you owe him" — the duplication, now with the tag
    /// stranded in front of a sentence that already reads properly. Resolved in place it is just
    /// "Hey @DukeMonday, Venom says you owe him".
    /// <para>
    /// A bare name is safe to replace because the mention renders as that same display name, so
    /// the sentence reads exactly as written; an addressee called Well turns "Well, Venom says you
    /// owe him." into "@Well, Venom says you owe him." and loses nothing. A *shortened* name is
    /// accepted only behind an "@", which is the model saying outright that it meant a tag —
    /// a bare "Well" could be the word rather than the person, and replacing it with "@Wellington"
    /// would delete it.
    /// </para>
    /// <para>
    /// A shortened form is accepted here and nowhere else: the errand states its addressee in its
    /// own parameter, so "@Duke" in a message being carried to DukeMonday is him, not a guess.
    /// <see cref="GuildMentionRewriter"/> has no such parameter and demands a full name.
    /// </para>
    /// </remarks>
    private static string Promote(string message, ulong summonedId, string? displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
            return message;

        // **Once only.** Promoting every occurrence summoned them twice, and worse: with the name
        // at the front and again later, the head mention was stripped as a leading summons and the
        // early return fired on the later one, sending ", Venom says @DukeMonday owes him" — the
        // stranded punctuation this was written to prevent, by a second route.
        var summoned = false;

        return MentionText.Promote(message, (rest, tagged) =>
        {
            if (summoned || NameLength(rest, displayName, tagged) is not { } length)
                return null;

            summoned = true;

            return (length, summonedId);
        });
    }

    /// <summary>
    /// How much of the text after an "@" names the addressee, or null if none of it does.
    /// </summary>
    /// <remarks>
    /// The whole display name is tried before the shortened form, so a name with a space in it is
    /// matched whole rather than clipped at the space.
    /// </remarks>
    private static int? NameLength(string rest, string displayName, bool tagged)
    {
        if (MentionText.NamesTheWholeToken(rest, displayName))
            return displayName.Length;

        if (!tagged)
            return null;

        var token = rest[..MentionText.TokenLength(rest)];

        return token.Length > 0 && displayName.StartsWith(token, StringComparison.OrdinalIgnoreCase)
            ? token.Length
            : null;
    }

    /// <remarks>
    /// Repeated, because a model that writes one mention sometimes writes both forms. Only the
    /// summoned person's own: another member pinged at the head of the message is somebody the
    /// sender meant to call, and must survive untouched.
    /// </remarks>
    private static (string Text, bool Summoned) WithoutLeadingSummons(string text, ulong summonedId)
    {
        var mentions = MentionText.Forms(summonedId).ToList();
        var summoned = false;

        while (mentions.FirstOrDefault(mention => text.StartsWith(mention, StringComparison.Ordinal)) is { } found)
        {
            text = text[found.Length..].TrimStart();
            summoned = true;
        }

        return (text, summoned);
    }

    /// <summary>
    /// Whether the message already summons them somewhere Discord will actually deliver.
    /// </summary>
    /// <remarks>
    /// Code is excluded for the reason <see cref="MonocoBot.Participation.BotAddressDetector"/> excludes it: Discord
    /// renders a mention inside a fence or an inline span as literal text and notifies nobody, so
    /// counting one would leave the recipient summoned zero times while the tool reports a summons.
    /// <para>
    /// The length bound is there for the same reason. The caller appends an attribution footer and
    /// truncates to fit, so a mention near the end of a very long message is cut mid-token; where
    /// that is possible one is placed at the head instead.
    /// </para>
    /// </remarks>
    private static bool SummonsWithin(string text, ulong summonedId, int guaranteedWithin)
        => MentionText.Summons(text, summonedId, guaranteedWithin);

    /// <summary>
    /// The text without its opening greeting, and whether one was there.
    /// </summary>
    /// <remarks>
    /// **The separator has to end the word, and that check is what keeps the message intact.** A
    /// greeting's punctuation is followed by a space or by nothing; punctuation inside a word
    /// closes up against a letter. Without the distinction a display name of "Duke" turns
    /// "Duke-Monday is a coward" into "-Monday is a coward", and one of "T" eats the front of
    /// "T-shirt weather, lads" — the hyphen sits exactly where the name ends.
    /// <para>
    /// The cost is that "DukeMonday—you suck", written with no spaces at all, keeps its greeting.
    /// Leaving a duplicate in is the cheaper failure than eating a word.
    /// </para>
    /// </remarks>
    private static (string Body, bool Greeted) WithoutGreeting(string text, string? displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
            return (text, false);

        var candidate = text.StartsWith('@') ? text[1..] : text;

        if (!candidate.StartsWith(displayName, StringComparison.OrdinalIgnoreCase))
            return (text, false);

        var rest = candidate[displayName.Length..];

        // A greeting given its own line, which carries no punctuation at all.
        if (rest.StartsWith('\n') || rest.StartsWith("\r\n", StringComparison.Ordinal))
            return (rest.Trim(), true);

        rest = rest.TrimStart();

        // Nothing but the name: the whole message was a greeting, and the summons now says it.
        if (rest.Length == 0)
            return ("", true);

        return IsSalutation(rest) ? (rest.Trim(), true) : (text, false);
    }

    /// <remarks>
    /// Trimming bites only where the text opens with a separator, and <paramref name="rest"/> has
    /// already lost its own leading whitespace — so text opening with a letter fails the
    /// whitespace test for free and needs no separate check for the separator.
    /// </remarks>
    private static bool IsSalutation(string rest)
    {
        var afterSeparators = rest.TrimStart(GreetingSeparators);

        return afterSeparators.Length == 0 || char.IsWhiteSpace(afterSeparators[0]);
    }
}
