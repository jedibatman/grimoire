## Why

`pnpm validate` sets how fast every change moves, and its .NET lane sets the gate's length. `track-and-shorten-validation` took the scheduling gains and showed that the integration tests are limited by their total work (its design, Orderer Trials). Its Deferred levers name the template clone as the largest one left, and the owner agreed to schedule it next.

This change's measurements (design, Measured Baseline) confirm it. In an integration-only run on 2026-12-04, `migrate` took 1,423 of 6,027 collection-seconds (24%), averaging 1.2 seconds a call. 690 of those calls, 963 collection-seconds, are plain setup: a helper resets the database and runs `migrate` with default arguments before a test that tests something else. Cloning a migrated template took 36 ms alone and 64 ms with 12 at once, against 557 ms and 1,136 ms for `migrate`. A clone matched a fresh `migrate` in its security snapshot, schema, and marker identity, and `migrate` accepted it.

The other levers measured small. One shared PostgreSQL server would save 86 collection-seconds of container starts (1.4%) and about half a gigabyte of the Docker VM's 16 GB, and would mean renaming cluster-wide roles and databases that about 22 test files name. A pool of pre-generated RSA keys would save about 230 ms of each remaining real `migrate` (about 90 collection-seconds) and needs a seam in production code.

**Status: drafted 2026-12-04; plan review closed (design, Plan Review Evidence). The Repository Owner approves next. No implementation has started.**

## What Changes

- **A migrated template per test container.** `PostgreSqlFixture` gains `ResetToMigratedAsync`. The first call in a container runs today's full reset and the real `migrate`, then renames `grimoire_test` to `grimoire_template` and locks it against connections. Each call then drops `grimoire_test` and creates it again from the template, under the same name, so the marker's server and database identity still match and the database guard accepts it. The database-level grants, which a copy does not carry, are copied from the template's.
- **Roles stay put, and are checked.** A copy's objects belong to the template's role OIDs, so the clone path keeps the two roles. After each copy, the fixture compares the principal snapshot it already has (roles, memberships, role settings, database owner and grants) with the one taken when the template was built. On any difference it rebuilds the template the full way. Today's `ResetAsync` keeps its meaning (fresh roles, an empty database) and drops the template first.
- **18 setup paths switch.** The helpers and tests that reset and run a default `migrate` only to reach a starting state call `ResetToMigratedAsync` instead, and so does the fixture's own `ResetWithCatalogDataAsync`. Every test of `migrate` itself, its guard, its grants, and the shapes it creates keeps the real `migrate`.
- **A proof test.** A new test class proves a copy equals a fresh `migrate`: schema dump, security snapshot, marker against the database's identity, provisioned credentials' shape, and a second `migrate` accepting it. It also proves a role change between copies is caught and a full reset after a copy still works.
- **Expected saving.** About 850 collection-seconds (14%). On the 2026-12-04 run's 7m30s assembly, that is about a minute off the .NET lane, plus less CPU on the machine: about 690 fewer RSA-3072 key generations and EF migration runs a run.

## Capabilities

### New Capabilities

<!-- None. -->

### Modified Capabilities

- `delivery-and-operability`: "Compact Validation Gate" allows a test that does not test `migrate` to start from a copy of a database the real `migrate` prepared on the same disposable server, requires a test that proves the copy matches a fresh `migrate`, and keeps the real `migrate` for every test of `migrate`, its guard, and its shapes. A new scenario says so.

## Impact

- **Tests only:** `tests/Grimoire.Server.IntegrationTests/Persistence/PostgreSqlFixture.cs`, a new `Persistence/TemplateClonePostgreSqlTests.cs`, and one call each in 17 helper and test files (design Decision 4). No production code, route, contract, schema, or dependency changes.
- **Documentation:** a short paragraph on how integration tests get their database in `docs/development/development.md`.
- **CI:** no workflow change. The five integration shards run the same tests and should each get shorter; the shard check still proves every test runs once. CI's proof needs a push, which waits for the owner's approval through the orchestrator.
- **Coordination:** the spec delta modifies "Compact Validation Gate", which `track-and-shorten-validation` also modifies while it builds, so this change is claimed only after that change archives (design Decision 7).
- **Deferred:** one shared PostgreSQL server, an RSA key pool, cheaper web hosts (design Decision 8).
- **Unchanged:** the `grimoire-app` project, the Compose topology, and `pnpm validate`'s steps.
