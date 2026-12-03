# Folders enrollment dependency review input

**Recommendation.** Keep the current McpCli pins until the producer candidate is
published. If its Contracts still require EventStore.Contracts 5.8.0, review the
EventStore cohort separately. The probe does not show that bumping the McpCli
decoration project version is necessary for restore or offline Catalog loading.
The published decoration dependency still needs AD-15 review. No dependency or
policy has been changed or approved.

## What the probes isolated

The inputs were the NuGet.org Folders Contracts and Aspire **2.5.0** packages
from Folders `20bb1e3b31283c36ab4f18c342075fec2df5b231`, McpCli
`6ba00dde1c3ab42d79708a49a2136d0a416866b6`, and its Builds
`46ccf74424acb17366f556aec3222ad2b6c8d99f`. Each probe used SDK 11.0.100 and
disposable source archives. The only fixture edits registered the exact
Folders packages as a marked tool Contracts reference and a test-only AppHost
reference, respectively. All restores used `--use-lock-file -warnaserror` and
NuGet.org. EventStore and decoration selections were MSBuild command-line
overrides, not repository edits.

| Fixture | Result | Exact change from the corresponding baseline |
| --- | --- | --- |
| Tool with Contracts 2.5.0, current pins | Exit 1, NU1109 | No restored tool graph. |
| Tool with Contracts 2.5.0 and decoration configuration 5.0.3 only | Exit 1, NU1109 | Decoration configuration does not resolve the EventStore downgrade. |
| Tool with Contracts 2.5.0 and only EventStore 5.8.0 | Restore, Release build and offline Catalog pass | 46 → 47 packages. The only new ID is Folders.Contracts 2.5.0. EventStore.Client and EventStore.Contracts both go from 5.7.1 to 5.8.0. No removals. |
| Tool with Contracts 2.5.0 and both overrides | Restore, Release build and offline Catalog pass | Same package list as EventStore-only. Local Abstractions is a project node, not an installed decoration package. |
| AppHost with Aspire 2.5.0, current pins | Restore passes | 113 → 114 packages. Only Folders.Aspire 2.5.0 is added. No removals or version changes. Source-free launch still fails with CS1503. |
| AppHost with Aspire 2.5.0 and both overrides | Restore passes | In addition to Folders.Aspire, EventStore.Aspire, Client, Contracts and ServiceDefaults all move from 5.7.1 to 5.8.0. No removals. |

Both successful tool probes produced byte-identical offline Catalog JSON, SHA-256
`a8812f60e288e6cc3e6b9c420dc65e35dfbf04865eff162758521ec73bf27550`.
The 41 published Folders operations still include C01 and C10, so this is not
connected AD-23 or AD-21 acceptance. No AppHost was started in these probes.

The restores saved package locks, target graphs and logs in the local
`.artifacts/folders-enrollment-dependency-review` directory. Lock digests
identify the reviewed bytes.

| Lock file | SHA-256 |
| --- | --- |
| `tool-baseline.lock.json` | `a8814e01a24d5ab9c73ed83a8355a94403c98b39f0e46287047104e28deca2fc` |
| `tool-eventstore-only.lock.json` | `e81641a5f3ebd8f339ff075a1e77712ab92581bb8b831f241c3429abf36d354c` |
| `tool-aligned.lock.json` | `c0355a9ffc63e138642517d8b55f75ea877f1e767876bc27654aace2faafa48d` |
| `apphost-baseline.lock.json` | `6b1155e1e5977c6828dc636f728738fe86f1fcd6d1cd55b81fc16a30e3c0a0e3` |
| `apphost-current-pins.lock.json` | `f59f3eacb24c6f2623b76fe24bc9b31f76e5d76b8e0422828029fc423a03bcf6` |
| `apphost-aligned.lock.json` | `5b4734942586aa6dcf9873d0b0a55ee815f3cf3fa4d1560cb0a732d12a99f45b` |

## Decision for the McpCli dependency owner

- Retry the final producer artifacts with current pins before deciding on an
  update. If NU1109 persists, review the exact EventStore cohort and tool
  closure, the final test helper and its closure, and the published
  McpCli.Abstractions requirement independently. A local Abstractions project
  satisfying offline metadata loading does not approve the published
  Folders dependency on Abstractions 5.0.3 against the policy's 3.0.0.
  [McpCli dependency policy](https://github.com/Hexalith/Hexalith.McpCli/blob/6ba00dde1c3ab42d79708a49a2136d0a416866b6/tools/dependency-policy.json)
- A global EventStore property change also changes the AppHost restore. Review
  it with the native runtime manifest and the explicit runtime and evidence
  pins, which currently name 5.7.1. A successful package restore does not update
  them. Keep Folders.Aspire out of production dependencies.
  [Native runtime manifest](https://github.com/Hexalith/Hexalith.McpCli/blob/6ba00dde1c3ab42d79708a49a2136d0a416866b6/tools/live-topology/native-runtime-current.json),
  [AppHost](https://github.com/Hexalith/Hexalith.McpCli/blob/6ba00dde1c3ab42d79708a49a2136d0a416866b6/tests/Hexalith.McpCli.AppHost/Program.cs)

Do not treat this compatibility study as selection of Folders 2.5.0 or
authorization to change a pin, publish, enroll, or retire either legacy head.
