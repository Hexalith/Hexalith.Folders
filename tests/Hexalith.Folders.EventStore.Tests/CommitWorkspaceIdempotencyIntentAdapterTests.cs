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

    [Theory]
    [InlineData("\"another_scope\"")]
    [InlineData("null")]
    [InlineData("42")]
    public void CallerSelectedCredentialScopeShouldBeRejected(string scope)
    {
        CommitWorkspaceIdempotencyIntentAdapter adapter = new();
        string payload = $$"""{"requestSchemaVersion":"v1","taskId":"task-a","workspaceId":"workspace-a","credentialScopeClass":{{scope}}}""";

        _ = Should.Throw<JsonException>(() => adapter.CreateIntent(Command(payload)));
    }

    [Fact]
    public void CredentialScopeShouldComeFromTheFixedServerPolicy()
    {
        CommitWorkspaceIdempotencyIntentAdapter adapter = new();
        IdempotencyIntentCommand implicitCommand = Command(
            """{"requestSchemaVersion":"v1","authorMetadataReference":"authorref_service","branchRefTarget":"branchref_primary","changedPathMetadataDigest":"digest_a","commitMessageClassification":"generated_summary","operationId":"operation-a","taskId":"task-a","workspaceId":"workspace-a"}""") with
        {
            Extensions = new Dictionary<string, string> { ["credentialScopeClass"] = "another_scope" },
        };
        IdempotencyIntentCommand explicitCommand = Command(
            """{"requestSchemaVersion":"v1","authorMetadataReference":"authorref_service","branchRefTarget":"branchref_primary","changedPathMetadataDigest":"digest_a","commitMessageClassification":"generated_summary","operationId":"operation-a","taskId":"task-a","workspaceId":"workspace-a","credentialScopeClass":"provider_binding"}""");
        IdempotencyIntentCommand decoratedCommand = Command(
            """{"folderId":"folder-a","idempotencyKey":"key-a","authorMetadataReference":"authorref_service","branchRefTarget":"branchref_primary","changedPathMetadataDigest":"digest_a","commitMessageClassification":"generated_summary","operationId":"operation-a","taskId":"task-a","workspaceId":"workspace-a"}""");

        IdempotencyCanonicalIntent implicitScope = adapter.CreateIntent(implicitCommand);
        IdempotencyCanonicalIntent explicitScope = adapter.CreateIntent(explicitCommand);
        IdempotencyCanonicalIntent decoratedScope = adapter.CreateIntent(decoratedCommand);

        implicitScope.CredentialScope.ShouldBe("provider_binding");
        explicitScope.CredentialScope.ShouldBe("provider_binding");
        decoratedScope.CredentialScope.ShouldBe("provider_binding");
        implicitScope.SemanticPayload.ShouldBe(explicitScope.SemanticPayload);
        implicitScope.SemanticOptions!["semantic_payload_sha256"].ShouldBe(explicitScope.SemanticOptions!["semantic_payload_sha256"]);
        decoratedScope.SemanticPayload.ShouldBe(implicitScope.SemanticPayload);
        decoratedScope.SemanticOptions!["semantic_payload_sha256"].ShouldBe(implicitScope.SemanticOptions["semantic_payload_sha256"]);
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
