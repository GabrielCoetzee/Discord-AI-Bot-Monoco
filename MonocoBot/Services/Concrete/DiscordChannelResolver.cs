using Discord;
using MonocoBot.Models;

namespace MonocoBot.Services;

public class DiscordChannelResolver : IChannelResolver
{
    private const int MaxCandidates = 25;

    private readonly IGuildDirectory _guilds;

    public DiscordChannelResolver(IGuildDirectory guilds)
    {
        _guilds = guilds;
    }

    public ChannelSearchResult FindCandidates(ulong requesterId, string? channelName, string? serverName)
    {
        var channelAsked = !string.IsNullOrWhiteSpace(channelName);
        var serverAsked = !string.IsNullOrWhiteSpace(serverName);

        if (!channelAsked && !serverAsked)
            return ChannelSearchResult.Empty;

        var channelQuery = Normalise(channelName);
        var serverQuery = Normalise(serverName);

        // A name of pure decoration normalises away to nothing, which is not the same as no name
        // at all: an absent name widens the search to everything, so conflating the two turned an
        // emoji-only server name into a list of every channel in every shared guild — reported
        // under the name that was actually asked for.
        if ((channelAsked && channelQuery.Length == 0) || (serverAsked && serverQuery.Length == 0))
            return ChannelSearchResult.Unmatchable;

        // Ordered cheapest first: the type and name tests are string work, while the permission
        // test resolves the requester's membership of the owning guild.
        var matches = _guilds.ChannelsSharingGuildsWith(requesterId)
            .Where(IsPlainTextChannel)
            .Where(channel => MatchesServer(channel, serverQuery))
            .Select(channel => new { Channel = channel, Rank = RankOf(channel.Name, channelQuery) })
            .Where(match => match.Rank < int.MaxValue)
            .Where(match => CanSpeakIn(requesterId, match.Channel))
            .OrderBy(match => match.Rank)
            .ThenBy(match => match.Channel.Position)
            .ThenBy(match => match.Channel.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var candidates = matches
            .Take(MaxCandidates)
            .Select(match => Describe(match.Channel))
            .ToList();

        return new ChannelSearchResult(candidates, matches.Count > MaxCandidates);
    }

    /// <summary>
    /// The system channel is reported as what Discord actually defines it to be.
    /// </summary>
    /// <remarks>
    /// It is where welcome messages are sent, which is frequently #welcome or unset — Discord has
    /// had no "default channel" since 2017. Calling it the default invited posting a duel
    /// challenge into the greeting channel.
    /// </remarks>
    private static ResolvedChannel Describe(IGuildChannel channel)
        => new(
            channel.Id,
            channel.Name,
            channel.Guild.Id,
            channel.Guild.Name,
            channel.Guild.SystemChannelId == channel.Id);

    /// <summary>
    /// Plain text channels only.
    /// </summary>
    /// <remarks>
    /// Threads, voice text-chats and announcement channels all derive from the text channel type,
    /// so an unfiltered sweep buries the channel someone meant under every live thread in the
    /// server. Forums need no clause: they do not implement <c>ITextChannel</c> at all. Tested at
    /// the interface, which is why the filter lives here and not in the adapter.
    /// </remarks>
    private static bool IsPlainTextChannel(IGuildChannel channel)
        => channel is ITextChannel and not IThreadChannel and not IVoiceChannel and not INewsChannel;

    private static bool MatchesServer(IGuildChannel channel, string serverQuery)
    {
        if (serverQuery.Length == 0)
            return true;

        return Normalise(channel.Guild.Name).Contains(serverQuery, StringComparison.Ordinal);
    }

    private bool CanSpeakIn(ulong requesterId, IGuildChannel channel)
    {
        var requester = _guilds.MemberOf(channel.Guild.Id, requesterId);

        if (requester is null)
            return false;

        var permissions = requester.GetPermissions(channel);

        return permissions.ViewChannel && permissions.SendMessages;
    }

    private static int RankOf(string channelName, string channelQuery)
    {
        // No channel was named, so the server match alone qualifies every channel in it.
        if (channelQuery.Length == 0)
            return 0;

        var name = Normalise(channelName);

        if (name == channelQuery)
            return 1;

        if (name.StartsWith(channelQuery, StringComparison.Ordinal))
            return 2;

        if (name.Contains(channelQuery, StringComparison.Ordinal))
            return 3;

        return int.MaxValue;
    }

    /// <summary>
    /// Reduces a name to its letters and digits, lowercased.
    /// </summary>
    /// <remarks>
    /// Discord channel names are lowercase and hyphenated while people type them as words, so
    /// comparing raw text misses the ordinary phrasing: "side quest" would not find #side-quest.
    /// Decoration such as a leading # or a leading emoji goes the same way.
    /// </remarks>
    private static string Normalise(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "";

        return new string([.. value.Where(char.IsLetterOrDigit)]).ToLowerInvariant();
    }
}
