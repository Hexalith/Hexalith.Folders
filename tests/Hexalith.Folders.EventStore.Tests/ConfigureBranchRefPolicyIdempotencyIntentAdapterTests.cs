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

    /// <summary>Changing any semantic branch-policy field must alter the canonical intent digest.</summary>
    /// <param name="mutatedPayload">A payload differing in one semantic field from the baseline.</param>
    [Theory]
    [InlineData("""{"requestSchemaVersion":"v1","repositoryBindingId":"binding-b","policyRef":"policy-a","defaultRef":"branch_ref_main","allowedRefPatterns":["branch_ref_main","branch_ref_dev"],"protectedRefPatterns":["branch_ref_prod"]}""")]
    [InlineData("""{"requestSchemaVersion":"v1","repositoryBindingId":"binding-a","policyRef":"policy-b","defaultRef":"branch_ref_main","allowedRefPatterns":["branch_ref_main","branch_ref_dev"],"protectedRefPatterns":["branch_ref_prod"]}""")]
    [InlineData("""{"requestSchemaVersion":"v1","repositoryBindingId":"binding-a","policyRef":"policy-a","defaultRef":"branch_ref_dev","allowedRefPatterns":["branch_ref_main","branch_ref_dev"],"protectedRefPatterns":["branch_ref_prod"]}""")]
    [InlineData("""{"requestSchemaVersion":"v1","repositoryBindingId":"binding-a","policyRef":"policy-a","defaultRef":"branch_ref_main","allowedRefPatterns":["branch_ref_main"],"protectedRefPatterns":["branch_ref_prod"]}""")]
    [InlineData("""{"requestSchemaVersion":"v1","repositoryBindingId":"binding-a","policyRef":"policy-a","defaultRef":"branch_ref_main","allowedRefPatterns":["branch_ref_main","branch_ref_dev"],"protectedRefPatterns":["branch_ref_release"]}""")]
    public void ChangingSemanticFieldShouldChangeCanonicalIntent(string mutatedPayload)
    {
        ConfigureBranchRefPolicyIdempotencyIntentAdapter adapter = new();
        IdempotencyCanonicalIntent baseline = adapter.CreateIntent(Command(
            """{"requestSchemaVersion":"v1","repositoryBindingId":"binding-a","policyRef":"policy-a","defaultRef":"branch_ref_main","allowedRefPatterns":["branch_ref_main","branch_ref_dev"],"protectedRefPatterns":["branch_ref_prod"]}"""));
        IdempotencyCanonicalIntent mutated = adapter.CreateIntent(Command(mutatedPayload));

        baseline.SemanticOptions!["semantic_payload_sha256"].ShouldNotBe(mutated.SemanticOptions!["semantic_payload_sha256"]);
    }

    /// <summary>Caller-supplied credential scopes must be rejected on flat, nested, and decorated payloads.</summary>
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
        ConfigureBranchRefPolicyIdempotencyIntentAdapter adapter = new();
        string flatPayload = $$$"""{"requestSchemaVersion":"v1","repositoryBindingId":"binding-a","policyRef":"policy-a","{{{propertyName}}}":{{{scope}}}}""";
        string nestedPayload = $$$"""{"requestSchemaVersion":"v1","repositoryBindingId":"binding-a","branchRefPolicy":{"policyRef":"policy-a","defaultRef":"branch_ref_main"},"{{{propertyName}}}":{{{scope}}}}""";
        string decoratedPayload = $$$"""{"folderId":"folder-a","idempotencyKey":"key-a","repositoryBindingId":"binding-a","policyRef":"policy-a","{{{propertyName}}}":{{{scope}}}}""";

        _ = Should.Throw<JsonException>(() => adapter.CreateIntent(Command(flatPayload)));
        _ = Should.Throw<JsonException>(() => adapter.CreateIntent(Command(nestedPayload)));
        _ = Should.Throw<JsonException>(() => adapter.CreateIntent(Command(decoratedPayload)));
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
        IdempotencyCanonicalIntent decoratedFlat = adapter.CreateIntent(Command(
            """{"folderId":"folder-a","idempotencyKey":"key-a","repositoryBindingId":"binding-a","policyRef":"policy-a","defaultRef":"branch_ref_main","allowedRefPatterns":["branch_ref_main"],"protectedRefPatterns":["branch_ref_prod"]}"""));
        IdempotencyCanonicalIntent nestedImplicit = adapter.CreateIntent(Command(
            """{"requestSchemaVersion":"v1","repositoryBindingId":"binding-a","branchRefPolicy":{"policyRef":"policy-a","defaultRef":"branch_ref_main","allowedRefPatterns":["branch_ref_main"],"protectedRefPatterns":["branch_ref_prod"]}}""") with
        {
            Extensions = extensionOverride,
        });

        flatImplicit.CredentialScope.ShouldBe("provider_binding");
        decoratedFlat.CredentialScope.ShouldBe("provider_binding");
        nestedImplicit.CredentialScope.ShouldBe("provider_binding");
        decoratedFlat.SemanticPayload.ShouldBe(flatImplicit.SemanticPayload);
        decoratedFlat.SemanticOptions!["semantic_payload_sha256"].ShouldBe(flatImplicit.SemanticOptions!["semantic_payload_sha256"]);
        nestedImplicit.SemanticPayload.ShouldBe(flatImplicit.SemanticPayload);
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
