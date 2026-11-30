using System.Diagnostics;
using System.Text.RegularExpressions;

using Hexalith.EventStore.Contracts.Events;
using Hexalith.Folders.Aggregates.Folder;

namespace Hexalith.Folders.Server;

// FolderCommandRejected travels on the /process wire response and into downstream
// log/trace/audit surfaces. The Create factory canonicalizes caller-supplied identifiers
// so an internal /process caller cannot inject CR/LF or oversized strings via the
// rejection payload. Values that fail canonical validation are dropped to null rather
// than passed through, matching the safe-denial principle.
//
// All properties expose only private init setters so `with`-mutation cannot bypass the
// canonicalization performed by Create(...). The static factory remains the only entry
// point for constructing a canonicalized rejection event.
public sealed partial record FolderCommandRejected : IRejectionEvent
{
    // The same limit FolderCanonicalSegmentIdentifier enforces for /process identifiers.
    public const int MaxCanonicalIdentifierLength = FoldersServerModule.MaxCanonicalIdentifierLength;

    private FolderCommandRejected(
        string code,
        string commandType,
        string? managedTenantId,
        string? organizationId,
        string? folderId,
        string? actorPrincipalId,
        string? correlationId,
        string? taskId,
        string? idempotencyKey)
    {
        Code = code;
        CommandType = commandType;
        ManagedTenantId = managedTenantId;
        OrganizationId = organizationId;
        FolderId = folderId;
        ActorPrincipalId = actorPrincipalId;
        CorrelationId = correlationId;
        TaskId = taskId;
        IdempotencyKey = idempotencyKey;
    }

    public string Code { get; private init; }

    public string CommandType { get; private init; }

    public string? ManagedTenantId { get; private init; }

    public string? OrganizationId { get; private init; }

    public string? FolderId { get; private init; }

    public string? ActorPrincipalId { get; private init; }

    public string? CorrelationId { get; private init; }

    public string? TaskId { get; private init; }

    public string? IdempotencyKey { get; private init; }

    // Sentinel emitted when commandType is neither a known canonical constant nor matches
    // the safe-identifier regex. Keeps unknown command-type rejections out of downstream
    // log/alert keyspaces while preserving the rejection event itself.
    public const string UnknownCommandTypeSentinel = "unknown_command_type";

    public static FolderCommandRejected Create(
        string code,
        string commandType,
        string? managedTenantId,
        string? organizationId,
        string? folderId,
        string? actorPrincipalId,
        string? correlationId,
        string? taskId,
        string? idempotencyKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentNullException.ThrowIfNull(commandType);

        // Whitelist: `code` must round-trip from a FolderResultCode enum name so downstream
        // log/alert systems see only known canonical values. This is a strict invariant —
        // every rejection emit-site passes `enumValue.ToString()` so a non-roundtripping
        // value here means a programming bug.
        if (!Enum.TryParse(code, ignoreCase: false, out FolderResultCode resultCode)
            || !Enum.IsDefined(resultCode)
            || !string.Equals(code, resultCode.ToString(), StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "Rejection events must carry an exact declared FolderResultCode name.",
                nameof(code));
        }

        // commandType is intentionally not whitelisted: the UnsupportedCommandType rejection
        // path is legitimately invoked with arbitrary caller-supplied command types. Use the
        // canonical safe-identifier filter; replace unknown shapes with a fixed sentinel so
        // the wire payload never carries arbitrary strings that downstream systems may key on.
        string normalizedCommandType = NormalizeCommandTypeForRejection(commandType);

        string? canonicalCorrelationId = CanonicalIdentifierOrNull(correlationId);
        string? canonicalTaskId = CanonicalIdentifierOrNull(taskId);
        string? canonicalIdempotencyKey = CanonicalIdentifierOrNull(idempotencyKey);

        // Emit a metadata-only trace tag when an identifier was supplied but failed the
        // canonical filter. Operators reading the trace can correlate the dropped-value
        // case without the offending identifier text leaking into the rejection payload.
        if (!string.IsNullOrWhiteSpace(correlationId) && canonicalCorrelationId is null)
        {
            Activity.Current?.SetTag("hexalith.folders.rejection.correlation_id_dropped", true);
        }

        if (!string.IsNullOrWhiteSpace(taskId) && canonicalTaskId is null)
        {
            Activity.Current?.SetTag("hexalith.folders.rejection.task_id_dropped", true);
        }

        if (!string.IsNullOrWhiteSpace(idempotencyKey) && canonicalIdempotencyKey is null)
        {
            Activity.Current?.SetTag("hexalith.folders.rejection.idempotency_key_dropped", true);
        }

        return new FolderCommandRejected(
            code: code,
            commandType: normalizedCommandType,
            managedTenantId: CanonicalIdentifierOrNull(managedTenantId),
            organizationId: CanonicalIdentifierOrNull(organizationId),
            folderId: CanonicalIdentifierOrNull(folderId),
            actorPrincipalId: CanonicalIdentifierOrNull(actorPrincipalId),
            correlationId: canonicalCorrelationId,
            taskId: canonicalTaskId,
            idempotencyKey: canonicalIdempotencyKey);
    }

    internal static string NormalizeCommandTypeForRejection(string commandType)
    {
        // Known canonical command types pass through untouched. Add to this guard when new
        // domain command types are wired through FolderDomainProcessor.
        if (string.Equals(commandType, FoldersServerModule.ArchiveFolderCommandType, StringComparison.Ordinal)
            || string.Equals(commandType, FoldersServerModule.ConfigureProviderBindingCommandType, StringComparison.Ordinal)
            || string.Equals(commandType, FoldersServerModule.CreateFolderCommandType, StringComparison.Ordinal)
            || string.Equals(commandType, FoldersServerModule.CreateRepositoryBackedFolderCommandType, StringComparison.Ordinal)
            || string.Equals(commandType, FoldersServerModule.GrantFolderAccessCommandType, StringComparison.Ordinal)
            || string.Equals(commandType, FoldersServerModule.RevokeFolderAccessCommandType, StringComparison.Ordinal)
            || string.Equals(commandType, FoldersServerModule.BindRepositoryCommandType, StringComparison.Ordinal)
            || string.Equals(commandType, FoldersServerModule.ConfigureBranchRefPolicyCommandType, StringComparison.Ordinal)
            || string.Equals(commandType, FoldersServerModule.PrepareWorkspaceCommandType, StringComparison.Ordinal)
            || string.Equals(commandType, FoldersServerModule.LockWorkspaceCommandType, StringComparison.Ordinal)
            || string.Equals(commandType, FoldersServerModule.ReleaseWorkspaceLockCommandType, StringComparison.Ordinal)
            || string.Equals(commandType, FoldersServerModule.MutateFilesCommandType, StringComparison.Ordinal)
            || string.Equals(commandType, FoldersServerModule.CommitWorkspaceCommandType, StringComparison.Ordinal))
        {
            return commandType;
        }

        // For unknown command types (legitimately reached via UnsupportedCommandType
        // rejections), require the value to fit a relaxed dotted-canonical shape that
        // matches actual command-type names (Hexalith.Folders.Commands.Foo) before allowing
        // it on the wire. Otherwise collapse to a fixed sentinel.
        if (!string.IsNullOrWhiteSpace(commandType)
            && commandType.Length <= MaxCanonicalIdentifierLength
            && CommandTypeRegex().IsMatch(commandType))
        {
            return commandType;
        }

        Activity.Current?.SetTag("hexalith.folders.rejection.command_type_dropped", true);
        return UnknownCommandTypeSentinel;
    }

    [GeneratedRegex("\\A[A-Za-z0-9._-]+\\z", RegexOptions.Compiled)]
    private static partial Regex CommandTypeRegex();

    // Preserves canonical lowercase segments and non-sensitive uppercase ULIDs / opaque identifiers
    // accepted at the /process boundary, while dropping secret-shaped or corpus-sentinel values to null.
    internal static string? CanonicalIdentifierOrNull(string? value)
        => FolderCanonicalSegmentIdentifier.IsProcessEvidence(value)
            && (FolderCanonicalSegmentIdentifier.IsLowercaseSegment(value)
                || (!FolderSensitiveDiagnosticDetector.IsSensitive(value!)
                    && FolderCommandValidator.IsSafeEvidenceIdentifier(value)))
            ? value
            : null;
}
