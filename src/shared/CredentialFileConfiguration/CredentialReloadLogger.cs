using Hexalith.Folders.CredentialFiles;

using Microsoft.Extensions.Logging;

namespace Hexalith.Folders.CredentialFileConfiguration;

/// <summary>Buffers only the latest diagnostic of each kind until pipeline logging is available.</summary>
internal sealed class CredentialReloadLogger
{
    private readonly Lock _gate = new();
    private ILogger? _logger;
    private CredentialFileFailureReason? _rejection;
    private string? _notificationFailure;

    /// <summary>Reports a rejected candidate or saves its bounded reason for startup.</summary>
    internal void Rejected(CredentialFileFailureReason reason)
    {
        ILogger? logger;
        lock (_gate)
        {
            logger = _logger;
            if (logger is null)
            {
                _rejection = reason;
                return;
            }
        }

        CredentialReloadDiagnostics.Rejected(logger, CredentialFileConstants.RejectionMessage, reason);
    }

    /// <summary>Reports a failed subscriber without retaining its exception or message.</summary>
    internal void NotificationFailed(string exceptionType)
    {
        ILogger? logger;
        lock (_gate)
        {
            logger = _logger;
            if (logger is null)
            {
                _notificationFailure = exceptionType;
                return;
            }
        }

        CredentialReloadDiagnostics.NotificationFailed(logger, exceptionType);
    }

    /// <summary>Connects the host logger and drains pending startup diagnostics once.</summary>
    internal void Attach(ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        CredentialFileFailureReason? rejection;
        string? failure;
        lock (_gate)
        {
            _logger = logger;
            rejection = _rejection;
            failure = _notificationFailure;
            _rejection = null;
            _notificationFailure = null;
        }

        if (rejection is { } reason)
        {
            try
            {
                CredentialReloadDiagnostics.Rejected(logger, CredentialFileConstants.RejectionMessage, reason);
            }
            catch (Exception)
            {
                // A failed logger must not prevent pipeline startup or suppress the other diagnostic.
                lock (_gate)
                {
                    _rejection ??= reason;
                }
            }
        }

        if (failure is not null)
        {
            try
            {
                CredentialReloadDiagnostics.NotificationFailed(logger, failure);
            }
            catch (Exception)
            {
                lock (_gate)
                {
                    _notificationFailure ??= failure;
                }
            }
        }
    }
}
