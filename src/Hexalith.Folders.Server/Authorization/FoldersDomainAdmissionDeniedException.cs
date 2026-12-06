using Microsoft.AspNetCore.Http;

namespace Hexalith.Folders.Server.Authorization;

/// <summary>
/// Carries a bounded HTTP denial result from <see cref="FoldersDomainAuthorizationAdmissionStage"/>
/// across <see cref="Hexalith.EventStore.DomainService.DomainServiceRequestRouter"/>.
/// </summary>
internal sealed class FoldersDomainAdmissionDeniedException(IResult denialResult)
    : Exception("Folders domain admission denied.")
{
    /// <summary>Gets the bounded HTTP denial result.</summary>
    internal IResult DenialResult { get; } = denialResult ?? throw new ArgumentNullException(nameof(denialResult));
}
