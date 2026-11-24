## TL;DR

Make the repository one canonical application. Delete the Phoenix app (kept readable at the tag `phoenix-final`), make the app create and own a clean database instead of adopting Phoenix's, bring the owner's data in once per table group through a deletable import tool, keep routine commands away from that data, rename everything that frames the app as a "target" or a migration, and add a CI guard so those names stay out.

## Status

**Approved and in progress.** The Repository Owner decided the goals on 2026-11-23 (design, Repository Owner Decisions). As of 2026-11-24, sections 1 to 5 are done: the Phoenix app is deleted (tagged `phoenix-final`), the database is owned outright, every rename lane is integrated, and the naming guard runs in CI. The one-time data import (section 6) and verification and archive (section 7) remain; `tasks.md` holds the current state.

## Why

The .NET and Vue app now does what Phoenix did for identity, catalog, and collection, and the owner never needs to run Phoenix again. The repository still carries both stacks, and the app still describes itself as a "target" beside a "reference": in type names, comments, scripts, Compose, CI, docs, and 34 main-spec requirement titles. Its database layer can adopt Phoenix's tables in place, inspect the preserved database, and upgrade Phoenix-shaped catalogs, and parity harnesses run `mix` to compare outputs. That framing costs every reader time and keeps code paths alive that the owner no longer wants. The owner wants a pure, canonical repository with no notion of earlier technologies.

## What Changes

- **BREAKING:** Delete the Phoenix application and everything that exists only for it: `src/lib`, `src/config`, `src/priv` (except the catalog seed bundle, which moves to `src/catalog-seed/mtg`), `src/assets`, `src/test`, the Mix files, `docker-compose.yml`, the Phoenix `Dockerfile` and `Dockerfile.e2e`, root Playwright files, Phoenix CI jobs, `test:e2e*` scripts, and Phoenix docs. Tag the last commit that contains it as `phoenix-final`; agents read old behavior from a read-only worktree of that tag outside tracked paths.
- **BREAKING:** The app always creates its own database. Remove in-place adoption (`--adopt-existing-identity`, the `adopted` origin), the identity inspection mode and its read-only connection to the preserved database, Phoenix-shape upgrades in shape steps, `oban_*` columns and foreign keys, and their tests. The guard keeps the marker match and refuses an unmarked `public` schema that already has relations. Shape manifests restart at version 1, identity v1 omits `users.analytics_access`, the Platform and Accounts EF migrations squash into one baseline each, and Data Protection uses the application name `Grimoire`. Existing local app databases must be reset.
- Design a separate, deletable import tool (`tools/data-import/`) that backs up the owner's database without starting it (a read-only copy of its stopped volume, or a snapshot dump if it runs), restore-tests the backup, and copies one table group at a time into the app database while the app's `web` and `worker` are stopped, then verifies counts, row-hash digests, and spot checks. This change imports identity, catalog, and collection; deck, analytics, and rules groups import through their own changes, and the last of those deletes the tool. It may be built in a later slice.
- **BREAKING:** Rename every migration-era identifier, file, script, service, variable, configuration key, database object, CI job, and doc (design Decision 6). Examples: `pnpm target:*` → `pnpm start|stop|status|reset|verify|validate`, `catalog:bootstrap`, `catalog:sync`, `jobs`; `compose.target.yml` → `compose.yml` with project `grimoire-app`; `Dockerfile.target` → `Dockerfile`; `GRIMOIRE_TARGET_*` → `GRIMOIRE_*`; `Target:Platform:*` → `Platform:*`; `grimoire_target` → `grimoire`; `openapi/grimoire-target.json` → `openapi/grimoire.json`; problem instance `urn:grimoire:problem:target-api` → `urn:grimoire:problem:app-api`.
- Rewrite about 980 comment lines across `src/backend`, `tests`, and `src/frontend` to state rules directly, without references to Phoenix or to migration changes.
- Delete parity harnesses that run `mix`; keep the app's catalog and collection performance tools under `scripts/perf/`; turn useful vectors into app-owned fixtures.
- Protect imported data: `grimoire-app` holds the owner's data only. Validation, the restart gates, perf tools, operations evidence, and host defaults use a separate `grimoire-validate` project whose volumes, ports, issuer, and image tag only the stack script sets; `pnpm reset` refuses a day-to-day database that holds users unless `--discard-data` is passed, backs up first, and fails closed when it cannot count them (`--discard-data --no-backup` is the explicit way past an unreadable database); `migrate` refuses a superuser role.
- The collection finish label "Unknown (legacy)" becomes "Unknown".
- Rewrite `README.md`, `AGENTS.md`, `docs/architecture.md`, and the development and operations guides to describe only the app. Add a `docs/README.md` index that replaces the `mix.exs` docs extras list in the docs checks.
- Add a naming guard: a repository text scan (`pnpm check:naming`) in the CI governance job, reading one term list, with temporary exemptions that expire when the active change they name archives.
- Ask the owners of the other active changes, when this plan commits, to re-scope them: drop parity harnesses and adoption shape steps in favor of owned schema plus their import table group.

## Capabilities

### New Capabilities

<!-- None. -->

### Modified Capabilities

- `identity-and-access`: identity persistence becomes "Identity Persistence And Database Guard" (create, verify, or refuse; no adoption or inspection; no superuser migration role); foreign artifacts are rejected without naming Phoenix; three Phoenix-only requirements are removed; eleven "Target" titles lose the prefix.
- `modern-dotnet-platform`: persistence ownership loses the inspection connection, adoption, and `oban` handling and uses the version 1 manifests and renamed tables; five titles lose migration framing.
- `delivery-and-operability`: the topology, image, reset, and validation requirements use the new names, the separate validation project, and the reset data guard; adds "Canonical Naming Guard" and "One-Time Data Import" (per table group).
- `public-api`: the documentation, import, and card wire contracts lose the "Target" prefix and reference comparisons.
- `catalog-management`: ingestion and seed bootstrap lose reference-equivalence clauses; the seed moves to `src/catalog-seed/mtg`.
- `collection-management`: the unknown finish is no longer "legacy"; target-framed titles lose the prefix.
- `analytics-and-operations`: the job, recovery, pricing, console, and command requirements lose the "Target" prefix and Phoenix job columns.
- `vue-frontend-application`: command names, the finish label, and wording.
- `current-state-documentation`: one application to describe; decision records keep a current state without a cutover; docs checks use the `docs/README.md` index instead of the ExDoc extras list.
- `openspec-change-governance`: the retired planning freeze is named without "legacy"; rules unchanged.

## Impact

- **Removed:** every Phoenix file and job listed above; the adoption, inspection, and Phoenix-upgrade code paths; parity harnesses that run `mix`.
- **Backend:** roughly a hundred type and file renames, the database model rework in `Infrastructure/Persistence/**` and the Accounts, Catalog, and Collection shape steps, squashed migrations, a neutral Data Protection application name, and rewritten comments.
- **Data:** every local app database is reset; the owner's Phoenix containers and volumes (`grimoire-db-1`, `grimoire_postgres-data`) are never started, stopped, or written, and the import tool only reads from them through `docker inspect`, a read-only volume mount, or (if running) `pg_dump` and read-only counts.
- **Frontend:** the finish label, recovery copy that names commands, the dev proxy variable, the e2e harness names, and comments; from the owner's 6.3 review (task 6.4), the Grimoire emblem as favicon, header mark, and home image, top-aligned pages, and a current meta description.
- **Tooling and CI:** package scripts, Compose, image, stack scripts, perf tools, and CI job names; a new naming scan in the governance job.
- **Docs and specs:** current docs describe the app only; normal sync rewrites 64 main-spec requirements, removes 3, and adds 2 across ten capabilities.
- **Other changes:** `migrate-decks-and-import`, `migrate-analytics`, `port-mtg-rules-kernel`, `migrate-commander-playtesting`, and the umbrella `modernize-grimoire-platform` are re-scoped by their owners; work on `accelerate-target-validation`'s files waits for it to merge.
- **Unchanged:** product behavior, the public `/api/v1` contract, and the archived changes.
