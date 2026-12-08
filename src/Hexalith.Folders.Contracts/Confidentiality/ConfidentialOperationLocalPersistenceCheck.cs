namespace Hexalith.Folders.Contracts.Confidentiality;

/// <summary>
/// Captures the D-8 local persistence check proving whether executing or retrying a provider operation
/// would persist a confidential operational value into any local durable or working-copy surface.
/// </summary>
/// <param name="PersistsInGitMetadata">Whether cleartext is written to Git repository or working-copy metadata.</param>
/// <param name="PersistsInCheckoutPath">Whether cleartext is written to a filesystem checkout path.</param>
/// <param name="PersistsInProcessManagerState">Whether cleartext is written to process-manager or orchestration state.</param>
/// <param name="PersistsInDurableRetryState">Whether cleartext is written to durable retry or outbox payloads.</param>
/// <param name="PersistsInScratchDisk">Whether cleartext is written to local scratch or staging disk files.</param>
public sealed record ConfidentialOperationLocalPersistenceCheck(
    bool PersistsInGitMetadata,
    bool PersistsInCheckoutPath,
    bool PersistsInProcessManagerState,
    bool PersistsInDurableRetryState,
    bool PersistsInScratchDisk)
{
    /// <summary>
    /// Canonical metadata token for Git metadata local persistence.
    /// </summary>
    public const string GitMetadataSurface = "git_metadata";

    /// <summary>
    /// Canonical metadata token for checkout path local persistence.
    /// </summary>
    public const string CheckoutPathSurface = "checkout_path";

    /// <summary>
    /// Canonical metadata token for process-manager state local persistence.
    /// </summary>
    public const string ProcessManagerStateSurface = "process_manager_state";

    /// <summary>
    /// Canonical metadata token for durable retry state local persistence.
    /// </summary>
    public const string DurableRetryStateSurface = "durable_retry_state";

    /// <summary>
    /// Canonical metadata token for scratch disk local persistence.
    /// </summary>
    public const string ScratchDiskSurface = "scratch_disk";

    /// <summary>
    /// Gets a check instance verifying zero local cleartext persistence across all five D-8 surfaces.
    /// </summary>
    public static ConfidentialOperationLocalPersistenceCheck None { get; } = new(false, false, false, false, false);

    /// <summary>
    /// Gets a conservative fail-closed check instance assuming all five D-8 surfaces persist cleartext.
    /// </summary>
    public static ConfidentialOperationLocalPersistenceCheck All { get; } = new(true, true, true, true, true);

    /// <summary>
    /// Gets a value indicating whether any local surface requires cleartext persistence.
    /// </summary>
    public bool RequiresLocalCleartextPersistence
        => PersistsInGitMetadata
            || PersistsInCheckoutPath
            || PersistsInProcessManagerState
            || PersistsInDurableRetryState
            || PersistsInScratchDisk;

    /// <summary>
    /// Gets a value indicating whether all five local persistence checks are verified clear.
    /// </summary>
    public bool HasZeroLocalCleartextPersistence => !RequiresLocalCleartextPersistence;

    /// <summary>
    /// Returns the deterministic ordinal list of local surfaces that persist cleartext.
    /// </summary>
    /// <returns>The metadata-only surface tokens where cleartext persistence is required.</returns>
    public IReadOnlyList<string> GetPersistingSurfaces()
    {
        List<string> surfaces = [];
        if (PersistsInCheckoutPath)
        {
            surfaces.Add(CheckoutPathSurface);
        }

        if (PersistsInDurableRetryState)
        {
            surfaces.Add(DurableRetryStateSurface);
        }

        if (PersistsInGitMetadata)
        {
            surfaces.Add(GitMetadataSurface);
        }

        if (PersistsInProcessManagerState)
        {
            surfaces.Add(ProcessManagerStateSurface);
        }

        if (PersistsInScratchDisk)
        {
            surfaces.Add(ScratchDiskSurface);
        }

        return surfaces;
    }

    /// <summary>
    /// Returns a metadata-only summary of the local persistence check.
    /// </summary>
    /// <returns>A safe diagnostic representation containing only persistence flags.</returns>
    public override string ToString()
        => $"{nameof(ConfidentialOperationLocalPersistenceCheck)}(ZeroLocalPersistence={HasZeroLocalCleartextPersistence})";
}
