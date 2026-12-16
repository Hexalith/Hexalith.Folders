using System;

namespace Hexalith.Folders.CredentialFiles;

/// <summary>
/// Reports a credential-file safety, permission, or I/O failure using only the constant metadata-only
/// diagnostic message and a bounded <see cref="CredentialFileFailureReason"/>. Never carries paths,
/// secret contents, or raw OS error text.
/// </summary>
internal sealed class UnsafeCredentialFileException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="UnsafeCredentialFileException"/> class.
    /// </summary>
    /// <param name="reason">The bounded metadata-only failure classification.</param>
    public UnsafeCredentialFileException(CredentialFileFailureReason reason)
        : base(CredentialFileConstants.RejectionMessage)
    {
        Reason = reason;
    }

    /// <summary>
    /// Gets the metadata-only failure classification.
    /// </summary>
    public CredentialFileFailureReason Reason { get; }
}
