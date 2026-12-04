using Hexalith.EventStore.Server.DomainServices;

using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;

namespace Hexalith.Folders.EventStore;

/// <summary>Preserves the Folders host's no-write behavior when a command denial cannot be sent.</summary>
internal sealed class UnwritableDomainServiceDenialExceptionHandler : IExceptionHandler
{
    /// <inheritdoc/>
    public ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        // Let EventStore own every writable command response, including its body and status.
        return ValueTask.FromResult(exception is DomainServiceSafeDenialException
            && (httpContext.RequestAborted.IsCancellationRequested || httpContext.Response.HasStarted));
    }
}
