namespace MonocoBot.Guilds;

public interface IUserResolver
{
    IReadOnlyList<ResolvedUser> FindCandidates(ulong requesterId, string nameQuery);

    bool SharesGuildWith(ulong requesterId, ulong targetUserId);
}
