TL;DR: Of the four levers `track-and-shorten-validation` deferred, one carries most of the gain. Setup-only `migrate` calls cost 963 of an integration run's 6,027 collection-seconds; cloning a migrated template inside each test container costs about a tenth of that and measured equal to a fresh `migrate`. This change builds only that: a per-container template, a clone under the same database name so the marker still matches, roles kept and checked against the template's, 18 setup paths switched, and a proof test. Expected: about 850 collection-seconds (14%), about a minute off the .NET lane, and about 690 fewer RSA key generations and EF migration runs per run. One shared server, an RSA key pool, and cheaper web hosts measured small or risky and are deferred.

## Context

- **The harness.** Each of about 30 xUnit collections that touch PostgreSQL has its own `PostgreSqlFixture`, which starts a `postgres:16.14-alpine` container through Testcontainers. `ResetAsync` drops `grimoire_test` (and `grimoire_restored`), drops and recreates the roles `grimoire_migrator` and `grimoire_web`, and creates an empty `grimoire_test` that the migration role owns. Tests that need a migrated database then call `fixture.MigrateAsync`, the full production `migrate` through `ServerServices`.
- **`migrate`** builds every shape, applies grants (including `GRANT TEMPORARY ON DATABASE`), reconciles the identity manifest, provisions credentials (an RSA-3072 signing key and an AES key under Data Protection), and inserts the database marker: the server's `system_identifier` and `current_database()`. The database guard refuses a database whose marker names another server or database.
- **The machine.** 14 CPUs; Docker Desktop's VM is capped at 10 CPUs and 16 GB and is shared with other projects and the owner's card-recognition jobs.

## Measured Baseline

All runs used this branch's base, `fd303459`, held the validate-profile lock through a wrapper that takes it the way `pnpm validate` does, and waited up to 4 minutes for a 1-minute load under 3. Neither run below got there; both started at the cap, and their loads are recorded. Measurement code (timers in `ServerServices.MigrateAsync` and the fixture, and an explicit probe class) was never committed.

### Integration Tests Alone (2026-12-04 13:44 UTC; load 6.02, 6.69, 8.57 at start, peak 30.5)

5,051 tests: 5,041 passed, 10 not run (explicit), 0 failed. The assembly took 7m30s (449s of xUnit time); its 165 collections summed to 6,027 collection-seconds.

| Work | Calls | Total | Each |
| --- | --- | --- | --- |
| `migrate`, all callers | 1,183 | 1,423s | 1.20s |
| `migrate`, the 18 setup paths this change switches | 690 | 963s | 1.40s |
| fixture reset | 1,405 | 99s | 70 ms |
| container start (start, probe, first reset) | 31 | 86s | 2.8s |
| catalog read fixture load | 46 | 3s | 65 ms |

A sampler read every test container about every 17 seconds: at most 13 at once, together at most 683 MiB (52 MiB median each, 216 MiB at most) and 307% CPU (mean 169%), with at most 56 client connections in all and 10 in one container.

### Probes (13:56 UTC; load 5.01, 10.35, 11.24 at start)

| Probe | Median | Range |
| --- | --- | --- |
| Container start, one at a time (3) | 1.3s | 1.3–2.7s |
| Container start, 12 at once | 2.8s each, 3.1s wall | 2.6–3.1s |
| `migrate` alone (10) | 557 ms | 472–1,408 ms |
| RSA-3072 generation and export alone (10) | 230 ms | 122–527 ms |
| Clone alone: drop, `CREATE DATABASE … TEMPLATE`, grants (10) | 36 ms | 32–42 ms |
| A second `migrate` on a clone, which verifies it (3) | 235 ms | 234–287 ms |
| 12 containers, one worker each, `migrate` ×5 | 1,136 ms | 620–2,680 ms; 7.5s wall |
| One container, 12 workers with their own roles and databases, `migrate` ×5 | 939 ms | 638–1,962 ms; 6.4s wall; 26 connections at peak |
| 12 containers, clone ×10 each | 64 ms | 41–101 ms; 0.67s wall |
| One container, 12 workers, clone ×10 each | 111 ms | 53–202 ms; 1.25s wall |

The clone, made by renaming a freshly migrated `grimoire_test` to `grimoire_template` and copying it back as `grimoire_test`, matched the fresh `migrate` in all three security snapshot hashes, in its `pg_dump` with data lines removed, and in its database identity (`<system_identifier>:grimoire_test`), and `migrate` accepted it three times.

## Goals / Non-Goals

**Goals:**
- Cut the integration tests' total work by replacing setup-only `migrate` calls with a clone of a template the real `migrate` built in the same container.
- Keep every test, assertion, and isolation boundary: one container per collection, fresh database per test, real `migrate` for every test of `migrate`.
- Prove the clone equals a fresh `migrate`, in a test that runs in every gate.

**Non-Goals:**
- One shared PostgreSQL server, an RSA key pool, cheaper web hosts (Decision 8).
- Switching any test of `migrate`, its guard, its grants, or its shapes, even where some of its calls are setup.
- Changing production code.

## Decisions

### 1. Rank by measured saving

| Rank | Option | Measured saving | Risk | Isolation impact | In this change |
| --- | --- | --- | --- | --- | --- |
| 1 | Template clone in each container | About 850 collection-seconds (14%): 963s of setup `migrate` against about 70s of clones and about 30s of template builds | Low to medium: test-only; a proof test; roles kept but checked | None: one container per collection, a fresh copy per test | Yes |
| 2 | RSA key pool for the remaining real `migrate` calls | About 90 collection-seconds (230 ms × about 400 calls) | Medium: needs a test seam in `CredentialMaterial`, production code | None | No |
| 3 | One shared PostgreSQL server | Container starts are 86 collection-seconds (1.4%) and about 0.5 GB of VM memory. Under 12 workers, `migrate` was 17% faster on one server but clones were 73% slower | High: roles and database names are cluster-wide and named as literals in about 22 test files; walsender, role-attribute, lock-probe, and `pg_stat_statements` tests assume a private server | Large | No |
| 4 | Cheaper web hosts | Host creation was 987 of 3,790 collection-seconds in the earlier measurement, 0.16s alone against 0.78s in the suite | Medium: needs profiling first; sharing hosts changes isolation in many files | Medium | No |

The clone also removes CPU, not just time: about 690 RSA-3072 generations, EF migration runs, and DDL batches a run. Host creation was mostly contention (Rank 4's numbers), so less CPU may shorten it too; the evidence will show.

### 2. A template per container, cloned under the same name

`ResetToMigratedAsync` on the fixture:

1. Under the reset gate, as `ResetAsync` does: clear the catalog-loaded flag, bump the pool generation, clear pools.
2. If `pg_database` has no `grimoire_template` (the server is asked each time, so a template build that failed half-way is never trusted): inside the held gate, run the private `RecreateDatabasesAndRolesAsync` (not `ResetAsync`, whose gate is not re-entrant), the real `migrate` (default arguments), take the principal snapshot (`PrincipalSnapshotSql`), clear pools, then `ALTER DATABASE grimoire_test RENAME TO grimoire_template` and `ALTER DATABASE grimoire_template WITH IS_TEMPLATE true ALLOW_CONNECTIONS false`.
3. Drop `grimoire_restored` and `grimoire_test` `WITH (FORCE)`, then `CREATE DATABASE grimoire_test TEMPLATE grimoire_template OWNER grimoire_migrator`.
4. Apply the database's grants: `REVOKE ALL ON DATABASE grimoire_test FROM PUBLIC`, then one `GRANT` per entry of `aclexplode` on the template's `datacl`, so the fixture copies whatever `migrate` granted (today `CONNECT` and `TEMPORARY` to `grimoire_web`) without knowing it.
5. Take the principal snapshot again. If it differs from the template's, drop the template and start again at step 2 (once).

The clone keeps the name `grimoire_test`, and the server is the same, so the marker inside it (`<system_identifier>:grimoire_test`) matches the database it sits in: no restamp, no guard change. A copy's objects carry the template's role OIDs, which is why the clone path keeps the roles.

Rejected: a template per collection on a shared server (Rank 3), and naming the clone differently and restamping the marker (it would test the restamp path in every test and change what the guard sees).

### 3. Roles across resets

- `ResetAsync` keeps its meaning: fresh roles and an empty database. Whenever `grimoire_template` exists, it drops it first (`IS_TEMPLATE false`, then `DROP DATABASE IF EXISTS`), because the roles own its objects. A collection that mixes both kinds of reset rebuilds its template after each full reset. A class such as `CatalogReadPostgreSqlTests`, which mixes full resets with `EnsureCatalogDataAsync`, may alternate and rebuild often; that costs no more than today's `migrate` per test, and the evidence counts rebuilds per collection.
- The clone path keeps the roles and checks them. The principal snapshot covers role attributes, memberships, per-database role settings, and `grimoire_test`'s owner and grants, so a role left changed by an earlier test (for example `ConnectWalSenderAsync`'s `REPLICATION`, or a grant to a group role) is caught and repaired by a rebuild. Settings set `IN DATABASE grimoire_test` vanish with the dropped database.
- Every test that changes a role today (`PlatformWebRoleGrantTests`, `DatabaseGuardPostgreSqlTests`, `CatalogShapePostgreSqlTests`) uses the full reset and is not switched.

### 4. What switches

The setup paths that call `fixture.ResetAsync(token)` then `fixture.MigrateAsync(token)` with default arguments and assert nothing about `migrate`. In the 2026-12-04 run they made 690 `migrate` calls in 25 collections:

| File (under `tests/Grimoire.Server.IntegrationTests/`) | Calls | Collection-seconds |
| --- | --- | --- |
| `Catalog/Ingestion/CatalogImportDatabase.cs` | 113 | 166 |
| `Accounts/AccountExternalSignInPostgreSqlTests.cs` | 89 | 128 |
| `Catalog/Summaries/RecurringWorkTestHost.cs` | 74 | 96 |
| `Operations/OperationsHarness.cs` | 67 | 86 |
| `Analytics/ProductEvents/AnalyticsRoutesTestSupport.cs` | 58 | 84 |
| `Accounts/AccountSessionPostgreSqlTests.cs` | 51 | 77 |
| `Accounts/Provider/ProviderTestHost.cs` | 31 | 52 |
| `Analytics/Dashboard/DashboardTestSupport.cs` | 34 | 49 |
| `Accounts/Provider/AuthorizationEndpointTests.cs` | 27 | 40 |
| `Accounts/AccountPasswordSettingsPostgreSqlTests.cs` | 25 | 36 |
| `Collection/CollectionTransportPostgreSqlWorld.cs` | 26 | 34 |
| `Operations/OperationsSpikeDatabase.cs` | 21 | 28 |
| `Decks/Banlists/DeckCommanderBanlistReaderTests.cs` (both helpers) | 14 | 22 |
| `Persistence/PostgreSqlFixture.cs` (`ResetWithCatalogDataAsync`) | 17 | 19 |
| `Analytics/Entitlement/EntitlementTestSupport.cs` | 14 | 12 |
| `Catalog/Admin/CatalogAdminCommandPostgreSqlTests.cs` (`CommandHost.StartAsync`) | 10 | 12 |
| `Accounts/BearerPolicyTests.cs` | 11 | 11 |
| `Accounts/Provider/ProviderSpikeTests.cs` | 8 | 11 |

Each edit replaces the two calls with `await fixture.ResetToMigratedAsync(token);` and nothing else; `OperationsHarness` keeps its `migrate: false` branch on `ResetAsync`. The shape, guard, grant, provider-client, persistence, readiness, and rotation tests keep the real `migrate`, so `migrate` still runs about 490 times a gate. If a switched test fails because it needed something only a fresh `migrate` gives (for example a credential created after the test started), the fix is to switch that one path back and record it, not to bend the clone.

### 5. The proof test

`Persistence/TemplateClonePostgreSqlTests.cs`, in the persistence collection, which already runs the guard tests:

- **Equal to a fresh `migrate`:** after `ResetAsync` and `MigrateAsync`, capture the security snapshot, a schema-only `pg_dump`, the marker against `ReadDatabaseIdentityAsync`, and the credentials' shape (purpose, algorithm, status, and key size per row; key material differs by design). Then `ResetToMigratedAsync` twice, capture the same, and assert equality. Then a second `migrate` on the clone succeeds.
- **A changed role is repaired:** after a clone, `ALTER ROLE grimoire_web BYPASSRLS`; the next `ResetToMigratedAsync` yields the fresh principal snapshot.
- **Full reset after a clone:** `ResetAsync` leaves an empty `grimoire_test`, fresh roles, and no `grimoire_template`.

The schema-only dump needs `--schema-only`; the fixture's private `DumpAsync` gains that option.

### 6. Evidence and acceptance

Gate runs hold the validate-profile lock and start at a 1-minute load under 3 (4-minute cap, then the run starts and its load is recorded). The run history records every gate.

- **Base:** three gates on the merge base of the build branch, from the history where it has them.
- **After:** three gates on the branch. Each runs the base's per-assembly totals plus the new proof tests (the only count change, named), with zero failures and no new skips.
- **Acceptance:** the median `dotnet` lane and integration assembly time are shorter than the base's median. The design records both medians, the collection-seconds sum, the number of real `migrate` calls left (from a one-off timer run, not committed), and the template rebuilds per collection. If the median gain is under 30 seconds, the change reports to the owner before merging, with the history as evidence.
- **CI:** no workflow change. After the merge, the next CI run the owner approves through the orchestrator must be green, with the shard check passing; record each integration shard's duration against the last green run before it. Nothing is pushed or re-run without that approval.

### 7. Write set and coordination

- **Owned:** `tests/Grimoire.Server.IntegrationTests/Persistence/PostgreSqlFixture.cs`, `tests/Grimoire.Server.IntegrationTests/Persistence/TemplateClonePostgreSqlTests.cs`, and the 17 other files in Decision 4. No building change owns any of them today (`fix-linux-ci-test-failures` owns `Analytics/Dashboard/DashboardSnapshotStatusAndFreshnessPostgreSqlTests.cs`, not `DashboardTestSupport.cs`).
- **Shared:** `docs/development/development.md`.
- **Requirement overlap:** the delta modifies "Compact Validation Gate", which `track-and-shorten-validation` modifies while it builds; `pnpm check:openspec` refuses two building changes touching one requirement. So this change is claimed only after `track-and-shorten-validation` archives. The delta's text is that change's version plus this change's sentences; if the synced main spec differs then, the delta is rebased on it before the claim.
- **One slice**, on `change/clone-migrated-test-databases/1`.

### 8. Deferred levers

- **RSA key pool:** worth about 90 collection-seconds after this change; it needs a production seam, so it waits until the remaining real `migrate` calls matter.
- **One shared server:** worth about 1.4% of collection time and half a gigabyte; the isolation cost is large. Revisit only if container count, not time, becomes the problem (for example on CI runners with little memory).
- **Web hosts:** re-measure after this change, since less CPU contention may shrink them; then profile one collection before designing anything.

## Risks / Trade-offs

- **[A clone differs from a fresh `migrate` in a way the snapshots miss]** → The proof test compares schema, security, marker, and credentials; every switched test also runs the real guard and web host against the clone. Fix forward: a switched path that fails goes back to the real `migrate`.
- **[Shared key material across a collection's tests]** → Tests in one collection now see the same signing key, Data Protection keys, and marker id. No test compares those across tests; the evidence runs would show one that does.
- **[Template build time is older than the test]** → Credentials' and the marker's timestamps come from the template build, seconds to minutes before the test. A test that needs them after its own start goes back to the real `migrate`.
- **[Role drift]** → Caught by the principal snapshot after every clone and repaired by a rebuild.
- **[The gain shrinks in the gate]** → The collections slow each other; the estimate is a share of collection time. Decision 6 reports before merging if the median gain is under 30 seconds.

## Migration Plan

None. Developers run `pnpm validate` as before. Rollback is a revert of the merge.

## Open Decisions

None.

## Plan Review Evidence

### Round 1 (2026-12-04)

An independent general-purpose reviewer, read-only, checked the plan against `PostgreSqlFixture.cs`, the 17 helper files, the marker, guard, and identity code, `CatalogShapeStep.cs`, both building changes' write sets, and the raw measurements. It confirmed: the guard accepts a same-name clone without a restamp (`DatabaseIdentity.cs:15`, `DatabaseGuard.cs:193`); copying the template's `datacl` reproduces `migrate`'s database grants; only the fixture drops the roles; every role change a test makes is caught by the principal snapshot or vanishes with the dropped database; each of the 17 helpers is pure setup and no switched test needs credentials or a marker newer than itself (the `migrate` steps' timestamps only get earlier); no write-set or requirement overlap beyond the planned wait for `track-and-shorten-validation`; and the numbers match the raw data (about 493 real `migrate` calls left).

| Finding | Severity | Change |
| --- | --- | --- |
| Plan review marked closed with this section empty | Material | This record |
| A half-built template tracked by an in-memory flag could break a collection; calling `ResetAsync` inside the held gate would deadlock | Minor | Decision 2 step 2 asks `pg_database` and calls `RecreateDatabasesAndRolesAsync`; Decision 3's full reset drops the template whenever it exists |
| The principal snapshot sees only per-database role settings (`PostgreSqlFixture.cs:885-888`) | Minor | Decision 3 says "per-database role settings"; no test sets a role-wide one |
| Rebuilds may be more frequent than "a few times a run" in classes that mix resets | Minor | Decision 3 reworded; the evidence already counts rebuilds |

The fixes are wording and one detail of step 2, so no second round. No further material feedback; plan review closed.
