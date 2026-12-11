using Microsoft.Extensions.Logging;

namespace TMap.Server.Tests;

/// <summary>An <see cref="ILogger"/> that keeps every entry with its event id and named template properties, so tests
/// can assert what the audit trail recorded.</summary>
internal sealed class CapturingLogger : ILogger
{
    internal sealed record Entry(EventId Event, LogLevel Level, string Message, IReadOnlyDictionary<string, object?> Properties, Exception? Exception = null);

    public List<Entry> Entries { get; } = new();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        var props = state is IEnumerable<KeyValuePair<string, object?>> pairs
            ? pairs.ToDictionary(p => p.Key, p => p.Value)
            : new Dictionary<string, object?>();
        Entries.Add(new Entry(eventId, logLevel, formatter(state, exception), props, exception));
    }

    public Entry Single(EventId id) => Entries.Single(e => e.Event == id);
}
