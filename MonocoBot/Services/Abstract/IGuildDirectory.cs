using Discord;

namespace MonocoBot.Services;

/// <summary>
/// Synchronous reads of the guild cache, expressed in Discord's interfaces rather than its socket
/// types.
/// </summary>
/// <remarks>
/// Exists so the resolvers that rank names and filter by permission can be substituted and tested.
/// Taking <c>DiscordSocketClient</c> directly is what previously left <c>DiscordUserResolver</c>
/// with no coverage at all, and the channel filter decides which channel names are disclosed, so
/// it must not inherit that.
/// </remarks>
public interface IGuildDirectory
{
    /// <summary>
    /// Lazy on purpose: <c>SharesGuildWith</c> stops at the first hit, and it runs on every DM
    /// send and every scheduled delivery. Materialising here walks every member of every shared
    /// guild before answering.
    /// </summary>
    IEnumerable<IGuildUser> MembersSharingGuildsWith(ulong userId);

    /// <summary>
    /// The members of one guild, for resolving a name the model wrote into a mention.
    /// </summary>
    /// <remarks>
    /// Lazy for the reason above, and cache-only like the rest of this adapter: a member the cache
    /// has not filled in yet is simply not found, so a tag goes out as the dead text it already
    /// was. Callers must pass a guild id reached from the message being answered, never one the
    /// model supplied.
    /// </remarks>
    IEnumerable<IGuildUser> MembersOf(ulong guildId);

    IEnumerable<IGuildChannel> ChannelsSharingGuildsWith(ulong userId);

    /// <summary>
    /// The guilds the user belongs to that the bot is also in.
    /// </summary>
    /// <remarks>
    /// Named for live context rather than derived from <see cref="ChannelsSharingGuildsWith"/>:
    /// deriving it walks every channel of every shared guild to answer a question about guilds,
    /// on every addressed turn.
    /// </remarks>
    IEnumerable<IGuild> GuildsSharedWith(ulong userId);

    /// <summary>
    /// The requester's membership of one guild, or null if they are not in it.
    /// </summary>
    /// <remarks>
    /// This does not itself check that the caller may see the guild — callers must pass a guild id
    /// they already reached through <see cref="ChannelsSharingGuildsWith"/>, never one supplied by
    /// the model.
    /// </remarks>
    IGuildUser? MemberOf(ulong guildId, ulong userId);
}
