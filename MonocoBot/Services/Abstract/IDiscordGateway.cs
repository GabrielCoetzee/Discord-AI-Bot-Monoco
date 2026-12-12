using Discord;

namespace MonocoBot.Services;

/// <summary>
/// The narrow slice of Discord the outbound path needs. Exists so the guardrail chokepoint depends
/// on an abstraction rather than the concrete <c>DiscordSocketClient</c>, which cannot be
/// substituted and therefore left delivery untestable.
/// </summary>
public interface IDiscordGateway
{
    ulong? CurrentUserId { get; }

    bool IsConnected { get; }

    Task<IUser?> GetUserAsync(ulong userId);

    Task<IMessageChannel?> GetMessageChannelAsync(ulong channelId);
}
