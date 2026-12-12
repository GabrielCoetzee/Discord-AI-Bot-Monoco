using Discord;
using Discord.WebSocket;

namespace MonocoBot.Services;

public class DiscordGateway : IDiscordGateway
{
    private readonly DiscordSocketClient _discord;

    public DiscordGateway(DiscordSocketClient discord)
    {
        _discord = discord;
    }

    public ulong? CurrentUserId => _discord.CurrentUser?.Id;

    public bool IsConnected => _discord.ConnectionState == ConnectionState.Connected;

    public async Task<IUser?> GetUserAsync(ulong userId)
        => _discord.GetUser(userId) as IUser ?? await _discord.Rest.GetUserAsync(userId);

    public async Task<IMessageChannel?> GetMessageChannelAsync(ulong channelId)
    {
        // IMessageChannel rather than SocketTextChannel: a reminder scheduled inside a DM targets a
        // SocketDMChannel, which is not a SocketTextChannel and would otherwise be discarded.
        if (_discord.GetChannel(channelId) is IMessageChannel cached)
            return cached;

        return await _discord.Rest.GetChannelAsync(channelId) as IMessageChannel;
    }
}
