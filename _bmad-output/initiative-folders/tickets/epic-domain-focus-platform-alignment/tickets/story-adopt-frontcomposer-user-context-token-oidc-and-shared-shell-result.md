---
title: "Adopt FrontComposer user-context, token, OIDC, and shared-shell helpers"
ticket: 11
status: done
baseline_revision: "3296e1c7"
review: medium
---

# Story 11.11 — Adopt FrontComposer user-context, token, OIDC, and shared-shell helpers

## Scope & Authorization

- **Decision (2026-12-26, `e37b4a8a`):** Jerome authorized scoped execution for Story `11.11` after Stories `13.2`/`13.6` review closure and Story `11.16`, strictly targeting live `Hexalith.FrontComposer.* 6.6.1` runtime seams and leaving absent `HermeticTestAuthenticationHandler` (open upstream `Hexalith.FrontComposer#60`) as a documented Development/Test-only seam.
- **Boundary preserved:** Fluent tables, controls, icons, loading, and layout primitives below `FrontComposerShell` remain owned by Story `11.19` and stay untouched; console remains strictly read-only.

## Requirement evidence

The [batch verification table](../epic-domain-focus-platform-alignment-result.md#verification--ac-proof) records shared checks against the [epic requirements](../epic-domain-focus-platform-alignment.md#requirements).

- **R1** — The Release build and dependency checks identify the pinned FrontComposer helpers. UI tests exercise session-bound token relay without exposing credentials.
- **R2, R3, R4 and R5** — The console consumes the existing versioned client. The [behavioral gates](story-replace-brittle-governance-and-ci-pins-with-behavioral-gates-result.md#requirement-evidence) own the batch's contract and cross-surface checks. This UI change adds no operation or contract version.
- **R6, R7 and R8** — Claim conflict, HTTPS, revocation and readiness tests cover the identity boundary. Browser, accessibility and safety checks cover the read-only console. These results do not certify live Keycloak enrollment, release scans or provider credentials.

## Closure verification, 2026-12-27

On `2c331c6f` the local Release package build passed. All 639 UI tests passed, including identity, token relay, readiness and read-only coverage. The complete Chromium suite passed 68 cases and the accessibility gate rechecked all 23 cases (8 axe, 8 keyboard and 7 zoom) without skips. The safety checks and initiative trace passed. Live Aspire/Keycloak sign-in and the full Debug source build remain unverified. This closure covers the authorized FrontComposer adoption only.

## Implemented Changes

1. **Replaced local user-context and interactive circuit identity helpers with `FrontComposer 6.6.1`:**
   - Deleted `src/Hexalith.Folders.UI/Services/FoldersUserContextAccessor.cs` → adopted `ServerCircuitUserContextAccessor` configured with `TenantClaimTypes = ["eventstore:tenant", "tenant_id"]` and `UserClaimTypes = [ClaimTypes.NameIdentifier, "sub"]` across OIDC, Development-without-Authority, and `HermeticTest` modes.
   - Deleted `src/Hexalith.Folders.UI/Infrastructure/BackendCircuitIdentity.cs` → adopted `FrontComposerCircuitServicesHandler` + `CircuitServicesAccessor`.
2. **Adopted FrontComposer server security, server authentication state, token relay, and auth endpoints (`src/Hexalith.Folders.UI/CompositionRoot.cs`):**
   - Registered `services.TryAddSingleton(environment)` ahead of eager validation so standalone DI tests resolve `IHostEnvironment`.
   - Adopted `AddHexalithFrontComposerServerSecurity` on the OIDC path configuring `OpenIdConnect.*` directly (without `UseKeycloak(...)`, preserving Folders UI's public no-`ClientSecret` client), with `SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme`, `ResponseType = "code"`, `SaveTokens = true`, `PostConfigure<CookieAuthenticationOptions>` preserving `401` on `/ready` cookie challenges, and `PostConfigure<OpenIdConnectOptions>` preserving explicit `FoldersAuthenticationOptions.RequireHttpsMetadata` and `GetClaimsFromUserInfoEndpoint = true`.
   - Kept fail-closed boot guards: missing `Authority` outside Development rejected; non-HTTPS `Authority` outside Development rejected (matching `FrontComposer 6.6.1`); `RequireHttpsMetadata = false` outside Development/Test rejected; Development-without-Authority and `HermeticTest` register `AddHexalithFrontComposerServerAuthenticationState()`, `AddHexalithFrontComposerTokenRelay()`, `FrontComposerAccessTokenProvider`, claim aliases, and `ServerCircuitUserContextAccessor`.
   - Extracted `src/Hexalith.Folders.UI/Infrastructure/HermeticTestAuthenticationHandler.cs` as a documented Development/Test-only seam (`Hexalith.FrontComposer#60`).
   - Mapped `MapHexalithFrontComposerAuthenticationEndpoints()` in OIDC mode with `AllowAnonymousAttribute` scoped strictly to `/authentication/challenge` while `/authentication/sign-out` stays authenticated and revokes `FrontComposerUserTokenStore` sessions.
   - Preserved `<FrontComposerShell>` layout in `MainLayout.razor`, disclosure leak guard in `Routes.razor`, `DefaultPolicy`/`FallbackPolicy`, `UseBearerTransportGuard()` ordering, `Microsoft.AspNetCore` Warning log filter, `/alive` + `/ready` max-8 cap, `ServerReadinessCheck` client hardening, zero resilience handlers on `IClient`, and read-only console boundary.
3. **3-Stage Outbound Bearer Pipeline & Session-Aware Readiness:**
   - Outer `src/Hexalith.Folders.UI/Infrastructure/BearerTokenDelegatingHandler.cs`: validates `BearerTransportPolicy.Validate(request.RequestUri)` first, then enforces interactive-circuit per-user `PartitionedRateLimiter<HttpContext>` via `CircuitServicesAccessor` (honoring lease `Retry-After`).
   - Middle `.AddFrontComposerGatewayAuthorization()` (`FrontComposerGatewayAuthorizationHandler`): relays session-bound bearer tokens from `FrontComposerUserTokenStore`.
   - Inner `src/Hexalith.Folders.UI/Infrastructure/HttpContextAccessTokenFallbackHandler.cs`: non-circuit fallback to `HttpContext.AuthenticateAsync()` `access_token` (with `expires_at` expiry check) only when `Authorization` is null, `CircuitServicesAccessor.Services` is null, and no `FrontComposerTokenSession.ClaimType` claim exists (preventing cookie-token resurrection after session revocation/expiry).
   - `src/Hexalith.Folders.UI/Infrastructure/ServerReadinessCheck.cs`: validates `FrontComposerTokenSession` principals exclusively via `FrontComposerAccessTokenProvider` (fail-closed on revocation/expiry), falling back to non-session `HttpContext.AuthenticateAsync()` `access_token` otherwise.
4. **Tests & PD10 Lockstep:**
   - Expanded `tests/Hexalith.Folders.UI.Tests/{UserContextAccessorRegistrationTests,UiSecurityHardeningTests,UiReadinessTests,AppHostBootSmokeTests}.cs` with behavioral tests including end-to-end `OpenIdConnectOptions.Events.OnTicketReceived` with AppHost Keycloak's `"eventstore:tenant"` + `"sub"` claims, conflicting/multi-valued tenant fail-closed checks, and `Test` environment `http://` vs `https://` OIDC authority boot checks.
   - Updated `scripts/pd10-v2-story-owned-paths.txt` (removed `FoldersUserContextAccessor.cs`, added `HermeticTestAuthenticationHandler.cs` and `HttpContextAccessTokenFallbackHandler.cs`) and regenerated `_bmad-output/implementation-artifacts/evidence/story-12-2-v2-source-requalification-pending-2026-11-12.yaml`.

## Verification & AC Proof

| Requirement / Criterion | Command / Check | Result |
|---|---|---|
| Release full-solution build (`-warnaserror`) | `dotnet build Hexalith.Folders.CI.slnx --configuration Release -p:UseNuGetDeps=true --no-restore -warnaserror -m:4` | PASS (`0 warnings, 0 errors`) |
| UI unit, auth, token relay, readiness, shell, & read-only suites | `dotnet tests/Hexalith.Folders.UI.Tests/bin/Release/net11.0/Hexalith.Folders.UI.Tests.dll -noLogo -noColor` | PASS (`626/626`, `0` failed, `0` skipped) |
| Full unfiltered browser UI E2E lane | `pwsh -NoProfile -File tests/tools/run-e2e-ci-gates.ps1 -SkipRestoreBuild -SkipBrowserInstall` | PASS (`68/68`, `0` failed, `0` skipped) |
| Full blocking WCAG 2.2 AA accessibility lane | `pwsh -NoProfile -File tests/tools/run-accessibility-ci-gates.ps1 -SkipRestoreBuild -SkipBrowserInstall` | PASS (`23/23`: `8 + 8 + 7`, `0` failed, `0` skipped) |
| Safety-invariant gate + live Release UI/Server/Workers/EventStore hosts & CLI/MCP stdio | `pwsh -NoProfile -File tests/tools/run-safety-invariant-gates.ps1 -SkipRestoreBuild` | PASS (`71/71` + 24 runtime classes + 4 loopback hosts + CLI/MCP) |
| PD10 manifest, observability & Contracts conformance | `dotnet tests/Hexalith.Folders.Contracts.Tests/bin/Release/net11.0/Hexalith.Folders.Contracts.Tests.dll -noLogo -noColor` | PASS (`749/749`, `0` failed, `0` skipped) |
| Scaffold & wireflow conformance | `dotnet tests/Hexalith.Folders.Testing.Tests/bin/Release/net11.0/Hexalith.Folders.Testing.Tests.dll -noLogo -noColor` | PASS (`202/202`, `0` failed, `0` skipped) |
| Formatting, analyzers & diff hygiene | `git diff --check`, `dotnet format whitespace`, `dotnet format analyzers` | PASS (`0` issues) |
| Live Aspire AppHost + Keycloak OIDC browser round-trip | Requires running external Aspire DCP/Keycloak realm | `NOT VERIFIED` (covered by real `OpenIdConnectOptions.Events.OnTicketReceived` + Kestrel integration tests with exact `hexalith-realm.json` `"eventstore:tenant"` claim shape) |
| Debug source-reference full build (`Hexalith.Folders.slnx -p:UseNuGetDeps=false`) | Blocked by pre-existing upstream EventStore/FrontComposer cohort mismatch (`deferred-work.md`) | `NOT VERIFIED` (verified `references/Hexalith.FrontComposer` `v6.6.1..HEAD` has zero diffs in C# auth/shell/options sources) |

## Review

- **Level:** `medium` (independent two-pass reviewer covering all 13 changed/added/deleted files, affected callers, E2E fixtures, and upstream `FrontComposer 6.6.1` C# source). `Checked:` list verified complete.
- **Confirmed findings fixed (2/2) with red→green behavioral proof and fresh full re-verification:**
  - `F1` (High): Added `EventStoreTenantClaimType = "eventstore:tenant"` alongside `TenantClaimType = "tenant_id"` in `CompositionRoot.ConfigureClaimAliases` so real AppHost Keycloak sign-ins (`hexalith-realm.json`) capture `FrontComposerTokenSession` in `OnTicketReceived`, relay bearers through `FrontComposerGatewayAuthorizationHandler`, pass `/ready`, and resolve `ServerCircuitUserContextAccessor` (while still failing closed on conflicting or multi-valued tenant claims).
  - `F2` (Medium): Enforced `https://` OIDC `Authority` whenever `!environment.IsDevelopment()` to match `FrontComposerAuthenticationOptionsValidator` (`HFC2011`), keeping `RequireHttpsMetadata` relaxed only in `Development`/`Test`, with explicit `Test` environment `http://` vs `https://` unit coverage.
