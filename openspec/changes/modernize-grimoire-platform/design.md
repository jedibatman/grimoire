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
- development-oriented containers, useful CI but no production delivery path, and a process-only health endpoint;
- a clean `mix precommit` baseline on 2026-07-17, with observed warnings confined to dependencies.

Authority changes across the lifecycle:

1. Before current-capability baselining, code, schema, tests, generated OpenAPI, and reproducible runtime behavior are **observed implementation evidence**. Legacy plans are only claims to verify.
2. After a capability is verified and synced, its main OpenSpec spec is normative. Code, tests, generated contracts, and runtime behavior become implementation evidence; a mismatch is a defect, incomplete change, or explicitly proposed behavior change.
3. Current-state docs explain what is deployed without overriding specs or generated wire syntax. Git remains raw implementation history; authentic OpenSpec archives are structured change history.

Implementation approval is pending. This change is apply-ready as a program contract, but every runtime, data, routing, documentation-removal, credential, and production action remains unchecked in `tasks.md`.

## Goals / Non-Goals

**Goals:**

- Replace bespoke change tracking with an enforceable OpenSpec lifecycle.
- Establish verified stack-neutral current capabilities before rewriting behavior.
- Define a right-sized .NET 10 and Vue 3 target.
- Preserve user, data, API, identity, rules-engine, job, and browser behavior intentionally.
- Migrate through reversible vertical slices with one writer and an explicit identity point of no return.
- Make the target production-operable, observable, secure, testable, and recoverable.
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
| `establish-openspec-governance` | OpenSpec pin/CI/AGENTS/review/task/commit rules plus frozen legacy allowlist; **ADD** `openspec-change-governance` | G1 approval | tooling/docs only; must merge before any implementation child | **sync**; strict active/main validation rejects new/modified bespoke artifacts while allowing only the hashed non-authoritative legacy corpus; archive |
| `baseline-grimoire-current-capabilities` | verified stack-neutral behavior; **ADD** `identity-and-access`, `catalog-management`, `collection-management`, `analytics-and-operations`, `deck-management-and-import`, `mtg-rules-capabilities`, `commander-playtesting`, and `public-api` | governance, approved traceability map, characterization | specs/fixtures only; may parallel non-mutating live inventory | **sync**; every retained fact mapped or explicitly non-normative; archive |
| `rotate-oidc-signing-credentials` | current generator removal/key audit/rotation/S256; **MODIFY** `identity-and-access` | governance, baseline identity spec, live key/client inventory | current Phoenix identity implementation only; release blocker | **sync**; no seeded/new/live weak key and adversarial protocol/security proof; archive |
| `curate-current-state-documentation` | current docs/ADRs/ownership matrix/legacy deletion and allowlist removal; **ADD** `current-state-documentation` | governance, baseline, completed section-level disposition | docs only; deletion is isolated; runtime remains Phoenix | **sync**; corpus and temporary allowlist removed atomically, no bespoke references, strict docs/current-runtime checks; archive |
| `validate-vue-platform-spike` | disposable ASP.NET/Vue production-shape proof; no enduring capability delta | baseline contracts and owner-approved spike budget | isolated spike paths; no production route/data ownership | **`--skip-specs`**; mandatory performance/security/a11y/maintainability evidence and keep/change decision; archive |
| `bootstrap-dotnet-platform` | .NET/Vue substrate, EF adoption, proxy, composed OpenAPI, Data Protection, image, CI, health, OTLP; **ADD** `modern-dotnet-platform`, `vue-frontend-application`, `delivery-and-operability` | Vue keep decision and baseline | no product DML; exclusive migration role may create EF marker/platform tables and reviewed DDL; web is read-only against product schemas | **sync**; proxy, both DB paths, immutable image, telemetry/operations evidence; archive |
| `establish-bff-session-and-account-management` | ASP.NET cookie via Phoenix issuer plus non-ceremony profile/settings authorization; **MODIFY** `identity-and-access` | bootstrap, signing remediation, password/token inventory | Phoenix retains login/magic/upstream-OIDC/linking/provider/session-token ceremonies; operation/column ownership is explicit | **sync**; cookie restart/replica, continuation coexistence, settings/authorization/rollback evidence; archive |
| `migrate-catalog-read-api` | catalog BFF/UI and catalog `/api/v1` reads; **MODIFY** `catalog-management`, `public-api` | bootstrap, BFF session, baseline catalog contract, closed G9 | read shadow/cohort allowed; no catalog writer | **sync**; differential contract/query-plan/UI/a11y/performance and route/spec switch; archive |
| `migrate-catalog-ingestion-operations` | import/pricing/signals/admin API/UI/durable jobs; **MODIFY** `catalog-management`, `analytics-and-operations`, `modern-dotnet-platform`, `delivery-and-operability` | catalog reads; scheduler evaluation is this child's entry task | global writer/scheduler; feature-wide switch only | **sync**; engine selection, atomic dispatch/reconciliation, queue alerts/runbooks, full import, audit parity, one scheduler, rollback; archive |
| `migrate-collection` | collection BFF/UI and `/api/v1` reads/writes; **MODIFY** `collection-management`, `public-api` | BFF session, catalog read | owner cohort only if every route is pinned and no global invariant crosses it; otherwise feature-wide | **sync**; grouped/data/API/UI/IDOR/reconciliation/write rollback; archive |
| `migrate-analytics` | snapshots/entitlement/usage/product projections/admin UI; **MODIFY** `analytics-and-operations` | BFF session, collection | user partition only with full owner routing | **sync**; result/entitlement/observability/recovery parity; archive |
| `migrate-decks-and-import` | deck domain/import/Vue workspace; **MODIFY** `deck-management-and-import` | BFF session, catalog read | user partition only if every deck route is pinned | **sync**; transaction/fingerprint/UI/readiness/rollback parity; archive |
| `port-mtg-rules-kernel` | pure C# rules/capability library; **MODIFY** `mtg-rules-capabilities` | baseline and bootstrap | pure fixtures; safe parallel lane | **sync**; golden action/replay/redaction/hash/version/unsupported/performance proof; archive |
| `migrate-commander-playtesting` | ephemeral sessions/Vue playtester; **MODIFY** `commander-playtesting` | BFF session, decks/import, rules kernel, G8 topology | one active web replica or proven affinity; no mixed session owners | **sync**; deterministic/security/a11y/resource/restart/rollback evidence; archive |
| `cut-over-identity-provider` | Phoenix ceremonies to ASP.NET/OpenIddict, clients/keys/tokens/linking, forced reauth, bounded legacy-token bridge; **MODIFY** `identity-and-access`, `public-api` | every application feature on .NET and Phoenix feature rollback formally closed | global identity control plane; feature-wide switch only | **sync** only after bridge drain/kill; conformance/client/JWKS/reauth/PONR/legacy-401 evidence; archive |
| `cut-over-and-retire-phoenix` | exact-digest release, soak/restore/runtime retirement/current topology; **MODIFY** `modern-dotnet-platform`, `vue-frontend-application`, `delivery-and-operability`, `current-state-documentation` | all feature children and archived identity child, therefore no supported legacy token bridge | previous .NET revision only; no Phoenix application rollback | **sync**; full validation, soak/restore, Phoenix/runtime docs removed; archive |
| `purge-legacy-auth-secrets` | raw Boruta secrets/tokens/codes/private keys and approved contract schema cleanup; **MODIFY** `identity-and-access` | rollback window closed and retirement archived | migration role only | **sync**; deadline/backup expiry/revocation/purge queries and sanitized audit retention; archive |

Dependency DAG:

```text
G1 approval
    |
    v
establish OpenSpec governance
    |
    +--> traceability + live characterization --> baseline current capabilities --> current-doc curation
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
identity-provider/auth-ceremony cutover (point of no return, then legacy-token bridge drain/kill)
        |
        v
retire Phoenix --> purge legacy auth secrets --> verify/sync/archive umbrella
```

Enduring requirement handoff is fixed before child creation; a child may refine wording with review but may not silently drop or duplicate the assigned outcome:

| Main capability | Initial owning child | Required enduring outcomes |
| --- | --- | --- |
| `openspec-change-governance` | `establish-openspec-governance` | OpenSpec-only active authority; exact path/hash freeze of non-authoritative legacy inputs with deletion-only allowance; bounded child changes; explicit strict validation; concise co-located task evidence; independent review to closure; explicit parallel ownership; periodic coherent commits; sync/archive rules including design-declared `--skip-specs`; permanent zero-exception enforcement after curation |
| baseline product capabilities | `baseline-grimoire-current-capabilities` | verified stack-neutral identity/access, catalog, collection, analytics/operations, decks/import, rules, playtesting, public API, authorization, ownership, deterministic behavior, and recovery contracts with exact scenario evidence |
| `current-state-documentation` | `curate-current-state-documentation` | explicit authorities; deployed-state truth; atomic coexistence matrix; relevance-based history; accepted-not-deployed ADR semantics; continuous path/link/secret/staleness checks; post-baseline normative conflict rule |
| `modern-dotnet-platform` | `bootstrap-dotnet-platform`, then operations modifier | right-sized .NET 10 modular monolith; enforced feature boundaries; pure game kernel; BFF/public API separation; collision-free proxy/assets and composed OpenAPI; deliberate PostgreSQL mappings; EF-only forward DDL; explicit transport failures; worker-role seam and optional pending-operation contract; later selected durable engine/atomic dispatch; durable cookie keys; evidence-gated extra infrastructure |
| `vue-frontend-application` | `bootstrap-dotnet-platform` | Vue 3/Vite single-runtime delivery; URL/Query/form/limited-Pinia/server state ownership; generated insulated browser contracts; same-origin cookie/antiforgery BFF; accessible responsive migrated workflows; bounded shared primitives; intentional refresh behavior |
| `delivery-and-operability` | `bootstrap-dotnet-platform`, then operations/retirement modifiers | immutable least-privilege image; controlled schema role; multidimensional CI; separate health semantics; dependency-staged observability plus owned alerts/runbooks; supply-chain/release evidence; later scheduler/recovery rehearsal; cadence-appropriate browser/accessibility/security/performance gates |
| `identity-and-access` and `public-api` | baseline, then signing/BFF-session/feature/provider/purge modifiers named above | stable PostgreSQL identities/semantics; exact issuer/subject and no email auto-merge; safe legacy bcrypt/null-hash behavior; role-correct OAuth/OIDC security; compliant non-recurring key generation; characterized `/api/v1` compatibility; least-privilege time-bounded identity material |

The umbrella's transient delta is not an alternative home for these outcomes. Child plan review must compare its proposed delta against this handoff before apply.

### 3. .NET 10 feature-first modular monolith

The target uses the supported .NET 10 LTS line, ASP.NET Core 10, EF Core 10, Npgsql, and PostgreSQL 16. It is one backend release/image. Production may run web and worker commands as separate roles from that image.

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

Vue is the selected direction, pending repository-owner approval to implement and a **seven-working-day** production-shape code spike. The spike is a validation escape hatch, not a new popularity vote. It must prove:

- strict TypeScript and generated browser OpenAPI types;
- one-image same-origin routing, direct refresh, reserved route precedence, durable cookie keys, and concrete antiforgery bootstrap;
- catalog URL filters/infinite loading, concept/print detail, mobile save-and-add-another, and fixture-backed deck interaction;
- semantic Playwright at 390px and 1440px, keyboard/focus, automated and manual accessibility;
- initial JavaScript at or below 200 KiB gzip and each representative lazy route at or below 150 KiB gzip, excluding images;
- p75 LCP <= 2.5s, INP <= 200ms, CLS <= 0.1 under the approved emulated mobile profile;
- at most five retained infinite-query pages and <=20% heap growth after twenty load/evict cycles;
- zero unexpected correctness errors and no token in browser storage.

Any budget can change only before spike execution with owner approval and recorded evidence. Failure pauses broad frontend work and revises the proposal/spec through OpenSpec. On pass, an accepted Vue ADR records rationale but not deployed status.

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

same image, worker role ----> PostgreSQL 16
one-shot migration role ----> PostgreSQL 16
web + worker ----------OTLP--> observability backend
```

Vue builds with `/app-assets/` as its immutable asset base. Until Phoenix retirement, `/assets/**`, `/fonts/**`, `/images/**`, `/favicon.ico`, and `/robots.txt` remain Phoenix-owned and are proxied unchanged with their cache/compression/manifest behavior. Proxy acceptance covers both `/live/websocket` and `/live/longpoll`, reconnect, Phoenix assets, cookies/CSRF/forms, forwarded host/scheme/port/origin, and route precedence.

Each domain's `/api/v1` routes move with that domain slice, not with the late provider change. Bootstrap publishes one deterministic coexistence OpenAPI document at the current public contract URL: the ownership matrix selects exactly one source fragment per path/method; composition rejects duplicate/missing operations, unresolved references, duplicate `operationId` values, non-equivalent component collisions, inconsistent security schemes/scopes, and incorrect global server/security metadata; colliding equivalent components are deterministically namespaced or proven identical. Each feature switch atomically updates routing, its fragment, contract fixtures, and generated clients. Composition disappears only after .NET owns the complete document.

During coexistence ASP.NET establishes its BFF cookie by acting as a confidential client of the Phoenix issuer. Phoenix continues to own the login/magic-link/upstream-OIDC authorization ceremony until the identity PONR; browser tokens never enter Web Storage. The session endpoint sets the antiforgery cookie and returns a request token; unsafe requests send it as `X-CSRF-TOKEN`, refreshed on login/logout/reauthentication/account transitions.

Vue refresh uses mutation-driven Query invalidation, focus/reconnect refetch, and bounded backoff polling only while visible jobs/freshness operations are active. It stops on terminal state, navigation, cancellation, or timeout. No general background polling or SignalR is introduced initially.

### 6. PostgreSQL adoption, one DDL owner, and reproducible evidence

Both runtimes coexist on PostgreSQL 16. One complete feature owns DML at a time. No CDC, dual database, or unpartitioned dual writers are allowed.

The normalized schema manifest includes:

- extensions and versions, collations, required functions, tables, columns, PostgreSQL types, defaults, nullability;
- primary/foreign/check/unique constraints and normalized partial/expression indexes;
- sequences/identity state, terminal Ecto migration, permissions/roles, and fixed EF baseline marker;
- explicit exclusions for planner statistics, storage parameters, and other non-semantic noise.

Existing adoption acquires a PostgreSQL advisory lock, verifies the terminal Ecto migration and manifest hash, inserts one fixed EF marker transactionally, and releases the lock. A mismatch stops before mutation. CI compares a greenfield EF database with the real Ecto-chain-to-EF adoption path. After adoption, the one-shot EF migration role is the sole forward DDL authority; any emergency compatibility migration has one named child owner and updates both paths/manifests.

Related row counts and digests come from one repeatable-read/exported snapshot with its transaction snapshot or WAL LSN, schema-manifest version, digest-format version, and algorithm recorded. The versioned serializer defines sorted UUID/string keys, `citext`, JSONB object ordering, numeric normalization, timestamp precision/timezone, arrays, `bytea`, and nulls without exposing raw auth material. Ownership flips quiesce the affected feature writes or use a proven owner-partitioned consistent snapshot, and retain sanitized pre/post reconciliation artifacts. Anomaly checks cover case-insensitive email collisions, external identity uniqueness, FK orphans and intentionally historical non-FKs, per-copy quantity, product tiers, and at least one administrator.

Catalog import uses streaming, binary COPY/staging, set-based upserts, bounded memory, and explicit transactions rather than tracked per-row EF insertion.

### 7. Route ownership, canary eligibility, and rollback states

Current architecture owns one canonical coexistence matrix. The gateway and database permissions/guards enforce it, and every ownership switch updates routing, enforcement tests, observability, and the matrix in the same child commit.

Canary rules:

| Boundary | Permitted validation/switch |
| --- | --- |
| Read-only route | shadow comparison or deterministic cohort |
| User-owned writes | stable owner-ID cohort only if every browser/public command for that owner routes to one runtime and no global invariant crosses cohorts |
| Catalog ingestion, scheduler, identity, global admin operation | isolated synthetic write followed by feature-wide ownership flip; no mixed writer cohort |
| Pure rules kernel | offline/shadow fixture comparison |
| Playtest session | one active web replica, or explicit affinity with accepted session loss on failover; otherwise cutover blocks for a state-store change |

Before any global write flip, synthetic writes use isolated principals/data. The non-owner runtime must be unable to write. Every pre-identity rollback drill includes a .NET write followed by a successful Phoenix read and safe mutation.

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
| A: Phoenix current | Phoenix | Phoenix | full Phoenix revision |
| B: feature migration | Phoenix; migrated .NET APIs introspect legacy access tokens | one runtime per feature/approved owner partition | complete feature route back to Phoenix while additive compatibility passes |
| C: all application features on .NET | Phoenix issuer; .NET resource/BFF | .NET | previous .NET or feature rollback only until formal closure; complete final soak |
| PONR gate | owner approves closure of all Phoenix feature rollback, backup/restore, client/key/token plan, and forced reauth | .NET | provider switch begins |
| D1: OpenIddict current, bridge draining | .NET issues and validates new tokens; Phoenix is validation-only introspection dependency for still-valid legacy access tokens | .NET | previous compatible .NET image/schema only; Phoenix is not an application rollback |
| D2: bridge killed | .NET issuer/resource/BFF; every legacy access token is expired/revoked and receives the expected 401 | .NET | previous compatible .NET image/schema only; identity child may archive and retirement may begin |
| E: retired/purged | .NET | .NET | standard .NET release rollback within additive/contract window |

### 8. Identity transition, introspection bridge, credentials, and protocol security

During States B/C, the .NET resource server introspects **legacy access tokens only** through authenticated back-channel calls. It fails closed and preserves `active`, `sub`, client, scope, and expiry semantics with redacted telemetry. Write/admin checks are not cached; read-only positive results may be cached for at most the lesser of 30 seconds and remaining expiry after owner approval. Negative results are not cached. Current admin/tier/ownership always recheck target data.

Authorization codes and refresh tokens remain serviced only by Phoenix until the PONR; they are never imported or exchanged. At the recorded cutover instant Phoenix stops issuance, outstanding codes expire/revoke, refresh tokens revoke, browser users reauthenticate, and the access-token introspection bridge receives a hard kill date no later than the maximum legacy access-token lifetime. A kill switch is tested.

Browser sessions, 15-minute login links, 7-day email-change tokens, external-link tokens, and any other token context receive a matrix recording owner, TTL, endpoint, validation/hash secret, honor-until or invalidate/reissue decision, replay protection, and rollback treatment. Legacy bcrypt support uses a composite hasher, real prefix/cost/Unicode/72-byte fixtures, wrong/no-user timing checks, atomic target rehash, null-hash passwordless behavior, and recovery.

The target uses ASP.NET cookie auth, built-in upstream OIDC handlers, the canonical user/external-identity model, and OpenIddict Server/Validation/EF stores. Data Protection keys are stored through the EF Data Protection provider in a dedicated PostgreSQL table and protected by deployment-managed key-encryption material available read-only to the web role. OpenIddict signing/encryption credentials come from the deployment secret store.

Authorization-server conformance includes exact redirect matching, unchanged opaque `state` return, supplied `nonce` binding in the ID token, code single use, S256 and downgrade rejection, refresh rotation/family-reuse revocation, userinfo, discovery/JWKS, and no-store token responses. Confidential clients authenticate for token/revocation/introspection operations; registered public clients use the approved identification/proof allowed by the characterized G5/G6 compatibility decision. As an upstream OIDC relying party, Grimoire generates and persists transaction-specific state/nonce, validates the exact issuer and nonce, consumes the callback once, and rejects replay.

Boruta 2.3.5's generator can create 1,024-bit RSA keys while Grimoire advertises RS512. The immediate child must disable/replace every insecure generator path, audit live/seed/new-registration keys, and ensure RSA >=2,048 bits (target 3,072) or an approved alternative. An undersized or suspected-compromised key is not automatically eligible for maximum-lifetime overlap: issuance stops, threat assessment decides immediate invalidation versus a short verify-only compatibility window, and forced reauthentication is available. See [RFC 7518 section 3.3](https://www.rfc-editor.org/rfc/rfc7518.html#section-3.3) and [RFC 9700](https://www.rfc-editor.org/rfc/rfc9700.html).

The identity child remains active after PONR until the legacy access-token bridge is disabled and drained. Exit evidence records the Phoenix issuance-stop timestamp, maximum legacy expiry, cache expiry, zero successful legacy introspections for the approved observation interval, kill-switch exercise, expected 401 for expired/revoked legacy tokens, and successful validation of new tokens. Phoenix runtime retirement cannot begin earlier.

Legacy auth tables are accessible only to the bounded rollback/introspection role, excluded from ordinary .NET credentials, and treated as secrets in backups/logging. `purge-legacy-auth-secrets` is created and approved before umbrella completion, with exact tables/columns, deadline, owner, backup-expiry implications, revocation, and verification queries.

### 9. Server-authoritative ephemeral playtests

Playtests remain server-authoritative and ephemeral. An opaque owner-scoped session returns only the viewer projection/legal-action set. Commands include action/input/target IDs, state hash/version, and idempotency key. Hidden zones and AI-only state never serialize.

Initial production supports exactly one active web replica, or proven session affinity with accepted session loss on failover. If deployment requires multiple active replicas without affinity, playtest cutover pauses for a separate state-store decision. Redis/database persistence/SignalR is not assumed.

### 10. Durable jobs preserve atomic intent

Hangfire PostgreSQL is the leading candidate but must prove .NET 10/PostgreSQL 16 support, maintenance, licensing, retries, timeouts, cancellation, uniqueness, stale recovery, timezone/misfire behavior, web-only enqueue, worker-only execution, and logical single schedule ownership. Quartz persistent storage is the single fallback.

Business state and durable work intent commit in one PostgreSQL transaction. Either the scheduler enlistment uses that transaction or an app-owned pending-operation row plus idempotent dispatcher/reconciler closes the crash gap. Failure injection between commit and enqueue must recover without loss/duplication. Payloads are small/versioned, handlers idempotent, and delivery is at least once.

### 11. Current-state documentation and OpenSpec sync

| Information | Canonical owner |
| --- | --- |
| Normative current behavior | `openspec/specs/**` |
| Active scope/design/tasks | `openspec/changes/**` |
| Public wire syntax | generated OpenAPI within main behavioral requirements |
| Deployed architecture/ownership | current architecture docs and coexistence matrix |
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
| Deck import `Apply Mode Deletion Matrix`, M2 apply task, fingerprint/mode decisions | implemented data-loss safety invariant | `deck-management-and-import / Transactional Stale-Safe Bulk Apply Modes` → deck child | `merge_add`, `replace_touched_sections`, `replace_all`, locks, commander separation, abort/transaction tests | retain every zone deletion/count/concurrency rule; plan matrix ceases authority after sync |
| Deck import M3/M3.S1 and Public/Interface Changes | implemented browser fact | `deck-management-and-import / Authenticated Paste And File Bulk-Edit Workflow` → deck child | LiveView/panel and paste/upload/preview/apply/reset/error tests | retain stack-neutral journey; current lack of public API is not a permanent prohibition |
| Deck import Out of Scope/Open Questions/M4 future CSV/DEK/URL/exact-print/tag work | intent only | no active requirement or child | implementation absence plus explicit unsupported-format tests | **intentionally deferred; no active work**; future proposal required |
| Deck playtester V1 Scope, Resolved Questions, same-rules/no-approximation decisions, M2 readiness | implemented fact | `commander-playtesting / Four-Seat Same-Rules Readiness-Gated Table` → playtest child | readiness modules/tests for one human, three distinct accessible decks, construction/catalog/rules/banlist/capability blockers | retain exact blocker semantics without claiming universal card support |
| Deck playtester M1 and conformance-ledger gameplay rows | implemented partial foundation | `mtg-rules-capabilities / Safe Current-Legal-Action Application And Deterministic Gameplay Foundation` → rules child | legal-action, phase/priority, payment, stack, tax, targets, combat, replay tests | retain exact supported semantics and blockers; no full-rules claim |
| Deck playtester M2.S1-M2.S3 | implemented fact | `commander-playtesting / Deterministic Four-Deck Snapshot Adapter And Readiness Report` → playtest child | pure adapter/coverage/readiness modules and deterministic fingerprint/blocker tests | retain pure snapshot and all-deck readiness contract; delete after sync |
| Deck playtester M3.S1-M3.S4 and render-safe read-model decision | implemented fact | `commander-playtesting / Ephemeral Viewer-Scoped Session With Deterministic Legal-Action AI` → playtest child | session/state/log/AI tests for stale state, redaction, tie-breaking, budget stops, replay | retain server authority and hidden-state boundary; delete after sync |
| Deck playtester M4.S1-M4.S4 | implemented fact | `commander-playtesting / Authenticated Browser Playtester And Mutation Invalidation` → playtest child | panel/LiveView/browser evidence for selection, blockers, actions/targets, public opponents, reload/invalidation | retain mobile/desktop stack-neutral journeys and secrecy assertions |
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
| admin/analytics recovery Mix tasks | current recovery/operator seams | operations/analytics baseline; relevant child | replace with tested .NET CLI/admin/runbook before Mix removal |
| full/default catalog selection/readiness | current catalog startup and playtest gate | catalog and playtest baseline | preserve until equivalent target evidence exists |
| bcrypt/password controller surface | potentially latent login compatibility | enduring legacy credential requirement; accounts child | inventory hash usage; keep composite verifier until sunset change and recovery proof |
| browser sessions/login/email-change/link tokens | distinct TTL/replay contexts | identity/access baseline; accounts/provider children | per-context matrix before accounts apply; force reauth/reissue at approved cutover |
| Boruta raw token/client/key tables | active provider and rollback material, also secrets | identity/security requirement; provider/purge children | restricted until hard deadline; revoke/purge after PONR soak and backup expiry |
| Oban IDs/audit links | business audit history | operations baseline; ingestion/operations child | retain historical IDs; introduce neutral target job ID without rewriting history |

Any newly discovered compatibility seam blocks legacy deletion until it is added here or handled through an explicit correction change. A symbol named “legacy” is not presumed removable.

## Transition Plan and Program Gates

### Gate 0: Approval, characterization, and thresholds

Order is fixed: G1 planning-to-apply approval → non-mutating live inventory and black-box/schema/contract characterization → only the decisions required by the next child → dependent child approval. Characterization covers live data, clients, keys, tokens, mail, routes, schema, jobs, OIDC, browser flows, performance, and compatibility surfaces. Later evidence-dependent G4/G7/G8/G10/G11 rows remain open with named owners, defaults, and triggers until their stated child gate.

### Gate 1: Baseline, security, governance, and docs

- Establish and archive OpenSpec governance before any runtime implementation child merges.
- Finish section-level legacy mapping before baseline sync.
- Create/verify/sync/archive current product specs.
- Audit and eliminate current insecure key generation before provider-dependent release.
- Curate current docs, accepted decisions, coexistence matrix, and isolated legacy deletion after baseline.

### Gate 2: Vue code spike and dual-stack substrate

- Execute the seven-day Vue gate.
- Bootstrap .NET/EF/proxy/Data Protection/image/CI/health/OTLP only after keep decision.
- Proxy validation includes `/live/websocket` and `/live/longpoll`, reconnect, reserved `/app-assets/**`, unchanged Phoenix static namespaces/cache/compression/manifests, existing Phoenix session/CSRF, forwarded host/scheme/port/origin, distinct cookie names, reserved routes, direct navigation, form submission, login/logout, and representative LiveViews through the ASP.NET origin.
- Publish the deterministic composed public OpenAPI document and establish the ASP.NET BFF cookie through Phoenix confidential-client OIDC before any authenticated browser slice.

### Gate 3: Feature slices while Phoenix remains issuer

- Establish the BFF-session/account-management boundary first, while Phoenix retains login/magic/upstream-OIDC/linking/provider ceremonies.
- Close G9 with approved RTO/RPO, traffic-control rollback, eligible canary mode, and initial soak evidence before the first catalog route ownership switch; later children may reuse or strengthen it.
- Move each domain's BFF and `/api/v1` resources together.
- Use legacy token introspection, the canonical ownership matrix, one writer, differential fixtures, reproducible benchmarks, and permitted canary mode.
- Port rules independently; playtesting waits for both deck and rules children.

### Gate 4: Close Phoenix feature rollback, then identity PONR

- Complete all application routes on .NET while Phoenix still issues tokens.
- Perform final backup/restore, legacy-token/client/key plan, forced-reauth communication, and owner approval.
- Close Phoenix feature rollback explicitly, then switch OpenIddict/issuer/session control. After this point, rollback is only to a compatible .NET revision.
- Keep the identity child open while the validation-only legacy access-token bridge drains; archive it only after the bridge kill/401/cache/zero-traffic evidence passes.

### Gate 5: Retirement and secret purge

- Begin only after the identity child and bridge are closed; canary/soak the exact tested .NET image, rehearse .NET rollback and restore, update current docs, and remove Phoenix runtime/tooling.
- Purge obsolete auth secrets/tables on the approved deadline and only then close the umbrella.

## Validation and Performance Evidence

Every child records exact commands. Shared evidence classes are strict OpenSpec, current Phoenix baseline, PostgreSQL greenfield/adoption, backend/unit/rules/integration, frontend/type/component/build, API/OIDC positive and adversarial contracts, image/supply chain, browser/a11y, jobs/operations, data reconciliation, recovery, and performance.

Every benchmark uses a committed or generated manifest containing dataset/catalog digest, database state, warm/cold cache mode, CPU/memory/container limits, concurrency/request mix, warmup, duration, repetitions, percentile calculation, critical query plans, and import peak memory/elapsed time. Browser evidence additionally records browser/build versions, viewport, network and CPU profile, asset/data cache state, sample count, measurement tool/method, JavaScript chunks, DOM/query-page retention, and heap collection procedure. Synthetic lab p75 is labeled separately from production RUM and never presented as equivalent. Correctness runs allow zero unexpected errors; `<0.5%` is only an owner-approved sustained-load SLO.

Observability gates follow the dependency they measure: readiness/schema mismatch and HTTP errors/latency dashboards/alerts precede the first route; legacy introspection/authentication anomaly coverage precedes BFF traffic; queue age/failure and stale-operation coverage precedes the operations writer switch. Every alert is smoke-tested and has an accountable owner, threshold rationale, and linked current runbook; emitting telemetry without a tested response path does not satisfy the gate.

Initial comparative guardrails, changeable only before a child benchmark with owner evidence: read p95 no more than 10% slower, write p95 no more than 15% slower, and batch/job throughput at least 90% of Phoenix at equal resources. The Vue-specific budgets are in Decision 4.

## Risks / Trade-offs

- **Unknown live state** → no dependent child apply until the gate register has evidence/approval.
- **Weak-key recurrence** → replace the generator, audit seed/registration/live paths, and block releases rather than rotate rows only.
- **LiveView proxy breakage** → bootstrap proves WebSocket/assets/cookies/CSRF/forms/reconnect through the public origin.
- **Shared-DB drift** → one DDL owner, advisory-lock adoption, manifests, both DB paths, one DML writer.
- **Unsafe cohort writes** → canary eligibility matrix, gateway enforcement, isolated synthetic writes, global flips for global writers.
- **Identity rollback asymmetry** → provider switch is an explicit owner-approved PONR after Phoenix feature rollback closes.
- **Token bridge becomes permanent** → access-only, authenticated/fail-closed, bounded cache, hard kill date, no refresh/code import.
- **Rules compile but differ** → isolated child and golden semantics, not translation confidence.
- **Catalog import overwhelms EF** → COPY/staging/set operations and full-seed benchmark.
- **Durable job crash gap** → atomic intent plus failure-injected reconciler proof.
- **Vue simplicity becomes state sprawl** → strict ownership, budgets, code spike, architecture review.
- **Single-maintainer fatigue** → thin umbrella, bounded children, parallel disjoint lanes, periodic coherent commits, pause after every archive.
- **Docs lie or duplicate** → current ownership matrix, sync-only main specs, accepted-not-deployed ADR policy.

## Decision and Approval Register

This register is the only umbrella approval ledger; child changes link to the applicable row.

| ID | Decision/gate | Default | Accountable approver / reviewer | Required evidence | Blocks | State / approval date |
| --- | --- | --- | --- | --- | --- | --- |
| G1 | Move beyond planning | planning/review only | Repository Owner; broad review | strict artifacts and no-material-feedback closeout | non-mutating live inventory, child apply, runtime/data/credential changes | pending |
| G2 | Live data/environment scope | durable/non-disposable | Repository Owner; data reviewer | inventory, backup/PITR, anomalies, users/clients/jobs | baseline/bootstrap | pending |
| G3 | Signing remediation | RSA target 3,072; min 2,048; insecure generator removed | Repository Owner; security reviewer | live/seed/registration modulus and conformance proof | next provider-dependent release | pending live audit |
| G4 | Frontend selection | Vue selected 3-0 | Repository Owner; frontend/architecture review | research record plus seven-day code-spike gates | bootstrap/frontend slices | pending until spike child exit |
| G5 | `/api/v1` ambiguities/support | preserve only characterized/approved behavior | Repository Owner; API reviewer | black-box fixtures including PUT/PATCH | feature API children | pending characterization |
| G6 | First-party provider | retain documented capability | Repository Owner; security/product review | client/use inventory and licensing/ops decision | provider child | pending live inventory |
| G7 | Scheduler | Hangfire PostgreSQL; Quartz fallback | Repository Owner; operations reviewer | ingestion-child entry evaluation, acceptance matrix, and failure injection | operations writer switch | pending until ingestion child entry |
| G8 | Playtest topology | one active web replica or affinity | Repository Owner; operations/security review | deployed topology and accepted loss semantics | playtest child approval | pending until playtest child entry |
| G9 | RTO/RPO/canary/soak | 10-minute app-route goal; one normal release cycle soak | Repository Owner; operations reviewer | restore and traffic-control rehearsal | production ownership | pending |
| G10 | Identity point of no return | forced reauth; post-PONR .NET-only rollback | Repository Owner; security/operations review | all features target-owned, backup/restore, client/token/key plan | provider cutover | pending |
| G11 | Legacy auth purge | named change required before umbrella close | Repository Owner; security/data review | table/column/deadline/backup-expiry/revocation queries | umbrella archive | pending |

## Review Closeout Summary

Independent discovery covered the current runtime, legacy plans, .NET, React/Vue/Angular, data/API/auth, delivery, and documentation. Material findings were incorporated across lifecycle/task authority, transient versus enduring specs, API and account ownership, identity rollback/bridge drain, weak-key recurrence, DDL/digest ownership, job atomicity, proxy/static/OpenAPI coexistence, traceability, compatibility surfaces, performance/alert reproducibility, and documentation authority.

| Final reviewer lane | Incorporated disposition | Status |
| --- | --- | --- |
| Broad OpenSpec semantics and executability | transient `--skip-specs` umbrella; exact child capability/archive ownership; governance-first sequence; staged approvals; section-level ledger; correct archive/commit ordering | no further material feedback |
| Data, public API, authentication, and identity security | table/operation ownership; feature API switches; role-correct OAuth/OIDC; key-generator removal; snapshot/digest versioning; PONR, bridge drain, and named secret purge | no further material feedback |
| .NET, frontend integration, delivery, and operations | BFF-session prerequisite; collision-free assets/LiveView transports; composed OpenAPI; EF-only DDL; staged scheduler/atomic intent/alerts; topology and performance evidence | no further material feedback |
| Documentation authority and curation | current/accepted/deployed authority; exact frozen legacy exception; section-level fact/intent disposition; atomic corpus/allowlist removal; permanent zero-exception enforcement | no further material feedback |

Plan-review gate status: **closed with no P0/P1/P2 findings and no further material feedback**. Implementation/evidence review remains mandatory in every child before its archive.
