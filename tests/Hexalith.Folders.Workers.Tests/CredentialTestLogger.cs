using System.Collections.Concurrent;

using Microsoft.Extensions.Logging;

namespace Hexalith.Folders.Workers.Tests;

/// <summary>Collects credential diagnostics for metadata-only assertions.</summary>
internal sealed class CredentialTestLogger : ILoggerProvider, ILogger
{
    private readonly ConcurrentQueue<string> _entries = new();

    /// <inheritdoc />
    public ILogger CreateLogger(string categoryName) => this;

    /// <summary>Collects the observed diagnostics without writing to test output.</summary>
    internal string FormatAllEntries() => string.Join(Environment.NewLine, _entries);

    /// <inheritdoc />
    public void Dispose()
    {
    }

    /// <inheritdoc />
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    /// <inheritdoc />
    public bool IsEnabled(LogLevel logLevel) => true;

    /// <inheritdoc />
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
        Exception? exception, Func<TState, Exception?, string> formatter)
    {
        string formatted = formatter(state, exception);
        _entries.Enqueue(exception is null ? formatted : $"{formatted} {exception}");
    }
}
