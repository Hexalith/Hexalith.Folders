using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;

using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Observability;
using Hexalith.Folders.Providers.Abstractions;
using Hexalith.Folders.Tests.Aggregates.Folder;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Shouldly;

using Xunit;

using Hexalith.Folders.Tests.Shared.AuditLeakage;

namespace Hexalith.Folders.Tests.Observability;

public sealed class FolderAuditObservationTests
{
    [Fact]
    public void ObservabilityResolvesTelemetryFromBareServiceCollection()
    {
        ServiceCollection services = new();
        services.AddFoldersObservability();

        using ServiceProvider provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        provider.GetRequiredService<IFolderTelemetryEmitter>().ShouldBeOfType<FolderTelemetryEmitter>();
    }

    [Theory]
    [InlineData(" correlation-a\n", "correlation-a")]
    [InlineData("correlation\na", null)]
    public void AuditSanitizerShouldPreserveExplicitTrimmingPolicy(string value, string? expected)
    {
        FolderAuditObservation observation = new FolderAuditObservationBuilder
        {
            TenantId = "tenant-a",
            CorrelationId = value,
        }.Build();
        observation.CorrelationId.ShouldBe(expected);
        FolderAuditSanitizer.TrySanitizeCategory(" completed\n", out string? category).ShouldBeTrue();
        category.ShouldBe("completed");
        FolderAuditSanitizer.TrySanitizeCategory("com\npleted", out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData("github_pat_AbCdEfGh012345678901")]
    [InlineData("glpat-AbCdEfGh01234567_89-0")]
    public void AuditIdentifiersShouldExcludeProviderPatPatterns(string credential)
    {
        FolderAuditObservation observation = new FolderAuditObservationBuilder
        {
            TenantId = "tenant-a",
            CorrelationId = credential,
            TaskId = credential,
        }.Build();

        observation.CorrelationId.ShouldBeNull();
        observation.TaskId.ShouldBeNull();
    }

    [Fact]
    public void ApprovedMetadataFieldsShouldBePreserved()
    {
        FolderAuditObservation observation = new FolderAuditObservationBuilder
        {
            OperationKind = FolderAuditOperationKind.RestMutation,
            Result = FolderAuditResult.Success,
            TenantId = "tenant-a",
            ActorReference = "principal-a",
            TaskId = "task-a",
            OperationId = "operation-a",
            CorrelationId = "correlation-a",
            FolderId = "folder-a",
            WorkspaceId = "workspace-a",
            ProviderReference = "provider-a",
            Timestamp = DateTimeOffset.Parse("2026-05-27T12:00:00Z"),
            Duration = TimeSpan.FromMilliseconds(42.125),
            RedactionState = FolderAuditRedactionState.MetadataOnly,
            StateTransition = "pending->ready",
            SanitizedCategory = "operation_completed",
            IsRetry = false,
            IsIdempotentReplay = false,
            IsDuplicate = false,
        }.AddClassification("provider.kind", "github")
            .Build();

        observation.TenantId.ShouldBe("tenant-a");
        observation.ActorReference.ShouldBe("principal-a");
        observation.TaskId.ShouldBe("task-a");
        observation.OperationId.ShouldBe("operation-a");
        observation.CorrelationId.ShouldBe("correlation-a");
        observation.FolderId.ShouldBe("folder-a");
        observation.WorkspaceId.ShouldBe("workspace-a");
        observation.ProviderReference.ShouldBe("provider-a");
        observation.StateTransition.ShouldBe("pending->ready");
        observation.SanitizedCategory.ShouldBe("operation_completed");
        observation.DurationEvidence.ShouldBe("42.125");
        observation.Classifications["provider.kind"].ShouldBe("github");
    }

    [Theory]
    [MemberData(nameof(ForbiddenSentinelIds))]
    public void ForbiddenSentinelValuesShouldNotSurviveObservationSanitization(string sampleId)
    {
        string sentinel = AuditLeakageCorpus.Get(sampleId).Value;
        FolderAuditObservation observation = new FolderAuditObservationBuilder
        {
            OperationKind = FolderAuditOperationKind.RestQuery,
            Result = FolderAuditResult.Failed,
            TenantId = sentinel,
            ActorReference = sentinel,
            TaskId = sentinel,
            OperationId = sentinel,
            CorrelationId = sentinel,
            FolderId = sentinel,
            WorkspaceId = sentinel,
            ProviderReference = sentinel,
            Timestamp = DateTimeOffset.Parse("2026-05-27T12:00:00Z"),
            Duration = TimeSpan.FromMilliseconds(-5),
            RedactionState = FolderAuditRedactionState.Redacted,
            StateTransition = sentinel,
            SanitizedCategory = sentinel,
            IsRetry = true,
            IsIdempotentReplay = true,
            IsDuplicate = true,
        }.AddClassification(sentinel, sentinel)
            .Build();

        string serialized = JsonSerializer.Serialize(observation);
        AuditLeakageMatcher.Contains(serialized, sentinel).ShouldBeFalse(
            $"Serialized output leaked sample '{sampleId}'.");
        AuditLeakageMatcher.Contains(observation.ToString(), sentinel).ShouldBeFalse(
            $"Observation display leaked sample '{sampleId}'.");
        observation.Duration.ShouldBe(TimeSpan.Zero);
        observation.DurationEvidence.ShouldBe("0ms");
    }

    [Theory]
    [MemberData(nameof(ForbiddenSentinelIds))]
    public void LifecycleSecurityOutputsShouldNotSerializeForbiddenSentinels(string sampleId)
    {
        string sentinel = AuditLeakageCorpus.Get(sampleId).Value;
        object[] outputs =
        [
            FolderLifecycleReplayFixture.SuccessfulLifecycle(),
            FolderResult.Rejected(
                FolderResultCode.PathPolicyDenied,
                sentinel,
                sentinel,
                sentinel,
                sentinel,
                sentinel,
                sentinel,
                sentinel),
            new FolderAuditObservationBuilder
            {
                OperationKind = FolderAuditOperationKind.RestMutation,
                Result = FolderAuditResult.Denied,
                TenantId = sentinel,
                ActorReference = sentinel,
                TaskId = sentinel,
                OperationId = sentinel,
                CorrelationId = sentinel,
                FolderId = sentinel,
                WorkspaceId = sentinel,
                Timestamp = DateTimeOffset.Parse("2026-05-27T12:00:00Z"),
                RedactionState = FolderAuditRedactionState.Redacted,
                SanitizedCategory = sentinel,
            }.Build(),
        ];

        foreach (object output in outputs)
        {
            string serialized = JsonSerializer.Serialize(output);
            AuditLeakageMatcher.Contains(serialized, sentinel).ShouldBeFalse(
                $"Serialized output leaked sample '{sampleId}'.");
            AuditLeakageMatcher.Contains(output.ToString() ?? string.Empty, sentinel).ShouldBeFalse(
                $"Output display leaked sample '{sampleId}'.");
        }
    }

    [Theory]
    [InlineData("authorization_denied")]
    [InlineData("folder_acl_denied")]
    [InlineData("path_policy_denied")]
    [InlineData("projection_stale")]
    [InlineData("lock_not_owned")]
    [InlineData("state_transition_invalid")]
    [InlineData("idempotency_conflict")]
    [InlineData("content_store_unavailable")]
    [InlineData("delete_order_unavailable")]
    [InlineData("provider_unavailable")]
    [InlineData("read_model_unavailable")]
    public void DeniedAuditObservationsShouldStayBoundedAndMetadataOnly(string category)
    {
        FolderAuditObservation observation = new FolderAuditObservationBuilder
        {
            OperationKind = FolderAuditOperationKind.RestMutation,
            Result = FolderAuditResult.Denied,
            TenantId = "tenant-a",
            ActorReference = "actor_present",
            TaskId = "task-a",
            OperationId = "operation-a",
            CorrelationId = "correlation-a",
            FolderId = "folder-a",
            WorkspaceId = "workspace-a",
            Timestamp = DateTimeOffset.Parse("2026-05-27T12:00:00Z"),
            Duration = TimeSpan.FromMilliseconds(42),
            RedactionState = FolderAuditRedactionState.Redacted,
            SanitizedCategory = category,
            IsRetry = false,
            IsIdempotentReplay = false,
            IsDuplicate = false,
        }.AddClassification("result.category", category)
            .AddClassification("redaction.state", "metadata_only")
            .Build();

        observation.IsFailure.ShouldBeTrue();
        observation.SanitizedCategory.ShouldBe(category);
        observation.Classifications["result.category"].ShouldBe(category);
        string serialized = JsonSerializer.Serialize(observation);
        serialized.ShouldContain(category);
        serialized.ShouldNotContain("://", Case.Sensitive);
        serialized.ShouldNotContain("/", Case.Sensitive);
        serialized.ShouldNotContain("payload", Case.Insensitive);
        serialized.ShouldNotContain("secret", Case.Insensitive);
        observation.ToString().ShouldNotContain("folder-a", Case.Sensitive);
        observation.ToString().ShouldNotContain("workspace-a", Case.Sensitive);
    }

    [Fact]
    public void RedactedDurationEvidenceShouldUseHundredMillisecondBuckets()
    {
        FolderAuditObservation observation = new FolderAuditObservationBuilder
        {
            TenantId = "tenant-a",
            Duration = TimeSpan.FromMilliseconds(101),
            RedactionState = FolderAuditRedactionState.Redacted,
        }.Build();

        observation.DurationEvidence.ShouldBe("200ms");
    }

    [Fact]
    public void MetricAndTraceTagNamesShouldStayLowCardinality()
    {
        string[] rawIdentifierTags =
        [
            "folders.tenant_id",
            "folders.actor_reference",
            "folders.correlation_id",
            "folders.task_id",
            "folders.folder_id",
            "folders.workspace_id",
            "folders.provider_reference",
        ];

        string[] stableTags =
        [
            FolderTelemetryNames.OperationKindTag,
            FolderTelemetryNames.ResultTag,
            FolderTelemetryNames.CategoryTag,
            FolderTelemetryNames.RedactionStateTag,
            FolderTelemetryNames.CorrelationPresentTag,
            FolderTelemetryNames.TaskPresentTag,
            FolderTelemetryNames.TenantPresentTag,
            FolderTelemetryNames.ActorReferencePresentTag,

            // Story 7.12 operational-signal tags: bounded categories, severities, and presence booleans only.
            FolderTelemetryNames.SignalTag,
            FolderTelemetryNames.SeverityTag,
            FolderTelemetryNames.StateSourceTag,
            FolderTelemetryNames.ThresholdExceededTag,
            FolderTelemetryNames.DomainTag,
            FolderTelemetryNames.ProviderFailureCategoryTag,
            FolderTelemetryNames.LockStateTag,
            FolderTelemetryNames.CleanupStatusTag,
            FolderTelemetryNames.ReasonCodeTag,
            FolderTelemetryNames.RetryEligibleTag,
        ];

        foreach (string rawIdentifierTag in rawIdentifierTags)
        {
            stableTags.ShouldNotContain(rawIdentifierTag);
        }
    }

    [Fact]
    public void OperationalSignalInstrumentsShouldEmitBoundedLowCardinalityTags()
    {
        List<KeyValuePair<string, object?>> captured = CaptureOperationalSignalTags(emitter =>
        {
            emitter.RecordProjectionLag(1500, "status");
            emitter.RecordDeadLetterDepth("folders", 4);
            emitter.RecordProviderFailure(ProviderFailureCategory.ProviderUnavailable);
            emitter.RecordStaleLock("lock_expired");
            emitter.RecordCleanupFailure("cleanup_failed", "retry_exhausted", true);
        });

        captured.ShouldNotBeEmpty();

        captured.Where(tag => tag.Key == FolderTelemetryNames.SignalTag).Select(tag => (string?)tag.Value)
            .ShouldBe(
                [
                    FolderTelemetryNames.ProjectionLagSignal,
                    FolderTelemetryNames.DeadLetterDepthSignal,
                    FolderTelemetryNames.ProviderFailureSignal,
                    FolderTelemetryNames.StaleLockSignal,
                    FolderTelemetryNames.CleanupFailureSignal,
                ],
                ignoreOrder: true);

        // Projection lag of 1500 ms exceeds the pinned C2 1000 ms target.
        captured.Single(tag => tag.Key == FolderTelemetryNames.ThresholdExceededTag).Value.ShouldBe(true);
        captured.Single(tag => tag.Key == FolderTelemetryNames.DomainTag).Value.ShouldBe("folders");
        captured.Single(tag => tag.Key == FolderTelemetryNames.ProviderFailureCategoryTag).Value
            .ShouldBe(ProviderFailureCategory.ProviderUnavailable.ToCategoryCode());

        // Every severity stays inside the bounded log-level convention vocabulary.
        captured.Where(tag => tag.Key == FolderTelemetryNames.SeverityTag).Select(tag => (string?)tag.Value)
            .ShouldAllBe(severity => severity == FolderTelemetryNames.SeverityWarning || severity == FolderTelemetryNames.SeverityError);
    }

    [Theory]
    [InlineData(1000L, false)]
    [InlineData(1001L, true)]
    public void ProjectionLagThresholdExceededTagShouldMatchExact1000MsC2Boundary(long lagMilliseconds, bool expectedExceeded)
    {
        List<KeyValuePair<string, object?>> captured = CaptureOperationalSignalTags(emitter =>
            emitter.RecordProjectionLag(lagMilliseconds, "status"));

        captured.Single(tag => tag.Key == FolderTelemetryNames.ThresholdExceededTag).Value.ShouldBe(expectedExceeded);
    }

    [Theory]
    [MemberData(nameof(ForbiddenSentinelIds))]
    public void OperationalSignalTagsShouldNotLeakForbiddenSentinels(string sampleId)
    {
        string sentinel = AuditLeakageCorpus.Get(sampleId).Value;
        List<KeyValuePair<string, object?>> captured = CaptureOperationalSignalTags(emitter =>
        {
            emitter.RecordProjectionLag(900, sentinel);
            emitter.RecordDeadLetterDepth(sentinel, 5);
            emitter.RecordStaleLock(sentinel);
            emitter.RecordCleanupFailure(sentinel, sentinel, false);
        });

        captured.ShouldNotBeEmpty();
        foreach (KeyValuePair<string, object?> tag in captured)
        {
            AuditLeakageMatcher.Contains(tag.Key, sentinel).ShouldBeFalse(
                $"Operational tag name leaked sample '{sampleId}'.");
            AuditLeakageMatcher.Contains(tag.Value as string ?? string.Empty, sentinel).ShouldBeFalse(
                $"Operational tag leaked sample '{sampleId}'.");
        }
    }

    [Fact]
    public async Task ScreenedObservationsReachTraceAndAuditSinksWithoutSensitiveValues()
    {
        using var root = new Activity("audit-control").Start();
        Activity? captured = null;
        using ActivityListener listener = new()
        {
            ShouldListenTo = static source => source.Name == FolderTelemetryNames.ActivitySourceName,
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                if (activity.ParentSpanId == root.SpanId) captured = activity;
            },
        };
        ActivitySource.AddActivityListener(listener);
        foreach (AuditLeakageSample sample in AuditLeakageCorpus.Samples)
        {
            foreach (string value in new[] { sample.Value, Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(sample.Value)) })
            {
                captured = null;
                InMemoryFolderAuditObserver audit = new();
                FolderTelemetryEmitter emitter = new([audit], NullLogger<FolderTelemetryEmitter>.Instance);
                await emitter.EmitAsync(new FolderAuditObservationBuilder
                {
                    OperationKind = FolderAuditOperationKind.RestMutation,
                    TenantId = value,
                    CorrelationId = value,
                    TaskId = value,
                    SanitizedCategory = value,
                }.Build(), TestContext.Current.CancellationToken).ConfigureAwait(true);
                var record = audit.Observations.ShouldHaveSingleItem();
                (record.CorrelationId is null && record.TaskId is null && record.SanitizedCategory is null
                    && record.TenantId == "tenant_unknown").ShouldBeTrue(sample.Id);
                var tags = captured.ShouldNotBeNull().TagObjects.ToDictionary();
                tags[FolderTelemetryNames.CategoryTag].ShouldBe("none");
                tags.Values.OfType<string>().Any(text => text.Contains(value, StringComparison.Ordinal)).ShouldBeFalse(sample.Id);
            }
        }
    }

    [Fact]
    public void OperationalSignalsExcludeEncodedCorpusFields()
    {
        foreach (AuditLeakageSample sample in AuditLeakageCorpus.Samples)
        {
            foreach (string value in new[] { sample.Value, Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(sample.Value)) })
            {
                List<KeyValuePair<string, object?>> tags = CaptureOperationalSignalTags(emitter =>
                {
                    emitter.RecordProjectionLag(900, value);
                    emitter.RecordDeadLetterDepth(value, 5);
                    emitter.RecordStaleLock(value);
                    emitter.RecordCleanupFailure(value, value, false);
                });
                tags.ShouldNotBeEmpty();
                tags.Any(tag => tag.Value is string text && text.Contains(value, StringComparison.Ordinal))
                    .ShouldBeFalse(sample.Id);
            }
        }
    }

    private static List<KeyValuePair<string, object?>> CaptureOperationalSignalTags(Action<FolderTelemetryEmitter> record)
    {
        List<KeyValuePair<string, object?>> captured = [];
        void Capture(ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            foreach (KeyValuePair<string, object?> tag in tags)
            {
                captured.Add(tag);
            }
        }

        using MeterListener listener = new()
        {
            InstrumentPublished = static (instrument, activeListener) =>
            {
                if (string.Equals(instrument.Meter.Name, FolderTelemetryNames.MeterName, StringComparison.Ordinal))
                {
                    activeListener.EnableMeasurementEvents(instrument);
                }
            },
        };
        listener.SetMeasurementEventCallback<long>((_, _, tags, _) => Capture(tags));
        listener.SetMeasurementEventCallback<double>((_, _, tags, _) => Capture(tags));

        // Force instrument publication before Start so the listener enumerates the operational-signal instruments.
        FolderTelemetryEmitter emitter = new([], NullLogger<FolderTelemetryEmitter>.Instance);
        listener.Start();

        record(emitter);

        listener.Dispose();
        return captured;
    }

    [Fact]
    public async Task TelemetryEmitterShouldNotLetObserverFailureBreakOperationFlow()
    {
        InMemoryFolderAuditObserver recordingObserver = new();
        FolderTelemetryEmitter emitter = new(
            [new ThrowingFolderAuditObserver(), recordingObserver],
            NullLogger<FolderTelemetryEmitter>.Instance);

        FolderAuditObservation observation = new FolderAuditObservationBuilder
        {
            OperationKind = FolderAuditOperationKind.RestMutation,
            Result = FolderAuditResult.Success,
            TenantId = "tenant-a",
            CorrelationId = "correlation-a",
            SanitizedCategory = "operation_completed",
        }.Build();

        await Should.NotThrowAsync(async () =>
            await emitter.EmitAsync(observation, TestContext.Current.CancellationToken).ConfigureAwait(false));
        recordingObserver.Observations.ShouldHaveSingleItem();
    }

    public static TheoryData<string> ForbiddenSentinelIds()
    {
        TheoryData<string> ids = [];
        foreach (AuditLeakageSample sample in AuditLeakageCorpus.Samples.Where(sample => sample.Classification != "safe-provenance"))
        {
            ids.Add(sample.Id);
        }

        return ids;
    }

    private sealed class ThrowingFolderAuditObserver : IFolderAuditObserver
    {
        public ValueTask ObserveAsync(FolderAuditObservation observation, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("observer_unavailable");
    }
}
