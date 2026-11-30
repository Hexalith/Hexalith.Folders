using Hexalith.Folders.Aggregates.Folder;

namespace Hexalith.Folders.Server.Content;

/// <summary>A value-free file-policy, visibility or unsupported confidentiality outcome.</summary>
public sealed class WorkspaceContentPolicyException(string code) : InvalidOperationException("Workspace content policy rejected the operation.")
{
    /// <summary>Gets the safe canonical classification, never a path or policy rule.</summary>
    public string Code { get; } = code;

    /// <summary>Gets the domain rejection corresponding to the policy or lease outcome.</summary>
    internal FolderResultCode ResultCode => Code switch
    {
        "lock_not_owned" => FolderResultCode.LockNotOwned,
        "lock_expired" => FolderResultCode.LockExpired,
        "resource_unavailable" => FolderResultCode.PathPolicyDenied,
        _ => FolderResultCode.PolicyEvidenceUnavailable,
    };
}
