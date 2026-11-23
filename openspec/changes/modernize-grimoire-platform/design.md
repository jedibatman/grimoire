## Context

Grimoire is one Phoenix application with five coupled roles: LiveView browser application, versioned REST API, first-party OAuth/OIDC provider, external OIDC relying party, and Oban-backed catalog/pricing operations. PostgreSQL is authoritative, and a large deterministic Commander rules engine is already a valuable pure subsystem.

Repository discovery established this observed implementation baseline:

- about 49,500 production and 36,000 test lines of Elixir;
- 13,375 LiveView lines and only 179 lines of custom browser JavaScript;
- roughly 14,400 production lines in the MTG engine/support area and 18,400 related test lines;
- 777 named ExUnit tests, 41 database migrations, and 18 Playwright tests;
- `/api/v1` for health, catalog, grouped collection, and one admin import operation, while accounts, analytics, decks/import, playtesting, and most admin behavior are LiveView-only;
- PostgreSQL-specific `citext`, `pg_trgm`, `fuzzystrmatch`, `pgcrypto`, UUID, array, JSONB, locking, fuzzy-search, and bulk-import behavior;
- a roughly 51 MB compressed committed catalog seed with tens of thousands of concepts and more than one hundred thousand prints;
- 7,527 lines under `docs/planning/**`, including contradictory completed statuses and one 4,871-line active Commander capability plan paused before an unstarted task;
- one local Docker Compose topology, useful validation-only CI, no hosted/deployed runtime or image-promotion path, and a process-only health endpoint;
- a clean `mix precommit` baseline on 2026-07-17, with observed warnings confined to dependencies.

The Repository Owner confirmed the operational scope on 2026-07-20: Grimoire is a local-only hobby project. There are no staging or production environments, managed databases, known hosted users or external compatibility clients, public traffic, registry promotion, cloud secret manager, telemetry backend, on-call operation, or multi-replica topology. GitHub Actions validates but does not deploy. The current Compose stack is PostgreSQL 16, one Phoenix web process that also runs Oban, one-shot initialization, optional local tasks/tests, and a development-only Keycloak sidecar. Local client and personal-automation inventory remains a G6 evidence item.

Sanitized local inspection found meaningful state in the Compose database: about 1.6 GB, two user rows, one seeded public PKCE OAuth client, no OAuth access-token rows, 37,539 catalog concepts, 114,370 prints, 298 collection cards, four decks, eight historical Oban jobs, and 42 applied migration entries. Its current client key is RSA-1024, confirming the known signing defect without exposing key material. The ignored repository configuration targets the Compose `db` service; native host Mix commands would require an explicit override. The Compose named volume, and any separately configured local database discovered later, are non-disposable until inventoried and backed up; no data, schema, writer, or identity child may mutate them before a custom-format local dump is restored successfully into a scratch database. PITR and hosted-backup policy do not apply.

Authority changes across the lifecycle:

1. Before current-capability baselining, code, schema, tests, generated OpenAPI, and reproducible runtime behavior are **observed implementation evidence**. Legacy plans are only claims to verify.
2. After a capability is verified and synced, its main OpenSpec spec is normative. Code, tests, generated contracts, and runtime behavior become implementation evidence; a mismatch is a defect, incomplete change, or explicitly proposed behavior change.
3. Current-state docs explain what is implemented and the current local topology without overriding specs or generated wire syntax. Git remains raw implementation history; authentic OpenSpec archives are structured change history.

Repository-owner approval to execute the program was recorded on 2026-07-20. This approval covers local characterization and bounded child application; every runtime, data, routing, documentation-removal, and credential action still requires its child gates. It does not authorize or introduce remote deployment infrastructure.

## Goals / Non-Goals

**Goals:**

- Replace bespoke change tracking with an enforceable OpenSpec lifecycle.
- Establish verified stack-neutral current capabilities before rewriting behavior.
- Define a right-sized .NET 11 and Vue 3 target.
- Preserve user, data, API, identity, rules-engine, job, and browser behavior intentionally.
- Build target-stack vertical slices independently from Phoenix, preserve the canonical database until the target is ready, and perform one owner-operated local cutover with forced reauthentication.
- Make the target locally operable, diagnosable, secure, testable, recoverable, and shaped for a future release without pretending a hosted service exists.
- Replace duplicated roadmap/plan prose with current-state docs and concise accepted decisions.
- Keep implementation status exclusively in bounded child OpenSpec changes and commit coherent progress periodically.

**Non-Goals:**

- Implementing the .NET/Vue replacement in this planning turn.
- Translating Elixir modules or Ecto migrations file-for-file.
- Reconstructing completed bespoke plans as retroactive OpenSpec archives.
- Completing all remaining Magic capability backlog before replatforming.
- Redesigning the product while parity is established.
- Introducing microservices, Redis, a distributed event bus, runtime SSR, SignalR, Native AOT, or a separate production frontend server without later evidence.
- Upgrading PostgreSQL during the application-language migration.
- Copying Phoenix cookies, opaque Boruta tokens, authorization codes, refresh tokens, private keys, or plaintext client secrets into target security stores.
- Building a production strangler, live traffic migration, cross-runtime session/token bridge, or per-feature route switching for a project with no hosted users.
- Creating or selecting remote hosting, public ingress, registry promotion, managed databases/secrets/telemetry, high availability, traffic management, on-call alerting, formal uptime SLOs, production RUM, or a deployment pipeline. Any future hosting work requires a separate OpenSpec proposal.

## Decisions

### 1. Thin, long-lived umbrella with one task authority per child

`modernize-grimoire-platform` remains active as a bounded program contract until the end-state is verified. It owns shared decisions, transition gates, child boundaries, legacy disposition, approval state, and one archive checkpoint per child. Its sole delta, `modernization-program-contract`, is deliberately transitional and archives with `--skip-specs`; it SHALL NOT enter main current-state specs, mirror child implementation steps, or accumulate work/evidence ledgers.

Each child owns its proposal, exact capability deltas, design, tasks, validation, periodic commits, plan review, implementation review, and archive mode. A completed child is reflected here only by checking its archive gate. Enduring deltas sync with the child that makes them true. Design-declared disposable research/code spikes may use `--skip-specs`; they may not invent overlapping capability names or leave temporary requirements in main specs.

Every nontrivial child must:

- receive independent plan review before apply;
- use subagents/contributors concurrently for disjoint scopes with explicit file/feature/aggregate ownership;
- commit at independently valid task/slice boundaries with tests and checkbox updates in the same commit;
- receive independent implementation/evidence review;
- incorporate material findings and rereview until no further material feedback remains.

**Shared generated files (decided by the orchestrator, 2026-11-20, at the `migrate-collection` planning commit).** Some files are regenerated or extended by several children, and concurrent edits to them cannot be merged safely. They are: both OpenAPI documents, `schema.ts`, `check-bundle-budgets.mjs`, `TargetDiagnosticEvents*.cs`, `PlatformPersistenceContracts.cs`, the e2e harness (`e2e/support/stack.ts`, `e2e/support/fixtures.ts`, `e2e/fixtures/**`, and the URL and storage allowlists), the shared Problem classifier and API barrel (`src/api/problem.ts` and `src/api/index.ts`), `scripts/target/stack.mjs`, and files of the same kind, such as feature module registrations other children extend (`CatalogModule.cs`), `Grimoire.slnx`, and shared test project files. Only one active child edits such a file at a time, and each slice rebases the file on the current branch head before editing it. Within a child, the orchestrator alone edits them.

This avoids both an early umbrella sync that would assert an unimplemented target and a duplicate parent ledger that would compete with child tasks.

### 2. Child contract, dependencies, and write ownership

| Child change | Scope and exact capability ownership | Prerequisites | Write/concurrency boundary | Archive mode and required exit evidence |
| --- | --- | --- | --- | --- |
| `establish-openspec-governance` | OpenSpec pin/CI/AGENTS/review/task/commit rules plus frozen legacy allowlist; **ADD** `openspec-change-governance` | G1 approval and completed umbrella Task 1.6 rereview | tooling/docs only; sole child allowed while Gate-0 characterization remains open; must merge before any implementation child | **sync**; strict active/main validation rejects new/modified bespoke artifacts while allowing only the hashed non-authoritative legacy corpus; archive |
| `baseline-grimoire-current-capabilities` | verified stack-neutral behavior; **ADD** `identity-and-access`, `catalog-management`, `collection-management`, `analytics-and-operations`, `deck-management-and-import`, `mtg-rules-capabilities`, `commander-playtesting`, and `public-api` | governance, approved traceability map, completed Task 1.2 characterization | specs/fixtures only; creation and apply wait for Task 1.2 | **sync**; every retained fact mapped or explicitly non-normative; archive |
| `rotate-oidc-signing-credentials` | current generator removal/key audit/rotation/S256; **MODIFY** `identity-and-access` | governance, baseline identity spec, retained local key/client inventory | current Phoenix identity implementation only | **sync complete**; canonical RSA-3,072/RS512 state retained, four local-only legacy P2s owner-accepted, further Phoenix/Boruta hardening frozen; archived 2026-07-21 |
| `curate-current-state-documentation` | current docs/ADRs/legacy deletion and allowlist removal; **ADD** `current-state-documentation` | governance, baseline, completed section-level disposition | docs only; may run alongside disjoint target implementation | **sync**; corpus and temporary allowlist removed atomically, no bespoke references, current Phoenix/target status stated honestly; archive |
| `validate-vue-platform-spike` (**waived**) | research spike and 3-0 neutral vote already selected Vue; no standalone code child | baseline contracts and Repository Owner decision | no files or route/data ownership | waived 2026-07-21; representative validation moved into `bootstrap-dotnet-platform` |
| `bootstrap-dotnet-platform` | direct .NET/Vue substrate, separate target platform database, target-only OpenAPI, local image/Compose roles, CI, health, diagnostics, and representative catalog proof; **ADD** `modern-dotnet-platform`, `vue-frontend-application`, `delivery-and-operability` | accepted Vue decision and baseline | no canonical writes; required legacy shape is inspected through a separate read-only connection; target port is noncanonical | **sync**; clean target boot, explicit read-only legacy connection, clean image, browser/a11y/bundle/diagnostic evidence; archive |
| `establish-dotnet-identity` | direct ASP.NET cookie login/account flows, upstream OIDC linking, OpenIddict provider, clients/keys, authorization policies, forced local reauthentication, and removal of the Development bootstrap principal; **MODIFY** `identity-and-access`, `public-api`, `modern-dotnet-platform` | bootstrap and baseline identity contracts | implemented and tested on isolated target state; no Phoenix session, token, client, or ceremony bridge | **sync**; stable user IDs, legacy password compatibility/rehash, no-email-auto-merge, local client reset, cookie/provider conformance, forced-reauth evidence, and no bootstrap principal; archive |
| `migrate-catalog-read-api` | target catalog UI and `/api/v1` reads plus removal of bootstrap catalog API/UI seams; **MODIFY** `catalog-management`, `public-api`, `modern-dotnet-platform`, `vue-frontend-application`, `delivery-and-operability` | bootstrap, target identity, baseline catalog contract | offline fixtures and target database; canonical database remains product-read-only | **sync**; complete read contract/query/UI/a11y evidence against normative scenarios and no bootstrap catalog route; archive |
| `migrate-catalog-ingestion-operations` | target import/pricing/signals/admin API/UI/durable jobs; **MODIFY** `catalog-management`, `analytics-and-operations`, `modern-dotnet-platform`, `delivery-and-operability`, `public-api`, `vue-frontend-application`, `identity-and-access` | catalog reads; scheduler evaluation is this child's entry task | writes only isolated target/test data until final cutover | **sync**; engine selection, atomic intent, retry/reconciliation, failure injection, full import, audit and recovery commands; archive |
| `migrate-collection` | target collection UI and `/api/v1` reads/writes; **MODIFY** `collection-management`, `public-api`, `modern-dotnet-platform`, `vue-frontend-application`, `delivery-and-operability` | target identity, catalog read, `migrate-catalog-ingestion-operations` (apply begins after it archives) | writes only isolated target/test data until final cutover | **sync**; grouped/data/API/UI/IDOR/transaction evidence; archive |
| `migrate-analytics` | target snapshots/entitlement/usage/product projections/admin UI; **MODIFY** `analytics-and-operations`, `modern-dotnet-platform`, `vue-frontend-application`, `delivery-and-operability`, `identity-and-access` | target identity; `migrate-catalog-ingestion-operations` (the Operations job seam and the console); collection: the `migrate-collection` task 3.4 commit for capture, and its archive for the dashboard and this child's archive | isolated target/test data | **sync**; result/entitlement/diagnostics/recovery evidence; archive |
| `migrate-decks-and-import` | target deck domain/import/Vue workspace; **MODIFY** `deck-management-and-import`, `modern-dotnet-platform`, `vue-frontend-application`, `delivery-and-operability` | target identity, catalog read, the catalog shape step of `migrate-catalog-ingestion-operations`, the `migrate-collection` owned-copy contract (report ownership only), and the rules kernel's `CatalogCardFacts` record and capability layer | isolated target/test data | **sync**; transaction/fingerprint/UI/readiness evidence; archive |
| `port-mtg-rules-kernel` | pure C# rules/capability library `Grimoire.GameRules`; **MODIFY** `mtg-rules-capabilities`, `modern-dotnet-platform` (pure library requirement) | baseline and bootstrap | pure fixtures; safe parallel lane | **sync**; ported behavior tests, seeded determinism and redaction properties, and pinned format vectors as action/replay/redaction/hash/version/unsupported proof, plus a performance budget; archive |
| `migrate-commander-playtesting` | target ephemeral sessions/Vue playtester; **MODIFY** `commander-playtesting`, `mtg-rules-capabilities`, `modern-dotnet-platform`, `deck-management-and-import`, `vue-frontend-application`, `delivery-and-operability` | target identity; the `migrate-decks-and-import` construction reader with Commander deck summaries, Commander validation contract with its explicit-input form, banlist reader, deck shape step, and banlist fact-check exception; the rules kernel's task 2.5, 3.4, and 4.3 commits; the catalog shape step of `migrate-catalog-ingestion-operations`; and the approved single-process topology | exactly one local target web process; the `target-web` Compose service runs exactly one instance, checked by the Compose topology test; restart loses ephemeral sessions by design | **sync**; deterministic/security/a11y/resource/restart-loss evidence; archive |
| `cut-over-and-retire-phoenix` | stop Phoenix, take one fresh canonical backup, adopt/migrate the canonical database, start the exact target image on the default local port, force reauthentication, remove Phoenix runtime, and update current topology; **MODIFY** `modern-dotnet-platform`, `vue-frontend-application`, `delivery-and-operability`, `current-state-documentation` | all target feature and identity children plus current-state-documentation child archived | one owner-operated local switch; no live traffic, cross-runtime compatibility, or rolling cutover | **sync**; backup/restore check, canonical migration, full local smoke, target login/token proof, legacy token rejection, Phoenix removal, and current docs; archive |
| `purge-legacy-auth-secrets` | raw Boruta secrets/tokens/codes/private keys, local dump/volume/key-file disposition, rollback-snapshot retirement, and approved contract schema cleanup; **MODIFY** `identity-and-access` | Phoenix retirement archived and owner-approved rollback deadline reached | exclusive migration role only | **sync**; restore-tested target successor, old-snapshot retirement, purge/revocation queries, restore-tested post-purge backup, sanitized audit retention; archive |

Dependency DAG:

```text
G1 approval
    |
    v
establish OpenSpec governance
    |
    +--> traceability + characterization --> baseline current capabilities --> current-doc curation
                                              |
                                              +--> signing remediation (archived; Phoenix frozen)
                                              +--> Vue decision --> bootstrap .NET/Vue
                                                                      |
                                                                      +--> direct .NET identity
                                                                      |       |
                                                                      |       +--> catalog read/API --> ingestion/operations
                                                                      |                                   |
                                                                      |                                   +-------------------+ job kinds and console
                                                                      |                                   |                   v
                                                                      |                                   +--> collection --> analytics
                                                                      |                                   |      |
                                                                      |                                   |      | owned counts (report only)
                                                                      |                                   |      v
                                                                      |                                   +--> decks/import --------+
                                                                      |                                                ^            |
                                                                      |                               capability layer |            v
                                                                      +--> rules kernel -------------------------------+-------> playtesting

all target feature and identity children + archived current-state docs
        |
        v
one local canonical-database/app cutover with forced reauthentication --> retire Phoenix --> purge legacy auth secrets after rollback window --> verify/archive umbrella
```

Enduring requirement handoff is fixed before child creation; a child may refine wording with review but may not silently drop or duplicate the assigned outcome:

| Main capability | Initial owning child | Required enduring outcomes |
| --- | --- | --- |
| `openspec-change-governance` | `establish-openspec-governance` | OpenSpec-only active authority; exact path/hash freeze of non-authoritative legacy inputs with deletion-only allowance; bounded child changes; explicit strict validation; concise co-located task evidence; independent review to closure; explicit parallel ownership; periodic coherent commits; sync/archive rules including design-declared `--skip-specs`; permanent zero-exception enforcement after curation |
| baseline product capabilities | `baseline-grimoire-current-capabilities` | verified stack-neutral identity/access, catalog, collection, analytics/operations, decks/import, rules, playtesting, public API, authorization, ownership, deterministic behavior, and recovery contracts with exact scenario evidence |
| `current-state-documentation` | `curate-current-state-documentation` | explicit authorities; honest implemented-state and local-topology truth; relevance-based history; accepted-but-not-current ADR semantics; continuous path/link/secret/staleness checks; post-baseline normative conflict rule |
| `modern-dotnet-platform` | `bootstrap-dotnet-platform`, then operations modifier, `port-mtg-rules-kernel` (pure library requirement), and `migrate-commander-playtesting` | right-sized .NET 11 feature-first monolith; enforced feature boundaries; target-only OpenAPI; deliberate bounded PostgreSQL mappings; EF ownership only where adopted; explicit transport failures; later pure game kernel and durable-job seam; evidence-gated infrastructure |
| `vue-frontend-application` | `bootstrap-dotnet-platform` | Vue 3/Vite single-runtime delivery; URL and Query server-state ownership; generated insulated browser contracts; same-origin target delivery; accessible responsive migrated workflows; dependencies added only when a feature needs them |
| `delivery-and-operability` | `bootstrap-dotnet-platform`, then operations/retirement modifiers and `migrate-commander-playtesting` | immutable least-privilege local image; controlled target schema roles; compact CI; separate health semantics; structured local diagnostics; later scheduler/recovery commands; local browser/accessibility/security/bundle gates |
| `identity-and-access` and `public-api` | baseline, then signing/target-identity/feature/purge modifiers named above | stable PostgreSQL identities/semantics; exact issuer/subject and no email auto-merge; safe legacy bcrypt/null-hash migration; direct ASP.NET/OpenIddict ownership; forced local reauthentication instead of session/token bridging; characterized `/api/v1` compatibility |
| `analytics-and-operations` | baseline, then `migrate-catalog-ingestion-operations` and `migrate-analytics` | durable jobs, scheduler, recovery, and the operator console (ingestion); value snapshots, valuation freshness, entitlement, product events, the console's product-access and usage sections, and a tested grant command (analytics) |
| `mtg-rules-capabilities` | baseline, then `port-mtg-rules-kernel` (kernel) and `migrate-commander-playtesting` (ruleset persistence, banlist writers, and coverage commands) | pure deterministic rules and capability library proven by ported behavior tests, determinism properties, and pinned format vectors (kernel); ruleset persistence, banlist ingestion, rules ingestion, and both coverage command modes on the target (playtesting) |

The umbrella's transient delta is not an alternative home for these outcomes. Child plan review must compare its proposed delta against this handoff before apply.

### 3. .NET 11 feature-first modular monolith

The target uses the .NET 11 line, ASP.NET Core 11, EF Core with Npgsql, and PostgreSQL 16. EF Core and Npgsql stay on the 10.x line until a stable Npgsql EF Core 11 provider ships (G12). It is one backend build/image. Local Compose may run web, worker, and one-shot migration roles from that image; the migration role alone receives the DDL credential, while web/worker credentials are denied DDL. This seam is future-ready architecture, not a claim that remote roles are deployed.

```text
src/
  backend/
    Grimoire.Server/
      Features/{Accounts,Catalog,Collection,Decks,Analytics,Playtesting,Operations,Instrumentation}/
      Infrastructure/{Persistence,Authentication,Jobs,Email,Observability}/
    Grimoire.GameRules/
  frontend/
tests/
  Grimoire.UnitTests/
  Grimoire.GameRules.Tests/
  Grimoire.IntegrationTests/
  Grimoire.ContractTests/
```

Feature-local endpoints, services, validators, EF configurations, and tests are preferred over textbook four-layer Clean Architecture, MediatR-by-default, generic repositories, or a project per feature. Lightweight architecture tests prevent a feature from using another feature's internal endpoint, handler, or persistence namespace; cross-feature behavior uses explicit contracts or read projections. `Playtesting` may depend on `Decks` contracts and the pure `Grimoire.GameRules` library, never their persistence internals. `Decks` may also depend on `Grimoire.GameRules`, because Commander construction warnings use its capability layer (decided at the `port-mtg-rules-kernel` planning commit, 2026-11-20). `Catalog` owns catalog ingestion, pricing, and source-specific product behavior; `Operations` owns only durable execution coordination, audit, and operator infrastructure. Infrastructure holds adapters, not product rules. `Grimoire.GameRules` accepts only approved pure/BCL dependencies.

The Repository Owner moved the target from .NET 10 LTS to the latest .NET 11 release on 2026-11-13 (G12). .NET 11 is a standard-term release supported through 2028-11-14, the same end date as .NET 10 LTS under the [Microsoft support policy](https://dotnet.microsoft.com/en-us/platform/support/policy), so the move costs no support window. EF Core 10 remains supported through the same date. A later move to the next LTS line requires its own change.

### 4. Vue 3 + Vite selected by research spike and 3-0 neutral vote

Three independent repository/primary-source research spikes used identical criteria.

| Candidate | Advocate score | Product/UX fit | Structure/tooling | Migration/maintenance conclusion |
| --- | ---: | --- | --- | --- |
| React 19.2 + Router/Vite/Query/RHF/Zod/React Aria | 43/50 | strongest ecosystem and primitives | flexible, convention-dependent | close second; more state/tool decisions for one maintainer |
| Vue 3 + Vite/Router/Query/limited Pinia/vee-validate/Zod/Reka | 42/50 | direct HEEx-adjacent component model | explicit SFCs; discipline must be configured | best balance for 13,375 LiveView lines and server-owned state |
| Angular 22 standalone/signals/CDK | 42/50 | capable for every route | strongest integrated structure | framework/cadence/cognitive weight exceeds current team need |

Neutral current-product, delivery, and .NET-architecture voters independently ranked **Vue, React, Angular**, producing a 3-0 Vue decision. Common rationale: Vue minimizes translation/maintenance weight while ASP.NET and typed APIs own hard state; React remains the staffing/ecosystem fallback; Angular becomes attractive for a much larger frontend team.

Vue is the approved direction. On 2026-07-21 the Repository Owner waived a separate seven-working-day disposable code-spike child because the project is local-only and should spend that effort on replacement code. The first `bootstrap-dotnet-platform` slice carries the same validation escape hatch and must prove before deeper feature work:

- strict TypeScript and generated browser OpenAPI types;
- one-image same-origin target routing, direct refresh, and API-before-SPA route precedence;
- a bounded read-only catalog browse/search/detail path against real local data without claiming catalog parity;
- semantic Playwright at 390px and 1440px, keyboard/focus, and automated accessibility;
- initial JavaScript at or below 250 KiB gzip and the representative lazy catalog route at or below 150 KiB gzip, excluding images;
- zero unexpected correctness errors and no token in browser storage.

Failure pauses broad frontend work and revises the proposal/spec through OpenSpec. On pass, an accepted Vue ADR records rationale but does not claim Vue is the current runtime until cutover.

**Keep verdict (2026-11-13): keep Vue.** `bootstrap-dotnet-platform` passed every criterion; its archived design holds the evidence. Strict TypeScript and generated OpenAPI types: `pnpm frontend:check` runs contract drift and strict typechecking. Same-origin routing, direct refresh, and API-before-SPA precedence: `SpaHostingTests` and the 14/14 `verify` checks on the release image. Read-only catalog browse/search/detail against real local data: the preserved-database cycle matched direct SQL with an unchanged snapshot. Playwright at 390 px and 1440 px with keyboard/focus and axe: 36 release tests plus 14 against the Compose image. Budgets: 43,272 B gzip initial and 11,737 B catalog JavaScript. Zero unexpected correctness errors and no token in browser storage: every browser test fails on an uncaught exception or console error and asserts empty Web Storage, IndexedDB, and cookies. Vue remains the target, not the current runtime, until `cut-over-and-retire-phoenix`.

The bootstrap uses Vue SFCs/Composition API, Vite, Router, TanStack Query, generated OpenAPI types with a small fetch adapter, app-owned CSS tokens, Vitest/Testing Library/MSW, and Playwright/axe. Pinia, form libraries, Tailwind, and headless component libraries are added only when an implemented workflow demonstrates a need. Server/domain validation remains authoritative.

### 5. Direct target runtime with one final local cutover

```text
Phoenix reference on localhost:4000 ----> preserved canonical PostgreSQL

.NET/Vue target on localhost:4100 -----> disposable target PostgreSQL
       |
       +-- optional read-only bootstrap connection to canonical PostgreSQL
```

The runtimes do not share an HTTP origin during implementation. The target does not proxy Phoenix routes, assets, WebSockets, forms, cookies, or authorization endpoints. It does not introspect or translate Boruta tokens. There is no composed cross-runtime OpenAPI document, BFF bridge, migration client, traffic split, or per-feature route switch.

Bootstrap owns only `/app-api/bootstrap/**`, target health endpoints, and its generated target document. Later feature children implement complete target routes and `/api/v1` operations on port 4100, but those routes remain noncanonical until final cutover. Vue builds with `/app-assets/` and ASP.NET maps API/health routes before the SPA fallback.

The temporary bootstrap principal exists only in explicit Development/E2E configuration. `establish-dotnet-identity` replaces it directly with ASP.NET cookie authentication, the target account flows, and OpenIddict. Because no hosted or external client population exists, target identity uses forced local reauthentication and explicit local client re-registration instead of a Phoenix compatibility bridge.

At final cutover the owner stops Phoenix, verifies the fresh canonical backup, applies the reviewed target adoption/migrations once, starts the exact target image on the default local port, reauthenticates, and runs the complete local smoke suite. Until then Phoenix is reference behavior, not a component inside the target architecture.

### 6. PostgreSQL adoption without a dual-writer migration

The preserved canonical PostgreSQL 16 product schema and data remain Phoenix-owned until final cutover. Bootstrap keeps `grimoire_platform` and its verification metadata in the separate target database; its legacy connection inspects required objects and renders the representative catalog path in read-only transactions. Product-write feature children use disposable target/test databases or a deliberate local clone; they do not switch canonical writers one feature at a time.

Bootstrap fingerprints only the tables, columns, types, constraints, and indexes needed by the current slice. It does not gate the three-table read probe on Ecto migration history or unrelated legacy objects. Each later feature expands the semantic manifest only for the objects it adopts. Raw `pg_dump` text, planner statistics, row counts, migration ledgers, and extension patch versions are not schema fingerprints.

The bootstrap migration role creates only target-owned `grimoire_platform` objects in the target database. The separate legacy connection requests read-only transactions, and application save guards plus database-negative tests make the boundary executable. A required-shape mismatch disables catalog access without changing either database beyond ordinary target diagnostic state.

Target feature migrations are developed against disposable state and remain additive until the final cutover plan proves otherwise. One fresh canonical `pg_dump -Fc` plus scratch restore is required before the first canonical product write or destructive target migration at final cutover, not before every implementation slice. The recent verified signing backup remains sufficient for this platform-only marker/read change. Sanitized before/after counts and sorted-key digests cover only tables a child can affect.

Catalog import later uses streaming, binary COPY/staging, set-based upserts, bounded memory, and explicit transactions rather than tracked per-row EF insertion.

### 7. Target-only vertical slices and local recovery

Each feature child implements the complete target behavior on the target origin and isolated target/test data. Phoenix remains the behavioral reference and canonical-data owner; there is no coexistence routing matrix or target feature switch. Differential tests compare normalized outputs and invariant behavior offline where useful, but the normative main OpenSpec specs remain the acceptance authority.

| Boundary | Required implementation evidence before final cutover |
| --- | --- |
| Read-only feature | fixtures plus representative read-only comparison against canonical data |
| Write feature | isolated PostgreSQL integration and browser/API proof with before/after invariant checks |
| Catalog ingestion or scheduler | isolated full operation, failure injection, idempotency, retry/recovery, and one active target scheduler |
| Pure rules kernel | ported behavior tests, seeded determinism and redaction properties, pinned format vectors, and explicit unsupported behavior |
| Playtest session | exactly one local target web process; restart loss accepted for ephemeral sessions; the Compose topology test fails on more than one `target-web` instance; restart loss is proven in process and against the container; a browser reload resumes a live session from a Session Storage handle (Repository Owner, 2026-11-21) |

During implementation, rollback means reverting the target commit or resetting the disposable target database. The canonical database is not rewritten for each child. Final cutover has one reviewed command sequence and one fresh restore-tested backup; before secret purge that backup can restore the local Phoenix state if the owner abandons the target. This is local recovery, not production traffic management.

### 8. Direct target identity and forced local reauthentication

`establish-dotnet-identity` implements ASP.NET cookie authentication, account flows, upstream OIDC relying-party behavior, authorization policies, and OpenIddict directly on target state. It preserves stable user identifiers, ownership, issuer/subject linking, and the rule that identities are never auto-merged by email alone. Existing bcrypt hashes are verified safely and rehashed to the target policy on successful login; passwordless/null-hash users remain non-password-authenticatable.

Phoenix cookies, session rows, magic/email/link tokens, Boruta access/refresh tokens, authorization codes, client secrets, and signing keys are not copied, introspected, or honored by the target. Local clients are explicitly re-registered, and the owner accepts forced reauthentication. The target child proves its own login, logout, recovery, linking, authorization, discovery, JWKS, authorization-code/S256, refresh rotation, revocation, introspection, and UserInfo requirements without making Phoenix a dependency.

Target Data Protection and OpenIddict credentials need only survive normal local container restarts. They use a target-owned PostgreSQL table or Git-ignored mounted local material with least-privilege access; no cloud secret system or cross-runtime key ring is introduced. The archived signing remediation remains valid history and current Phoenix state, but its four accepted local-only P2 gaps are not target requirements.

At final cutover Phoenix is stopped first, legacy artifacts become invalid because only target endpoints remain, and the owner signs in again. Evidence needs one representative old Phoenix browser artifact and bearer token to fail plus new target login/token success; exhaustive negative testing of every obsolete local token family is unnecessary. `purge-legacy-auth-secrets` later removes approved legacy tables/copies after the local rollback window.

### 9. Server-authoritative ephemeral playtests

Playtests remain server-authoritative and ephemeral. An opaque owner-scoped session returns only the viewer projection/legal-action set. Commands include action/input/target IDs, state hash/version, and idempotency key. Hidden zones and AI-only state never serialize.

This program supports exactly one local web process and accepts loss of ephemeral playtests on restart. Any future multi-instance deployment requires a separate state-store/topology OpenSpec change. Redis/database persistence/SignalR is not assumed.

### 10. Durable jobs preserve atomic intent

The Repository Owner chose Quartz.NET 4.7 with its PostgreSQL ADO.NET store on 2026-11-18, after the `migrate-catalog-ingestion-operations` entry evaluation compared Hangfire PostgreSQL, Quartz, and an app-owned job table. Hangfire PostgreSQL, the earlier leading candidate, was rejected: atomic intent would need an ambient transaction scope over a shared data source, and its storage package is LGPL, compiled against Npgsql 6, and carries an open concurrency regression. Quartz's entry spike passed on 2026-11-18 (.NET 11/PostgreSQL 16 support, transaction enlistment, web-only enqueue, worker-only execution, kill and shutdown recovery, and UTC misfire behavior); Retries, timeouts, cancellation, uniqueness, stale recovery, and logical single schedule ownership were then proven by that child's in-process failure-injection suite on 2026-11-20, which closed G7. An app-owned job record carries the operator-visible job state beside Quartz, so the app-owned job table alone is the fallback.

Business state and durable work intent commit in one PostgreSQL transaction. Either the scheduler enlistment uses that transaction or an app-owned pending-operation row plus idempotent dispatcher/reconciler closes the crash gap. Failure injection between commit and enqueue must recover without loss/duplication. Payloads are small/versioned, handlers idempotent, and delivery is at least once.

### 11. Current-state documentation and OpenSpec sync

| Information | Canonical owner |
| --- | --- |
| Normative current behavior | `openspec/specs/**` |
| Active scope/design/tasks | `openspec/changes/**` |
| Public wire syntax | generated OpenAPI within main behavioral requirements |
| Implemented architecture/current local topology | current architecture docs and explicit Phoenix-reference/target/current status |
| Local development/testing | `docs/development/**` |
| Operations/recovery | `docs/operations/**` |
| Accepted costly rationale | `docs/decisions/**` |
| Raw/structured history | Git / authentic OpenSpec archives |

README becomes a concise product/quick-start/index. No `docs/archive` is created. An ADR records accepted direction, not deployment. Active deltas and current docs update in the implementation slice; main specs update only through normal `openspec archive` sync or an explicit correction change. A design-declared transient/spike change uses `openspec archive <change> --skip-specs`; in both modes the archive move and any generated main-spec mutation are committed together after task completion, validation, and review.

The final legacy deletion is isolated and requires section-level disposition, synced baseline specs, approved child homes for retained pending intent, accepted durable decisions, no inbound references, replacement links, strict OpenSpec/docs validation, and applicable current-runtime tests.

## Legacy Artifact Traceability and Disposition

Observed legacy source state is commit `a59e649` (2026-06-05) unless stated otherwise. Exact baseline requirement titles are contracts for `baseline-grimoire-current-capabilities`.

| Legacy source/section | Fact or intent state | Exact baseline requirement / later owner | Current evidence and acceptance proof | Final disposition and removal gate |
| --- | --- | --- | --- | --- |
| Full catalog `Summary`, `Scope`, selection Decision Log, M1/M1.S1 | implemented fact plus durable `default_cards` decision | `catalog-management / Full Default-Cards Dataset Selection` → ingestion child | dataset/seed/import code and all-valid-row, supplemental-only, ranking-only fixtures | retain verified selection; no historical count; delete after baseline sync |
| Full catalog M1.S1 provenance/readiness task and `catalog_imports.selection` decision | implemented fact | `catalog-management / Selection-Provenance And Commander Catalog Readiness` → ingestion and playtest children | migration/schema, readiness function, old/missing-selection and Commander blocker tests | retain cross-capability readiness; delete after baseline sync |
| Full catalog M2/M2.S1 and smart-signal decision | implemented fact | `analytics-and-operations / Full-Catalog Refresh Across Every Operator Seam` → ingestion child | worker, signals, admin/API/LiveView/CLI code and operation tests | require CLI/worker/admin and released-set/bulk-metadata parity; delete after sync |
| Full catalog M3/M3.S1 | implemented fact; counts/timestamps are historical | `catalog-management / Reproducible Local Catalog Seed` → bootstrap and ingestion children | seed/sets/symbology/manifest, bootstrap commands, digest tests | retain reproducibility, not 2026 counts; delete after sync |
| Deck import `Format Compatibility Matrix`, `Scope`, M1, text-first/CSV/DEK decisions | implemented fact plus bounded first-slice decision | `deck-management-and-import / Bounded Text Decklist Grammar And Explicit Unsupported Formats` → deck child | parser/tests for headers/adornments, UTF-8/BOM/CRLF, size limits, CSV/DEK rejection | retain supported grammar and explicit current rejection; delete after sync |
| Deck import M1 exact/batch resolver and exact-hint decision | implemented fact | `deck-management-and-import / Exact Local Catalog Resolution Without Fuzzy Guessing` → deck child | resolver/tests for set+collector, face/name, ambiguity, duplicate prints, special-card exclusion, unavailable catalog | retain exact cardinality and warning/error outcomes; delete after fixtures sync |
| Deck import M2 preview task | implemented fact | `deck-management-and-import / Non-Mutating Complete Import Preview` → deck child | `Decks.preview_import/3`, source/content fingerprints, issue/mutation summaries, ownership/non-mutation tests | retain complete blocking preview; delete after sync |
| Deck import `Apply Mode Deletion Matrix`, M2 apply task, fingerprint/mode decisions | implemented data-loss safety invariant with a bounded concurrency limitation | `deck-management-and-import / Transactional Stale-Safe Bulk Apply Modes` → deck child | `merge_add`, `replace_touched_sections`, `replace_all`, commander separation, abort/transaction tests, and sequential stale-fingerprint coverage | retain verified zone deletion/count, transaction, and sequential-fingerprint behavior; assign cross-table concurrency hardening to `migrate-decks-and-import`; plan matrix ceases authority after sync |
| Deck import M3/M3.S1 and Public/Interface Changes | implemented browser fact | `deck-management-and-import / Authenticated Paste And File Bulk-Edit Workflow` → deck child | LiveView/panel and paste/upload/preview/apply/reset/error tests | retain stack-neutral journey; current lack of public API is not a permanent prohibition |
| Deck import Out of Scope/Open Questions/M4 future CSV/DEK/URL/exact-print/tag work | intent only | no active requirement or child | implementation absence plus explicit unsupported-format tests | **intentionally deferred; no active work**; future proposal required |
| Deck playtester V1 Scope, Resolved Questions, same-rules/no-approximation decisions, M2 readiness | implemented fact | `commander-playtesting / Four-Seat Same-Rules Readiness-Gated Table` → playtest child | readiness modules/tests for one human, three distinct accessible decks, construction/catalog/rules/banlist/capability blockers | retain exact blocker semantics without claiming universal card support |
| Deck playtester M1 and conformance-ledger gameplay rows | implemented partial foundation | `mtg-rules-capabilities / Safe Current-Legal-Action Application And Deterministic Gameplay Foundation` → rules child | legal-action, phase/priority, payment, stack, tax, targets, combat, replay tests | retain exact supported semantics and blockers; no full-rules claim |
| Deck playtester M2.S1-M2.S3 | implemented fact | `commander-playtesting / Deterministic Four-Deck Snapshot Adapter And Readiness Report` → playtest child | pure adapter/coverage/readiness modules and deterministic fingerprint/blocker tests | retain pure snapshot and all-deck readiness contract; delete after sync |
| Deck playtester M3.S1-M3.S4 and render-safe read-model decision | implemented fact | `commander-playtesting / Ephemeral Viewer-Scoped Session With Deterministic Legal-Action AI` → playtest child | session/state/log/AI tests for stale state, redaction, tie-breaking, budget stops, replay | retain server authority and hidden-state boundary; delete after sync |
| Deck playtester M4.S1-M4.S4 | implemented fact with bounded evidence | `commander-playtesting / Authenticated Browser Playtester And Mutation Invalidation` → playtest child | panel and server-rendered integration tests for selection, blockers, actions/targets, public opponents, reload/invalidation; no independent real-browser proof | retain only stack-neutral authenticated journey and secrecy behavior supported by deterministic evidence; responsive viewport behavior awaits the UI migration child's browser evidence |
| Deck playtester Deferred Follow-Up Scope/M6 | intent only | no active requirement or child | absence of saved sessions, replay browser, public simulation API, remote humans, advanced AI, approximation, variable seats | **intentionally deferred; no active work**; future proposal required |
| MTG rules `Source Policy` | implemented fact plus durable legal/provenance decision | `mtg-rules-capabilities / Versioned Rules And Banlist Provenance Without Verbatim Redistribution` → rules child keeps the pure structure parser; the banlist read side (table shape, `SELECT` grant, and reader) → `migrate-decks-and-import`; the banlist `INSERT` grant (on the rules-shape step, order 900), writers, ingestion, and operator commands and the whole ruleset persistence half → `migrate-commander-playtesting` (Repository Owner decision, 2026-11-20) | parser/schema/snapshots and digest/source/failure/local/URL tests | retain provenance/no-verbatim policy and concise ADR; dated source URL is historical |
| MTG rules `Public Interfaces And Data Contracts`, M2/M4-M9, engine/scenario validation rows | implemented fact | `mtg-rules-capabilities / Pure Snapshot-Bound Deterministic Kernel Contracts` → rules child | current rules modules/tests for immutable snapshots, viewer projections, action/state hashes, replay provenance | retain stack-neutral contract and purity; verify names against code before sync |
| MTG rules commander storage/construction interface and M3 | implemented fact | `deck-management-and-import / Commander Construction, Command-Zone Separation, And Banlist Readiness` → deck child | commander storage, validation/report/context, deck/LiveView tests | retain ownership/count/partner/banlist semantics; delete after sync |
| MTG rules Out of Scope, Validation Matrix, Conformance Ledger, explicit-unsupported assumption | implemented partial-conformance boundary; ledger statuses are not authority | `mtg-rules-capabilities / Explicit Partial Conformance And Unsupported Behavior` → rules child | capability/readiness/unsupported tests and regenerated vectors | retain supported/unsupported behavior without importing stale pending rows or claiming completeness |
| Commander coverage M1 and selected-deck baseline Scope/Summary/groups/order | implemented inventory; committed counts/IDs are stale | `mtg-rules-capabilities / Regeneratable Deterministic Capability Coverage Inventory` → rules child keeps the classifier, requirement records, and grouping; both coverage command modes → `migrate-commander-playtesting` (2026-11-20) | classifier/requirement/coverage task/tests and regenerated manifest | retain generator/digest; no local UUID or 338/243 count is normative |
| Commander coverage M2.S1-M2.S2 and reusable-provider decision | implemented fact | `mtg-rules-capabilities / Validated Composable Capability Providers` → rules child | provider/registry/bundle and positive/negative/conflict/partial-text tests | retain deterministic order/conflicts/unsupported reasons; delete after sync |
| Commander completed M3.S0-M3.S4, M4.S1-M4.S2, landed parts of M4.S3, and M4.S4.T1-T29 | fact only where code/tests exist; status/checkpoints are not proof | `mtg-rules-capabilities / Verified Typed Primitives And Authored Provider Coverage` → rules child | current registry/providers plus fresh rules/capability/playtest/UI tests and generated coverage | retain verified behaviors, not card-by-card chronology; do not claim selected decks unblocked |
| Commander pending M3.S5-M3.S7, unfinished M4.S3, M4.S4.T30, M4.S5, M5, M6 | intent only; T30 implementation explicitly not started | no migration-parity requirement; possible future `expand-commander-capability-coverage` after C# port | absent `sacrifice_outlets.ex`, pending status, current unsupported coverage | **intentionally deferred; no active work**; do not auto-create tasks/specs |
| Catalog roadmap Current Stance, Phase 1, Implementation Principles | partly implemented current behavior plus durable direction | `catalog-management / Scryfall-Current Normalized Source Boundary` → catalog children; source ADR → docs child | adapters/provenance/normalized model and source-agnostic API/browser/missing-image tests | retain Scryfall-current, neutrality, and licensing rationale; delete roadmap after sync/ADR |
| Catalog roadmap Phase 2 | mixed implemented provenance/normalization and directional provider-role split | `catalog-management / Provider Provenance And Image-Independent Product Readiness` only where verified → catalog children | provider fields, pricing/image absence tests, dependency inspection | split fact from intent; unimplemented role split is ADR consequence, not active work |
| Catalog roadmap Phases 3-5 and `Why this roadmap` | conditional strategy only | ADR `Catalog Source Reassessment Trigger`; no active MTGJSON/Gatherer requirement | current licensing/source review and owner decision | retain commercialization/legal/written-permission trigger; future source change needs new proposal |
| `.artifacts/browser/2026-04-02T14-27-26-618Z-session/t03-browser-timeline.json` | unreferenced raw evidence | none | inbound-reference scan | delete in isolated cleanup commit; Git retains history |
| `.gitignore:44-51` `.planning`/`.gsd`/`.bg-shell` entries | vestigial absent-tool configuration | governance child | path/forbidden-pattern scan | remove with governance cutover |
| deleted `.planning/**` and recognition planning at historical commits | deliberately removed history | none | commits `c5fbafa` and `8f4e243` | do not resurrect or fabricate archives |

README, `docs/architecture.md`, and `AGENTS.md` remain and are rewritten under their target authority rather than deleted.

## Compatibility Surface Disposition

| Surface | Current evidence/meaning | Target requirement and owner | Compatibility window / removal gate |
| --- | --- | --- | --- |
| `/users/register` redirect | browser compatibility route | identity/access baseline; target identity child | implement directly in the target or explicitly deprecate through a later versioned requirement change |
| Phoenix `/assets`, `/fonts`, `/images`, `/favicon.ico`, `/robots.txt`, `/live/websocket`, `/live/longpoll` | Phoenix-only runtime surfaces | platform baseline; retirement child | remain on the Phoenix reference origin only; no target proxy; remove with Phoenix after target workflow evidence |
| public `/api/openapi` document | current generated external contract | public API baseline; feature children | Phoenix and target publish their own documents during development; the target document becomes canonical only at final cutover |
| Phoenix authorization continuation and login cookie | current Phoenix ceremony artifacts | identity/access baseline; target identity child | do not copy or bridge; target implements its own ceremonies and final cutover forces local reauthentication |
| persisted `analytics_access` | superseded by authoritative `product_tier` | analytics baseline; `migrate-analytics` | preserve canonical data until final cutover; contract target cleanup explicitly rather than inheriting the stale column. OD-1 (Repository Owner, 2026-11-21): drop `users.analytics_access`. Identity manifest v2 omits it. The identity shape step upgrades any version 1 shape it meets in the same transaction that verifies or stamps the marker: developer and test databases at their next `migrate`, and the canonical database once, during its first adoption run at cutover, after the fresh restore-tested backup. No rollback window or interim compatibility is kept. |
| `Action.input_keys` atom/string behavior | legacy internal/serialized action compatibility | rules baseline; `port-mtg-rules-kernel` | preserve string JSON/replay contract. Disposition (`port-mtg-rules-kernel` design Decision 6, revised 2026-11-23): caller arguments are string keys only, in an ordered pair list, and no internal atom form exists |
| grouped collection `quantity` alias | documented `/api/v1` compatibility | public API/collection baseline; `migrate-collection` | preserve for v1 until separately versioned deprecation |
| unknown-finish/manual collection repair | protects legacy physical-copy data | collection baseline; `migrate-collection` | preserve/migrate with data reconciliation; remove only after zero applicable rows and approved behavior change |
| admin/analytics recovery Mix tasks | current recovery/operator seams | operations/analytics baseline; relevant child | replace with tested .NET CLI/admin diagnostics and recovery commands before Mix removal; `pnpm target:grant-analytics` replaces `mix users.grant_analytics` (`migrate-analytics`, 2026-11-21) |
| full/default catalog selection/readiness | current catalog startup and playtest gate | catalog and playtest baseline | preserve until equivalent target evidence exists |
| bcrypt/password controller surface | potentially latent login compatibility | enduring legacy credential requirement; `establish-dotnet-identity` | inventory hash usage; keep the target composite verifier until a later sunset change and recovery proof |
| browser sessions/login/email-change/link tokens | distinct TTL/replay contexts | identity/access baseline; `establish-dotnet-identity` | do not bridge; target implements required current ceremonies and final cutover forces reauthentication/reissue |
| Boruta raw token/client/key tables | active Phoenix provider and rollback material, also secrets | identity/security requirement; target identity and purge children | target does not import them; restrict until the local rollback window closes, then revoke/purge with retained-copy disposition |
| Oban IDs/audit links | business audit history | operations baseline; ingestion/operations child | retain historical IDs; introduce neutral target job ID without rewriting history |

Any newly discovered compatibility seam blocks legacy deletion until it is added here or handled through an explicit correction change. A symbol named “legacy” is not presumed removable.

## Transition Plan and Program Gates

### Gate 0: Approval, local characterization, and thresholds

Order is fixed: approved G1 and completed umbrella rereview → OpenSpec governance plus non-mutating local characterization → only the decisions required by the next dependent child → dependent child approval. Governance is the sole child allowed to create/apply while Task 1.2 remains open; every baseline, runtime, data, or credential child waits for its stated characterization gates. Characterization covers local data, clients, keys, tokens, mail, routes, schema, jobs, OIDC, browser flows, synthetic performance, and compatibility surfaces. The Compose database and any separately configured local database are compared before selecting canonical state.

Recovery evidence is store-specific: every data-bearing PostgreSQL database uses `pg_dump -Fc`, scratch restoration, sanitized count/digest comparison, and deterministic role/grant bootstrap because logical dumps omit cluster globals; catalog caches and deps/build volumes are disposable only after clean rebuild proof; file/key stores require checksum plus copy/restore proof. Later evidence-dependent G7/G9/G10/G11 rows remain open with named owners, defaults, and triggers until their stated child gate. G8 is already fixed to one local web process.

#### Gate-0 characterization closeout (2026-07-20)

Gate-0 evidence was gathered without mutating the canonical database. Mutating API and browser probes ran only against scratch restores. Temporary dumps, databases, containers, credentials, file copies, and cache-rebuild volumes are destroyed after independent review; no secret-bearing evidence enters Git.

| Dimension | Reproducible evidence | Disposition |
| --- | --- | --- |
| Local stores and canonical selection | The mapped Compose PostgreSQL 16.13 cluster is the only reachable Grimoire server. `grimoire_dev` is canonical at 1,691,884,567 logical bytes. It contains 2 users, both administrators, one free and one premium; 37,539 Oracle cards; 114,370 prints; 298 collection rows; 4 decks, 354 entries, and 4 commanders; 8 historical Oban jobs; and no external identities. `grimoire_test` is a 12,205,079-byte empty test store. Unrelated Platform/VMS databases in the shared developer cluster were explicitly excluded and untouched. | Canonical `grimoire_dev` is durable. `grimoire_test` is reproducibly disposable. No separately configured Grimoire database was found. |
| One-snapshot data and anomaly proof | A read-only exported snapshot at WAL LSN `2/F54F43D0` fed both the custom-format dump and `gate0-v1-jsonb-sha256` sanitized state digests. The 106,790,056-byte mode-`0600` dump has SHA-256 `31b7d4e17239e893d15f33086a73fd3b04acc25a83c7ec7fdea147f68ad82edc`. Source and fresh-cluster state hashes match at `252cf6e7bddf037515cffdaf3da8faa3b227f7506d09a04cca0e61f336dd75be`. Duplicate case-folded emails, duplicate external issuer/subjects, collection-user or catalog-print orphans, and nonpositive quantities are all zero. | G2 preservation evidence is complete. The dump contains identity secrets and is temporary recovery evidence, not a retained repository artifact. |
| Fresh-cluster recovery fidelity | The snapshot restored with `--exit-on-error --single-transaction` into an otherwise fresh PostgreSQL 16.13 container after deterministic creation of a UTF-8, `en_US.utf8` database owned by the sole custom role, `postgres`. Normalized database/role/membership/schema/object/column/constraint/index/default-ACL/extension/sequence/migration metadata matches at SHA-256 `b7a4edac826cda929fd3c41b8cfe42abb3c1235b1ea4081bd528394b32580885`; `citext`, `fuzzystrmatch`, `pg_trgm`, `pgcrypto`, and `plpgsql` versions/owners match; and the only sequence remains `12, is_called=true`. PostgreSQL re-rendered equivalent array casts, but the normalized definitions are identical. Health, JWKS, authenticated collection read, and an isolated no-op write all pass against the fresh restore. | Logical backup plus the explicit database/role bootstrap is the current recovery boundary. Same-cluster restore evidence alone is insufficient and is not used for closure. |
| Migration-ledger anomaly | Canonical and test databases have 42 applied versions through `20260602170000`; a clean checkout has 41 through the same head. The sole extra existing-state version is `20260402130000`, the historical recognition-retention create migration deleted when tracked migration `20260601120000` became the clean-path drop/no-op boundary. Clean and restored terminal schemas match semantically. | Retain this as historical characterization for final cutover planning. The bootstrap read probe validates only required current shapes and does not couple the target to Ecto ledger history. |
| Rebuildable and retained caches | Empty dependency/build volumes reconstructed all 170 application modules and assets from locked inputs; an independently empty catalog build path also compiled. An empty catalog cache plus clean database bootstrapped 37,474 Oracle cards and 114,166 prints from the committed seed. Present named caches are `build`, `deps`, and `catalog-build`; declared `catalog-sync-build`, `e2e-node-modules`, and `pnpm-store` volumes are absent. The sync build is the same locked Mix build class proven by the empty alternate build path; Node modules and the pnpm store reconstruct from the pinned package manager and frozen lockfile in an isolated clean directory. The roughly 4 GB host Scryfall cache contains eight historical bulk snapshots whose exact bytes may no longer be downloadable, so it remains retained but non-authoritative. A no-cache Dockerfile attempt was not counted because registry metadata timed out before source build began. | All declared build/dependency/Node stores are disposable or absent with a clean reconstruction path. Historical download cache is retained until the documentation-curation child records its final disposition; database recovery never depends on it. Clean-image proof remains owned by the bootstrap/retirement children. |
| File, key, and ignored stores | No PEM/PFX/JWK key file exists in the Grimoire repository, configured mounts, or discovered runtime stores outside PostgreSQL. The 512-byte ignored environment file and the 97,269-byte collection export each passed checksum-equivalent copy/restore through mode-`0600` copies. The source environment file is mode `0644` and contains one unreferenced third-party API-key variable; it is neither a Grimoire capability nor migration input and requires local owner removal rather than copying. The collection export has no import path and is supplementary personal evidence, not recovery. Roughly 13 GB of ignored retired recognition artifacts and an empty orphan recognition volume are non-runtime legacy evidence, not blanket-delete candidates before curation. OAuth keys/tokens are covered by the secret-bearing database restore. | File stores are inventoried and preserved without publishing contents. G11 owns eventual secret-copy/dump disposition; documentation curation owns isolated vestigial-artifact decisions. |
| Identity, mail, and jobs | Canonical state has one seeded public Swagger PKCE client, seven scopes, no OAuth token rows, 5 login and 11 session token rows, no external identities, and a 1024-bit RSA signing key. The dev mailbox is process-memory only; token hashes remain in PostgreSQL. Oban runs in the Phoenix web process with distinct `catalog_refresh`, `catalog_signal`, and `pricing_refresh` queues/cron. Canonical history was 6 completed plus 2 discarded jobs, and the configured seven-day pruner removed all eight after scratch application startup while linked business audit rows remain. The unprovisioned Keycloak sidecar has no volume or realm/client bootstrap and Compose does not forward interop provider settings, so it is discovery-only and disposable. | G3 remains blocking for immediate post-baseline signing remediation. Current mail loss, token durability, seven-day job-row history, durable business audit rows, and discovery-only Keycloak are baseline facts, not target recommendations. |
| HTTP and generated contract | Within the intended public REST comparison scope—`GET /api/health` plus `/api/v1/**`—runtime and generated OpenAPI have one path/method difference: runtime-only `PUT /api/v1/cards/{id}`. Authenticated black-box probes prove `PUT` and documented `PATCH` both return `200` through the same partial-merge action; unauthenticated calls both return the same `401`. Existing tests cover only `PATCH`. The shared documented write schema also misstates runtime: create defaults omitted `condition` to `near_mint`, requires `catalog_print_id` for MTG or `name` for non-MTG, and requires `quantity` plus `finish`; updates permit every field to be omitted subject to validation of the resulting state. Browser, docs, OAuth/OIDC, LiveView, and development routes are deliberately outside this REST document. | G5's compatibility decision closes by preserving both verbs as partial merges. Implementation acceptance remains open until normalized target OpenAPI parity, unique documented PUT/PATCH operations, split create/update schemas, minimal-body omitted-field preservation, create-default/conditional-identity behavior, and matching `200`/`401`/missing-scope `403`/owner-scoped `404`/invalid-state `422` envelopes are fixture-tested before target collection acceptance. Removing or changing either verb later requires its own OpenSpec API change. |
| Client and automation set | Database, environment, repository, Swagger, and test inspection found only the seeded Swagger client; no access tokens, manual client rows, active external provider, tracked personal automation, hosted consumer, or external compatibility population exists. This agrees with the owner-confirmed local-only hobby scope. | G6 closes for the current set: preserve the documented provider capability and explicitly re-register the local Swagger client in the target; no migration-only bridge clients are needed. |
| Browser behavior | The repository has 18 Chromium/one-worker Playwright tests. Against the fresh restore, a six-test representative run passed stylesheet, Swagger, theme, and sticky-header journeys but exposed two stale assertions: current home copy differs, and current pack-add remains in catalog detail rather than navigating to `/cards/new`. Catalog probes passed browse/filter/detail foundations, then exposed exact-dataset assumptions such as expecting one Lightning Bolt result when canonical state correctly returns two. No server crash or unexpected HTTP error occurred. Static route/controller/LiveView inspection plus the 777-test ExUnit inventory characterizes authenticated settings, admin/jobs, deck/import/playtest, logout/session, OAuth authorization, and external-OIDC boundaries, but Gate-0 did not claim real-browser proof for them. | Runtime behavior and current data outrank stale assertions. Before baseline sync, the baseline child must mark those high-risk journeys as verified through deterministic current-behavior fixtures or explicitly non-normative; later UI children replace brittle exact-dataset/copy/navigation claims. |
| Equal-resource synthetic performance | Current source ran against the fresh restore with both app and database limited to 2 CPUs, 2 GiB RAM/no swap, and 256 PIDs. With warm cache, concurrency 5, 10 warmups, and three independent 50-request catalog-page repetitions, all responses were 274,249 bytes with zero failures: 1.05–1.06 requests/s, p50 4.620–4.695 seconds, and p95 4.902–5.093 seconds. Three 200-request health controls produced 7,384–7,904 requests/s, p50 below 1 ms, and p95 1–2 ms. Critical count and first-page plans took 497 ms and 948 ms respectively; the app peaked at 338,767,872 bytes. The exact non-secret replay metadata and all results are retained in `fixtures/gate0-performance-manifest.json`. | These are local synthetic dev-runtime results, not production claims or the final framework comparison. The Vue spike must create twin restores from one contemporaneous snapshot and rerun Phoenix plus the candidate release-mode target with the retained workload, resource, repetition, percentile, plan, and zero-error contract. |

The current Compose configuration publishes web, PostgreSQL, and development Keycloak ports beyond loopback while using local default credentials and an unauthenticated dev mailbox. The approved program therefore relies on a trusted-machine/firewall boundary today; target local Compose must bind sensitive development services deliberately and must not represent this as hosted security.

### Gate 1: Baseline, security, governance, and docs

- Establish and archive OpenSpec governance before any runtime implementation child merges.
- Finish section-level legacy mapping before baseline sync.
- Create/verify/sync/archive current product specs.
- Audit and eliminate current insecure key generation before further provider-dependent local use.
- Curate current docs, accepted decisions, honest Phoenix-reference/target/current status, and isolated legacy deletion after baseline.

### Gate 2: Vue decision and target substrate

- Treat the completed 3-0 Vue research vote and 2026-07-21 owner decision as the frontend selection gate.
- Bootstrap the direct .NET/EF/Vue target, target-only OpenAPI, local image/Compose roles, CI, health, diagnostics, and the bounded real-data catalog proof on port 4100.
- Prove clean target boot, explicit read-only canonical adoption, same-origin target delivery, direct refresh, accessibility, and bundle budgets without Phoenix proxy/session/token integration.

### Gate 3: Target identity and feature slices

- Establish direct target identity after bootstrap; use forced local reauthentication and no Phoenix compatibility adapter.
- Implement each domain's target UI and `/api/v1` resources against isolated target/test data while canonical data remains Phoenix-owned.
- Use normative specs, deterministic fixtures, representative read-only canonical comparisons, and focused local performance checks; do not switch routes per feature.
- Port rules independently; playtesting waits for both deck and rules children.

### Gate 4: One local cutover and Phoenix retirement

- Complete and archive target identity plus every application feature before changing the canonical runtime.
- Stop Phoenix, create and scratch-restore one fresh canonical backup, apply reviewed target adoption/migrations, start the exact target image on the default local port, and force owner reauthentication.
- Run full browser/API/data/OIDC smoke, prove one representative old Phoenix artifact fails and new target login/token succeeds, update current docs, and remove Phoenix runtime/tooling in the same bounded retirement child.
- Before the later secret purge, rollback may restore the fresh local backup and matching Phoenix revision if the owner abandons the target; no cross-runtime compatibility is promised.

### Gate 5: Legacy secret purge and closeout

- After the owner-approved local rollback window, create and restore-test a target-state successor backup, retire approved Phoenix/Boruta secret copies, purge obsolete auth secrets/tables, and verify the current target still authenticates and restores.
- Complete current-state documentation, strict OpenSpec validation, broad review, and umbrella archive without retaining a bespoke roadmap.

## Validation and Performance Evidence

Every child records exact validation commands and selects evidence proportionate to its risks. Available evidence classes are strict OpenSpec, current Phoenix reference behavior, PostgreSQL adoption, backend/unit/rules/integration, frontend/type/component/build, API/OIDC contracts, local image, browser/a11y, jobs/diagnostics, data invariants, local recovery, and focused synthetic performance. A child does not run an evidence class unrelated to its scope.

Performance-sensitive catalog search, import, rules, and playtesting children record a reproducible local dataset, resource shape, request/workload, repetitions, outcome, and critical query plans or memory where relevant. Bootstrap needs only bundle budgets and a release-mode browser smoke. All results are local development evidence, not RUM or production SLOs. Correctness runs allow zero unexpected errors.

Diagnostic gates follow the dependency they measure: readiness/schema mismatch and structured HTTP error/latency logs precede the first target route; target authentication diagnostics precede authenticated target features; queue age/failure visibility, retry/reconcile commands, and stale-operation coverage precede target operations acceptance. Health checks, local troubleshooting/recovery commands, and failure-visible UI/log evidence are required; an alerting/paging backend is not.

Each performance-sensitive child proposes a small acceptance budget tied to the workflow it implements. Phoenix measurements are diagnostic context, not a requirement to preserve framework-specific latency within a fixed percentage. The Vue bootstrap budgets are in Decision 4.

## Risks / Trade-offs

- **Divergent or accidentally deleted local databases/volumes** → keep target volumes distinctly named, require explicit canonical adoption, and prove a fresh custom-format restore before the final product-data cutover.
- **A local dump becomes stale during a long rewrite** → keep canonical data Phoenix-owned and take one fresh scratch-restored backup immediately before the only canonical cutover.
- **Unknown retained local state** → newly discovered canonical product state blocks only the final cutover until disposition; isolated target implementation continues.
- **Legacy identity work consumes rewrite time** → Phoenix is frozen after the archived signing remediation; target identity is implemented directly and old sessions/tokens are not bridged.
- **Shared-database drift or mixed writes** → bootstrap canonical access is read-only; feature writes use isolated target data; one reviewed final cutover changes the canonical writer.
- **Final cutover regresses locally** → use the exact validated image, one fresh restore-tested backup, a short owner-run smoke, and retain the matching Phoenix revision only until the local rollback window closes.
- **Rules compile but differ** → isolated child, ported behavior tests, and seeded determinism properties, not translation confidence.
- **Catalog import overwhelms EF** → COPY/staging/set operations and full-seed benchmark.
- **Durable job crash gap** → atomic intent plus failure-injected reconciler proof.
- **Vue simplicity becomes state sprawl** → strict state ownership, bundle budgets, executable bootstrap proof, and feature-level review.
- **Single-maintainer fatigue** → thin umbrella, bounded children, parallel disjoint lanes, and periodic coherent commits.
- **Docs lie or duplicate** → explicit Phoenix-reference/target/current status, sync-only main specs, and accepted-but-not-current ADR policy.

## Decision and Approval Register

This register is the only umbrella approval ledger; child changes link to the applicable row.

| ID | Decision/gate | Default | Accountable approver / reviewer | Required evidence | Blocks | State / approval date |
| --- | --- | --- | --- | --- | --- | --- |
| G1 | Move beyond planning in the local-only program | local characterization and bounded child apply; no remote deployment authority | Repository Owner; broad review | strict artifacts, no-material-feedback closeout, and recorded scope | child apply; runtime/data/credential changes still require their own gates | **approved 2026-07-20** |
| G2 | Local state-store and preservation scope | every discovered data-bearing PostgreSQL store is non-disposable; caches/build stores require rebuild classification | Repository Owner; data reviewer | selected canonical target, inventory/counts/digests/anomalies, `pg_dump -Fc` scratch restore, deterministic role/grant bootstrap, file/key copy-restore, disposable-cache rebuild | baseline data assertions/bootstrap mutation | **closed 2026-07-20**; canonical source, one-snapshot fresh-cluster recovery, metadata/sequence fidelity, file copies, and cache classifications recorded above |
| G3 | Signing remediation | RSA target 3,072; min 2,048; insecure generator removed; only bounded localhost characterization before exit | Repository Owner; security reviewer | persisted-local/seed/registration modulus and conformance proof | target identity planning and ordinary Phoenix provider use | **closed 2026-07-21**; canonical RSA-3,072/RS512 state retained and further legacy hardening frozen with four owner-accepted local-only P2s |
| G4 | Frontend selection | Vue selected 3-0 | Repository Owner; frontend/architecture review | research record plus representative executable bootstrap validation | bootstrap/frontend slices | **closed 2026-07-21**; standalone code-spike child waived and validation folded into bootstrap; bootstrap keep verdict recorded 2026-11-13 (Decision 4) |
| G5 | `/api/v1` ambiguities/support | preserve characterized behavior; retain both generated PUT and documented PATCH card updates as partial merges | Repository Owner; API reviewer | normalized target OpenAPI parity; unique documented PUT/PATCH operations; minimal partial bodies preserving omitted fields; create defaults and conditional identity; matching `200`/`401`/`403`/`404`/`422` fixtures | collection target acceptance | **decision approved 2026-07-20**; **implementation accepted 2026-11-23** from `migrate-collection` evidence (its task 5.2): the public document has distinct `updateCardPatch` and `updateCardPut` over one update schema and a separate create schema (`PublicOpenApiDocumentTests.CollectionOperationsDeclareScopeBodyAndStatuses`); PATCH and PUT with only `notes` or an empty `card` keep every omitted field (`CollectionRoundTripSuite`); create defaults and the conditional MTG identity match Phoenix's casting (`CollectionRuleTests`, 77 oracle inputs); the `200`/`201`/`204`/`400`/`404`/`422` outcomes match Phoenix across a 423-step differential with 0 unsanctioned differences, the stricter outcomes being sanctioned (the Decision 11 rows the differential exercised; `409` and `503`, which it cannot reach, are proved by the transport tests); the `401` and `403` envelopes, which the differential does not exercise because every step carries a valid token, are proved on all six card routes with stub and real tokens (`CollectionIdorSuite.TheCardRoutesAnswerTheBearerPolicyEnvelopes`, `CollectionPublicBearerPostgreSqlTests`, `BearerPolicyTests`); the child design's Task 5.1 Verification Evidence has the scenario counts |
| G6 | First-party provider and client set | retain the documented local provider capability; current client set is only seeded Swagger; target re-registers local clients instead of bridging them | Repository Owner; security/product review | target grants/redirects/scopes and credential lifecycle plus forced-reauth/client-reset evidence | target identity child | **approved 2026-07-20 for the current set**; one seeded public client, zero access tokens, and no other local/tracked/hosted consumer found |
| G7 | Scheduler | Quartz.NET 4.7 PostgreSQL ADO.NET store with an app-owned job record; app-owned job table fallback | Repository Owner; operations reviewer | ingestion-child entry evaluation, acceptance matrix, and failure injection | operations child apply | **closed 2026-11-20**: chosen 2026-11-18 after the entry spike; the `migrate-catalog-ingestion-operations` in-process failure-injection suite (Decision 14 cases 1–21) passed on the integrated Slice 3 tree (that child's task 3.7) |
| G8 | Local playtest topology | exactly one local web process; ephemeral sessions are lost on restart | Repository Owner; operations/security review | confirmed local-only topology and explicit ephemeral-state contract | playtest child approval | **approved 2026-07-20**; future multi-instance use requires a new change |
| G9 | Final local cutover recovery | one fresh restore-tested canonical dump immediately before the only canonical writer/runtime switch | Repository Owner; data/operations reviewer | scratch restore, target migration rehearsal, exact-image restart, full browser/API/data smoke, zero unexpected errors | final cutover child | pending |
| G10 | Target identity readiness | direct target identity, forced local reauthentication, explicit client reset, no Phoenix artifact bridge | Repository Owner; security/data review | stable-user/password/linking proof, target cookie/OIDC conformance, representative old-artifact rejection, new login/token success | final cutover child | identity-side evidence recorded 2026-11-17 in the archived `establish-dotnet-identity` design (Slice 7 and Task 8.1 evidence: stable-user and password proof, cookie and provider conformance, Task 7.1 artifact rejection, Task 7.2 canonical inspection); pending the final cutover child's representative rejection against real artifacts and new login and token success |
| G11 | Local legacy-auth purge | purge child owns legacy snapshot disposition after rollback deadline and successor-backup proof | Repository Owner; security/data review | table/column/dump/volume/key-file/deadline/revocation queries, restore-tested target successor, post-purge restore test, retained-copy disposition | umbrella archive | pending |
| G12 | Target runtime line | .NET 11 SDK/runtime and ASP.NET Core 11; EF Core and Npgsql stay on 10.x until a stable Npgsql EF Core 11 provider ships | Repository Owner; .NET/data review | zero-warning build with NuGet audit, full target test suite including PostgreSQL integration, and EF model-drift check on the new line | further bootstrap slices | **decision approved 2026-11-13**; implementation accepted 2026-11-13 through bootstrap Task 3.8 (plan and implementation review recorded in that child's design); EF Core/Npgsql 11 follow-up is a separate bounded change opened when Npgsql EF Core 11.0.0 is stable |

## Review Closeout Summary

Independent discovery covered the current runtime, legacy plans, .NET, React/Vue/Angular, data/API/auth, delivery, and documentation. Material findings were incorporated across lifecycle/task authority, transient versus enduring specs, API and account ownership, identity rollback, weak-key recurrence, DDL/digest ownership, job atomicity, proxy/static/OpenAPI coexistence, traceability, compatibility surfaces, reproducible local performance/diagnostics, and documentation authority. After the owner clarified the local-only hobby scope, four independent lanes audited topology, Gate-0 evidence, production-only assumptions, and the first governance child. Four exact-diff reviewer lanes then completed fix-and-rereview loops covering broad OpenSpec semantics, data/recovery, identity/security, and execution sequencing.

| Final reviewer lane | Incorporated disposition | Status |
| --- | --- | --- |
| Broad OpenSpec semantics and executability | transient `--skip-specs` umbrella; exact child capability/archive ownership; governance-first sequence; staged approvals; section-level ledger; correct archive/commit ordering | no further material feedback |
| Data, public API, authentication, and identity security | bounded schema adoption; isolated target writes; one final backup/cutover; forced reauthentication; explicit local-client reset; successor-backed secret purge | superseded portions revised by the 2026-07-21 fast-local-rewrite review below |
| .NET, frontend integration, delivery, and operations | direct target origin; target-only assets/OpenAPI; staged scheduler/atomic intent/diagnostics; local topology and proportionate validation | superseded portions revised by the 2026-07-21 fast-local-rewrite review below |
| Documentation authority and curation | current/accepted/implemented authority; exact frozen legacy exception; section-level fact/intent disposition; atomic corpus/allowlist removal; permanent zero-exception enforcement | no further material feedback after exact-diff broad rereview |
| Local-only topology and proportional operations | no hosted footprint; every discovered local data-store inventory; store-specific recovery; one-process topology; isolated target development and one final local cutover; no traffic/HA/on-call/RUM/bridge ceremony | no further material feedback after fix-and-rereview |

Gate-0 implementation/evidence review separately covered fresh-cluster recovery fidelity, migration-ledger disposition, file/cache classification, runtime/auth/job/mail boundaries, API method and schema drift, browser contradictions, and equal-resource measurement. Material findings required the exported-snapshot dump, fresh-cluster role/bootstrap comparison, metadata normalization, sequence proof, and explicit stale-test dispositions above. Recovery/data, API/contract, runtime/browser, and performance rereviews each closed on 2026-07-20 with no remaining P0/P1/P2 findings and no further material feedback.

Plan-review gate status: **closed with no remaining P0/P1/P2 findings and no further material feedback, including the 2026-07-20 local-only amendment**. Implementation/evidence review remains mandatory in every child before its archive.

### Fast local rewrite amendment review (2026-07-21)

After the Repository Owner rejected further production-style legacy hardening, independent .NET, Vue, and PostgreSQL lanes reviewed the direct-target bootstrap. Their material findings removed the Phoenix proxy/BFF/token bridge, composed cross-runtime OpenAPI, per-feature route switching, repeated dump/restore drills, production Web Vitals/heap gates, layer/project proliferation, full catalog parity, and broad EF ownership from the remaining program.

An independent exact-artifact reviewer then found and closed the remaining authority gaps: named successor children now remove the temporary bootstrap principal and catalog seams; legacy reads and target platform storage use separate connections/databases; `AGENTS.md` authorizes target paths and freezes Phoenix; `/app-assets/` is normative; stale future-child names are gone; the read probe no longer couples to Ecto migration history or writes canonical metadata; delivery cannot redirect target migrations to the preserved database; and catalog health distinguishes `not_ready` from absent/incompatible schema.

Final exact rereview was CLEAN: both active changes and all nine main specs validated strictly, pinned OpenSpec governance passed, `git diff --check` passed, and the worktree contained only the intended governance/umbrella/bootstrap artifacts. No further material plan feedback remained before apply.
