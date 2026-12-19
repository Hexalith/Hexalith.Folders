using Microsoft.Extensions.Primitives;

namespace Hexalith.Folders.Tests.Shared.Credentials;

/// <summary>Simulates a change registration or validation state that fails during disposal.</summary>
internal sealed class ThrowingCredentialRegistration : IChangeToken, IDisposable
{
    /// <inheritdoc />
    public bool ActiveChangeCallbacks => true;

    /// <inheritdoc />
    public bool HasChanged => false;

    /// <summary>Gets the number of cleanup attempts.</summary>
    internal int Disposals { get; private set; }

    /// <inheritdoc />
    public IDisposable RegisterChangeCallback(Action<object?> callback, object? state) => this;

    /// <inheritdoc />
    public void Dispose()
    {
        Disposals++;
        throw new IOException("Registration cleanup failed.");
    }
}
