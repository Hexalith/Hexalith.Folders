using System.Text;
using System.Text.Json;

using Hexalith.EventStore.DomainService;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.EventStore.Tests;

public sealed class CommitWorkspaceIdempotencyIntentAdapterTests
{
    [Fact]
    public void EquivalentPayloadsShouldProduceTheSameCanonicalIntent()
    {
        CommitWorkspaceIdempotencyIntentAdapter adapter = new();
        IdempotencyCanonicalIntent first = adapter.CreateIntent(Command(
            """{"authorMetadataReference":"authorref_service","branchRefTarget":"branchref_primary","changedPathMetadataDigest":"digest_a","commitMessageClassification":"generated_summary","operationId":"operation-a","taskId":"task-a","workspaceId":"workspace-a"}"""));
        IdempotencyCanonicalIntent second = adapter.CreateIntent(Command(
            """{"workspaceId":"workspace-a","taskId":"task-a","operationId":"operation-a","commitMessageClassification":"generated_summary","changedPathMetadataDigest":"digest_a","branchRefTarget":"branchref_primary","authorMetadataReference":"authorref_service"}"""));

        Encoding.UTF8.GetString(first.SemanticPayload).ShouldBe(Encoding.UTF8.GetString(second.SemanticPayload));
        first.CanonicalTarget.ShouldBe("tenant-a/folders/folder-a");
        first.PolicyVersion.ShouldBe(FoldersCanonicalIntentBuilder.PolicyVersion);
        first.CredentialScope.ShouldBe("provider_binding");
    }

    [Fact]
    public void DifferentBranchRefTargetShouldChangeCanonicalIntent()
    {
        CommitWorkspaceIdempotencyIntentAdapter adapter = new();
        IdempotencyCanonicalIntent first = adapter.CreateIntent(Command(
            """{"authorMetadataReference":"authorref_service","branchRefTarget":"branchref_primary","changedPathMetadataDigest":"digest_a","commitMessageClassification":"generated_summary","operationId":"operation-a","taskId":"task-a","workspaceId":"workspace-a"}"""));
        IdempotencyCanonicalIntent second = adapter.CreateIntent(Command(
            """{"authorMetadataReference":"authorref_service","branchRefTarget":"branchref_feature","changedPathMetadataDigest":"digest_a","commitMessageClassification":"generated_summary","operationId":"operation-a","taskId":"task-a","workspaceId":"workspace-a"}"""));

        Encoding.UTF8.GetString(first.SemanticPayload).ShouldNotBe(Encoding.UTF8.GetString(second.SemanticPayload));
    }

    /// <summary>Caller-supplied credential scopes must be rejected on both legacy and decorated payloads.</summary>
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
    public void CallerSelectedCredentialScopeShouldBeRejected(string propertyName, string scope)
    {
        CommitWorkspaceIdempotencyIntentAdapter adapter = new();
        string legacyPayload = $$$"""{"requestSchemaVersion":"v1","taskId":"task-a","workspaceId":"workspace-a","{{{propertyName}}}":{{{scope}}}}""";
        string decoratedPayload = $$$"""{"folderId":"folder-a","idempotencyKey":"key-a","taskId":"task-a","workspaceId":"workspace-a","{{{propertyName}}}":{{{scope}}}}""";

        _ = Should.Throw<JsonException>(() => adapter.CreateIntent(Command(legacyPayload)));
        _ = Should.Throw<JsonException>(() => adapter.CreateIntent(Command(decoratedPayload)));
    }

    /// <summary>Credential scope must come from the fixed server policy and ignore extension overrides.</summary>
    [Fact]
    public void CredentialScopeShouldComeFromTheFixedServerPolicy()
    {
        CommitWorkspaceIdempotencyIntentAdapter adapter = new();
        IdempotencyIntentCommand implicitCommand = Command(
            """{"requestSchemaVersion":"v1","authorMetadataReference":"authorref_service","branchRefTarget":"branchref_primary","changedPathMetadataDigest":"digest_a","commitMessageClassification":"generated_summary","operationId":"operation-a","taskId":"task-a","workspaceId":"workspace-a"}""") with
        {
            Extensions = new Dictionary<string, string> { ["credentialScopeClass"] = "another_scope" },
        };
        IdempotencyIntentCommand decoratedCommand = Command(
            """{"folderId":"folder-a","idempotencyKey":"key-a","authorMetadataReference":"authorref_service","branchRefTarget":"branchref_primary","changedPathMetadataDigest":"digest_a","commitMessageClassification":"generated_summary","operationId":"operation-a","taskId":"task-a","workspaceId":"workspace-a"}""");

        IdempotencyCanonicalIntent implicitScope = adapter.CreateIntent(implicitCommand);
        IdempotencyCanonicalIntent decoratedScope = adapter.CreateIntent(decoratedCommand);

        implicitScope.CredentialScope.ShouldBe("provider_binding");
        decoratedScope.CredentialScope.ShouldBe("provider_binding");
        decoratedScope.SemanticPayload.ShouldBe(implicitScope.SemanticPayload);
        decoratedScope.SemanticOptions!["semantic_payload_sha256"].ShouldBe(implicitScope.SemanticOptions!["semantic_payload_sha256"]);
    }

    private static IdempotencyIntentCommand Command(string payload)
        => new(
            "Hexalith.Folders.Commands.CommitWorkspace",
            "tenant-a",
            "folders",
            "folder-a",
            Encoding.UTF8.GetBytes(payload),
            Extensions: null);
}
