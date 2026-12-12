using Discord;

namespace MonocoBot.Services;

public interface IBotAddressDetector
{
    bool IsAddressed(IMessage message, ulong selfUserId);
}
