## Context

Grimoire is a local-only hobby application with no deployment footprint, hosted users, public traffic, or external compatibility population. Phoenix remains useful as executable reference code, but further investment in its runtime and Boruta identity implementation is frozen. The preserved PostgreSQL 16 database contains meaningful personal data and stable identifiers, so the rewrite may read it but this bootstrap must not become a second product writer.

Vue 3 won the completed React/Vue/Angular research and 3-0 subagent vote. The bootstrap began on .NET SDK 10.0.302; the 2026-11-13 toolchain amendment below moved the target to .NET 11. The local workstation has Node 24, pnpm 10, Docker Compose, and PostgreSQL 16 tooling available. This child therefore replaces the waived throwaway frontend spike with the first production-shaped target code.

## Goals / Non-Goals

**Goals:**

- Produce a runnable .NET 11 and Vue 3 application, not another architecture-only artifact.
- Validate one browser-to-API-to-PostgreSQL catalog path against real Grimoire data.
- Establish simple feature boundaries that can grow into the replacement modular monolith.
- Prove clean target-database boot and a safe read-only catalog connection to the preserved local database.
- Make the target fast to run, test, reset, inspect, and change locally.
- Establish generated browser contracts, useful health signals, and a release-shaped same-origin image.

**Non-Goals:**

- Proxying Phoenix routes, accepting Phoenix cookies or Boruta tokens, or preserving live sessions.
- Cutting over identity, public `/api/v1` ownership, catalog writes, jobs, or any other product feature.
- Translating Ecto migrations or Elixir modules one-for-one.
- Building deployment infrastructure, high availability, secret rotation systems, distributed telemetry, or production rollback machinery.
- Introducing MediatR, generic repositories, AutoMapper, microservices, a distributed bus, SSR, SignalR, or a separate production frontend server.
- Claiming catalog parity from the representative read path; the later catalog change owns full behavioral parity and routing.

## Decisions

### 1. Build the target directly; do not construct a Phoenix strangler layer

The target runs independently on local port `4100` during bootstrap. It connects directly to PostgreSQL and never routes through Phoenix. It does not copy, introspect, or translate Phoenix sessions, access tokens, authorization codes, clients, or cookies.

The representative browser route uses a development-only principal supplied by an explicit `Development` configuration switch. Startup fails if that switch is enabled outside the Development environment, and the generated OpenAPI document marks the boundary as bootstrap-only. Later identity work deletes the switch rather than making it more capable.

This intentionally trades temporary local reauthentication and two local URLs for much less coexistence code. A reverse proxy/BFF bridge was rejected because there is no hosted population whose sessions or uninterrupted traffic justify it.

### 2. Use one feature-first ASP.NET Core project, plus independently pure libraries only when earned

The initial layout is:

```text
global.json
.editorconfig
src/
  backend/
    Grimoire.slnx
    Directory.Build.props
    Directory.Packages.props
    Grimoire.Server/
      Features/Catalog/
      Infrastructure/Persistence/
      Infrastructure/Diagnostics/
  frontend/
    src/{api,app,features,shared}/
tests/
  Grimoire.Server.Tests/
  Grimoire.Server.IntegrationTests/
```

`Grimoire.Server` is the composition root and modular monolith. Each feature owns its endpoints, application logic, transport models, and persistence mapping. Cross-feature use goes through explicit public contracts; feature internals are namespace-restricted by architecture tests in `Grimoire.Server.Tests`. Infrastructure contains adapters, not product rules. A separate `Grimoire.GameRules` library will be introduced only when the rules-kernel change begins.

ASP.NET Core Minimal APIs, built-in dependency injection, options, validation primitives, Problem Details, OpenAPI, health checks, and `ILogger` are sufficient for the bootstrap. Explicit query services are preferred over MediatR and generic repositories. Central package management and a pinned .NET 11 SDK keep versions deliberate.

The SDK/test-runner pin and shared EditorConfig live at the repository root so
the same policy applies when the target solution is invoked from either the
repository root or `src/backend`. Backend package and build policy remain next
to the solution, and the root test projects import them explicitly.

A four-layer Clean Architecture solution and a project per feature were rejected as ceremony without an actual team or deployment boundary. A single unstructured web project was also rejected because it would make the later feature migration harder to police.

### 3. Keep the Vue stack small and make ownership of state explicit

The frontend uses Vue 3 single-file components, Composition API, Vite, strict TypeScript, Vue Router, TanStack Query, `openapi-typescript` plus `openapi-fetch`, Vitest, Testing Library, MSW, Playwright, and axe. App-owned CSS tokens establish the initial visual system; Tailwind, Pinia, form libraries, and headless component libraries are deferred until a migrated workflow demonstrates a need.

Router query parameters own shareable catalog search and page state. TanStack Query owns server state. Component-local refs own transient presentation state. The bootstrap introduces no general global store and stores no identity material in Web Storage.

The release build is served by ASP.NET Core. In development, Vite runs separately and proxies `/app-api/**` and `/health/**` to ASP.NET Core. API and health routes are mapped before the SPA fallback so direct refreshes and missing API routes behave correctly.

The larger dependency bundle proposed in the umbrella was rejected for this first slice because installing future abstractions before a feature needs them would make the spike validate tooling rather than the application.

### 4. Generate the browser contract from the running backend contract

ASP.NET Core emits an OpenAPI document for the target-owned endpoints. A deterministic build task writes the document, generates TypeScript schema types, and checks both artifacts for drift. Browser code calls a small app-owned adapter around `openapi-fetch`; components never import generated types directly outside the API boundary.

Bootstrap routes live under `/app-api/bootstrap/**`, keeping them distinct from the normative bearer-token `/api/v1` contract. The representative list endpoint accepts `q` and positive `page`, returns a small `data` plus `meta` response using stable catalog identifiers, and links to a small read-only detail endpoint. Both return RFC 9457 Problem Details with `503` when the required legacy catalog schema is absent, incompatible, or not ready. They are evidence for the stack, not public API ownership.

Handwritten browser DTOs and copying the full Phoenix OpenAPI document were rejected because either would create immediate drift or falsely claim public API parity.

### 5. Separate read-only legacy data from target-owned platform state

Two EF Core contexts make ownership executable:

- `LegacyCatalogDbContext` maps only the tables and columns needed by the representative catalog query. It uses its own legacy connection, no-tracking queries, overrides every save path to fail, and is configured with PostgreSQL's read-only transaction setting.
- `PlatformDbContext` uses the target-database connection and owns only the `grimoire_platform` schema, its migration-history table, and a small record of the last verified catalog-schema fingerprint. It never connects to or migrates the preserved database.

The checked-in fingerprint describes only the PostgreSQL tables, columns, types, nullability, keys, and indexes required from `catalog_imports`, `catalog_oracle_cards`, and `catalog_prints`. It does not couple the target to the Ecto migration ledger, unrelated tables, or raw dump text. Runtime canonicalizes the matching `pg_catalog` projection and compares its SHA-256 digest. Missing schema produces `absent`; a different required shape produces `incompatible`; neither condition mutates the legacy database. The explicit inspection command writes the matching digest only to the separate target platform database.

Catalog availability additionally requires the current normative readiness evidence: a completed `mtg`/`scryfall`/`default_cards` import with positive set coverage. The list query returns at most 20 concepts ordered by name and stable identifier and uses only bounded name/face-name matching plus the featured-print join. It deliberately does not reproduce fuzzy ranking, the complete filter model, or print-family grouping.

On a clean target database with no legacy connection, the one-shot migration role creates the platform schema and the application boots with catalog status `absent`; the UI explains that no catalog source is connected. With an explicit read-only preserved-database connection, a successful required-shape fingerprint and readiness check allow catalog results while platform metadata remains in the target database. This avoids translating Ecto DDL or coupling the target to historical migration bookkeeping merely to prove the stack. Each later feature expands the compatibility manifest only for the legacy objects it actually adopts.

The target migration role owns DDL in `grimoire_platform` on the target database. The legacy connection requests read-only transactions and the legacy context cannot save; product `INSERT`, `UPDATE`, `DELETE`, and DDL fail in integration tests. The target web connection receives only the target-platform DML it needs.

One DbContext over the entire legacy schema and a generated model for every table were rejected because they would make the target appear to own data it has not migrated. Replaying Phoenix migrations from the target image was rejected because it would keep Elixir in the replacement's clean-start path.

### 6. Use an explicit target Compose path and a release-shaped image

`compose.target.yml` defines `target-db`, a one-shot `target-migrate` role, and `target-web`. Its default named volume is separate from the preserved Phoenix volume, and the application is available at `http://localhost:4100`. An optional second connection string points only the legacy catalog context at the preserved database; target platform and migration connections continue to use `target-db`. Legacy inspection is never automatic.

The multi-stage target Dockerfile builds Vue, publishes ASP.NET Core, copies only published output, runs as a non-root user, and contains no SDK or Node runtime in the final stage. ASP.NET Core serves fingerprinted frontend assets with long-lived caching and the HTML shell without immutable caching.

The same image runs migration and web modes. The default clean path requires only Docker Compose. Native `dotnet` plus `pnpm` commands remain documented for the fastest inner loop.

Replacing the existing Phoenix Compose file was rejected because the target cannot yet replace the product. Adding Kubernetes, production overlays, or a registry workflow was rejected as outside the local-only scope.

### 7. Keep health and diagnostics useful but local-sized

`/health/live` reports only process liveness. `/health/ready` verifies target platform migrations and reports the legacy catalog state as `available`, `absent`, `incompatible`, or `not_ready`. `not_ready` means the required shape is compatible but the completed-import readiness evidence is missing. An absent or not-ready catalog does not prevent the clean target shell from becoming ready. The representative catalog endpoint remains unavailable until the state is `available`.

Console logs use structured JSON with UTC timestamps, event identifiers, trace identifiers, route, outcome, elapsed time, and catalog-schema state. Request bodies, connection strings, cookies, tokens, and catalog payloads are not logged. Development Problem Details include a trace identifier but no stack trace unless the normal developer exception page is explicitly enabled.

OpenTelemetry export and an operator dashboard were rejected for bootstrap. The trace context and structured fields leave a clean seam if a future hosted environment justifies them.

### 8. Validate the architecture with a compact, risk-based gate

The required automated gate covers:

- .NET format/build/unit tests and architecture-boundary tests;
- PostgreSQL integration tests for clean boot, matching legacy inspection, required-shape mismatch refusal, not-ready catalog state, stable identifiers, query cancellation, and enforced read-only behavior;
- frontend lint/typecheck/unit/component tests and generated-client drift;
- same-origin release-mode Playwright smoke tests at 390 px and 1440 px, direct refresh, keyboard navigation, visible focus, and zero serious or critical axe findings;
- target image build, non-root execution, liveness/readiness, and clean Compose boot;
- initial JavaScript at or below 250 KiB gzip and the lazy catalog route at or below 150 KiB gzip, excluding images.

The bootstrap does not require production Web Vitals sampling, long-running heap studies, multi-browser matrices, chaos testing, or hosted telemetry. Those were rejected because they are expensive proxies for risks this local-only slice does not yet have.

## Risks / Trade-offs

- **The development identity boundary could escape into a later release** → Refuse startup outside Development, label its OpenAPI operations, add an architecture test, and make its removal an identity-change entry condition.
- **A partial catalog mapping may hide legacy assumptions** → Treat it only as a probe, map explicit columns, record the fingerprint, and leave full parity to the catalog migration change.
- **A target query accidentally mutates the preserved database** → Use a separate legacy connection with read-only transactions, a no-save context, negative DML/DDL tests, and no platform migration or metadata writes on that connection.
- **A single server project could become tangled** → Enforce feature namespaces now and split a pure library only when dependency direction or independent testing warrants it.
- **A separate target Compose file temporarily duplicates local configuration** → Keep only three target roles and delete the Phoenix topology during retirement.
- **Clean boot without product tables may look incomplete** → Make catalog absence a first-class visible state and prove the shell, platform migration, health, and diagnostics independently.

## Migration Plan

1. Create the pinned .NET solution, Vue workspace, shared formatting, and architecture tests.
2. Implement health, Problem Details, JSON diagnostics, same-origin hosting, and the clean-database platform migration.
3. Capture the bounded required catalog shape and implement the read-only inspection command and query service.
4. Add the bootstrap catalog endpoint, generated client, and accessible responsive Vue route.
5. Add native and Compose workflows, the release image, CI gates, and concise current-state developer documentation.
6. Run the complete clean-database and preserved-database evidence matrix, then archive this change with normal spec sync.

The normal sync intentionally records the current bootstrap principal and catalog probe as temporary implemented capabilities. `establish-dotnet-identity` owns removal of the bootstrap principal and modifies `modern-dotnet-platform`; `migrate-catalog-read-api` owns removal of the bootstrap catalog endpoints/routes and modifies both `modern-dotnet-platform` and `vue-frontend-application`. Neither temporary seam may survive its named successor archive.

Rollback is local and simple: stop the target Compose project and revert its commits. The default target volume is disposable. The preserved database needs no rollback or cleanup because this child never writes its schema, rows, migration ledger, roles, or grants.

## Open Questions

None. Later changes decide target identity details, full catalog parity, product writes, job execution, and the final default local port when they own those boundaries.

## Toolchain Amendment (2026-11-13)

The Repository Owner moved the target from .NET 10 to the latest .NET release, .NET 11 (umbrella G12). The workstation's .NET 10.0.302 SDK was no longer installed, and the NuGet audit began failing restore because Testcontainers 4.13.0 resolved SSH.NET 2025.1.0 (GHSA-mggc-4xg6-vcxf and GHSA-q939-rpr3-3284, fixed in 2026.0.0).

- `global.json` pins SDK 11.0.100 with `latestPatch`; the shared build props target `net11.0`.
- ASP.NET Core test packages move to 11.x. Testcontainers moves to 4.16.0, which resolves SSH.NET 2026.0.0, rather than adding a direct transitive pin.
- EF Core, the `dotnet-ef` tool, and Npgsql stay on the supported 10.x line. The only Npgsql EF Core 11 build is a release candidate that requires an exact EF Core release candidate, and the stable 10.x provider caps EF Core below 11. Prerelease packages are not used in the persistence layer. Moving all three to 11.x is a separate bounded change, opened when Npgsql EF Core 11.0.0 is stable; it changes package and tool pins and the recorded 10.x exception text, not requirement text.
- .NET 11 is supported through 2028-11-14, the same date as .NET 10 LTS, so the amendment does not shorten the support window.
- New analyzer, code-style, or obsolescence findings from the newer SDK, language version (`LangVersion` `latestMajor`), or package upgrades are fixed in code, not suppressed.
- The local SDK is the Homebrew build of 11.0.100. When target CI lands (Task 5.5) it installs the SDK from `global.json` rather than a separately pinned version.

The amendment changes no behavior, contract, schema, or endpoint. Completed-task text and earlier review evidence that name .NET 10 remain accurate history.

## Plan Review Evidence

| Lane | Material feedback incorporated | Disposition |
| --- | --- | --- |
| .NET architecture | Use one server project and two test projects; keep feature code together; add detail proof; defer rules, identity, mediators, generic repositories, and production infrastructure. | Incorporated. `openapi-typescript`/`openapi-fetch` remains the browser generator because the Vue lane preferred its smaller schema-plus-adapter boundary over the alternative generated SDK. |
| Vue delivery | Remove umbrella bootstrap work for BFF cookies, antiforgery, Phoenix proxying, composed public OpenAPI, collection writes, decks, Web Vitals percentiles, and heap studies; retain direct refresh, generated contracts, responsive keyboard/axe proof, and simple bundle budgets. | Incorporated. Tailwind is deferred because the .NET/minimal-dependency lane and this child require only one app-owned shell; it can be proposed when a second migrated workflow needs a utility system. |
| PostgreSQL adoption | Initially recommended exact migration-ledger acceptance, a three-table fingerprint, readiness, database grants, and no full parity or dump/restore exercise. | Narrowed after exact review: the target validates only the required three-table shape, stores the result in its separate platform database, and keeps the preserved connection transaction-read-only. Historical Ecto ledger coupling and canonical metadata writes were removed as disproportionate to the probe. |
| Exact integrated OpenSpec review | Assign explicit removal owners for temporary bootstrap identity/catalog seams; separate the legacy read connection from the target-platform database; remove stale future-child names; specify the `/app-assets/` contract; align `AGENTS.md`; remove historical Ecto-ledger/advisory-lock coupling from the read probe; distinguish `not_ready` from schema incompatibility. | Incorporated. Exact rereview closed CLEAN with both active changes, all nine main specs, pinned governance, intended-diff, and whitespace validation passing. |
| Toolchain amendment plan review (2026-11-13) | Required a recorded plan review for the amendment, OpenSpec validation and governance in Task 3.8, and a decision-versus-acceptance split for umbrella G12; recommended pointing `AGENTS.md` at G12, giving the EF Core 11 follow-up a home, trigger, and exact Testcontainers version, and widening the analyzer-fallout wording to package upgrades. Confirmed the facts, the version-free requirement rename in the unarchived ADDED delta, and that remaining .NET 10 mentions are history. | Incorporated. Rereview closed CLEAN on 2026-11-13 with no material feedback. |

All three lanes agreed that the earlier production-style coexistence design was disproportionate for a local-only hobby rewrite. The modernization umbrella is revised with this child so it cannot reintroduce that work through parent requirements.

## Slice 2 Implementation Review Evidence

| Lane | Material findings and resolution | Closeout |
| --- | --- | --- |
| .NET runtime and architecture | Root-invoked tests initially missed the nested SDK/test-runner policy; feature and product-rule conventions were too easy to bypass; the exception path and shared formatting policy lacked exact coverage. The SDK/test runner and EditorConfig moved to the repository root, compiled conventions gained positive and negative probes, infrastructure direction became explicit, and an in-memory production pipeline now proves redacted `500` Problem Details. | Rereview closed CLEAN with the root-resolved .NET 10 SDK, zero-warning build, and all nine tests passing. |
| Vue workspace and boundaries | Alias-only restrictions allowed relative imports; the first path-aware revision still allowed template-literal and computed dynamic imports. The workspace now uses path-aware boundary classification plus an ordinary-string-literal rule for dynamic imports, with a permanent gate covering eight rejected bypasses and two allowed public seams. | Second rereview closed CLEAN after reproducing the original and follow-up bypasses. |
| Exact integrated scope | Reviewed the complete Tasks 2.1-2.4 implementation for authorized paths, child-design coherence, later-task ownership, and absence of Phoenix compatibility, persistence, identity, or product-slice work. | Closed CLEAN without findings. |

The orchestrator reproduced the frozen two-workspace pnpm install, frontend lint,
boundary, strict-type, unit, and release-build checks; root-invoked .NET restore,
format, build, and nine tests; strict child and umbrella validation; governance
for both active changes and all nine main specs; whitespace checks; and the scan
for machine-local paths. The initial frontend bundle is 40.96 KiB gzip and the
lazy bootstrap route is 0.53 KiB gzip, both below the later bootstrap budgets.

## Slice 3 Implementation Review Evidence

| Lane | Material findings and resolution | Closeout |
| --- | --- | --- |
| Persistence and data safety | The first review found that live catalog state could bypass explicit inspection, migration and web credentials were not independently proven, the foreign-key fingerprint omitted the principal schema, and unusable indexes could satisfy the manifest. Reads now require a stored verification matching manifest, fingerprint, and connection identity; the disposable PostgreSQL fixture proves distinct migrator/web ownership and grants; and the manifest includes FK schemas plus index uniqueness, validity, readiness, and liveness. | Rereview closed CLEAN with 23 PostgreSQL persistence cases and preserved legacy row, schema, role, and grant invariants. |
| Health and redaction | The first review found caller-controlled Problem Details instances and a missing redacted connection identity. Rereview then found raw startup and command failures outside the request boundary, followed by an incomplete process-event schema. Fixed URNs, allowlisted connection hashes, a top-level redacted process boundary, suppressed framework exception/path events, and real process probes now cover web, migration, and inspection failures. | Final rereview closed CLEAN after three executable process probes produced one structured redacted failure event with the complete lifecycle field set. |
| Integrated persistence and readiness | The first review found that availability did not require recorded inspection and that readiness lacked real PostgreSQL evidence. The state probe now separates mutation-free observation from verification-gated availability, and integration coverage exercises unmigrated, migrated, unreachable, uninspected, stale-identity, stale-shape, and not-ready states. | Rereview closed CLEAN after reproducing restore, format, zero-warning build, all tests, EF model-drift validation, strict OpenSpec validation, governance, and diff checks. |

The orchestrator reproduced a zero-warning .NET build and 56 passing tests,
including 23 PostgreSQL persistence cases and three child-process redaction
probes. EF reported no pending model changes; the idempotent migration script
referenced only `grimoire_platform`, its isolated history table, and the target
verification table. A real target process returned `200` liveness, typed `503`
readiness when the target database was absent, and RFC 9457 for an unknown API
route; explicit inspection without a legacy connection exited `2` with one
redacted refusal event. Both active changes and all nine main specs validated
through the pinned governance command, and whitespace validation passed.

## Toolchain Amendment Implementation Evidence

| Lane | Material findings and resolution | Closeout |
| --- | --- | --- |
| .NET 11 runtime, packages, and evidence | Confirmed the diff matches the amendment exactly; no EF Core or Npgsql 11.x package resolves; mixed `Microsoft.Extensions.*` package versions load from the 11.0.0 shared framework as before; `dotnet-ef` 10.0.10 rolls forward to the 11.0.0 runtime; Testcontainers 4.16 usage has no hidden obsolete APIs; no warning suppressions exist. Two non-material notes: xunit.v3 3.2.2 brings a deprecated `Microsoft.Testing.Platform.MSBuild` 1.9.1, deferred to the next xunit.v3 bump; stale ignored `net10.0` build folders are disposable. | Closed CLEAN on 2026-11-13 with no material findings. |

The orchestrator reproduced on SDK 11.0.100 and the `net11.0` runtime: restore and
build with zero warnings under warnings-as-errors and the active NuGet audit;
`dotnet format --verify-no-changes`; all 56 tests, including 45 integration cases
(23 of them PostgreSQL cases); `dotnet ef migrations has-pending-model-changes` reporting no
model changes; and a transitive vulnerable-package scan with no findings, with
SSH.NET resolving to 2026.0.0. Both active changes and all nine main specs
validated strictly through the pinned governance command, and diff, whitespace,
and machine-local-path checks passed.

## Slice 4 Implementation Review Evidence (Tasks 4.1-4.4)

| Lane | Material findings and resolution | Closeout |
| --- | --- | --- |
| .NET API, identity boundary, and contract | An unauthenticated request with a non-JSON `Accept` header turned the 401 challenge into a 500 that fell through to the Development exception page, and the redacted 500 handler shared that path; a NUL character in `q` reached PostgreSQL as a 500; build-time OpenAPI generation broke RID-specific publish. Problem writers now fall back to `application/problem+json` with an explicit trace identifier and `WWW-Authenticate: BootstrapPrincipal`; control characters and repeated `q`/`page` values return the 400 validation problem; generation and the drift gate are disabled for publish, and `openapi/**` never reaches build or publish output. Nits fixed: endpoints map from the discovered module set, strict number handling moved to the composition root, state tokens are shared, the enum schema is typed, and runtime 400/401/404/503 bodies are asserted against the document. | Rereview closed with no material findings; the remaining non-JSON trace-identifier nit was fixed before commit. |
| Vue, accessibility, and frontend boundary | A network failure followed by Retry unmounted the focused retry control behind about seven seconds of automatic retries; the absent-state copy pointed at the wrong local action. Every non-abort failure is now a typed outcome with automatic query retry disabled, and the unavailable copy names `ConnectionStrings:LegacyCatalog`, the `inspect-legacy` step, and the verification causes behind `incompatible`. Nits fixed: long-query wrapping at 390 px, stale problem text, generated catalog-state typing, the page cap pinned to the document, pagination-only focus moves, heading focus on route change, named results region, drift-script cleanup, explicit TypeScript 6 peer exception, JSON-only success parsing, list-preserving back navigation, and an announced loaded card. | Rereview closed with no material findings. |

A flaky validation test was traced to a negative-substring assertion matching the
random hexadecimal trace identifier; the assertion now removes the identifier
first. The orchestrator reproduced a zero-warning build, format verification, all
backend tests, no EF model drift, a byte-stable OpenAPI document, and the frontend
check (contract drift, lint, boundaries, strict types, 44 tests, and release build
at 43.1 KiB gzip initial JavaScript and under 10 KiB for each catalog route).

## Slice 4 Implementation Review Evidence (Tasks 4.5-4.6)

The release browser harness publishes the same-origin release layout, starts a
disposable labelled PostgreSQL container seeded with a fingerprint-matching
legacy catalog, runs `migrate` (including the configured web-role grant step) and
`inspect-legacy`, and serves `absent`, `available`, and `not_ready` servers.
`incompatible` and transient failures replay real response bodies through routes.
Every state runs at 390 px and 1440 px through the full default axe rule set
(serious or critical findings fail; heading-order, landmark-one-main,
page-has-heading-one, and region fail at any impact), horizontal-overflow,
same-origin, and browser-storage checks.

| Lane | Material findings and resolution | Closeout |
| --- | --- | --- |
| Vue, accessibility, and full-stack harness | The axe gate filtered to WCAG tags and serious/critical impact only, narrower than the accessibility requirement. It now runs every default rule with the stricter structural rules above. Nits fixed: grants come from the migration runner rather than a test-only SQL file, keyboard Retry is reached by Tab with visible focus asserted, a context route aborts and fails any non-page-origin request except the fixture image host, the bundle budget uses default gzip and counts the bootstrap chunk as initial, immutable caching requires a direct-child Vite hash name, the e2e record survives a failed container removal and a corrupt record no longer blocks runs, the held loading route always releases, the design-time factory uses the target port, and loading plus detail-not-found states join the checked set. | Rereview approved with no remaining findings after a green main-checkout run. |

The orchestrator reproduced, in the main checkout after a frozen-lockfile
install: zero-error Release build and format verification, 154 backend tests
(12 unit, 142 integration), the frontend check (contract drift, lint,
boundaries, strict types, 44 tests, release build), budgets of 43,240 B gzip
initial and 11,517 B catalog JavaScript, and 36 release Playwright tests (18 per
viewport) with no labelled container left behind.

## Slice 5 Implementation Review Evidence (Tasks 5.1-5.6)

Delivery adds `Dockerfile.target` (Node build, SDK publish, and an ASP.NET Core
runtime stage running as UID 1654), `compose.target.yml` (project
`grimoire-target`, labelled disposable volume `grimoire-target-pgdata`,
`127.0.0.1`-only ports 55433 and 4100, one-shot `target-migrate` on the same
image as `target-web`), the guarded `scripts/target/stack.mjs` commands behind
`pnpm target:*`, and four non-deploying CI jobs (`target-backend`,
`target-frontend`, `target-browser`, `target-image`) with `contents: read`.

| Lane | Material findings and resolution | Closeout |
| --- | --- | --- |
| Delivery, data safety, and CI | A cold-cache `dotnet publish --no-restore` in the image build failed with NETSDK1064; the root `.gitignore` `target/` rule hid `scripts/target/`; password variables could inject keys into the Compose connection strings. The publish now restores, `!scripts/target/` re-includes the scripts, and password variables refuse `;`, `=`, quotes, braces, and whitespace while the resolved Compose config is parsed and every platform/migration connection asserted. Nits fixed: `inspect-legacy` runs the configuration guard first, and the guard messages name every refused character. | Rereview: ready to commit with no P1 or P2 findings. |
| Current-state documentation (Task 5.4) | Seven inaccuracies: inspection refusal was described only as shape drift (a connection failure also refuses); legacy verification was said to carry across loops though it is host-bound and single; the stack guard was said to cover the legacy connection; native profiles ignore port and password overrides; the native loop omitted the OpenAPI drift gate; the Phoenix connection example hid the Compose defaults; the target deferred list missed analytics, rules/playtesting, the default-port decision, and the auth-secret purge. All corrected, along with cache-rule precision, `verify` scope, the raw-Compose working directory, full rollback cleanup, Phoenix frozen-list labels, heading case, and the validation list. | A second pass found that the native-override advice could not work (launch-profile values override shell variables), a reset-only claim clashed with manual rollback cleanup, the refusal object classes were incomplete, and the Phoenix not-implemented lists diverged; all four were fixed. Final rereview clean. |

The orchestrator ran `pnpm target:validate` in the main checkout with no target
container present: format and zero-error Release build, 154 backend tests, 44
frontend tests, 36 release Playwright tests, the 42 stack-script tests, the image
build, and a clean-volume Compose start whose `verify` passed 14 of 14 checks:
non-root runtime user, no SDK or Node in the image, same-origin shell and
fingerprinted assets with the expected cache headers, `404` problems for missing
assets and unknown API routes, `503` catalog problem and `ready` health with
catalog `absent`, one image digest for `migrate` and `web`, an idempotent
migration rerun, and an unchanged Phoenix volume (`grimoire_postgres-data`,
CreatedAt 2026-04-03T11:42:10Z, not mounted by any target container).

## Integrated Evidence (Tasks 6.1-6.5)

All runtime evidence below comes from one run on 2026-11-13 against commit
`496b4bf` (tree `1d9d4fb`). Later commits change only OpenSpec and
documentation files, which `Dockerfile.target.dockerignore` keeps out of the
image.

**Full target gate (Task 6.3).** `pnpm target:validate` exited 0:
- format verification and a zero-warning Release build with the OpenAPI drift gate;
- 51 unit/architecture tests and 157 integration tests;
- the EF Core pending-model check;
- the frontend check: contract drift, lint, boundaries, strict types, and 47 tests;
- budgets of 43,272 B gzip initial and 11,737 B catalog JavaScript;
- 36 release Playwright tests at 390 px and 1440 px;
- 45 stack-script tests;
- the image build, then `verify` passing 14/14.

`mix precommit` exited 0 on the CI-pinned toolchain (`mise exec elixir@1.19.5-otp-28 erlang@28.4.2`, reporting Elixir 1.19.5 on OTP 28) with format,
warnings-as-errors compile, Credo (no issues), and 881 tests with 0 failures. It
ran against a disposable `postgres:16.14-alpine` bound to `127.0.0.1:5432`, never
the preserved Phoenix database. Strict validation passed for both active changes
and all nine main specs. OpenSpec governance passed, with 76 governance tests.
The diff check passed, and the machine-local-path and secret scans found only
test sentinels and documented `*_local_only` defaults.

**Clean target (Task 6.1).** The validate run made the first clean-volume
start. `pnpm target:reset` then passed its label and ownership guards, recreated
`grimoire-target-pgdata`, and started clean a second time. On image
`sha256:7cfd2024...`, `verify` passed 14/14:
- non-root UID 1654, with no SDK or Node;
- the same-origin shell revalidates, a direct `/catalog` refresh serves the shell, and fingerprinted assets are immutable;
- missing assets and unknown API routes return `404` problems;
- the catalog returns `503 absent` while `/health/ready` reports ready with catalog `absent`;
- `migrate` and `web` share one digest, and a migrate rerun is idempotent;
- the Phoenix volume is unchanged.

The release browser specs that need no catalog then passed 14/14 against the
Compose stack on port 4100.

**Preserved legacy database, read-only (Task 6.2).** Only the stopped
`grimoire-db-1` container (PostgreSQL 16.13, volume `grimoire_postgres-data`) was
started, with `docker start`; Phoenix Compose was never used.

A snapshot script ran in read-only sessions and printed only hashes and counts.
It covered:
- schema-with-ACL, role, database-ACL, and `pg_db_role_setting` digests;
- the 42-row migration ledger;
- per-table row counts and row hashes for all 27 public tables;
- tuple write counters. A separate read-only count confirmed `pg_db_role_setting` has 0 rows, so its digest is the empty-input hash.

PostgreSQL 16.10+ dump tools emit a random `\restrict` key on every run. Those
lines are filtered out, and an idle control pair proved the snapshot
deterministic.

With the target connected through `host.docker.internal`, inspection recorded a
match (`available`, manifest `v1`) and readiness reported catalog `available`.
The catalog API then returned:
- list pages 1 and 2 with 20 cards each;
- a `lightning bolt` search with exactly the three names a direct read-only SQL query returns;
- the Lightning Bolt detail with featured print TLE 32, matching SQL;
- a `404` problem for an unknown id.

The stack was stopped while still connected; the target volume was kept.
Restarting without the connection returned catalog `absent`. The after-snapshot
was identical to the baseline, all 34 lines of it. The Phoenix container was
returned to stopped, and the volume's CreatedAt (2026-04-03T11:42:10Z) was
unchanged.

An earlier cycle that ran before the integrated fixes had compared unfiltered
dumps. It was superseded by this run.

| Lane | Material findings and resolution | Closeout |
| --- | --- | --- |
| .NET architecture and data safety | Catalog reader, readiness rule, legacy context, and inspection runner lived in public Infrastructure types; dependency rules had no failing probe; the legacy context guarded only `SaveChanges`. The catalog persistence moved to internal `Features/Catalog/Internal/Persistence` behind `Features/Catalog/Contracts`, probe types prove each rule reports exact violations and that rule sets are non-empty, and a read-only command interceptor refuses migrations, bulk update/delete, and raw writes before PostgreSQL, proven against the production factory with an unchanged legacy snapshot. Nits fixed: grant check covers schema `CREATE` and ownership, the migrator credential is supplied only to `migrate`, readiness caps the catalog check at 2 seconds, the inspection refusal log asserts `objectClass` and `manifestVersion`, and the snapshot covers role settings. | Rereview: no material findings. |
| Vue, accessibility, and frontend delivery | Retry, Start Over, and Return To Catalog dropped focus to the page body. Focus now returns to the results region or card heading, asserted in unit and browser tests. Nits fixed: a list `404` is no longer shown as a missing card, staging refuses files Vite did not emit so any hash name is safely immutable, unattributed chunks fail the budget, `openapi-fetch` is restricted to the adapter, and two markup/type nits. A new browser fixture fails every test on an uncaught exception or console error. | Rereview: no material findings. |
| Broad implementation and evidence | `mix precommit` failed on the local Elixir 1.20.5; earlier 6.1/6.2 runs used a pre-HEAD image without captured HTTP logs; the Vue keep verdict was unrecorded; stop-while-connected and the refusal-log scenario lacked direct evidence; two counts and one read-only claim overclaimed. All rerun or corrected as recorded above, and the keep verdict is recorded in the umbrella at archive. | Rereview against the final run: no material findings. |

**Accepted local-only limitations.**
- **Superuser connection:** the preserved database was connected with Phoenix's
  default superuser login. Read-only sessions and the app-side guards protected
  it, but a `SELECT`-only role would make the database enforce the guarantee.
  Creating that role would itself change the preserved roles. Database-level
  write denial is proven with a least-privilege role in
  `ProductionLegacyConnectionIsReadOnlyAndDatabaseRejectsDmlAndDdlWithoutDrift`.
- **Function-call writes:** the read-only command interceptor classifies by
  statement shape. A deliberate raw `SELECT` of a side-effecting function such as
  `set_config` or `setval` is not refused by the app; the read-only session is the
  backstop. No product code issues raw SQL against the legacy context.
- **Not exercised outside local runs:**
  - CI has not run, because the branch has never been pushed.
  - The Vite dev-server proxy is shown only by configuration.
  - The drift gates have not been shown failing outside their unit probes.
- **Local Elixir toolchain:** the local default Elixir 1.20.5 reports an unused
  clause in frozen Phoenix code (`src/lib/grimoire_web/user_auth.ex`). CI and the
  Phoenix image pin 1.19.5, where the gate passes. Phoenix stays untouched.
- **Rotation test port:** one Phoenix rotation test connects to the hard-coded
  `localhost:5432`, so `mix precommit` must run with a disposable database on that
  port while `grimoire-db-1` is stopped.
- **Task 2.4 wording:** Task 2.4 names an architecture test for the
  bootstrap-principal guard. The guard is enforced by `TargetOptionsValidator`
  and proven by the integration test
  `EnabledBootstrapPrincipalIsRejectedOutsideDevelopment`.
- **Error guard scope:** the browser error guard ignores the browser's "Failed to
  load resource" report, which also covers an unexpected `500`; every state spec
  asserts the rendered state, so an unexpected server error still fails a test.
- **Deferred nits:** the status text does not repeat the problem heading, and
  there is no lint rule for direct `fetch` calls. Both are owned by
  `migrate-catalog-read-api`.

