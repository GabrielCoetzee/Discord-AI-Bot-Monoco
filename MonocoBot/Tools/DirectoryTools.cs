using System.ComponentModel;
using MonocoBot.Services;

namespace MonocoBot.Tools;

public class DirectoryTools
{
    private readonly IUserResolver _userResolver;
    private readonly IChannelResolver _channelResolver;
    private readonly IMessageContextAccessor _contextAccessor;

    public DirectoryTools(
        IUserResolver userResolver,
        IChannelResolver channelResolver,
        IMessageContextAccessor contextAccessor)
    {
        _userResolver = userResolver;
        _channelResolver = channelResolver;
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

    [Description("Finds a server channel and returns its channel ID. Searches the servers that both you and the person " +
        "speaking to you belong to, and lists only channels they could speak in themselves. Give a channel name, a server name, or both — " +
        "naming only a server lists its channels. Use this before posting in a channel whose ID you do not already have.")]
    public string FindChannel(
        [Description("The channel name to search for; leave empty to list the channels of the named server")] string? channelName = null,
        [Description("The server name to search within; leave empty to search every server they belong to")] string? serverName = null)
    {
        var context = _contextAccessor.Require();

        // Enforced here as well as by the ambient tool set, so the rule holds whichever set a
        // caller passed -- the same two-sided shape Remember uses.
        if (context.IsUnprompted)
            return "Refused: nobody asked me to go searching the halls.";

        if (string.IsNullOrWhiteSpace(channelName) && string.IsNullOrWhiteSpace(serverName))
            return "Name a channel, a server, or both. I will not recite every hall I know unbidden.";

        var result = _channelResolver.FindCandidates(context.RequesterId, channelName, serverName);
        var descriptor = DescribeQuery(channelName, serverName);

        if (result.NameWasUnmatchable)
            return "That name is all decoration — there are no letters in it for me to match. Give me a word, or name the server instead.";

        // Deliberately does not separate "no such channel" from "closed to them": saying which
        // would confirm that a hidden channel exists, which is the disclosure the permission
        // filter exists to prevent. Saying so plainly keeps the model from inventing a reason.
        if (result.Candidates.Count == 0)
            return $"I find no channel {descriptor} that {context.RequesterDisplayName} can speak in. "
                 + "It may not exist, or it may be closed to them — I cannot tell which, and will not guess.";

        var lines = result.Candidates.Select(c =>
            $"- #{c.Name} (id: {c.Id}, link: <#{c.Id}>, server: {c.GuildName})"
          + (c.IsSystemChannel ? " — where this server sends its welcome messages" : ""));

        // Stated rather than implied: a list cut short without saying so is how one comes to
        // declare that a channel does not exist.
        var notice = result.WasTruncated
            ? "\nMore matched than are shown. Narrow the name before concluding a channel is absent."
            : "";

        return $"Found {result.Candidates.Count} channel(s) {descriptor} that {context.RequesterDisplayName} can speak in:\n"
             + $"{string.Join("\n", lines)}{notice}";
    }

    private static string DescribeQuery(string? channelName, string? serverName)
    {
        if (string.IsNullOrWhiteSpace(serverName))
            return $"named '{channelName}'";

        if (string.IsNullOrWhiteSpace(channelName))
            return $"in a server named '{serverName}'";

        return $"named '{channelName}' in a server named '{serverName}'";
    }
}
