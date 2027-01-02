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
                string actualCorrelation = diagnostic.GetProperty("correlationId").GetString().ShouldNotBeNull(sample.Id);
                actualCorrelation.ShouldNotBeNullOrWhiteSpace(sample.Id);
                (actualCorrelation == value).ShouldBeFalse(sample.Id);
                FolderSensitiveDiagnosticDetector.IsSensitive(actualCorrelation).ShouldBeFalse(sample.Id);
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
        string window1SplitText = marker.PadRight(3071, ' ') + "é" + new string('a', 250);
        FolderSensitiveDiagnosticDetector.ContainsSecret(Convert.ToBase64String(Encoding.UTF8.GetBytes(window1SplitText))).ShouldBeTrue();

        // Window 2 begins at Base64 offset 3840 (byte 2880); split a 2-byte UTF-8 rune across bytes 2879..2880
        // and place the marker past Window 1 (> 3072 bytes) so detection requires Window 2's hasPrevious trim.
        string window2SplitText = new string('a', 2879) + "é" + new string(' ', 220) + marker;
        FolderSensitiveDiagnosticDetector.ContainsSecret(Convert.ToBase64String(Encoding.UTF8.GetBytes(window2SplitText))).ShouldBeTrue();

        // Arbitrary non-UTF-8 binary data containing ASCII bytes must not be misclassified as UTF-8 text.
        byte[] nonUtf8Binary = [0x80, 0xFF, .. Encoding.UTF8.GetBytes(marker), 0xFE, 0x80];
        FolderSensitiveDiagnosticDetector.ContainsSecret(Convert.ToBase64String(nonUtf8Binary)).ShouldBeFalse();

        FolderSensitiveDiagnosticDetector.ContainsSecret("https://user:private%2Fvalue@example.invalid").ShouldBeTrue();
        const string jsonEscapedAndPercentEncodedUrl = @"https:\/\/user:private%2Fvalue@example.invalid";
        FolderSensitiveDiagnosticDetector.ContainsSecret(jsonEscapedAndPercentEncodedUrl).ShouldBeTrue();
        SensitiveDiagnostics.ConvergedSensitiveValueFilter.ContainsDisclosureLeak(jsonEscapedAndPercentEncodedUrl).ShouldBeTrue();
        FolderSensitiveDiagnosticDetector.ContainsSecret(Convert.ToBase64String(Encoding.UTF8.GetBytes(jsonEscapedAndPercentEncodedUrl))).ShouldBeTrue();

        Aggregates.Organization.OrganizationProviderBindingSecretDetector.ContainsForbiddenValue(
            "ref:aaaaaaaaaa.bbbbbbbbbb.cccccccccc").ShouldBeTrue();
        foreach (string value in new[] { "label=/private/item", "label:/private/item", "\"/private/item\"" })
        {
            SensitiveDiagnostics.ConvergedSensitiveValueFilter.ContainsDisclosureLeak(value).ShouldBeTrue();
        }
    }

    [Fact]
    public void ShortBase64EncodedSecretsAndUntrustedVectorsAreDetectedWithoutFalsePositives()
    {
        foreach (string secret in new[] { "Bearer a", "Pwd=1234" })
        {
            string padded = Convert.ToBase64String(Encoding.UTF8.GetBytes(secret));
            string unpadded = padded.TrimEnd('=');
            FolderSensitiveDiagnosticDetector.ContainsSecret(padded).ShouldBeTrue(secret);
            FolderSensitiveDiagnosticDetector.ContainsSecret(unpadded).ShouldBeTrue(secret);
        }

        foreach (string diagnosticSecret in new[] { "password", "secret", "token", "PASSWORD", "SECRET", "TOKEN", "/etc/passwd", "owner@example.invalid" })
        {
            string padded = Convert.ToBase64String(Encoding.UTF8.GetBytes(diagnosticSecret));
            string unpadded = padded.TrimEnd('=');
            FolderSensitiveDiagnosticDetector.IsSensitive(padded).ShouldBeTrue(diagnosticSecret);
            FolderSensitiveDiagnosticDetector.IsSensitive(unpadded).ShouldBeTrue(diagnosticSecret);
            if (!diagnosticSecret.Contains('/') && !diagnosticSecret.Contains('@'))
            {
                SensitiveDiagnostics.ConvergedSensitiveValueFilter.IsSensitiveKey(padded).ShouldBeTrue(diagnosticSecret);
            }
        }

        foreach (string vector in UntrustedContentSamples.Values)
        {
            string padded = Convert.ToBase64String(Encoding.UTF8.GetBytes(vector));
            string unpadded = padded.TrimEnd('=');
            FolderSensitiveDiagnosticDetector.IsSensitive(padded).ShouldBeTrue(vector);
            FolderSensitiveDiagnosticDetector.IsSensitive(unpadded).ShouldBeTrue(vector);
        }

        foreach (string safe in new[]
        {
            "folder.task.v1",
            "provider_rate_limited",
            "corr_content_0000001",
            "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            "corr-a",
            "workspace_1",
            "TENANT01",
            "TENANT1",
            "ADMIN001",
            "ADMIN01",
            "MANAGER",
            "CREATED",
            "HEALTHY",
            "STARTED",
            "GRANTED",
            "REVOKED",
            "CHECKED",
            "SEARCH1",
            "Folder TENANT01",
            "Q1 MANAGER Review",
            "Project CREATED",
        })
        {
            FolderSensitiveDiagnosticDetector.IsSensitive(safe).ShouldBeFalse(safe);
            SensitiveDiagnostics.ConvergedSensitiveValueFilter.ContainsDisclosureLeak(safe).ShouldBeFalse(safe);
            SensitiveDiagnostics.ConvergedSensitiveValueFilter.ContainsUnsafeProviderMetadata(safe).ShouldBeFalse(safe);
            FolderSensitiveDiagnosticDetector.ContainsSecret(safe).ShouldBeFalse(safe);
        }

        FolderAuditObservation benignAudit = new FolderAuditObservationBuilder
        {
            TenantId = "TENANT01",
            CorrelationId = "ADMIN001",
            TaskId = "CREATED",
        }.Build();
        benignAudit.TenantId.ShouldBe("TENANT01");
        benignAudit.CorrelationId.ShouldBe("ADMIN001");
        benignAudit.TaskId.ShouldBe("CREATED");
    }

    [Fact]
    public void SanitizeCorrelationIdPreventsDisclosureRedactionFromStrippingRequiredField()
    {
        foreach (string value in new[]
        {
            "owner@example.invalid",
            "/private/folder",
            "corr_SYNTHETIC_01HZY7Z6N7J4Q2X8Y9V0SAFE01",
        })
        {
            string sanitized = GatewayQueryExecutionSupport.SanitizeCorrelationId(value);
            (sanitized == value).ShouldBeFalse(value);
            sanitized.ShouldStartWith("correlation_");
            SensitiveDiagnostics.ConvergedSensitiveValueFilter.ContainsDisclosureLeak(sanitized).ShouldBeFalse(value);

            QueryResult query = GatewayQueryExecutionSupport.Success(
                new { correlationId = sanitized },
                "diagnostic",
                GatewayQueryExecutionSupport.EventuallyConsistent,
                new(GatewayQueryExecutionSupport.EventuallyConsistent, DateTimeOffset.UnixEpoch, null, false, null));
            JsonElement payload = query.GetPayload();
            payload.TryGetProperty("correlationId", out JsonElement correlation).ShouldBeTrue(value);
            correlation.GetString().ShouldBe(sanitized);
        }

        GatewayQueryExecutionSupport.SanitizeCorrelationId("corr-safe-01").ShouldBe("corr-safe-01");
    }

    [Fact]
    public void ContentProblemReplacesSensitiveGatewayShapedCorrelationIds()
    {
        foreach (string sensitive in new[]
        {
            "ASIA0000000000000000",
            "ghp_000000000000000000000",
            "repo_aaaaaaaaaaaaaaaaaaaa",
            "client_secret_0000000001",
        })
        {
            FoldersDomainServiceEndpoints.IsSafeGatewayCorrelationId(sensitive).ShouldBeTrue(sensitive);
            var result = (ProblemHttpResult)FoldersDomainServiceEndpoints.ContentProblem("validation_error", sensitive);
            JsonElement problem = JsonSerializer.SerializeToElement(result.ProblemDetails);
            string actualCorrelation = problem.GetProperty("correlationId").GetString().ShouldNotBeNull(sensitive);
            actualCorrelation.ShouldNotBeNullOrWhiteSpace(sensitive);
            (actualCorrelation == sensitive).ShouldBeFalse(sensitive);
            FolderSensitiveDiagnosticDetector.IsSensitive(actualCorrelation).ShouldBeFalse(sensitive);
        }

        const string safeCorrelation = "corr_safe_00000001";
        var safeResult = (ProblemHttpResult)FoldersDomainServiceEndpoints.ContentProblem("validation_error", safeCorrelation);
        JsonElement safeProblem = JsonSerializer.SerializeToElement(safeResult.ProblemDetails);
        safeProblem.GetProperty("correlationId").GetString().ShouldBe(safeCorrelation);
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
