using Hexalith.Folders.Providers.RateLimiting;
using Hexalith.Folders.Providers.Shared;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Hexalith.Folders.Providers.Abstractions;
using Octokit;

namespace Hexalith.Folders.Providers.GitHub;

internal sealed class OctokitGitHubApiClient : IGitHubApiClient
{
    private const int MaximumChangeCount = 100;
    private const int MaximumFileBytes = 1024 * 1024;
    private const long MaximumAggregateContentBytes = 10L * 1024 * 1024;
    private const int MaximumTreeRequests = 64;
    private const int MaximumTreeEntries = 256;
    private const int MaximumTreeDepth = 32;
    private const int MaximumTreeResponseBytes = 7 * 1024 * 1024;
    private static readonly TimeSpan MaximumTreeElapsed = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MaximumMutationRequestElapsed = TimeSpan.FromSeconds(5);
    private readonly GitHubClient _client;
    private readonly Func<HttpMessageHandler> _operationHandlerFactory;
    private readonly string _accessToken;
    private readonly string _productHeader;
    private readonly string _apiVersion;
    private readonly TimeSpan _requestTimeout;

    public OctokitGitHubApiClient(
        GitHubClient client,
        Func<HttpMessageHandler> operationHandlerFactory,
        string accessToken,
        string productHeader,
        string apiVersion, TimeSpan? requestTimeout = null)
    {
        _requestTimeout = requestTimeout ?? GitHubTransportOptions.DefaultRequestTimeout;
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _operationHandlerFactory = operationHandlerFactory ?? throw new ArgumentNullException(nameof(operationHandlerFactory));
        _accessToken = !string.IsNullOrWhiteSpace(accessToken)
            ? accessToken
            : throw new ArgumentException("The GitHub access token is required.", nameof(accessToken));
        _productHeader = !string.IsNullOrWhiteSpace(productHeader)
            ? productHeader
            : throw new ArgumentException("The GitHub product header is required.", nameof(productHeader));
        _apiVersion = !string.IsNullOrWhiteSpace(apiVersion)
            ? apiVersion
            : throw new ArgumentException("The GitHub API version is required.", nameof(apiVersion));
    }

    public Task<GitHubReadinessResult> GetReadinessAsync(
        GitHubReadinessRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        // The live Octokit readiness probe is intentionally deferred to the provider
        // contract / live-nightly drift path (AC 12). Fail loudly here so the
        // unimplemented seam cannot masquerade as a runtime transport failure that
        // would otherwise be mapped to unknown_provider_outcome / reconciliation.
        throw new NotImplementedException(
            "Live GitHub readiness probing is deferred to the provider contract/live-nightly path; "
            + "supply an IGitHubApiClient seam for offline scenarios.");
    }

    public async Task<GitHubRepositoryCreationResult> CreateRepositoryAsync(
        GitHubRepositoryCreationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (cancellationToken.IsCancellationRequested)
        {
            return GitHubRepositoryCreationResult.Failure(GitHubApiFailureCondition.CancellationBeforeDispatch);
        }

        if (!TryMapVisibility(request.Target.Visibility, out RepositoryVisibility visibility))
        {
            return GitHubRepositoryCreationResult.Failure(GitHubApiFailureCondition.ValidationFailure);
        }

        NewRepository repository = new(request.Target.RepositoryName)
        {
            AutoInit = false,
            Visibility = visibility,
        };

        try
        {
            Repository created = await _client.Repository.Create(request.Target.Owner, repository).ConfigureAwait(false);
            return TryCanonicalRepositoryId(created?.Id ?? 0, out string? canonicalRepositoryId)
                ? GitHubRepositoryCreationResult.Success(canonicalRepositoryId: canonicalRepositoryId)
                : GitHubRepositoryCreationResult.Failure(GitHubApiFailureCondition.AmbiguousMutationResponse);
        }
        catch (RepositoryExistsException)
        {
            return await ReconcileExistingRepositoryAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (RateLimitExceededException exception)
        {
            return GitHubRepositoryCreationResult.Failure(
                GitHubApiFailureCondition.PrimaryRateLimit,
                BoundedRetryAfter(exception.GetRetryAfterTimeSpan()));
        }
        catch (SecondaryRateLimitExceededException exception)
        {
            return GitHubRepositoryCreationResult.Failure(
                GitHubApiFailureCondition.SecondaryRateLimit,
                RetryAfter(exception.HttpResponse));
        }
        catch (AuthorizationException)
        {
            return GitHubRepositoryCreationResult.Failure(GitHubApiFailureCondition.AuthenticationRequired);
        }
        catch (ForbiddenException)
        {
            return GitHubRepositoryCreationResult.Failure(GitHubApiFailureCondition.PermissionInsufficient);
        }
        catch (NotFoundException)
        {
            return GitHubRepositoryCreationResult.Failure(GitHubApiFailureCondition.NotFoundOrHidden);
        }
        catch (ApiValidationException)
        {
            return GitHubRepositoryCreationResult.Failure(GitHubApiFailureCondition.ValidationFailure);
        }
        catch (ApiException exception)
        {
            return MapCreationApiFailure(exception);
        }
        catch (Exception exception) when (IsMalformedJsonException(exception))
        {
            return GitHubRepositoryCreationResult.Failure(GitHubApiFailureCondition.AmbiguousMutationResponse);
        }
        catch (OperationCanceledException)
        {
            return GitHubRepositoryCreationResult.Failure(GitHubApiFailureCondition.TimeoutDuringMutation);
        }
        catch (HttpRequestException exception) when (ProviderDestinationProhibitedException.IsDenial(exception))
        {
            return GitHubRepositoryCreationResult.Failure(GitHubApiFailureCondition.EndpointDestinationProhibited);
        }
        catch (HttpRequestException)
        {
            return GitHubRepositoryCreationResult.Failure(GitHubApiFailureCondition.UnexpectedTransportFailure);
        }
        catch (Exception)
        {
            return GitHubRepositoryCreationResult.Failure(GitHubApiFailureCondition.AmbiguousMutationResponse);
        }
    }

    public async Task<GitHubRepositoryBindingResult> ValidateRepositoryBindingAsync(
        GitHubRepositoryBindingRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (cancellationToken.IsCancellationRequested)
        {
            return GitHubRepositoryBindingResult.Failure(GitHubApiFailureCondition.CancellationBeforeDispatch);
        }

        GitHubBindingRepository? repository;
        try
        {
            repository = await ReadBindingRepositoryAsync(request.Target, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return GitHubRepositoryBindingResult.Failure(GitHubApiFailureCondition.CancellationBeforeDispatch);
        }
        catch (Exception exception)
        {
            return MapBindingObservationFailure(exception, GitHubApiFailureCondition.NotFoundOrHidden);
        }

        if (repository is null || !TryCanonicalRepositoryId(repository.Id, out string? canonicalRepositoryId))
        {
            return GitHubRepositoryBindingResult.Failure(GitHubApiFailureCondition.MalformedResponse);
        }

        if (!string.IsNullOrWhiteSpace(request.Target.ExpectedCanonicalRepositoryId)
            && !string.Equals(
                request.Target.ExpectedCanonicalRepositoryId,
                canonicalRepositoryId,
                StringComparison.Ordinal))
        {
            return GitHubRepositoryBindingResult.Failure(GitHubApiFailureCondition.RepositoryConflict);
        }

        GitHubApiFailureCondition availability = RepositoryAvailability(repository);
        if (availability != GitHubApiFailureCondition.None)
        {
            return GitHubRepositoryBindingResult.Failure(availability);
        }

        if (!string.Equals(repository.DefaultBranch, request.Target.DefaultBranch, StringComparison.Ordinal))
        {
            return GitHubRepositoryBindingResult.Failure(GitHubApiFailureCondition.DefaultBranchConflict);
        }

        // A repository whose visibility differs from the approved policy is not the intended target.
        if (!IsVisibilityCompatible(request.Target.Visibility, repository))
        {
            return GitHubRepositoryBindingResult.Failure(GitHubApiFailureCondition.RepositoryConflict);
        }

        RepositoryPermissions? permissions = repository.Permissions;
        if (request.Target.RequireContentsPermission && (permissions is null || !permissions.Pull))
        {
            return GitHubRepositoryBindingResult.Failure(GitHubApiFailureCondition.ContentsPermissionInsufficient);
        }

        if (request.Target.SelectedRefKind != ProviderRepositoryRefKind.Branch)
        {
            return GitHubRepositoryBindingResult.Failure(GitHubApiFailureCondition.UnsupportedRefOperation);
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return GitHubRepositoryBindingResult.Failure(GitHubApiFailureCondition.CancellationBeforeDispatch);
        }

        Branch branch;
        try
        {
            branch = await _client.Repository.Branch.Get(
                request.Target.Owner,
                request.Target.RepositoryName,
                request.Target.SelectedRef).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            return MapBindingObservationFailure(exception, GitHubApiFailureCondition.MissingBranchOrRef);
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return GitHubRepositoryBindingResult.Failure(GitHubApiFailureCondition.CancellationBeforeDispatch);
        }

        if (!string.Equals(branch.Name, request.Target.SelectedRef, StringComparison.Ordinal))
        {
            return GitHubRepositoryBindingResult.Failure(GitHubApiFailureCondition.MissingBranchOrRef);
        }

        if (request.Target.RequireAdministrationPermission && (permissions is null || !permissions.Admin))
        {
            return GitHubRepositoryBindingResult.Failure(GitHubApiFailureCondition.AdministrationPermissionInsufficient);
        }

        if (request.Target.RequireProtectedRef)
        {
            if (!branch.Protected)
            {
                return GitHubRepositoryBindingResult.Failure(GitHubApiFailureCondition.BranchProtectionConflict);
            }

            try
            {
                _ = await _client.Repository.Branch.GetBranchProtection(
                    request.Target.Owner,
                    request.Target.RepositoryName,
                    request.Target.SelectedRef).ConfigureAwait(false);
            }
            catch (RateLimitExceededException exception)
            {
                // RateLimitExceededException derives from ForbiddenException, so it must be caught
                // first or a transient limit is reported as a permanent permission failure.
                return GitHubRepositoryBindingResult.Failure(
                    GitHubApiFailureCondition.PrimaryRateLimit,
                    BoundedRetryAfter(exception.GetRetryAfterTimeSpan()));
            }
            catch (SecondaryRateLimitExceededException exception)
            {
                return GitHubRepositoryBindingResult.Failure(
                    GitHubApiFailureCondition.SecondaryRateLimit,
                    RetryAfter(exception.HttpResponse));
            }
            catch (AuthorizationException)
            {
                return GitHubRepositoryBindingResult.Failure(GitHubApiFailureCondition.AdministrationPermissionInsufficient);
            }
            catch (ForbiddenException)
            {
                return GitHubRepositoryBindingResult.Failure(GitHubApiFailureCondition.AdministrationPermissionInsufficient);
            }
            catch (NotFoundException)
            {
                return GitHubRepositoryBindingResult.Failure(GitHubApiFailureCondition.BranchProtectionConflict);
            }
            catch (Exception exception)
            {
                return MapBindingObservationFailure(exception, GitHubApiFailureCondition.BranchProtectionConflict);
            }
        }

        bool equivalentExisting = request.Target.EquivalentExistingAuthorized
            && !string.IsNullOrWhiteSpace(request.Target.ExpectedCanonicalRepositoryId)
            && string.Equals(
                request.Target.ExpectedCanonicalRepositoryId,
                canonicalRepositoryId,
                StringComparison.Ordinal);
        return GitHubRepositoryBindingResult.Success(equivalentExisting, canonicalRepositoryId);
    }

    public async Task<GitHubFileMutationResult> StageFileChangesAsync(
        GitHubFileMutationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (cancellationToken.IsCancellationRequested)
        {
            return GitHubFileMutationResult.Failure(GitHubApiFailureCondition.CancellationBeforeDispatch);
        }

        if (!IsCanonicalTarget(request.Target))
        {
            return GitHubFileMutationResult.Failure(GitHubApiFailureCondition.ValidationFailure);
        }

        if (!TrySnapshotFileChanges(
            request.Changes,
            out IReadOnlyList<ProviderResolvedFileChange> snapshot,
            out GitHubApiFailureCondition validationFailure))
        {
            return GitHubFileMutationResult.Failure(validationFailure);
        }

        request = request with { Changes = snapshot };

        bool mutationDispatched = false;
        if (!TryCreateOperationHttpClient(out HttpClient? operationHttpClient, out ProviderRateLimitingHandler? admission))
        {
            return GitHubFileMutationResult.Failure(GitHubApiFailureCondition.ServerUnavailable);
        }

        using HttpClient httpClient = operationHttpClient;
        // Three discovery reads, one blob per add/change, one tree write and its readback.
        int remaining = 2 + snapshot.Count(static change => change.Kind != ProviderFileChangeKind.Remove);
        if (admission is not null && remaining + 3 > admission.BurstLimit)
        {
            // A retry against an empty window cannot make this stage fit.
            return GitHubFileMutationResult.Failure(GitHubApiFailureCondition.ValidationFailure) with { AdmissionDenied = true };
        }

        try
        {
            using HttpResponseMessage refResponse = await SendAsync(
                httpClient,
                HttpMethod.Get,
                RefUri(request.Target),
                body: null,
                cancellationToken).ConfigureAwait(false);
            if (!refResponse.IsSuccessStatusCode)
            {
                return MapFileMutationRawFailure(
                    refResponse,
                    mutationDispatched: false,
                    GitHubApiFailureCondition.RefHeadConflict);
            }

            using JsonDocument? refDocument = await ReadJsonDocumentAsync(refResponse, cancellationToken).ConfigureAwait(false);
            if (!TryReadReference(refDocument, request.Target, out string? currentHeadSha))
            {
                return GitHubFileMutationResult.Failure(GitHubApiFailureCondition.MalformedResponse);
            }

            if (!string.Equals(currentHeadSha, request.Target.ExpectedHeadSha, StringComparison.Ordinal))
            {
                return GitHubFileMutationResult.Failure(GitHubApiFailureCondition.RefHeadConflict);
            }

            using HttpResponseMessage commitResponse = await SendAsync(
                httpClient,
                HttpMethod.Get,
                GitObjectUri(request.Target, "commits", request.Target.ExpectedHeadSha),
                body: null,
                cancellationToken).ConfigureAwait(false);
            if (!commitResponse.IsSuccessStatusCode)
            {
                return MapFileMutationRawFailure(
                    commitResponse,
                    mutationDispatched: false,
                    GitHubApiFailureCondition.RefHeadConflict);
            }

            using JsonDocument? commitDocument = await ReadJsonDocumentAsync(commitResponse, cancellationToken).ConfigureAwait(false);
            if (!TryReadCommitIdentity(
                commitDocument,
                request.Target.ExpectedHeadSha,
                expectedTreeSha: null,
                expectedParentSha: null,
                expectedMessage: null,
                out _,
                out string? baseTreeSha))
            {
                return GitHubFileMutationResult.Failure(GitHubApiFailureCondition.MalformedResponse);
            }

            using HttpResponseMessage baseTreeResponse = await SendAsync(
                httpClient,
                HttpMethod.Get,
                TreeUri(request.Target, baseTreeSha!, recursive: true),
                body: null,
                cancellationToken).ConfigureAwait(false);
            if (!baseTreeResponse.IsSuccessStatusCode)
            {
                return MapFileMutationRawFailure(
                    baseTreeResponse,
                    mutationDispatched: false,
                    GitHubApiFailureCondition.ContentPolicyViolation);
            }

            using JsonDocument? baseTreeDocument = await ReadJsonDocumentAsync(baseTreeResponse, cancellationToken, MaximumTreeResponseBytes).ConfigureAwait(false);
            Dictionary<string, GitHubTreeEntry>? baseEntries = await ReadTouchedTreeEntriesAsync(
                httpClient,
                request.Target,
                baseTreeSha!,
                baseTreeDocument,
                request.Changes.Select(static change => change.Path).ToArray(),
                cancellationToken).ConfigureAwait(false);
            if (baseEntries is null || !ValidatePathExistence(request.Changes, baseEntries))
            {
                return GitHubFileMutationResult.Failure(GitHubApiFailureCondition.ContentPolicyViolation);
            }

            if (!await request.ValidateReservationAsync(cancellationToken).ConfigureAwait(false))
            {
                return GitHubFileMutationResult.Failure(GitHubApiFailureCondition.ReservationInvalidated);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (admission is not null && !admission.TryReserve(remaining))
            {
                return GitHubFileMutationResult.Failure(GitHubApiFailureCondition.PrimaryRateLimit, TimeSpan.FromMinutes(1)) with { AdmissionDenied = true };
            }

            List<Dictionary<string, object?>> treeEntries = new(request.Changes.Count);

            foreach (ProviderResolvedFileChange change in request.Changes)
            {
                string? blobSha = null;
                if (change.Kind is ProviderFileChangeKind.Add or ProviderFileChangeKind.Change)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        return GitHubFileMutationResult.Failure(
                            mutationDispatched
                                ? GitHubApiFailureCondition.TimeoutDuringMutation
                                : GitHubApiFailureCondition.CancellationBeforeDispatch);
                    }

                    Dictionary<string, object?> blobBody = new(StringComparer.Ordinal)
                    {
                        ["content"] = Convert.ToBase64String(change.Content.Span),
                        ["encoding"] = "base64",
                    };
                    using HttpResponseMessage blobResponse = await SendMutationAsync(
                        httpClient,
                        HttpMethod.Post,
                        OperationUri(request.Target, "git/blobs"),
                        blobBody,
                        cancellationToken,
                        () => mutationDispatched = true).ConfigureAwait(false);
                    if (!blobResponse.IsSuccessStatusCode)
                    {
                        return MapFileMutationRawFailure(
                            blobResponse,
                            mutationDispatched,
                            GitHubApiFailureCondition.ContentPolicyViolation);
                    }

                    using JsonDocument? blobDocument = await ReadJsonDocumentAsync(blobResponse, cancellationToken).ConfigureAwait(false);
                    blobSha = TryReadString(blobDocument, "sha");
                    if (!IsCanonicalObjectId(blobSha))
                    {
                        return GitHubFileMutationResult.Failure(GitHubApiFailureCondition.AmbiguousMutationResponse);
                    }
                }

                treeEntries.Add(new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["path"] = change.Path,
                    ["mode"] = "100644",
                    ["type"] = "blob",
                    ["sha"] = blobSha,
                });
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return GitHubFileMutationResult.Failure(
                    mutationDispatched
                        ? GitHubApiFailureCondition.TimeoutDuringMutation
                        : GitHubApiFailureCondition.CancellationBeforeDispatch);
            }

            Dictionary<string, object?> treeBody = new(StringComparer.Ordinal)
            {
                ["base_tree"] = baseTreeSha,
                ["tree"] = treeEntries,
            };
            using HttpResponseMessage treeResponse = await SendMutationAsync(
                httpClient,
                HttpMethod.Post,
                OperationUri(request.Target, "git/trees"),
                treeBody,
                cancellationToken,
                () => mutationDispatched = true).ConfigureAwait(false);
            if (!treeResponse.IsSuccessStatusCode)
            {
                return MapFileMutationRawFailure(
                    treeResponse,
                    mutationDispatched,
                    GitHubApiFailureCondition.ContentPolicyViolation);
            }

            using JsonDocument? treeDocument = await ReadJsonDocumentAsync(treeResponse, cancellationToken).ConfigureAwait(false);
            string? treeSha = TryReadString(treeDocument, "sha");
            if (!IsCanonicalObjectId(treeSha))
            {
                return GitHubFileMutationResult.Failure(GitHubApiFailureCondition.AmbiguousMutationResponse);
            }

            using HttpResponseMessage resultingTreeResponse = await SendAsync(
                httpClient,
                HttpMethod.Get,
                TreeUri(request.Target, treeSha!, recursive: true),
                body: null,
                cancellationToken).ConfigureAwait(false);
            if (!resultingTreeResponse.IsSuccessStatusCode)
            {
                return GitHubFileMutationResult.Failure(GitHubApiFailureCondition.AmbiguousMutationResponse);
            }

            using JsonDocument? resultingTreeDocument = await ReadJsonDocumentAsync(
                resultingTreeResponse,
                cancellationToken,
                MaximumTreeResponseBytes).ConfigureAwait(false);
            Dictionary<string, GitHubTreeEntry>? resultingEntries = await ReadTouchedTreeEntriesAsync(
                httpClient,
                request.Target,
                treeSha!,
                resultingTreeDocument,
                request.Changes.Select(static change => change.Path).ToArray(),
                cancellationToken).ConfigureAwait(false);
            return resultingEntries is not null && ValidateResultingTree(request.Changes, treeEntries, resultingEntries)
                ? GitHubFileMutationResult.Success(treeSha!)
                : GitHubFileMutationResult.Failure(GitHubApiFailureCondition.AmbiguousMutationResponse);
        }
        catch (Exception exception)
        {
            return ProviderDestinationProhibitedException.IsDenial(exception)
                ? GitHubFileMutationResult.Failure(GitHubApiFailureCondition.EndpointDestinationProhibited) with
                {
                    PriorObjectWriteConfirmed = mutationDispatched,
                }
                : MapFileMutationFailure(exception, mutationDispatched, cancellationToken.IsCancellationRequested);
        }
    }

    public async Task<GitHubCommitResult> CommitAsync(
        GitHubCommitRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (cancellationToken.IsCancellationRequested)
        {
            return GitHubCommitResult.Failure(GitHubApiFailureCondition.CancellationBeforeDispatch);
        }

        if (!IsCanonicalTarget(request.Target)
            || !IsCanonicalObjectId(request.TreeSha)
            || string.IsNullOrWhiteSpace(request.CommitMessage)
            || request.CommitMessage.Length > 65536
            || !ProviderGitOperationResolvedTarget.IsCanonicalUnicode(request.CommitMessage)
            || request.CommitMessage.Contains('\0', StringComparison.Ordinal))
        {
            return GitHubCommitResult.Failure(GitHubApiFailureCondition.ValidationFailure);
        }

        bool mutationDispatched = false;
        bool refUpdateDispatched = false;
        string? createdCommitSha = null;
        if (!TryCreateOperationHttpClient(out HttpClient? operationHttpClient, out ProviderRateLimitingHandler? admission))
        {
            return GitHubCommitResult.Failure(GitHubApiFailureCondition.ServerUnavailable);
        }

        using HttpClient httpClient = operationHttpClient;
        // One head-ref read, commit write, commit readback, ref update, and confirmation read.
        const int postDiscoveryCalls = 4;
        if (admission is not null && postDiscoveryCalls + 1 > admission.BurstLimit)
        {
            // A retry against an empty window cannot make this commit sequence fit.
            return GitHubCommitResult.Failure(GitHubApiFailureCondition.ValidationFailure) with { AdmissionDenied = true };
        }

        try
        {
            using HttpResponseMessage refResponse = await SendAsync(
                httpClient,
                HttpMethod.Get,
                RefUri(request.Target),
                body: null,
                cancellationToken).ConfigureAwait(false);
            if (!refResponse.IsSuccessStatusCode)
            {
                return MapCommitRawFailure(
                    refResponse,
                    mutationDispatched: false,
                    GitHubApiFailureCondition.RefHeadConflict);
            }

            using JsonDocument? refDocument = await ReadJsonDocumentAsync(refResponse, cancellationToken).ConfigureAwait(false);
            if (!TryReadReference(refDocument, request.Target, out string? currentHeadSha))
            {
                return GitHubCommitResult.Failure(GitHubApiFailureCondition.MalformedResponse);
            }

            if (!string.Equals(currentHeadSha, request.Target.ExpectedHeadSha, StringComparison.Ordinal))
            {
                return GitHubCommitResult.Failure(GitHubApiFailureCondition.RefHeadConflict);
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return GitHubCommitResult.Failure(GitHubApiFailureCondition.CancellationBeforeDispatch);
            }

            if (!await request.ValidateReservationAsync(cancellationToken).ConfigureAwait(false))
            {
                return GitHubCommitResult.Failure(GitHubApiFailureCondition.ReservationInvalidated);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (admission is not null && !admission.TryReserve(postDiscoveryCalls))
            {
                return GitHubCommitResult.Failure(GitHubApiFailureCondition.PrimaryRateLimit, TimeSpan.FromMinutes(1)) with { AdmissionDenied = true };
            }

            Dictionary<string, object?> commitBody = new(StringComparer.Ordinal)
            {
                ["message"] = request.CommitMessage,
                ["tree"] = request.TreeSha,
                ["parents"] = new[] { request.Target.ExpectedHeadSha },
            };
            using HttpResponseMessage commitResponse = await SendMutationAsync(
                httpClient,
                HttpMethod.Post,
                OperationUri(request.Target, "git/commits"),
                commitBody,
                cancellationToken,
                () => mutationDispatched = true).ConfigureAwait(false);
            if (!commitResponse.IsSuccessStatusCode)
            {
                return MapCommitRawFailure(
                    commitResponse,
                    mutationDispatched,
                    GitHubApiFailureCondition.ValidationFailure);
            }

            using JsonDocument? commitDocument = await ReadJsonDocumentAsync(commitResponse, cancellationToken).ConfigureAwait(false);
            createdCommitSha = TryReadString(commitDocument, "sha");
            if (!IsCanonicalObjectId(createdCommitSha)
                || string.Equals(createdCommitSha, request.Target.ExpectedHeadSha, StringComparison.Ordinal))
            {
                return GitHubCommitResult.Failure(
                    GitHubApiFailureCondition.AmbiguousMutationResponse,
                    createdCommitSha: IsCanonicalObjectId(createdCommitSha)
                        && !string.Equals(createdCommitSha, request.Target.ExpectedHeadSha, StringComparison.Ordinal)
                            ? createdCommitSha
                            : null);
            }

            using HttpResponseMessage commitReadBackResponse = await SendAsync(
                httpClient,
                HttpMethod.Get,
                GitObjectUri(request.Target, "commits", createdCommitSha!),
                body: null,
                cancellationToken).ConfigureAwait(false);
            if (!commitReadBackResponse.IsSuccessStatusCode)
            {
                return GitHubCommitResult.Failure(GitHubApiFailureCondition.AmbiguousMutationResponse, createdCommitSha: createdCommitSha);
            }

            using JsonDocument? commitReadBackDocument = await ReadJsonDocumentAsync(commitReadBackResponse, cancellationToken).ConfigureAwait(false);
            if (!TryReadCommitIdentity(
                commitReadBackDocument,
                createdCommitSha,
                request.TreeSha,
                request.Target.ExpectedHeadSha,
                request.CommitMessage,
                out _,
                out _))
            {
                return GitHubCommitResult.Failure(GitHubApiFailureCondition.AmbiguousMutationResponse, createdCommitSha: createdCommitSha);
            }

            if (!await request.RecordCreatedCommitAsync(createdCommitSha!).ConfigureAwait(false))
            {
                return GitHubCommitResult.Failure(GitHubApiFailureCondition.OutcomeRecordingFailed, createdCommitSha: createdCommitSha);
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return GitHubCommitResult.Failure(GitHubApiFailureCondition.TimeoutDuringMutation);
            }

            Dictionary<string, object?> updateBody = new(StringComparer.Ordinal)
            {
                ["sha"] = createdCommitSha,
                ["force"] = false,
            };
            using HttpResponseMessage updateResponse = await SendMutationAsync(
                httpClient,
                HttpMethod.Patch,
                RefUri(request.Target),
                updateBody,
                cancellationToken,
                () =>
                {
                    mutationDispatched = true;
                    refUpdateDispatched = true;
                }).ConfigureAwait(false);
            if (!updateResponse.IsSuccessStatusCode)
            {
                GitHubApiFailureCondition condition = MapRawResponse(
                    updateResponse,
                    mutationDispatched: true,
                    GitHubApiFailureCondition.BranchProtectionConflict);
                return GitHubCommitResult.Failure(condition, RetryAfter(updateResponse), createdCommitSha);
            }

            using HttpResponseMessage confirmationResponse = await SendAsync(
                httpClient,
                HttpMethod.Get,
                RefUri(request.Target),
                body: null,
                cancellationToken).ConfigureAwait(false);
            if (!confirmationResponse.IsSuccessStatusCode)
            {
                return GitHubCommitResult.Failure(GitHubApiFailureCondition.TimeoutDuringMutation, createdCommitSha: createdCommitSha);
            }

            using JsonDocument? confirmationDocument = await ReadJsonDocumentAsync(confirmationResponse, cancellationToken).ConfigureAwait(false);
            return TryReadReference(confirmationDocument, request.Target, out string? updatedSha)
                && string.Equals(updatedSha, createdCommitSha, StringComparison.Ordinal)
                    ? GitHubCommitResult.Success(createdCommitSha!)
                    : GitHubCommitResult.Failure(GitHubApiFailureCondition.AmbiguousMutationResponse, createdCommitSha: createdCommitSha);
        }
        catch (Exception exception)
        {
            GitHubCommitResult mapped = refUpdateDispatched && ProviderDestinationProhibitedException.IsDenial(exception)
                ? GitHubCommitResult.Failure(GitHubApiFailureCondition.AmbiguousMutationResponse)
                : MapCommitFailure(exception, mutationDispatched, refUpdateDispatched, cancellationToken.IsCancellationRequested);
            return mapped.IsSuccess || createdCommitSha is null
                ? mapped
                : mapped with { CreatedCommitSha = createdCommitSha };
        }
    }

    public async Task<GitHubOperationStatusResult> GetOperationStatusAsync(
        GitHubOperationStatusRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (cancellationToken.IsCancellationRequested)
        {
            return GitHubOperationStatusResult.Failure(GitHubApiFailureCondition.CancellationBeforeDispatch);
        }

        if (!IsCanonicalTarget(request.Target)
            || !IsCanonicalObjectId(request.IntendedCommitSha)
            || string.Equals(request.IntendedCommitSha, request.Target.ExpectedHeadSha, StringComparison.Ordinal))
        {
            return GitHubOperationStatusResult.Failure(GitHubApiFailureCondition.ValidationFailure);
        }

        if (!TryCreateOperationHttpClient(out HttpClient? operationHttpClient))
        {
            return GitHubOperationStatusResult.Failure(GitHubApiFailureCondition.ServerUnavailable);
        }

        using HttpClient httpClient = operationHttpClient;
        try
        {
            string? observedFullRef;
            string? observedObjectType;
            string? observedSha;
            bool missingRef = false;
            using (HttpResponseMessage response = await SendAsync(
                httpClient,
                HttpMethod.Get,
                RefUri(request.Target),
                body: null,
                cancellationToken).ConfigureAwait(false))
            {
                if (!response.IsSuccessStatusCode)
                {
                    if (response.StatusCode == HttpStatusCode.NotFound)
                    {
                        missingRef = true;
                        observedFullRef = null;
                        observedObjectType = null;
                        observedSha = null;
                    }
                    else
                    {
                        return GitHubOperationStatusResult.Failure(MapRawResponse(
                            response,
                            mutationDispatched: false,
                            GitHubApiFailureCondition.ValidationFailure), RetryAfter(response));
                    }
                }
                else
                {
                    using JsonDocument? document = await ReadJsonDocumentAsync(response, cancellationToken).ConfigureAwait(false);
                    if (!TryReadReferenceEvidence(document, out observedFullRef, out observedObjectType, out observedSha))
                    {
                        return GitHubOperationStatusResult.Failure(GitHubApiFailureCondition.MalformedResponse);
                    }
                }
            }

            if (missingRef)
            {
                return await DisambiguateMissingRefAsync(httpClient, request.Target, cancellationToken).ConfigureAwait(false);
            }

            if (!string.Equals(observedFullRef, request.Target.FullRef, StringComparison.Ordinal)
                || !string.Equals(observedObjectType, "commit", StringComparison.Ordinal)
                || !IsCanonicalObjectId(observedSha))
            {
                return GitHubOperationStatusResult.Conflicting(observedSha, observedFullRef, observedObjectType);
            }

            ProviderOperationStatusKind status = string.Equals(
                observedSha,
                request.IntendedCommitSha,
                StringComparison.Ordinal)
                    ? ProviderOperationStatusKind.Confirmed
                    : string.Equals(
                        observedSha,
                        request.Target.ExpectedHeadSha,
                        StringComparison.Ordinal)
                            ? ProviderOperationStatusKind.NotApplied
                            : ProviderOperationStatusKind.Conflicting;
            return GitHubOperationStatusResult.Observed(status, observedSha!, observedFullRef!, observedObjectType!);
        }
        catch (Exception exception)
        {
            return MapStatusObservationFailure(exception);
        }
    }

    private async Task<GitHubRepositoryCreationResult> ReconcileExistingRepositoryAsync(
        GitHubRepositoryCreationRequest request,
        CancellationToken cancellationToken)
    {
        // The create attempt was already dispatched, so a cancelled reconciliation leaves an
        // unproven mutation. Report it as such rather than as a conflict.
        if (cancellationToken.IsCancellationRequested)
        {
            return GitHubRepositoryCreationResult.Failure(GitHubApiFailureCondition.AmbiguousMutationResponse);
        }

        try
        {
            GitHubBindingRepository? existing = await ReadBindingRepositoryAsync(request.Target, cancellationToken).ConfigureAwait(false);
            if (existing is null || !TryCanonicalRepositoryId(existing.Id, out string? canonicalRepositoryId))
            {
                return GitHubRepositoryCreationResult.Failure(GitHubApiFailureCondition.MalformedResponse);
            }

            GitHubApiFailureCondition availability = RepositoryAvailability(existing);
            if (availability != GitHubApiFailureCondition.None)
            {
                return GitHubRepositoryCreationResult.Failure(availability);
            }

            return request.Target.EquivalentExistingAuthorized
                && !string.IsNullOrWhiteSpace(request.Target.ExpectedCanonicalRepositoryId)
                && string.Equals(
                    request.Target.ExpectedCanonicalRepositoryId,
                    canonicalRepositoryId,
                    StringComparison.Ordinal)
                ? GitHubRepositoryCreationResult.Success(
                    equivalentExisting: true,
                    canonicalRepositoryId: canonicalRepositoryId)
                : GitHubRepositoryCreationResult.Failure(GitHubApiFailureCondition.RepositoryConflict);
        }
        catch (RateLimitExceededException exception)
        {
            return GitHubRepositoryCreationResult.Failure(
                GitHubApiFailureCondition.PrimaryRateLimit,
                BoundedRetryAfter(exception.GetRetryAfterTimeSpan()));
        }
        catch (SecondaryRateLimitExceededException exception)
        {
            return GitHubRepositoryCreationResult.Failure(
                GitHubApiFailureCondition.SecondaryRateLimit,
                RetryAfter(exception.HttpResponse));
        }
        catch (AuthorizationException)
        {
            return GitHubRepositoryCreationResult.Failure(GitHubApiFailureCondition.AuthenticationRequired);
        }
        catch (ForbiddenException)
        {
            return GitHubRepositoryCreationResult.Failure(GitHubApiFailureCondition.PermissionInsufficient);
        }
        catch (NotFoundException)
        {
            return GitHubRepositoryCreationResult.Failure(GitHubApiFailureCondition.NotFoundOrHidden);
        }
        catch (ApiException exception)
        {
            return MapCreationApiFailure(exception);
        }
        catch (Exception exception) when (IsMalformedJsonException(exception))
        {
            return GitHubRepositoryCreationResult.Failure(GitHubApiFailureCondition.MalformedResponse);
        }
        catch (OperationCanceledException)
        {
            return GitHubRepositoryCreationResult.Failure(GitHubApiFailureCondition.TimeoutDuringMutation);
        }
        catch (HttpRequestException exception) when (ProviderDestinationProhibitedException.IsDenial(exception))
        {
            return GitHubRepositoryCreationResult.Failure(GitHubApiFailureCondition.EndpointDestinationProhibited);
        }
        catch (HttpRequestException)
        {
            return GitHubRepositoryCreationResult.Failure(GitHubApiFailureCondition.UnexpectedTransportFailure);
        }
        catch (Exception)
        {
            return GitHubRepositoryCreationResult.Failure(GitHubApiFailureCondition.UnexpectedTransportFailure);
        }
    }

    private static GitHubRepositoryCreationResult MapCreationApiFailure(ApiException exception)
        => exception.StatusCode switch
        {
            HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity =>
                GitHubRepositoryCreationResult.Failure(GitHubApiFailureCondition.ValidationFailure),
            HttpStatusCode.Unauthorized =>
                GitHubRepositoryCreationResult.Failure(GitHubApiFailureCondition.AuthenticationRequired),
            HttpStatusCode.Forbidden =>
                GitHubRepositoryCreationResult.Failure(GitHubApiFailureCondition.PermissionInsufficient),
            HttpStatusCode.NotFound =>
                GitHubRepositoryCreationResult.Failure(GitHubApiFailureCondition.NotFoundOrHidden),
            HttpStatusCode.Conflict =>
                GitHubRepositoryCreationResult.Failure(GitHubApiFailureCondition.RepositoryConflict),
            HttpStatusCode.TooManyRequests => MapCreationRateLimit(exception.HttpResponse),
            >= HttpStatusCode.OK and < HttpStatusCode.MultipleChoices =>
                GitHubRepositoryCreationResult.Failure(GitHubApiFailureCondition.AmbiguousMutationResponse),
            >= HttpStatusCode.InternalServerError =>
                GitHubRepositoryCreationResult.Failure(GitHubApiFailureCondition.ServerUnavailable),
            _ => GitHubRepositoryCreationResult.Failure(GitHubApiFailureCondition.UnexpectedTransportFailure),
        };

    private HttpClient CreateOperationHttpClient(out ProviderRateLimitingHandler? admission)
    {
        HttpMessageHandler handler = _operationHandlerFactory();
        admission = handler as ProviderRateLimitingHandler;
        HttpClient client = new(handler, disposeHandler: true)
        {
            Timeout = _requestTimeout,
            MaxResponseContentBufferSize = 1_048_576,
        };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);
        client.DefaultRequestHeaders.UserAgent.ParseAdd(_productHeader);
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-GitHub-Api-Version", _apiVersion);
        return client;
    }

    private bool TryCreateOperationHttpClient([NotNullWhen(true)] out HttpClient? client)
        => TryCreateOperationHttpClient(out client, out _);

    private bool TryCreateOperationHttpClient([NotNullWhen(true)] out HttpClient? client, out ProviderRateLimitingHandler? admission)
    {
        admission = null;
        try
        {
            client = CreateOperationHttpClient(out admission);
            return true;
        }
        catch (Exception)
        {
            client = null;
            return false;
        }
    }

    private static Uri OperationUri(ProviderGitOperationResolvedTarget target, string suffix)
    {
        string owner = Uri.EscapeDataString(target.Owner);
        string repository = Uri.EscapeDataString(target.RepositoryName);
        return new Uri($"https://api.github.com/repos/{owner}/{repository}/{suffix}", UriKind.Absolute);
    }

    private static Uri RepositoryUri(ProviderGitOperationResolvedTarget target)
    {
        string owner = Uri.EscapeDataString(target.Owner);
        string repository = Uri.EscapeDataString(target.RepositoryName);
        return new Uri($"https://api.github.com/repos/{owner}/{repository}", UriKind.Absolute);
    }

    private static Uri RefUri(ProviderGitOperationResolvedTarget target)
        => OperationUri(target, $"git/refs/{Uri.EscapeDataString(target.RefName)}");

    private static Uri GitObjectUri(ProviderGitOperationResolvedTarget target, string objectKind, string objectId)
        => OperationUri(target, $"git/{objectKind}/{Uri.EscapeDataString(objectId)}");

    private static Uri TreeUri(ProviderGitOperationResolvedTarget target, string treeSha, bool recursive)
        => OperationUri(
            target,
            recursive
                ? $"git/trees/{Uri.EscapeDataString(treeSha)}?recursive=1"
                : $"git/trees/{Uri.EscapeDataString(treeSha)}");

    private static async Task<GitHubOperationStatusResult> DisambiguateMissingRefAsync(
        HttpClient httpClient,
        ProviderGitOperationResolvedTarget target,
        CancellationToken cancellationToken)
    {
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(MaximumTreeElapsed);
        using HttpResponseMessage repositoryResponse = await SendAsync(
            httpClient,
            HttpMethod.Get,
            RepositoryUri(target),
            body: null,
            timeout.Token).ConfigureAwait(false);
        return repositoryResponse.IsSuccessStatusCode
            ? GitHubOperationStatusResult.Conflicting(
                observedSha: null,
                observedFullRef: target.FullRef,
                observedObjectType: null)
            : GitHubOperationStatusResult.Failure(
                MapRawResponse(repositoryResponse, mutationDispatched: false, GitHubApiFailureCondition.ValidationFailure),
                RetryAfter(repositoryResponse));
    }

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        HttpMethod method,
        Uri uri,
        object? body,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using HttpRequestMessage request = new(method, uri);
        if (body is not null)
        {
            request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(client.Timeout);
        HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
        try
        {
            if (response.IsSuccessStatusCode)
            {
                int limit = method == HttpMethod.Get && uri.AbsolutePath.Contains("/git/trees/", StringComparison.Ordinal)
                    ? MaximumTreeResponseBytes : MaximumFileBytes;
                await response.Content.LoadIntoBufferAsync(limit, deadline.Token).ConfigureAwait(false);
            }

            return response;
        }
        catch (HttpRequestException ex) when (ex.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded)
        {
            response.Dispose();
            throw new GitHubResponseLimitExceededException();
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    private static async Task<HttpResponseMessage> SendMutationAsync(
        HttpClient client,
        HttpMethod method,
        Uri uri,
        object body,
        CancellationToken callerCancellationToken,
        Action markDispatched)
    {
        callerCancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(markDispatched);
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(callerCancellationToken);
        timeout.CancelAfter(MaximumMutationRequestElapsed);
        bool denied = false;
        try
        {
            HttpResponseMessage response = await SendAsync(client, method, uri, body, timeout.Token).ConfigureAwait(false);
            denied = ProviderRateLimitingHandler.IsLocalDenial(response);
            return response;
        }
        catch (Exception exception) when (ProviderDestinationProhibitedException.IsDenial(exception))
        {
            denied = true;
            throw;
        }
        finally
        {
            if (!denied)
            {
                markDispatched();
            }
        }
    }

    private static async Task<JsonDocument?> ReadJsonDocumentAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken,
        int maximumResponseBytes = 1024 * 1024)
    {
        if (response.Content.Headers.ContentLength is { } contentLength && contentLength > maximumResponseBytes)
        {
            throw new GitHubResponseLimitExceededException();
        }

        try
        {
            using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using MemoryStream buffer = new();
            byte[] chunk = new byte[8192];
            int total = 0;
            while (true)
            {
                int read = await stream.ReadAsync(chunk.AsMemory(), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                total += read;
                if (total > maximumResponseBytes)
                {
                    throw new GitHubResponseLimitExceededException();
                }

                buffer.Write(chunk, 0, read);
            }

            buffer.Position = 0;
            return await JsonDocument.ParseAsync(buffer, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool TryReadReference(
        JsonDocument? document,
        ProviderGitOperationResolvedTarget target,
        out string? sha)
    {
        sha = null;
        if (document is null
            || !document.RootElement.TryGetProperty("ref", out JsonElement refElement)
            || refElement.ValueKind != JsonValueKind.String
            || !string.Equals(refElement.GetString(), $"refs/{target.RefName}", StringComparison.Ordinal)
            || !document.RootElement.TryGetProperty("object", out JsonElement objectElement)
            || !objectElement.TryGetProperty("type", out JsonElement typeElement)
            || typeElement.ValueKind != JsonValueKind.String
            || !string.Equals(typeElement.GetString(), "commit", StringComparison.Ordinal)
            || !objectElement.TryGetProperty("sha", out JsonElement shaElement)
            || shaElement.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        sha = shaElement.GetString();
        return IsCanonicalObjectId(sha);
    }

    private static bool TryReadReferenceEvidence(
        JsonDocument? document,
        out string? fullRef,
        out string? objectType,
        out string? sha)
    {
        fullRef = null;
        objectType = null;
        sha = null;
        if (document is null
            || !document.RootElement.TryGetProperty("ref", out JsonElement refElement)
            || refElement.ValueKind != JsonValueKind.String
            || !document.RootElement.TryGetProperty("object", out JsonElement objectElement)
            || !objectElement.TryGetProperty("type", out JsonElement typeElement)
            || typeElement.ValueKind != JsonValueKind.String
            || !objectElement.TryGetProperty("sha", out JsonElement shaElement)
            || shaElement.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        fullRef = refElement.GetString();
        objectType = typeElement.GetString();
        sha = shaElement.GetString();
        return !string.IsNullOrWhiteSpace(fullRef)
            && !string.IsNullOrWhiteSpace(objectType)
            && !string.IsNullOrWhiteSpace(sha);
    }

    private static bool TryReadCommitIdentity(
        JsonDocument? document,
        string? expectedCommitSha,
        string? expectedTreeSha,
        string? expectedParentSha,
        string? expectedMessage,
        out string? commitSha,
        out string? treeSha)
    {
        commitSha = TryReadString(document, "sha");
        treeSha = null;
        if (!IsCanonicalObjectId(commitSha)
            || (expectedCommitSha is not null
                && !string.Equals(commitSha, expectedCommitSha, StringComparison.Ordinal))
            || document is null
            || !document.RootElement.TryGetProperty("tree", out JsonElement treeElement)
            || !treeElement.TryGetProperty("sha", out JsonElement treeShaElement)
            || treeShaElement.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        treeSha = treeShaElement.GetString();
        if (!IsCanonicalObjectId(treeSha)
            || (expectedTreeSha is not null
                && !string.Equals(treeSha, expectedTreeSha, StringComparison.Ordinal)))
        {
            return false;
        }

        if (expectedParentSha is null)
        {
            return expectedMessage is null || HasExpectedMessage(document, expectedMessage);
        }

        return (expectedMessage is null || HasExpectedMessage(document, expectedMessage))
            && document.RootElement.TryGetProperty("parents", out JsonElement parents)
            && parents.ValueKind == JsonValueKind.Array
            && parents.GetArrayLength() == 1
            && parents[0].TryGetProperty("sha", out JsonElement parentSha)
            && parentSha.ValueKind == JsonValueKind.String
            && string.Equals(parentSha.GetString(), expectedParentSha, StringComparison.Ordinal);
    }

    private static bool HasExpectedMessage(JsonDocument document, string expectedMessage)
        => document.RootElement.TryGetProperty("message", out JsonElement message)
            && message.ValueKind == JsonValueKind.String
            && string.Equals(message.GetString(), expectedMessage, StringComparison.Ordinal);

    private static string? TryReadString(JsonDocument? document, string propertyName)
        => document is not null
            && document.RootElement.TryGetProperty(propertyName, out JsonElement element)
            && element.ValueKind == JsonValueKind.String
                ? element.GetString()
                : null;

    private static async Task<Dictionary<string, GitHubTreeEntry>?> ReadTouchedTreeEntriesAsync(
        HttpClient httpClient,
        ProviderGitOperationResolvedTarget target,
        string expectedTreeSha,
        JsonDocument? recursiveDocument,
        IReadOnlyList<string> touchedPaths,
        CancellationToken cancellationToken)
    {
        if (!TryReadTree(recursiveDocument, expectedTreeSha, int.MaxValue, out Dictionary<string, GitHubTreeEntry>? entries, out bool truncated))
        {
            throw new GitHubTreeObservationException(GitHubApiFailureCondition.MalformedResponse);
        }

        if (!truncated)
        {
            return entries;
        }

        Dictionary<string, GitHubTreeEntry> result = new(StringComparer.Ordinal);
        Queue<(string Prefix, string TreeSha, int Depth)> pending = new();
        pending.Enqueue((string.Empty, expectedTreeSha, 0));
        int requests = 0;
        Stopwatch elapsed = Stopwatch.StartNew();
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(MaximumTreeElapsed);
        try
        {
            while (pending.Count > 0)
            {
                if (++requests > MaximumTreeRequests)
                {
                    throw new GitHubTreeObservationException(GitHubApiFailureCondition.ResponseLimitExceeded);
                }

                if (elapsed.Elapsed > MaximumTreeElapsed)
                {
                    throw new GitHubTreeObservationException(GitHubApiFailureCondition.TimeoutDuringObservation);
                }

                (string prefix, string treeSha, int depth) = pending.Dequeue();
                if (depth > MaximumTreeDepth)
                {
                    throw new GitHubTreeObservationException(GitHubApiFailureCondition.ResponseLimitExceeded);
                }

                using HttpResponseMessage response = await SendAsync(
                    httpClient,
                    HttpMethod.Get,
                    TreeUri(target, treeSha, recursive: false),
                    body: null,
                    timeout.Token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    bool localDenial = ProviderRateLimitingHandler.IsLocalDenial(response);
                    throw new GitHubTreeObservationException(
                        localDenial
                            ? GitHubApiFailureCondition.PrimaryRateLimit
                            : MapRawResponse(response, mutationDispatched: false, GitHubApiFailureCondition.ContentPolicyViolation),
                        RetryAfter(response),
                        localDenial);
                }

                using JsonDocument? document = await ReadJsonDocumentAsync(
                    response,
                    timeout.Token,
                    MaximumTreeResponseBytes).ConfigureAwait(false);
                if (TryGetTreeEntryCount(document, out int entryCount) && entryCount > MaximumTreeEntries)
                {
                    throw new GitHubTreeObservationException(GitHubApiFailureCondition.ResponseLimitExceeded);
                }

                if (!TryReadTree(document, treeSha, MaximumTreeEntries, out Dictionary<string, GitHubTreeEntry>? localEntries, out bool localTruncated)
                    || localTruncated)
                {
                    throw new GitHubTreeObservationException(GitHubApiFailureCondition.MalformedResponse);
                }

                foreach (GitHubTreeEntry localEntry in localEntries.Values)
                {
                    if (localEntry.Path.Contains('/', StringComparison.Ordinal))
                    {
                        throw new GitHubTreeObservationException(GitHubApiFailureCondition.MalformedResponse);
                    }

                    string fullPath = prefix.Length == 0 ? localEntry.Path : $"{prefix}/{localEntry.Path}";
                    GitHubTreeEntry fullEntry = localEntry with { Path = fullPath };
                    if (!result.TryAdd(fullPath, fullEntry))
                    {
                        throw new GitHubTreeObservationException(GitHubApiFailureCondition.MalformedResponse);
                    }

                    if (touchedPaths.Any(path => path.StartsWith(fullPath + "/", StringComparison.Ordinal)))
                    {
                        if (!string.Equals(localEntry.Type, "tree", StringComparison.Ordinal)
                            || !string.Equals(localEntry.Mode, "040000", StringComparison.Ordinal))
                        {
                            throw new GitHubTreeObservationException(GitHubApiFailureCondition.MalformedResponse);
                        }

                        pending.Enqueue((fullPath, localEntry.Sha, depth + 1));
                    }
                }

                if (elapsed.Elapsed > MaximumTreeElapsed)
                {
                    throw new GitHubTreeObservationException(GitHubApiFailureCondition.TimeoutDuringObservation);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw new GitHubTreeObservationException(GitHubApiFailureCondition.TimeoutDuringObservation);
        }

        return result;
    }

    private static bool TryGetTreeEntryCount(JsonDocument? document, out int entryCount)
    {
        entryCount = 0;
        if (document is null
            || !document.RootElement.TryGetProperty("tree", out JsonElement tree)
            || tree.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        entryCount = tree.GetArrayLength();
        return true;
    }

    private static bool TryReadTree(
        JsonDocument? document,
        string expectedTreeSha,
        int maximumEntries,
        out Dictionary<string, GitHubTreeEntry> entries,
        out bool truncated)
    {
        entries = new Dictionary<string, GitHubTreeEntry>(StringComparer.Ordinal);
        truncated = false;
        if (document is null
            || !string.Equals(TryReadString(document, "sha"), expectedTreeSha, StringComparison.Ordinal)
            || !document.RootElement.TryGetProperty("truncated", out JsonElement truncatedElement)
            || truncatedElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
            || !document.RootElement.TryGetProperty("tree", out JsonElement tree)
            || tree.ValueKind != JsonValueKind.Array
            || tree.GetArrayLength() > maximumEntries)
        {
            return false;
        }

        truncated = truncatedElement.GetBoolean();
        foreach (JsonElement entry in tree.EnumerateArray())
        {
            if (!TryReadTreeEntry(entry, out GitHubTreeEntry? parsed)
                || parsed is null
                || !entries.TryAdd(parsed.Path, parsed))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryReadTreeEntry(JsonElement entry, out GitHubTreeEntry? parsed)
    {
        parsed = null;
        if (!entry.TryGetProperty("path", out JsonElement pathElement)
            || pathElement.ValueKind != JsonValueKind.String
            || !entry.TryGetProperty("mode", out JsonElement modeElement)
            || modeElement.ValueKind != JsonValueKind.String
            || !entry.TryGetProperty("type", out JsonElement typeElement)
            || typeElement.ValueKind != JsonValueKind.String
            || !entry.TryGetProperty("sha", out JsonElement shaElement)
            || shaElement.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        string? path = pathElement.GetString();
        string? mode = modeElement.GetString();
        string? type = typeElement.GetString();
        string? sha = shaElement.GetString();
        if (!IsSafeProviderTreePath(path)
            || mode is not { Length: > 0 and <= 8 }
            || type is not ("blob" or "tree" or "commit")
            || !IsCanonicalObjectId(sha))
        {
            return false;
        }

        parsed = new GitHubTreeEntry(path!, mode, type, sha!);
        return true;
    }

    private static bool ValidatePathExistence(
        IReadOnlyList<ProviderResolvedFileChange> changes,
        IReadOnlyDictionary<string, GitHubTreeEntry> existingEntries)
        => changes.All(change => HasValidTouchedAncestors(change.Path, existingEntries)
            && change.Kind switch
            {
                ProviderFileChangeKind.Add => !existingEntries.ContainsKey(change.Path),
                ProviderFileChangeKind.Change or ProviderFileChangeKind.Remove => existingEntries.TryGetValue(change.Path, out GitHubTreeEntry? entry)
                    && string.Equals(entry.Type, "blob", StringComparison.Ordinal)
                    && string.Equals(entry.Mode, "100644", StringComparison.Ordinal),
                _ => false,
            });

    private static bool HasValidTouchedAncestors(
        string path,
        IReadOnlyDictionary<string, GitHubTreeEntry> existingEntries)
    {
        int separator = path.IndexOf('/', StringComparison.Ordinal);
        while (separator > 0)
        {
            string ancestor = path[..separator];
            if (existingEntries.TryGetValue(ancestor, out GitHubTreeEntry? entry)
                && (!string.Equals(entry.Type, "tree", StringComparison.Ordinal)
                    || !string.Equals(entry.Mode, "040000", StringComparison.Ordinal)))
            {
                return false;
            }

            separator = path.IndexOf('/', separator + 1);
        }

        return true;
    }

    private static bool ValidateResultingTree(
        IReadOnlyList<ProviderResolvedFileChange> changes,
        IReadOnlyList<Dictionary<string, object?>> intendedEntries,
        IReadOnlyDictionary<string, GitHubTreeEntry> resultingEntries)
    {
        for (int index = 0; index < changes.Count; index++)
        {
            ProviderResolvedFileChange change = changes[index];
            if (change.Kind == ProviderFileChangeKind.Remove)
            {
                if (resultingEntries.ContainsKey(change.Path))
                {
                    return false;
                }

                continue;
            }

            string? expectedBlobSha = intendedEntries[index]["sha"] as string;
            if (!IsCanonicalObjectId(expectedBlobSha)
                || !resultingEntries.TryGetValue(change.Path, out GitHubTreeEntry? entry)
                || !string.Equals(entry.Type, "blob", StringComparison.Ordinal)
                || !string.Equals(entry.Mode, "100644", StringComparison.Ordinal)
                || !string.Equals(entry.Sha, expectedBlobSha, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static GitHubFileMutationResult MapFileMutationRawFailure(
        HttpResponseMessage response,
        bool mutationDispatched,
        GitHubApiFailureCondition validationCondition)
        => !mutationDispatched && ProviderRateLimitingHandler.IsLocalDenial(response)
            ? GitHubFileMutationResult.Failure(GitHubApiFailureCondition.PrimaryRateLimit, RetryAfter(response)) with
            {
                AdmissionDenied = true,
            }
            : GitHubFileMutationResult.Failure(
                MapRawResponse(response, mutationDispatched, validationCondition),
                RetryAfter(response));

    private static GitHubCommitResult MapCommitRawFailure(
        HttpResponseMessage response,
        bool mutationDispatched,
        GitHubApiFailureCondition validationCondition)
        => !mutationDispatched && ProviderRateLimitingHandler.IsLocalDenial(response)
            ? GitHubCommitResult.Failure(
                GitHubApiFailureCondition.PrimaryRateLimit,
                RetryAfter(response),
                admissionDenied: true)
            : GitHubCommitResult.Failure(
                MapRawResponse(response, mutationDispatched, validationCondition),
                RetryAfter(response));

    private static GitHubApiFailureCondition MapRawResponse(
        HttpResponseMessage response,
        bool mutationDispatched,
        GitHubApiFailureCondition validationCondition)
        => response.StatusCode switch
        {
            HttpStatusCode.BadRequest or HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity => validationCondition,
            HttpStatusCode.Unauthorized => GitHubApiFailureCondition.AuthenticationRequired,
            HttpStatusCode.Forbidden => IsSecondaryRateLimit(response)
                ? mutationDispatched
                    ? GitHubApiFailureCondition.TimeoutDuringMutation
                    : GitHubApiFailureCondition.SecondaryRateLimit
                : HasExhaustedPrimaryQuota(response)
                    ? mutationDispatched
                        ? GitHubApiFailureCondition.TimeoutDuringMutation
                        : GitHubApiFailureCondition.PrimaryRateLimit
                    : GitHubApiFailureCondition.PermissionInsufficient,
            HttpStatusCode.NotFound => GitHubApiFailureCondition.NotFoundOrHidden,
            HttpStatusCode.TooManyRequests => IsSecondaryRateLimit(response)
                ? mutationDispatched
                    ? GitHubApiFailureCondition.TimeoutDuringMutation
                    : GitHubApiFailureCondition.SecondaryRateLimit
                : mutationDispatched
                    ? GitHubApiFailureCondition.TimeoutDuringMutation
                    : GitHubApiFailureCondition.PrimaryRateLimit,
            >= HttpStatusCode.InternalServerError => mutationDispatched
                ? GitHubApiFailureCondition.TimeoutDuringMutation
                : GitHubApiFailureCondition.ServerUnavailable,
            _ => mutationDispatched
                ? GitHubApiFailureCondition.UnexpectedTransportFailure
                : GitHubApiFailureCondition.TimeoutDuringObservation,
        };

    private static GitHubFileMutationResult MapFileMutationFailure(
        Exception exception,
        bool mutationDispatched,
        bool callerCancellationRequested)
    {
        if (exception is GitHubTreeObservationException treeObservation)
        {
            return GitHubFileMutationResult.Failure(
                mutationDispatched ? GitHubApiFailureCondition.AmbiguousMutationResponse : treeObservation.Condition,
                mutationDispatched ? null : treeObservation.RetryAfter) with
            {
                AdmissionDenied = !mutationDispatched && treeObservation.AdmissionDenied,
            };
        }

        if (exception is GitHubResponseLimitExceededException)
        {
            return GitHubFileMutationResult.Failure(
                mutationDispatched
                    ? GitHubApiFailureCondition.AmbiguousMutationResponse
                    : GitHubApiFailureCondition.ResponseLimitExceeded);
        }

        if (exception is RateLimitExceededException primaryRateLimit)
        {
            return GitHubFileMutationResult.Failure(
                mutationDispatched ? GitHubApiFailureCondition.TimeoutDuringMutation : GitHubApiFailureCondition.PrimaryRateLimit,
                BoundedRetryAfter(primaryRateLimit.GetRetryAfterTimeSpan()));
        }

        if (exception is SecondaryRateLimitExceededException secondaryRateLimit)
        {
            return GitHubFileMutationResult.Failure(
                mutationDispatched ? GitHubApiFailureCondition.TimeoutDuringMutation : GitHubApiFailureCondition.SecondaryRateLimit,
                RetryAfter(secondaryRateLimit.HttpResponse));
        }

        if (exception is ApiException apiException)
        {
            GitHubApiFailureCondition condition = MapApiCondition(
                apiException,
                mutationDispatched,
                conflictCondition: GitHubApiFailureCondition.RefHeadConflict);
            return GitHubFileMutationResult.Failure(condition, RateLimitRetryAfter(apiException));
        }

        return GitHubFileMutationResult.Failure(
            !mutationDispatched && callerCancellationRequested && exception is OperationCanceledException
                ? GitHubApiFailureCondition.CancellationBeforeDispatch
                : MapTransportCondition(exception, mutationDispatched));
    }

    private static GitHubCommitResult MapCommitFailure(
        Exception exception,
        bool mutationDispatched,
        bool refUpdateDispatched,
        bool callerCancellationRequested)
    {
        if (exception is GitHubResponseLimitExceededException)
        {
            return GitHubCommitResult.Failure(
                mutationDispatched
                    ? GitHubApiFailureCondition.AmbiguousMutationResponse
                    : GitHubApiFailureCondition.ResponseLimitExceeded);
        }

        if (exception is RateLimitExceededException primaryRateLimit)
        {
            return GitHubCommitResult.Failure(
                mutationDispatched ? GitHubApiFailureCondition.TimeoutDuringMutation : GitHubApiFailureCondition.PrimaryRateLimit,
                BoundedRetryAfter(primaryRateLimit.GetRetryAfterTimeSpan()));
        }

        if (exception is SecondaryRateLimitExceededException secondaryRateLimit)
        {
            return GitHubCommitResult.Failure(
                mutationDispatched ? GitHubApiFailureCondition.TimeoutDuringMutation : GitHubApiFailureCondition.SecondaryRateLimit,
                RetryAfter(secondaryRateLimit.HttpResponse));
        }

        if (exception is ApiException apiException)
        {
            GitHubApiFailureCondition condition = MapApiCondition(
                apiException,
                mutationDispatched,
                refUpdateDispatched
                    ? GitHubApiFailureCondition.BranchProtectionConflict
                    : GitHubApiFailureCondition.RefHeadConflict);
            return GitHubCommitResult.Failure(condition, RateLimitRetryAfter(apiException));
        }

        return GitHubCommitResult.Failure(
            !mutationDispatched && callerCancellationRequested && exception is OperationCanceledException
                ? GitHubApiFailureCondition.CancellationBeforeDispatch
                : MapTransportCondition(exception, mutationDispatched));
    }

    private static GitHubOperationStatusResult MapStatusObservationFailure(Exception exception)
    {
        if (exception is GitHubResponseLimitExceededException)
        {
            return GitHubOperationStatusResult.Failure(GitHubApiFailureCondition.ResponseLimitExceeded);
        }

        if (exception is RateLimitExceededException primaryRateLimit)
        {
            return GitHubOperationStatusResult.Failure(
                GitHubApiFailureCondition.PrimaryRateLimit,
                BoundedRetryAfter(primaryRateLimit.GetRetryAfterTimeSpan()));
        }

        if (exception is SecondaryRateLimitExceededException secondaryRateLimit)
        {
            return GitHubOperationStatusResult.Failure(
                GitHubApiFailureCondition.SecondaryRateLimit,
                RetryAfter(secondaryRateLimit.HttpResponse));
        }

        if (exception is ApiException apiException)
        {
            return GitHubOperationStatusResult.Failure(
                MapApiCondition(apiException, mutationDispatched: false, GitHubApiFailureCondition.RefHeadConflict),
                RateLimitRetryAfter(apiException));
        }

        return GitHubOperationStatusResult.Failure(MapTransportCondition(exception, mutationDispatched: false));
    }

    private static GitHubApiFailureCondition MapApiCondition(
        ApiException exception,
        bool mutationDispatched,
        GitHubApiFailureCondition conflictCondition)
        => exception.StatusCode switch
        {
            HttpStatusCode.BadRequest => GitHubApiFailureCondition.ValidationFailure,
            HttpStatusCode.Unauthorized => GitHubApiFailureCondition.AuthenticationRequired,
            HttpStatusCode.Forbidden => IsSecondaryRateLimit(exception.HttpResponse)
                ? mutationDispatched
                    ? GitHubApiFailureCondition.TimeoutDuringMutation
                    : GitHubApiFailureCondition.SecondaryRateLimit
                : exception.HttpResponse.Headers.TryGetValue("X-RateLimit-Remaining", out string? remaining)
                    && string.Equals(remaining, "0", StringComparison.Ordinal)
                        ? mutationDispatched
                            ? GitHubApiFailureCondition.TimeoutDuringMutation
                            : GitHubApiFailureCondition.PrimaryRateLimit
                        : GitHubApiFailureCondition.PermissionInsufficient,
            HttpStatusCode.NotFound => GitHubApiFailureCondition.NotFoundOrHidden,
            HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity => conflictCondition,
            HttpStatusCode.TooManyRequests => IsSecondaryRateLimit(exception.HttpResponse)
                ? mutationDispatched
                    ? GitHubApiFailureCondition.TimeoutDuringMutation
                    : GitHubApiFailureCondition.SecondaryRateLimit
                : mutationDispatched
                    ? GitHubApiFailureCondition.TimeoutDuringMutation
                    : GitHubApiFailureCondition.PrimaryRateLimit,
            >= HttpStatusCode.OK and < HttpStatusCode.MultipleChoices => mutationDispatched
                ? GitHubApiFailureCondition.AmbiguousMutationResponse
                : GitHubApiFailureCondition.MalformedResponse,
            >= HttpStatusCode.InternalServerError => mutationDispatched
                ? GitHubApiFailureCondition.TimeoutDuringMutation
                : GitHubApiFailureCondition.ServerUnavailable,
            _ => mutationDispatched
                ? GitHubApiFailureCondition.UnexpectedTransportFailure
                : GitHubApiFailureCondition.TimeoutDuringObservation,
        };

    private static GitHubApiFailureCondition MapTransportCondition(Exception exception, bool mutationDispatched)
        => exception switch
        {
            _ when ProviderDestinationProhibitedException.IsDenial(exception) => GitHubApiFailureCondition.EndpointDestinationProhibited,
            AuthorizationException => GitHubApiFailureCondition.AuthenticationRequired,
            ForbiddenException => GitHubApiFailureCondition.PermissionInsufficient,
            NotFoundException => GitHubApiFailureCondition.NotFoundOrHidden,
            ApiValidationException => mutationDispatched
                ? GitHubApiFailureCondition.RefHeadConflict
                : GitHubApiFailureCondition.ValidationFailure,
            OperationCanceledException => mutationDispatched
                ? GitHubApiFailureCondition.TimeoutDuringMutation
                : GitHubApiFailureCondition.TimeoutDuringObservation,
            HttpRequestException => mutationDispatched
                ? GitHubApiFailureCondition.UnexpectedTransportFailure
                : GitHubApiFailureCondition.TimeoutDuringObservation,
            _ when IsMalformedJsonException(exception) => mutationDispatched
                ? GitHubApiFailureCondition.AmbiguousMutationResponse
                : GitHubApiFailureCondition.MalformedResponse,
            _ => mutationDispatched
                ? GitHubApiFailureCondition.AmbiguousMutationResponse
                : GitHubApiFailureCondition.UnexpectedTransportFailure,
        };

    private static TimeSpan? RateLimitRetryAfter(ApiException exception)
        => exception.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests
            ? RetryAfter(exception.HttpResponse)
            : null;

    private static bool TrySnapshotFileChanges(
        IReadOnlyList<ProviderResolvedFileChange>? changes,
        out IReadOnlyList<ProviderResolvedFileChange> snapshot,
        out GitHubApiFailureCondition failureCondition)
    {
        snapshot = Array.Empty<ProviderResolvedFileChange>();
        failureCondition = GitHubApiFailureCondition.ContentPolicyViolation;
        try
        {
            int count = changes?.Count ?? 0;
            if (changes is null || count is < 1 or > MaximumChangeCount)
            {
                return false;
            }

            ProviderResolvedFileChange[] captured = new ProviderResolvedFileChange[count];
            HashSet<string> paths = new(StringComparer.Ordinal);
            long aggregateBytes = 0;
            for (int index = 0; index < count; index++)
            {
                ProviderResolvedFileChange? change = changes[index];
                if (change is null
                    || !IsSafeGitPath(change.Path)
                    || !paths.Add(change.Path)
                    || paths.Any(path => !string.Equals(path, change.Path, StringComparison.Ordinal)
                        && (path.StartsWith(change.Path + "/", StringComparison.Ordinal)
                            || change.Path.StartsWith(path + "/", StringComparison.Ordinal))))
                {
                    failureCondition = GitHubApiFailureCondition.PathPolicyViolation;
                    return false;
                }

                ReadOnlyMemory<byte> content = change.Content;
                if (change.Sequence != index
                    || !Enum.IsDefined(change.Kind)
                    || change.ContentType != ProviderFileContentType.RegularFile
                    || content.Length > MaximumFileBytes
                    || (change.Kind == ProviderFileChangeKind.Remove && !content.IsEmpty))
                {
                    return false;
                }

                if (aggregateBytes > MaximumAggregateContentBytes - content.Length)
                {
                    return false;
                }

                aggregateBytes += content.Length;
                captured[index] = change with { Content = content.ToArray() };
            }

            snapshot = Array.AsReadOnly(captured);
            return true;
        }
        catch (Exception)
        {
            snapshot = Array.Empty<ProviderResolvedFileChange>();
            failureCondition = GitHubApiFailureCondition.ValidationFailure;
            return false;
        }
    }

    private static bool IsSafeGitPath(string? path)
        => !string.IsNullOrWhiteSpace(path)
            && path.Length <= 4096
            && ProviderGitOperationResolvedTarget.IsCanonicalUnicode(path)
            && path[0] != '/'
            && !path.EndsWith("/", StringComparison.Ordinal)
            && !path.Contains("\\", StringComparison.Ordinal)
            && !path.Any(char.IsControl)
            && !path.Split('/').Any(static segment => segment is "" or "." or "..");

    private static bool IsSafeProviderTreePath(string? path)
        => !string.IsNullOrWhiteSpace(path)
            && path.Length <= 4096
            && IsWellFormedUnicode(path)
            && path[0] != '/'
            && !path.EndsWith("/", StringComparison.Ordinal)
            && !path.Contains("\\", StringComparison.Ordinal)
            && !path.Any(char.IsControl)
            && !path.Split('/').Any(static segment => segment is "" or "." or "..");

    private static bool IsWellFormedUnicode(string value)
    {
        try
        {
            _ = value.Normalize(NormalizationForm.FormC);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static GitHubRepositoryBindingResult MapBindingObservationFailure(
        Exception exception,
        GitHubApiFailureCondition notFoundCondition)
        => exception switch
        {
            _ when ProviderDestinationProhibitedException.IsDenial(exception) => GitHubRepositoryBindingResult.Failure(GitHubApiFailureCondition.EndpointDestinationProhibited),
            RateLimitExceededException rateLimit => GitHubRepositoryBindingResult.Failure(
                GitHubApiFailureCondition.PrimaryRateLimit,
                BoundedRetryAfter(rateLimit.GetRetryAfterTimeSpan())),
            SecondaryRateLimitExceededException secondaryRateLimit =>
                GitHubRepositoryBindingResult.Failure(
                    GitHubApiFailureCondition.SecondaryRateLimit,
                    RetryAfter(secondaryRateLimit.HttpResponse)),
            AuthorizationException =>
                GitHubRepositoryBindingResult.Failure(GitHubApiFailureCondition.AuthenticationRequired),
            ForbiddenException =>
                GitHubRepositoryBindingResult.Failure(GitHubApiFailureCondition.PermissionInsufficient),
            NotFoundException => GitHubRepositoryBindingResult.Failure(notFoundCondition),
            ApiValidationException =>
                GitHubRepositoryBindingResult.Failure(GitHubApiFailureCondition.ValidationFailure),
            ApiException apiException => MapBindingApiFailure(apiException, notFoundCondition),
            OperationCanceledException =>
                GitHubRepositoryBindingResult.Failure(GitHubApiFailureCondition.TimeoutDuringObservation),
            HttpRequestException =>
                GitHubRepositoryBindingResult.Failure(GitHubApiFailureCondition.TimeoutDuringObservation),
            _ when IsMalformedJsonException(exception) =>
                GitHubRepositoryBindingResult.Failure(GitHubApiFailureCondition.MalformedResponse),
            _ => GitHubRepositoryBindingResult.Failure(GitHubApiFailureCondition.UnexpectedTransportFailure),
        };

    private static GitHubRepositoryBindingResult MapBindingApiFailure(
        ApiException exception,
        GitHubApiFailureCondition notFoundCondition)
        => exception.StatusCode switch
        {
            HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity =>
                GitHubRepositoryBindingResult.Failure(GitHubApiFailureCondition.ValidationFailure),
            HttpStatusCode.Unauthorized =>
                GitHubRepositoryBindingResult.Failure(GitHubApiFailureCondition.AuthenticationRequired),
            HttpStatusCode.Forbidden =>
                GitHubRepositoryBindingResult.Failure(GitHubApiFailureCondition.PermissionInsufficient),
            HttpStatusCode.NotFound => GitHubRepositoryBindingResult.Failure(notFoundCondition),
            HttpStatusCode.Conflict =>
                GitHubRepositoryBindingResult.Failure(GitHubApiFailureCondition.RepositoryConflict),
            HttpStatusCode.TooManyRequests => MapBindingRateLimit(exception.HttpResponse),
            >= HttpStatusCode.OK and < HttpStatusCode.MultipleChoices =>
                GitHubRepositoryBindingResult.Failure(GitHubApiFailureCondition.MalformedResponse),
            >= HttpStatusCode.InternalServerError =>
                GitHubRepositoryBindingResult.Failure(GitHubApiFailureCondition.ServerUnavailable),
            _ => GitHubRepositoryBindingResult.Failure(GitHubApiFailureCondition.UnexpectedTransportFailure),
        };

    private static GitHubRepositoryCreationResult MapCreationRateLimit(IResponse response)
        => GitHubRepositoryCreationResult.Failure(
            IsSecondaryRateLimit(response)
                ? GitHubApiFailureCondition.SecondaryRateLimit
                : GitHubApiFailureCondition.PrimaryRateLimit,
            RetryAfter(response));

    private static GitHubRepositoryBindingResult MapBindingRateLimit(IResponse response)
        => GitHubRepositoryBindingResult.Failure(
            IsSecondaryRateLimit(response)
                ? GitHubApiFailureCondition.SecondaryRateLimit
                : GitHubApiFailureCondition.PrimaryRateLimit,
            RetryAfter(response));

    private static bool IsSecondaryRateLimit(IResponse response)
        => TryGetHeader(response, "Retry-After", out _)
            && (!TryGetHeader(response, "X-RateLimit-Remaining", out string? remaining)
                || !string.Equals(remaining, "0", StringComparison.Ordinal));

    /// <summary>
    /// Reads a response header without assuming its casing. HTTP/2 lowercases header names and
    /// Octokit surfaces them through an ordinal dictionary, so an exact-case lookup silently misses.
    /// </summary>
    private static bool TryGetHeader(IResponse response, string name, out string? value)
    {
        foreach (KeyValuePair<string, string> header in response.Headers)
        {
            if (string.Equals(header.Key, name, StringComparison.OrdinalIgnoreCase))
            {
                value = header.Value;
                return true;
            }
        }

        value = null;
        return false;
    }

    private static bool IsSecondaryRateLimit(HttpResponseMessage response)
        => response.Headers.TryGetValues("X-RateLimit-Remaining", out IEnumerable<string>? remaining)
            && remaining.Any(static value => long.TryParse(
                value,
                System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture,
                out long quota) && quota > 0)
            || (response.Headers.Contains("Retry-After") && !HasExhaustedPrimaryQuota(response));

    private static bool HasExhaustedPrimaryQuota(HttpResponseMessage response)
        => response.Headers.TryGetValues("X-RateLimit-Remaining", out IEnumerable<string>? remaining)
            && remaining.Contains("0", StringComparer.Ordinal);

    private static TimeSpan? RetryAfter(IResponse response)
    {
        if (TryGetHeader(response, "Retry-After", out string? value) && value is not null)
        {
            if (int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int seconds))
            {
                return BoundedRetryAfter(TimeSpan.FromSeconds(seconds));
            }

            // Retry-After may carry an HTTP-date instead of delta-seconds.
            if (DateTimeOffset.TryParse(
                value,
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal,
                out DateTimeOffset retryAt))
            {
                return BoundedRetryAfter(retryAt - DateTimeOffset.UtcNow);
            }
        }

        // A primary limit signals its backoff through X-RateLimit-Reset (epoch seconds), not Retry-After.
        if (TryGetHeader(response, "X-RateLimit-Reset", out string? reset)
            && TryGetResetRetryAfter(reset, out TimeSpan? resetRetryAfter))
        {
            return resetRetryAfter;
        }

        return null;
    }

    private static TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        if (response.Headers.RetryAfter?.Delta is { } delta)
        {
            return BoundedRetryAfter(delta);
        }

        if (response.Headers.TryGetValues("Retry-After", out IEnumerable<string>? values)
            && values.FirstOrDefault() is { } value)
        {
            if (int.TryParse(
                value,
                System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture,
                out int seconds))
            {
                return BoundedRetryAfter(TimeSpan.FromSeconds(seconds));
            }

            if (DateTimeOffset.TryParse(
                value,
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal,
                out DateTimeOffset retryAt))
            {
                return BoundedRetryAfter(retryAt - DateTimeOffset.UtcNow);
            }
        }

        if (TryGetHeader(response, "X-RateLimit-Reset", out string? reset)
            && TryGetResetRetryAfter(reset, out TimeSpan? resetRetryAfter))
        {
            return resetRetryAfter;
        }

        return null;
    }

    private static bool TryGetHeader(HttpResponseMessage response, string name, out string? value)
    {
        foreach (KeyValuePair<string, IEnumerable<string>> header in response.Headers)
        {
            if (string.Equals(header.Key, name, StringComparison.OrdinalIgnoreCase))
            {
                value = header.Value.FirstOrDefault();
                return value is not null;
            }
        }

        value = null;
        return false;
    }

    private static bool TryGetResetRetryAfter(string? value, out TimeSpan? retryAfter)
    {
        retryAfter = null;
        if (!long.TryParse(
            value,
            System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture,
            out long resetEpochSeconds))
        {
            return false;
        }

        try
        {
            retryAfter = BoundedRetryAfter(DateTimeOffset.FromUnixTimeSeconds(resetEpochSeconds) - DateTimeOffset.UtcNow);
            return retryAfter is not null;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    private static TimeSpan? BoundedRetryAfter(TimeSpan retryAfter)
        => retryAfter <= TimeSpan.Zero
            ? null
            : retryAfter > TimeSpan.FromHours(24)
                ? TimeSpan.FromHours(24)
                : retryAfter;

    private static bool TryMapVisibility(ProviderRepositoryVisibility visibility, out RepositoryVisibility mapped)
    {
        switch (visibility)
        {
            case ProviderRepositoryVisibility.Private:
                mapped = RepositoryVisibility.Private;
                return true;
            case ProviderRepositoryVisibility.Internal:
                mapped = RepositoryVisibility.Internal;
                return true;
            case ProviderRepositoryVisibility.Public:
                mapped = RepositoryVisibility.Public;
                return true;
            default:
                mapped = RepositoryVisibility.Private;
                return false;
        }
    }

    /// <summary>
    /// Compares the observed repository visibility against the approved policy. Octokit exposes
    /// <c>Visibility</c> only on newer payloads, so <c>Private</c> is the authoritative fallback.
    /// </summary>
    private static bool IsVisibilityCompatible(ProviderRepositoryVisibility expected, GitHubBindingRepository repository)
        => repository.Visibility is { } observed
            ? TryMapVisibility(expected, out RepositoryVisibility mapped) && observed == mapped
            : expected switch
            {
                ProviderRepositoryVisibility.Private => repository.Private,
                ProviderRepositoryVisibility.Public => !repository.Private,
                _ => true,
            };

    private async Task<GitHubBindingRepository?> ReadBindingRepositoryAsync(
        ProviderRepositoryResolvedTarget target,
        CancellationToken cancellationToken)
    {
        IApiResponse<GitHubBindingRepository> response = await _client.Connection.Get<GitHubBindingRepository>(
            ApiUrls.Repository(target.Owner, target.RepositoryName), parameters: null, accepts: null, cancellationToken)
            .ConfigureAwait(false);
        return response.Body;
    }

    private static GitHubApiFailureCondition RepositoryAvailability(GitHubBindingRepository repository)
        => (repository.Archived, repository.Disabled) switch
        {
            (true, _) or (_, true) => GitHubApiFailureCondition.RepositoryConflict,
            (false, false) => GitHubApiFailureCondition.None,
            _ => GitHubApiFailureCondition.MalformedResponse,
        };

    private static bool TryCanonicalRepositoryId(long repositoryId, out string? canonicalRepositoryId)
    {
        canonicalRepositoryId = repositoryId > 0
            ? repositoryId.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : null;
        return canonicalRepositoryId is not null;
    }

    /// <summary>
    /// Octokit 14.0.0's bundled SimpleJson deserializer surfaces an unparseable response body as the
    /// BCL <see cref="System.Runtime.Serialization.SerializationException"/>; there is no
    /// <c>Octokit.SerializationException</c> type in the pinned package. Matching only this exact
    /// type -- rather than any exception whose type name happens to contain "Json" -- keeps an
    /// unrelated <see cref="System.Text.Json.JsonException"/> thrown by our own code from being
    /// misclassified as a provider malformed-response (DW-300).
    /// </summary>
    private static bool IsMalformedJsonException(Exception exception)
        => exception is System.Runtime.Serialization.SerializationException;

    /// <summary>
    /// Returns whether a Git object id has the canonical lowercase hexadecimal form that GitHub returns.
    /// An uppercase id is rejected before transport and never recorded from a response.
    /// </summary>
    /// <param name="value">The candidate object id.</param>
    /// <returns><see langword="true"/> when the value is a 40- or 64-character lowercase hexadecimal id.</returns>
    private static bool IsCanonicalObjectId(string? value)
        => ProviderGitOperationResolvedTarget.IsGitObjectId(value) && !value!.Any(char.IsAsciiLetterUpper);

    /// <summary>
    /// Returns whether a resolved target is well formed and names its expected head with a canonical object id.
    /// </summary>
    /// <param name="target">The resolved operation target.</param>
    /// <returns><see langword="true"/> when the target can be sent to GitHub.</returns>
    private static bool IsCanonicalTarget(ProviderGitOperationResolvedTarget? target)
        => target is not null && target.TryValidate(out _) && IsCanonicalObjectId(target.ExpectedHeadSha);
}
