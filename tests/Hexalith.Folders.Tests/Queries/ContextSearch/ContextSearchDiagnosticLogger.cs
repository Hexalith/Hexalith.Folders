using Hexalith.Folders.Queries.ContextSearch;

using Microsoft.Extensions.Logging;

namespace Hexalith.Folders.Tests.Queries.ContextSearch;

/// <summary>Captures structured warning fields, exception arguments, and formatted messages from context search.</summary>
internal sealed class ContextSearchDiagnosticLogger : ILogger<ContextSearchQueryHandler>
{
    /// <summary>Gets the recorded log entries in emission order.</summary>
    internal List<(LogLevel Level, object? ExceptionType, Exception? Exception, string Message)> Entries { get; } = [];

    /// <inheritdoc/>
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    /// <inheritdoc/>
    public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

    /// <inheritdoc/>
    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel))
        {
            return;
        }

        object? exceptionType = (state as IEnumerable<KeyValuePair<string, object?>>)?
            .FirstOrDefault(static field => field.Key == "ExceptionType").Value;
        Entries.Add((logLevel, exceptionType, exception, formatter(state, exception)));
    }
}
