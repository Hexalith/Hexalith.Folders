# Isolated v2 confidential refusal ordering

This addendum resolves the L3639 evaluation against Folders baseline
`7410bbc1f68ef13c7c5aa543de74e48d01efd2b5`. It does not activate or qualify v2
and does not amend the hash-bound K12 live receipt for the supported intake routes.

## What the rehearsal does today

The host authenticates the request before the opt-in v2 compatibility seam.
The seam resolves the operation and checks for authenticated tenant and
principal identity. Source inspection shows that it can buffer a known-length body before layered folder
authorization. For an unknown-length route-scoped body, buffering can instead
happen after the executor has recorded its authorization decision.

For archive and file add, change, and remove, the approval result at this
point is about folder/action ACLs, not eligibility for the confidential
surface. For an ACL-authorized non-UI caller, an unsupported request schema
version produces a v2 400 and records one ACL `allow` without reaching v1.
With a valid v2 envelope, one ACL `allow` has already been recorded when
the request reaches its historical v1 handler. There the UI-only guard refuses
it with HTTP 403 before body processing, upload, or command admission. The v2
seam normalizes that result to its own safe 404 `resource_unavailable`.
The original allow is not evidence that the mutation passed the audience gate.

The distinction matters because a caller barred from the confidential
surface can still receive input-dependent outcomes and trigger ACL work and
an allow audit. It is not evidence that the caller can persist data.

## Recommended placement if v2 exposure is reconsidered

For these four operation IDs only, check the existing authenticated UI surface
policy immediately after candidate route and authenticated identity resolution.
Run that check before buffering the body, looking up folder authority,
validating the mutation envelope, or writing an ACL allow. Refuse non-UI
callers with the existing v2 safe denial and record one metadata-only denial.
Keep the unauthenticated 401, the unknown-route handling, the historical
handler's guard, and all later checks for eligible UI callers. Do not derive the
audience from headers, the body, a trusted task, or an ACL grant.

This would deliberately give the same safe 404 to otherwise valid and invalid
non-UI requests. It would also replace the current ACL-allow observation with
a surface-denial observation and stop consulting the ACL for those requests.
That changes the opt-in rehearsal's input-error precedence and audit meaning.
It should be reviewed and verified as part of a separately authorized v2
requalification, with no change to the default V1Only mode.

Before any exposure decision, verify issuer-authenticated UI and non-UI
credentials and the real v2 bearer relay independently. Compare allowed UI
cases with unchanged task, lock, ACL, envelope and persistence behavior.
For non-UI cases, include valid, malformed and oversized requests, with and
without a known content length, and prove one non-disclosing denial with no
body read, ACL lookup, upload or command admission. Run the existing
supported v1/native controls separately. A local ordering test does not
qualify those deployment paths.

## Local evidence

`Pd10V2ConfidentialRefusalOrderingTests` composes the actual isolated seam
and historical HTTP handlers with synthetic authenticated non-UI identity,
seeded ACL authority, a recording audit sink and in-memory downstream
recorders. Each route is exercised with both a known-length body and a
non-seekable unknown-length body. Each case sends a supported and an
unsupported schema discriminator. No production issuer, Gateway, or state
store is involved.

The Release package-mode Server test-project build completed with zero
warnings or errors. Direct xUnit execution of the focused class passed all
eight cases with zero failures or skips.
