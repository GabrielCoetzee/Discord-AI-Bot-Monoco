using Discord;
using Discord.WebSocket;

namespace MonocoBot.Services;

public class DiscordGuildDirectory : IGuildDirectory
{
    private readonly DiscordSocketClient _discord;

    public DiscordGuildDirectory(DiscordSocketClient discord)
    {
        _discord = discord;
    }

    public IEnumerable<IGuildUser> MembersSharingGuildsWith(ulong userId)
        => SharedGuilds(userId).SelectMany(g => g.Users);

    public IEnumerable<IGuildUser> MembersOf(ulong guildId)
        => _discord.GetGuild(guildId)?.Users ?? [];

    public IEnumerable<IGuildChannel> ChannelsSharingGuildsWith(ulong userId)
        => SharedGuilds(userId).SelectMany(g => g.Channels);

    public IEnumerable<IGuild> GuildsSharedWith(ulong userId)
        => SharedGuilds(userId);

    public IGuildUser? MemberOf(ulong guildId, ulong userId)
        => _discord.GetGuild(guildId)?.GetUser(userId);

    private IEnumerable<SocketGuild> SharedGuilds(ulong userId)
        => _discord.Guilds.Where(g => g.GetUser(userId) is not null);
}
