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

    /// <summary>Changing any semantic PrepareWorkspace field must alter the canonical intent digest.</summary>
    /// <param name="fieldName">The semantic property to vary.</param>
    /// <param name="alternateValue">The alternate value for the property.</param>
    [Theory]
    [InlineData("branchRefPolicyRef", "branch-policy-b")]
    [InlineData("repositoryBindingId", "binding-b")]
    [InlineData("taskId", "task-b")]
    [InlineData("workspaceId", "workspace-b")]
    [InlineData("workspacePolicyRef", "workspace-policy-b")]
    public void ChangingSemanticFieldShouldChangeCanonicalIntent(string fieldName, string alternateValue)
    {
        PrepareWorkspaceIdempotencyIntentAdapter adapter = new();
        Dictionary<string, string> baseline = new(StringComparer.Ordinal)
        {
            ["requestSchemaVersion"] = "v1",
            ["branchRefPolicyRef"] = "branch-policy-a",
            ["repositoryBindingId"] = "binding-a",
            ["taskId"] = "task-a",
            ["workspaceId"] = "workspace-a",
            ["workspacePolicyRef"] = "workspace-policy-a",
        };
        Dictionary<string, string> mutated = new(baseline, StringComparer.Ordinal)
        {
            [fieldName] = alternateValue,
        };

        IdempotencyCanonicalIntent first = adapter.CreateIntent(Command(JsonSerializer.Serialize(baseline)));
        IdempotencyCanonicalIntent second = adapter.CreateIntent(Command(JsonSerializer.Serialize(mutated)));

        first.SemanticOptions!["semantic_payload_sha256"].ShouldNotBe(second.SemanticOptions!["semantic_payload_sha256"]);
    }

    /// <summary>Caller-supplied credential scopes must be rejected with JsonException on legacy and decorated payloads.</summary>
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
        PrepareWorkspaceIdempotencyIntentAdapter adapter = new();
        string legacyPayload = $$$"""{"requestSchemaVersion":"v1","taskId":"task-a","workspaceId":"workspace-a","{{{propertyName}}}":{{{scope}}}}""";
        string decoratedPayload = $$$"""{"folderId":"folder-a","idempotencyKey":"key-a","taskId":"task-a","workspaceId":"workspace-a","{{{propertyName}}}":{{{scope}}}}""";

        _ = Should.Throw<JsonException>(() => adapter.CreateIntent(Command(legacyPayload)));
        _ = Should.Throw<JsonException>(() => adapter.CreateIntent(Command(decoratedPayload)));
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
        IdempotencyIntentCommand decoratedCommand = Command(
            """{"folderId":"folder-a","idempotencyKey":"key-a","branchRefPolicyRef":"branch-policy-a","repositoryBindingId":"binding-a","taskId":"task-a","workspaceId":"workspace-a","workspacePolicyRef":"workspace-policy-a"}""");

        IdempotencyCanonicalIntent implicitScope = adapter.CreateIntent(implicitCommand);
        IdempotencyCanonicalIntent decoratedScope = adapter.CreateIntent(decoratedCommand);

        implicitScope.CredentialScope.ShouldBe("provider_binding");
        decoratedScope.CredentialScope.ShouldBe("provider_binding");
        decoratedScope.SemanticPayload.ShouldBe(implicitScope.SemanticPayload);
        decoratedScope.SemanticOptions!["semantic_payload_sha256"].ShouldBe(implicitScope.SemanticOptions!["semantic_payload_sha256"]);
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
