using System.CommandLine;

using Hexalith.Folders.Client.Generated;

namespace Hexalith.Folders.Cli.Commands.Context;

/// <summary>
/// The <c>context</c> command group: file-tree, metadata, search, glob, range-read, index-search, and
/// indexing-status queries over a prepared workspace. Task-scoped operations require <c>--task-id</c>;
/// <c>indexing-status</c> is not task-scoped (folder + optional freshness only). None accepts an
/// idempotency key. Range-read results carry authorized content, which the metadata-only renderer drops
/// from all output.
/// </summary>
internal static class ContextCommand
{
    /// <summary>Creates the <c>context</c> group command.</summary>
    /// <param name="pipeline">The shared command pipeline.</param>
    /// <param name="global">The global options binding.</param>
    /// <returns>The configured command.</returns>
    public static Command Create(CommandPipeline pipeline, GlobalOptionsBinding global)
    {
        Command command = new("context", "Query file context (tree, metadata, search, glob, range).");

        Option<string> listFolderId = CommandOptions.RequiredId("--folder-id", "Opaque folder identifier.");
        Option<string> listWorkspaceId = CommandOptions.RequiredId("--workspace-id", "Opaque workspace identifier.");
        Option<string?> listFreshness = CommandOptions.Freshness();
        Option<string?> listCursor = CommandOptions.Cursor();
        Option<int?> listLimit = CommandOptions.Limit();
        command.Subcommands.Add(CommandFactory.Query(
            "list",
            "List folder files (query; requires --task-id).",
            pipeline,
            global,
            taskIdRequired: true,
            [listFolderId, listWorkspaceId, listFreshness, listCursor, listLimit],
            (parseResult, client, sourcing, ct) => CommandFactory.AsObject(client.ListFolderFilesAsync(
                parseResult.GetValue(listFolderId)!,
                parseResult.GetValue(listWorkspaceId)!,
                sourcing.CorrelationId,
                sourcing.TaskId!,
                CommandOptions.ParseFreshness(parseResult.GetValue(listFreshness), "ListFolderFiles"),
                parseResult.GetValue(listCursor)!,
                parseResult.GetValue(listLimit),
                ct))));

        command.Subcommands.Add(BodyQuery(
            "metadata",
            "Get folder file metadata (query; requires --task-id).",
            "GetFolderFileMetadata",
            pipeline,
            global,
            static async (parseResult, client, sourcing, folderId, workspaceId, freshness, body, ct) => await
                client.GetFolderFileMetadataAsync(
                    folderId,
                    workspaceId,
                    sourcing.CorrelationId,
                    sourcing.TaskId!,
                    freshness,
                    await CommandOptions.ReadRequiredBodyAsync<FileMetadataRequest>(body, ct).ConfigureAwait(false),
                    ct).ConfigureAwait(false)));

        command.Subcommands.Add(BodyQuery(
            "search",
            "Search folder files (query; requires --task-id).",
            "SearchFolderFiles",
            pipeline,
            global,
            static async (parseResult, client, sourcing, folderId, workspaceId, freshness, body, ct) => await
                client.SearchFolderFilesAsync(
                    folderId,
                    workspaceId,
                    sourcing.CorrelationId,
                    sourcing.TaskId!,
                    freshness,
                    await CommandOptions.ReadRequiredBodyAsync<FileSearchRequest>(body, ct).ConfigureAwait(false),
                    ct).ConfigureAwait(false)));

        command.Subcommands.Add(BodyQuery(
            "glob",
            "Glob folder files (query; requires --task-id).",
            "GlobFolderFiles",
            pipeline,
            global,
            static async (parseResult, client, sourcing, folderId, workspaceId, freshness, body, ct) => await
                client.GlobFolderFilesAsync(
                    folderId,
                    workspaceId,
                    sourcing.CorrelationId,
                    sourcing.TaskId!,
                    freshness,
                    await CommandOptions.ReadRequiredBodyAsync<FileGlobRequest>(body, ct).ConfigureAwait(false),
                    ct).ConfigureAwait(false)));

        command.Subcommands.Add(BodyQuery(
            "read-range",
            "Read a file byte range (query; requires --task-id). Content is never printed (metadata-only).",
            "ReadFileRange",
            pipeline,
            global,
            static async (parseResult, client, sourcing, folderId, workspaceId, freshness, body, ct) => await
                client.ReadFileRangeAsync(
                    folderId,
                    workspaceId,
                    sourcing.CorrelationId,
                    sourcing.TaskId!,
                    freshness,
                    await CommandOptions.ReadRequiredBodyAsync<FileRangeReadRequest>(body, ct).ConfigureAwait(false),
                    ct).ConfigureAwait(false)));

        command.Subcommands.Add(BodyQuery(
            "index-search",
            "Search the authorized Folders semantic index (query; requires --task-id). Metadata-only output.",
            "SearchFolderIndexedFiles",
            pipeline,
            global,
            static async (parseResult, client, sourcing, folderId, workspaceId, freshness, body, ct) => await
                client.SearchFolderIndexedFilesAsync(
                    folderId,
                    workspaceId,
                    sourcing.CorrelationId,
                    sourcing.TaskId!,
                    freshness,
                    await CommandOptions.ReadRequiredBodyAsync<ContextIndexSearchRequest>(body, ct).ConfigureAwait(false),
                    ct).ConfigureAwait(false)));

        Option<string> indexingStatusFolderId = CommandOptions.RequiredId("--folder-id", "Opaque folder identifier.");
        Option<string?> indexingStatusFreshness = CommandOptions.Freshness();
        command.Subcommands.Add(CommandFactory.Query(
            "indexing-status",
            "Inspect the metadata-only semantic-indexing status of a folder's file versions (query). Not task-scoped.",
            pipeline,
            global,
            taskIdRequired: false,
            [indexingStatusFolderId, indexingStatusFreshness],
            (parseResult, client, sourcing, ct) => CommandFactory.AsObject(client.GetFolderIndexingStatusAsync(
                parseResult.GetValue(indexingStatusFolderId)!,
                sourcing.CorrelationId,
                null,
                CommandOptions.ParseFreshness(parseResult.GetValue(indexingStatusFreshness), "GetFolderIndexingStatus"),
                ct))));

        return command;
    }

    private static Command BodyQuery(
        string name,
        string description,
        string operationId,
        CommandPipeline pipeline,
        GlobalOptionsBinding global,
        System.Func<System.CommandLine.ParseResult, IClient, QuerySourcing, string, string, ReadConsistencyClass?, string?, System.Threading.CancellationToken, System.Threading.Tasks.Task<object?>> invoke)
    {
        Option<string> folderId = CommandOptions.RequiredId("--folder-id", "Opaque folder identifier.");
        Option<string> workspaceId = CommandOptions.RequiredId("--workspace-id", "Opaque workspace identifier.");
        Option<string?> freshness = CommandOptions.Freshness();
        Option<string?> body = CommandOptions.Request();
        return CommandFactory.Query(
            name,
            description,
            pipeline,
            global,
            taskIdRequired: true,
            [folderId, workspaceId, freshness, body],
            (parseResult, client, sourcing, ct) => invoke(
                parseResult,
                client,
                sourcing,
                parseResult.GetValue(folderId)!,
                parseResult.GetValue(workspaceId)!,
                CommandOptions.ParseFreshness(parseResult.GetValue(freshness), operationId),
                parseResult.GetValue(body),
                ct));
    }
}
