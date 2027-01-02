---
title: "Adopt Fluent UI tables, controls, icons, loading, and layout primitives"
ticket: 19
status: done
interactive: true
review: medium
baseline_revision: "cd50eea22b409939b86cbc0f92d13ebf65952677"
---

# Story 11.19 — Read-only console primitives

## Scope and preflight

On 2026-12-31 Jerome authorized execution of [ticket 19](tickets.toml) only. The original manifest hold remains in the historical record. Before implementation, the tracker showed Story 11.11 done and 11.19 ready with no assignee. The owner chose the existing checkout. The concurrent Builds gitlink remains untouched. Story 12.3 and all other holds remain in force. Owner review is pending. This work leaves dependencies, CI policy, contracts, deployment, exposure and release decisions unchanged.

Before source edits, `aspire ps` found no active AppHost. In a disposable checkout, `aspire start --isolated --non-interactive --apphost src/Hexalith.Folders.AppHost/Hexalith.Folders.AppHost.csproj` exited 2 in Debug source mode at the FrontComposer EventStore 8.2.0 qualification check. A package-mode retry needed the Platform sources in the copy. With those pre-edit sources, the same command started. `aspire describe --non-interactive --apphost <project> --format Json` showed 30 resources, including 15 running parameters, 12 waiting resources including UI and its sidecar, and 3 starting. `aspire stop --non-interactive --apphost <project>` succeeded. Live topology health and Keycloak sign-in remain **NOT VERIFIED**. Browser tests used loopback Kestrel, real interactive Blazor and synthetic authorized metadata.

## Inventory and decisions

Locations below are relative to `src/Hexalith.Folders.UI/Components` unless noted. FrontComposer 6.6.2 and Fluent UI 5.1.0 came from the existing package configuration.

| Previous surface | Replacement |
|---|---|
| Audit trail | `Pages/AuditTrail.razor:54` uses a labelled FluentDataGrid with position keys for repeated safe rows. |
| Operation timeline | `Pages/OperationTimeline.razor:54` uses `TimelineEvidenceGrid.razor:8`. |
| Incident stream | `Pages/IncidentStream.razor:68` uses the same grid with incident-specific disclosure and degraded status. |
| Capability matrix | `Pages/ProviderSupport.razor:48` keeps capability badges and paging. |
| Indexing status | `Pages/IndexingStatus.razor:46` retains unavailable, empty, redacted and withheld outcomes. |
| Metadata-only folder tree | `MetadataOnlyFolderTree.razor:24` keeps seven columns, with no row actions or browsing. |
| Trust matrix | `TrustMatrix.razor:13` keeps six dimensions, textual states, icons, timestamps and evidence links. |
| Native inputs, buttons and anchors | FluentTextInput, FluentButton and FluentLink cover navigation, paging, reload, copy and read cancellation. |
| Custom SVG and status presentation | FrontComposer icons and badges plus Fluent Size16 lock, shield and clock glyphs replace hand-drawn icons. |
| Timed placeholders and copy controls | FcProjectionLoadingSkeleton preserves 400 ms and 2 s thresholds. SafeCopyId and CorrelationCopyButton share MetadataCopyButton. The clipboard call retains the disclosure guard and silent failure handling. |
| Banners and shell layout | FluentMessageBar keeps degraded mode persistent. FluentStack groups tenant and summary facts. FrontComposerShell owns navigation. Scoped CSS handles reflow, grid scrolling and visible focus. |
| Titled sections | Folder, workspace and provider use one multi-expand FluentAccordion each, with level-two headings and expanded defaults. Four trust links keep the escaped workspace route. Fluent navigates and scrolls the fragment without moving keyboard focus. A scoped module opens the target and focuses its Fluent expand button. |

## Verification runs

All disposable builds and tests used `run-with-temp` and a private copy refreshed from the working tree. Release verification used `UseNuGetDeps=true` and `UseHexalithProjectReferences=false` with SDK 11.0.101. No gate rule, timeout or test exclusion changed.

| Check | Command | Result |
|---|---|---|
| Playwright | `pwsh tests/install-playwright.ps1` | Debug build and Chromium install exited 0 before browser tests. |
| Restore | `dotnet restore Hexalith.Folders.CI.slnx -p:Configuration=Release -p:UseNuGetDeps=true` | Passed. |
| Build | `dotnet build Hexalith.Folders.CI.slnx -c Release --no-restore -m:1 -p:UseNuGetDeps=true` | Passed with zero warnings and errors. After review, repeated for each affected UI test project, including the UI. |
| UI | `dotnet tests/Hexalith.Folders.UI.Tests/bin/Release/net11.0/Hexalith.Folders.UI.Tests.dll -noLogo -noColor` | 641 passed. |
| E2E | `pwsh tests/tools/run-e2e-ci-gates.ps1 -SkipRestoreBuild -SkipBrowserInstall` | 83 passed unfiltered, including 36 responsive cases across nine routes at 1280, 768, 430 and 360 CSS px. |
| AA | `pwsh tests/tools/run-accessibility-ci-gates.ps1 -SkipRestoreBuild -SkipBrowserInstall` | 30 passed. Nine axe scans, eleven keyboard cases including two in forced colors, ten surfaces at 125%, 150% and 200% using the repository's effective CSS viewport method. The existing axe scope is console page content. |
| Safety | `pwsh tests/tools/run-safety-invariant-gates.ps1 -SkipRestoreBuild` | 71 tests passed, followed by Workers, UI, Server and EventStore loopback and CLI/MCP stdio checks. |
| Security | `pwsh tests/tools/run-security-redaction-ci-gates.ps1 -SkipRestoreBuild` | 71 sentinel, 10 forbidden-field and 257 tenant/cache/governance checks passed. The first 71 overlap Safety. |
| PD10 | `run-with-temp python3 scripts/generate-pd10-v2-conformance-set.py` | Refreshed the pending source inventory. A second generation with `--output "$TMPDIR/pd10.yaml"` matched byte for byte. No historical qualification changed. |
| PD10 | `dotnet tests/Hexalith.Folders.Contracts.Tests/bin/Release/net11.0/Hexalith.Folders.Contracts.Tests.dll -noLogo -noColor -class Hexalith.Folders.Contracts.Tests.OpenApi.Pd10ConformanceSetTests` | 26 passed. |
| Hygiene | `dotnet format whitespace` and `dotnet format analyzers` with `--no-restore --verify-no-changes --include` on changed C# in all three projects, `git diff --check`, `tickets.py trace initiative-folders` | Passed. |

No test cases skipped in the passing runs. Build and install switches reused completed prerequisites. Initial browser runs exposed a missing focus outline, a disabled-state mismatch, setup failures and a detached axe context. The tests now wait for interactive focus and resolve the same page root at scan time with all AA tags intact. The full E2E log contained 10 FrontComposerShell event 13200 errors adjacent to host shutdown. Six involved a disposed service scope during context lookup and four involved cancellation during theme setup. The standalone AA log contained none. These appear to be teardown races. Live shell startup remains unverified. PowerShell initially exceeded the 30-second child timeout in 9 safety cases and blocked the security runner. A private mount namespace reduced repeated host mount enumeration. The same scripts passed without timeout changes.

## Verification & AC Proof

These rows trace [Epic 11](../epic-domain-focus-platform-alignment.md) to existing surfaces and Story 11.19 work. They do not certify new Epic 6 or Epic 13 features. Named test classes ran in UI or E2E above.

| ID | Implementation (file:line) | Executed Test / Command | Observed Result |
|---|---|---|---|
| tables use `FluentDataGrid` | `TimelineEvidenceGrid.razor:8` and inventory above | AccessibilityContractSweepTests | Seven tables replaced, including both timelines. |
| interactive elements use approved Fluent components | `Pages/Folders.razor:17` | FolderNavigationInteractionTests | Input and navigation worked with keyboard focus. |
| multi-section pages use accessible composition | `Pages/Workspace.razor:33` | UI, AA | Folder, workspace and provider use level-two accordion headings. |
| loading/redaction/status behavior remains equivalent | `SkeletonState.razor:25` | UI, Security | Timers, cancellation, disclosure and status tests passed. |
| no mutation or file-content path appears | `MetadataOnlyFolderTree.razor:24` | NoMutationConsoleSweepTests | Only metadata was available. |
| full E2E and WCAG 2.2 AA lanes | `tests/Hexalith.Folders.UI.E2E.Tests/Accessibility/ConsoleZoomReflowGateTests.cs:138` | E2E, AA | Responsive and zoom matrix passed without exclusions. |
| R1 | `Pages/Workspace.razor.cs:30` | Build, PD10 | Pinned packages and typed client retained. No published artifact. |
| R2 | `Pages/Workspace.razor.cs:87` | WorkspacePageTests | Same SDK read and authorization posture. Cross-transport parity unchanged. |
| R3 | `Pages/FolderDetail.razor:6` | PD10 | No version or schema change. |
| R4 | `Pages/Workspace.razor.cs:30` | PD10 | Conformance inventory passed. Cross-transport golden suite NOT VERIFIED in this run. |
| R5 | `Pages/Workspace.razor.cs:30` | PD10 | Existing typed OpenAPI boundary. No operation added. |
| R6 | `Layout/MainLayout.razor:3` | UI, E2E, AA | Console verification recorded above. No release certification. |
| R7 | `TenantScopeBanner.razor:5` | Security, UiSecurityHardeningTests | Tenant and disclosure checks passed. No provider or idempotency change. |
| R8 | `MetadataCopyButton.razor:7` | Restore, Security, PD10 | Audits retained and generated delta checked. Live provider rights and release scans NOT VERIFIED. |
| R9 | `App.razor:11` | ShellCompositionTests, E2E | Interactive Server, FrontComposerShell and Fluent V5 loaded. |
| R10 | `Pages/Folders.razor:17` | FoldersPageTests, FolderNavigationInteractionTests | Preserved scoped ID lookup. No new search or filter capability. |
| R11 | `Pages/FolderDetail.razor:81` | FolderNavigationInteractionTests | Typed folder and workspace navigation worked without blur. |
| R12 | `Pages/Workspace.razor:13` | WorkspacePageTests | Scope and identity precede detailed evidence. |
| R13 | `WorkspaceTrustSummary.razor:8` | WorkspaceTrustSummaryTests | Summary and state cues preserved. |
| R14 | `TenantScopeBanner.razor:5` | TenantScopeBannerTests | Authorization posture remains visible. |
| R15 | `MetadataOnlyFolderTree.razor:24` | MetadataOnlyFolderTreeTests, AA | Seven named headers. No file links or actions. |
| R16 | `TimelineEvidenceGrid.razor:8` | OperationTimelinePageTests, IncidentStreamPageTests | Both views retained their own safe evidence and disclosure rules. |
| R17 | `TrustMatrix.razor:13` | TrustMatrixTests, WorkspacePageTests, AA | Six dimensions, four in-page targets and two related pages. |
| R18 | `RedactedField.razor:6` | RedactedFieldTests, ConsoleEmptyStateTests | Disclosure and read availability remain distinct. |
| R19 | `MetadataCopyButton.razor:7` | NoMutationConsoleSweepTests | Read-only sweep includes populated indexing. |
| R20 | `MetadataOnlyFolderTree.razor:24` | AA, NoMutationConsoleSweepTests | Metadata grid exposed no browse, edit or download control. |
| R21 | `WorkspaceTrustSummary.razor:43` | ConsoleStatusTextTests, StateLabelGalleryTests | Independent state labels retained. |
| R22 | `TrustMatrix.razor:20` | AccessibilityContractSweepTests | Status text, accessible labels and non-color cues retained. |
| R23 | `Pages/Provider.razor:193` | ProviderStatusTextTests, DispositionLabelMapperTests | Provider disposition vocabulary retained. No retry control. |
| R24 | `Layout/MainLayout.razor.css:1` | AA | Fluent controls, local overflow and visible focus passed browser checks. |
| R25 | `Pages/Workspace.razor:33` | AccessibilityContractSweepTests | One accordion groups sections without nested cards. |
| R26 | `Pages/Workspace.razor:33` | WorkspacePageTests, AA | Eight existing sections. New durability and indexing panels remain outside this migration. |
| R27 | `Pages/Workspace.razor:71` | WorkspacePageTests, AA | Audit and timeline links remain connected. A collapsed metadata target opens and gets focus. |
| R28 | `Pages/IndexingStatus.razor:33` | ConsoleEmptyStateTests, UI | Unavailable and no matches stay separate. |
| R29 | `ConsoleErrorPanel.razor:7` | ConsoleErrorPanelTests | Safe category, escalation and guarded correlation retained. |
| R30 | `Pages/IndexingStatus.razor:63` | WithheldDisclosureTests, RedactedFieldTests | Distinct field markers remain visible. |
| R31 | `Pages/Folders.razor:17` | NoMutationConsoleSweepTests | Identifier entry navigates only. |
| R32 | `StillLoadingCancel.razor:8` | StillLoadingCancelTests | No new dialog. Cancel aborts only an outstanding read. |
| R33 | `SkeletonState.razor:25` | SkeletonStateTests | Labelled busy state, timed skeleton and cancellation passed. |
| R34 | `DegradedModeBanner.razor:13` | DegradedModeBannerTests, WorkspaceTrustSummaryTests | Missing checkpoint stays unknown. Freshness cues remain. |
| R35 | `SafeCopyId.razor:9` | SafeCopyIdTests, CorrelationCopyButtonTests | Monospace display and permitted copy behavior retained. |
| R36 | `Layout/MainLayout.razor:3` | E2E | Desktop shell and dense evidence surfaces rendered. |
| R37 | `Layout/MainLayout.razor.css:8` | E2E, AA | Tablet and mobile fallbacks passed. Wide grids scroll locally. |
| R38 | `Layout/MainLayout.razor.css:15` | AA | All scoped axe, keyboard and reflow tests passed. |
| R39 | `TimelineEvidenceGrid.razor:8` | E2E, AA | Four viewport sizes and three effective zoom widths covered. |
| R40 | `Pages/Workspace.razor.js:3` | AA, AccessibilityContractSweepTests | Forced colors, keyboard and non-color checks passed. Manual screen reader and color vision review NOT VERIFIED. |
| R41 | `WorkspaceTrustSummary.razor:73` | ConfidentialCopyGuardTests, WithheldDisclosureTests | Only permitted correlation references can appear. |
| R42 | `RedactedField.razor:6` | RedactionDisclosureMapperTests, RedactedFieldTests | Visible, Redacted, Withheld, Unknown and Missing remain distinct. |
| R43 | `Pages/Provider.razor:193` | ProviderPageTests, DispositionLabelMapperTests | Existing recovery and escalation semantics preserved. No new confirmation logic. |
| R44 | `ConsoleErrorPanel.razor:32` | ConsoleErrorPresenterTests | Denial and transient outage remain separate. |
| R45 | `WorkspaceTrustSummary.razor:72` | WorkspaceTrustSummaryTests | Existing commit evidence preserved. Separate durability panel NOT VERIFIED. |
| R46 | `Pages/IndexingStatus.razor:33` | UI, AA | Existing folder indexing route remains metadata-only. Workspace integration NOT VERIFIED. |
| R47 | `Pages/Provider.razor:53` | ProviderPageTests, NoMutationConsoleSweepTests | Existing provider disclosures retained. Epic 13 hardening delivery NOT VERIFIED. |

## Review

Independent medium two-pass review covered tracked and untracked UI files, consumers, shared components, tests, disclosure and copy paths, upstream primitives and generated evidence. The reviewer found root-relative fragment resolution, missing populated indexing coverage, stale PD10 hashes during editing and an intermediate workspace grouping that violated the shared accordion rule. All were corrected. A browser regression reproduced the root navigation, then checked the exact workspace URL, reopened metadata, focus on the Fluent toggle and grid visibility. The reviewer confirmed closure, with no rejected findings or remaining actionable gaps. Manual assistive-technology review, live identity-provider verification and the source-mode baseline remain open as noted above.

## Closure verification, 2027-01-02

Closed third (after `11.17` and `11.18`) in the approved `11.17 → 11.18 → 11.19` order under Jerome's `2027-01-01` Decision A (`docs/governance/approval-policy.md`) after hosted CI passed green on `main` (`6f5539d1`, [run `53269909887`](https://github.com/Hexalith/Hexalith.Folders/actions/runs/53269909887)). The prior `5bf26795`/`cf8b0c3b` E2E doc-count drift (`83` total: `53` non-accessibility, `30` accessibility) and `cd50eea2` AppHost catalog composition failure were resolved in [fix-hosted-ci-e2e-counts-and-apphost-catalog-result.md](../../../fix-hosted-ci-e2e-counts-and-apphost-catalog-result.md), and all hosted stages (`Stage 1–4`, `After unit tests hook`, `After integration tests hook`) completed green. Existing scope boundaries remain unchanged: manual assistive-technology review, live identity-provider sign-in, and Debug source-mode baseline remain unverified, and all remaining holds and governance restrictions stay intact.
