using Microsoft.AspNetCore.Http.Features;

namespace Hexalith.Folders.EventStore.Tests;

/// <summary>Reports a response whose headers have already been sent.</summary>
internal sealed class StartedFolderGatewayResponseFeature : HttpResponseFeature
{
    /// <inheritdoc/>
    public override bool HasStarted => true;
}
