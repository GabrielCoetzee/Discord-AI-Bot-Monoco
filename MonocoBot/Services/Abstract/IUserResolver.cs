using MonocoBot.Models;

namespace MonocoBot.Services;

public interface IUserResolver
{
    IReadOnlyList<ResolvedUser> FindCandidates(ulong requesterId, string nameQuery);

    bool SharesGuildWith(ulong requesterId, ulong targetUserId);
}
