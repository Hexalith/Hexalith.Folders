using System.Collections.Concurrent;

using Microsoft.Extensions.Logging;

namespace Hexalith.Folders.Tests.Shared.Credentials;

/// <summary>Collects credential diagnostics for metadata-only assertions.</summary>
internal sealed class CredentialTestLogger : ILoggerProvider, ILogger
{
    private readonly ConcurrentQueue<string> _entries = new();

    /// <summary>Gets the event identifier for which logging should fail.</summary>
    internal int? ThrowOnEvent { get; init; }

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
        where TState : notnull
    {
        _entries.Enqueue($"Scope {state}");
        return null;
    }

    /// <summary>Counts warnings of one specific category.</summary>
    internal int WarningCount(int id) => _entries.Count(entry => entry.StartsWith($"Warning {id} ", StringComparison.Ordinal));

    /// <inheritdoc />
    public bool IsEnabled(LogLevel logLevel) => true;

    /// <inheritdoc />
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
        Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (ThrowOnEvent == eventId.Id)
        {
            throw new InvalidOperationException("Logging failed.");
        }

        string formatted = $"{logLevel} {eventId.Id} {formatter(state, exception)}";
        _entries.Enqueue(exception is null ? formatted : $"{formatted} {exception}");
    }
}
