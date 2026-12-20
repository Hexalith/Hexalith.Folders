using System.Threading;

using Hexalith.EventStore.Contracts.Results;
using Hexalith.Folders.Authorization;

namespace Hexalith.Folders.Server.Authorization;

/// <summary>
/// Tracks per-request admission scopes entered by <see cref="FoldersDomainAuthorizationAdmissionStage"/>
/// and tears them down deterministically in reverse entry order: initial authorization,
/// authorization result, actor sequence, and human authority receipt.
/// </summary>
public sealed class FoldersDomainAdmissionScope : IDisposable
{
    private static readonly AsyncLocal<FoldersDomainAdmissionScope?> ActiveScope = new();

    /// <summary>The gateway is checking authority outside an actor turn, before idempotency admission.</summary>
    internal bool IsPreAdmission { get; set; }

    private FoldersDomainAdmissionScope? _previousActiveScope;
    private bool _hasActiveScopeSlot;
    private IDisposable? _folderSequenceSlot;
    private IDisposable? _organizationSequenceSlot;
    private IDisposable? _initialAuthorizationSlot;
    private IDisposable? _humanAuthorityScope;
    private IDisposable? _actorSequenceScope;
    private ILayeredFolderAuthorizationResultAccessor? _authorizationResultAccessor;
    private IDisposable? _initialAuthorizationScope;

    /// <summary>
    /// Gets a completed <see cref="DomainResult"/> finalized after crossing a non-cancelable
    /// commit or SDK boundary, so a late callback cancellation inside
    /// <see cref="Hexalith.EventStore.DomainService.DomainServiceRequestRouter"/> cannot strand it.
    /// </summary>
    internal DomainResult? FinalizedDomainResult { get; private set; }

    /// <summary>
    /// Records a completed <see cref="DomainResult"/> on the active admission scope for the current
    /// asynchronous flow, independent of <see cref="Microsoft.AspNetCore.Http.HttpContext"/>.
    /// </summary>
    /// <param name="result">The completed domain result.</param>
    internal static void RecordCurrentFinalizedResult(DomainResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        ActiveScope.Value?.RecordFinalizedDomainResult(result);
    }

    /// <summary>Records a completed result produced after a non-cancelable local finalization boundary.</summary>
    /// <param name="result">The completed domain result.</param>
    internal void RecordFinalizedDomainResult(DomainResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        FinalizedDomainResult = result;
    }

    /// <summary>
    /// Opens mutable <see cref="System.Threading.AsyncLocal{T}"/> slots in the caller's execution context
    /// before invoking EventStore's async admission stage so scopes entered during admission remain visible
    /// to the subsequent domain processor within the same <c>/process</c> invocation.
    /// </summary>
    internal void OpenAmbientSlots()
    {
        if (_hasActiveScopeSlot || _folderSequenceSlot is not null || _organizationSequenceSlot is not null || _initialAuthorizationSlot is not null)
        {
            throw new InvalidOperationException("Ambient admission slots are already active.");
        }

        _previousActiveScope = ActiveScope.Value;
        ActiveScope.Value = this;
        _hasActiveScopeSlot = true;
        try
        {
            _folderSequenceSlot = FolderActorSequenceScope.OpenSlot();
            try
            {
                _organizationSequenceSlot = OrganizationActorSequenceScope.OpenSlot();
                try
                {
                    _initialAuthorizationSlot = ProcessInitialAuthorizationScope.OpenSlot();
                }
                catch
                {
                    _organizationSequenceSlot.Dispose();
                    _organizationSequenceSlot = null;
                    throw;
                }
            }
            catch
            {
                _folderSequenceSlot.Dispose();
                _folderSequenceSlot = null;
                throw;
            }
        }
        catch
        {
            if (ReferenceEquals(ActiveScope.Value, this))
            {
                ActiveScope.Value = _previousActiveScope;
            }

            _previousActiveScope = null;
            _hasActiveScopeSlot = false;
            throw;
        }
    }

    /// <summary>Records the active human authority receipt scope for teardown.</summary>
    /// <param name="scope">The receipt scope to dispose on teardown.</param>
    internal void EnterHumanAuthorityScope(IDisposable scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (_humanAuthorityScope is not null)
        {
            throw new InvalidOperationException("Human authority scope is already active.");
        }

        _humanAuthorityScope = scope;
    }

    /// <summary>Records the active actor-sequence scope for teardown.</summary>
    /// <param name="scope">The actor-sequence scope to dispose on teardown.</param>
    internal void EnterActorSequenceScope(IDisposable scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (_actorSequenceScope is not null)
        {
            throw new InvalidOperationException("Actor sequence scope is already active.");
        }

        _actorSequenceScope = scope;
    }

    /// <summary>Begins the authorization-result accessor scope and tracks it only after entry succeeds.</summary>
    /// <param name="accessor">The scoped authorization-result accessor.</param>
    /// <param name="authorization">The approved layered authorization result.</param>
    internal void BeginAuthorizationResultScope(
        ILayeredFolderAuthorizationResultAccessor accessor,
        LayeredFolderAuthorizationResult authorization)
    {
        ArgumentNullException.ThrowIfNull(accessor);
        ArgumentNullException.ThrowIfNull(authorization);
        if (_authorizationResultAccessor is not null)
        {
            throw new InvalidOperationException("Authorization result scope is already active.");
        }

        // Begin the scope before tracking it — if BeginScope throws (e.g. because a prior
        // scope was not torn down), Dispose must not attempt to EndScope a scope that never began.
        accessor.BeginScope(authorization);
        _authorizationResultAccessor = accessor;
    }

    /// <summary>Records the active single-use initial-authorization scope for teardown.</summary>
    /// <param name="scope">The initial-authorization scope to dispose on teardown.</param>
    internal void EnterInitialAuthorizationScope(IDisposable scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (_initialAuthorizationScope is not null)
        {
            throw new InvalidOperationException("Initial authorization scope is already active.");
        }

        _initialAuthorizationScope = scope;
    }

    /// <summary>Tears down every active scope in reverse entry order and resets state for reuse or container disposal.</summary>
    public void Dispose()
    {
        IsPreAdmission = false;
        FinalizedDomainResult = null;
        IDisposable? initialAuthorizationScope = _initialAuthorizationScope;
        _initialAuthorizationScope = null;
        ILayeredFolderAuthorizationResultAccessor? authorizationResultAccessor = _authorizationResultAccessor;
        _authorizationResultAccessor = null;
        IDisposable? actorSequenceScope = _actorSequenceScope;
        _actorSequenceScope = null;
        IDisposable? humanAuthorityScope = _humanAuthorityScope;
        _humanAuthorityScope = null;
        IDisposable? initialAuthorizationSlot = _initialAuthorizationSlot;
        _initialAuthorizationSlot = null;
        IDisposable? organizationSequenceSlot = _organizationSequenceSlot;
        _organizationSequenceSlot = null;
        IDisposable? folderSequenceSlot = _folderSequenceSlot;
        _folderSequenceSlot = null;
        bool hasActiveScopeSlot = _hasActiveScopeSlot;
        FoldersDomainAdmissionScope? previousActiveScope = _previousActiveScope;
        _hasActiveScopeSlot = false;
        _previousActiveScope = null;

        try
        {
            try
            {
                try
                {
                    try
                    {
                        try
                        {
                            try
                            {
                                try
                                {
                                    initialAuthorizationScope?.Dispose();
                                }
                                finally
                                {
                                    authorizationResultAccessor?.EndScope();
                                }
                            }
                            finally
                            {
                                actorSequenceScope?.Dispose();
                            }
                        }
                        finally
                        {
                            humanAuthorityScope?.Dispose();
                        }
                    }
                    finally
                    {
                        initialAuthorizationSlot?.Dispose();
                    }
                }
                finally
                {
                    organizationSequenceSlot?.Dispose();
                }
            }
            finally
            {
                folderSequenceSlot?.Dispose();
            }
        }
        finally
        {
            if (hasActiveScopeSlot && ReferenceEquals(ActiveScope.Value, this))
            {
                ActiveScope.Value = previousActiveScope;
            }
        }
    }
}
