using System.ComponentModel;
using MonocoBot.Services;

namespace MonocoBot.Tools;

public class DirectoryTools
{
    private readonly IUserResolver _userResolver;
    private readonly IMessageContextAccessor _contextAccessor;

    public DirectoryTools(IUserResolver userResolver, IMessageContextAccessor contextAccessor)
    {
        _userResolver = userResolver;
        _contextAccessor = contextAccessor;
    }

    [Description("Finds a companion by name and returns their Discord user ID and mention syntax. " +
        "Use this before sending anyone a message, or whenever you need someone's mention syntax and it was not given to you.")]
    public string FindUser(
        [Description("The name to search for — a display name, nickname, or username")] string name)
    {
        var context = _contextAccessor.Require();
        var candidates = _userResolver.FindCandidates(context.RequesterId, name);

        if (candidates.Count == 0)
            return $"No companion sharing a server with {context.RequesterDisplayName} answers to '{name}'.";

        var lines = candidates.Select(c =>
            $"- {c.DisplayName} (username: {c.Username}, id: {c.Id}, mention: <@{c.Id}>, server: {c.GuildName})");

        return $"Found {candidates.Count} match(es) for '{name}':\n{string.Join("\n", lines)}";
    }
}
