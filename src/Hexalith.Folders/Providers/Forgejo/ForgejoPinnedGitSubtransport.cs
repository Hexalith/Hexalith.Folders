using LibGit2Sharp;

namespace Hexalith.Folders.Providers.Forgejo;

/// <summary>Lets libgit2 negotiate Git while routing every network exchange through managed pinned HTTPS.</summary>
internal sealed class ForgejoPinnedGitSubtransport : RpcSmartSubtransport
{
    /// <summary>Creates the libgit2 transport callback.</summary>
    public ForgejoPinnedGitSubtransport()
    {
    }

    /// <inheritdoc />
    protected override SmartSubtransportStream Action(string url, GitSmartSubtransportAction action)
        => new ForgejoPinnedGitStream(this, ForgejoPinnedGitSession.Find(url), action);
}
