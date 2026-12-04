# DW-317 EventStore handoff

Status: prepared for EventStore review. No upstream change, dependency update, or transport acceptance is implied.

## Request

Can EventStore carry a small, allowlisted domain rejection outcome from a verified domain-service response to the authenticated submitting application? Folders needs to distinguish archive states that use the same event type. Folders would still own the confidential UI response mapping and authorization boundary. EventStore would own the carrier, trust rules, compatibility, and replay behavior.

## Loss at the current boundary

Folders revision `dc9e07160fdad27d8ff6f3319e7abcc8a5b82b3f` pins EventStore `591819cf312415f84c20e8bde169fffafb67054c`. Folders' `FolderDomainProcessor.CreateRejectionEvent` emits `FolderCommandRejected` with an exact `Code`. EventStore's `AggregateActor` carries the rejection type into `SubmitCommandHandler`, and `DomainCommandRejectedExceptionHandler` derives the HTTP problem from that type. Distinct outcomes therefore reach the submitting client as the same HTTP 422 `folder-command-rejected`. The `InProcessRejectionPropagatingGatewayClient` test double derives its classification directly from the `/process` payload and does not exercise this loss.

For example, `AlreadyArchived` is emitted when a freshly authorized caller attempts to archive an already archived folder with a new key. `PolicyEvidenceUnavailable` is emitted by the archive gate when policy evidence is unavailable. The latter is a dependency-outage fixture, not a claim that the default policy provider emits it under normal operation. Both are stored as the same rejection type and should be distinguishable to the authenticated Folders application without exposing the underlying event to its caller.

## Carrier requirements

- Carry only a bounded, registered outcome identifier from a verified domain-service response, plus only the trusted context necessary to establish the decision's scope. Folders does not need the event body, reason text, or any stream identifier in the public problem.
- Tie the result to the verified operation, tenant, target, and exact execution. Preserve that binding across terminal replay, recovery and restart. Request correlation, task ID, and a client echo are not proof of execution identity.
- Scope delivery to the intended authenticated submitting application. An end-user token forwarded by Folders is not by itself proof of the submitting application. Do not copy the richer classification to unrelated callers, generic agent discovery, logs, or diagnostics.
- Keep the existing generic gateway problem for consumers and rejections outside the negotiated capability. Never populate the carrier from request payload, headers or open extensions. Missing, invalid, ambiguous, or pre-feature persisted classifications must not produce an inferred result or force re-execution.

Folders has a bounded stream-read precedent in `WorkspaceContentRejectionReader`, but it is file-specific and correlation plus task ID does not bind an archive execution. Do not expand stream access or change persisted rejection event identities as a shortcut. An existing EventStore facility is suitable if it meets the same requirements.

## Re-entry evidence requested

1. Identify the supported contract and exact consumable EventStore revision or package, including which legacy behaviors are preserved.
2. Show distinct, registered outcomes with the same rejection event type surviving the real actor → command handler → Gateway HTTP → SDK path. Include same-key replay after recovery without rerunning the domain decision.
3. Show that missing, unregistered, or cross-scope values cannot be misclassified or disclosed. Prove a wrong transport identity and an older consumer still receive no additional outcome metadata.

Folders will then verify the approved UI-only matrix through the signed host, including unchanged authorization, replay, and v1 behavior. This handoff is not a request to enable v2, publish a Folders package, or enroll archive in CLI/MCP/McpCli.
