using Hexalith.Folders.CredentialFiles;

using Microsoft.Extensions.Logging;

namespace Hexalith.Folders.CredentialFileConfiguration;

/// <summary>Distinguishes rejected input from a failed subscriber after publication.</summary>
internal static partial class CredentialReloadDiagnostics
{
    /// <summary>Reports a subscriber failure without its message, stack, or data.</summary>
    [LoggerMessage(EventId = 13305, Level = LogLevel.Warning,
        Message = "Confidential key configuration updated. A reload subscriber failed ({ExceptionType}).")]
    internal static partial void NotificationFailed(ILogger logger, string exceptionType);

    /// <summary>Reports a rejected reload without any inputs.</summary>
    [LoggerMessage(EventId = 13302, Level = LogLevel.Warning,
        Message = "Confidential key configuration reload rejected. Retaining prior valid configuration. {RejectionMessage} ({FailureReason}).")]
    internal static partial void Rejected(ILogger logger, string rejectionMessage, CredentialFileFailureReason failureReason);
}
