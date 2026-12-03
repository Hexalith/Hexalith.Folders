using System.Collections.Concurrent;
using System.Net.Http.Headers;

using Hexalith.Folders.Providers.Abstractions;
using LibGit2Sharp;

namespace Hexalith.Folders.Providers.Forgejo;

/// <summary>Maps a process-local opaque Git remote to one authorized managed HTTP session.</summary>
internal sealed class ForgejoPinnedGitSession : IDisposable
{
    private const string Scheme = "hexalith-forgejo";
    private static readonly ConcurrentDictionary<string, ForgejoPinnedGitSession> Sessions = new(StringComparer.Ordinal);
    private static readonly Lazy<SmartSubtransportRegistration<ForgejoPinnedGitSubtransport>> Registration =
        new(static () => GlobalSettings.RegisterSmartSubtransport<ForgejoPinnedGitSubtransport>(Scheme));
    private readonly CancellationTokenSource _deadline;

    /// <summary>Registers a private, non-network Git remote for the lifetime of the native operation.</summary>
    internal ForgejoPinnedGitSession(
        HttpClient client,
        Uri remote,
        ForgejoAuthorizationHeader authorization,
        ProviderGitOperationResolvedTarget target,
        ForgejoNativeOperationState state,
        CancellationToken cancellationToken,
        TimeSpan timeout,
        Uri authorizedBaseUri,
        Action? markReceivePackDispatch = null,
        ForgejoCommitDispatchState? dispatchState = null)
    {
        _ = Registration.Value;
        Client = client;
        Remote = remote;
        AuthorizedBaseUri = authorizedBaseUri;
        Authorization = new AuthenticationHeaderValue(authorization.Scheme, authorization.Parameter);
        Target = target;
        State = state;
        MarkReceivePackDispatch = markReceivePackDispatch;
        DispatchState = dispatchState;
        NativeUrl = $"{Scheme}://{Guid.NewGuid():N}/";
        CallerCancellation = cancellationToken;
        _deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _deadline.CancelAfter(timeout);
        if (!Sessions.TryAdd(NativeUrl, this))
        {
            _deadline.Dispose();
            throw new InvalidOperationException();
        }
    }

    /// <summary>Gets the opaque remote supplied to libgit2 instead of an HTTPS URL.</summary>
    internal string NativeUrl { get; }

    /// <summary>Gets the sole managed HTTP transport.</summary>
    internal HttpClient Client { get; }

    /// <summary>Gets the actual, authorized repository URI.</summary>
    internal Uri Remote { get; }

    /// <summary>Gets the authorized provider base for every Git HTTP request.</summary>
    internal Uri AuthorizedBaseUri { get; }

    /// <summary>Gets the request-scoped authorization header.</summary>
    internal AuthenticationHeaderValue Authorization { get; }

    /// <summary>Gets the verified repository and expected ref.</summary>
    internal ProviderGitOperationResolvedTarget Target { get; }

    /// <summary>Gets the native operation's bounds and safe failure state.</summary>
    internal ForgejoNativeOperationState State { get; }

    /// <summary>Gets the final mutation admission action, if a push is authorized.</summary>
    internal Action? MarkReceivePackDispatch { get; }

    /// <summary>Gets the commit admission state shared with the async caller, if this is a commit.</summary>
    internal ForgejoCommitDispatchState? DispatchState { get; }

    /// <summary>Gets the original caller cancellation signal.</summary>
    internal CancellationToken CallerCancellation { get; }

    /// <summary>Gets a transport token bounded by the native operation deadline.</summary>
    internal CancellationToken TransportCancellation => _deadline.Token;

    /// <summary>Returns a live session for its exact opaque remote.</summary>
    internal static ForgejoPinnedGitSession Find(string url)
        => Sessions.TryGetValue(url, out ForgejoPinnedGitSession? session) ? session : throw new InvalidOperationException();

    /// <inheritdoc />
    public void Dispose()
    {
        _ = Sessions.TryRemove(NativeUrl, out _);
        _deadline.Dispose();
    }
}
