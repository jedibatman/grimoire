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
- Define a right-sized .NET 10 and Vue 3 target.
- Preserve user, data, API, identity, rules-engine, job, and browser behavior intentionally.
- Migrate through reversible vertical slices with one writer and an explicit identity point of no return.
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
- Keeping Phoenix as an application rollback after the explicitly approved identity-provider point of no return.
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

This avoids both an early umbrella sync that would assert an unimplemented target and a duplicate parent ledger that would compete with child tasks.

### 2. Child contract, dependencies, and write ownership

| Child change | Scope and exact capability ownership | Prerequisites | Write/concurrency boundary | Archive mode and required exit evidence |
| --- | --- | --- | --- | --- |
| `establish-openspec-governance` | OpenSpec pin/CI/AGENTS/review/task/commit rules plus frozen legacy allowlist; **ADD** `openspec-change-governance` | G1 approval and completed umbrella Task 1.6 rereview | tooling/docs only; sole child allowed while Gate-0 characterization remains open; must merge before any implementation child | **sync**; strict active/main validation rejects new/modified bespoke artifacts while allowing only the hashed non-authoritative legacy corpus; archive |
| `baseline-grimoire-current-capabilities` | verified stack-neutral behavior; **ADD** `identity-and-access`, `catalog-management`, `collection-management`, `analytics-and-operations`, `deck-management-and-import`, `mtg-rules-capabilities`, `commander-playtesting`, and `public-api` | governance, approved traceability map, completed Task 1.2 characterization | specs/fixtures only; creation and apply wait for Task 1.2 | **sync**; every retained fact mapped or explicitly non-normative; archive |
| `rotate-oidc-signing-credentials` | current generator removal/key audit/rotation/S256; **MODIFY** `identity-and-access` | governance, baseline identity spec, retained local key/client inventory | current Phoenix identity implementation only | **sync complete**; canonical RSA-3,072/RS512 state retained, four local-only legacy P2s owner-accepted, further Phoenix/Boruta hardening frozen; archived 2026-07-21 |
| `curate-current-state-documentation` | current docs/ADRs/ownership matrix/legacy deletion and allowlist removal; **ADD** `current-state-documentation` | governance, baseline, completed section-level disposition | docs only; deletion is isolated; runtime remains Phoenix | **sync**; corpus and temporary allowlist removed atomically, no bespoke references, strict docs/current-runtime checks; archive |
| `validate-vue-platform-spike` (**waived**) | research spike and 3-0 neutral vote already selected Vue; no standalone code child | baseline contracts and Repository Owner decision | no files or route/data ownership | waived 2026-07-21; representative validation moved into `bootstrap-dotnet-platform` |
| `bootstrap-dotnet-platform` | .NET/Vue substrate, EF adoption, composed OpenAPI, Data Protection, local image/Compose roles, CI, health, structured diagnostics, and embedded Vue release-mode validation; **ADD** `modern-dotnet-platform`, `vue-frontend-application`, `delivery-and-operability` | accepted Vue decision and baseline | no product DML; exclusive migration role may create EF marker/platform tables and reviewed DDL; target web is read-only against product schemas | **sync**; direct local target boot, both DB paths, clean image, restart/recovery/diagnostic/browser/a11y/performance evidence; archive |
| `establish-bff-session-and-account-management` | ASP.NET cookie via Phoenix issuer plus non-ceremony profile/settings authorization; **MODIFY** `identity-and-access` | bootstrap, signing remediation, password/token inventory | Phoenix retains login/magic/upstream-OIDC/linking/provider/session-token ceremonies; operation/column ownership is explicit | **sync**; cookie restart persistence, continuation coexistence, settings/authorization/local-rollback evidence; archive |
| `migrate-catalog-read-api` | catalog BFF/UI and catalog `/api/v1` reads; **MODIFY** `catalog-management`, `public-api` | bootstrap, BFF session, baseline catalog contract, closed local G9 | offline/local differential comparison; no catalog writer | **sync**; differential contract/query-plan/UI/a11y/performance and whole-feature route/spec switch; archive |
| `migrate-catalog-ingestion-operations` | import/pricing/signals/admin API/UI/durable jobs; **MODIFY** `catalog-management`, `analytics-and-operations`, `modern-dotnet-platform`, `delivery-and-operability` | catalog reads; scheduler evaluation is this child's entry task | global writer/scheduler; one local feature-wide switch only | **sync**; engine selection, atomic dispatch/reconciliation, diagnostics/recovery commands, failure injection, full import, audit parity, one scheduler, rollback; archive |
| `migrate-collection` | collection BFF/UI and `/api/v1` reads/writes; **MODIFY** `collection-management`, `public-api` | BFF session, catalog read | one local feature-wide switch | **sync**; grouped/data/API/UI/IDOR/reconciliation/write rollback; archive |
| `migrate-analytics` | snapshots/entitlement/usage/product projections/admin UI; **MODIFY** `analytics-and-operations` | BFF session, collection | one local feature-wide switch | **sync**; result/entitlement/diagnostics/recovery parity; archive |
| `migrate-decks-and-import` | deck domain/import/Vue workspace; **MODIFY** `deck-management-and-import` | BFF session, catalog read | one local feature-wide switch | **sync**; transaction/fingerprint/UI/readiness/rollback parity; archive |
| `port-mtg-rules-kernel` | pure C# rules/capability library; **MODIFY** `mtg-rules-capabilities` | baseline and bootstrap | pure fixtures; safe parallel lane | **sync**; golden action/replay/redaction/hash/version/unsupported/performance proof; archive |
| `migrate-commander-playtesting` | ephemeral sessions/Vue playtester; **MODIFY** `commander-playtesting` | BFF session, decks/import, rules kernel, approved G8 local topology | exactly one local web process; restart loses ephemeral sessions by design | **sync**; deterministic/security/a11y/resource/restart-loss/local-rollback evidence; archive |
| `cut-over-identity-provider` | Phoenix ceremonies to ASP.NET/OpenIddict, clients/keys/tokens/linking, forced local reauth, immediate legacy-token invalidation and coexistence-adapter removal; **MODIFY** `identity-and-access`, `public-api` | every application feature on .NET and Phoenix feature rollback formally closed | global identity control plane; one local switch only | **sync** after old-token 401/new-token success; conformance/client/JWKS/reauth/PONR evidence; archive |
| `cut-over-and-retire-phoenix` | exact tested local image, Compose build/bootstrap/restart/smoke/restore, runtime retirement/current topology; **MODIFY** `modern-dotnet-platform`, `vue-frontend-application`, `delivery-and-operability`, `current-state-documentation` | all feature children plus archived identity and current-state-documentation children, therefore no legacy coexistence adapter | previous compatible .NET revision only; pre-PONR dump is offline data-recovery input, never Phoenix application rollback | **sync**; full local validation/restore, Phoenix/runtime docs removed; archive |
| `purge-legacy-auth-secrets` | raw Boruta secrets/tokens/codes/private keys, local dump/volume/key-file disposition, rollback-snapshot retirement, and approved contract schema cleanup; **MODIFY** `identity-and-access` | Phoenix retirement archived and owner-approved rollback deadline reached | exclusive migration role only | **sync**; restore-tested target successor, old-snapshot retirement, purge/revocation queries, restore-tested post-purge backup, sanitized audit retention; archive |

Dependency DAG:

```text
G1 approval
    |
    v
establish OpenSpec governance
    |
    +--> traceability + local runtime characterization --> baseline current capabilities --> current-doc curation
    |                                              |
    |                                              +--> signing remediation
    |                                              +--> Vue code spike --> bootstrap .NET/Vue
    |                                                                        |
    |                                                                        +--> BFF session/account management
    |                                                                        |       |
    |                                                                        |       +--> catalog read/API --> ingestion/operations
    |                                                                        |       +--> collection --> analytics
    |                                                                        |       +--> decks/import --------+
    |                                                                        |       +-------------------------+--> playtesting
    |                                                                        +--> rules kernel ----------------+

all application feature children + BFF/account child + closed Phoenix feature rollback
        |
        v
identity-provider/auth-ceremony cutover (local point of no return, forced reauth, old-token invalidation, adapter removal)
        |
        v
archived current-state docs + identity cutover --> retire Phoenix --> purge child creates target successor, retires legacy snapshot/secrets, and proves post-purge recovery --> verify/sync/archive umbrella
```

Enduring requirement handoff is fixed before child creation; a child may refine wording with review but may not silently drop or duplicate the assigned outcome:

| Main capability | Initial owning child | Required enduring outcomes |
| --- | --- | --- |
| `openspec-change-governance` | `establish-openspec-governance` | OpenSpec-only active authority; exact path/hash freeze of non-authoritative legacy inputs with deletion-only allowance; bounded child changes; explicit strict validation; concise co-located task evidence; independent review to closure; explicit parallel ownership; periodic coherent commits; sync/archive rules including design-declared `--skip-specs`; permanent zero-exception enforcement after curation |
| baseline product capabilities | `baseline-grimoire-current-capabilities` | verified stack-neutral identity/access, catalog, collection, analytics/operations, decks/import, rules, playtesting, public API, authorization, ownership, deterministic behavior, and recovery contracts with exact scenario evidence |
| `current-state-documentation` | `curate-current-state-documentation` | explicit authorities; implemented-state and current-local-topology truth; atomic coexistence matrix; relevance-based history; accepted-but-not-current ADR semantics; continuous path/link/secret/staleness checks; post-baseline normative conflict rule |
| `modern-dotnet-platform` | `bootstrap-dotnet-platform`, then operations modifier | right-sized .NET 10 modular monolith; enforced feature boundaries; pure game kernel; BFF/public API separation; collision-free proxy/assets and composed OpenAPI; deliberate PostgreSQL mappings; EF-only forward DDL; explicit transport failures; worker-role seam and optional pending-operation contract; later selected durable engine/atomic dispatch; durable cookie keys; evidence-gated extra infrastructure |
| `vue-frontend-application` | `bootstrap-dotnet-platform` | Vue 3/Vite single-runtime delivery; URL/Query/form/limited-Pinia/server state ownership; generated insulated browser contracts; same-origin cookie/antiforgery BFF; accessible responsive migrated workflows; bounded shared primitives; intentional refresh behavior |
| `delivery-and-operability` | `bootstrap-dotnet-platform`, then operations/retirement modifiers | immutable least-privilege local image; controlled schema role; multidimensional CI; separate health semantics; structured logs/local diagnostics and optional OTLP export; supply-chain/build evidence; later scheduler/recovery rehearsal and developer recovery commands; local browser/accessibility/security/performance gates |
| `identity-and-access` and `public-api` | baseline, then signing/BFF-session/feature/provider/purge modifiers named above | stable PostgreSQL identities/semantics; exact issuer/subject and no email auto-merge; safe legacy bcrypt/null-hash behavior; role-correct OAuth/OIDC security; compliant non-recurring key generation; characterized `/api/v1` compatibility; restart-durable, least-privilege local identity material |

The umbrella's transient delta is not an alternative home for these outcomes. Child plan review must compare its proposed delta against this handoff before apply.

### 3. .NET 10 feature-first modular monolith

The target uses the supported .NET 10 LTS line, ASP.NET Core 10, EF Core 10, Npgsql, and PostgreSQL 16. It is one backend build/image. Local Compose may run web, worker, and one-shot migration roles from that image; the migration role alone receives the DDL credential, while web/worker credentials are denied DDL. This seam is future-ready architecture, not a claim that remote roles are deployed.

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

Feature-local endpoints, services, validators, EF configurations, and tests are preferred over textbook four-layer Clean Architecture, MediatR-by-default, generic repositories, or a project per feature. Lightweight architecture tests prevent a feature from using another feature's internal endpoint, handler, or persistence namespace; cross-feature behavior uses explicit contracts or read projections. `Playtesting` may depend on `Decks` contracts and the pure `Grimoire.GameRules` library, never their persistence internals. `Catalog` owns catalog ingestion, pricing, and source-specific product behavior; `Operations` owns only durable execution coordination, audit, and operator infrastructure. Infrastructure holds adapters, not product rules. `Grimoire.GameRules` accepts only approved pure/BCL dependencies.

.NET 10 and EF Core 10 are LTS through November 2028 under the [Microsoft support policy](https://dotnet.microsoft.com/en-us/platform/support/policy) and [EF Core 10 guidance](https://learn.microsoft.com/en-us/ef/core/what-is-new/ef-core-10.0/whatsnew).

### 4. Vue 3 + Vite selected by research spike and 3-0 neutral vote

Three independent repository/primary-source research spikes used identical criteria.

| Candidate | Advocate score | Product/UX fit | Structure/tooling | Migration/maintenance conclusion |
| --- | ---: | --- | --- | --- |
| React 19.2 + Router/Vite/Query/RHF/Zod/React Aria | 43/50 | strongest ecosystem and primitives | flexible, convention-dependent | close second; more state/tool decisions for one maintainer |
| Vue 3 + Vite/Router/Query/limited Pinia/vee-validate/Zod/Reka | 42/50 | direct HEEx-adjacent component model | explicit SFCs; discipline must be configured | best balance for 13,375 LiveView lines and server-owned state |
| Angular 22 standalone/signals/CDK | 42/50 | capable for every route | strongest integrated structure | framework/cadence/cognitive weight exceeds current team need |

Neutral current-product, delivery, and .NET-architecture voters independently ranked **Vue, React, Angular**, producing a 3-0 Vue decision. Common rationale: Vue minimizes translation/maintenance weight while the BFF owns hard state; React remains the staffing/ecosystem fallback; Angular becomes attractive for a much larger frontend team.

Vue is the approved direction. On 2026-07-21 the Repository Owner waived a separate seven-working-day disposable code-spike child because the project is local-only and should spend that effort on replacement code. The first `bootstrap-dotnet-platform` slice carries the same validation escape hatch and must prove before deeper feature work:

- strict TypeScript and generated browser OpenAPI types;
- one-image same-origin routing, direct refresh, reserved route precedence, durable cookie keys, and concrete antiforgery bootstrap;
- catalog URL filters/infinite loading, concept/print detail, mobile save-and-add-another, and fixture-backed deck interaction;
- semantic Playwright at 390px and 1440px, keyboard/focus, automated and manual accessibility;
- initial JavaScript at or below 200 KiB gzip and each representative lazy route at or below 150 KiB gzip, excluding images;
- p75 LCP <= 2.5s, INP <= 200ms, CLS <= 0.1 under the approved emulated mobile profile;
- at most five retained infinite-query pages and <=20% heap growth after twenty load/evict cycles;
- zero unexpected correctness errors and no token in browser storage.

Any budget can change only before spike execution with owner approval and recorded evidence. Failure pauses broad frontend work and revises the proposal/spec through OpenSpec. On pass, an accepted Vue ADR records rationale but does not claim Vue is the current runtime until cutover.

The target uses Vue SFCs/Composition API, Vite, Router, TanStack Query, vee-validate/Zod for interaction/transport ergonomics, limited Pinia, Tailwind tokens, shared app-owned Reka wrappers, Vitest/Testing Library/MSW, and Playwright/axe. Server/domain validation remains authoritative.

### 5. Same-origin BFF, feature-owned public API, and explicit refresh/security behavior

```text
public origin / ASP.NET front door
  /app-api/**       secure cookie + antiforgery browser contracts
  /app-assets/**    Vue/Vite immutable assets during and after coexistence
  /api/v1/**        bearer resource routes, owned by their migrated feature
  /auth/**          browser login/linking/settings
  /oauth/**         current or target provider, by transition state
  /openid/**
  /.well-known/**
  /health/**
Vue static assets + SPA fallback last
        |
        +----> PostgreSQL 16

same local image, optional worker role ----> PostgreSQL 16
one-shot migration role (DDL credential) -> PostgreSQL 16
web + worker ------optional OTLP export--> configured collector
```

Vue builds with `/app-assets/` as its immutable asset base. Until Phoenix retirement, `/assets/**`, `/fonts/**`, `/images/**`, `/favicon.ico`, and `/robots.txt` remain Phoenix-owned and are proxied unchanged with their cache/compression/manifest behavior. Proxy acceptance covers both `/live/websocket` and `/live/longpoll`, reconnect, Phoenix assets, cookies/CSRF/forms, forwarded host/scheme/port/origin, and route precedence.

Each domain's `/api/v1` routes move with that domain slice, not with the late provider change. Bootstrap publishes one deterministic coexistence OpenAPI document at the current public contract URL: the ownership matrix selects exactly one source fragment per path/method; composition rejects duplicate/missing operations, unresolved references, duplicate `operationId` values, non-equivalent component collisions, inconsistent security schemes/scopes, and incorrect global server/security metadata; colliding equivalent components are deterministically namespaced or proven identical. Each feature switch atomically updates routing, its fragment, contract fixtures, and generated clients. Composition disappears only after .NET owns the complete document.

During coexistence ASP.NET establishes its BFF cookie by acting as a confidential client of the Phoenix issuer. Phoenix continues to own the login/magic-link/upstream-OIDC authorization ceremony until the identity PONR; browser tokens never enter Web Storage. The session endpoint sets the antiforgery cookie and returns a request token; unsafe requests send it as `X-CSRF-TOKEN`, refreshed on login/logout/reauthentication/account transitions. The BFF cookie carries a durable target authentication epoch that is checked against target state on every principal validation. The PONR transaction increments that epoch and clears the cookie so pre-PONR ASP.NET tickets become unusable even though Data Protection keys persist.

G6 distinguishes current human/automation compatibility clients from migration-internal registrations. The confidential BFF client and a separately least-privileged introspection caller are target-transition infrastructure, not evidence of external demand. Their exact grants, redirects, scopes, credentials, rotation, PONR transition, and removal disposition are inventoried alongside every current local client; combining them requires an explicit security rationale and equivalent least privilege.

Vue refresh uses mutation-driven Query invalidation, focus/reconnect refetch, and bounded backoff polling only while visible jobs/freshness operations are active. It stops on terminal state, navigation, cancellation, or timeout. No general background polling or SignalR is introduced initially.

### 6. PostgreSQL adoption, one DDL owner, and reproducible evidence

Both runtimes coexist on one selected PostgreSQL 16 database. Gate 0 inventories the Compose named volume plus any separately configured local database, selects the canonical state if more than one exists, and backs up every non-disposable store before mutation. One complete feature owns DML at a time. No CDC, application dual database, or unpartitioned dual writers are allowed.

The normalized schema manifest includes:

- extensions and versions, collations, required functions, tables, columns, PostgreSQL types, defaults, nullability;
- primary/foreign/check/unique constraints and normalized partial/expression indexes;
- sequences/identity state, terminal Ecto migration, permissions/roles, and fixed EF baseline marker;
- explicit exclusions for planner statistics, storage parameters, and other non-semantic noise.

Existing adoption acquires a PostgreSQL advisory lock, verifies the terminal Ecto migration and manifest hash, inserts one fixed EF marker transactionally, and releases the lock. A mismatch stops before mutation. CI compares a greenfield EF database with the real Ecto-chain-to-EF adoption path. Before adoption, a fresh custom-format dump must restore into a scratch local database with matching sanitized counts/digests and deterministic role/grant bootstrap; PITR is not required. Bootstrap replaces legacy `mix ecto.setup` DDL behavior with validation-only startup for Phoenix and target web/worker roles. After adoption, the one-shot EF migration role with its exclusive DDL credential is the sole forward DDL authority; web, worker, and Phoenix credentials must fail a DDL-negative test. Any emergency compatibility migration has one named child owner and updates both paths/manifests.

Until Phoenix feature rollback closes, every schema change follows expand/contract. Drops, renames, narrowing, in-place type rewrites, and constraints/defaults that Phoenix cannot tolerate are forbidden. Destructive contraction waits until the owning Phoenix rollback closes and requires a manifest diff plus Phoenix-on-post-migration compatibility proof for every pre-PONR expansion.

Related row counts and digests come from one repeatable-read/exported snapshot with its transaction snapshot or WAL LSN, schema-manifest version, digest-format version, and algorithm recorded. The versioned serializer defines sorted UUID/string keys, `citext`, JSONB object ordering, numeric normalization, timestamp precision/timezone, arrays, `bytea`, and nulls without exposing raw auth material. Ownership flips quiesce the affected feature writes or use a proven owner-partitioned consistent snapshot, and retain sanitized pre/post reconciliation artifacts. Anomaly checks cover case-insensitive email collisions, external identity uniqueness, FK orphans and intentionally historical non-FKs, per-copy quantity, product tiers, and at least one administrator.

Catalog import uses streaming, binary COPY/staging, set-based upserts, bounded memory, and explicit transactions rather than tracked per-row EF insertion.

### 7. Local route ownership, switch evidence, and rollback states

Current architecture owns one canonical coexistence matrix. Local route selection and database permissions/guards enforce it, and every ownership switch updates routing, enforcement tests, diagnostics, and the matrix in the same child commit. There is no traffic splitting or user-cohort canary because there is one owner-operated local application.

Local switch rules:

| Boundary | Permitted validation/switch |
| --- | --- |
| Read-only route | offline fixtures plus differential comparison against the selected local database |
| Feature writes | isolated test-database proof, backed-up local state, then one whole-feature ownership switch |
| Catalog ingestion, scheduler, identity, global admin operation | isolated synthetic write followed by one atomic local ownership switch; no mixed writers |
| Pure rules kernel | offline/shadow golden-fixture comparison |
| Playtest session | exactly one local web process; restart loss is accepted for ephemeral sessions |

Before every first write-owner, destructive-schema, or identity switch, a fresh canonical-database `pg_dump -Fc` is restored into a scratch database and matched by sanitized counts/digests; synthetic writes use isolated principals/data. The non-owner runtime must be unable to write. Every pre-identity rollback drill includes a .NET write followed by a successful Phoenix read and safe mutation. Local recovery uses route/config reversal and the tested dump/restore boundary, not a production traffic-control system.

During States B/C, identity coexistence uses operation and column ownership rather than a false accounts-wide writer claim:

| Store or ceremony | Phoenix owner until PONR | .NET owner before PONR |
| --- | --- | --- |
| `users` | password/login/email-confirmation fields and authentication metadata such as `last_login_at` | explicitly inventoried non-ceremony profile/settings fields only; column-scoped updates and concurrency tests required |
| `external_identities` | upstream sign-in and authenticated linking | read-only projection; no linking writes |
| `users_tokens` | browser session, magic-link, email-change, and linking token contexts | none; values are not copied |
| Boruta client/token/key/code tables | issuer, authorization continuation, refresh/code/access-token service | authenticated introspection consumer only |
| Browser cookies | Phoenix login/provider-ceremony cookie | distinct ASP.NET BFF cookie obtained through confidential-client OIDC |
| Account settings/authorization | authenticates the ceremony and remains compatible with target writes | migrated settings UI/API and server-authoritative policies within the frozen column/operation boundary |

The BFF-session child proves normal application login/logout, `/openid/authorize`, `prompt=login`, `prompt=none`, expired `max_age`, magic links, upstream OIDC, and single-use/replay-safe authorization continuation through the ASP.NET front door. Any newly discovered shared write blocks the child until the table/operation matrix and enforcement tests are revised.

| State | Issuer/resource validation | Application writer | Permitted rollback |
| --- | --- | --- | --- |
| A: Phoenix local current | Phoenix | Phoenix | current Phoenix revision plus selected local database |
| B: local feature migration | Phoenix; migrated .NET APIs use the fail-closed coexistence adapter where bearer validation is needed | one runtime per whole feature | route the complete feature back to Phoenix while additive compatibility passes |
| C: all application features on .NET | Phoenix issuer; .NET resource/BFF | .NET | previous .NET or whole-feature rollback until formal closure |
| Local PONR gate | owner approves closure of Phoenix feature rollback, fresh canonical dump/scratch restore, client/key/token plan, target-ticket invalidation mechanism, and forced reauth | .NET | provider switch begins |
| D: OpenIddict local current | .NET issuer/resource/BFF; Phoenix issuance is stopped, old identity artifacts and pre-PONR target cookies are invalidated, and the coexistence adapter is removed | .NET | previous compatible .NET build/schema only; the pre-PONR dump is isolated data-recovery input that must be target-migrated and re-invalidated before exposure |
| E: Phoenix removed; target-state recovery proven | .NET | .NET | previous compatible .NET build within the additive/contract window |

### 8. Local identity transition, coexistence adapter, credentials, and protocol security

During States B/C, the .NET resource server may introspect **legacy access tokens only** through authenticated local back-channel calls. This coexistence adapter is uncached, fails closed, preserves `active`, `sub`, client, scope, and expiry semantics with redacted diagnostics, and always rechecks current admin/tier/ownership in target data.

Authorization codes and refresh tokens remain serviced only by Phoenix until the local PONR; they are never imported or exchanged. At the recorded cutover instant Phoenix stops issuance, outstanding codes, refresh tokens, access tokens, and browser sessions are invalidated, the target authentication epoch advances, the owner reauthenticates, and the coexistence adapter is removed. Protocol-correct negative evidence for every old artifact plus new-login/new-token success is required in the same child. No post-cutover bridge or external-client communication program is justified by the confirmed local-only scope; discovering a real external consumer requires an explicit OpenSpec correction before cutover.

Browser sessions, 15-minute login links, 7-day email-change tokens, external-link tokens, and any other token context receive a matrix recording owner, TTL, endpoint, validation/hash secret, honor-until or invalidate/reissue decision, replay protection, and rollback treatment. At PONR the Phoenix cookie, pre-PONR ASP.NET cookie, access token, refresh token, authorization code, magic link, email-change token, and external-link token each receive a negative test at its actual endpoint: browser artifacts redirect or show an invalid/expired ceremony, bearer APIs return `401`, and protocol endpoints return the applicable OAuth error. A new login and new target token must then succeed. Legacy bcrypt support uses a composite hasher, real prefix/cost/Unicode/72-byte fixtures, wrong/no-user timing checks, atomic target rehash, null-hash passwordless behavior, and recovery.

The target uses ASP.NET cookie auth, built-in upstream OIDC handlers, the canonical user/external-identity model, and OpenIddict Server/Validation/EF stores. Data Protection keys are stored through the EF Data Protection provider in a dedicated PostgreSQL table and persist across local container restarts. Key-encryption material and OpenIddict signing/encryption credentials come from user-secrets, environment injection, or a Git-ignored mounted certificate available read-only to the local web role; the configuration seam may later support a managed secret store without adding one now.

Authorization-server conformance includes exact redirect matching, unchanged opaque `state` return, supplied `nonce` binding in the ID token, code single use, S256 and downgrade rejection, refresh rotation/family-reuse revocation, userinfo, discovery/JWKS, and no-store token responses. Confidential clients authenticate for token/revocation/introspection operations; registered public clients use the approved identification/proof allowed by the characterized G5/G6 compatibility decision. As an upstream OIDC relying party, Grimoire generates and persists transaction-specific state/nonce, validates the exact issuer and nonce, consumes the callback once, and rejects replay.

Boruta 2.3.5's generator can create 1,024-bit RSA keys while Grimoire advertises RS512. The immediate child must disable/replace every insecure generator path, audit persisted-local/seed/new-registration keys, and ensure RSA >=2,048 bits (target 3,072) or an approved alternative. Before G3 exits, only bounded localhost characterization may exercise the current provider; BFF/provider-dependent implementation and ordinary provider use are blocked. `rotate-oidc-signing-credentials` is the first identity runtime mutation after baseline. An undersized or suspected-compromised key is not automatically eligible for maximum-lifetime overlap: issuance stops, threat assessment decides immediate invalidation versus a short verify-only compatibility window, and forced reauthentication is available. See [RFC 7518 section 3.3](https://www.rfc-editor.org/rfc/rfc7518.html#section-3.3) and [RFC 9700](https://www.rfc-editor.org/rfc/rfc9700.html).

The identity child remains active through the local PONR until Phoenix issuance is stopped, all legacy sessions/tokens are invalidated, the coexistence adapter is removed, expected old-token `401` responses and successful new-token validation are proven, and the full local authentication suite passes. Phoenix runtime retirement cannot begin earlier.

Legacy auth tables are accessible only to the bounded pre-PONR coexistence/rollback role, excluded from ordinary .NET credentials, and treated as secrets in dumps/logging. `purge-legacy-auth-secrets` is created and approved before umbrella completion, with exact tables/columns, local dump/volume/key-file disposition, deadline, owner, revocation, and verification queries.

### 9. Server-authoritative ephemeral playtests

Playtests remain server-authoritative and ephemeral. An opaque owner-scoped session returns only the viewer projection/legal-action set. Commands include action/input/target IDs, state hash/version, and idempotency key. Hidden zones and AI-only state never serialize.

This program supports exactly one local web process and accepts loss of ephemeral playtests on restart. Any future multi-instance deployment requires a separate state-store/topology OpenSpec change. Redis/database persistence/SignalR is not assumed.

### 10. Durable jobs preserve atomic intent

Hangfire PostgreSQL is the leading candidate but must prove .NET 10/PostgreSQL 16 support, maintenance, licensing, retries, timeouts, cancellation, uniqueness, stale recovery, timezone/misfire behavior, web-only enqueue, worker-only execution, and logical single schedule ownership. Quartz persistent storage is the single fallback.

Business state and durable work intent commit in one PostgreSQL transaction. Either the scheduler enlistment uses that transaction or an app-owned pending-operation row plus idempotent dispatcher/reconciler closes the crash gap. Failure injection between commit and enqueue must recover without loss/duplication. Payloads are small/versioned, handlers idempotent, and delivery is at least once.

### 11. Current-state documentation and OpenSpec sync

| Information | Canonical owner |
| --- | --- |
| Normative current behavior | `openspec/specs/**` |
| Active scope/design/tasks | `openspec/changes/**` |
| Public wire syntax | generated OpenAPI within main behavioral requirements |
| Implemented architecture/current local topology | current architecture docs and coexistence matrix |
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
| MTG rules `Source Policy` | implemented fact plus durable legal/provenance decision | `mtg-rules-capabilities / Versioned Rules And Banlist Provenance Without Verbatim Redistribution` → rules child | parser/schema/snapshots and digest/source/failure/local/URL tests | retain provenance/no-verbatim policy and concise ADR; dated source URL is historical |
| MTG rules `Public Interfaces And Data Contracts`, M2/M4-M9, engine/scenario validation rows | implemented fact | `mtg-rules-capabilities / Pure Snapshot-Bound Deterministic Kernel Contracts` → rules child | current rules modules/tests for immutable snapshots, viewer projections, action/state hashes, replay provenance | retain stack-neutral contract and purity; verify names against code before sync |
| MTG rules commander storage/construction interface and M3 | implemented fact | `deck-management-and-import / Commander Construction, Command-Zone Separation, And Banlist Readiness` → deck child | commander storage, validation/report/context, deck/LiveView tests | retain ownership/count/partner/banlist semantics; delete after sync |
| MTG rules Out of Scope, Validation Matrix, Conformance Ledger, explicit-unsupported assumption | implemented partial-conformance boundary; ledger statuses are not authority | `mtg-rules-capabilities / Explicit Partial Conformance And Unsupported Behavior` → rules child | capability/readiness/unsupported tests and regenerated vectors | retain supported/unsupported behavior without importing stale pending rows or claiming completeness |
| Commander coverage M1 and selected-deck baseline Scope/Summary/groups/order | implemented inventory; committed counts/IDs are stale | `mtg-rules-capabilities / Regeneratable Deterministic Capability Coverage Inventory` → rules child | classifier/requirement/coverage task/tests and regenerated manifest | retain generator/digest; no local UUID or 338/243 count is normative |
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
| `/users/register` redirect | browser compatibility route | identity/access baseline; BFF-session/provider children | preserve through provider cutover; remove only in versioned/deprecation change with route evidence |
| Phoenix `/assets`, `/fonts`, `/images`, `/favicon.ico`, `/robots.txt`, `/live/websocket`, `/live/longpoll` | root static and LiveView coexistence contract | platform baseline; `bootstrap-dotnet-platform` | proxy unchanged while Phoenix lives; Vue uses `/app-assets/**`; remove proxy only after retirement evidence |
| public `/api/openapi` document | one current generated external contract | public API baseline; bootstrap composition and each feature child | publish one composed path/method-complete document during split ownership; simplify only after full .NET ownership |
| Phoenix authorization continuation and login cookie | required by `prompt`, `max_age`, magic-link and upstream-OIDC ceremonies | identity/access baseline; BFF-session and provider children | preserve in Phoenix through PONR with distinct ASP.NET cookie; retire only after ceremony transfer/replay tests |
| persisted `analytics_access` | superseded by authoritative `product_tier` | analytics baseline; `migrate-analytics` | keep Phoenix-readable through feature rollback; contract in later schema cleanup |
| `Action.input_keys` atom/string behavior | legacy internal/serialized action compatibility | rules baseline; `port-mtg-rules-kernel` | preserve string JSON/replay contract; internal atom form may disappear after golden parity |
| grouped collection `quantity` alias | documented `/api/v1` compatibility | public API/collection baseline; `migrate-collection` | preserve for v1 until separately versioned deprecation |
| unknown-finish/manual collection repair | protects legacy physical-copy data | collection baseline; `migrate-collection` | preserve/migrate with data reconciliation; remove only after zero applicable rows and approved behavior change |
| admin/analytics recovery Mix tasks | current recovery/operator seams | operations/analytics baseline; relevant child | replace with tested .NET CLI/admin diagnostics and recovery commands before Mix removal |
| full/default catalog selection/readiness | current catalog startup and playtest gate | catalog and playtest baseline | preserve until equivalent target evidence exists |
| bcrypt/password controller surface | potentially latent login compatibility | enduring legacy credential requirement; accounts child | inventory hash usage; keep composite verifier until sunset change and recovery proof |
| browser sessions/login/email-change/link tokens | distinct TTL/replay contexts | identity/access baseline; accounts/provider children | per-context matrix before accounts apply; force reauth/reissue at approved cutover |
| Boruta raw token/client/key tables | active provider and rollback material, also secrets | identity/security requirement; provider/purge children | restricted until hard deadline; revoke/purge after the local rollback snapshot and retained secret-bearing copies are retired |
| Oban IDs/audit links | business audit history | operations baseline; ingestion/operations child | retain historical IDs; introduce neutral target job ID without rewriting history |

Any newly discovered compatibility seam blocks legacy deletion until it is added here or handled through an explicit correction change. A symbol named “legacy” is not presumed removable.

## Transition Plan and Program Gates

### Gate 0: Approval, local characterization, and thresholds

Order is fixed: approved G1 and completed umbrella rereview → OpenSpec governance plus non-mutating local characterization → only the decisions required by the next dependent child → dependent child approval. Governance is the sole child allowed to create/apply while Task 1.2 remains open; every baseline, runtime, data, or credential child waits for its stated characterization gates. Characterization covers local data, clients, keys, tokens, mail, routes, schema, jobs, OIDC, browser flows, synthetic performance, and compatibility surfaces. The Compose database and any separately configured local database are compared before selecting canonical state.

Recovery evidence is store-specific: every data-bearing PostgreSQL database uses `pg_dump -Fc`, scratch restoration, sanitized count/digest comparison, and deterministic role/grant bootstrap because logical dumps omit cluster globals; catalog caches and deps/build volumes are disposable only after clean rebuild proof; file/key stores require checksum plus copy/restore proof. Later evidence-dependent G4/G7/G10/G11 rows remain open with named owners, defaults, and triggers until their stated child gate. G8 is already fixed to one local web process.

#### Gate-0 characterization closeout (2026-07-20)

Gate-0 evidence was gathered without mutating the canonical database. Mutating API and browser probes ran only against scratch restores. Temporary dumps, databases, containers, credentials, file copies, and cache-rebuild volumes are destroyed after independent review; no secret-bearing evidence enters Git.

| Dimension | Reproducible evidence | Disposition |
| --- | --- | --- |
| Local stores and canonical selection | The mapped Compose PostgreSQL 16.13 cluster is the only reachable Grimoire server. `grimoire_dev` is canonical at 1,691,884,567 logical bytes. It contains 2 users, both administrators, one free and one premium; 37,539 Oracle cards; 114,370 prints; 298 collection rows; 4 decks, 354 entries, and 4 commanders; 8 historical Oban jobs; and no external identities. `grimoire_test` is a 12,205,079-byte empty test store. Unrelated Platform/VMS databases in the shared developer cluster were explicitly excluded and untouched. | Canonical `grimoire_dev` is durable. `grimoire_test` is reproducibly disposable. No separately configured Grimoire database was found. |
| One-snapshot data and anomaly proof | A read-only exported snapshot at WAL LSN `2/F54F43D0` fed both the custom-format dump and `gate0-v1-jsonb-sha256` sanitized state digests. The 106,790,056-byte mode-`0600` dump has SHA-256 `31b7d4e17239e893d15f33086a73fd3b04acc25a83c7ec7fdea147f68ad82edc`. Source and fresh-cluster state hashes match at `252cf6e7bddf037515cffdaf3da8faa3b227f7506d09a04cca0e61f336dd75be`. Duplicate case-folded emails, duplicate external issuer/subjects, collection-user or catalog-print orphans, and nonpositive quantities are all zero. | G2 preservation evidence is complete. The dump contains identity secrets and is temporary recovery evidence, not a retained repository artifact. |
| Fresh-cluster recovery fidelity | The snapshot restored with `--exit-on-error --single-transaction` into an otherwise fresh PostgreSQL 16.13 container after deterministic creation of a UTF-8, `en_US.utf8` database owned by the sole custom role, `postgres`. Normalized database/role/membership/schema/object/column/constraint/index/default-ACL/extension/sequence/migration metadata matches at SHA-256 `b7a4edac826cda929fd3c41b8cfe42abb3c1235b1ea4081bd528394b32580885`; `citext`, `fuzzystrmatch`, `pg_trgm`, `pgcrypto`, and `plpgsql` versions/owners match; and the only sequence remains `12, is_called=true`. PostgreSQL re-rendered equivalent array casts, but the normalized definitions are identical. Health, JWKS, authenticated collection read, and an isolated no-op write all pass against the fresh restore. | Logical backup plus the explicit database/role bootstrap is the current recovery boundary. Same-cluster restore evidence alone is insufficient and is not used for closure. |
| Migration-ledger anomaly | Canonical and test databases have 42 applied versions through `20260602170000`; a clean checkout has 41 through the same head. The sole extra existing-state version is `20260402130000`, the historical recognition-retention create migration deleted when tracked migration `20260601120000` became the clean-path drop/no-op boundary. Clean and restored terminal schemas match semantically. | Baseline this as an existing-state tombstone. EF adoption must accept exactly the reviewed 41-version greenfield set or 42-version existing set and reject any other difference. |
| Rebuildable and retained caches | Empty dependency/build volumes reconstructed all 170 application modules and assets from locked inputs; an independently empty catalog build path also compiled. An empty catalog cache plus clean database bootstrapped 37,474 Oracle cards and 114,166 prints from the committed seed. Present named caches are `build`, `deps`, and `catalog-build`; declared `catalog-sync-build`, `e2e-node-modules`, and `pnpm-store` volumes are absent. The sync build is the same locked Mix build class proven by the empty alternate build path; Node modules and the pnpm store reconstruct from the pinned package manager and frozen lockfile in an isolated clean directory. The roughly 4 GB host Scryfall cache contains eight historical bulk snapshots whose exact bytes may no longer be downloadable, so it remains retained but non-authoritative. A no-cache Dockerfile attempt was not counted because registry metadata timed out before source build began. | All declared build/dependency/Node stores are disposable or absent with a clean reconstruction path. Historical download cache is retained until the documentation-curation child records its final disposition; database recovery never depends on it. Clean-image proof remains owned by the bootstrap/retirement children. |
| File, key, and ignored stores | No PEM/PFX/JWK key file exists in the Grimoire repository, configured mounts, or discovered runtime stores outside PostgreSQL. The 512-byte ignored environment file and the 97,269-byte collection export each passed checksum-equivalent copy/restore through mode-`0600` copies. The source environment file is mode `0644` and contains one unreferenced third-party API-key variable; it is neither a Grimoire capability nor migration input and requires local owner removal rather than copying. The collection export has no import path and is supplementary personal evidence, not recovery. Roughly 13 GB of ignored retired recognition artifacts and an empty orphan recognition volume are non-runtime legacy evidence, not blanket-delete candidates before curation. OAuth keys/tokens are covered by the secret-bearing database restore. | File stores are inventoried and preserved without publishing contents. G11 owns eventual secret-copy/dump disposition; documentation curation owns isolated vestigial-artifact decisions. |
| Identity, mail, and jobs | Canonical state has one seeded public Swagger PKCE client, seven scopes, no OAuth token rows, 5 login and 11 session token rows, no external identities, and a 1024-bit RSA signing key. The dev mailbox is process-memory only; token hashes remain in PostgreSQL. Oban runs in the Phoenix web process with distinct `catalog_refresh`, `catalog_signal`, and `pricing_refresh` queues/cron. Canonical history was 6 completed plus 2 discarded jobs, and the configured seven-day pruner removed all eight after scratch application startup while linked business audit rows remain. The unprovisioned Keycloak sidecar has no volume or realm/client bootstrap and Compose does not forward interop provider settings, so it is discovery-only and disposable. | G3 remains blocking for immediate post-baseline signing remediation. Current mail loss, token durability, seven-day job-row history, durable business audit rows, and discovery-only Keycloak are baseline facts, not target recommendations. |
| HTTP and generated contract | Within the intended public REST comparison scope—`GET /api/health` plus `/api/v1/**`—runtime and generated OpenAPI have one path/method difference: runtime-only `PUT /api/v1/cards/{id}`. Authenticated black-box probes prove `PUT` and documented `PATCH` both return `200` through the same partial-merge action; unauthenticated calls both return the same `401`. Existing tests cover only `PATCH`. The shared documented write schema also misstates runtime: create defaults omitted `condition` to `near_mint`, requires `catalog_print_id` for MTG or `name` for non-MTG, and requires `quantity` plus `finish`; updates permit every field to be omitted subject to validation of the resulting state. Browser, docs, OAuth/OIDC, LiveView, and development routes are deliberately outside this REST document. | G5's compatibility decision closes by preserving both verbs as partial merges. Implementation acceptance remains open until normalized router/OpenAPI parity, unique operations for both verbs, split create/update schemas, minimal-body omitted-field preservation, create-default/conditional-identity behavior, and matching `200`/`401`/missing-scope `403`/owner-scoped `404`/invalid-state `422` envelopes are fixture-tested before collection ownership switches. Removing or changing either verb later requires its own OpenSpec API change. |
| Client and automation set | Database, environment, repository, Swagger, and test inspection found only the seeded Swagger client; no access tokens, manual client rows, active external provider, tracked personal automation, hosted consumer, or external compatibility population exists. This agrees with the owner-confirmed local-only hobby scope. | G6 closes for the current set: preserve the documented provider capability and Swagger client contract, while later migration-only BFF/introspection clients remain separately least-privileged and disposable. |
| Browser behavior | The repository has 18 Chromium/one-worker Playwright tests. Against the fresh restore, a six-test representative run passed stylesheet, Swagger, theme, and sticky-header journeys but exposed two stale assertions: current home copy differs, and current pack-add remains in catalog detail rather than navigating to `/cards/new`. Catalog probes passed browse/filter/detail foundations, then exposed exact-dataset assumptions such as expecting one Lightning Bolt result when canonical state correctly returns two. No server crash or unexpected HTTP error occurred. Static route/controller/LiveView inspection plus the 777-test ExUnit inventory characterizes authenticated settings, admin/jobs, deck/import/playtest, logout/session, OAuth authorization, and external-OIDC boundaries, but Gate-0 did not claim real-browser proof for them. | Runtime behavior and current data outrank stale assertions. Before baseline sync, the baseline child must mark those high-risk journeys as verified through deterministic current-behavior fixtures or explicitly non-normative; later UI children replace brittle exact-dataset/copy/navigation claims. |
| Equal-resource synthetic performance | Current source ran against the fresh restore with both app and database limited to 2 CPUs, 2 GiB RAM/no swap, and 256 PIDs. With warm cache, concurrency 5, 10 warmups, and three independent 50-request catalog-page repetitions, all responses were 274,249 bytes with zero failures: 1.05–1.06 requests/s, p50 4.620–4.695 seconds, and p95 4.902–5.093 seconds. Three 200-request health controls produced 7,384–7,904 requests/s, p50 below 1 ms, and p95 1–2 ms. Critical count and first-page plans took 497 ms and 948 ms respectively; the app peaked at 338,767,872 bytes. The exact non-secret replay metadata and all results are retained in `fixtures/gate0-performance-manifest.json`. | These are local synthetic dev-runtime results, not production claims or the final framework comparison. The Vue spike must create twin restores from one contemporaneous snapshot and rerun Phoenix plus the candidate release-mode target with the retained workload, resource, repetition, percentile, plan, and zero-error contract. |

The current Compose configuration publishes web, PostgreSQL, and development Keycloak ports beyond loopback while using local default credentials and an unauthenticated dev mailbox. The approved program therefore relies on a trusted-machine/firewall boundary today; target local Compose must bind sensitive development services deliberately and must not represent this as hosted security.

### Gate 1: Baseline, security, governance, and docs

- Establish and archive OpenSpec governance before any runtime implementation child merges.
- Finish section-level legacy mapping before baseline sync.
- Create/verify/sync/archive current product specs.
- Audit and eliminate current insecure key generation before further provider-dependent local use.
- Curate current docs, accepted decisions, coexistence matrix, and isolated legacy deletion after baseline.

### Gate 2: Vue decision and target substrate

- Treat the completed 3-0 Vue research vote and 2026-07-21 owner decision as the frontend selection gate.
- Bootstrap .NET/EF/Data Protection/local image/Compose roles/CI/health/structured diagnostics immediately, with the representative Vue browser/accessibility/performance checks embedded in the first executable slice.
- Proxy validation includes `/live/websocket` and `/live/longpoll`, reconnect, reserved `/app-assets/**`, unchanged Phoenix static namespaces/cache/compression/manifests, existing Phoenix session/CSRF, forwarded host/scheme/port/origin, distinct cookie names, reserved routes, direct navigation, form submission, login/logout, and representative LiveViews through the ASP.NET origin.
- Publish the deterministic composed public OpenAPI document and establish the ASP.NET BFF cookie through Phoenix confidential-client OIDC before any authenticated browser slice.

### Gate 3: Feature slices while Phoenix remains issuer

- Establish the BFF-session/account-management boundary first, while Phoenix retains login/magic/upstream-OIDC/linking/provider ceremonies.
- Close G9 before the first route-ownership switch with a fresh canonical-database dump/scratch restore, reversible route/config control, clean restart, route-specific browser/API smoke, zero unexpected errors, and diagnostic review. Repeat the fresh dump/restore before every later first write-owner switch; G2 separately governs schema adoption and G10 governs identity backup.
- Move each domain's BFF and `/api/v1` resources together.
- Use the pre-PONR fail-closed token coexistence adapter where needed, the canonical ownership matrix, one writer, differential fixtures, reproducible local benchmarks, and whole-feature local switches.
- Port rules independently; playtesting waits for both deck and rules children.

### Gate 4: Close Phoenix feature rollback, then local identity PONR

- Complete all application routes on .NET while Phoenix still issues tokens.
- Perform a fresh canonical-database dump/scratch restore, legacy-token/client/key inventory, target authentication-epoch proof, forced-reauth acceptance, and owner approval.
- Close Phoenix feature rollback explicitly, then switch OpenIddict/issuer/session control. After this point, rollback is only to a compatible .NET revision.
- Keep the identity child open until Phoenix issuance stops, all old local sessions/tokens are invalidated, the coexistence adapter is removed, and old-token `401`, new-token, and full authentication evidence passes.

### Gate 5: Retirement and secret purge

- Begin only after the identity child and coexistence adapter are closed; rebuild from a clean checkout, bootstrap/restart/smoke the exact tested local .NET image, rehearse .NET rollback and local restore, update current docs, and remove Phoenix runtime/tooling.
- After the owner-approved rollback deadline, the purge child creates and restore-tests a target-state successor backup, retires the secret-bearing pre-PONR snapshot and approved legacy copies, purges obsolete auth secrets/tables, and creates and restore-tests a post-purge backup before deleting superseded secret-bearing backups.

## Validation and Performance Evidence

Every child records exact commands. Shared evidence classes are strict OpenSpec, current Phoenix baseline, PostgreSQL greenfield/adoption, backend/unit/rules/integration, frontend/type/component/build, API/OIDC positive and adversarial contracts, local image/supply chain, browser/a11y, jobs/diagnostics, data reconciliation, local recovery, and synthetic performance.

Every benchmark uses a committed or generated manifest containing dataset/catalog digest, database state, warm/cold cache mode, CPU/memory/container limits, concurrency/request mix, warmup, duration, repetitions, percentile calculation, critical query plans, and import peak memory/elapsed time. Browser evidence additionally records browser/build versions, viewport, network and CPU profile, asset/data cache state, sample count, measurement tool/method, JavaScript chunks, DOM/query-page retention, and heap collection procedure. All results are labeled local synthetic evidence; this program makes no RUM or production-SLO claim. Correctness runs allow zero unexpected errors.

Diagnostic gates follow the dependency they measure: readiness/schema mismatch and structured HTTP error/latency logs precede the first route; legacy introspection/authentication anomaly diagnostics precede BFF use; queue age/failure visibility, retry/reconcile commands, and stale-operation coverage precede the operations writer switch. Health checks, local troubleshooting/recovery commands, and failure-visible UI/log evidence are required; an alerting/paging backend is not.

Initial comparative guardrails, changeable only before a child benchmark with owner evidence: read p95 no more than 10% slower, write p95 no more than 15% slower, and batch/job throughput at least 90% of Phoenix at equal resources. The Vue-specific budgets are in Decision 4.

## Risks / Trade-offs

- **Divergent or accidentally deleted local databases/volumes** → compare native and Compose state, select the canonical store, and prove custom-format dump/restore before mutation.
- **A local dump becomes stale between ownership switches** → create and scratch-restore a fresh canonical dump before every first write-owner, destructive-schema, or identity switch.
- **Unknown retained local state** → no data-, writer-, or identity-dependent child apply until the gate register has evidence/approval.
- **Weak-key recurrence** → replace the generator, audit seed/registration/persisted-local paths, and block provider-dependent use rather than rotate rows only.
- **LiveView proxy breakage** → bootstrap proves WebSocket/assets/cookies/CSRF/forms/reconnect through the public origin.
- **Shared-DB drift** → one DDL owner, advisory-lock adoption, manifests, both DB paths, one DML writer.
- **Unsafe mixed writes** → whole-feature local switches, route/permission enforcement, isolated synthetic writes, and atomic flips for global writers.
- **Identity rollback asymmetry** → provider switch is an explicit owner-approved PONR after Phoenix feature rollback closes; afterward Phoenix is never an application rollback, and any offline pre-PONR recovery input must be target-migrated and identity-invalidated before exposure.
- **Coexistence adapter survives cutover** → pre-PONR access-only, authenticated, uncached, fail-closed, no refresh/code import, and mandatory removal with old-token invalidation.
- **Rules compile but differ** → isolated child and golden semantics, not translation confidence.
- **Catalog import overwhelms EF** → COPY/staging/set operations and full-seed benchmark.
- **Durable job crash gap** → atomic intent plus failure-injected reconciler proof.
- **Vue simplicity becomes state sprawl** → strict ownership, budgets, code spike, architecture review.
- **Single-maintainer fatigue** → thin umbrella, bounded children, parallel disjoint lanes, periodic coherent commits, pause after every archive.
- **Docs lie or duplicate** → current ownership matrix, sync-only main specs, accepted-but-not-current ADR policy.

## Decision and Approval Register

This register is the only umbrella approval ledger; child changes link to the applicable row.

| ID | Decision/gate | Default | Accountable approver / reviewer | Required evidence | Blocks | State / approval date |
| --- | --- | --- | --- | --- | --- | --- |
| G1 | Move beyond planning in the local-only program | local characterization and bounded child apply; no remote deployment authority | Repository Owner; broad review | strict artifacts, no-material-feedback closeout, and recorded scope | child apply; runtime/data/credential changes still require their own gates | **approved 2026-07-20** |
| G2 | Local state-store and preservation scope | every discovered data-bearing PostgreSQL store is non-disposable; caches/build stores require rebuild classification | Repository Owner; data reviewer | selected canonical target, inventory/counts/digests/anomalies, `pg_dump -Fc` scratch restore, deterministic role/grant bootstrap, file/key copy-restore, disposable-cache rebuild | baseline data assertions/bootstrap mutation | **closed 2026-07-20**; canonical source, one-snapshot fresh-cluster recovery, metadata/sequence fidelity, file copies, and cache classifications recorded above |
| G3 | Signing remediation | RSA target 3,072; min 2,048; insecure generator removed; only bounded localhost characterization before exit | Repository Owner; security reviewer | persisted-local/seed/registration modulus and conformance proof | BFF/provider-dependent implementation and ordinary provider use | **closed 2026-07-21**; canonical RSA-3,072/RS512 state retained and further legacy hardening frozen with four owner-accepted local-only P2s |
| G4 | Frontend selection | Vue selected 3-0 | Repository Owner; frontend/architecture review | research record plus representative executable bootstrap validation | bootstrap/frontend slices | **closed 2026-07-21**; standalone code-spike child waived and validation folded into bootstrap |
| G5 | `/api/v1` ambiguities/support | preserve characterized behavior; retain both generated PUT and documented PATCH card updates as partial merges | Repository Owner; API reviewer | normalized router/OpenAPI parity; unique documented PUT/PATCH operations; minimal partial bodies preserving omitted fields; create defaults and conditional identity; matching `200`/`401`/`403`/`404`/`422` fixtures | collection API ownership switch | **decision approved 2026-07-20**; implementation acceptance remains pending and blocking |
| G6 | First-party provider and client set | retain the documented local capability; current human/automation compatibility set is the seeded Swagger client; migration-internal BFF/introspection clients are separately least-privileged | Repository Owner; security/product review | every local client/token/personal automation plus internal-client grants/redirects/scopes/secret lifecycle/PONR disposition | provider child | **approved 2026-07-20 for the current set**; one seeded public client, zero access tokens, and no other local/tracked/hosted consumer found |
| G7 | Scheduler | Hangfire PostgreSQL; Quartz fallback | Repository Owner; operations reviewer | ingestion-child entry evaluation, acceptance matrix, and failure injection | operations writer switch | pending until ingestion child entry |
| G8 | Local playtest topology | exactly one local web process; ephemeral sessions are lost on restart | Repository Owner; operations/security review | confirmed local-only topology and explicit ephemeral-state contract | playtest child approval | **approved 2026-07-20**; future multi-instance use requires a new change |
| G9 | Local route-switch recovery | fresh restore-tested canonical dump at the initial route gate and before every later first write-owner switch; reversible pre-PONR route control | Repository Owner; data/operations reviewer | scratch restore, route-control rehearsal, clean restart, route-specific browser/API smoke, zero unexpected errors, diagnostic review | first route ownership and every later write-owner switch | pending |
| G10 | Local identity point of no return | forced reauth through target authentication-epoch increment, immediate old-artifact invalidation/adapter removal, post-PONR .NET-only rollback | Repository Owner; security/data review | all features target-owned, fresh dump/scratch restore, complete current/internal client and identity-artifact plan, protocol-correct negative matrix, explicit owner acknowledgement | provider cutover | pending |
| G11 | Local legacy-auth purge | purge child owns legacy snapshot disposition after rollback deadline and successor-backup proof | Repository Owner; security/data review | table/column/dump/volume/key-file/deadline/revocation queries, restore-tested target successor, post-purge restore test, retained-copy disposition | umbrella archive | pending |

## Review Closeout Summary

Independent discovery covered the current runtime, legacy plans, .NET, React/Vue/Angular, data/API/auth, delivery, and documentation. Material findings were incorporated across lifecycle/task authority, transient versus enduring specs, API and account ownership, identity rollback, weak-key recurrence, DDL/digest ownership, job atomicity, proxy/static/OpenAPI coexistence, traceability, compatibility surfaces, reproducible local performance/diagnostics, and documentation authority. After the owner clarified the local-only hobby scope, four independent lanes audited topology, Gate-0 evidence, production-only assumptions, and the first governance child. Four exact-diff reviewer lanes then completed fix-and-rereview loops covering broad OpenSpec semantics, data/recovery, identity/security, and execution sequencing.

| Final reviewer lane | Incorporated disposition | Status |
| --- | --- | --- |
| Broad OpenSpec semantics and executability | transient `--skip-specs` umbrella; exact child capability/archive ownership; governance-first sequence; staged approvals; section-level ledger; correct archive/commit ordering | no further material feedback |
| Data, public API, authentication, and identity security | exclusive DDL role; expand/contract; per-switch backups; target auth epoch; protocol-correct invalidation; internal-client lifecycle; .NET-only PONR; successor-backed secret purge | no further material feedback after fix-and-rereview |
| .NET, frontend integration, delivery, and operations | BFF-session prerequisite; collision-free assets/LiveView transports; composed OpenAPI; staged scheduler/atomic intent/diagnostics; local topology and performance evidence | no further material feedback after fix-and-rereview |
| Documentation authority and curation | current/accepted/implemented authority; exact frozen legacy exception; section-level fact/intent disposition; atomic corpus/allowlist removal; permanent zero-exception enforcement | no further material feedback after exact-diff broad rereview |
| Local-only topology and proportional operations | no hosted footprint; every discovered local data-store inventory; store-specific recovery; one-process topology; whole-feature switches; no traffic/HA/on-call/RUM/bridge ceremony | no further material feedback after fix-and-rereview |

Gate-0 implementation/evidence review separately covered fresh-cluster recovery fidelity, migration-ledger disposition, file/cache classification, runtime/auth/job/mail boundaries, API method and schema drift, browser contradictions, and equal-resource measurement. Material findings required the exported-snapshot dump, fresh-cluster role/bootstrap comparison, metadata normalization, sequence proof, and explicit stale-test dispositions above. Recovery/data, API/contract, runtime/browser, and performance rereviews each closed on 2026-07-20 with no remaining P0/P1/P2 findings and no further material feedback.

Plan-review gate status: **closed with no remaining P0/P1/P2 findings and no further material feedback, including the 2026-07-20 local-only amendment**. Implementation/evidence review remains mandatory in every child before its archive.
