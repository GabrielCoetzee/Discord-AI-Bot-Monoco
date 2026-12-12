namespace MonocoBot.Models;

public record ResolvedChannel(
    ulong Id,
    string Name,
    ulong GuildId,
    string GuildName,
    bool IsSystemChannel);
