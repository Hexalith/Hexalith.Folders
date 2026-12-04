---
title: '13.1 — Close the seven provider egress follow-up findings'
type: 'bugfix'
created: '2026-12-04'
status: 'done'
route: 'oneshot'
review_loop_iteration: 0
context: ['{project-root}/_bmad-output/implementation-artifacts/spec-13-1-provider-egress-review-corrections.md']
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

Close the seven accepted provider egress review findings already tracked for Story 13.1. Preserve distinct Forgejo receive-pack outcomes before dispatch, reject malformed destination settings with metadata-only startup errors, and dispose or clear all preconfigured Forgejo handlers, actions, and request headers. Cover these changes and the existing creation and binding admission guards, failure mapping, and caller cancellation during DNS failure with local regression tests. Refresh only the pending conformance receipt and leave historical contracts, later review chunks, and deployed qualification untouched.

</frozen-after-approval>

## Implementation Notes

- Provider settings reject direct scalar sections and null approval lists with the existing metadata-only error. The highest-priority configuration source determines whether the approval list is a direct value or an indexed list. An empty list clears inherited approvals, and a higher-priority indexed list can override an empty default. Configuration providers that flatten `[]` and `""` to the same value treat both as no approvals.
- Forgejo disposes prepopulated handlers, clears handler builder actions and default request headers, and applies its own bearer token and product header. Receive-pack checks caller cancellation and deadlines before a fallback rejection and retains explicit stale/refusal or earlier recorded outcomes without dispatch.
- Regression controls cover valid bound approval settings, invalid options and unknown-key redaction, pre-access destination denial for create and bind, and cancellation during a DNS failure with no append.
- The pre-edit local Aspire AppHost started. Inspection found the Security resource unhealthy and Folders resources waiting. The exact AppHost was stopped successfully before the build. This was not deployed qualification.
- Final Debug source-mode checks passed with the checkout's EventStore `5.8.0`. Core passed 3,206 tests, including the 322 focused provider and ACL cases. Two explicit Core tests were not run. The final Server build passed all 39 focused readiness endpoint and registration cases. OpenAPI, runtime response catalog, parity oracle, and the refreshed pending conformance receipt reproduced byte-for-byte.
- The pre-final Server build also passed its full default suite (1,936 tests, 11 explicit tests not run). The final Server evidence is the focused run above, not a second run of the full suite.
- All 720 Contracts tests passed. Builds completed without warnings or errors. `git diff --check` passed.

## Review Triage Log

| Finding | Verdict and disposition |
| --- | --- |
| Explicit null `Destination` | Low, rejected. The JSON configuration provider represents an empty object and null alike. Both retain the default HTTPS policy with no private approvals when there are no child keys. This patch rejects actual scalar values and distinguishes a null approval-list node. |
| Layered empty list or stale indexed values | Medium, private-list patch and port-list defer. The effective private list now honors an explicit empty higher-priority value, rejects a higher-priority null even over indexed defaults, and permits a higher-priority nonempty list over `[]`. General replacement rules for indexed port overrides predate this change. |
| Named object keys bind as array entries | Low, deferred. Default configuration binding accepts nonnumeric keys in collections. The behavior predates this change and does not bypass validation of the bound port or exact private approval. |
| A later options post-configurer can set client properties | Low, deferred. The trust boundary for explicitly registered `IPostConfigureOptions<HttpClientFactoryOptions>` remains unchanged. Forgejo still replaces the transport and clears all adapter request defaults before credentials are attached. |
| Unapproved and expired receive-pack loses typed deadline | Medium, patched. The fallback runs the native execution-state check and the combined condition has a deterministic test. |
| Valid nonempty settings only tested by mutating options | Low, patched. The startup control now binds a complete approval through configuration over an empty default and checks the resulting options. |
