using System.Globalization;

namespace Hexalith.Folders.UI.E2E.Tests.Routes;

/// <summary>
/// Path constants for the operations console. Per the project README's Route Contract,
/// tests must not hardcode route strings outside this file. Story 6.3 adds the development
/// state-label gallery; Stories 6.6-6.8 add the diagnostic routes.
/// </summary>
public static class ConsoleRoutes
{
    /// <summary>The operations console home.</summary>
    public const string Home = "/";

    /// <summary>The tenant orientation page.</summary>
    public const string Tenants = "/tenants";

    /// <summary>The development-only state-label gallery.</summary>
    public const string StateLabelGallery = "/dev/state-label-gallery";

    /// <summary>The development-only redaction and withheld disclosure gallery (Story 12.7-D/E).</summary>
    public const string RedactionGallery = "/dev/redaction-gallery";

    /// <summary>The folder list / discovery entry (Story 6.6).</summary>
    public const string Folders = "/folders";

    /// <summary>Builds the folder detail route (Story 6.6 Folder view, §3.1).</summary>
    public static string FolderDetail(string folderId)
        => string.Create(CultureInfo.InvariantCulture, $"/folders/{folderId}");

    /// <summary>Builds the workspace detail route (Story 6.6 Workspace view, §3.2).</summary>
    public static string Workspace(string folderId, string workspaceId)
        => string.Create(CultureInfo.InvariantCulture, $"/folders/{folderId}/workspaces/{workspaceId}");

    /// <summary>Folder-scoped semantic indexing evidence.</summary>
    public static string IndexingStatus(string folderId)
        => string.Create(CultureInfo.InvariantCulture, $"/folders/{folderId}/indexing-status");

    /// <summary>The tenant-scoped provider support / capability page (Story 6.7 Provider view, §3.3, FR57).</summary>
    public const string ProviderSupport = "/providers/support";

    /// <summary>Builds the folder-scoped provider readiness route (Story 6.7 Provider view, §3.3).</summary>
    public static string Provider(string folderId)
        => string.Create(CultureInfo.InvariantCulture, $"/folders/{folderId}/provider");

    /// <summary>Builds the folder-scoped audit-trail route (Story 6.8 Audit view, §3.4).</summary>
    public static string AuditTrail(string folderId)
        => string.Create(CultureInfo.InvariantCulture, $"/folders/{folderId}/audit-trail");

    /// <summary>Builds the folder-scoped operation-timeline route (Story 6.8 Diagnostic Timeline, §3.4).</summary>
    public static string OperationTimeline(string folderId)
        => string.Create(CultureInfo.InvariantCulture, $"/folders/{folderId}/operation-timeline");

    /// <summary>Builds the incident-mode last-resort read-path route (Story 6.9 Incident-mode view, §3.5, F-6).</summary>
    public static string IncidentStream(string folderId)
        => string.Create(CultureInfo.InvariantCulture, $"/_admin/incident-stream?folder={folderId}");
}
