## TL;DR

This umbrella keeps the program's child boundaries, program-wide rules, and owner decisions until the last child archives. It never syncs: it archives with `--skip-specs`.

- **Where it stands.** One app exists: .NET 11 and Vue 3, one image, its own database. The Phoenix app is deleted (readable at the Git tag `phoenix-final`), and the owner's data was imported into `grimoire-app` one table group at a time on 2026-11-24 and 2026-11-25. Every child is archived.
- **What "done" meant.** `migrate-decks-and-import` (2026-11-24), `migrate-analytics` (2026-11-25), and `migrate-commander-playtesting` (2026-11-25) archived with normal sync, each after its table groups were imported; the last of them deleted `tools/data-import/` after the owner confirmed every group; the owner's decision on the old data stores is recorded (P-OD-1, task 8.3); final checks and a broad review closed the program, and the umbrella archived.
- **What is retired.** The in-place cutover (tasks 6.1–6.4) and the old-secret purge (tasks 7.1–7.2). `establish-canonical-app` replaced the cutover, and the app never received the old secrets.
- **Owner decision (P-OD-1).** Deleting the old database container and volume, the old identity-provider container, the kept dumps, the collection export, `.env`, backups made outside Git during the program, and scratch output that may hold the owner's data is the owner's call. Recommended default: delete them together after the last import group is handled and the owner confirms (Open Decisions).

## Re-scope (2026-11-24)

**Why.** Tasks 5.4, 5.5, 5.7, and sections 6 to 8 were written for a cutover: build a separate app beside Phoenix, then stop Phoenix, adopt its database in place, force reauthentication, keep a rollback window, and finally purge the old auth secrets. The owner's direction of 2026-11-23 and 2026-11-24 replaced that plan:

- the Phoenix app is deleted and readable only at `phoenix-final`; it is a behavior reference, not an oracle;
- code, docs, specs, and plans describe one app in its own terms (`pnpm check:naming` enforces it outside `openspec/changes/**`);
- the app creates and owns its database; nothing adopts existing tables;
- the owner's data comes in once per table group through `tools/data-import/`, and the tool is deleted by the last change that imports a group;
- integrate early and often; prefer fix-forward over rollback machinery.

`establish-canonical-app` (archived 2026-11-24) carried that out: it deleted the old app, made `migrate` create or verify the app's own schema, added the database guard and the naming guard, built the import tool, and ran the owner's import of `identity`, `catalog`, and `collection` (its task 6.3).

**What changed in this plan:**

| Area | Before | Now |
| --- | --- | --- |
| End state | the target replaces Phoenix at one owner-run cutover | the app already is the only app; the program ends when the last three children archive |
| Database | the target adopts Phoenix's tables in place at cutover, behind a fresh restore-tested backup | each feature creates or verifies its own tables; the owner's rows arrive once per table group (Decision 5) |
| Evidence | offline comparisons against Phoenix and the canonical database | the main specs are the authority; old tests become ordinary app tests; differences are listed (Decision 6) |
| Identity | forced reauthentication proven at cutover; old artifacts shown to fail | done: sessions, tokens, and OAuth clients were never imported, and the owner signed in again (Decision 7) |
| Rollback | a bounded window in which the backup and Phoenix revision can restore the old state | fix-forward; the old stores stay untouched until the owner decides (Decision 12) |
| Secret purge | a `purge-legacy-auth-secrets` child after the rollback window | retired: the app holds no old secrets; the copies left are in owner-retained stores and backups the owner made outside Git (P-OD-1) |
| Children | `cut-over-and-retire-phoenix`, `purge-legacy-auth-secrets` | retired; `establish-canonical-app` added as archived (Decision 2) |
| Names | `Target*`, `target:*` scripts, `scripts/target/**`, `Dockerfile.target` | canonical names (`MigrationStepOrder`, `DiagnosticEvents*`, `scripts/stack/stack.mjs`, `Dockerfile`, `pnpm validate`) |

**What stays.** The thin-umbrella rule and one task authority per child (Decision 1), the shared generated files rule, the enduring-capability handoff table (Decision 2), the feature-first monolith (Decision 3), Vue (Decision 4), ephemeral single-process playtests (Decision 8), atomic job intent (Decision 9), the documentation authorities (Decision 10), and the decision register's closed rows.

**Tasks.** Tasks 1.1–1.6, sections 2 to 4, and tasks 5.1–5.3 and 5.6 stay done. Task 1.7 runs an independent plan review of this re-scope before anything else. Tasks 5.4, 5.5, and 5.7 stay open as child archive checkpoints, with dated re-scope notes. Tasks 6.1–6.4 and 7.1–7.2 are retired with reasons, and task 6.5 records `establish-canonical-app`. Section 8 is the new closeout.

## Context

**What exists today (2026-11-24):**

- One ASP.NET Core 11 app (`src/backend/Grimoire.Server`, features `Accounts`, `Analytics`, `Catalog`, `Collection`, `Decks`, `Operations`, `Playtesting`), the pure rules library `Grimoire.GameRules`, and the Vue 3 frontend (`src/frontend`), built into one image by `Dockerfile` and run by `compose.yml` through `scripts/stack/stack.mjs`.
- Two Compose projects: `grimoire-app` on `http://localhost:4100` holds the owner's data; `grimoire-validate` on `http://localhost:4110` is disposable and is where tests, tools, and experiments run. `pnpm validate` is the gate.
- `migrate` creates a shape or verifies it exactly against a checked-in manifest, records it in `grimoire_platform.shape_versions`, and never alters a shape it finds. The database guard refuses a database whose marker names another server or database, or an unmarked database whose `public` schema is not empty.
- `tools/data-import/` imported `identity`, `catalog`, and `collection` from run `20261124T153545Z`, and the later groups restored that run's kept `source.dump` again. Every group was imported by 2026-11-25; the last import-owning change deleted the tool, and the owner had the kept dumps deleted (P-OD-1).
- Main specs are canonical: thirteen capabilities under `openspec/specs/**`.
- The Phoenix source is at the annotated tag `phoenix-final` (commit `84e170d`). Its read-only worktree `.claude/worktrees/phoenix-reference` was removed on 2026-11-25 (task 8.4); the tag stays.

**Owner stores (deleted 2026-11-25, task 8.3).** Until the owner's P-OD-1 decision, the program left these untouched: `grimoire-db-1` (exited) and its volume `grimoire_postgres-data`; `grimoire-oidc-1` (exited, the old development identity provider); the import runs' `source.dump` files under `.tmp/data-import/` (the owner's run and two rehearsal runs); `tmp/backups/collection-export-20260404T112706Z.json`; and `.env`. The old database and the dumps hold the owner's data plus the old sign-in material: password hashes, session token hashes, the OAuth client rows, and signing keys. `.env` held one third-party API key variable that nothing read; the stack passes Compose an empty env file. On 2026-11-25 the owner had every one of them deleted, and the deletions were read back.

Copies also exist outside these stores:

- **Backups made outside Git during the program** (the owner knows where): the Gate-0 snapshot dump (106,790,056 bytes, secret-bearing), the Gate-0 mode-`0600` copies of `.env` and the collection export, and the signing rotation's mode-`0600` offline successor backup (`rotate-oidc-signing-credentials` design, 2026-07-21). Gate 0 left their disposal to G11, which this re-scope retires into P-OD-1.
- **Ignored scratch output likely holding owner data:** `.tmp/owner-baseline`, `.tmp/collection-parity`, `.tmp/deck-parity`, `.tmp/deck-parity-review`, and `.tmp/data-import` (its run folders, including the kept dumps). Task 8.3 inventories `.tmp/` before asking, in case other folders hold copies too.

**Scope** is unchanged from 2026-07-20: a local-only hobby project with no hosted environment, deployment pipeline, or external users. CI validates and deploys nothing.

## Goals / Non-Goals

**Goals:**

- Finish analytics, decks and import, and Commander playtesting as bounded children, each archived with normal sync.
- Bring the owner's remaining data in once per table group, then delete the import tool.
- Leave the owner's retained stores to the owner's decision, and carry out deletion only on approval.
- Keep implementation status in the children; keep only checkpoints, program rules, and owner decisions here.

**Non-Goals:**

- Running, comparing against, or reproducing the deleted app byte for byte.
- Adopting existing tables, a cutover, a rollback window, or a cross-version session or token bridge.
- Any purge inside the app's database: it never received the old secrets.
- New product scope beyond the three children. Deferred intent (Decision 6, Deferred Intent) needs its own proposal.
- Remote hosting, deployment, production operations, multi-instance topology.

## Decisions

### 1. Thin umbrella with one task authority per child

The umbrella owns the child boundaries, program-wide rules, owner decisions, and one archive checkpoint per child. Its sole delta, `modernization-program-contract`, is transient and archives with `--skip-specs`; it does not enter main specs, mirror child steps, or keep work or evidence ledgers.

Each child owns its proposal, capability deltas, design, tasks, validation, commits, plan review, implementation review, and archive mode. A finished child is reflected here only by checking its archive checkpoint. Every nontrivial child:

- gets independent plan review before apply;
- runs concurrent contributors only on disjoint files, features, or aggregates with explicit ownership;
- commits at independently valid slice boundaries with tests and checkbox updates in the same commit;
- gets independent implementation and evidence review;
- fixes and rereviews material findings until none remain.

**Shared generated files (orchestrator, 2026-11-20; names updated 2026-11-24).** Some files are regenerated or extended by several children and cannot be merged safely: both OpenAPI documents (`src/backend/Grimoire.Server/openapi/grimoire.json` and `grimoire-public.json`), `src/frontend/src/api/generated/schema.ts`, `src/frontend/scripts/check-bundle-budgets.mjs`, `Infrastructure/Diagnostics/DiagnosticEvents*.cs`, `Infrastructure/Persistence/PlatformPersistenceContracts.cs`, the e2e harness (`src/frontend/e2e/support/**`, `src/frontend/e2e/fixtures/**`, and the URL and storage allowlists), `src/frontend/src/api/problem.ts` and `index.ts`, `scripts/stack/stack.mjs`, `tools/data-import/**`, `scripts/naming/terms.json`, and files of the same kind, such as feature module registrations other children extend (`CatalogModule.cs`), `Grimoire.slnx`, and shared test project files. One active child edits such a file at a time, rebased on the current branch head first. Within a child, the orchestrator alone edits them.

### 2. Children, capabilities, and ownership

| Child | Capability ownership | Remaining prerequisites | Archive mode and exit | State |
| --- | --- | --- | --- | --- |
| `establish-openspec-governance` | **ADD** `openspec-change-governance` | none | sync | archived 2026-07-20 |
| `baseline-grimoire-current-capabilities` | **ADD** `identity-and-access`, `catalog-management`, `collection-management`, `analytics-and-operations`, `deck-management-and-import`, `mtg-rules-capabilities`, `commander-playtesting`, `public-api` | none | sync | archived 2026-07-20 |
| `rotate-oidc-signing-credentials` | **MODIFY** `identity-and-access` | none | sync | archived 2026-07-21 |
| `validate-vue-platform-spike` | none | none | none | waived 2026-07-21; validation folded into bootstrap |
| `curate-current-state-documentation` | **ADD** `current-state-documentation` | none | sync | archived 2026-11-13 |
| `bootstrap-dotnet-platform` | **ADD** `modern-dotnet-platform`, `vue-frontend-application`, `delivery-and-operability` | none | sync | archived 2026-11-13 |
| `establish-dotnet-identity` | **MODIFY** `identity-and-access`, `public-api`, `modern-dotnet-platform` | none | sync | archived 2026-11-17 |
| `migrate-catalog-read-api` | **MODIFY** `catalog-management`, `public-api`, `modern-dotnet-platform`, `vue-frontend-application`, `delivery-and-operability` | none | sync | archived 2026-11-18 |
| `migrate-catalog-ingestion-operations` | **MODIFY** `catalog-management`, `analytics-and-operations`, `modern-dotnet-platform`, `delivery-and-operability`, `public-api`, `vue-frontend-application`, `identity-and-access` | none | sync | archived 2026-11-23 |
| `migrate-collection` | **MODIFY** `collection-management`, `public-api`, `modern-dotnet-platform`, `vue-frontend-application`, `delivery-and-operability` | none | sync | archived 2026-11-23 |
| `port-mtg-rules-kernel` | **MODIFY** `mtg-rules-capabilities`, `modern-dotnet-platform` (pure library) | none | sync | archived 2026-11-24 |
| `establish-canonical-app` | renames and canonical wording across ten main specs; adds the naming guard and "One-Time Data Import" | none | sync | archived 2026-11-24; replaces `cut-over-and-retire-phoenix` |
| `migrate-analytics` | **MODIFY** `analytics-and-operations`, `modern-dotnet-platform`, `vue-frontend-application`, `delivery-and-operability`, and `identity-and-access` only if its re-scope still needs it | its own re-scope | sync; result, entitlement, diagnostics, and recovery evidence on app data; `analytics` group imported, or skipped by the owner, before archive | archived 2026-11-25 |
| `migrate-decks-and-import` | **MODIFY** `deck-management-and-import`, `modern-dotnet-platform`, `vue-frontend-application`, `delivery-and-operability` | none upstream; archives before playtesting | sync; transaction, fingerprint, UI, and readiness evidence; `decks` and `banlists` groups imported, or skipped by the owner, before archive | archived 2026-11-24 |
| `migrate-commander-playtesting` | **MODIFY** `commander-playtesting`, `mtg-rules-capabilities`, `modern-dotnet-platform`, `deck-management-and-import`, `vue-frontend-application`, `delivery-and-operability` | its own re-scope; the decks contracts and banlist shape; archives after decks | sync; deterministic, security, accessibility, resource, and restart-loss evidence; `rules` group imported, or skipped by the owner, before archive | archived 2026-11-25 |
| `cut-over-and-retire-phoenix` | none | none | none | **retired 2026-11-24**: `establish-canonical-app` deleted the old app and imported the owner's data, so no in-place cutover remains |
| `purge-legacy-auth-secrets` | none | none | none | **retired 2026-11-24**: the app never received the old secrets; the copies left are in owner-retained stores and outside-Git backups (P-OD-1) |

**Import groups at archive (orchestrator decision, 2026-11-24).** Every import group is imported, or explicitly skipped by the owner, before its owning change archives; no group is deferred past archive.

`accelerate-target-validation` (archived 2026-11-23) and `flag-stale-catalog-legality` (archived 2026-11-24) ran outside this graph; they need no checkpoint here.

**Remaining dependency graph:**

```text
archived: governance, baseline, signing, docs, bootstrap, identity, catalog read,
          ingestion, collection, rules kernel, canonical app
                         |
     +-------------------+--------------------+
     v                                        v
migrate-analytics               migrate-decks-and-import
     |                                        | contracts, banlist shape
     |                                        v
     |                          migrate-commander-playtesting
     |                                        |
     +--------------> last import group handled: tool deleted, owner confirms
                                              |
                                              v
               owner decision P-OD-1 recorded --> final checks and review --> archive --skip-specs
```

**Enduring requirement handoff.** A child may refine wording with review but may not silently drop or duplicate an outcome:

| Main capability | Owning children | Required enduring outcomes |
| --- | --- | --- |
| `openspec-change-governance` | `establish-openspec-governance` | OpenSpec-only active authority; retired planning freeze; bounded changes; strict validation; independent review to closure; explicit parallel ownership; coherent commits; sync and `--skip-specs` archive rules |
| baseline product capabilities | `baseline-grimoire-current-capabilities` | stack-neutral identity, catalog, collection, analytics and operations, decks and import, rules, playtesting, public API, authorization, ownership, determinism, and recovery contracts |
| `current-state-documentation` | `curate-current-state-documentation`, then `establish-canonical-app` | explicit authorities; honest implemented state and local topology; decision records with a current state; continuous link, path, secret, and staleness checks |
| `modern-dotnet-platform` | bootstrap, then ingestion, collection, rules kernel, canonical app, decks, analytics, playtesting | .NET 11 feature-first monolith; enforced feature boundaries; app-owned OpenAPI; owned schema created or verified per feature; explicit transport failures; pure game library; durable-job seam |
| `vue-frontend-application` | bootstrap, then each feature child | Vue 3 and Vite single runtime; URL and Query state ownership; generated browser contracts; same-origin delivery; accessible responsive workflows; dependencies only when needed |
| `delivery-and-operability` | bootstrap, then ingestion, collection, canonical app, decks, analytics, playtesting | least-privilege local image; controlled schema roles; compact CI; separate health semantics; structured local diagnostics; scheduler and recovery commands; naming guard; one-time import until the last importer removes it |
| `identity-and-access` and `public-api` | baseline, then signing, identity, ingestion, collection, canonical app | stable identities; exact issuer and subject, no email auto-merge; bcrypt verification with rehash; ASP.NET and OpenIddict ownership; old sessions and tokens never carried over; the versioned `/api/v1` contract |
| `analytics-and-operations` | baseline, then ingestion and `migrate-analytics` | durable jobs, scheduler, recovery, and the operator console (ingestion); value snapshots, valuation freshness, entitlement, product events, the console's product-access and usage sections, and a tested grant command (analytics) |
| `mtg-rules-capabilities` | baseline, then rules kernel and `migrate-commander-playtesting` | pure deterministic rules and capability library (kernel); ruleset persistence, banlist ingestion, rules ingestion, and both coverage command modes (playtesting) |

The umbrella's transient delta is not a home for these outcomes. Child plan review compares each delta against this table before apply.

### 3. .NET 11 feature-first modular monolith

The app uses .NET 11, ASP.NET Core 11, EF Core with Npgsql, and PostgreSQL 16. EF Core and Npgsql stay on the 10.x line until a stable Npgsql EF Core 11 provider ships (G12; decision record 0004). One backend build and image; Compose runs web, worker, and the one-shot `migrate` role from it, and only the migration role holds the DDL credential.

```text
src/backend/
  Grimoire.Server/
    Features/{Accounts,Analytics,Catalog,Collection,Decks,Operations,Playtesting}/
    Infrastructure/{Diagnostics,Persistence}/
  Grimoire.GameRules/
src/frontend/
tests/
  Grimoire.Server.Tests/
  Grimoire.Server.IntegrationTests/
  Grimoire.GameRules.Tests/
```

Feature-local endpoints, services, validators, EF configurations, and tests; no MediatR by default, generic repositories, AutoMapper, or project per feature. Architecture tests stop a feature from using another feature's internals; cross-feature behavior uses published contracts or read projections. `Playtesting` may depend on `Decks` contracts and `Grimoire.GameRules`, never their persistence internals; `Decks` may depend on `Grimoire.GameRules` for Commander construction warnings (2026-11-20). `Catalog` owns ingestion, pricing, and source-specific behavior; `Operations` owns durable execution, audit, and operator infrastructure. `Grimoire.GameRules` takes only pure BCL dependencies.

The owner moved the runtime from .NET 10 LTS to .NET 11 on 2026-11-13 (G12). .NET 11 is supported through 2028-11-14, the same end date as .NET 10 LTS under the [Microsoft support policy](https://dotnet.microsoft.com/en-us/platform/support/policy). A later move to the next LTS line needs its own change.

### 4. Vue 3 + Vite

Three independent research spikes scored React 19.2 (43/50), Vue 3 (42/50), and Angular 22 (42/50) on identical criteria, and three neutral voters (current product, delivery, .NET architecture) each ranked Vue first, giving a 3-0 Vue decision. On 2026-07-21 the owner accepted Vue and waived a separate code-spike child; the first bootstrap slice carried the validation instead.

**Keep verdict (2026-11-13): keep Vue.** Bootstrap passed every criterion: strict TypeScript with generated OpenAPI types, same-origin routing with direct refresh and API-before-SPA precedence, read-only catalog browse, search, and detail on real data, Playwright at 390 and 1440 pixels with keyboard, focus, and axe checks, 43,272 B gzip initial and 11,737 B catalog JavaScript against 250 KiB and 150 KiB budgets, and no token in browser storage. Decision record 0003 records it; Vue is the current frontend.

The frontend uses SFCs with the Composition API, Vite, Vue Router, TanStack Query, generated OpenAPI types behind an app-owned fetch adapter, app-owned CSS tokens, Vitest, Testing Library, MSW, and Playwright with axe. Pinia, form libraries, Tailwind, and headless component libraries are added only when a workflow shows the need. Server validation stays authoritative.

### 5. One app, one owned database, one-time import

The app is the only runtime. It serves the Vue build under `/app-assets/` from ASP.NET Core, maps API and health routes before the SPA fallback, and publishes its own OpenAPI documents.

Each feature owns its tables through a shape step: `migrate` creates the tables on a database without them, or verifies them exactly against the checked-in manifest, refuses a partial set or a mismatch, and never alters a shape it finds. Step orders are reserved: collection 750, decks 800, analytics 850, rules 900. Nothing adopts, upgrades, or stamps existing tables.

The owner's data arrived once per table group through `tools/data-import/` (the former "One-Time Data Import" requirement of `delivery-and-operability`; `establish-canonical-app` Decision 4). `identity`, `catalog`, and `collection` came first, on 2026-11-24. The remaining groups belonged to their children, and each was imported before its child archived:

| Group | Owning child | Notes |
| --- | --- | --- |
| `decks`, `banlists` | `migrate-decks-and-import` | restores the kept run `20261124T153545Z` again; applies the shape's delete actions to parents missing from the destination (its Decision 15) |
| `analytics` | `migrate-analytics` | imported 2026-11-25 |
| `rules` | `migrate-commander-playtesting` | `mtg_rulesets` and `mtg_rule_entries` once the banlist tables move to `banlists`; may be skipped and regenerated by the owner's decision |

Every group in one database came from the one backup run that imported its first group, so the kept `source.dump` of run `20261124T153545Z` stayed until the last group was handled. **Tool lifetime:** the last import-owning child to archive (`migrate-commander-playtesting`), once every group was imported and the owner confirmed every group, deleted `tools/data-import/` and removed the "One-Time Data Import" requirement. In the same change it removed or rewrote the tool's other references: the `delivery-and-operability` main spec's naming-guard "Not scanned" bullet ("the one-time data import tool") and any other mention of the tool there, the `tools/data-import/**` exclude in `scripts/naming/terms.json`, and the "import tool is not scanned" case in `scripts/naming/cases.json`. That checkpoint is task 8.2.

Rollback is fix-forward: revert the commit, or restore a `pnpm reset --discard-data` backup under the matching revision. The `grimoire-app` data is never reset without the owner's approval.

### 6. Evidence without comparison runs

The main specs are the acceptance authority. A child reads old behavior with `git show phoenix-final:<path>` or from the read-only reference worktree, never runs it, turns its tests into ordinary .NET and Vue tests, fixes defects it finds, and lists each deliberate difference in a Behavior Changes table in its design. No parity harness, golden export, `mix` run, or byte-exact goal.

| Boundary | Required evidence |
| --- | --- |
| Read feature | fixtures and integration tests on app data |
| Write feature | PostgreSQL integration and browser or API proof with before-and-after invariant checks |
| Catalog ingestion or scheduler | full operation, failure injection, idempotency, retry and recovery, one active scheduler |
| Pure rules | ported behavior tests, seeded determinism and redaction properties, pinned format vectors, explicit unsupported behavior |
| Playtest session | one web process; restart loss accepted and proven in process and against the container; the Compose topology test fails on more than one `web` instance; a reload resumes a live session from a Session Storage handle (owner, 2026-11-21) |
| Import group | the tool's tests, a rehearsal into `grimoire-validate`, then the owner's run with `verify` counts and digests |

Performance-sensitive children record a reproducible dataset, resource shape, workload, repetitions, outcome, and critical plans, against `grimoire-validate`. These are local development results, not production targets. Correctness runs allow zero unexpected errors.

**Deferred intent** (no active work; each needs a future proposal): further deck import formats (CSV, MTGO `.dek`, URL fetch), exact-print editing, and tags; playtester follow-ups (saved sessions, a replay browser, a public simulation API, remote players, stronger AI, variable seats); and further Commander capability coverage after the rules kernel.

### 7. Identity

`establish-dotnet-identity` built ASP.NET cookie authentication, account flows, upstream OIDC linking, authorization policies, and OpenIddict on the app's own state. Stable user identifiers, ownership, and issuer and subject links hold; identities are never merged by email alone. Copied bcrypt hashes verify and are rehashed on sign-in; an account without a password signs in by emailed link.

The import copied `users` and `external_identities` only. Sessions and one-time links (`users_tokens`), every OAuth table, and the old signing keys were skipped by design: the app declares its clients from configuration and issues its own tokens. On 2026-11-24 the owner signed in to `grimoire-app` by emailed link (`establish-canonical-app` task 6.3 spot-check). Nothing in the app's database needs purging.

### 8. Server-authoritative ephemeral playtests

Playtests stay server-authoritative and ephemeral. An opaque owner-scoped session returns only the viewer's projection and legal actions; commands carry action, input, and target identifiers, the state hash and version, and an idempotency key. Hidden zones and AI-only state never serialize. The app supports exactly one web process and accepts losing playtests on restart (G8). Multi-instance use needs a separate state-store change.

### 9. Durable jobs preserve atomic intent

Quartz.NET 4.7 with its PostgreSQL ADO.NET store, beside an app-owned job record (G7, owner, 2026-11-18). Business state and durable work intent commit in one PostgreSQL transaction; failure injection between commit and enqueue recovers without loss or duplication. Payloads are small and versioned, handlers idempotent, delivery at least once.

### 10. Documentation and OpenSpec sync

| Information | Owner |
| --- | --- |
| Normative current behavior | `openspec/specs/**` |
| Active scope, design, tasks | `openspec/changes/**` |
| Public wire syntax | generated OpenAPI within main requirements |
| Implemented architecture and local topology | `docs/architecture.md` |
| Development and testing | `docs/development/**` |
| Operations and recovery | `docs/operations/**` |
| Accepted costly rationale | `docs/decisions/**` |
| History | Git and authentic OpenSpec archives |

`docs/README.md` lists every current guide (`pnpm check:docs`). A child updates current docs in the slice that changes behavior; main specs change only through archive sync or an explicit correction change. The umbrella archives with `pnpm exec openspec archive modernize-grimoire-platform --skip-specs`, and that commit also updates `README.md`, which links this change.

### 11. What done means

The program is done when all of these hold, each with evidence in `tasks.md`:

1. `migrate-analytics`, `migrate-decks-and-import`, and `migrate-commander-playtesting` are archived with normal sync, each after its groups were imported or skipped by the owner (tasks 5.4, 5.5, 5.7), and every child checkpoint points at a real archive with its enduring outcomes synced (task 8.1).
2. Every pending table in `tools/data-import/tables.json` was imported or skipped by the owner's decision, the owner confirmed every group, and the last import-owning child to archive deleted `tools/data-import/`, removed "One-Time Data Import", and removed the tool's other references (task 8.2).
3. `scripts/naming/terms.json` has no exemption row for a program child, and `pnpm check:naming` reports no hits (task 8.2).
4. The owner's answer to P-OD-1 is recorded for each listed item, and any approved deletion is done and read back (task 8.3).
5. The read-only reference worktree is removed once no active change reads old behavior; the tag stays (task 8.4).
6. Strict validation of every main spec and this change, `pnpm run check:openspec`, `pnpm run check:docs`, and `pnpm validate` pass, and an independent broad review has no material feedback (tasks 8.5 and 8.6).

### 12. Retained owner stores

No child and no program task starts, stops, writes, or deletes the retained stores listed in Context, and none deletes or overwrites the existing scratch folders listed there. New output from import-tool runs (new run folders and state under `.tmp/data-import/`) and validation runs (for example `.tmp/validate`, `.tmp/e2e`) is allowed. The stack and tool guards already refuse them: `scripts/stack/stack.mjs` refuses the owner's `grimoire` project and `grimoire_postgres-data`, and the import tool only inspects and copies its source read-only.

Deleting them is the owner's decision (P-OD-1). It is also how the old sign-in material is retired: it remains in the old database, its volume, the dumps, and the backups the owner made outside Git during the program (Context), and the owner decides each. If the owner approves, the owner runs the deletion (or approves exact commands) and the orchestrator reads back that each item is gone. The stack guards keep refusing those names afterwards, which is harmless; retiring them is optional cleanup for a later trivial change, not part of this program.

### 13. Lanes and ownership

| Lane | Owner | Write set |
| --- | --- | --- |
| Analytics | `migrate-analytics` (its own lanes) | its design's paths plus shared files one child at a time |
| Decks | `migrate-decks-and-import` (its own lanes) | its design's paths plus shared files one child at a time |
| Playtesting | `migrate-commander-playtesting` (its own lanes) | its design's paths; consumes decks contracts after their freeze commits |
| Umbrella | the orchestrator alone | `openspec/changes/modernize-grimoire-platform/**`; in the archive commit, `README.md` |

Analytics and decks run in parallel now. Playtesting runs beside them once its re-scope is reviewed, waiting on the decks freeze commits its design names. The umbrella edits nothing while children run, except to check a checkpoint and record owner decisions. Only the orchestrator runs `pnpm validate`, the stack, or the import tool, and nothing touches `grimoire-app` data except runs the owner approves.

## Compatibility Surface Disposition

Current state of the surfaces the program tracked:

| Surface | Disposition |
| --- | --- |
| `/users/register` redirect | kept: the route redirects to the unified sign-in entry (`identity-and-access`) |
| old app static and live-connection routes, its `/api/openapi` document, its authorization continuation and login cookie | gone with the old app; the app publishes its own OpenAPI documents and runs its own ceremonies |
| persisted `analytics_access` | dropped: the app's identity shape omits it and the import's table map drops the column (`migrate-analytics` OD-1 of 2026-11-21 is satisfied); `migrate-analytics` needs no identity upgrade |
| `Action.input_keys` key form | string keys only, in an ordered pair list (`port-mtg-rules-kernel` Decision 6) |
| grouped collection `quantity` alias | kept for `/api/v1` until a separately versioned deprecation |
| unknown-finish and print-less collection rows | carried unchanged by the `collection` import; removal needs zero applicable rows and an approved behavior change |
| admin and analytics recovery commands | app commands under `pnpm` and the admin console replace the old task-runner commands; `migrate-analytics` names its grant command in canonical terms |
| full catalog selection and readiness | kept by the catalog children |
| bcrypt verification | kept; the composite verifier stays until a later sunset change |
| sessions, one-time links, OAuth tokens, clients, signing keys | never imported; copies remain in retained owner stores and outside-Git backups (P-OD-1) |
| job-queue identifiers in audit rows | dropped by the import's table map; the app's own `job_id` columns start empty |

## Risks / Trade-offs

- **A kept dump is deleted before the last group imports** → later groups lose their source. Decision 5 keeps run `20261124T153545Z`'s dump until task 8.2, and P-OD-1's default waits for it.
- **A child creates rows in its tables before importing** → the tool refuses the group as non-empty. Each child imports right after its persistence lands and before its UI reaches the owner (decks Decision 15).
- **Old behavior read as an oracle** → Decision 6 and the program contract keep the main specs as the authority and require listed differences.
- **Sibling re-scopes disagree on shared files or import groups** → the shared files rule (Decision 1) and cross-change notes applied by the orchestrator to both sides at once.
- **Single-maintainer fatigue** → thin umbrella, bounded children, parallel lanes, commit as soon as reviewed.

## Open Decisions

| ID | Decision | Recommended default | Why the owner |
| --- | --- | --- | --- |
| P-OD-1 | Delete, item by item: `grimoire-db-1` and `grimoire_postgres-data`; `grimoire-oidc-1`; the `source.dump` files under `.tmp/data-import/` (including the owner's run `20261124T153545Z`); `tmp/backups/collection-export-20260404T112706Z.json`; `.env`; the backups made outside Git during the program (the Gate-0 snapshot dump, the Gate-0 mode-`0600` copies of `.env` and the collection export, the signing rotation's successor backup; the owner knows where); and ignored scratch output holding owner data (`.tmp/owner-baseline`, `.tmp/collection-parity`, `.tmp/deck-parity`, `.tmp/deck-parity-review`, `.tmp/data-import`, and anything else task 8.3's `.tmp/` inventory finds) | Keep everything until the last import group is handled (task 8.2). Then, with the owner's confirmation that `grimoire-app` looks right, delete them together, owner-run or by exact commands the owner approves, and read back each item's absence. Before deleting `.env`, the owner may want to revoke its third-party API key with the provider, since deleting the file does not revoke the key. | It is the owner's data and the last copy of the old state; deletion cannot be undone |

## Decision and Approval Register

| ID | Decision or gate | State |
| --- | --- | --- |
| G1 | Run the local-only program | approved 2026-07-20 |
| G2 | Local state-store preservation | closed 2026-07-20 (History, Gate 0) |
| G3 | Signing remediation | closed 2026-07-21; RSA-3,072/RS512, four local-only P2s owner-accepted |
| G4 | Frontend selection | closed 2026-07-21 (Vue); keep verdict 2026-11-13 |
| G5 | `/api/v1` card update verbs | decision 2026-07-20; implementation accepted 2026-11-23 from `migrate-collection` evidence (its task 5.2): distinct PATCH and PUT over one update schema, omitted fields kept, create defaults and conditional identity, and the status envelopes proven by its tests |
| G6 | First-party clients | approved 2026-07-20; the app declares its clients from configuration |
| G7 | Scheduler | closed 2026-11-20 (Quartz.NET 4.7) |
| G8 | Playtest topology | approved 2026-07-20; one web process |
| G9 | Cutover recovery | **closed 2026-11-24, replaced**: the import tool's backup and restore test (run `20261124T153545Z`, 27 tables, matching counts) and per-group `verify` took its place |
| G10 | Identity readiness | **closed 2026-11-24**: identity proof archived 2026-11-17; old sessions, tokens, and clients never imported; the owner signed in by emailed link |
| G11 | Old auth purge | **retired 2026-11-24**: nothing to purge in the app; replaced by P-OD-1 |
| G12 | Runtime line | approved and implemented 2026-11-13; EF Core and Npgsql 11 wait for a stable provider |

## Plan Review Evidence

### Round 1 (2026-11-24): Re-scope Review

Independent review of the re-scope (task 1.7) found 2 material and 9 minor items. All were incorporated:

| # | Finding | Incorporated change |
| --- | --- | --- |
| 1 (material) | Retiring task 7.1 dropped the owner of old secret copies outside the repo; the design claimed the old database, volume, and dumps were the only places the old sign-in material exists, but the signing rotation kept a mode-`0600` successor backup outside Git, and Gate 0 made a snapshot dump and `0600` copies of `.env` and the collection export whose disposal it left to G11 | "only places" removed; the outside-Git backups are listed in Context, P-OD-1, Decision 12, the spec requirement, and task 8.3, which asks the owner to list and decide each |
| 2 (material) | An "owner's deferral" of an import group contradicted the definition of done | orchestrator rule: every group is imported, or skipped by the owner, before its owning change archives; applied in Decision 2, tasks 5.4, 5.5, 5.7, and 8.2, Decision 11, and the spec delta |
| 3 | The tool deleter was "the last to import or skip" | now the last import-owning child to archive, once every group is handled (Decision 5, spec delta) |
| 4 | Deleting the tool leaves references elsewhere | Decision 5 and task 8.2 name the main-spec naming-guard bullet, the `terms.json` exclude, and the `cases.json` case |
| 5 | "OD-1" was ambiguous with the children's decisions | the umbrella's is P-OD-1; children's are qualified (`migrate-analytics` OD-1) |
| 6 | Ignored scratch output may hold owner data | listed in Context and P-OD-1; task 8.3 inventories `.tmp/` first |
| 7 | Archive command lacked the repository pin | `pnpm exec openspec archive …` in Decision 10, task 8.7, and the spec delta |
| 8 | "except an owner-approved import run" was too narrow | "except runs the owner approves" (Decision 13, task 5.7 note) |
| 9 | The tasks preamble called sections 1 to 4 history while task 1.7 is open; Decision 11 omitted tasks 8.1 and 8.4 | preamble and Decision 11 fixed |
| 10 | The task 5.4 note did not retire the analytics comparison script | the note now deletes `scripts/target/analytics-parity/**` |
| 11 | Deleting `.env` does not revoke its key | P-OD-1 notes revoking the third-party API key with its provider first |

Rereview closed 10 of the 11 items.

### Round 2 (2026-11-24): Re-scope Rereview

| # | Finding | Incorporated change |
| --- | --- | --- |
| A (material) | The children still used the old deferral and tool-deleter rules | tasks 5.4, 5.5, and 5.7 carry a cross-change note: each child adopts "every group imported or owner-skipped before archive" and "the last import-owning child to archive deletes the tool and the Decision 5 references"; the orchestrator applies both to the decks, analytics, and playtesting changes |
| B | The protected-stores wording forbade writing any ignored scratch output, which would block `pnpm validate` (`.tmp/validate`, `.tmp/e2e`) and new import-tool runs under `.tmp/data-import` | only the existing listed folders are protected against deletion or overwrite; new output from import-tool and validation runs is explicitly allowed (spec delta, proposal Impact, Decision 12) |

Rereview (2026-11-24): Round 1 items 1 to 11 and Round 2 items A and B are closed, and the rule is consistent across the umbrella and all three children. One minor stale sentence in the `migrate-decks-and-import` design (its tool-lifetime bullet and archive-order parenthetical) was fixed. Closeout: no material feedback remains.

## History

Recorded in the terms used at the time. The framing of a separate target, a cutover, adoption, and comparison runs is history, not current plan.

**Gate 0 (closed 2026-07-20).** Characterization ran without mutating the then-canonical database; mutating probes ran only against scratch restores, and no secret-bearing evidence entered Git. The equal-resource performance replay metadata is in `fixtures/gate0-performance-manifest.json`.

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

**Original program shape (2026-07-20 to 2026-11-23).** The plan built a separate .NET and Vue app on port 4100 beside the Phoenix reference on port 4000, against disposable databases, with an optional read-only connection to the canonical database. Feature children were to compare outputs offline, and one owner-run cutover was to stop Phoenix, take a fresh restore-tested backup, adopt the canonical tables in place, start the new image on the default port, force reauthentication, keep a bounded rollback window, and then purge the old auth secrets. The section-level traceability of the retired planning corpus was closed by `baseline-grimoire-current-capabilities` and `curate-current-state-documentation`; its deferred-intent rows are kept in Decision 6. The full pre-re-scope design is in Git history before the re-scope commit.

### Final Program Review (2026-11-25, task 8.6)

An independent broad reviewer checked the program against Decision 11 on `3d5d8d04`. Two helper lanes worked alongside it: one checked the identity and auth specs against the code, the other the docs against the code and specs. Criteria 1 to 5 were met; criterion 6 was met once task 8.5's `pnpm validate` passed. API scope policies, grants, ownership checks, about 25 identity and public-API requirements, the CI commands, and orphaned files all checked clean.

- **Material (fixed):** `docs/operations/operations.md` still told the reader to keep the import dumps, which task 8.3 had deleted. It now says the old database, its volume, and the dumps are gone by the owner's decision, and that only the owner's backups outside the repository remain.
- **Minor (fixed):**
  - `docs/architecture.md` said the playtester "will consume" its contracts.
  - The CI line in `AGENTS.md` now names the governance checks the main specs require.
  - `README.md` now covers the `catalog:admin` import and, in the 8.7 commit, no longer mentions active child changes.
  - A decks e2e comment used old-stack wording.
  - A stack test name claimed every context.
  - This design's Context still described the deleted stores and the removed worktree.
- **Kept on purpose:** the `// Old: …` comments in `src/frontend/e2e/decks-journeys.e2e.ts` that trace each journey to the old test it replaces.
- **Follow-ups (each needs its own OpenSpec change, because it changes requirement text):**
  1. The `delivery-and-operability` guard text, and the docs and scripts that follow it (`scripts/stack/stack.mjs` `PROTECTED_*`, `scripts/perf`, `scripts/operations-evidence`), still protect the owner's `grimoire` project and `grimoire_postgres-data` volume, which no longer exist. The guard reports "not present on this machine", so nothing is at risk; retire it or word it as "if present".
  2. `identity-and-access` should state two rules the code already enforces: verifying bcrypt hashes only at cost 04 to 14 (`AccountPasswords.cs`), and matching an external identity on its provider slug as well as its issuer and subject (`ExternalIdentityService.cs`).

The rereview of the fixes found no material findings, and no material feedback remains.

### Review Closeout (2026-07-20 and 2026-07-21)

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
