namespace Syphon.NET.Tests;

internal sealed record LogEntry(int EventId, LogLevel Level, string Message, Exception? Exception);
