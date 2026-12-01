using System.Text;
using System.Text.Json;

using Hexalith.EventStore.DomainService;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.EventStore.Tests;

/// <summary>Verifies canonical intent and fixed credential scope for ConfigureBranchRefPolicy.</summary>
public sealed class ConfigureBranchRefPolicyIdempotencyIntentAdapterTests
{
    /// <summary>Equivalent payloads should produce the same canonical intent and fixed credential scope.</summary>
    [Fact]
    public void EquivalentPayloadsShouldProduceTheSameCanonicalIntent()
    {
        ConfigureBranchRefPolicyIdempotencyIntentAdapter adapter = new();
        IdempotencyCanonicalIntent first = adapter.CreateIntent(Command(
            """{"requestSchemaVersion":"v1","repositoryBindingId":"binding-a","policyRef":"policy-a","defaultRef":"branch_ref_main","allowedRefPatterns":["branch_ref_main","branch_ref_dev"],"protectedRefPatterns":["branch_ref_prod"]}"""));
        IdempotencyCanonicalIntent second = adapter.CreateIntent(Command(
            """{"protectedRefPatterns":["branch_ref_prod"],"allowedRefPatterns":["branch_ref_dev","branch_ref_main"],"defaultRef":"branch_ref_main","policyRef":"policy-a","repositoryBindingId":"binding-a","requestSchemaVersion":"v1"}"""));

        Encoding.UTF8.GetString(first.SemanticPayload).ShouldBe(Encoding.UTF8.GetString(second.SemanticPayload));
        first.CanonicalTarget.ShouldBe("tenant-a/folders/folder-a");
        first.PolicyVersion.ShouldBe(FoldersCanonicalIntentBuilder.PolicyVersion);
        first.CredentialScope.ShouldBe("provider_binding");
        first.SemanticOptions!["semantic_payload_sha256"].ShouldBe(second.SemanticOptions!["semantic_payload_sha256"]);
    }

    /// <summary>Caller-selected invalid credential scopes must be rejected with JsonException on both flat and nested shapes.</summary>
    /// <param name="scope">The raw JSON value for <c>credentialScopeClass</c>.</param>
    [Theory]
    [InlineData("\"another_scope\"")]
    [InlineData("null")]
    [InlineData("42")]
    public void CallerSelectedCredentialScopeShouldBeRejected(string scope)
    {
        ConfigureBranchRefPolicyIdempotencyIntentAdapter adapter = new();
        string flatPayload = $$"""{"requestSchemaVersion":"v1","repositoryBindingId":"binding-a","policyRef":"policy-a","credentialScopeClass":{{scope}}}""";
        string nestedPayload = $$"""{"requestSchemaVersion":"v1","repositoryBindingId":"binding-a","branchRefPolicy":{"policyRef":"policy-a","defaultRef":"branch_ref_main"},"credentialScopeClass":{{scope}}}""";

        _ = Should.Throw<JsonException>(() => adapter.CreateIntent(Command(flatPayload)));
        _ = Should.Throw<JsonException>(() => adapter.CreateIntent(Command(nestedPayload)));
    }

    /// <summary>Credential scope must come from the fixed server policy and ignore extension overrides.</summary>
    [Fact]
    public void CredentialScopeShouldComeFromTheFixedServerPolicy()
    {
        ConfigureBranchRefPolicyIdempotencyIntentAdapter adapter = new();
        Dictionary<string, string> extensionOverride = new() { ["credentialScopeClass"] = "another_scope" };

        IdempotencyCanonicalIntent flatImplicit = adapter.CreateIntent(Command(
            """{"requestSchemaVersion":"v1","repositoryBindingId":"binding-a","policyRef":"policy-a","defaultRef":"branch_ref_main","allowedRefPatterns":["branch_ref_main"],"protectedRefPatterns":["branch_ref_prod"]}""") with
        {
            Extensions = extensionOverride,
        });
        IdempotencyCanonicalIntent flatExplicit = adapter.CreateIntent(Command(
            """{"requestSchemaVersion":"v1","repositoryBindingId":"binding-a","policyRef":"policy-a","defaultRef":"branch_ref_main","allowedRefPatterns":["branch_ref_main"],"protectedRefPatterns":["branch_ref_prod"],"credentialScopeClass":"provider_binding"}"""));
        IdempotencyCanonicalIntent decoratedFlat = adapter.CreateIntent(Command(
            """{"folderId":"folder-a","idempotencyKey":"key-a","repositoryBindingId":"binding-a","policyRef":"policy-a","defaultRef":"branch_ref_main","allowedRefPatterns":["branch_ref_main"],"protectedRefPatterns":["branch_ref_prod"]}"""));

        IdempotencyCanonicalIntent nestedImplicit = adapter.CreateIntent(Command(
            """{"requestSchemaVersion":"v1","repositoryBindingId":"binding-a","branchRefPolicy":{"policyRef":"policy-a","defaultRef":"branch_ref_main","allowedRefPatterns":["branch_ref_main"],"protectedRefPatterns":["branch_ref_prod"]}}""") with
        {
            Extensions = extensionOverride,
        });
        IdempotencyCanonicalIntent nestedExplicit = adapter.CreateIntent(Command(
            """{"requestSchemaVersion":"v1","repositoryBindingId":"binding-a","branchRefPolicy":{"policyRef":"policy-a","defaultRef":"branch_ref_main","allowedRefPatterns":["branch_ref_main"],"protectedRefPatterns":["branch_ref_prod"]},"credentialScopeClass":"provider_binding"}"""));

        flatImplicit.CredentialScope.ShouldBe("provider_binding");
        flatExplicit.CredentialScope.ShouldBe("provider_binding");
        decoratedFlat.CredentialScope.ShouldBe("provider_binding");
        flatImplicit.SemanticPayload.ShouldBe(flatExplicit.SemanticPayload);
        flatImplicit.SemanticOptions!["semantic_payload_sha256"].ShouldBe(flatExplicit.SemanticOptions!["semantic_payload_sha256"]);
        decoratedFlat.SemanticPayload.ShouldBe(flatImplicit.SemanticPayload);
        decoratedFlat.SemanticOptions!["semantic_payload_sha256"].ShouldBe(flatImplicit.SemanticOptions["semantic_payload_sha256"]);

        nestedImplicit.CredentialScope.ShouldBe("provider_binding");
        nestedExplicit.CredentialScope.ShouldBe("provider_binding");
        nestedImplicit.SemanticPayload.ShouldBe(nestedExplicit.SemanticPayload);
        nestedImplicit.SemanticOptions!["semantic_payload_sha256"].ShouldBe(nestedExplicit.SemanticOptions!["semantic_payload_sha256"]);
    }

    private static IdempotencyIntentCommand Command(string payload)
        => new(
            "Hexalith.Folders.Commands.ConfigureBranchRefPolicy",
            "tenant-a",
            "folders",
            "folder-a",
            Encoding.UTF8.GetBytes(payload),
            Extensions: null);
}
