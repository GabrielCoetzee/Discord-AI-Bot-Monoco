using Discord;

namespace MonocoBot.Services;

public interface IBotAddressDetector
{
    bool IsAddressed(IUserMessage message, ulong selfUserId);
}
