using Discord.WebSocket;
using MonocoBot.Models;

namespace MonocoBot.Services;

public class DiscordUserResolver : IUserResolver
{
    private const int MaxCandidates = 5;

    private readonly DiscordSocketClient _discord;

    public DiscordUserResolver(DiscordSocketClient discord)
    {
        _discord = discord;
    }

    public IReadOnlyList<ResolvedUser> FindCandidates(ulong requesterId, string nameQuery)
    {
        if (string.IsNullOrWhiteSpace(nameQuery))
            return [];

        var query = nameQuery.Trim().TrimStart('@');

        return [.. SharedGuildMembers(requesterId)
            .Where(m => !m.IsBot)
            .Select(m => new
            {
                Member = m,
                Rank = MatchRank(m, query)
            })
            .Where(x => x.Rank < int.MaxValue)
            .OrderBy(x => x.Rank)
            .ThenBy(x => x.Member.DisplayName, StringComparer.OrdinalIgnoreCase)
            .DistinctBy(x => x.Member.Id)
            .Take(MaxCandidates)
            .Select(x => new ResolvedUser(
                x.Member.Id,
                x.Member.DisplayName,
                x.Member.Username,
                x.Member.Guild.Id,
                x.Member.Guild.Name))];
    }

    public bool SharesGuildWith(ulong requesterId, ulong targetUserId)
        => SharedGuildMembers(requesterId).Any(m => m.Id == targetUserId);

    private IEnumerable<SocketGuildUser> SharedGuildMembers(ulong requesterId)
        => _discord.Guilds
            .Where(g => g.GetUser(requesterId) is not null)
            .SelectMany(g => g.Users);

    private static int MatchRank(SocketGuildUser member, string query)
    {
        if (ulong.TryParse(query, out var id) && member.Id == id)
            return 0;

        if (IsExactMatch(member.DisplayName, query) || IsExactMatch(member.Username, query))
            return 1;

        if (StartsWith(member.DisplayName, query) || StartsWith(member.Username, query))
            return 2;

        if (Contains(member.DisplayName, query) || Contains(member.Username, query))
            return 3;

        return int.MaxValue;
    }

    private static bool IsExactMatch(string? value, string query)
        => string.Equals(value, query, StringComparison.OrdinalIgnoreCase);

    private static bool StartsWith(string? value, string query)
        => value is not null && value.StartsWith(query, StringComparison.OrdinalIgnoreCase);

    private static bool Contains(string? value, string query)
        => value is not null && value.Contains(query, StringComparison.OrdinalIgnoreCase);
}
