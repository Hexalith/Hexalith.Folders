# Post-run review hardening

The [frozen live Folders patch](folders.patch), [EventStore patch](eventstore.patch),
[binary hashes](apphost-build-hashes.txt), [live result](live-boundary-result.json)
and their [original digest manifest](candidate-patch-hashes.txt) identify the
already-executed deployment. Their bytes are unchanged. The live result applies
to the observed schema-v3 committed generation and the exact mapped Gateway
and Folders binaries. It establishes v1 and native REST intake on the isolated
issuer, not a default dev issuer, standalone legacy binary or live v2 deployment.

The [review delta](review-hardening.patch) applies **after** the frozen Folders
patch on `21381765ae29b0b9c0e5b9d4562d96f099f9e6df`.
It changes no product routing. It updates test fixtures, expands mixed and
duplicate-surface and change/remove denials, keeps the live test explicit in the
strict denominator, validates machine-readable qualification outputs, updates
the runbook, and regenerates the pending PD10 candidate manifest. It has
[its own digest](review-hardening.sha256). No new live run was performed with
this delta, including the additional structured-output checks.

The original replay scratch base predates independent shared-checkout fixture
edits, so review overlapping native and integration fixture changes before
applying it elsewhere. Nothing in either shared source checkout was modified.

- [Server surface tests](review-server-surface-tests.log), 27 passed including
  multipart denial, both ambiguous claim cases, and enabled v2 change/remove.
- [Native operation evidence tests](review-server-native-evidence-tests.log),
  49 passed.
- [Archive, Golden lifecycle, mixed-surface and content integration tests](review-integration-tests.log),
  164 passed.
- [Pending PD10 conformance tests](review-contracts-manifest-tests.log),
  21 passed.
- [Strict AppHost denominator check](review-runner-denominator.log) accepted
  precisely 17 non-run cases. The new live case remains explicit.
- [AppHost qualification output parser tests](review-apphost-evidence-tests.log),
  17 passed. This validates the review parser without launching the explicit
  live test.
