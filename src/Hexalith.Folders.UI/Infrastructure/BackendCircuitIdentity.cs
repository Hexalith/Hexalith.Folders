using System.Security.Claims;

using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;

namespace Hexalith.Folders.UI.Infrastructure;

/// <summary>Flows only the verified principal of this activity into pooled backend HTTP handlers.</summary>
internal sealed class BackendCircuitIdentity : CircuitHandler, IDisposable
{
    /// <summary>The authenticated identity for the active circuit callback, absent for ordinary HTTP.</summary>
    internal static readonly AsyncLocal<ClaimsPrincipal?> Current = new();
    private readonly AuthenticationStateProvider _authentication;
    private volatile Task<AuthenticationState>? _state;

    /// <summary>Observes the authenticated principal for the lifetime of a single circuit.</summary>
    public BackendCircuitIdentity(AuthenticationStateProvider authentication)
    {
        _authentication = authentication;
        _authentication.AuthenticationStateChanged += Update;
    }

    /// <inheritdoc />
    public void Dispose() => _authentication.AuthenticationStateChanged -= Update;

    private void Update(Task<AuthenticationState> state) => _state = state;

    /// <inheritdoc />
    public override Func<CircuitInboundActivityContext, Task> CreateInboundActivityHandler(
        Func<CircuitInboundActivityContext, Task> next)
        => async context =>
        {
            ClaimsPrincipal? previous = Current.Value;
            try
            {
                // Keep Blazor's captured RendererSynchronizationContext so next(context) runs on the circuit dispatcher.
                Current.Value = (await (_state ?? _authentication.GetAuthenticationStateAsync()).ConfigureAwait(true)).User;
                await next(context).ConfigureAwait(true);
            }
            finally
            {
                Current.Value = previous;
            }
        };
}
