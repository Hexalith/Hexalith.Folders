using System.Text;
using System.Text.Json;

using Hexalith.EventStore.DomainService;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.EventStore.Tests;

public sealed class MutateFilesIdempotencyIntentAdapterTests
{
    [Theory]
    [InlineData("expectedFileVersion")]
    [InlineData("expectedLockFence")]
    public void ExplicitVersionAndLockFencesBelongToCanonicalIntent(string field)
    {
        var adapter = new MutateFilesIdempotencyIntentAdapter();
        var first = adapter.CreateIntent(Command($$"""{"taskId":"task-a","workspaceId":"workspace-a","{{field}}":1}"""));
        var second = adapter.CreateIntent(Command($$"""{"taskId":"task-a","workspaceId":"workspace-a","{{field}}":2}"""));
        first.SemanticOptions!["semantic_payload_sha256"].ShouldNotBe(second.SemanticOptions!["semantic_payload_sha256"]);
    }

    [Fact]
    public void BatchItemsAreOrderedSemanticIntentAndExcludePhysicalReceipts()
    {
        var adapter = new MutateFilesIdempotencyIntentAdapter();
        string payload = """{"taskId":"task-a","workspaceId":"workspace-a","items":[{"operationId":"operation-a","contentHashReference":"hash-a","expectedFileVersion":0,"contentReceiptId":"receipt-a"},{"operationId":"operation-b","contentHashReference":"hash-b","expectedFileVersion":0}]}""";
        string Hash(string value) => adapter.CreateIntent(Command(value)).SemanticOptions!["semantic_payload_sha256"];
        Hash(payload).ShouldBe(Hash(payload.Replace("receipt-a", "receipt-b", StringComparison.Ordinal)));
        Hash(payload).ShouldNotBe(Hash(payload.Replace("hash-b", "hash-c", StringComparison.Ordinal)));
        Hash(payload).ShouldNotBe(Hash(payload.Replace("operation-a", "operation-c", StringComparison.Ordinal)));
        Hash(payload).ShouldNotBe(Hash(payload.Replace("\"expectedFileVersion\":0", "\"expectedFileVersion\":1", StringComparison.Ordinal)));
    }

    [Fact]
    public void EquivalentPathMetadataShouldProduceTheSameCanonicalIntent()
    {
        MutateFilesIdempotencyIntentAdapter adapter = new();
        IdempotencyCanonicalIntent first = adapter.CreateIntent(Command(
            """{"fileOperationKind":"add","operationId":"operation-a","workspaceId":"workspace-a","taskId":"task-a","contentHashReference":"hashref-a","pathMetadata":{"normalizedPath":"docs/readme.md","displayName":"readme.md","pathPolicyClass":"tenant_sensitive_document","unicodeNormalization":"NFC"}}"""));
        IdempotencyCanonicalIntent second = adapter.CreateIntent(Command(
            """{"contentHashReference":"hashref-a","fileOperationKind":"add","operationId":"operation-a","pathMetadata":{"unicodeNormalization":"NFC","pathPolicyClass":"tenant_sensitive_document","displayName":"readme.md","normalizedPath":"docs/readme.md"},"taskId":"task-a","workspaceId":"workspace-a"}"""));

        Encoding.UTF8.GetString(first.SemanticPayload).ShouldBe(Encoding.UTF8.GetString(second.SemanticPayload));
        first.CanonicalTarget.ShouldBe("tenant-a/folders/folder-a");
        first.PolicyVersion.ShouldBe(FoldersCanonicalIntentBuilder.PolicyVersion);
        first.CredentialScope.ShouldBe("provider_binding");
        first.SemanticOptions!["semantic_payload_sha256"].ShouldBe(second.SemanticOptions!["semantic_payload_sha256"]);
    }

    [Fact]
    public void DifferentFileOperationKindShouldChangeCanonicalIntent()
    {
        MutateFilesIdempotencyIntentAdapter adapter = new();
        IdempotencyCanonicalIntent first = adapter.CreateIntent(Command(
            """{"fileOperationKind":"add","operationId":"operation-a","workspaceId":"workspace-a","taskId":"task-a","contentHashReference":"hashref-a","pathMetadata":{"normalizedPath":"docs/readme.md","displayName":"readme.md","pathPolicyClass":"tenant_sensitive_document","unicodeNormalization":"NFC"}}"""));
        IdempotencyCanonicalIntent second = adapter.CreateIntent(Command(
            """{"fileOperationKind":"remove","operationId":"operation-a","workspaceId":"workspace-a","taskId":"task-a","contentHashReference":"hashref-a","pathMetadata":{"normalizedPath":"docs/readme.md","displayName":"readme.md","pathPolicyClass":"tenant_sensitive_document","unicodeNormalization":"NFC"}}"""));

        Encoding.UTF8.GetString(first.SemanticPayload).ShouldNotBe(Encoding.UTF8.GetString(second.SemanticPayload));
    }

    [Theory]
    [InlineData("""{"taskId":"task-a","TaskId":"task-b"}""")]
    [InlineData("""{"taskId":"task-a","pathMetadata":{"normalizedPath":"a","normalizedPath":"b"}}""")]
    [InlineData("""{"taskId":"task-a","pathMetadata":[{"normalizedPath":"a","normalizedPath":"b"}]}""")]
    public void DuplicateJsonPropertiesShouldBeRejectedBeforeCanonicalIntent(string payload)
    {
        MutateFilesIdempotencyIntentAdapter adapter = new();

        _ = Should.Throw<JsonException>(() => adapter.CreateIntent(Command(payload)));
    }

    [Fact]
    public void ExtensionOnlyTaskScopeShouldBeRejected()
    {
        MutateFilesIdempotencyIntentAdapter adapter = new();
        IdempotencyIntentCommand command = Command("""{"fileOperationKind":"add","workspaceId":"workspace-a"}""")
            with
        { Extensions = new Dictionary<string, string> { ["taskId"] = "task-a" } };

        _ = Should.Throw<JsonException>(() => adapter.CreateIntent(command));
    }

    [Theory]
    [InlineData("42")]
    [InlineData("true")]
    [InlineData("{}")]
    [InlineData("[]")]
    public void NonStringTaskScopeShouldBeRejected(string task)
    {
        MutateFilesIdempotencyIntentAdapter adapter = new();

        _ = Should.Throw<JsonException>(() => adapter.CreateIntent(Command($$"""{"taskId":{{task}}}""")));
    }

    [Fact]
    public void ConflictingExtensionTaskScopeShouldBeRejected()
    {
        MutateFilesIdempotencyIntentAdapter adapter = new();
        IdempotencyIntentCommand command = Command("""{"taskId":"task-a","fileOperationKind":"add","workspaceId":"workspace-a"}""")
            with
        { Extensions = new Dictionary<string, string> { ["taskId"] = "task-b" } };

        _ = Should.Throw<JsonException>(() => adapter.CreateIntent(command));
    }

    [Fact]
    public void NullAndOmissionRemainDistinctWhileTransportChangesDoNot()
    {
        MutateFilesIdempotencyIntentAdapter adapter = new();
        IdempotencyCanonicalIntent omitted = adapter.CreateIntent(Command(
            """{"taskId":"task-a","workspaceId":"workspace-a","fileOperationKind":"remove","transportOperation":"metadataOnlyRemoval"}"""));
        IdempotencyCanonicalIntent explicitNull = adapter.CreateIntent(Command(
            """{"taskId":"task-a","workspaceId":"workspace-a","fileOperationKind":"remove","transportOperation":"metadataOnlyRemoval","contentHashReference":null}"""));
        IdempotencyCanonicalIntent changedTransport = adapter.CreateIntent(Command(
            """{"taskId":"task-a","workspaceId":"workspace-a","fileOperationKind":"remove","transportOperation":"other"}"""));

        omitted.SemanticPayload.ShouldBe(explicitNull.SemanticPayload);
        omitted.SemanticOptions!["semantic_payload_sha256"].ShouldNotBe(explicitNull.SemanticOptions!["semantic_payload_sha256"]);
        omitted.SemanticOptions["semantic_payload_sha256"].ShouldBe(changedTransport.SemanticOptions!["semantic_payload_sha256"]);
    }

    [Fact]
    public void SameSemanticFileMutationWithDifferentRetryTransportHasEquivalentIntent()
    {
        MutateFilesIdempotencyIntentAdapter adapter = new();
        IdempotencyCanonicalIntent first = adapter.CreateIntent(Command(
            """{"requestSchemaVersion":"v1","workspaceId":"workspace-a","operationId":"operation-a","fileOperationKind":"add","pathMetadata":{"normalizedPath":"docs/readme.md","displayName":"readme.md","pathPolicyClass":"tenant_sensitive_document","unicodeNormalization":"NFC"},"contentHashReference":"sha256:a","byteLength":12,"mediaType":"text/plain","taskId":"task-a","transportOperation":"PutFileInline","transportEvidenceKind":"inline_decoded","observedByteLength":12}"""));
        IdempotencyCanonicalIntent retried = adapter.CreateIntent(Command(
            """{"taskId":"task-a","mediaType":"text/plain","byteLength":12,"contentHashReference":"sha256:a","pathMetadata":{"unicodeNormalization":"NFC","pathPolicyClass":"tenant_sensitive_document","displayName":"readme.md","normalizedPath":"docs/readme.md"},"fileOperationKind":"add","operationId":"operation-a","workspaceId":"workspace-a","requestSchemaVersion":"v1","transportOperation":"PutFileStream","transportEvidenceKind":"stream_observed","observedByteLength":13,"retryTransportMetadata":"second-attempt"}"""));

        first.SemanticPayload.ShouldBe(retried.SemanticPayload);
        first.SemanticOptions!["semantic_payload_sha256"].ShouldBe(retried.SemanticOptions!["semantic_payload_sha256"]);
    }

    /// <summary>Caller-supplied credential scopes must be rejected across legacy, batch, and decorated payload shapes.</summary>
    /// <param name="propertyName">The JSON property name carrying the scope.</param>
    /// <param name="scope">The raw JSON value for the scope property.</param>
    [Theory]
    [InlineData("credentialScopeClass", "\"provider_binding\"")]
    [InlineData("credentialScopeClass", "\"another_scope\"")]
    [InlineData("credentialScopeClass", "\"\"")]
    [InlineData("credentialScopeClass", "\" provider_binding \"")]
    [InlineData("credentialScopeClass", "null")]
    [InlineData("credentialScopeClass", "42")]
    [InlineData("credentialScopeClass", "true")]
    [InlineData("credentialScopeClass", "{}")]
    [InlineData("credentialScopeClass", "[]")]
    [InlineData("CredentialScopeClass", "\"provider_binding\"")]
    [InlineData("CredentialScopeClass", "\"another_scope\"")]
    public void CallerSelectedCredentialScopeShouldBeRejectedAcrossAllPayloadShapes(string propertyName, string scope)
    {
        MutateFilesIdempotencyIntentAdapter adapter = new();
        string legacySingle = $$$"""{"requestSchemaVersion":"v1","taskId":"task-a","workspaceId":"workspace-a","fileOperationKind":"add","operationId":"operation-a","{{{propertyName}}}":{{{scope}}}}""";
        string legacyBatchRoot = $$$"""{"taskId":"task-a","workspaceId":"workspace-a","{{{propertyName}}}":{{{scope}}},"items":[{"operationId":"operation-a","contentHashReference":"hash-a"}]}""";
        string legacyBatchItem = $$$"""{"taskId":"task-a","workspaceId":"workspace-a","items":[{"operationId":"operation-a","contentHashReference":"hash-a","{{{propertyName}}}":{{{scope}}}}]}""";
        string decoratedSingle = $$$"""{"folderId":"folder-a","workspaceId":"workspace-a","taskId":"task-a","{{{propertyName}}}":{{{scope}}},"changes":[{"operationId":"operation-a","fileOperationKind":"add","pathMetadata":{"normalizedPath":"docs/readme.md","displayName":"readme.md","pathPolicyClass":"content_allowed","unicodeNormalization":"NFC"},"contentHashReference":"sha256:a","byteLength":12}]}""";
        string decoratedSingleItem = $$$"""{"folderId":"folder-a","workspaceId":"workspace-a","taskId":"task-a","changes":[{"operationId":"operation-a","fileOperationKind":"add","{{{propertyName}}}":{{{scope}}},"pathMetadata":{"normalizedPath":"docs/readme.md","displayName":"readme.md","pathPolicyClass":"content_allowed","unicodeNormalization":"NFC"},"contentHashReference":"sha256:a","byteLength":12}]}""";
        string decoratedMulti = $$$"""{"folderId":"folder-a","workspaceId":"workspace-a","taskId":"task-a","{{{propertyName}}}":{{{scope}}},"changes":[{"operationId":"operation-a","fileOperationKind":"add","pathMetadata":{"normalizedPath":"docs/a.md","displayName":"a.md","pathPolicyClass":"content_allowed","unicodeNormalization":"NFC"},"contentHashReference":"sha256:a","byteLength":12},{"operationId":"operation-b","fileOperationKind":"remove","pathMetadata":{"normalizedPath":"docs/b.md","displayName":"b.md","pathPolicyClass":"content_allowed","unicodeNormalization":"NFC"}}]}""";
        string decoratedMultiItem = $$$"""{"folderId":"folder-a","workspaceId":"workspace-a","taskId":"task-a","changes":[{"operationId":"operation-a","fileOperationKind":"add","pathMetadata":{"normalizedPath":"docs/a.md","displayName":"a.md","pathPolicyClass":"content_allowed","unicodeNormalization":"NFC"},"contentHashReference":"sha256:a","byteLength":12},{"operationId":"operation-b","fileOperationKind":"remove","{{{propertyName}}}":{{{scope}}},"pathMetadata":{"normalizedPath":"docs/b.md","displayName":"b.md","pathPolicyClass":"content_allowed","unicodeNormalization":"NFC"}}]}""";

        _ = Should.Throw<JsonException>(() => adapter.CreateIntent(Command(legacySingle)));
        _ = Should.Throw<JsonException>(() => adapter.CreateIntent(Command(legacyBatchRoot)));
        _ = Should.Throw<JsonException>(() => adapter.CreateIntent(Command(legacyBatchItem)));
        _ = Should.Throw<JsonException>(() => adapter.CreateIntent(Command(decoratedSingle)));
        _ = Should.Throw<JsonException>(() => adapter.CreateIntent(Command(decoratedSingleItem)));
        _ = Should.Throw<JsonException>(() => adapter.CreateIntent(Command(decoratedMulti)));
        _ = Should.Throw<JsonException>(() => adapter.CreateIntent(Command(decoratedMultiItem)));
    }

    /// <summary>Credential scope must come from the fixed server policy across legacy, batch, and decorated shapes.</summary>
    [Fact]
    public void CredentialScopeShouldComeFromTheFixedServerPolicyAcrossAllPayloadShapes()
    {
        MutateFilesIdempotencyIntentAdapter adapter = new();
        Dictionary<string, string> extensionOverride = new() { ["credentialScopeClass"] = "another_scope" };

        IdempotencyCanonicalIntent legacyImplicit = adapter.CreateIntent(Command(
            """{"requestSchemaVersion":"v1","taskId":"task-a","workspaceId":"workspace-a","fileOperationKind":"add","operationId":"operation-a","contentHashReference":"sha256:a","byteLength":12,"mediaType":"text/plain","pathMetadata":{"normalizedPath":"docs/readme.md","displayName":"readme.md","pathPolicyClass":"content_allowed","unicodeNormalization":"NFC"}}""") with
        {
            Extensions = extensionOverride,
        });
        IdempotencyCanonicalIntent legacyBatch = adapter.CreateIntent(Command(
            """{"taskId":"task-a","workspaceId":"workspace-a","items":[{"operationId":"operation-a","contentHashReference":"hash-a","expectedFileVersion":0}]}""") with
        {
            Extensions = extensionOverride,
        });
        IdempotencyCanonicalIntent singleChangeImplicit = adapter.CreateIntent(Command(
            """{"folderId":"folder-a","workspaceId":"workspace-a","taskId":"task-a","changes":[{"operationId":"operation-a","fileOperationKind":"add","pathMetadata":{"normalizedPath":"docs/readme.md","displayName":"readme.md","pathPolicyClass":"content_allowed","unicodeNormalization":"NFC"},"contentHashReference":"sha256:a","byteLength":12,"inlineContent":{"mediaType":"text/plain","contentBytes":"aGVsbG8="}}]}""") with
        {
            Extensions = extensionOverride,
        });
        IdempotencyCanonicalIntent multiChangeImplicit = adapter.CreateIntent(Command(
            """{"folderId":"folder-a","workspaceId":"workspace-a","taskId":"task-a","changes":[{"operationId":"operation-a","fileOperationKind":"add","pathMetadata":{"normalizedPath":"docs/a.md","displayName":"a.md","pathPolicyClass":"content_allowed","unicodeNormalization":"NFC"},"contentHashReference":"sha256:a","byteLength":12},{"operationId":"operation-b","fileOperationKind":"remove","pathMetadata":{"normalizedPath":"docs/b.md","displayName":"b.md","pathPolicyClass":"content_allowed","unicodeNormalization":"NFC"}}]}""") with
        {
            Extensions = extensionOverride,
        });

        legacyImplicit.CredentialScope.ShouldBe("provider_binding");
        legacyBatch.CredentialScope.ShouldBe("provider_binding");
        singleChangeImplicit.CredentialScope.ShouldBe("provider_binding");
        singleChangeImplicit.SemanticPayload.ShouldBe(legacyImplicit.SemanticPayload);
        singleChangeImplicit.SemanticOptions!["semantic_payload_sha256"].ShouldBe(legacyImplicit.SemanticOptions!["semantic_payload_sha256"]);
        multiChangeImplicit.CredentialScope.ShouldBe("provider_binding");
    }

    private static IdempotencyIntentCommand Command(string payload)
        => new(
            "Hexalith.Folders.Commands.MutateFiles",
            "tenant-a",
            "folders",
            "folder-a",
            Encoding.UTF8.GetBytes(payload),
            Extensions: null);
}
