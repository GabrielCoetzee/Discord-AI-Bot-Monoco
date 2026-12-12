using Microsoft.Extensions.Logging;

namespace MonocoBot.Tests.Support;

/// <summary>
/// Captures log entries along with their structured state, so tests can assert on the individual
/// property values rather than on a formatted string.
/// </summary>
public sealed class RecordingLogger<T> : ILogger<T>
{
    public List<RecordedLogEntry> Entries { get; } = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        var properties = state as IReadOnlyList<KeyValuePair<string, object?>> ?? [];

        Entries.Add(new RecordedLogEntry(logLevel, formatter(state, exception), properties));
    }
}

public sealed record RecordedLogEntry(
    LogLevel Level,
    string Message,
    IReadOnlyList<KeyValuePair<string, object?>> Properties)
{
    public bool HasProperty(string name) => Properties.Any(p => p.Key == name);

    public object? Property(string name)
        => Properties.FirstOrDefault(p => p.Key == name).Value;
}
