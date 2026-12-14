namespace MonocoBot.Errands;

public record ScheduledMessage(
    string Id,
    ulong RequesterId,
    string RequesterDisplayName,
    ScheduledTarget Target,
    ulong TargetId,
    string Message,
    DateTimeOffset DueAtUtc,
    ulong? AddressUserId = null);
