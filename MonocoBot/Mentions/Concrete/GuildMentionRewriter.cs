using Discord;
using MonocoBot.Guilds;
using MonocoBot.Replies;

namespace MonocoBot.Mentions;

public class GuildMentionRewriter : IMentionRewriter
{
    private readonly IMessageContextAccessor _contextAccessor;
    private readonly IGuildDirectory _directory;

    public GuildMentionRewriter(IMessageContextAccessor contextAccessor, IGuildDirectory directory)
    {
        _contextAccessor = contextAccessor;
        _directory = directory;
    }

    /// <summary>
    /// The reply with every tag it names turned into one that notifies.
    /// </summary>
    /// <remarks>
    /// Reads the guild from the ambient context rather than taking it as an argument, so the reply
    /// path keeps its signature and this stays testable without the socket client. The context is
    /// set around the whole of <c>RespondAsync</c>, which is where the send happens.
    /// <para>
    /// **Only an "@" counts, and only a complete, unambiguous name.** A bare name in ordinary
    /// conversation is not a summons: a member called Monday would otherwise be notified by every
    /// mention of the weekday. An errand is different — it says who it is for, and the words are
    /// being carried to that person — so <see cref="SalutationStripper"/> resolves a bare name and
    /// this does not.
    /// </para>
    /// <para>
    /// Two members answering to the same name at the same length leaves the text alone, because
    /// tagging the wrong person is worse than tagging nobody — the failure it already had. A
    /// shortened name is refused for the same reason, and honoured on an errand only because the
    /// errand names its addressee outright.
    /// </para>
    /// </remarks>
    public string Rewrite(string text)
    {
        var context = _contextAccessor.Current;

        if (context is null)
            return text;

        // Nobody asked for this remark, so nobody asked for the notification either. An unprompted
        // turn already withholds every tool that acts in a person's name; waking someone up because
        // the bot chose to mention them is the same thing without a tool. The tag stays the dead
        // text it was, which is what an ambient turn produced before any of this existed.
        if (context.IsUnprompted)
            return text;

        if (context.GuildId is not null)
            return RewriteIn(context.GuildId.Value, text);

        return Promote(text, [(context.RequesterDisplayName, context.RequesterId)]);
    }

    public string RewriteIn(ulong guildId, string text)
        => Promote(text, Members(guildId));

    private static string Promote(string text, IReadOnlyList<(string Name, ulong Id)> named)
        => MentionText.Promote(text, (rest, tagged) => tagged ? Identify(rest, named) : null);

    private static (int Length, ulong Id)? Identify(string rest, IReadOnlyList<(string Name, ulong Id)> named)
    {
        // Longest first, so a member called Duke is not tagged in DukeMonday's place.
        var longest = named
            .Where(candidate => MentionText.NamesTheWholeToken(rest, candidate.Name))
            .GroupBy(candidate => candidate.Name.Length)
            .OrderByDescending(group => group.Key)
            .FirstOrDefault();

        if (longest is null)
            return null;

        var ids = longest.Select(candidate => candidate.Id).Distinct().ToList();

        return ids.Count == 1 ? (longest.Key, ids[0]) : null;
    }

    /// <remarks>
    /// Every name a person answers to, because the model is shown display names but people write
    /// whichever one they know. Bots are excluded: nothing good comes of the model summoning one,
    /// and the bot's own name appearing in its prose must never become a self-tag.
    /// </remarks>
    private IReadOnlyList<(string Name, ulong Id)> Members(ulong guildId)
        =>
        [
            .. _directory.MembersOf(guildId)
                .Where(member => !member.IsBot)
                .SelectMany(Names)
        ];

    private static IEnumerable<(string Name, ulong Id)> Names(IGuildUser member)
        => new[] { member.Nickname, member.DisplayName, member.GlobalName, member.Username }
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(name => (name!, member.Id));
}
