using Hexalith.EventStore.Contracts.Commands;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Providers.Abstractions;

namespace Hexalith.Folders.Server;

/// <summary>
/// Resolves the durable <see cref="ProviderIdempotencyAdmission"/> supplied to
/// <see cref="RepositoryBindingService"/> when processing a <see cref="BindRepository"/> command.
/// </summary>
public interface IRepositoryBindingIdempotencyAdmissionResolver
{
    /// <summary>
    /// Resolves the explicit idempotency admission for the validated <see cref="BindRepository"/> intent.
    /// </summary>
    /// <param name="command">The incoming EventStore command envelope.</param>
    /// <param name="domainCommand">The validated repository binding command.</param>
    /// <param name="intentFingerprint">The canonical SHA-256 intent fingerprint derived for <paramref name="domainCommand"/>.</param>
    /// <param name="cancellationToken">A token that cancels the asynchronous admission lookup.</param>
    /// <returns>
    /// The durable <see cref="ProviderIdempotencyAdmission"/> to enforce, or <see langword="null"/> to fail closed.
    /// </returns>
    ValueTask<ProviderIdempotencyAdmission?> ResolveAsync(
        CommandEnvelope command,
        BindRepository domainCommand,
        string intentFingerprint,
        CancellationToken cancellationToken = default);
}
