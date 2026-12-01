using System.Collections.Concurrent;

using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Aggregates.Organization;
using Hexalith.Folders.Providers.Abstractions;
using Hexalith.Folders.Queries.FileContext;
using Hexalith.Folders.Queries.ProviderReadiness;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Shouldly;

namespace Hexalith.Folders.Server.Tests;

/// <summary>
/// Recording seam spy wired into real DI compositions for bounded diagnostic reads.
/// Records and fails loudly on any touch of provider, repository, file, or workspace seams.
/// </summary>
internal sealed class RecordingDiagnosticSeamSpy :
    IProviderCapabilityResolver,
    IGitProvider,
    IFolderRepository,
    IOrganizationProviderBindingRepository,
    IWorkspaceFileContextSource,
    IWorkspaceFileContentStore,
    IWorkspaceFileDeleteOperationStore,
    IWorkspaceCommitExecutor,
    IWorkspacePreparationReadinessValidator,
    IWorkspaceCommitReadinessValidator
{
    private readonly ConcurrentQueue<string> _invocations = new();
    private int _providerCalls;
    private int _repositoryCalls;
    private int _fileCalls;
    private int _workspaceCalls;

    /// <summary>Gets the number of provider seam invocations recorded.</summary>
    internal int ProviderCalls => Volatile.Read(ref _providerCalls);

    /// <summary>Gets the number of repository seam invocations recorded.</summary>
    internal int RepositoryCalls => Volatile.Read(ref _repositoryCalls);

    /// <summary>Gets the number of file seam invocations recorded.</summary>
    internal int FileCalls => Volatile.Read(ref _fileCalls);

    /// <summary>Gets the number of workspace seam invocations recorded.</summary>
    internal int WorkspaceCalls => Volatile.Read(ref _workspaceCalls);

    /// <summary>Gets all recorded seam invocations in call order.</summary>
    internal IReadOnlyList<string> Invocations => _invocations.ToArray();

    string IGitProvider.ProviderFamily => "spy";

    string IGitProvider.ProviderKey => "spy";

    /// <summary>
    /// Replaces all provider, repository, file, and workspace seam registrations in <paramref name="services"/>
    /// with this spy instance.
    /// </summary>
    /// <param name="services">The service collection to wire.</param>
    internal void RegisterInto(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.RemoveAll<IProviderCapabilityResolver>();
        services.RemoveAll<IGitProvider>();
        services.RemoveAll<IFolderRepository>();
        services.RemoveAll<IOrganizationProviderBindingRepository>();
        services.RemoveAll<IWorkspaceFileContextSource>();
        services.RemoveAll<IWorkspaceFileContentStore>();
        services.RemoveAll<IWorkspaceFileDeleteOperationStore>();
        services.RemoveAll<IWorkspaceCommitExecutor>();
        services.RemoveAll<IWorkspacePreparationReadinessValidator>();
        services.RemoveAll<IWorkspaceCommitReadinessValidator>();

        services.AddSingleton<IProviderCapabilityResolver>(this);
        services.AddSingleton<IGitProvider>(this);
        services.AddSingleton<IFolderRepository>(this);
        services.AddSingleton<IOrganizationProviderBindingRepository>(this);
        services.AddSingleton<IWorkspaceFileContextSource>(this);
        services.AddSingleton<IWorkspaceFileContentStore>(this);
        services.AddSingleton<IWorkspaceFileDeleteOperationStore>(this);
        services.AddSingleton<IWorkspaceCommitExecutor>(this);
        services.AddSingleton<IWorkspacePreparationReadinessValidator>(this);
        services.AddSingleton<IWorkspaceCommitReadinessValidator>(this);
    }

    /// <summary>Asserts that every provider, repository, file, and workspace seam recorded zero invocations.</summary>
    internal void AssertZeroTouches()
    {
        ProviderCalls.ShouldBe(0, $"Unexpected provider seam touches: {string.Join(", ", Invocations)}");
        RepositoryCalls.ShouldBe(0, $"Unexpected repository seam touches: {string.Join(", ", Invocations)}");
        FileCalls.ShouldBe(0, $"Unexpected file seam touches: {string.Join(", ", Invocations)}");
        WorkspaceCalls.ShouldBe(0, $"Unexpected workspace seam touches: {string.Join(", ", Invocations)}");
        Invocations.ShouldBeEmpty();
    }

    Task<IGitProvider?> IProviderCapabilityResolver.ResolveAsync(
        string providerFamily,
        string providerKey,
        CancellationToken cancellationToken)
        => throw RecordAndFail(ref _providerCalls, "provider:IProviderCapabilityResolver.ResolveAsync");

    Task<ProviderCapabilityDiscoveryResult> IGitProvider.DiscoverCapabilitiesAsync(
        ProviderCapabilityDiscoveryRequest request,
        CancellationToken cancellationToken)
        => throw RecordAndFail(ref _providerCalls, "provider:IGitProvider.DiscoverCapabilitiesAsync");

    Task<ProviderRepositoryCreationResult> IGitProvider.CreateRepositoryAsync(
        ProviderRepositoryCreationRequest request,
        CancellationToken cancellationToken)
        => throw RecordAndFail(ref _providerCalls, "provider:IGitProvider.CreateRepositoryAsync");

    Task<ProviderRepositoryBindingResult> IGitProvider.ValidateRepositoryBindingAsync(
        ProviderRepositoryBindingRequest request,
        CancellationToken cancellationToken)
        => throw RecordAndFail(ref _providerCalls, "provider:IGitProvider.ValidateRepositoryBindingAsync");

    Task<ProviderFileMutationResult> IGitProvider.StageFileChangesAsync(
        ProviderFileMutationRequest request,
        CancellationToken cancellationToken)
        => throw RecordAndFail(ref _providerCalls, "provider:IGitProvider.StageFileChangesAsync");

    Task<ProviderCommitResult> IGitProvider.CommitAsync(
        ProviderCommitRequest request,
        CancellationToken cancellationToken)
        => throw RecordAndFail(ref _providerCalls, "provider:IGitProvider.CommitAsync");

    Task<ProviderOperationStatusResult> IGitProvider.GetOperationStatusAsync(
        ProviderOperationStatusRequest request,
        CancellationToken cancellationToken)
        => throw RecordAndFail(ref _providerCalls, "provider:IGitProvider.GetOperationStatusAsync");

    ProviderCapabilityComparisonResult IGitProvider.CompareCapabilityProfiles(
        ProviderCapabilityProfile current,
        ProviderCapabilityProfile candidate)
        => throw RecordAndFail(ref _providerCalls, "provider:IGitProvider.CompareCapabilityProfiles");

    FolderStreamName IFolderRepository.CreateStreamName(string managedTenantId, string folderId)
        => throw RecordAndFail(ref _repositoryCalls, "repository:IFolderRepository.CreateStreamName");

    FolderState IFolderRepository.Load(FolderStreamName streamName)
        => throw RecordAndFail(ref _repositoryCalls, "repository:IFolderRepository.Load");

    FolderState IFolderRepository.Load(FolderStreamName streamName, CancellationToken cancellationToken)
        => throw RecordAndFail(ref _repositoryCalls, "repository:IFolderRepository.Load(ct)");

    FolderAppendOutcome IFolderRepository.AppendIfFingerprintAbsent(
        FolderStreamName streamName,
        string idempotencyKey,
        string fingerprint,
        IReadOnlyList<IFolderEvent> events)
        => throw RecordAndFail(ref _repositoryCalls, "repository:IFolderRepository.AppendIfFingerprintAbsent");

    FolderAppendOutcome IFolderRepository.AppendIfFingerprintAbsent(
        FolderStreamName streamName,
        string idempotencyKey,
        string fingerprint,
        IReadOnlyList<IFolderEvent> events,
        CancellationToken cancellationToken)
        => throw RecordAndFail(ref _repositoryCalls, "repository:IFolderRepository.AppendIfFingerprintAbsent(ct)");

    FolderIdempotencyLookupResult IFolderRepository.TryGetIdempotencyFingerprint(
        FolderStreamName streamName,
        string idempotencyKey,
        out string? fingerprint)
        => throw RecordAndFail(ref _repositoryCalls, "repository:IFolderRepository.TryGetIdempotencyFingerprint");

    OrganizationStreamName IOrganizationProviderBindingRepository.CreateStreamName(string managedTenantId, string organizationId)
        => throw RecordAndFail(ref _repositoryCalls, "repository:IOrganizationProviderBindingRepository.CreateStreamName");

    OrganizationState IOrganizationProviderBindingRepository.Load(OrganizationStreamName streamName)
        => throw RecordAndFail(ref _repositoryCalls, "repository:IOrganizationProviderBindingRepository.Load");

    OrganizationAclAppendOutcome IOrganizationProviderBindingRepository.AppendIfFingerprintAbsent(
        OrganizationStreamName streamName,
        string idempotencyKey,
        string fingerprint,
        IReadOnlyList<IOrganizationEvent> events)
        => throw RecordAndFail(ref _repositoryCalls, "repository:IOrganizationProviderBindingRepository.AppendIfFingerprintAbsent");

    bool IOrganizationProviderBindingRepository.TryGetIdempotencyFingerprint(
        OrganizationStreamName streamName,
        string idempotencyKey,
        out string? fingerprint)
        => throw RecordAndFail(ref _repositoryCalls, "repository:IOrganizationProviderBindingRepository.TryGetIdempotencyFingerprint");

    Task<WorkspaceFileContextSourceResult> IWorkspaceFileContextSource.QueryAsync(
        WorkspaceFileContextSourceRequest request,
        CancellationToken cancellationToken)
        => throw RecordAndFail(ref _fileCalls, "file:IWorkspaceFileContextSource.QueryAsync");

    Task<WorkspaceFileContentStoreResult> IWorkspaceFileContentStore.StageAsync(
        WorkspaceFileContentStoreRequest request,
        CancellationToken cancellationToken)
        => throw RecordAndFail(ref _fileCalls, "file:IWorkspaceFileContentStore.StageAsync");

    Task<WorkspaceFileDeleteOperationStoreResult> IWorkspaceFileDeleteOperationStore.StageAsync(
        WorkspaceFileDeleteOperationStoreRequest request,
        CancellationToken cancellationToken)
        => throw RecordAndFail(ref _fileCalls, "file:IWorkspaceFileDeleteOperationStore.StageAsync");

    Task<WorkspaceCommitExecutionResult> IWorkspaceCommitExecutor.CommitAsync(
        WorkspaceCommitExecutionRequest request,
        CancellationToken cancellationToken)
        => throw RecordAndFail(ref _workspaceCalls, "workspace:IWorkspaceCommitExecutor.CommitAsync");

    Task<ProviderReadinessValidationResult> IWorkspacePreparationReadinessValidator.ValidateAsync(
        ProviderReadinessValidationRequest request,
        CancellationToken cancellationToken)
        => throw RecordAndFail(ref _workspaceCalls, "workspace:IWorkspacePreparationReadinessValidator.ValidateAsync");

    Task<ProviderReadinessValidationResult> IWorkspaceCommitReadinessValidator.ValidateAsync(
        ProviderReadinessValidationRequest request,
        CancellationToken cancellationToken)
        => throw RecordAndFail(ref _workspaceCalls, "workspace:IWorkspaceCommitReadinessValidator.ValidateAsync");

    private InvalidOperationException RecordAndFail(ref int counter, string seamOperation)
    {
        Interlocked.Increment(ref counter);
        _invocations.Enqueue(seamOperation);
        return new InvalidOperationException($"Bounded diagnostic read unexpectedly touched protected seam: {seamOperation}");
    }
}
