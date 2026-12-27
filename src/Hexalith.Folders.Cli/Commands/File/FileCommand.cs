using System;
using System.CommandLine;
using System.IO;

using Hexalith.Folders.AdapterCore;
using Hexalith.Folders.Cli.Errors;
using Hexalith.Folders.Client.Convenience;
using Hexalith.Folders.Client.Generated;

namespace Hexalith.Folders.Cli.Commands.File;

/// <summary>
/// The <c>file</c> command group: add, change, and remove. <c>add</c>/<c>change</c> go through the Story 5.1
/// upload convenience (<see cref="FoldersFileUploadExtensions.UploadFileAsync(IClient, FileUploadDescriptor, ReadOnlyMemory{byte}, string, string, string, System.Threading.CancellationToken)"/>),
/// which selects the inline transport and signals <see cref="FileUploadStreamingRequiredException"/> for
/// over-boundary content; the CLI never hand-builds the <c>FileMutationRequest</c> union. File content is
/// read from a caller path (or stdin) and never echoed to any output channel.
/// </summary>
internal static class FileCommand
{
    /// <summary>The default timeout budget for reading local file or stdin bytes before upload dispatch.</summary>
    internal static readonly TimeSpan DefaultReadTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Creates the <c>file</c> group command.</summary>
    /// <param name="pipeline">The shared command pipeline.</param>
    /// <param name="global">The global options binding.</param>
    /// <returns>The configured command.</returns>
    public static Command Create(CommandPipeline pipeline, GlobalOptionsBinding global)
    {
        Command command = new("file", "Add, change, and remove files in a locked workspace.");
        command.Subcommands.Add(Upload("add", "Add a file (mutating).", FileMutationRequestFileOperationKind.Add, pipeline, global));
        command.Subcommands.Add(Upload("change", "Change a file (mutating).", FileMutationRequestFileOperationKind.Change, pipeline, global));
        command.Subcommands.Add(Remove(pipeline, global));
        return command;
    }

    /// <summary>Reads bounded local file bytes before invoking the SDK upload helper so transport errors stay unambiguous.</summary>
    /// <param name="client">The typed Folders client.</param>
    /// <param name="descriptor">The file upload descriptor.</param>
    /// <param name="content">The local content stream.</param>
    /// <param name="sourcing">The resolved mutation sourcing values.</param>
    /// <param name="readTimeout">The pre-dispatch local stream read timeout.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The accepted-command acknowledgement.</returns>
    internal static async Task<AcceptedCommand> ExecuteUploadAsync(
        IClient client,
        FileUploadDescriptor descriptor,
        Stream content,
        MutationSourcing sourcing,
        TimeSpan readTimeout,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(content);

        ReadOnlyMemory<byte> inlineContent = await ReadInlineContentAsync(content, readTimeout, cancellationToken)
            .ConfigureAwait(false);
        return await client
            .UploadFileAsync(descriptor, inlineContent, sourcing.IdempotencyKey, sourcing.CorrelationId, sourcing.TaskId, cancellationToken)
            .ConfigureAwait(false);
    }

    private static Command Upload(
        string name,
        string description,
        FileMutationRequestFileOperationKind kind,
        CommandPipeline pipeline,
        GlobalOptionsBinding global)
    {
        Option<string> folderId = CommandOptions.RequiredId("--folder-id", "Opaque folder identifier.");
        Option<string> workspaceId = CommandOptions.RequiredId("--workspace-id", "Opaque workspace identifier.");
        Option<string> operationId = CommandOptions.RequiredId("--operation-id", "Opaque per-file operation identifier.");
        Option<long> expectedFileVersion = new("--expected-file-version") { Description = "Caller-observed file version; zero for a new file.", Required = true };
        Option<long> expectedLockFence = new("--expected-lock-fence") { Description = "Caller-observed positive lock acquisition fence.", Required = true };
        Option<string> file = CommandOptions.RequiredValue("--file", "Path to the local file content, or - to read bytes from stdin.");
        Option<string> path = CommandOptions.RequiredValue("--path", "Workspace-root-relative normalized path.");
        Option<string> displayName = CommandOptions.RequiredValue("--display-name", "Human-readable file name.");
        Option<string> mediaType = CommandOptions.RequiredValue("--media-type", "RFC 6838 media type (type/subtype).");
        Option<string?> contentMediaType = new("--content-media-type") { Description = "Optional original media type when it differs from --media-type." };
        Option<string> pathPolicyClass = new("--path-policy-class") { Description = "Path policy classification.", DefaultValueFactory = _ => "metadata_only" };

        return CommandFactory.Mutation(
            name,
            description,
            pipeline,
            global,
            [folderId, workspaceId, operationId, expectedFileVersion, expectedLockFence, file, path, displayName, mediaType, contentMediaType, pathPolicyClass],
            async (parseResult, client, sourcing, ct) =>
            {
                if (parseResult.GetValue(expectedFileVersion) < 0 || parseResult.GetValue(expectedLockFence) <= 0)
                {
                    throw new CliUsageException("File upload requires an observed nonnegative version and positive lock fence.");
                }

                FileUploadDescriptor descriptor = new()
                {
                    ExpectedFileVersion = parseResult.GetValue(expectedFileVersion),
                    ExpectedLockFence = parseResult.GetValue(expectedLockFence),
                    FolderId = parseResult.GetValue(folderId)!,
                    WorkspaceId = parseResult.GetValue(workspaceId)!,
                    OperationId = parseResult.GetValue(operationId)!,
                    MediaType = parseResult.GetValue(mediaType)!,
                    ContentMediaType = parseResult.GetValue(contentMediaType),
                    FileOperationKind = kind,
                    PathMetadata = new PathMetadata
                    {
                        NormalizedPath = parseResult.GetValue(path)!,
                        DisplayName = parseResult.GetValue(displayName)!,
                        PathPolicyClass = ParsePolicyClass(parseResult.GetValue(pathPolicyClass)),
                        UnicodeNormalization = PathMetadataUnicodeNormalization.NFC,
                    },
                };

                using Stream content = OpenContent(parseResult.GetValue(file)!);
                return await ExecuteUploadAsync(client, descriptor, content, sourcing, DefaultReadTimeout, ct)
                    .ConfigureAwait(false);
            });
    }

    private static async Task<ReadOnlyMemory<byte>> ReadInlineContentAsync(
        Stream content,
        TimeSpan readTimeout,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            if (content.CanSeek && content.Length - content.Position > FileUpload.MaximumFileBytes)
            {
                throw new FileContentLimitExceededException(nameof(content));
            }

            int capacity = FileUpload.InlineTransportBoundaryBytes + 1;
            byte[] buffer = new byte[capacity];
            using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(readTimeout);
            int total;
            try
            {
                total = await content.ReadAtLeastAsync(buffer, capacity, throwOnEndOfStream: false, deadline.Token)
                    .AsTask().WaitAsync(deadline.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                throw new InputTimeoutException();
            }

            if (total > FileUpload.InlineTransportBoundaryBytes)
            {
                throw new FileUploadStreamingRequiredException();
            }

            return new ReadOnlyMemory<byte>(buffer, 0, total);
        }
        catch (IOException)
        {
            throw new CliUsageException("The --file content could not be read.");
        }
    }

    private static Command Remove(CommandPipeline pipeline, GlobalOptionsBinding global)
    {
        Option<string> folderId = CommandOptions.RequiredId("--folder-id", "Opaque folder identifier.");
        Option<string> workspaceId = CommandOptions.RequiredId("--workspace-id", "Opaque workspace identifier.");
        Option<string?> body = CommandOptions.Request();
        return CommandFactory.Mutation(
            "remove",
            "Remove a file (mutating). Supply the metadata-only removal body via --request.",
            pipeline,
            global,
            [folderId, workspaceId, body],
            async (parseResult, client, sourcing, ct) => await client.RemoveFileAsync(
                parseResult.GetValue(folderId)!,
                parseResult.GetValue(workspaceId)!,
                sourcing.IdempotencyKey,
                sourcing.CorrelationId,
                sourcing.TaskId,
                await CommandOptions.ReadRequiredBodyAsync<RemoveFileRequest>(parseResult.GetValue(body), ct).ConfigureAwait(false),
                ct).ConfigureAwait(false));
    }

    private static Stream OpenContent(string source)
    {
        try
        {
            if (source == "-")
            {
                return Console.OpenStandardInput();
            }

            return System.IO.File.OpenRead(source);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
        {
            // Metadata-only: never echo the path or content.
            throw new CliUsageException("The --file content could not be read.");
        }
    }

    private static PathMetadataPathPolicyClass ParsePolicyClass(string? value) => value switch
    {
        "content_allowed" => PathMetadataPathPolicyClass.Content_allowed,
        "metadata_only" => PathMetadataPathPolicyClass.Metadata_only,
        "excluded" => PathMetadataPathPolicyClass.Excluded,
        "restricted" => PathMetadataPathPolicyClass.Restricted,
        _ => throw new CliUsageException("The --path-policy-class value must be one canonical policy class."),
    };
}
