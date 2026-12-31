using System.Collections.Concurrent;

namespace Syphon.NET.Tests;

/// <summary>Keeps every entry logged through it.</summary>
internal sealed class CapturingLoggerFactory : ILoggerFactory
{
    private readonly ConcurrentQueue<LogEntry> _entries = new();

    public IReadOnlyCollection<LogEntry> Entries => _entries;

    public LogEntry Single(int eventId) => Entries.Single(entry => entry.EventId == eventId);

    /// <summary>
    /// The entry about one server: a directory logs every server of the computer, the tests' and others.
    /// </summary>
    public LogEntry Single(int eventId, string about) =>
        Entries.Single(entry => Is(entry, eventId, about));

    public bool Has(int eventId, string about) => Entries.Any(entry => Is(entry, eventId, about));

    public ILogger CreateLogger(string categoryName) => new Logger(_entries);

    public void AddProvider(ILoggerProvider provider) =>
        throw new NotSupportedException("Entries are only kept here.");

    public void Dispose()
    {
        // Nothing is held but the entries, which tests read after the fact.
    }

    private static bool Is(LogEntry entry, int eventId, string about) =>
        entry.EventId == eventId && entry.Message.Contains(about, StringComparison.Ordinal);

    private sealed class Logger(ConcurrentQueue<LogEntry> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        ) =>
            entries.Enqueue(
                new LogEntry(eventId.Id, logLevel, formatter(state, exception), exception)
            );
    }
}
