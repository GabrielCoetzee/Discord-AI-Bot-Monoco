namespace MonocoBot.Models;

public record ResolvedUser(
    ulong Id,
    string DisplayName,
    string Username,
    ulong GuildId,
    string GuildName);
