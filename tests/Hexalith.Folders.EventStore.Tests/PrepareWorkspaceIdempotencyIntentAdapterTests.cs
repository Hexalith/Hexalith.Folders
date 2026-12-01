using System.Text;
using System.Text.Json;

using Hexalith.EventStore.DomainService;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.EventStore.Tests;

/// <summary>Verifies canonical intent and fixed credential scope for PrepareWorkspace.</summary>
public sealed class PrepareWorkspaceIdempotencyIntentAdapterTests
{
    /// <summary>Equivalent payloads should produce the same canonical intent and fixed credential scope.</summary>
    [Fact]
    public void EquivalentPayloadsShouldProduceTheSameCanonicalIntent()
    {
        PrepareWorkspaceIdempotencyIntentAdapter adapter = new();
        IdempotencyCanonicalIntent first = adapter.CreateIntent(Command(
            """{"requestSchemaVersion":"v1","branchRefPolicyRef":"branch-policy-a","repositoryBindingId":"binding-a","taskId":"task-a","workspaceId":"workspace-a","workspacePolicyRef":"workspace-policy-a"}"""));
        IdempotencyCanonicalIntent second = adapter.CreateIntent(Command(
            """{"workspacePolicyRef":"workspace-policy-a","workspaceId":"workspace-a","taskId":"task-a","repositoryBindingId":"binding-a","branchRefPolicyRef":"branch-policy-a","requestSchemaVersion":"v1"}"""));

        Encoding.UTF8.GetString(first.SemanticPayload).ShouldBe(Encoding.UTF8.GetString(second.SemanticPayload));
        first.CanonicalTarget.ShouldBe("tenant-a/folders/folder-a");
        first.PolicyVersion.ShouldBe(FoldersCanonicalIntentBuilder.PolicyVersion);
        first.DelegatedTaskScope.ShouldBe("task-a");
        first.CredentialScope.ShouldBe("provider_binding");
        first.SemanticOptions!["semantic_payload_sha256"].ShouldBe(second.SemanticOptions!["semantic_payload_sha256"]);
    }

    /// <summary>Caller-selected invalid credential scopes must be rejected with JsonException.</summary>
    /// <param name="scope">The raw JSON value for <c>credentialScopeClass</c>.</param>
    [Theory]
    [InlineData("\"another_scope\"")]
    [InlineData("null")]
    [InlineData("42")]
    public void CallerSelectedCredentialScopeShouldBeRejected(string scope)
    {
        PrepareWorkspaceIdempotencyIntentAdapter adapter = new();
        string payload = $$"""{"requestSchemaVersion":"v1","taskId":"task-a","workspaceId":"workspace-a","credentialScopeClass":{{scope}}}""";

        _ = Should.Throw<JsonException>(() => adapter.CreateIntent(Command(payload)));
    }

    /// <summary>Credential scope must come from the fixed server policy and ignore extension overrides.</summary>
    [Fact]
    public void CredentialScopeShouldComeFromTheFixedServerPolicy()
    {
        PrepareWorkspaceIdempotencyIntentAdapter adapter = new();
        IdempotencyIntentCommand implicitCommand = Command(
            """{"requestSchemaVersion":"v1","branchRefPolicyRef":"branch-policy-a","repositoryBindingId":"binding-a","taskId":"task-a","workspaceId":"workspace-a","workspacePolicyRef":"workspace-policy-a"}""") with
        {
            Extensions = new Dictionary<string, string> { ["credentialScopeClass"] = "another_scope" },
        };
        IdempotencyIntentCommand explicitCommand = Command(
            """{"requestSchemaVersion":"v1","branchRefPolicyRef":"branch-policy-a","repositoryBindingId":"binding-a","taskId":"task-a","workspaceId":"workspace-a","workspacePolicyRef":"workspace-policy-a","credentialScopeClass":"provider_binding"}""");
        IdempotencyIntentCommand decoratedCommand = Command(
            """{"folderId":"folder-a","idempotencyKey":"key-a","branchRefPolicyRef":"branch-policy-a","repositoryBindingId":"binding-a","taskId":"task-a","workspaceId":"workspace-a","workspacePolicyRef":"workspace-policy-a"}""");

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
            "Hexalith.Folders.Commands.PrepareWorkspace",
            "tenant-a",
            "folders",
            "folder-a",
            Encoding.UTF8.GetBytes(payload),
            Extensions: null);
}
