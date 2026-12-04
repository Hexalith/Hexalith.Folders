---
title: 'Honor the configured replacement provider port list'
type: 'bugfix'
created: '2026-12-04'
status: 'done'
route: 'oneshot'
review_loop_iteration: 0
context: []
baseline_commit: '7410bbc1f68ef13c7c5aa543de74e48d01efd2b5'
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

Complete deferred item L3674 by enforcing the documented replacement semantics of `Folders:Providers:Destination:AllowedPorts` in layered host configuration. The highest-priority source that sets the list owns the whole list. A shorter list must not retain permissions from a lower source or the optional 443 default. Leaving the setting absent must retain existing defaults, and a winning invalid/null/empty setting must fail closed with metadata-only diagnostics. Preserve the existing treatment of named children and private-destination settings. Prove effective permission as well as options binding in focused local fixtures.

</frozen-after-approval>

## Implementation Notes

The Release Core build and all 120 focused cases across egress registration, destination policy and collection compatibility passed. Three chained-configuration cases reproduced the defect before the fix. A winning list with hidden source provenance fails startup without disclosing its content, while a visible, higher-priority list can override an opaque lower layer.

## Review Triage Log

Medium, patched. Standard chained configuration roots now preserve each provider's precedence recursively. The new nested, outer-winner and winning-null cases exercise the formerly merged list.

Medium, patched. Section-only chains can hide a winning null or shorter list. Reject winning opaque lists and advise operators to supply the original provider or chain its full root.
