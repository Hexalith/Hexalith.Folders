---
title: 'Evaluate Forgejo host HTTP client options (L3696)'
type: 'chore'
created: '2026-12-04'
status: 'done'
route: 'oneshot'
review_loop_iteration: 0
context: []
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

Use the registered Forgejo client and local TLS tests to evaluate a later, explicitly registered host HTTP options post-configurer. Verify whether the host can change the client timeout independently of the pinned transport and adapter-owned request defaults. Document the trust boundary and preserve runtime behavior if the transport and request controls still hold.

</frozen-after-approval>

## Implementation Notes

- Later named post-configuration can set the HTTP timeout from trusted host composition. The adapter still owns the transport and request defaults. Keep the existing runtime behavior and document the distinction in the provider runbook.
- The Debug/source Core build passed without warnings or errors and all 56 provider-egress tests passed.

## Review Triage Log

- Verified the changed timeout on the exact client used by the adapter, not only a separately created raw client.
- Added a prohibited-destination control that uses the same host override and verifies there is no connection or origin request.
