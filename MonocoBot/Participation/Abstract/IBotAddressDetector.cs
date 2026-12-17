using Discord;

namespace MonocoBot.Participation;

public interface IBotAddressDetector
{
    bool IsAddressed(IUserMessage message, ulong selfUserId);
}
