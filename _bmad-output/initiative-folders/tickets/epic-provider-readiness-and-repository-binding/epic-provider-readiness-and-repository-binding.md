---
type: "epic"
title: "Provider Readiness and Repository Binding"
parent: "initiative-folders"
covers: ["R4", "R7", "R15", "R16", "R17", "R18", "R19", "R20", "R21", "R22", "R23", "R57"]
sources: ["_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md"]
after: []
status: "in-progress"
risk: "medium"
---

# Provider Readiness and Repository Binding

## Description

Tenant administrators can configure Git providers and repository policy; authorized actors can create or bind repositories; operators can validate readiness without gaining mutation authority or exposing secrets.\n\n**FRs:** FR4, FR7, FR15–FR23, FR57

## Outcome

Tenant administrators can configure Git providers and repository policy; authorized actors can create or bind repositories; operators can validate readiness without gaining mutation authority or exposing secrets.\n\n**FRs:** FR4, FR7, FR15–FR23, FR57

## Requirements

- R1 (parent R4, FR4): Tenant administrators own tenant-level Folders configuration for provider bindings, credential references, repository naming/default-ref and capability policy, folder ACLs, and archive decisions; tenant-scoped operators may validate but may not modify it.
- R2 (parent R7, FR7): Platform engineers and tenant administrators can inspect whether a tenant is ready to run repository-backed workspace tasks.
- R3 (parent R15, FR15): Tenant administrators can configure supported Git provider bindings, credential references, repository naming/default-ref policy, and required capability policy; platform engineers can validate the resulting readiness.
- R4 (parent R16, FR16): Authorized actors can validate provider readiness before repository-backed folder creation or binding.
- R5 (parent R17, FR17): The system can report provider readiness diagnostics with safe reason, retryability, remediation category, provider reference, and correlation ID; every readiness failure maps to one FR44 category, and readiness never reports ready while any required capability is unsupported or unknown.
- R6 (parent R18, FR18): Authorized actors can create a repository-backed folder when readiness checks pass and receive its canonical provider/repository binding plus inspectable folder/workspace state; failed readiness or authorization creates no repository or binding side effect and returns the canonical safe result.
- R7 (parent R19, FR19): Authorized actors can bind a pre-created provider repository when readiness, repository access, duplicate/alias detection, and branch/ref policy pass; unsupported eligibility is rejected without revealing unauthorized repository existence.
- R8 (parent R20, FR20): Authorized tenant administrators can define or select the branch/ref policy used by repository-backed folder tasks; an accepted policy becomes part of readiness, binding, and the canonical serializing target, while invalid or unauthorized changes are rejected without changing the active binding.
- R9 (parent R21, FR21): The system can expose provider, credential-reference, repository-binding, branch/ref, and capability metadata without exposing secrets; redaction tests with sentinel secrets prove that no credential value, token, or unauthorized repository identity appears in any binding, readiness, or diagnostic response.
- R10 (parent R22, FR22): The system can expose GitHub and Forgejo capability differences required to complete the canonical lifecycle; readiness and provider-support responses enumerate the C13-declared capability set per provider as supported, unsupported, or unknown, and a client never has to infer a difference from a failed operation.
- R11 (parent R23, FR23): Platform engineers can inspect provider product, instance identity, observed version/API profile, accepted credential profile, and supported/unsupported/unknown capability status for the canonical lifecycle; unknown or incompatible evidence cannot report ready.
- R12 (parent R57, FR57): Platform engineers can inspect provider support evidence for GitHub and Forgejo where it affects operational readiness.

## Constraints

- Preserve the initiative constraints, existing scope classifications, and per-story prerequisites. The current PRD and architecture remain the product and technical authorities.

## Done when

- Provider readiness, binding policy, immutable identities, and safe failure behavior are demonstrated for supported providers.
- Each existing acceptance criterion has the evidence its story and governing gates require.

## References

- parent — `_bmad-output/initiative-folders/initiative-folders.md`, Requirements
- canonical story definitions — `_bmad-output/initiative-folders/archive-v6/planning-artifacts/epics.md`, Epic 3
- execution authority — `_bmad-output/planning-artifacts/planning-story-manifest.yaml`
