using System.Text;
using System.Text.Json;

using Hexalith.EventStore.Contracts.Queries;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Observability;
using Hexalith.Folders.Queries.Gateway;
using Hexalith.Folders.Tests.Shared.AuditLeakage;

using Microsoft.AspNetCore.Http.HttpResults;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.Server.Tests.Security;

/// <summary>Exercises the shared evidence boundary, including the release corpus and wire encodings.</summary>
public sealed class ContentNeutralizationTests
{
    [Fact]
    public void CorpusCannotCrossAuditOrHttpBoundaries()
    {
        foreach (AuditLeakageSample sample in AuditLeakageCorpus.Samples)
        {
            foreach (string value in Encodings(sample.Value))
            {
                FolderSensitiveDiagnosticDetector.IsSensitive(value).ShouldBeTrue(sample.Id);
                FolderAuditObservation observation = new FolderAuditObservationBuilder
                {
                    CorrelationId = value,
                    TaskId = value,
                    TenantId = value,
                    SanitizedCategory = value,
                }.Build();
                (observation.CorrelationId is null && observation.TaskId is null
                    && observation.SanitizedCategory is null && observation.TenantId == "tenant_unknown").ShouldBeTrue(sample.Id);
                QueryResult query = GatewayQueryExecutionSupport.Success(new { note = value }, "diagnostic",
                    "eventually_consistent", new("eventually_consistent", DateTimeOffset.UnixEpoch, null, false, null));
                query.GetPayload().TryGetProperty("note", out _).ShouldBeFalse(sample.Id);
                var content = (ProblemHttpResult)FoldersDomainServiceEndpoints.PrivateContentProblem("validation_error", value, value);
                JsonElement diagnostic = JsonSerializer.SerializeToElement(content.ProblemDetails);
                diagnostic.GetProperty("correlationId").GetString().ShouldNotBeNullOrWhiteSpace(sample.Id);
                diagnostic.GetProperty("taskId").ValueKind.ShouldBe(JsonValueKind.Null, sample.Id);
                ProblemHttpResult result = (ProblemHttpResult)FolderProblemDetailsFactory.ForDomain(
                    400, "validation_error", "validation_error", false, value, value);
                JsonElement body = JsonSerializer.SerializeToElement(result.ProblemDetails);
                body.TryGetProperty("taskId", out _).ShouldBeFalse(sample.Id);
                foreach (var problem in new[] { result, (ProblemHttpResult)FolderProblemDetailsFactory.ForAudit(
                    400, "validation_error", "validation_error", false, value, value) })
                {
                    var parsed = Newtonsoft.Json.JsonConvert.DeserializeObject<Client.Generated.ProblemDetails>(
                        JsonSerializer.Serialize(problem.ProblemDetails)).ShouldNotBeNull();
                    parsed.CorrelationId.ShouldNotBeNullOrWhiteSpace(sample.Id);
                    (parsed.CorrelationId == value).ShouldBeFalse(sample.Id);
                }
            }
        }
    }

    [Fact]
    public void DisclosureDistinguishesUntrustedTextFromAuthorizedMetadata()
    {
        foreach (string value in new[] { "owner@example.invalid", "label=/private/item", "label:/private/item", "\"/private/item\"", "/private/folder", @"C:\folder\item", "note Bearer opaque", "file content: private" })
        {
            QueryResult query = GatewayQueryExecutionSupport.Success(new { note = value }, "diagnostic",
                "eventually_consistent", new("eventually_consistent", DateTimeOffset.UnixEpoch, null, false, null));
            query.GetPayload().TryGetProperty("note", out _).ShouldBeFalse();
        }

        foreach (string value in new[] { "owner/name", "file_content_limit_exceeded", "Bearer transport requires HTTPS or HTTP loopback." })
        {
            QueryResult query = GatewayQueryExecutionSupport.Success(new { note = value }, "diagnostic",
                "eventually_consistent", new("eventually_consistent", DateTimeOffset.UnixEpoch, null, false, null));
            query.GetPayload().TryGetProperty("note", out _).ShouldBeTrue();
        }
    }

    [Fact]
    public void CredentialsAreDetectedAfterNormalization()
    {
        foreach (string input in new[]
        {
            "ASIA" + new string('A', 16),
            "prefix-glpat-" + new string('a', 24),
            "g\u200Bhp_" + new string('a', 24),
            "ｇｉｔｈｕｂ＿ｐａｔ＿" + new string('a', 24),
            "eyJhbGciOiJIUzI1NiJ9.e30.ZXhhbXBsZQ",
            "Authorization: Basic YWJjOmRlZg==",
            "Bearer abc",
            "https://person:password@example.invalid",
            "Server=local;Pwd=example",
            "-----BEGIN PRIVATE KEY-----",
            "diff --git a/name b/name",
        })
        {
            foreach (string encoded in Encodings(input))
            {
                FolderSensitiveDiagnosticDetector.ContainsSecret(encoded).ShouldBeTrue();
            }
        }

        foreach (string safe in new[] { "folder.task.v1", "1.2.3.4", "provider_rate_limited", "corr-a", "workspace_1" })
        {
            FolderSensitiveDiagnosticDetector.IsSensitive(safe).ShouldBeFalse();
        }
    }

    [Fact]
    public void UntrustedPathsNeverBecomeWorkspaceAddresses()
    {
        foreach (string input in UntrustedContentSamples.Values.Append("file:stream"))
        {
            WorkspacePathPolicyResult result = WorkspacePathPolicyValidator.Validate(new(input, "item", "source_files", "NFC"));
            result.IsAccepted.ShouldBeFalse();
            result.UnsafePath.ShouldBeNull();
            result.PathMetadataDigest.ShouldBeNull();
        }
    }

    [Fact]
    public void DisclosureProtectsEncodedAndEmbeddedMetadataAtWindowEdges()
    {
        const string marker = "Bearer synthetic";
        string text = marker.PadRight(3071, ' ') + "é" + new string('a', 250);
        FolderSensitiveDiagnosticDetector.ContainsSecret(Convert.ToBase64String(Encoding.UTF8.GetBytes(text))).ShouldBeTrue();
        FolderSensitiveDiagnosticDetector.ContainsSecret("https://user:private%2Fvalue@example.invalid").ShouldBeTrue();
        Aggregates.Organization.OrganizationProviderBindingSecretDetector.ContainsForbiddenValue(
            "ref:aaaaaaaaaa.bbbbbbbbbb.cccccccccc").ShouldBeTrue();
        foreach (string value in new[] { "label=/private/item", "label:/private/item", "\"/private/item\"" })
        {
            SensitiveDiagnostics.ConvergedSensitiveValueFilter.ContainsDisclosureLeak(value).ShouldBeTrue();
        }
    }

    private static IEnumerable<string> Encodings(string value)
    {
        yield return value;
        yield return value.Normalize(NormalizationForm.FormD);
        yield return Uri.EscapeDataString(value);
        yield return string.Concat(value.Select(static c => $"\\u{(int)c:X4}"));
        yield return Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
    }
}
