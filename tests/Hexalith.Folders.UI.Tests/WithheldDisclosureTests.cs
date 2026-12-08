using System;
using System.Collections.Generic;
using System.Linq;

using AngleSharp.Dom;

using Bunit;

using Hexalith.Folders.Client.Generated;
using Hexalith.Folders.Contracts.Confidentiality;
using Hexalith.Folders.UI.Components;
using Hexalith.Folders.UI.Components.Models;
using Hexalith.Folders.UI.Components.Pages;
using Hexalith.Folders.UI.Services;

using NSubstitute;

using Shouldly;

using Xunit;

#pragma warning disable xUnit1051

namespace Hexalith.Folders.UI.Tests;

/// <summary>
/// Story 12.7-D — verifies <see cref="FieldDisclosure.Withheld"/> presentation, mapper totality,
/// <see cref="AuditRecordView"/> / <see cref="OperationTimelineEntryView"/> token propagation, and bUnit
/// rendering across <see cref="RedactedField"/>, <see cref="AuditTrail"/>, <see cref="IndexingStatus"/>,
/// <see cref="FolderDetail"/>, and <see cref="WorkspaceTrustSummary"/> with zero cleartext leakage.
/// </summary>
public sealed class WithheldDisclosureTests
{
    private const string ValidToken = "pd8_v1_0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string RepoSentinel = "synthetic-repository-name";
    private const string PathSentinel = "synthetic/workspace/path-metadata-only.txt";

    [Theory]
    [InlineData(ConfidentialDisclosureState.Withheld, FieldDisclosure.Withheld)]
    [InlineData(ConfidentialDisclosureState.Redacted, FieldDisclosure.Redacted)]
    [InlineData(ConfidentialDisclosureState.Unavailable, FieldDisclosure.Unknown)]
    [InlineData(ConfidentialDisclosureState.Absent, FieldDisclosure.Missing)]
    public void FromConfidentialDisclosureMapsEveryMemberTotality(
        ConfidentialDisclosureState source,
        FieldDisclosure expected)
    {
        RedactionDisclosureMapper.FromConfidentialDisclosure(source).ShouldBe(expected);
    }

    [Fact]
    public void FromConfidentialDisclosureThrowsOnUnknownMember()
    {
        Should.Throw<ArgumentOutOfRangeException>(() =>
            RedactionDisclosureMapper.FromConfidentialDisclosure((ConfidentialDisclosureState)999));
    }

    [Fact]
    public void MapperAndConsoleStatusTextDistinguishWithheldFromRedactedUnknownAndMissing()
    {
        RedactionMetadata withheldMeta = new()
        {
            Visibility = RedactionMetadataVisibility.Metadata_only,
            ReasonCode = "withheld",
        };
        RedactionMetadata redactedMeta = new()
        {
            Visibility = RedactionMetadataVisibility.Redacted,
            ReasonCode = "policy_redacted",
        };
        RedactionMetadata visibleMeta = new()
        {
            Visibility = RedactionMetadataVisibility.Metadata_only,
            ReasonCode = "not_redacted",
        };

        RedactionDisclosureMapper.FromAuditRedaction(withheldMeta, ValidToken).ShouldBe(FieldDisclosure.Withheld);
        RedactionDisclosureMapper.FromAuditRedaction(visibleMeta, ValidToken).ShouldBe(FieldDisclosure.Withheld);
        RedactionDisclosureMapper.FromAuditRedaction(redactedMeta, ValidToken).ShouldBe(FieldDisclosure.Redacted);
        RedactionDisclosureMapper.FromAuditRedaction(visibleMeta, null).ShouldBe(FieldDisclosure.Missing);
        RedactionDisclosureMapper.FromAuditRedaction(visibleMeta, "actor-1").ShouldBe(FieldDisclosure.Visible);

        RedactionDisclosureMapper.ResolveValueOrWithheld(ValidToken).ShouldBe(FieldDisclosure.Withheld);
        RedactionDisclosureMapper.ResolveValueOrWithheld("binding-1").ShouldBe(FieldDisclosure.Visible);
        RedactionDisclosureMapper.ResolveValueOrWithheld(null).ShouldBe(FieldDisclosure.Unknown);

        RedactionDisclosureMapper.ExtractValidatedCorrelationToken(ValidToken).ShouldBe(ValidToken);
        RedactionDisclosureMapper.ExtractValidatedCorrelationToken(RepoSentinel).ShouldBeNull();

        ConsoleStatusText.ResolveCommitDisclosure(
                CommitEvidenceCommitReferenceClassification.Opaque_reference,
                withheldMeta,
                ValidToken)
            .ShouldBe(FieldDisclosure.Withheld);
        ConsoleStatusText.ResolveCommitDisclosure(
                CommitEvidenceCommitReferenceClassification.Redacted,
                withheldMeta,
                ValidToken)
            .ShouldBe(FieldDisclosure.Redacted);
        ConsoleStatusText.ResolveCommitDisclosure(
                CommitEvidenceCommitReferenceClassification.Opaque_reference,
                visibleMeta,
                "digest_workspace_plain")
            .ShouldBe(FieldDisclosure.Visible);

        ConsoleStatusText.ResolveErrorExplanation("withheld").ShouldContain("no durable cleartext exists to reveal");
        ConsoleStatusText.ResolveErrorExplanation("redacted").ShouldNotContain("withheld");
    }

    [Fact]
    public void AuditRecordViewAndTimelineViewCarryValidatedCorrelationTokenOnlyWhenWithheld()
    {
        AuditRecord record = new()
        {
            AuditRecordId = "aud-1",
            ActorReference = new RedactableAuditActorReference
            {
                Value = "actor-1",
                Redaction = new RedactionMetadata { Visibility = RedactionMetadataVisibility.Metadata_only, ReasonCode = "not_redacted" },
            },
            OperationId = new RedactableAuditOperationReference
            {
                Value = ValidToken,
                Redaction = new RedactionMetadata { Visibility = RedactionMetadataVisibility.Metadata_only, ReasonCode = "withheld" },
            },
            CorrelationId = "corr-1",
            ResultStatus = CanonicalErrorCategory.Success,
            SanitizedErrorCategory = CanonicalErrorCategory.Success,
            Retryable = false,
            DurationMilliseconds = 40,
            EvidenceTimestamp = new RedactableAuditTimestamp
            {
                Precision = RedactableAuditTimestampPrecision.Exact,
                Value = new DateTimeOffset(2026, 12, 8, 10, 0, 0, TimeSpan.Zero),
            },
            ChangedPathEvidence = new ChangedPathEvidence2
            {
                EvidenceKind = ChangedPathEvidenceEvidenceKind.Digest,
                Classification = DiagnosticFieldClassification.Operator_sanitized,
                Digest = ValidToken,
            },
            Redaction = new RedactionMetadata
            {
                Visibility = RedactionMetadataVisibility.Metadata_only,
                ReasonCode = "withheld",
            },
            Freshness = new FreshnessMetadata { ObservedAt = new DateTimeOffset(2026, 12, 8, 10, 0, 0, TimeSpan.Zero) },
        };

        AuditRecordView view = AuditRecordView.Create(record);
        view.OperationDisclosure.ShouldBe(FieldDisclosure.Withheld);
        view.Operation.ShouldBeNull();
        view.OperationCorrelationToken.ShouldBe(ValidToken);
        view.ChangedPathDisclosure.ShouldBe(FieldDisclosure.Withheld);
        view.ChangedPathValue.ShouldBeNull();
        view.ChangedPathCorrelationToken.ShouldBe(ValidToken);
        view.RecordRedactionDisclosure.ShouldBe(FieldDisclosure.Withheld);

        OperationTimelineEntry timelineEntry = new()
        {
            TimelineEntryId = "tl-1",
            OperationId = "op-1",
            TaskId = "task-1",
            CorrelationId = "corr-1",
            WorkspaceReference = new RedactableDiagnosticIdentifier
            {
                Value = ValidToken,
                Redaction = new RedactionMetadata { Visibility = RedactionMetadataVisibility.Metadata_only, ReasonCode = "withheld" },
            },
            StateTransition = new DiagnosticStateTransition
            {
                FromState = LifecycleState.Locked,
                ToState = LifecycleState.Committed,
                Disposition = OperatorDispositionLabel.Available,
            },
            SanitizedResult = CanonicalErrorCategory.Success,
            Retryable = false,
            DurationMilliseconds = 35,
            EvidenceTimestamp = new DateTimeOffset(2026, 12, 8, 10, 0, 0, TimeSpan.Zero),
            Freshness = new FreshnessMetadata { ObservedAt = new DateTimeOffset(2026, 12, 8, 10, 0, 0, TimeSpan.Zero) },
        };

        OperationTimelineEntryView timelineView = OperationTimelineEntryView.Create(timelineEntry);
        timelineView.WorkspaceDisclosure.ShouldBe(FieldDisclosure.Withheld);
        timelineView.Workspace.ShouldBeNull();
        timelineView.WorkspaceCorrelationToken.ShouldBe(ValidToken);
    }

    [Fact]
    public void WorkspaceTrustSummaryRendersWithheldDisclosureAndSafeCopyTokenWithoutLeakingValue()
    {
        using BunitContext ctx = BadgeRenderingFixture.Create();
        WorkspaceTrustSummaryModel model = new()
        {
            Tenant = "tenant-a",
            Folder = "folder-a",
            WorkspaceId = "workspace-a",
            CurrentState = LifecycleState.Ready,
            RepositoryBindingDisclosure = FieldDisclosure.Withheld,
            RepositoryBinding = RepoSentinel,
            RepositoryBindingCorrelationToken = ValidToken,
            ProviderDisclosure = FieldDisclosure.Redacted,
            Provider = "hidden-provider",
            CommitReferenceDisclosure = FieldDisclosure.Withheld,
            CommitReferenceText = PathSentinel,
            CommitCorrelationToken = ValidToken,
        };

        IRenderedComponent<WorkspaceTrustSummary> rendered = ctx.Render<WorkspaceTrustSummary>(p => p
            .Add(x => x.Model, model));

        rendered.Markup.ShouldNotContain(RepoSentinel);
        rendered.Markup.ShouldNotContain(PathSentinel);
        rendered.Markup.ShouldNotContain("hidden-provider");

        IReadOnlyList<IElement> withheldFields = rendered.FindAll("[data-fc-disclosure=\"withheld\"]");
        withheldFields.Count.ShouldBe(2);
        foreach (IElement field in withheldFields)
        {
            field.QuerySelectorAll("[data-fc-icon=\"withheld\"]").Length.ShouldBe(1);
            field.QuerySelectorAll("[data-fc-icon=\"lock\"]").Length.ShouldBe(0);
            field.QuerySelector("[data-testid=\"redacted-field-correlation-token\"]")!.TextContent.ShouldBe(ValidToken);
        }

        rendered.FindAll("[data-fc-disclosure=\"redacted\"] [data-fc-icon=\"lock\"]").Count.ShouldBe(1);
    }

    [Fact]
    public void IndexingStatusAndFolderDetailRenderWithheldDistinctlyFromRedacted()
    {
        (BunitContext ctx, IClient client, _) = DiagnosticTestContext.Create();
        using BunitContext _ctx = ctx;

        client.GetFolderIndexingStatusAsync(
                "folder-1",
                Arg.Any<string>(),
                Arg.Any<string?>(),
                Arg.Any<ReadConsistencyClass?>(),
                Arg.Any<CancellationToken>())
            .Returns(new FolderIndexingStatusResult
            {
                Items =
                [
                    new FolderIndexingStatusEntry
                    {
                        FileVersionReference = "fv-withheld-1",
                        IndexingStatus = FolderIndexingStatusEntryIndexingStatus.Indexed,
                        ReasonCode = "memories_accepted",
                        Sensitivity = "withheld",
                        Redaction = FolderIndexingStatusEntryRedaction.Not_redacted,
                    },
                    new FolderIndexingStatusEntry
                    {
                        FileVersionReference = "fv-redacted-1",
                        IndexingStatus = FolderIndexingStatusEntryIndexingStatus.Skipped,
                        ReasonCode = "sensitivity_redacted",
                        Sensitivity = "restricted",
                        Redaction = FolderIndexingStatusEntryRedaction.Redacted,
                    },
                ],
                IsTruncated = false,
                Freshness = new FreshnessMetadata { ObservedAt = new DateTimeOffset(2026, 12, 8, 10, 0, 0, TimeSpan.Zero) },
            });

        IRenderedComponent<IndexingStatus> indexingPage = ctx.Render<IndexingStatus>(p => p.Add(x => x.FolderId, "folder-1"));
        indexingPage.WaitForAssertion(() =>
            indexingPage.Find("[data-testid=\"console-page-indexing-status-table\"]").ShouldNotBeNull());

        indexingPage.FindAll("[data-fc-disclosure=\"withheld\"] [data-fc-icon=\"withheld\"]").Count.ShouldBe(1);
        indexingPage.FindAll("[data-fc-disclosure=\"redacted\"] [data-fc-icon=\"lock\"]").Count.ShouldBe(1);

        client.GetEffectivePermissionsAsync(
                "folder-1",
                Arg.Any<string>(),
                Arg.Any<ReadConsistencyClass?>(),
                Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .Returns(new EffectivePermissions
            {
                Freshness = new FreshnessMetadata { ObservedAt = new DateTimeOffset(2026, 12, 8, 10, 0, 0, TimeSpan.Zero) },
            });
        client.GetFolderLifecycleStatusAsync(
                "folder-1",
                Arg.Any<string>(),
                Arg.Any<ReadConsistencyClass?>(),
                Arg.Any<CancellationToken>())
            .Returns(new FolderLifecycleStatus
            {
                FolderId = "folder-1",
                LifecycleState = LifecycleState.Ready,
                Archived = false,
                RepositoryBindingId = ValidToken,
                ProviderBindingRef = "binding-github",
                Freshness = new FreshnessMetadata { ObservedAt = new DateTimeOffset(2026, 12, 8, 10, 0, 0, TimeSpan.Zero) },
            });

        IRenderedComponent<FolderDetail> detailPage = ctx.Render<FolderDetail>(p => p.Add(x => x.FolderId, "folder-1"));
        detailPage.WaitForAssertion(() =>
            detailPage.Find("[data-testid=\"console-page-folder-detail-identity\"]").ShouldNotBeNull());

        detailPage.FindAll("[data-fc-disclosure=\"withheld\"] [data-fc-icon=\"withheld\"]").Count.ShouldBe(1);
        detailPage.Find("[data-testid=\"redacted-field-correlation-token\"]").TextContent.ShouldBe(ValidToken);
    }
}
