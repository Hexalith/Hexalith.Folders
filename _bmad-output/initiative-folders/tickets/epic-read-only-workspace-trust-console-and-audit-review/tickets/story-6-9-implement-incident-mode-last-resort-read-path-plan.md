---
ticket: 9
status: "done"
type: "feature"
baseline_revision: "90717e44c835ea2912c27c76b2a7574a62e55180"
---

# Story 6.9 · Implement incident-mode last-resort read path

## Intent

An ACL-checked incident stream when projections are degraded.

## Canonical acceptance criteria

**Given** projections are degraded and the actor has incident permission
**When** `/_admin/incident-stream` renders
**Then** incident-admin permission and fresh tenant/folder authorization are verified before stream lookup, result counting, checkpoint access, filtering, empty-state classification, or response shaping
**And** denial performs no protected observation, emits exactly one safe metadata-only audit record, and leaks no stream, tenant, folder, count, checkpoint, or event existence
**And** an authorized view shows a persistent degraded-mode banner, bounded C9-redacted event metadata, disposition labels from Story 6.3, and correlation/time-window copy affordance
**And** redacted values render through the shared redaction component from Story 6.4 with no relaxed policy or file content.

**Given** a protected request is denied or authoritative tenant/folder evidence is unavailable
**When** the incident UI renders the result
**Then** denial is terminal and does not invite retry, while authority unavailability is transient and does invite retry
**And** neither state reveals protected existence, tenant relationship, authorization reasoning, or anything beyond an operator-safe correlation reference.

## Lifecycle provenance

- Tracker status: `done`
- Manifest lifecycle snapshot: `done`
- Manifest execution authorization: `completed`
- Finishing a linked correction is not completion of this story. This plan migration does not authorize or certify work.

## Requirement trace

- R1 (FR12) — see the canonical criteria and original evidence below.
- R2 (FR28) — see the canonical criteria and original evidence below.
- R3 (FR31) — see the canonical criteria and original evidence below.
- R4 (FR36) — see the canonical criteria and original evidence below.
- R5 (FR39) — see the canonical criteria and original evidence below.
- R6 (FR45) — see the canonical criteria and original evidence below.
- R7 (FR46) — see the canonical criteria and original evidence below.
- R8 (FR52) — see the canonical criteria and original evidence below.
- R9 (FR53) — see the canonical criteria and original evidence below.
- R10 (FR54) — see the canonical criteria and original evidence below.
- R11 (FR55) — see the canonical criteria and original evidence below.
- R12 (FR56) — see the canonical criteria and original evidence below.
- R13 (FR57) — see the canonical criteria and original evidence below.

## Original build record

- Source artifact: `6-9-implement-incident-mode-last-resort-read-path.md`
- Historical build record status: `not recorded`

# Story 6.9: Implement incident-mode last-resort read path

Status: done

<!-- Note: Validation is optional. Run validate-create-story for quality check before dev-story. -->

## Story

As an operator,
I want an ACL-checked incident stream when projections are degraded,
so that diagnosis can continue while read models recover.

## Acceptance Criteria

> **Epic 6.9 BDD (verbatim, epics.md L1429–1434):**
> **Given** projections are degraded and the actor has incident permission
> **When** `/_admin/incident-stream` renders
> **Then** it shows a persistent degraded-mode banner, raw event metadata, disposition labels from Story 6.3, and correlation/time-window copy affordance
> **And** redacted values render through the shared redaction component from Story 6.4 with no relaxed policy.

> **CRITICAL SCOPING FACT (read before coding):** There is **no** dedicated raw-event-stream / incident endpoint in the OpenAPI Contract Spine or the generated SDK, and the UI is forbidden from direct EventStore access (F-2, concern #11). The only metadata-only, time-ordered, "for incident reconstruction" read available to the console is the **already-shipped** folder-scoped `IClient.ListOperationTimelineAsync(...)` (Story 6.1). This story therefore delivers the F-6 **operator experience** (persistent degraded banner + disposition-beside-raw-event + redaction-with-no-relaxation + correlation/time-window copy + server-enforced ACL) **on top of the existing operation-timeline read** — it does **not** add or change any endpoint, SDK method, generated client, package, or OpenAPI content. The deeper architectural vision of a projection-independent authoritative event-stream read is **reference-pending** (a Workstream-7 / release concern), not shippable in this MVP without touching frozen contracts. See Dev Notes → "Scope & the projection-independence variance".

Decomposed, testable acceptance criteria:

1. **Incident-stream page** exists at `@page "/_admin/incident-stream"`. Page root `<div data-testid="console-page-incident-stream-root">`, exactly one `<h1>` (e.g. `Incident stream · @Folder`). Folder context is supplied via `[Parameter, SupplyParameterFromQuery] string? Folder` and pagination via `[Parameter, SupplyParameterFromQuery] string? Cursor`. (Concrete route fixed here per wireflow §1.2 note "each owning story fixes its concrete route"; folder is a query param, not a path segment, so the literal F-6 route `/_admin/incident-stream` is preserved.)
2. **Persistent degraded-mode banner (F-6 guardrail 1)** renders a **new `DegradedModeBanner` component** that is **always present** while on this page (unconditional — this *is* the degraded-mode page; the banner is not gated on detecting degradation). It shows the text *"DEGRADED MODE — events shown may be incomplete or out of order."* plus *"Last projection checkpoint: `<HH:MM:SS UTC>`"*, conveyed by **text + icon + colour, never colour alone** (UX-DR14). `data-testid="incident-degraded-mode-banner"`; accessible as a labelled region/`role="status"`. The checkpoint timestamp is the **freshness `ObservedAt`** of the operation-timeline read, formatted UTC; an absent/`default` observed-at renders **"unknown"**, never a fabricated `0001-01-01` and never "Current" (UX-DR26 freshness honesty).
3. **Raw event metadata (F-6 guardrail 2 / "raw event metadata"):** when a folder is supplied and authorized, render the `OperationTimelinePage.Entries` newest-first as the incident event list. Each row surfaces, where authorized: evidence **timestamp**, **operation** id, **task** id, **correlation** id, **workspace reference**, the **state transition** `from → to` (the raw technical lifecycle vocabulary via `<TechnicalStateMetadata>`), **sanitized result**, **retryable** posture (advisory, never an action), and **duration** (ms).
4. **Disposition labels from Story 6.3 rendered alongside the raw event type (F-6 guardrail 2):** every event row renders `<OperatorDispositionBadge Disposition="@row.Disposition" />` **beside** the raw technical state transition so operators do not switch vocabularies mid-incident. The disposition is the **server-computed `StateTransition.Disposition` passed through verbatim** (never re-derived from `ToState`).
5. **Correlation + time-window copy affordance (F-6 guardrail 3):** a **new `CorrelationCopyButton` component** provides a one-click, **read-only** clipboard copy (JS `navigator.clipboard.writeText`, `<button type="button">`, no `form`/dialog — must not trip the mutation guard) of a **metadata-only** handoff payload: the page read **correlation id** + the **timestamp window** of the currently-shown events (oldest..newest `EvidenceTimestamp`, UTC). `data-testid="incident-correlation-copy"`; keyboard reachable with an accessible label. The payload contains only correlation id + UTC timestamps — never secrets, paths, file contents, or provider payloads.
6. **Redaction applied with NO relaxed policy (AC line 2 / F-5 / §3.6):** every redactable field routes through the **shared shipped `<RedactedField>`** fed by `RedactionDisclosureMapper`, using the **identical** mapping the operation-timeline page uses — redaction does **not** relax just because projections are degraded. Reuse `OperationTimelineEntryView.Create(entry)` to assemble each row (do **not** reinvent the mapping): workspace reference is redactable (`FromAuditRedaction`); ids (`OperationId`/`TaskId`/`CorrelationId`/`TimelineEntryId`) render via `<SafeCopyId>` and `<RedactedField Disclosure="Missing">` when blank; the evidence timestamp is a plain `DateTimeOffset`. `Redacted` ≠ `Unknown` ≠ `Missing` ≠ `Visible` stay visibly/semantically distinct; only `Redacted` shows the lock icon; **a redacted value is never emitted to the DOM**.
7. **Tenant scope rendered (scope-before-evidence, UX-DR4/DR6):** `<TenantScopeBanner Permissions="@_permissions" />` renders above the `<h1>`, sourced from `IUserContextAccessor.TenantId` **internally** — **never** from the `?folder=` query, `?cursor=`, or any client input. The supplementary permissions read uses the swallow-denial `TryReadAsync` helper.
8. **Incident permission is enforced server-side (safe denial, UX-DR21):** the page does **not** implement a client-side authorization gate on a self-asserted claim. The ACL/`eventstore:permission=admin` decision is the server's: a `HexalithFoldersApiException` on the `ListOperationTimelineAsync` read renders `<ConsoleErrorPanel>` (via `ConsoleErrorPresenter.FromException`), showing the **canonical category token only** (never raw server text, never a `not_found`-vs-`*_denied` existence oracle), and **suppresses the event table**. The degraded banner + scope banner + single `<h1>` still render. The `Administer` posture (`FolderPermissionLevel.Administer`) may be surfaced advisorily via the scope banner, but is **not** the authoritative gate.
9. **Folderless / empty / unavailable states (UX-DR20):** the page root + single `<h1>` + degraded banner render in **every** state. (a) No `?folder=` supplied → an instruction/empty state guiding the operator to open the stream for a specific folder (`<ConsoleEmptyState>` with an appropriate reason or a labelled instruction paragraph) — never an error, never a fabricated event list. (b) Zero authorized rows → `<ConsoleEmptyState Reason="EmptyStateReason.NoMatches" />`. (c) Transport failure (`HttpRequestException`/`TaskCanceledException`) or projection-down → `<ConsoleEmptyState Reason="EmptyStateReason.ReadModelUnavailable" />`.
10. **Pagination is cursor-based and read-only:** the `Cursor` query parameter drives the load; a "Next page" **`<a href>`** (never a button/form) appears when `Page.IsTruncated` with a non-blank `Page.Cursor`, otherwise an "End of results" marker. The next-page href preserves the `?folder=` value. No client-side filtering/hiding of returned rows.
11. **"Filtered" = server capability only — NO filter UI (C4):** pass `filter: null` on every `ListOperationTimelineAsync` call; render no filter control implying unsupported filtering works.
12. **Read-only / metadata-only (F-2 / concern #11):** the page passes `ShouldHaveNoMutationAffordances()` (no `form`/`fluentinputform`/`fluentdialog`/`[data-fc-command]`/`[data-fc-mutation]`), registers no command manifest, and renders no file contents, raw diffs, raw/absolute paths, secrets, credential values, or unauthorized-resource existence. A pure read-render page consuming an existing DTO introduces **no new safety channel** (no `safety-channel-inventory.json` change).
13. **Connected evidence (UX-DR19):** the incident stream is reachable, not orphaned — add a cross-link to `/_admin/incident-stream?folder={FolderId}` from `FolderDetail` (and/or the `OperationTimeline` page), and have the incident page cross-link back to the folder's operation-timeline / audit-trail. The incident-stream link copy frames it as the **last-resort** path.
14. **Out of scope — do not pull neighbouring stories in (review-failure flags):** **F-7 perceived-wait UX (skeleton at 400 ms, "still loading…[cancel]" at 2 s) is Story 6.10** — render a simple labelled `data-testid="console-page-incident-stream-loading" aria-busy="true"` paragraph only; do not build `SkeletonState`/`StillLoadingCancel`. **Formal WCAG/no-mutation release verification is Story 6.11** — build accessibly (one `<h1>`, non-colour-only status, keyboard-reachable links/copy), but the formal audit is 6.11. **No new endpoint, SDK method, generated client, package, or OpenAPI edit.**
15. **Tests + gates:** bUnit page tests (`tests/Hexalith.Folders.UI.Tests`) cover render in all states (folderless / authorized / safe-denial / empty / unavailable), the persistent banner, raw-event field set, disposition-beside-raw, redaction distinctness + no-leak, the copy affordance (no-mutation + composed payload), freshness honesty, pagination, and `ShouldHaveNoMutationAffordances()`; component tests cover `DegradedModeBanner` (always-present, checkpoint honesty, non-colour-only) and `CorrelationCopyButton` (no-mutation, accessible, copies the composed value). An E2E route smoke test is added with a `ConsoleRoutes.IncidentStream(folderId)` builder. The full UI lane stays green over the **422/422** post-6.8 baseline, with **zero** edits to `src/Hexalith.Folders.Client/Generated/`, `Directory.Packages.props`, the OpenAPI spine, or any `*.csproj`/`*.slnx`.

## Tasks / Subtasks

- [x] **Task 1 — `DegradedModeBanner` component (F-6 guardrail 1)** (AC: 2)
  - [x] Create `src/Hexalith.Folders.UI/Components/DegradedModeBanner.razor` (+ `.razor.cs` if logic warrants; a small inline `@code` block is acceptable — match the shape of sibling shared components like `SafeCopyId`/`RedactedField`).
  - [x] Parameters: `[Parameter] public string? LastCheckpointUtc { get; set; }` (already-formatted UTC string, or null → caller passes "unknown"). Do **not** inject `IClient` here — the banner is a dumb presentational component fed by the page (keeps it reusable/testable).
  - [x] Render: a labelled region (`role="status"` or `<section aria-label="Degraded mode notice">`) with `data-testid="incident-degraded-mode-banner"`, a danger/warning icon from `FoldersConsoleIcons` (`ErrorCircle16()` or `Warning16()`, `aria-hidden`), the fixed text "DEGRADED MODE — events shown may be incomplete or out of order.", and "Last projection checkpoint: {value}". Style with shared `fc-*` classes (a danger/red slot) — text + icon + colour, **never colour alone**. **No `.razor.css`.**
- [x] **Task 2 — `CorrelationCopyButton` component (F-6 guardrail 3)** (AC: 5, 12)
  - [x] Create `src/Hexalith.Folders.UI/Components/CorrelationCopyButton.razor` modelled on `SafeCopyId.razor` (`@inject IJSRuntime Js`, `<button type="button">`, `navigator.clipboard.writeText`, `.ConfigureAwait(false)`).
  - [x] Parameters: `[Parameter, EditorRequired] public string CorrelationId { get; set; }`, `[Parameter] public string? TimeWindow { get; set; }` (pre-formatted "minTs..maxTs" UTC, or null), `[Parameter] public string? AdditionalCssClass`. Compose the copied payload as a metadata-only string, e.g. `correlationId={CorrelationId}; window={TimeWindow ?? "unknown"}`.
  - [x] `data-testid="incident-correlation-copy"`; accessible `aria-label`/`title` ("Copy correlation id and time window"); keyboard reachable. Display a short human label next to the button (not the whole payload). Read-only — must pass `ShouldHaveNoMutationAffordances()`.
- [x] **Task 3 — `IncidentStream` page** (AC: 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 14)
  - [x] Create `src/Hexalith.Folders.UI/Components/Pages/IncidentStream.razor` + `IncidentStream.razor.cs` (`public partial class IncidentStream : ComponentBase`, `namespace Hexalith.Folders.UI.Components.Pages`). `@page "/_admin/incident-stream"`. (File lives under `Components/Pages/` per the as-built convention — see Project Structure Notes for the variance vs the architecture's literal `Pages/_Admin/` path.)
  - [x] `[Parameter, SupplyParameterFromQuery] public string? Folder { get; set; }` and `[Parameter, SupplyParameterFromQuery] public string? Cursor { get; set; }`. `[Inject] private IClient Client { get; set; } = default!;`.
  - [x] `OnParametersSetAsync` (mirror `OperationTimeline.razor.cs` exactly): reset state, `_correlationId = Guid.NewGuid().ToString()`, `freshness = ReadConsistencyClass.Eventually_consistent`. **If `Folder` is blank → set a folderless flag and return after the banner data is set (no read).** Otherwise: supplementary `_permissions = await TryReadAsync(() => Client.GetEffectivePermissionsAsync(Folder, _correlationId, freshness))`; primary `_timeline = await Client.ListOperationTimelineAsync(Folder, _correlationId, freshness, Cursor, PageLimit, filter: null).ConfigureAwait(false)` in `try/catch` splitting `HexalithFoldersApiException` → `ConsoleErrorPresenter.FromException` → `<ConsoleErrorPanel>`; `HttpRequestException`/`TaskCanceledException` → `_unavailable = true`. `.ConfigureAwait(false)` on every await (CA2007 is warnings-as-error). `PageLimit` const = 50.
  - [x] Render order (every state keeps root + banner + single `<h1>`): `<TenantScopeBanner Permissions="@_permissions" />` → `<DegradedModeBanner LastCheckpointUtc="@CheckpointLabel()" />` → `<h1>Incident stream · @(Folder ?? "no folder selected")</h1>` → a `<CorrelationCopyButton>` (when a read happened) → branch (loading → error → unavailable/null → folderless instruction → NoMatches → event table) → pagination + freshness footer → back-links.
  - [x] Event table: copy `OperationTimeline.razor`'s `<table>` structure verbatim (plain semantic `<table>`/`<caption>`/`<thead scope="col">`/`<tbody>` `@foreach`), assembling each row via `OperationTimelineEntryView.Create(entry)`. Render `<OperatorDispositionBadge>` **beside** the `<TechnicalStateMetadata>` from→to (guardrail 2). Route every redactable field through `<RedactedField>`/`<SafeCopyId>` exactly as the timeline page does.
  - [x] Helpers: `CheckpointLabel()` returns the freshness `ObservedAt` formatted `"u"`/UTC or "unknown" (reuse the `OperationTimeline` `ObservedAtLabel()` discipline — never `0001-01-01`); `TimeWindowLabel()` computes "minTs..maxTs" from the visible entries' `EvidenceTimestamp` (skip `default` values; "unknown" when none); `NextPageHref()` builds `/_admin/incident-stream?folder={Uri.EscapeDataString(Folder)}&cursor={Uri.EscapeDataString(page.Cursor)}` with `string.Create(CultureInfo.InvariantCulture, …)`; private static `TryReadAsync<T>` swallow-denial helper (copy from `OperationTimeline.razor.cs`).
- [x] **Task 4 — Connected-evidence cross-links** (AC: 13)
  - [x] `Components/Pages/FolderDetail.razor`: in the "Audit & timeline" `<dd>` (L45–49), add a third link `<a href="@($"/_admin/incident-stream?folder={FolderId}")" data-testid="console-page-folder-detail-incident-stream-link">Incident stream (last resort)</a>` (mirror the existing audit/provider link additions; URL-escape consistently with siblings).
  - [x] `IncidentStream.razor`: cross-link back to `/folders/{Folder}/operation-timeline` and `/folders/{Folder}/audit-trail` (only when `Folder` is present), so the incident view is connected, not isolated.
  - [x] (Optional, light) add the same incident cross-link to `OperationTimeline.razor`'s link paragraph if it reads naturally; do not over-scope.
- [x] **Task 5 — Routes + tests** (AC: 15)
  - [x] `tests/Hexalith.Folders.UI.E2E.Tests/Routes/ConsoleRoutes.cs`: add `public static string IncidentStream(string folderId) => string.Create(CultureInfo.InvariantCulture, $"/_admin/incident-stream?folder={folderId}");` (this file is the single source of route strings).
  - [x] `tests/Hexalith.Folders.UI.Tests/IncidentStreamPageTests.cs`: `DiagnosticTestContext.Create()`, stub `IClient` with NSubstitute (`ListOperationTimelineAsync(...).Returns(page)` / `.ThrowsAsync(new HexalithFoldersApiException("denied", 403, body, EmptyHeaders, null))`). Render via `ctx.Render<IncidentStream>()`; set `?folder=`/`?cursor=` query params via `NavigationManager.NavigateTo("/_admin/incident-stream?folder=folder-1")` **before** render (these are `[SupplyParameterFromQuery]`, not route params). Cover: root + single `<h1>` + scope-banner-before-`<h1>`; banner **always present** in every branch (folderless, authorized, denied, unavailable, empty); raw-event field set rendered; disposition badge present beside the technical transition; redaction distinctness (`[data-fc-disclosure="redacted|unknown|missing"]`, redacted value `Markup.ShouldNotContain(...)`); freshness honesty (checkpoint "unknown" for absent, never "0001"); pagination (`…-next` href contains `cursor=` **and** `folder=` when truncated, else `…-end`); folderless instruction state; safe denial (`console-error-category` = canonical token, no event table); transport failure → `[data-fc-empty-reason="read_model_unavailable"]`; `ShouldHaveNoMutationAffordances()`. Add `#pragma warning disable xUnit1051`.
  - [x] `tests/Hexalith.Folders.UI.Tests/DegradedModeBannerTests.cs`: renders the testid, the fixed DEGRADED-MODE text, the checkpoint value (and "unknown" when null), an icon present, and is not colour-only (assert text + icon present).
  - [x] `tests/Hexalith.Folders.UI.Tests/CorrelationCopyButtonTests.cs`: renders `incident-correlation-copy`, `<button type="button">`, accessible label; `ShouldHaveNoMutationAffordances()`; (the composed payload string is assertable via the button's bound value / a JSInterop invocation assertion using bUnit's `JSInterop` setup).
  - [x] `tests/Hexalith.Folders.UI.Tests/FolderDetailPageTests.cs`: add a test proving the FolderDetail → incident-stream cross-link renders with the `?folder=` query (mirror the existing audit-link-resolved test). **Record this modified test file in the File List** (the recurring 6.6/6.7/6.8 File-List lapse).
  - [x] `tests/Hexalith.Folders.UI.E2E.Tests/Smoke/IncidentRouteSmokeTests.cs`: mirror `Smoke/AuditRouteSmokeTests.cs` (`[Collection(PlaywrightCollection.Name)]`, `IClassFixture<AspireConsoleHostFixture>`); navigate `new Uri(_host.BaseAddress, ConsoleRoutes.IncidentStream("smoke-folder"))`, assert `response.Status.ShouldBeInRange(200, 399)`, page-root visible, `h1` count 1 (backend-less host degrades to read-model-unavailable but still renders root + banner + single `<h1>`).
- [x] **Task 6 — Verify gates green & record fidelity** (AC: 15)
  - [x] Build/test with the **Windows SDK** (`/mnt/c/Program Files/dotnet/dotnet.exe`); capture the baseline `dotnet test tests/Hexalith.Folders.UI.Tests` count (expect **422/422** post-6.8), then the final count. Build `tests/Hexalith.Folders.UI.E2E.Tests`.
  - [x] Confirm `NavigationContractTests.Console_DoesNotRegisterAnyDomainCommandManifest` and `ScaffoldContractTests.ProjectReferencesFollowAllowedDependencyDirection` stay green (the two pre-existing IntegrationTests/LoadTests `ScaffoldContractTests` reds are **not** 6.9 regressions). `git diff --stat src/Hexalith.Folders.Client/Generated/` empty; `Directory.Packages.props`, OpenAPI spine, and all `*.csproj`/`*.slnx` untouched; no new `<PackageReference>`/`<ProjectReference>`.
  - [x] Record the **complete** File List (every source AND test file, including modified test files) and the accurate test count in the Dev Agent Record.

## Dev Notes

**Scope is UI-only, and built on an existing read.** This story adds Blazor components/pages in `Hexalith.Folders.UI` that consume the **already-shipped** typed SDK (`IClient.ListOperationTimelineAsync` from Story 6.1, frozen by the Contract Spine / NSwag generation in Stories 1.11/1.12) and reuse the shipped console components. It does **not** add or change any endpoint, SDK method, generated client, package, or OpenAPI content.

### Scope & the projection-independence variance (read first)

- The architecture's F-6 vision (architecture.md L550) describes a *"separate ACL-checked event-stream view … available when projections are degraded … surfaces latest events … for operators with `eventstore:permission=admin`"* — implying a read path to **authoritative event streams** that survives when the projections themselves are broken.
- **That projection-independent read is not shippable in this MVP** without violating frozen constraints: (a) the OpenAPI spine + generated client are forbidden-touch and expose **no** raw-event/incident endpoint (verified: `grep` of the spine + `src/Hexalith.Folders.Client/Generated/` finds only the audit/timeline "incident reconstruction" methods); (b) the UI is forbidden direct EventStore access (F-2, concern #11 — "reads only from projections via the SDK"); (c) every SDK read method is folder-scoped.
- **As-built decision (honest and shippable):** deliver the F-6 **operator experience and guardrails** on top of the existing folder-scoped `ListOperationTimelineAsync` (the explicit "metadata-only … for incident reconstruction" surface, the closest available "raw event metadata"). Treat each operation-timeline entry as a raw event row (state transition = the raw technical event vocabulary). Surface the deeper projection-independence as **reference-pending** (a release / Workstream-7 concern), exactly as the console already treats C2/C3/C4/C5 reference-pending markers (wireflow §7). **Document this variance in the Dev Agent Record** so the reviewer does not flag a missing endpoint as a defect.
- This satisfies AC line 1 ("raw event metadata, disposition labels …, correlation/time-window copy affordance") and the wireflow §3.5 component plan (`DegradedModeBanner`, `IncidentStream`, `CorrelationCopyButton`) without fabricating contract surface.

### Technical requirements (dev-agent guardrails)

- **Bind to the SDK (NSwag) types, NOT server records.** `Hexalith.Folders.UI` references `Hexalith.Folders.Client` only. Use `Hexalith.Folders.Client.Generated.*`: `OperationTimelinePage` (`.Entries`, `.Page` (`PaginationMetadata`: `IsTruncated`/`Cursor`/`TruncatedReason`), `.Freshness` (`FreshnessMetadata`: `Stale`/`ObservedAt`), `.RetentionClass`), `OperationTimelineEntry` (`TimelineEntryId`, `EvidenceTimestamp` plain `DateTimeOffset`, `OperationId`/`TaskId`/`CorrelationId` plain strings, `WorkspaceReference` `RedactableDiagnosticIdentifier`, `StateTransition` `DiagnosticStateTransition` (`FromState`/`ToState` `LifecycleState` enums, `Disposition` `OperatorDispositionLabel` enum), `SanitizedResult` `CanonicalErrorCategory` enum, `Retryable` bool, `DurationMilliseconds` int). No `Enum.Parse`/string-parsing — the generated client deserializes wire strings into enums. (A parallel server-side `Hexalith.Folders.Contracts.Projections.*` record set with `string` fields exists — **ignore it; the UI never references Contracts.**)
- **SDK method (interface `IClient`):** `Task<OperationTimelinePage> ListOperationTimelineAsync(string folderId, string x_Correlation_Id, ReadConsistencyClass? x_Hexalith_Freshness, string cursor, int? limit, string filter)`. Call the **no-`CancellationToken`** overload (as all existing pages do). `GetOperationTimelineEntryAsync(...)` exists for an optional detail route — **not required** by this story.
- **Call discipline (mirror `OperationTimeline.razor.cs` exactly — it is the template):**
  - One fresh correlation id per page load: `_correlationId = Guid.NewGuid().ToString()`, passed to every call, surfaced via `CorrelationCopyButton` + `SafeCopyId`.
  - `ReadConsistencyClass.Eventually_consistent` on every read (eventually-consistent browsing — never the active snapshot probe). Even in "incident" framing, this is still a passive read; do not invent a different consistency mode.
  - `filter: null` on every call (C4 rejection-only — a non-null filter returns `400`/`filter_not_yet_supported`). `limit: PageLimit` (const 50; server clamps).
  - `.ConfigureAwait(false)` on **every** await (CA2007 is warnings-as-error in the UI project).
  - Override `OnParametersSetAsync` (not `OnInitializedAsync`) — query params (`Folder`, `Cursor`) drive the load and it re-runs on change.
  - Primary read `try/catch`: `HexalithFoldersApiException` → `ConsoleErrorPresenter.FromException(ex, _correlationId)` → `<ConsoleErrorPanel>`; `HttpRequestException`/`TaskCanceledException` → `_unavailable = true` → `<ConsoleEmptyState Reason="EmptyStateReason.ReadModelUnavailable" />`. Supplementary permissions read via the private static `TryReadAsync<T>(Func<Task<T>>)` that swallows those → `null`.
- **Persistent banner ≠ conditional banner.** The `DegradedModeBanner` is rendered **unconditionally** on this page (it *is* the degraded-mode surface reached via a runbook link), in every branch including loading/denial/empty/unavailable. Do not gate it on detecting staleness — that would defeat the F-6 intent ("sleep-deprived operator following a runbook link must not land on a raw event stream with zero scaffolding").
- **Checkpoint timestamp = freshness honesty.** "Last projection checkpoint" is the timeline read's `Freshness.ObservedAt` (UTC, `"u"` format); absent/`default` → "unknown". Reuse the `OperationTimeline` `ObservedAtLabel()` discipline verbatim — never present `0001-01-01` or "Current" for absent freshness (UX-DR26; the recurring 6.7/6.8 freshness-honesty review fix).
- **Redaction reuse, no relaxation.** Assemble rows with `OperationTimelineEntryView.Create(entry)` (already maps `WorkspaceReference` via `RedactionDisclosureMapper.FromAuditRedaction` and nulls non-Visible values). Render exactly as `OperationTimeline.razor` does. The §3.6 contract is explicit: incident mode does **not** relax redaction. Tests must assert a redacted workspace value is absent from `Markup`.
- **Disposition primary/alongside (F-4 + guardrail 2):** pass the server-computed `entry.StateTransition.Disposition` straight to `<OperatorDispositionBadge>` (via the view-model's `Disposition`); render it **beside** the raw `<TechnicalStateMetadata>` from→to. Do **not** re-run `DispositionLabelMapper.ResolveDisposition` over `ToState` (the 6.7/6.8 "prefer the server value" lesson).
- **Copy payload is metadata-only.** `CorrelationCopyButton` copies only `correlationId` + a UTC timestamp window. Never include secrets, tokens, raw paths, file contents, provider payloads, or unauthorized-resource existence. The window is derived from the visible entries' `EvidenceTimestamp` (skip `default`).
- **Tenant authority** is server-side from authenticated claims + EventStore envelope; the UI sends no tenant id and reads `?folder=` only as a comparison input passed to the SDK (the server authorizes it). `TenantScopeBanner` reads `IUserContextAccessor.TenantId` for display only.

### Architecture compliance

- **F-1/F-2/F-3:** Blazor Server (Interactive Server, set once globally — **no per-page `@rendermode`**), reads only from projections via the `Hexalith.Folders.Client` SDK, Fluent UI via the FrontComposer/Shell pattern. No direct EventStore aggregate access; no `AddHexalithEventStore`.
- **F-6 (this story):** the three guardrails are mandatory and load-bearing — (1) persistent red degraded banner with last-checkpoint, (2) operator-disposition labels beside raw event types, (3) one-click copy correlationId + time window. **F-5 lock icons still apply** — redaction does not relax (architecture L550, wireflow §3.5/§3.6).
- **Out of scope — do not pull neighbours in:** F-7 perceived-wait (skeleton/cancel) is **6.10** (simple `aria-busy` loading paragraph here); formal WCAG/no-mutation audit is **6.11**; no filter UI (**C4**). Note F-7 grants degraded/incident flows up to **5 s p95** (vs 1.5 s primary) — this story must not *regress* perf but does not *implement* the perceived-wait affordances.
- **No-mutation / metadata-only is non-negotiable:** pass `ShouldHaveNoMutationAffordances()`, keep `IFrontComposerRegistry.GetManifests()` empty (no domain command manifest), render no file contents/diffs/paths/secrets/credential values/unauthorized-existence. The safety-invariant gate scans the `console-payloads` channel against `tests/fixtures/audit-leakage-corpus.json` sentinels — no sentinel may reach the DOM. A pure read-render page over an existing DTO adds **no new safety channel** (no `safety-channel-inventory.json` change).

### Library / framework requirements

- **Target:** `net10.0`, C# `LangVersion=latest`, nullable enabled, warnings-as-errors. Build/test **only** with the **Windows SDK** `/mnt/c/Program Files/dotnet/dotnet.exe` — the WSL-native SDK fails the `global.json` 10.0.300 pin. **No external/web version research is needed:** every dependency (Blazor Server .NET 10, Fluent UI Blazor `5.0.0-rc.2`, bUnit, NSubstitute, Shouldly, JS clipboard interop) is repo-pinned and already in use; per project-context, repo config is authoritative over any drift, and this story introduces no new library.
- **Reuse these shipped components (do NOT reinvent), all `Hexalith.Folders.UI.Components` unless noted:**
  - `OperatorDispositionBadge` — `[EditorRequired] OperatorDispositionLabel Disposition`, `string? ColumnHeader`, `string? AdditionalCssClass`. `data-testid="operator-disposition-badge"`.
  - `TechnicalStateMetadata` — `[EditorRequired] LifecycleState State`, `string? ColumnHeader`, `bool IncludePrefix = true` (use `false` in dense cells). `data-fc-technical-state`.
  - `RedactedField` — `[EditorRequired] FieldDisclosure Disclosure`, `string? Value` (rendered only when `Visible`), `string? ColumnHeader`, `string? RedactedExplanation`, `string? UnknownText`, `string? MissingText`, `string? AdditionalCssClass`, `bool Monospace`. `data-testid="redacted-field"`, `data-fc-disclosure="visible|redacted|unknown|missing"`.
  - `SafeCopyId` — `[EditorRequired] string? Value`, `string? ColumnHeader`, `string? CodeTestId`. Read-only clipboard copy (does not trip the mutation guard); the **template for `CorrelationCopyButton`**. Wrapper `data-testid="safe-copy"`, button `safe-copy-button`.
  - `TenantScopeBanner` — `EffectivePermissions? Permissions`. `data-testid="tenant-scope-banner"`.
  - `ConsoleEmptyState` — `[EditorRequired] EmptyStateReason Reason` (`NoMatches`/`InsufficientFilterScope`/`ReadModelUnavailable`/`DeniedAccess`).
  - `ConsoleErrorPanel` — `[EditorRequired] ConsoleErrorView Error`.
  - `FoldersConsoleIcons` (`Hexalith.Folders.UI.Components.Icons`) for the banner icon — `ErrorCircle16()`/`Warning16()`. The `Microsoft.FluentUI…Icons` package is deliberately **off** the reference graph — do **not** add it.
- **Reuse these services (`Hexalith.Folders.UI.Services`):** `RedactionDisclosureMapper`, `FieldDisclosure`, `ConsoleStatusText` (`ResolveReasonCategoryLabel(CanonicalErrorCategory)`), `ConsoleErrorPresenter`, `DispositionLabelMapper`, `EmptyStateReason`. Reuse the **`OperationTimelineEntryView`** assembler (`Components/Models/`) — do not write a parallel row model.
- **No new enum switch expected** (all enums already have total mappers). If you genuinely add one, follow the established `ConsoleStatusText` pattern: total switch, throw `ArgumentOutOfRangeException` on unknown, with a totality `[Theory]` over `Enum.GetValues<T>()` (force `en-US`) + throw-on-undefined `[Fact]`.
- **Forbidden touches:** `src/Hexalith.Folders.Client/Generated/**`, `src/Hexalith.Folders.Client/Compat/**`, `Directory.Packages.props`, `src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml`. No new package or project references (UI may reference only `Hexalith.Folders.Client` + `Hexalith.FrontComposer.Shell`).

### File structure requirements

- Page: `src/Hexalith.Folders.UI/Components/Pages/IncidentStream.razor` (+ `.razor.cs`) — code-behind `partial class : ComponentBase`, `namespace Hexalith.Folders.UI.Components.Pages`, `@page "/_admin/incident-stream"`.
- Shared components: `src/Hexalith.Folders.UI/Components/DegradedModeBanner.razor`, `src/Hexalith.Folders.UI/Components/CorrelationCopyButton.razor` (flat under `Components/`, matching `SafeCopyId`/`RedactedField`/`OperatorDispositionBadge`).
- **No `.razor.css`** anywhere — styling uses shared `fc-*` classes from `Hexalith.FrontComposer.Shell`.
- Explicit per-page `@using` (the `_Imports.razor` does NOT import `…Client.Generated` or `…UI.Services`): `System.Globalization`, `Hexalith.Folders.Client.Generated`, `Hexalith.Folders.UI.Components`, `Hexalith.Folders.UI.Components.Models`, `Hexalith.Folders.UI.Services`. (`Hexalith.Folders.UI.Components` *is* imported globally via `_Imports.razor` L11, but the existing pages re-declare it for clarity — match the sibling convention.)
- Page-root + heading contract (load-bearing for tests): one outer `<div data-testid="console-page-incident-stream-root">`, exactly one `<h1>` (shell focuses it via `<FocusOnNavigate Selector="h1" />`; add no competing skip link), kebab-case `data-testid` prefixed `console-page-incident-stream-`.
- Tables: plain semantic `<table>` (`<caption>`/`<thead>` `<th scope="col">`/`<tbody>` `@foreach`). **No `FluentDataGrid`.** Copy `OperationTimeline.razor`'s table verbatim as the structural template.

### Testing requirements

- **bUnit lane — `tests/Hexalith.Folders.UI.Tests/`** (bUnit + xUnit v3 + NSubstitute + Shouldly). Use `DiagnosticTestContext.Create(tenantId = "tenant-a", userId = "user-a")` → `(BunitContext Ctx, IClient Client, IUserContextAccessor UserContext)`; stub the SDK with `client.ListOperationTimelineAsync(Arg.Any<…>()…).Returns(page)` / `.ThrowsAsync(new HexalithFoldersApiException("denied", 403, body, EmptyHeaders, null))`. The page reads `?folder=`/`?cursor=` from the query, so set them via `Ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("/_admin/incident-stream?folder=folder-1&cursor=…")` **before** `Ctx.Render<IncidentStream>()` (these are `[SupplyParameterFromQuery]`, **not** route params — do not pass them via `p.Add(...)`). Wrap async assertions in `rendered.WaitForAssertion(...)`. Add `#pragma warning disable xUnit1051`. **NSubstitute `Received(...)` gotcha (6.8 fix):** when asserting a null `filter` arg, use `Arg.Is<string>(f => f == null)`, not a bare `null` literal mixed with `Arg` matchers (avoids `AmbiguousArgumentsException`).
- **Assertion vocabulary to cover:** page-root testid + exactly one `<h1>` + `tenant-scope-banner` ordered before `<h1>`; `incident-degraded-mode-banner` present in **every** branch (folderless, authorized, denied, unavailable, empty); raw-event field set rendered; `operator-disposition-badge` present beside the technical transition; `ShouldHaveNoMutationAffordances()` (`ConsoleTestAssertions.cs`); redaction distinctness (`[data-fc-disclosure="redacted|unknown|missing"]`, redacted value `Markup.ShouldNotContain(...)`); freshness/checkpoint honesty (absent → "unknown", never "0001"); pagination (`…-next` href contains both `cursor=` and `folder=` when truncated, else `…-end`); folderless instruction state (no read attempted — assert `client.DidNotReceive().ListOperationTimelineAsync(...)`); safe denial (`console-error-category` = canonical token, table absent); transport failure (`HttpRequestException`) → `[data-fc-empty-reason="read_model_unavailable"]` with root + banner + single `<h1>` still rendered; `incident-correlation-copy` present and read-only.
- **Component tests:** `DegradedModeBannerTests` (testid, fixed text, checkpoint value + "unknown" fallback, icon present, not colour-only); `CorrelationCopyButtonTests` (testid, `<button type="button">`, accessible label, no-mutation; assert the composed payload via bUnit `JSInterop` setup — `ctx.JSInterop.SetupVoid("navigator.clipboard.writeText", _ => true)` then verify the invocation argument).
- **E2E lane — `tests/Hexalith.Folders.UI.E2E.Tests/`** (Playwright, deferred): `Smoke/IncidentRouteSmokeTests.cs` mirroring `Smoke/AuditRouteSmokeTests.cs` (`[Collection(PlaywrightCollection.Name)]`, `IClassFixture<AspireConsoleHostFixture>`); navigate `new Uri(_host.BaseAddress, ConsoleRoutes.IncidentStream("smoke-folder"))`, assert `response.Status.ShouldBeInRange(200, 399)`, page-root visible, `h1` count 1. The backend-less host degrades to read-model-unavailable — which is exactly why catching `HttpRequestException`/`TaskCanceledException` is mandatory.
- **Gates that must stay green:** `NavigationContractTests.Console_DoesNotRegisterAnyDomainCommandManifest`; `ScaffoldContractTests.ProjectReferencesFollowAllowedDependencyDirection`. `git diff --stat src/Hexalith.Folders.Client/Generated/` empty. Optional safety gate: `tests/tools/run-safety-invariant-gates.ps1`. **Two unrelated pre-existing IntegrationTests/LoadTests `ScaffoldContractTests` reds are NOT 6.9 regressions** (see [[scaffold-contract-tests-baseline-reds]]); confirm by `git diff --stat -- '*.csproj' '*.slnx'` being empty.

### Previous story intelligence (6.8 / 6.7 / 6.6 — apply these lessons)

- **File List fidelity is the recurring review finding** (6.6, 6.7, AND 6.8 all lost points for omitting modified test files — `FolderDetailPageTests.cs` was the 6.8 lapse, the same file you will modify again here). Record **every** created and modified file — source AND tests — and the **accurate** test count.
- **Freshness honesty** was a 6.7/6.8 review fix: never fabricate `0001-01-01` observed-at or render "Current" for absent freshness — applies directly to the banner's "Last projection checkpoint".
- **Prefer the server value, don't re-derive:** pass `StateTransition.Disposition` through directly (6.8 carried this from 6.7's ding).
- **Transport-resilience pattern (6.7/6.8):** distinguish `HexalithFoldersApiException` (safe-denial panel) from `HttpRequestException`/`TaskCanceledException` (read-model-unavailable empty state) — this is what lets the backend-less E2E smoke pass.
- **NSubstitute null-filter assertion (6.8 follow-up):** use `Arg.Is<string>(f => f == null)` for the `filter` argument in `Received(...)` checks.
- **No scope creep:** 6.8 explicitly kept 6.9/6.10/6.11 out; do the same in reverse — implement only F-6, leave F-7 perceived-wait (6.10) and the formal WCAG audit (6.11) alone.
- **Reuse over reinvention:** the `OperationTimelineEntryView` assembler and the whole `OperationTimeline.razor` page are your near-exact template; the incident page is "the timeline, re-framed under a persistent degraded banner with a copy affordance, at the admin route." Diff against `OperationTimeline.razor` to keep the read/redaction/freshness logic identical.

### Git intelligence summary

Recent epic-6 commits (6.1→6.8) are strictly additive UI work on `src/Hexalith.Folders.UI/**` + `tests/Hexalith.Folders.UI.Tests/**` + `tests/Hexalith.Folders.UI.E2E.Tests/**`, plus the 6.5 wireflow doc. No commit in the range touched the generated client, `Directory.Packages.props`, or the OpenAPI spine — keep that streak. 6.8 (HEAD `90717e4`) added the `AuditTrail`/`OperationTimeline` pages + `OperationTimelineEntryView`, resolving the audit placeholder; the UI lane is at **422/422**. Story 6.9 follows the identical shape: new page + two small shared components + tests, add connected-evidence cross-links, zero backend/contract changes.

### Project structure notes

- **Alignment:** new page under `Components/Pages/` matching the as-built convention (every console page lives there); two new shared presentational components under `Components/` matching `SafeCopyId`/`RedactedField`. Consumes `IClient` directly (no facade/`IQueryService` exists in MVP — confirmed across 6.6/6.7/6.8).
- **Variance (document in Dev Agent Record):** the architecture's literal source tree (architecture.md L1183–1197) places the banner at `Layout/DegradedModeBanner.razor`, the page at `Pages/_Admin/IncidentStream.razor`, and `CorrelationCopyButton.razor` under `Components/`. The **as-built** convention is flatter — pages under `Components/Pages/`, shared components flat under `Components/`. Follow the as-built convention (file location is independent of the `@page "/_admin/incident-stream"` route). The cross-cutting-concern table (architecture.md L1373) itself lists `DegradedModeBanner` under `Components/`, consistent with the as-built choice.
- **Variance (scope):** F-6's projection-independent authoritative event-stream read is not backed by a shippable MVP endpoint — delivered as the operation-timeline-backed experience with the deeper independence marked reference-pending (see "Scope & the projection-independence variance").
- **Route choice:** `/_admin/incident-stream` with `?folder=` + `?cursor=` query params (the literal F-6 route preserved; folder supplied by query because the only data source is folder-scoped). The wireflow §1.2 explicitly leaves the concrete route to the owning story.

### References

- [Source: _bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md#Story 6.9] (L1423–1434) — story statement + AC; Epic 6 context L1305–1311; AR-UI-05 console-requirements summary L320.
- [Source: _bmad-output/initiative-folders/architecture-folders/architecture-folders.md] — **F-6 incident-mode last-resort read path** (L550, the three guardrails); F-1…F-7 frontend decisions (L543–551); console boundary concern #11 (L110); read-only/projection-only UI (L143–149, F-2 L546); operator-disposition labels F-4 (L548, C6 L184); redaction F-5 (L550, §3.6); perceived-wait F-7 is 6.10 (L551); source-tree intent (L1183–1197); cross-cutting-concern map #11 (L1373).
- [Source: docs/ux/ops-console-wireflows.md#§3.5 Incident-mode view] (L413–438) — purpose, the three F-6 guardrails, ASCII sketch, components (`DegradedModeBanner`/`IncidentStream`/`CorrelationCopyButton` planned), accessibility; §3.6 redaction-no-relaxation (L440–460); §1.2 route table (L121–131, "routes illustrative; owning story fixes concrete route"); §2 status taxonomy; §3.7 loading is 6.10; §3.8 empty (4 reasons); §3.9 safe error; §7 reference-pending markers (C2/C3/C4/C5).
- [Source: _bmad-output/initiative-folders/ux-design-specification/ux-design-specification.md] — UX-DR8 Diagnostic Timeline anatomy (L558–568); UX-DR14/DR22 distinct status states; UX-DR26 freshness honesty (L698); UX-DR21 safe denial; UX-DR4/DR6 scope-before-evidence; accessibility/keyboard (L702–787).
- [Source: _bmad-output/initiative-folders/tickets/epic-read-only-workspace-trust-console-and-audit-review/tickets/story-6-8-build-audit-and-operation-timeline-diagnostic-pages-plan.md] — **the near-exact template**: `OperationTimeline` page pattern, freshness-honesty discipline, redaction reuse, disposition-pass-through, transport-resilience, NSubstitute null-filter fix, File-List-fidelity lesson, **422/422** baseline. Also 6.6/6.7 placeholder-resolution + connected-evidence pattern.
- [Source: _bmad-output/initiative-folders/tickets/epic-read-only-workspace-trust-console-and-audit-review/tickets/story-6-1-audit-and-operation-timeline-query-endpoints-plan.md] — the implemented server contract for `ListOperationTimelineAsync` (the data source); confirms console rendering is assigned to Epic 6 UI stories.
- As-built code to mirror / reuse (read before coding):
  - `src/Hexalith.Folders.UI/Components/Pages/OperationTimeline.razor` (+ `.razor.cs`) — copy the read/branch/pagination/freshness/table logic.
  - `src/Hexalith.Folders.UI/Components/Models/OperationTimelineEntryView.cs` — the row assembler to reuse.
  - `src/Hexalith.Folders.UI/Components/SafeCopyId.razor` — the `CorrelationCopyButton` template (JS clipboard, no-mutation).
  - `src/Hexalith.Folders.UI/Components/{OperatorDispositionBadge,TechnicalStateMetadata,RedactedField,TenantScopeBanner,ConsoleEmptyState,ConsoleErrorPanel}.razor`; `Components/Icons/FoldersConsoleIcons.cs` (banner icon).
  - `src/Hexalith.Folders.UI/Components/Pages/FolderDetail.razor` (L45–49) — the cross-link insertion point.
- SDK (read-only reference, **do not edit**): `src/Hexalith.Folders.Client/Generated/HexalithFoldersClient.g.cs` — `IClient.ListOperationTimelineAsync` + `OperationTimelinePage`/`OperationTimelineEntry`/`DiagnosticStateTransition`/`PaginationMetadata`/`FreshnessMetadata`/`RedactableDiagnosticIdentifier`/`EffectivePermissions`(`FolderPermissionLevel.Administer`) and the `CanonicalErrorCategory`/`LifecycleState`/`OperatorDispositionLabel`/`ReadConsistencyClass` enums.
- Test infra: `tests/Hexalith.Folders.UI.Tests/{DiagnosticTestContext,ConsoleTestAssertions,NavigationContractTests,FolderDetailPageTests,OperationTimelinePageTests}.cs`; `tests/Hexalith.Folders.UI.E2E.Tests/{Routes/ConsoleRoutes.cs,Smoke/AuditRouteSmokeTests.cs}`. Safety fixtures: `tests/fixtures/{audit-leakage-corpus.json,safety-channel-inventory.json}`; gate `tests/tools/run-safety-invariant-gates.ps1`.
- [Source: _bmad-output/project-context.md] — repository-wide rules: metadata-only everywhere, tenant-scope authority is server-side (client values are comparison inputs), read-only console (no mutation/credential reveal/file browsing), central package management, root-level-only submodules, build via `Hexalith.Folders.slnx` with the Windows SDK.

## Dev Agent Record

### Agent Model Used

claude-opus-4-8 (1M context) — BMAD dev-story workflow

### Debug Log References

- Build/test executed with the Windows SDK (`/mnt/c/Program Files/dotnet/dotnet.exe`) per the repo `global.json` 10.0.300 pin (the WSL-native SDK fails the pin).
- One compile fix during development: `IncidentStream.razor.cs` initially missed `using Hexalith.Folders.UI.Components.Models;` (the namespace of `ConsoleErrorView`, alongside `OperationTimelineEntryView`). Added it; mirrors `OperationTimeline.razor.cs`'s using set.
- `dotnet test tests/Hexalith.Folders.UI.Tests` → **Passed: 455, Failed: 0** (baseline was 422 post-6.8; this story adds 33 tests — 32 from dev+QA, +1 from the senior-review fix). `NavigationContractTests.Console_DoesNotRegisterAnyDomainCommandManifest` is included and green.
- `dotnet build tests/Hexalith.Folders.UI.E2E.Tests` → **Build succeeded, 0 Warning(s), 0 Error(s)** (the Playwright smoke test compiles; it is not executed here as it needs a live Aspire host + browser).
- Forbidden-touch verification — all empty: `git diff --stat` of `src/Hexalith.Folders.Client/Generated/`, `src/Hexalith.Folders.Client/Compat/`, `Directory.Packages.props`, `*.csproj`, `*.slnx`, and `src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml`. No new `<PackageReference>`/`<ProjectReference>`.

### Completion Notes List

- **Scope variance (documented, honest, shippable):** F-6's deeper vision of a projection-INDEPENDENT authoritative event-stream read is **not shippable in this MVP** without touching the frozen OpenAPI spine / generated client (which expose no raw-event/incident endpoint) and would violate the UI's no-direct-EventStore boundary (F-2, concern #11). Delivered the F-6 **operator experience + the three guardrails** on top of the already-shipped folder-scoped `IClient.ListOperationTimelineAsync` (Story 6.1) — the explicit "metadata-only … for incident reconstruction" surface — treating each timeline entry as a raw incident event row (state transition = the raw technical event vocabulary). The deeper projection-independence is **reference-pending** (a release / Workstream-7 concern), exactly as the console treats other reference-pending markers. **No endpoint, SDK method, generated client, package, or OpenAPI content was added or changed.**
- **File-structure variance (documented):** the architecture's literal source tree places the banner at `Layout/DegradedModeBanner.razor` and the page at `Pages/_Admin/IncidentStream.razor`. Followed the flatter **as-built** convention used by 6.6/6.7/6.8 — page under `Components/Pages/`, shared components flat under `Components/` (matching `SafeCopyId`/`RedactedField`). File location is independent of the `@page "/_admin/incident-stream"` route. The architecture's own cross-cutting-concern table lists `DegradedModeBanner` under `Components/`, consistent with this choice.
- **Three F-6 guardrails delivered:** (1) `DegradedModeBanner` rendered **unconditionally** in every branch (folderless / loading / denied / unavailable / empty / authorized) with a freshness-honest "Last projection checkpoint" (absent → "unknown", never `0001-01-01`, never "Current"); (2) the Story 6.3 `OperatorDispositionBadge` rendered **beside** the raw `TechnicalStateMetadata` from→to, using the **server-computed** `StateTransition.Disposition` passed through verbatim (never re-derived from `ToState`); (3) `CorrelationCopyButton` — a read-only one-click copy of a metadata-only payload (`correlationId={…}; window={oldest..newest UTC}`), modelled on `SafeCopyId` so it never trips the mutation guard.
- **Redaction does NOT relax (§3.6 / F-5):** every row is assembled via the reused `OperationTimelineEntryView.Create(entry)` — the identical mapping the operation-timeline page uses — and rendered through the shared `RedactedField`/`SafeCopyId`. Tests assert a redacted workspace value never reaches the DOM and that Redacted ≠ Missing stay distinct.
- **Server-enforced ACL (safe denial, UX-DR21):** no client-side gate on a self-asserted claim; a `HexalithFoldersApiException` on the read renders `ConsoleErrorPanel` with the canonical category token only and suppresses the event table (banners + single `<h1>` still render). Transport failures (`HttpRequestException`/`TaskCanceledException`) degrade to the read-model-unavailable empty state — the pattern that lets the backend-less E2E smoke render root + banner + single `<h1>` without crashing.
- **Read-only / metadata-only:** `ShouldHaveNoMutationAffordances()` passes; `filter: null` on every read (C4); no filter control; cursor pagination is an `<a href>` preserving both `?folder=` and `?cursor=`; no command manifest registered (`NavigationContractTests` green). No `safety-channel-inventory.json` change (a pure read-render page over an existing DTO adds no new safety channel).
- **Connected evidence (UX-DR19):** `FolderDetail` now links to `/_admin/incident-stream?folder={FolderId}` (framed as the last-resort path); the incident page cross-links back to the folder's operation-timeline and audit-trail. (The optional `OperationTimeline`→incident link was deliberately left out to keep scope tight — AC #13's "and/or" is satisfied by the FolderDetail link, which is tested.)
- **Pre-existing baseline reds (NOT 6.9 regressions):** `ScaffoldContractTests` is `Failed: 2, Passed: 8` — both failures are `Hexalith.Folders.IntegrationTests` / `Hexalith.Folders.LoadTests` project-reference drift (see scaffold-contract-tests-baseline-reds). Neither failure involves `Hexalith.Folders.UI`, and this story touched **zero** `.csproj`/`.slnx` files, so they are the documented pre-existing baseline, not regressions introduced here. (Note: the story's Task-6 phrasing expected `ProjectReferencesFollowAllowedDependencyDirection` to be green; in fact that single test method is one of the two pre-existing reds because it scans IntegrationTests/LoadTests references — unchanged and unrelated to UI work.)
- **Test count:** UI lane **422 → 455** (+33): `IncidentStreamPageTests` (25), `DegradedModeBannerTests` (3), `CorrelationCopyButtonTests` (4), `FolderDetailPageTests` (+1). (Corrected during senior review — the earlier 446/+24 figure was stale: the QA gap-fill of Change Log v1.1 took the lane to 454, and the v1.2 review fix added one timestamp test → 455.)

### File List

**Source (new):**
- `src/Hexalith.Folders.UI/Components/DegradedModeBanner.razor`
- `src/Hexalith.Folders.UI/Components/CorrelationCopyButton.razor`
- `src/Hexalith.Folders.UI/Components/Pages/IncidentStream.razor`
- `src/Hexalith.Folders.UI/Components/Pages/IncidentStream.razor.cs`

**Source (modified):**
- `src/Hexalith.Folders.UI/Components/Pages/FolderDetail.razor` (added the connected-evidence incident-stream cross-link)

**Tests (new):**
- `tests/Hexalith.Folders.UI.Tests/IncidentStreamPageTests.cs`
- `tests/Hexalith.Folders.UI.Tests/DegradedModeBannerTests.cs`
- `tests/Hexalith.Folders.UI.Tests/CorrelationCopyButtonTests.cs`
- `tests/Hexalith.Folders.UI.E2E.Tests/Smoke/IncidentRouteSmokeTests.cs`

**Tests (modified):**
- `tests/Hexalith.Folders.UI.E2E.Tests/Routes/ConsoleRoutes.cs` (added the `IncidentStream(folderId)` route builder)
- `tests/Hexalith.Folders.UI.Tests/FolderDetailPageTests.cs` (added the FolderDetail → incident-stream cross-link test)

## Senior Developer Review (AI)

**Reviewer:** Jerome · **Date:** 2026-05-29 · **Outcome:** ✅ Approve (auto-fix applied) · **Story status → done**

Adversarial review (5 independent dimensions — AC validation, task audit, security/redaction, test quality, File-List fidelity — each finding adversarially verified before action). Ground truth re-established live with the Windows SDK: UI lane **455/455** green, E2E project **builds clean (0 warn/0 err)**, and the forbidden-touch surfaces (`src/Hexalith.Folders.Client/Generated/`, `Directory.Packages.props`, OpenAPI spine, all `*.csproj`/`*.slnx`) are **untouched** (`git diff --stat` empty). The implementation faithfully mirrors the `OperationTimeline` template; the three F-6 guardrails, redaction-no-relaxation, server-enforced safe denial, and read-only/metadata-only invariants all hold. **0 CRITICAL / 0 HIGH.**

Findings (all auto-fixed):

- **[MEDIUM][Test-quality]** AC#3 "full field set" test never asserted the evidence-timestamp cell, and the page lacked the template's `default → "unknown"` freshness-honesty timestamp test (the recurring 6.7/6.8 fix). → Added a positive timestamp assertion (+ a populated-id check) to `RendersIncidentStream_WithFullFieldSet…` and a dedicated `DefaultEvidenceTimestamp_RendersUnknown_NotFabricated` test. [`tests/Hexalith.Folders.UI.Tests/IncidentStreamPageTests.cs`]
- **[MEDIUM][Doc-fidelity]** Dev Agent Record test-count was stale/self-contradictory (Debug Log + Completion Notes said 446/+24 with a wrong per-file breakdown while Change Log v1.1 said 454). → Corrected the Debug Log (L196) and Completion Notes to the verified **455/+33** with an accurate breakdown. (This is the recurring 6.6/6.7/6.8 fidelity item.)
- **[LOW][Robustness]** `FolderDetail.razor:50` incident cross-link interpolated `FolderId` raw into the `?folder=` query value while the incident page's own `NextPageHref` escapes it. → Wrapped in `Uri.EscapeDataString(FolderId)` (no-op for normal ids, so the existing href test stays green; robust against reserved characters).

Refuted (not defects): disposition-beside-transition ordering (co-location in one cell is the contract; mirrors the accepted template test verbatim); `Unknown` disclosure distinctness (structurally unreachable — `FromAuditRedaction` only emits Redacted/Missing/Visible). The F-6 projection-independence variance and the flat `Components/` file layout are documented, justified variances, not defects. Scoped-out neighbours (F-7 perceived-wait → 6.10; formal WCAG/no-mutation audit → 6.11) correctly absent.

## Change Log

| Date       | Version | Description                                                                                          | Author |
| ---------- | ------- | ---------------------------------------------------------------------------------------------------- | ------ |
| 2026-05-29 | 1.0     | Implemented the F-6 incident-mode last-resort read path (Story 6.9): `DegradedModeBanner` + `CorrelationCopyButton` components, the `IncidentStream` page over the existing operation-timeline read, connected-evidence cross-links, and the full bUnit + E2E test set. UI lane 422 → 446 green; zero contract/package/generated-client/csproj/slnx changes. | Amelia (dev-story) |
| 2026-05-29 | 1.1     | QA `bmad-qa-generate-e2e-tests` gap-fill: a review against the 15 ACs + the 6.8 `OperationTimeline` template surfaced 8 coverage gaps, all auto-applied. `IncidentStreamPageTests.cs` +7 (loading/`aria-busy` AC#14, stale-freshness footer & present checkpoint AC#2, multi-row no-hiding AC#10, oldest..newest copy window AC#5, blank-workspace Missing≠Redacted AC#6, swallow-denial permissions path AC#7); `CorrelationCopyButtonTests.cs` +1 (payload copied via JS only, never in DOM — AC#5/#12). UI lane **446 → 454** green; zero source/contract/package/generated-client/csproj/slnx changes. Summary: `_bmad-output/initiative-folders/tickets/epic-read-only-workspace-trust-console-and-audit-review/tests/6-9-test-summary.md`. | QA (qa-generate-e2e-tests) |
| 2026-05-29 | 1.2     | Senior review (adversarial, auto-fix): 0 CRITICAL/0 HIGH. Fixed 2 MEDIUM + 1 LOW — (1) added an evidence-timestamp assertion to the full-field-set test + a new `DefaultEvidenceTimestamp_RendersUnknown_NotFabricated` test (AC#3 freshness honesty); (2) corrected the stale Dev Agent Record test count to the verified **455/+33** with an accurate per-file breakdown; (3) URL-escaped `FolderId` in the `FolderDetail` incident cross-link to match the page's own `NextPageHref`. UI lane **454 → 455** green; E2E builds clean; forbidden-touch surfaces untouched. Status → done. | Senior Review (AI) |
