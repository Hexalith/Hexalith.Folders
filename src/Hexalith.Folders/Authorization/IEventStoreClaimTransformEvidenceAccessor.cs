namespace Hexalith.Folders.Authorization;

/// <summary>Supplies claim-transform evidence for a request.</summary>
public interface IEventStoreClaimTransformEvidenceAccessor
{
    /// <summary>Gets the claim-transform evidence for the given action.</summary>
    /// <param name="actionToken">The action to evaluate.</param>
    /// <returns>The claim-transform evidence.</returns>
    EventStoreClaimTransformEvidence GetEvidence(string actionToken);
}
