# Hexalith.Folders

Hexalith Folder Management

## Setup

For local development with the declared source dependencies available, restore and build Debug from
this repository root. Pass the source-mode properties and the EventStore version from the checked-out
Builds catalog so FrontComposer and Tenants use the same source assembly identity.

```text
dotnet restore Hexalith.Folders.slnx -p:Configuration=Debug -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=5.7.0
dotnet build Hexalith.Folders.slnx -c Debug --no-restore -m:1 -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=5.7.0
```

The qualified individual Server test-project build uses the same supported inputs:

```text
dotnet build tests/Hexalith.Folders.Server.Tests/Hexalith.Folders.Server.Tests.csproj -c Debug -m:1 -p:UseHexalithProjectReferences=true -p:UseNuGetDeps=false -p:HexalithEventStoreVersion=5.7.0
```

Plain Debug without these global properties can mix source dependencies with sibling package defaults,
causing CS1704/MSB3243 for Commons.UniqueIds. Do not substitute a no-project-rebuild fallback or a fabricated
source-mapping marker. CI and Release continue to use their centrally selected package dependencies.

Automatic submodule checkout skips the seven cyclic source roots through their
`update = none` settings. The four acyclic roots (AI.Tools, Builds, Commons and
PolymorphicSerializations) remain available to default package-mode setup and
dependency updaters.

Existing `submodule.<name>.update` settings in local `.git/config` take precedence
over `.gitmodules` during initialization, so an older clone may retain its
checkout strategy. The command-line `--checkout` overrides either setting.
Repeat the canonical command below after parent gitlinks change to check out the
newly recorded commits; plain updates continue to skip roots configured as `none`.
Listing every root explicitly also avoids selection through `submodule.active`.

For full source setup, explicitly override that default with `--checkout` and
initialize only repository-declared submodules under `references/`:

Do not initialize nested submodules by default.

```text
git submodule update --init --checkout references/Hexalith.AI.Tools references/Hexalith.Builds references/Hexalith.CiCd references/Hexalith.Commons references/Hexalith.EventStore references/Hexalith.FrontComposer references/Hexalith.McpCli references/Hexalith.Memories references/Hexalith.Platform references/Hexalith.Parties references/Hexalith.PolymorphicSerializations references/Hexalith.Projects references/Hexalith.Tenants
```

Do not use:

```text
git submodule update --init --recursive
```

Nested submodules must only be initialized when a user explicitly requests nested submodule work.

Recursive initialization can pull nested dependencies unexpectedly, so default setup is intentionally limited to the `references/` submodule inventory.

GitHub repository and branch requests made through Octokit have a 30-second deadline per request. Set
`Folders__Providers__GitHub__RequestTimeout` to a TimeSpan between `00:00:01` and `00:02:00` to override it.

## Legacy compatibility surfaces

These are versioned compatibility binaries. They are not retired and stay outside every Hexalith.Platform composition.

- `Hexalith.Folders.Cli` (.NET tool `folders`): removal gate "Folders inventory gates" ([technical-tools inventory 1.0.4](https://github.com/Hexalith/Hexalith.McpCli/blob/main/_bmad-output/implementation-artifacts/technical-tools-migration-inventory-v1.0.4.md) PS10; [Folders inventory 1.1.0](https://github.com/Hexalith/Hexalith.McpCli/blob/main/_bmad-output/implementation-artifacts/folders-migration-inventory-v1.1.0.md)). Technical inventory SHA-256: `94985d72232864ab8f40ba212cd0fc73dbd0c5497856073cfd19c2972b89e8b8`. Folders inventory SHA-256: `54a6f61d4f0d83876d8113c7c9d8775dc73190ecdbd8a3beb34cda10946d6407`.
- `Hexalith.Folders.Mcp` (stdio MCP server): removal gate "Folders inventory gates" ([technical-tools inventory 1.0.4](https://github.com/Hexalith/Hexalith.McpCli/blob/main/_bmad-output/implementation-artifacts/technical-tools-migration-inventory-v1.0.4.md) PS11; [Folders inventory 1.1.0](https://github.com/Hexalith/Hexalith.McpCli/blob/main/_bmad-output/implementation-artifacts/folders-migration-inventory-v1.1.0.md)). Technical inventory SHA-256: `94985d72232864ab8f40ba212cd0fc73dbd0c5497856073cfd19c2972b89e8b8`. Folders inventory SHA-256: `54a6f61d4f0d83876d8113c7c9d8775dc73190ecdbd8a3beb34cda10946d6407`.

## Shared McpCli access (reconciliation candidate)

C13 remains the adopted four-surface accounting denominator, not evidence that every operation is public-agent eligible. The separate owner-approved K12 successor must resolve restricted and mixed operation classifications and C13 cells before any enrollment or retirement claim; existing 1.1.0 approval does not waive it. Current shipped McpCli has no Folders enrollment. Legacy adapters below remain retained compatibility; no resource/stream fallback is admitted.

For the verified 2.0.1 examples, install `dotnet tool install --global Hexalith.McpCli --version 2.0.1`.
Run `hexalith modules`, `hexalith operations tenants` or
`hexalith operations parties`, and `hexalith describe tenants.list-tenants`
for offline discovery of the installed cohort. Start the MCP server with
`hexalith mcp --transport stdio`; it offers five generic tools, never a tool or
CLI subcommand per operation. Configure a McpCli profile with the documented
`hexalith config --help` flow before authorized `query` or `send` submission.
Do not copy the Admin `profiles.json`. Offline Catalog discovery proves neither
Gateway authorization, live availability nor retirement. A missing operation
fails safely; confidential human actions hand off to the owning UI, never to
an alternative module endpoint. No Gateway call is needed for this setup check.

