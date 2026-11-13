## 1. Plan Approval And Program Alignment

- [x] 1.1 Strictly validate the proposal, design, three capability deltas, task graph, normal-sync archive mode, local-only boundary, and explicit prohibition on Phoenix proxy/session/token compatibility work.
- [x] 1.2 Complete independent .NET architecture, Vue delivery, and PostgreSQL adoption reviews; incorporate every material finding and record each lane's disposition in the design.
- [x] 1.3 Obtain an independent review of the exact integrated OpenSpec artifacts, fix material scope or traceability findings, and rereview until no material feedback remains.
- [x] 1.4 Simplify the modernization umbrella to the direct local rewrite strategy, update `AGENTS.md` to authorize target paths/topology while freezing Phoenix as reference code, mark child creation complete, and commit the strictly valid apply-ready child plus plan-review evidence before implementation.

## 2. Target Workspace And Runtime Skeleton

- [x] 2.1 Create the pinned .NET 10 solution, central build/package configuration, feature-first server project, unit/architecture and integration test projects, and repository formatting rules with nullable analysis and warnings-as-errors.
- [x] 2.2 Create the Vue 3/Vite workspace with strict TypeScript, Vue Router, TanStack Query, the bounded dependency set, `/app-assets/` release base, lint/typecheck/unit commands, and frontend feature/import boundaries.
- [x] 2.3 Implement the ASP.NET Core composition root, target configuration model, Development-only bootstrap-principal guard, Problem Details baseline, and API-before-SPA route ordering.
- [x] 2.4 Add architecture tests that enforce feature/internal/infrastructure boundaries and forbid enabling the bootstrap principal outside Development.
- [x] 2.5 Prove native backend and frontend restore/build/test commands on the pinned toolchain, resolve failures, update Tasks 2.1-2.4, and commit the reviewed workspace/runtime skeleton.

## 3. Platform Persistence, Health, And Adoption

- [x] 3.1 Implement `PlatformDbContext`, the isolated `grimoire_platform` migration history and baseline table, and explicit migration-mode startup without touching legacy objects.
- [x] 3.2 Implement structured redacted JSON request/lifecycle logs plus distinct `/health/live` and `/health/ready` responses with platform migration and catalog compatibility state.
- [x] 3.3 Capture the bounded three-table required-shape manifest and deterministic fingerprint without Ecto-ledger coupling, row values, credentials, or machine-local paths.
- [x] 3.4 Implement the absent/compatible/incompatible required-shape probe, catalog readiness check, and explicit inspection command that records successful verification only in the separate target platform database.
- [x] 3.5 Implement the read-only no-tracking legacy catalog context and bounded cancellable browse/search/detail projections, with a separate connection, application save guards, and read-only transaction settings that refuse product writes and DDL.
- [x] 3.6 Add PostgreSQL integration tests for clean target boot, platform migration, matching inspection, required-shape drift refusal, stable legacy identifiers, readiness, cancellation, database-level write denial, and unchanged legacy rows/schema/roles/grants.
- [x] 3.7 Obtain independent .NET/data review of the persistence slice, fix and rereview material findings, run the focused validation, update Tasks 3.1-3.6, and commit the slice.
- [x] 3.8 Apply the 2026-11-13 toolchain amendment: pin the .NET 11 SDK and `net11.0`, move ASP.NET Core test packages to 11.x, keep EF Core/Npgsql/`dotnet-ef` on 10.x, clear the transitive SSH.NET advisory through Testcontainers, pass zero-warning NuGet-audited build, format, all tests, EF model drift, strict validation of both active changes and all main specs, the pinned OpenSpec governance check, and diff/whitespace/machine-local-path scans, obtain independent review, record the amendment evidence in the design, mark umbrella G12 implementation acceptance, and commit the amendment.

## 4. Generated Contract And Vue Catalog Slice

- [x] 4.1 Expose the Development bootstrap catalog list/detail endpoints with bounded `q`/`page` inputs, deterministic results, cancellation, and traceable `503` Problem Details for absent, incompatible, or not-ready catalogs.
- [x] 4.2 Generate a deterministic target OpenAPI document and browser schema/client boundary; add a drift check and identify bootstrap-only operations without claiming `/api/v1` ownership.
- [x] 4.3 Implement the Vue application shell and lazy catalog list/detail routes with URL-owned search/page state and loading, available, empty, absent, incompatible, not-ready, not-found, retryable-error, navigation, and direct-refresh behavior.
- [x] 4.4 Add frontend unit/component tests for the generated adapter, URL state, all catalog states, retry behavior, API-route precedence, and the absence of identity material from browser storage.
- [x] 4.5 Add responsive keyboard and axe Playwright coverage at 390 px and 1440 px plus deterministic initial/catalog JavaScript gzip-budget checks.
- [x] 4.6 Obtain independent frontend/full-stack review, fix and rereview material findings, run focused backend/frontend/browser validation, update Tasks 4.1-4.5, and commit the vertical slice.

## 5. Local Delivery And Current-State Guidance

- [x] 5.1 Add the multi-stage target Dockerfile that builds Vue into `/app-assets/`, publishes .NET, runs the same-origin application as non-root, excludes SDK/Node build tools, and supports migration and web modes.
- [x] 5.2 Add `compose.target.yml` with a distinct target PostgreSQL volume, one-shot target migration role, target web on port 4100, health dependencies, and an optional separate read-only legacy catalog connection.
- [x] 5.3 Add safe local start, stop, validation, and disposable-target reset commands that cannot delete the preserved Phoenix volume or an externally selected database.
- [x] 5.4 Update `README.md` and `docs/architecture.md` with the current Phoenix-reference/target-bootstrap topology, native and Compose loops, clean versus separately legacy-connected behavior, four catalog health states, development-principal limitation, and local rollback boundary.
- [x] 5.5 Add target validation to CI: backend format/build/tests, frontend lint/typecheck/tests, contract drift, bundle budgets, release Playwright, and target image build without any deployment step.
- [x] 5.6 Prove the runtime image is non-root, contains no SDK/Node runtime, serves Vue and APIs same-origin, reuses one digest for migration/web, and passes clean Compose health; update Tasks 5.1-5.5 and commit the delivery slice.

## 6. Integrated Evidence And Archive

- [x] 6.1 Run the documented target validation from a clean target volume and prove migration idempotence, ready shell with catalog `absent`, direct route refresh, browser/accessibility checks, safe reset, and a second clean start.
- [x] 6.2 Explicitly connect to the selected preserved local database read-only, prove the required-shape fingerprint and representative results, and show its schema, rows, roles, grants, and migration ledger are unchanged.
- [x] 6.3 Run the full target gate, `mix precommit`, strict child/main OpenSpec validation, OpenSpec governance, repository diff checks, and scans for generated secrets or machine-local paths.
- [x] 6.4 Complete independent .NET architecture, data safety, Vue/accessibility, and broad implementation/evidence reviews; fix material findings and rereview until no material feedback remains.
- [x] 6.5 Record exact integrated evidence and accepted local-only limitations, mark every task complete, update the modernization umbrella archive checkpoint, and commit the archive-ready change.
- [ ] 6.6 Verify implementation against every added requirement and scenario, archive with normal spec sync, validate all remaining active changes and main specs strictly, run governance, and commit the archive plus generated main-spec updates.
