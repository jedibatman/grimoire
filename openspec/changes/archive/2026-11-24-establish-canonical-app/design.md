## TL;DR

This change turns the repository into one canonical application with no trace of the Phoenix iteration. It has five parts:

- **Remove Phoenix.** Tag the last commit that contains it as `phoenix-final`, read old behavior from a read-only worktree of that tag outside tracked paths, and delete every Phoenix-only file, CI job, script, and document.
- **Own the database.** The app always creates its own clean database. In-place adoption, the identity inspection mode, Phoenix-shape upgrades, and `oban_*` handling go away. The guard keeps two refusals: the marker must match, and an unmarked `public` schema that already has relations is refused. Platform and Accounts EF migrations squash into one baseline each, the shape manifests restart at version 1, and Data Protection gets a neutral application name.
- **Import once per table group.** A separate, deletable tool under `tools/data-import/` copies the owner's data from a restore-tested backup into the app database, one table group at a time, while the app's `web` and `worker` are stopped, then verifies row counts and content digests. Identity, catalog, and collection import in this change; decks, analytics, and rules import when their owning changes land, and the last of those deletes the tool.
- **Rename everything.** Code, tests, fixtures, scripts, Compose, CI, current docs, and main specs lose migration-era names (Decision 5 lists the vocabulary, Decision 6 the renames).
- **Keep owner data safe from routine commands.** After the import, the day-to-day `grimoire-app` project holds real data, so validation, perf, and evidence tools move to a separate `grimoire-validate` project, and `pnpm reset` refuses a database with users unless told to discard it.
- **Guard it.** A repository text scan in CI keeps the names out. It carries temporary, self-expiring exemptions for the in-flight paths of other active changes.

Slice 2 waits for `accelerate-target-validation` to merge only where their files overlap (Decision 11). The work runs one sequential slice for removal and the database model and one for mechanical renames, then six parallel lanes with disjoint scopes.

## Context

The repository holds two stacks: the frozen Phoenix 1.8 app (`src/lib`, `src/config`, `src/priv`, `src/assets`, `src/test`, Mix files, `docker-compose.yml`, the Phoenix `Dockerfile`) and the .NET 11 and Vue 3 app that replaced it feature by feature (`src/backend`, `src/frontend`, `tests`, `compose.target.yml`, `Dockerfile.target`, `scripts/target/**`). The new app was built as a "target" beside a "reference", so its code, tests, scripts, Compose project, CI jobs, docs, and 34 main-spec requirement titles carry that framing. Its database layer can adopt Phoenix's tables in place (`--adopt-existing-identity`, an `adopted` marker origin, Phoenix-shape upgrades, optional `oban_jobs` foreign keys), inspect the preserved database through a read-only connection, and refuse Phoenix markers. Parity harnesses run `mix` to compare the two stacks byte for byte.

On 2026-11-23 the Repository Owner decided to drop all of that: the owner never needs to run Phoenix again, the app owns a clean database, and the owner's data comes over once through an import tool. The owner's Phoenix containers and volumes (`grimoire-db-1`, `grimoire_postgres-data`) hold real data and are never started, stopped, or written. `grimoire-db-1` is currently stopped and stays stopped; nothing in this change starts it.

Four other changes are active: the umbrella `modernize-grimoire-platform`, `migrate-decks-and-import`, `migrate-analytics`, `port-mtg-rules-kernel` (being rewritten in another session right now), and `migrate-commander-playtesting`. A fifth, `accelerate-target-validation`, is being landed by another session and edits `scripts/target/stack.mjs`, `package.json`, CI, and the e2e harness.

Discovery on 2026-11-23 counted about 604 comment lines in `src/backend`, 337 in `tests`, and 39 in `src/frontend` that use the banned terms, about a hundred backend and test type names that carry them, and 67 of 137 main-spec requirements whose text frames the app as a migration (other hits are MTG vocabulary or plain English).

## Goals / Non-Goals

**Goals:**

- The tracked tree contains one application, described in its own terms, with no Phoenix file, job, script, or document.
- The app creates and verifies only its own schema; no code path adopts, inspects, or upgrades a foreign database.
- A designed, testable, deletable path copies the owner's data in once without writing to the source.
- After normal sync, every main spec describes the app directly.
- CI fails when a banned name comes back.

**Non-Goals:**

- Changing product behavior. Every rename keeps behavior; the only user-visible changes are the finish label "Unknown", the command names in recovery copy, the problem-instance URN, and the owner-requested task 6.4 items.
- Rewriting the other active changes. This change re-scopes them through orchestrator tasks; their own authors apply the edits.
- Editing `openspec/changes/archive/**`, which keeps its history verbatim.
- Starting, stopping, or writing the owner's Phoenix containers and volumes.
- Running the import before the integrated result is reviewed. Lane I1 may build the tool early; the rehearsal and the owner's run wait for task 5.4.
- Importing deck, analytics, or rules data. Their owning changes add those table groups to the tool (Decision 4).
- Any visual redesign of the Vue app. The owner's 6.3 review asked for one exception, in task 6.4: the Grimoire emblem returns as the favicon, header mark, and home image, pages top-align instead of centering vertically, and the shell's meta description drops its stale wording.

## Decisions

### 1. Repository end state

**Deleted** (the orchestrator confirms the list with `git ls-files` at Slice 2 start, and anything else Phoenix-only found then is deleted too):

| Path | Why |
| --- | --- |
| `src/lib/**`, `src/config/**`, `src/test/**`, `src/assets/**` | Phoenix application, config, tests, and assets |
| `src/priv/**` except the catalog seed bundle (moved, below) | Phoenix migrations, gettext, and static files; the Vue app uses none of them |
| `priv` (root symlink to `src/priv`) | Phoenix convenience link |
| `mix.exs`, `mix.lock`, `.formatter.exs`, `scripts/prepare_mix_env.sh` | Mix project files |
| `docker-compose.yml`, `Dockerfile`, `Dockerfile.e2e`, `.dockerignore`, `.env.example` | Phoenix Compose stack, images, and environment template |
| `e2e/**`, `playwright.config.js`, and the root `@playwright/test` devDependency | Phoenix browser tests (the Vue app's Playwright suite lives in `src/frontend`) |
| CI jobs `static-checks`, `test`, `docker-integration` | Phoenix validation |
| package scripts `test:e2e`, `test:e2e:local`, `test:e2e:headed` | Phoenix browser tests |
| `docs/development/phoenix-development.md`, `docs/operations/phoenix-operations.md` | Phoenix docs |
| `.gitignore` entries for Mix, ExDoc, `erl_crash.dump`, `*.ez`, Hex tarballs, and `src/priv/static/**` | Phoenix build output |

**Moved:** the catalog seed bundle `src/priv/catalog/mtg/**` moves to `src/catalog-seed/mtg/**` with byte-identical content. Every reference follows in the same commit, found by grepping for `src/priv`, `priv/catalog`, and a `"priv"` path segment: `Catalog:SeedDirectory`'s host default (`CatalogIngestionOptions`), `CatalogSeedBundle.RepositoryRelative`, `tests/Grimoire.Server.IntegrationTests/Catalog/Ingestion/IngestionTestSupport.cs`, the image `COPY`, the build-context include, the `.gitignore` partial-download entries, `stack.mjs`'s `SEED_DIRECTORY` and its test, and `scripts/target/operations-evidence/operations-evidence.test.mjs`. The image path `/app/catalog-seed/mtg` is unchanged.

**Current docs in the deletion commit.** Deleting `mix.exs`, the Phoenix sources, and the Phoenix guides breaks `check:docs` on the current docs, so the one deletion commit (task 2.3, after `accelerate-target-validation` merges) also makes the smallest edits that keep it green: the `mix precommit` rule and the Phoenix-source rule in `AGENTS.md`; the Phoenix row of the topology table and the Phoenix-guide links in `README.md`; the Phoenix data, layout, gate, `mix ecto.setup`, and `docker-compose.yml` lines in `docs/architecture.md`; the Phoenix-guide links in `docs/development/target-development.md`; and any other reference `check:docs` reports to a deleted path. Lane B5 rewrites those documents later.

**Renamed at the root:** `compose.target.yml` → `compose.yml`, `Dockerfile.target` → `Dockerfile`, `Dockerfile.target.dockerignore` → `.dockerignore`. The Phoenix files with those names are deleted first, in Slice 2, so the names are free.

**Kept:** `.codex/skills/**`, `.config/dotnet-tools.json`, `.editorconfig` (its `ex`, `exs`, and `heex` globs are dropped), `global.json`, `LICENSE`, `pnpm-workspace.yaml`, and `tests/Grimoire.Server.OperationsSpikeHost`.

### 2. Phoenix reference access

- **Tag.** At Slice 2 start the orchestrator tags the commit before the deletion commit as `phoenix-final` (annotated, message "Last commit containing the Phoenix application"). It is pushed only when the owner pushes.
- **Worktree.** The orchestrator creates a detached worktree of the tag at `.claude/worktrees/phoenix-reference`, which `.git/info/exclude` already ignores. It is read-only by convention: nobody commits there, runs `mix`, or starts containers from it. Agents read files there to learn behavior for unported features (decks, analytics, rules engine, playtesting).
- **References.** No tracked file names the tag or the worktree except this change's documents and `tools/data-import/README.md`. Current docs say nothing about Phoenix. The archived changes keep their history.
- **Behavior, not oracle.** Phoenix is a description of behavior, not a byte-exact oracle. No new harness runs Phoenix. A useful vector already produced becomes an app-owned fixture that the app's tests own and may change.

### 3. Database model

The app always creates its own database. A foreign database is never adopted, inspected, or upgraded.

**Guard.** Every runtime mode that opens the platform connection runs the guard before any DDL or DML. The guard identifies a database by the server's system identifier and the database name, and fails closed when it cannot read the system identifier. It refuses a database:

- whose marker is missing, except during a `migrate` run on a database whose `public` schema has no relation (table, view, materialized view, sequence, or foreign table), which creates it;
- whose `public` schema has any relation and no marker (`unmarked_public_schema`);
- whose marker does not match the current server identity and database (`marker_mismatch`), except during a re-stamp run.

The `migrate` mode also refuses, before any DDL or DML, when its own role is a superuser (`migration_role_superuser`). The Compose and test migration roles are already `NOSUPERUSER`; the refusal stops a misconfigured run that points at another server's `postgres` superuser (the owner's Phoenix database once published `postgres`/`postgres` on host port 5432) from creating anything there.

Removed: the adoption opt-in, the Phoenix-marker refusal (`schema_migrations`, `users_tokens`, `oauth_*`), the adopted-tables-unmarked refusal, the same-database refusal against an inspection connection, the inspection connection, and the `inspect-legacy-identity` mode. An unmarked Phoenix database is refused by `unmarked_public_schema`.

**Create path.** On an empty database `migrate` applies the platform migrations, then creates the identity tables and stamps the marker in one transaction, so an interrupted first run never leaves an unmarked relation in `public`. The marker records the server identity, database name, identity manifest version, and stamp time. The `origin` column and the `created`/`adopted` distinction are removed from the marker and from the shape-version table, because only one origin remains.

**Shape steps.** Each feature's shape step creates its tables when none exists, verifies them exactly when all exist, and refuses a partial set or a mismatch with the differing object class, changing nothing. No step upgrades a foreign form or tolerates optional foreign keys. Every shape step's ownership preflight stays.

**Manifests restart at version 1** under the squashed baseline: `IdentityShape.v1.json` (in Accounts persistence), `CatalogShape.v1.json`, and `CollectionShape.v1.json`. A local database from before this change fails the guard (`unmarked_public_schema`, because it has no `database_marker` table) and is reset with `pnpm reset`.

| Manifest | Change from today |
| --- | --- |
| Identity v1 | Today's v1 without `users.analytics_access` (owner decision OD-1 of 2026-11-21 already drops it; with no adoption there is nothing to upgrade). If `migrate-analytics` lands its identity v2 before Slice 2 starts, canonical v1 is that v2 shape, renumbered. |
| Catalog v1 | Today's v3 with `targetAdditions` merged in and renamed: `target_job_id` → `job_id`, `target_snapshot_job_id` → `snapshot_job_id`, and their index and foreign-key names to match. Phoenix's `oban_job_id` and `snapshot_job_id` columns and the `obanForeignKeys` section are removed. |
| Collection v1 | Unchanged content. The verification rule naming `items_pkey` and `items_user_id_fkey` and its scenario are dropped, because no renamed table can reach a clean database. |

**Database objects.** `grimoire_platform.target_database_marker` → `grimoire_platform.database_marker`; `grimoire_platform.target_shape_versions` → `grimoire_platform.shape_versions`; the database `grimoire_target` → `grimoire`; refusal reasons lose the `target_` prefix (`identity_unreadable`, `marker_missing`, `marker_mismatch`, `marker_version_unsupported`, `unmarked_public_schema`, `restamp_marker_missing`, `restamp_identity_mismatch`, `database_busy`, `identity_shape_mismatch`, `credential_audit_failed`), plus the new `migration_role_superuser`. Removed reasons: `target_database_is_legacy`, `target_phoenix_markers_present`, `target_adopted_tables_unmarked`, `target_opt_in_marker_present`, `target_opt_in_nothing_to_adopt`.

**Preflight and re-stamp.** Restoring a backup of the app's own database still needs both. `migrate --print-target-identity` → `migrate --print-database-identity`, read-only through the hardened read-only connection (renamed from `LegacyReadOnlyConnection`, Decision 6). `migrate --restamp-target-marker <server-identity>:<database>` → `migrate --restamp-database-marker <server-identity>:<database>`, with the same preflight, session, and fact-check rules as today.

**Migrations squash.** The Platform context's three migrations become one baseline, `Baseline`. The Accounts context's two migrations also become one `Baseline`, because renaming the `TargetCredential` entity rewrites its designer and snapshot anyway. The Operations migrations stay as they are; they carry no banned name. Every local app database is disposable (`grimoire-target-pgdata` today), so no upgrade path is kept.

**Data Protection.** Application name `Grimoire.Target` → `Grimoire`; key-ring load purpose `Grimoire.Target.KeyRing` → `Grimoire.KeyRing`; credential protection purpose `Grimoire.Target.Accounts.Credentials.v1` → `Grimoire.Accounts.Credentials.v1`. The other purposes (`Grimoire.Accounts.*.v1`) already read neutrally and stay. Existing keys stop decrypting, which the database reset makes moot.

**Configuration.** `Target:Platform:WebRole` → `Platform:WebRole`; `Target:Platform:ReadinessPollInterval` → `Platform:ReadinessPollInterval`. `Configuration/RetiredTargetConfiguration.cs` and the `Target:BootstrapPrincipal` and `ConnectionStrings:LegacyCatalog` refusals go away: stale keys are ignored, and no principal can be configured because no code reads one.

### 4. One-time data import

The tool lives under `tools/data-import/`, outside every scanned path. It is a Node script set like the other repository scripts (`docker`, `psql`, and `pg_dump`/`pg_restore` streams). No app code depends on it, and no package script or CI job names it, so deleting the directory removes it completely. Its README is the only tracked file besides this change that may name `phoenix-final`, and it may name source-only tables.

**Table groups.** The tool imports one table group per run, and each group once. A group's parents must already be imported and verified into the same database.

| Group | App tables | Parents | Map entries owned by |
| --- | --- | --- | --- |
| `identity` | `users`, `external_identities` | none | this change |
| `catalog` | `catalog_sets`, `catalog_oracle_cards`, `catalog_prints`, `catalog_imports`, `catalog_pricing_refreshes`, `catalog_refresh_signal_evaluations` | none | this change |
| `collection` | `cards` | `identity`, `catalog` | this change |
| `decks` | `decks`, `deck_entries`, `deck_commanders` | `identity`, `catalog` | `migrate-decks-and-import` |
| `analytics` | `collection_value_snapshots`, `collection_value_snapshot_positions`, `product_events` | declared by the owning change | `migrate-analytics` |
| `rules` | `mtg_rulesets`, `mtg_rule_entries`, `mtg_banlist_snapshots`, `mtg_banlist_entries` | `catalog`, and others the owning change declares | `migrate-commander-playtesting`, which may mark them skipped and regenerate instead; the group imports only after `migrate-decks-and-import` has created the banlist tables |

This change imports `identity`, `catalog`, and `collection` (task 6.3). Each later group imports once its owning change has created the app tables, so the owner's deck, analytics, and rules data still has a way in and this change does not wait for those features. `port-mtg-rules-kernel` owns no tables: `migrate-commander-playtesting` owns the ruleset tables and the banlist writers, and `migrate-decks-and-import`'s shape step creates the banlist tables, so the `rules` group waits for both.

**Steps** (subcommands of `node tools/data-import/import.mjs`; each run keeps its files in `.tmp/data-import/<UTC stamp>/`, and a step refuses to run out of order):

1. **`backup`.** Takes `--source-container` and `--source-database`, both required, with no defaults. It reads the container's state and mounts with `docker inspect` and never starts, stops, or execs into a stopped container.
   - **Source stopped** (today's state of `grimoire-db-1`): it records the source container's `State.StartedAt` and `State.FinishedAt`, copies the container's data volume through a read-only mount into a new labelled scratch volume (`grimoire-import-pgcopy-<stamp>`, label `grimoire.import=disposable`) with file ownership and modes preserved, and reads both timestamps again; if either changed or the container is running, it deletes the copy and refuses. It then starts a labelled scratch container from the source container's own image ID on the copy, with no published port, and runs `pg_dump` and the counts there. PostgreSQL's recovery on start writes only the copy.
   - **Source running:** it opens one `REPEATABLE READ READ ONLY` transaction, exports its snapshot, reads per-table row counts inside it, and runs `pg_dump --snapshot=<id>` while that transaction stays open, so the dump and the counts describe the same instant. `pg_dump` takes only `ACCESS SHARE` locks and writes nothing.
   - Either way it writes `source.dump` in custom format, its SHA-256, the per-table counts, and a list of the source's `oauth_clients` identifiers and redirect URIs (never secrets), so the owner can re-declare a personal client in the app's client manifest.
2. **`restore-test`.** Restores the dump with `pg_restore --exit-on-error` into a labelled, disposable PostgreSQL 16.14 container (`grimoire-import-source-<stamp>`, no published port) on a labelled named volume, and compares per-table row counts with step 1. A mismatch stops the run. The import reads only from this restored copy, never from the source. With `--rehearsal`, accepted only when the destination is `grimoire-validate`, it then replaces one chosen user's `hashed_password` in the restored copy with the bcrypt hash of a generated test password, so the rehearsal never needs the owner's password.
3. **`import --group <name>`.** The destination is the `db` service of `grimoire-app` (the real run) or `grimoire-validate` (the rehearsal); any other destination is refused. It requires:
   - `web` and `worker` stopped, `db` running, and `migrate` completed;
   - the destination's marker matches, and `shape_versions` names, for the group's own shape and each parent group's shape, the manifest version the tool was written for (other groups' shapes are not checked, so a later feature's shape change does not block an earlier group);
   - every table in the group is empty;
   - every parent group has a verification report (step 4) that names this destination's marker identity;
   - every group in one database comes from one backup run: `--run` defaults to the run the groups already imported into that database used, and another run is refused;
   - the connection's role is the migration role and is not a superuser.

   In one destination session, it takes the migration advisory lock, refuses with `database_busy` while any other session is connected to the destination database, and then copies the group in one transaction, table by table in foreign-key order, using `COPY (SELECT <mapped columns> FROM source_table) TO STDOUT` from the restored copy piped into `COPY app_table (<mapped columns>) FROM STDIN`. Before copying, it counts source rows whose parent row is missing and reports them by table. For this change's groups any such row refuses the import; each later group's map entry says whether such rows refuse the import or are left out and reported, as its owning change decides. The destination's foreign keys stay enforced. After the copy it advances every identity or serial sequence past the largest copied key. Any failure rolls the group back and leaves its tables empty. The app stack stays down until `verify` passes.
4. **`verify --group <name>`.** Runs once per import, while the stack is still down, and refuses to run again once its report exists, because signing in later changes `users`. For each table in the group it compares the row count and a content digest between the restored copy and the destination: each row's mapped columns are hashed with `md5`, and the row hashes are aggregated in primary-key order into one hash, so no single value approaches PostgreSQL's 1 GB text limit. Group checks: for `identity`, each `external_identities.issuer` is compared with the optional `--upstream-issuer` (the configured provider's `Authority`; left out when no provider is configured), and every issuer that differs is listed as a warning, never a failure; for `collection`, every imported user's group count and copy count match the source. It writes `.tmp/data-import/verified/<marker id>/<group>.json` with the destination's marker identity, the counts, and the digests (no row data). An issuer that differs is reported, not failed: re-importing would copy the same value, and the owner fixes the provider configuration instead, because a mismatch breaks external sign-in linking.
5. **`spot-check --group <name>`.** Runs after the owner starts the stack with `pnpm start`. For `catalog`, readiness reports catalog `available`. For `identity`, one owner-chosen account signs in with its existing password; the copied bcrypt hash verifies and is rehashed on that sign-in. An account with no password (it signs in only by emailed link) signs in by link instead, and the check is that the app recorded the sign-in; the bcrypt path is then proven by the rehearsal, which shows the app accepts and rehashes a bcrypt hash (one made by `pgcrypto`), together with `verify`, whose digests show the copied hashes arrived byte for byte. In the rehearsal, the account is the one `--rehearsal` set up.
6. **`discard --group <name>`.** For a group whose `verify` failed or never ran, deletes that group's rows as the migration role, with the stack down, after first discarding any child group imported after it (child groups cannot have passed `verify` either), so `import` can run again. It refuses for a group with a passing report.
7. **`cleanup`.** Removes only the tool's labelled scratch containers together with their volumes (`docker rm -v`) and its labelled scratch volumes, so no scratch copy of the owner's data is left behind. It keeps the run's report files and `source.dump`, which stays under the ignored `.tmp/data-import/<UTC stamp>/` as the owner's backup of the source.

**Table map** (`tools/data-import/tables.json`, checked in). Each entry names its group, the source table, the app table, each copied column as a source-to-app pair, and the source columns deliberately dropped. Source tables that a later group will map are listed as pending with their owning change. The tool refuses to run when a source table has a column that is neither copied nor dropped, or when a source table that holds rows is neither mapped, pending, nor deliberately skipped, so nothing is lost silently.

| App table | Source table | Notes |
| --- | --- | --- |
| `users` | `users` | Drops `analytics_access`. Copies `hashed_password` (bcrypt) unchanged. |
| `external_identities` | `external_identities` | Copied unchanged; issuer and subject links keep working. |
| `catalog_sets`, `catalog_oracle_cards`, `catalog_prints` | same names | Copied, not re-imported from Scryfall: card and print identifiers are UUIDs that collection rows reference. |
| `catalog_imports`, `catalog_pricing_refreshes`, `catalog_refresh_signal_evaluations` | same names | Drop `oban_job_id` and the source's `snapshot_job_id`, which holds a job-queue identifier; the app's `job_id` and `snapshot_job_id` stay null. A table-map test proves the source `snapshot_job_id` is dropped and never copied by name. |
| `cards` | `cards` | Copied unchanged. |

Skipped by design: `users_tokens` (sessions and one-time links; users sign in again), every `oauth_*` table (the app declares its clients from configuration and issues its own tokens; issued source tokens never work), `oban_*`, and `schema_migrations`. Pending: the deck, analytics, and rules tables of the groups above.

**Safety.** The tool's source access is one module that may run only `docker inspect` on the source container, a read-only mount of its data volume for the stopped-source copy, and, against a running source, `pg_dump` and `SELECT count(*)` in a read-only snapshot transaction. Its tests prove no other statement or Docker verb reaches the source container or its volume, and that it never runs `docker start` on it. The tool writes only its own labelled scratch containers and volumes and the destination's group tables (`import` and `discard`). It refuses a source container in the `grimoire-app` or `grimoire-validate` Compose project and a destination outside those two.

**Removal.** The `delivery-and-operability` requirement "One-Time Data Import" governs the tool while it exists. The last of `migrate-decks-and-import`, `migrate-analytics`, and `migrate-commander-playtesting` to import (or skip) its group deletes `tools/data-import/` and removes the requirement, once the owner confirms every group (Decision 11).

**Tests.** `node --test tools/data-import/` covers argument parsing, group order and parent reports, the per-group shape check, the table-map completeness rule including pending tables, the missing-parent report, the dropped `snapshot_job_id`, the source module's statement and Docker-verb allowlist, the stopped-source path (image ID, preserved ownership, unchanged timestamps) and the running-source path against a stubbed Docker, the single-session lock and busy check, digest SQL, single-shot `verify`, `discard` ordering, the `--rehearsal` destination rule, and step ordering. Slice 5 rehearses the whole sequence once into a clean `grimoire-validate` project before the owner runs it for real.

### 5. Naming vocabulary

**Canonical nouns.** "the application" (or "the app" in prose), "the database", "the image", "the stack", "the Compose project". Specs state rules directly ("The application SHALL …"); they do not say "on the target application".

**Banned terms** (case-insensitive, whole words, in identifiers split at case and separator boundaries): `Phoenix`, `Elixir`, `Erlang`, `Ecto`, `Oban`, `Boruta`, `LiveView`, `legacy`, `parity`, `adopt`/`adopted`/`adoption`, `reference app`/`reference application`, `cutover`/`cut over`/`cut-over`, `ported`, and `porting`. Ordinary English stays: network `port`, "port of", and "preserved" are not banned.

**Banned `target` forms** (everything else named `target` is allowed). Matching is case-sensitive and whole-word: the word must be exactly `target`, `Target`, or `TARGET`, so "targets", "targeted", and "targeting" never match.

- **Compound identifiers:** an identifier that splits at case changes and underscores into two or more words, one of which is `target`, `Target`, or `TARGET`. Examples: `TargetSettings`, `parseTargetConnectionString`, `wipeTargetVolumes`, `targetImage`, `target_job_id`, `GRIMOIRE_TARGET_IMAGE`. A bare `target` identifier (DOM `event.target`, the HTML `target` attribute, Vite's proxy `target:`) is allowed.
- **Listed names:** `target:` package-script names; `Target:` and `Target__` configuration keys; `compose.target`, `Dockerfile.target`, `scripts/target`, `grimoire-target`, `grimoire.target`, `x-target-`, `-for-target`; and `target-` followed by one of `db`, `migrate`, `web`, `worker`, `pgdata`, `catalog-cache`, `e2e`, `release`, `stack`, `api`, `backend`, `frontend`, `browser`, `image`, `scripts`, `explain`, `client`, `session`, `roles`, `development`, or `operations`. Other hyphenated words such as "single-target" are allowed.
- **Prose phrases:** "the target" (with the article in either case, so "The target" too), or "target" immediately followed by one of `app`, `application`, `stack`, `backend`, `frontend`, `database`, `origin`, `runtime`, `image`, `project`, `side`, `implementation`, `API`, `platform`, `owned`, `only`, `session`, `migration`, `catalog`, `collection`, `identity`, `user`, `worker`, `web`, `process`, `job`, `token`, `issuer`, or `'s`.

**Allowed.**

- MTG targeting vocabulary in any form in the MTG rules and playtesting paths: the rules assemblies (`src/backend/Grimoire.GameRules*/**`, `tests/Grimoire.GameRules*/**`), `openspec/specs/mtg-rules-capabilities/spec.md`, `openspec/specs/commander-playtesting/spec.md`, and the paths those changes add. In those paths only the `target` forms are switched off; every other banned term still applies.
- Framework and library names: `TargetFramework`, `TargetFrameworks`, `TargetPath`, `TargetDir`, `TargetName`, `TargetExt`, `TargetFileName`, and `<Target …>` elements in MSBuild files; EF Core's generated `BuildTargetModel`; Npgsql `TargetSessionAttributes` and `Target Session Attributes`; IL `BrTarget`; DOM `currentTarget`; and ESLint `boundaries/legacy-*` rule names. Task 5.1 may add another framework or library name it finds, with its source.
- `legacy-planning-manifest`, permanently: it names the frozen retired-planning manifest that `scripts/check_openspec_governance.mjs` and `scripts/check_docs.mjs` must spell, and renaming that frozen file is out of scope.
- The MTG Legacy format in the files that list formats (Decision 9 names them).

**Rewrite rule for comments and prose.** State the rule the code enforces. Drop "as Phoenix does", "matches the reference", design-decision cross-references to migration changes ("migrate-collection design Decision 13"), and parity justifications. Keep a pointer to a main spec requirement where one helps.

### 6. Rename table

Behavior is unchanged in every row.

**Lane A2's rule.** A2's scope is found by the scan's own rule, not by this table: every identifier that Decision 5's splitting rule flags for `target` (so lowercase forms such as `targetJobId` and `targetImage` too), every `target_…` token, `grimoire_target`, `grimoire-target.json`, and the build's generated `grimoire-target_public.json` name, plus the `Legacy…` and `Phoenix…` identifiers below, anywhere in the tracked tree. That includes the in-flight paths of other changes when they use a shared identifier, the scripts and e2e harness that name the database, and the path references in current docs, so `check:docs` stays green. The tables give new names only. For an occurrence the tables do not list, A2 drops the `Target` word or `target_` prefix; when that leaves a collision or a name that no longer says what the thing is, A2 picks a name that does and records it in its handoff. Examples the tables do not list: `TargetAdminConnectionString` → `AdminConnectionString`, `TargetWebConnectionString` → `WebConnectionString`, `TargetSettings()` → `ServerSettings()`, `TargetMigrator` and `TargetWeb` (fixture role names) → `MigratorRole` and `WebRole`, `TargetOptions` → `ServerOptions`, `TargetPrincipalSnapshotSql` → `PrincipalSnapshotSql`, the `TargetAdditions` manifest section → merged into the main manifest (Decision 3), the event names `TargetStarted` and `TargetStopping` → `Started` and `Stopping`, the operation ID `TargetLiveness` → `Liveness`, and about 45 `target_…` codes (`target_database_refused` → `database_refused`, `target_readiness_probe_failed` → `readiness_probe_failed`, `target_startup_failed` → `startup_failed`, `target_migrations_out_of_date` → `migrations_out_of_date`, and the rest likewise).

A2 also renames the two OpenAPI description strings in `Http/TargetOpenApi.cs` that name the app as a target (one, "as the target request log records it", appears 75 times in the public document), so the documents are regenerated once.

**Backend, `src/backend/Grimoire.Server`:**

| Today | Becomes |
| --- | --- |
| `Http/TargetApiDocumentation.cs` | `Http/ApiDocumentation.cs` |
| `Http/TargetBoundaryFallbacks.cs` | `Http/BoundaryFallbacks.cs` |
| `Http/TargetHealthEndpoints.cs` | `Http/HealthEndpoints.cs` |
| `Http/TargetIdentityGate.cs` (`TargetIdentityGateMetadata`, `TargetIdentityGateRedirectMetadata`) | `Http/IdentityGate.cs` (`IdentityGateMetadata`, `IdentityGateRedirectMetadata`) |
| `Http/TargetNoListenServer.cs` | `Http/NoListenServer.cs` |
| `Http/TargetOpenApi.cs` | `Http/OpenApiDocuments.cs` |
| `Http/TargetProblemResults.cs` | `Http/ProblemResults.cs` |
| `Http/TargetResponseSecurity.cs` | `Http/ResponseSecurity.cs` |
| `Http/TargetReturnPaths.cs` | `Http/ReturnPaths.cs` |
| `Http/TargetSpaHosting.cs` | `Http/SpaHosting.cs` |
| `TargetClaimTypes` (in `Http/AppApiRequestProtection.cs`) | `GrimoireClaimTypes` (avoids `System.Security.Claims.ClaimTypes`) |
| `ProblemDetailsInstances.TargetApi` = `urn:grimoire:problem:target-api` | `ProblemDetailsInstances.AppApi` = `urn:grimoire:problem:app-api` |
| `Infrastructure/Diagnostics/TargetDiagnosticEvents*.cs` | `Infrastructure/Diagnostics/DiagnosticEvents*.cs` |
| `TargetDiagnosticContext`, `TargetDiagnosticsExtensions`, `TargetLifecycleLogger`, `TargetProcessFailureReporter`, `TargetRequestCompletionMiddleware` | drop `Target` |
| `Configuration/TargetConfigurationRefusedException.cs` | `Configuration/ConfigurationRefusedException.cs` |
| `Configuration/RetiredTargetConfiguration.cs` | deleted |
| `Infrastructure/Persistence/TargetDatabase/**` (namespace `…Persistence.TargetDatabase`) | `Infrastructure/Persistence/Database/**` (namespace `…Persistence.Database`) |
| `TargetDatabaseGuard`, `TargetDatabaseGuardModes`, `TargetGuardOutcome`, `TargetGuardPolicy` | `DatabaseGuard`, `DatabaseGuardModes`, `GuardOutcome`, `GuardPolicy` |
| `TargetDatabaseIdentity`, `TargetDatabaseMarker`, `TargetDatabaseMarkerState`, `TargetDatabaseMarkerStore` | `DatabaseIdentity`, `DatabaseMarker`, `DatabaseMarkerState`, `DatabaseMarkerStore` |
| `TargetMarkerOrigin` | deleted (Decision 3) |
| `TargetDatabaseRefusedException`, `TargetDatabaseRefusalReasons` | `DatabaseRefusedException`, `DatabaseRefusalReasons` |
| `TargetIdentityPreflight` | `DatabaseIdentityPreflight` |
| `TargetMigrationArguments`, `TargetUsageException` | `MigrationArguments`, `UsageException` |
| `TargetReadinessGate`, `TargetOneShotGuard`, `TargetReadinessMonitor` | `ReadinessGate`, `OneShotGuard`, `ReadinessMonitor` |
| `TargetMigrationRun`, `TargetMigrationIntent` | `MigrationRun`, `MigrationIntent` (the adopt intent is removed) |
| `TargetRuntimeMode`, `TargetRuntimeModeParser`, `TargetPromoteAdminArguments`, `TargetRuntimeModeRegistration` | `RuntimeMode`, `RuntimeModeParser`, `PromoteAdminArguments`, `RuntimeModeRegistration` (the `InspectLegacyIdentity` member is removed) |
| `TargetAdoptedTable` | `OwnedTable` |
| `TargetMigrationStepOrder`, `TargetPlatformConnection`, `TargetPrivilegeFact` | `MigrationStepOrder`, `PlatformConnection`, `PrivilegeFact` |
| `ITargetMigrationStep`, `ITargetReadinessCheck`, `ITargetReadinessGate` | `IMigrationStep`, `IReadinessCheck`, `IReadinessGate` |
| `TargetReadinessCheckContext`, `TargetReadinessCheckResult`, `TargetReadinessSnapshot`, `TargetReadinessState` | drop `Target` |
| `TargetShapeVersion` (in `PlatformDbContext.cs`) | `ShapeVersion` |
| `LegacyReadOnlyConnection`, `HardenedLegacyConnection` | `ReadOnlyConnection`, `HardenedReadOnlyConnection` (the preflight still uses it) |
| `LegacyIdentity/LegacyIdentityShape.cs` (`LegacyIdentityShapeManifest`, `LegacyIdentityShapeSnapshot`, `LegacyIdentityShapeComparison`) | `Infrastructure/Persistence/Schema/SchemaManifest.cs`, `SchemaSnapshot.cs`, `SchemaComparison.cs` |
| `LegacyIdentity/LegacyIdentityShapeProjection.cs`, `LegacyIdentityShapeElements.cs` | `Infrastructure/Persistence/Schema/SchemaProjection.cs`, `SchemaElements.cs` |
| `LegacyIdentity/LegacyIdentityShapeDdl.cs`, `LegacyIdentityShape.v1.json` | `Features/Accounts/Internal/Persistence/IdentityShapeDdl.cs`, `IdentityShape.v1.json` |
| `LegacyIdentity/LegacyIdentityInspection*.cs`, `LegacyIdentityInventory.cs` | deleted |
| `Infrastructure/Persistence/Migrations/*` | one `Baseline` migration and its snapshot |
| `Features/Accounts/Internal/Persistence/Migrations/*` | one `Baseline` migration and its snapshot |
| `TargetCredential` (Accounts entity) | `ProviderCredential` |
| `Features/Catalog/Internal/Persistence/CatalogShape.v3.json` | `CatalogShape.v1.json` |
| `PhoenixWhitespace`, `ElixirText` | `UnicodeWhitespace`, `CatalogText` |
| `ElixirCaseMapping` (Catalog contract), `ElixirBinaryComparer` | `TextCaseMapping`, `Utf8OrdinalComparer` |
| `ElixirDateTime`, `PhoenixPayloadJson`, `ElixirFloatText` | `CatalogDateTimeText`, `CatalogPayloadJson`, `ShortestFloatText` |
| `openapi/grimoire-target.json` (title "Grimoire Target API") | `openapi/grimoire.json` (title "Grimoire Application API"); the generator's `--file-name` becomes `grimoire`, so the build's generated copies in `obj/openapi` become `grimoire.json` and `grimoire_public.json`. The checked-in public document `openapi/grimoire-public.json` keeps its name. |
| `TargetDatabaseRefusalReasons.LegacyDatabase` and the other removed reason constants | deleted (Decision 3) |

In-flight types (`ElixirDecimal` in Analytics, `DeckImportElixirText` in Decks, and any parity runner) are renamed by their owning changes during re-scope (Decision 11), not here.

**Tests:**

| Today | Becomes |
| --- | --- |
| `TargetWebApplicationFactory`, `TargetWebApplicationFactorySuiteTests` | `GrimoireWebApplicationFactory`, `GrimoireWebApplicationFactorySuiteTests` |
| `Persistence/TargetServices.cs` | `Persistence/ServerServices.cs` |
| `TargetSecuritySnapshot`, `TargetWalSender` (in `PostgreSqlFixture.cs`) | `SecuritySnapshot`, `WalSender` |
| `TargetDiagnosticEventRegistryTests`, `TargetHealthEndpointTests`, `TargetLogEvents`, `TargetProcessFailureBoundaryTests`, `TargetBoundaryFallbackTests`, `TargetIdentityGateClassificationTests`, `TargetDatabaseGuardPostgreSqlTests`, `TargetWebReadinessPostgreSqlTests`, `TargetDatabaseGuardContractTests`, `TargetPromoteAdminArgumentsTests`, `TargetReturnPathVectorTests`, `TargetRuntimeModeParserTests` | drop `Target` |
| `OpenApi/TargetOpenApiDocumentTests.cs`, `TargetOpenApiDocument` | `OpenApi/AppOpenApiDocumentTests.cs`, `AppOpenApiDocument` |
| `PhoenixPayloadJsonTests` | `CatalogPayloadJsonTests` |
| `PhoenixBcryptVectors` (`PhoenixCost4`, `PhoenixCost12`) | `BcryptVectors` (`Cost4`, `Cost12`); the vectors stay, and their generation note is dropped |
| `ArchitectureBoundaryTests.NoLegacyCatalogTypeRemains` | deleted; the naming scan covers it |
| `CrossRuntimeRejectionPostgreSqlTests`, `CrossRuntimeArtifacts` (`PhoenixArtifacts`, `PhoenixAccessCapture`) | `ForeignTokenRejectionTests`, `ForeignArtifacts` (`ForeignAccessCapture`) |
| `CatalogImportEdgeComparisonPostgreSqlTests`, fixtures `phoenix-edge-{cards,sets}.json`, `phoenix-edge-rows.tsv` | `CatalogImportEdgeCaseTests`, `catalog-edge-{cards,sets}.json`, `catalog-edge-rows.tsv` (the expectations become owned fixtures) |
| `CatalogSeedImportComparisonTests` | keeps its seed checks; its `GRIMOIRE_PHOENIX_IMPORT_ROWS` branch is deleted; renamed `CatalogSeedImportTests` |
| `CollectionCatalogReplacementAdoptedPostgreSqlTests` | `CollectionCatalogReplacementPostgreSqlTests`, run on a created database |
| `tests/Fixtures/catalog/catalog.v3.data.sql` | `tests/Fixtures/catalog/catalog.v1.data.sql`, renamed by A2 together with its consumers, including `src/frontend/e2e/support/stack.ts` and `src/frontend/e2e/support/fixtures.ts` |
| `RetiredLegacyCatalogConfigurationTests` | deleted |
| `PhoenixTableMappingTests`, `LegacyProviderTablePrivilegePostgreSqlTests`, `CatalogSeedRefreshPhoenixComparisonTests`, `tests/Grimoire.Server.IntegrationTests/LegacyIdentity/**` (including `PhoenixIdentityDatabase`), `tests/Fixtures/catalog/phoenix-migrated.schema.sql` | deleted |
| test methods and data rows named for legacy or adopted cases (for example `LegacyOther` in `CollectionRuleTests`) | named for the stored state they test (for example `UnnormalizedOther`) |

**Frontend, `src/frontend`:**

| Today | Becomes |
| --- | --- |
| finish label "Unknown (legacy)" and prop `legacyUnknown` | "Unknown" and `keepUnknown` |
| `GRIMOIRE_DEV_PROXY_TARGET` | `GRIMOIRE_DEV_PROXY_ORIGIN` |
| recovery copy "run `pnpm target:reset` to start over with a clean target database" | "run `pnpm reset --discard-data` to start over with an empty database (it backs up the current data first)", because a plain reset refuses once the database holds users |
| copy naming `pnpm target:catalog-bootstrap` or the "target migrate step" | `pnpm catalog:bootstrap`, "the migrate step" |
| `src/features/catalog/urlState.test.ts` import of `openapi/grimoire-target.json` | `openapi/grimoire.json`, changed by A2 in Slice 3 |
| e2e roles `target_migrator`, `target_web`; databases `grimoire_target_*` | `e2e_migrator`, `e2e_web`; `grimoire_e2e_*` |
| `.tmp/target-e2e`, `.tmp/target-release`, label `grimoire.target-e2e=true`, project prefix `grimoire-target-e2e-*` | `.tmp/e2e`, `.tmp/release`, `grimoire.e2e=true`, `grimoire-e2e-*` |
| `scripts/contract.mjs` default document | `../backend/Grimoire.Server/openapi/grimoire.json` |

**Tooling, Compose, image, and CI:**

| Today | Becomes |
| --- | --- |
| `pnpm target:start|stop|status|reset|verify|validate` | `pnpm start|stop|status|reset|verify|validate` |
| `pnpm target:catalog-bootstrap`, `target:catalog-sync`, `target:jobs` | `pnpm catalog:bootstrap`, `catalog:sync`, `jobs` |
| `pnpm test:target-scripts` | `pnpm test:scripts` |
| `scripts/target/stack.mjs`, `stack.test.mjs`, `restart-gates.mjs`, `restart-gates.test.mjs`, `compose.env`, `fixtures/**` | `scripts/stack/**`, same basenames |
| `scripts/target/postgres-init/10-target-roles.sh` | `scripts/postgres-init/10-roles.sh` |
| `scripts/target/operations-evidence/**` (`lib/target.mjs`) | `scripts/operations-evidence/**` (`lib/app.mjs`) |
| `compose.target.yml`, project `grimoire-target` | `compose.yml`, project `grimoire-app` |
| services `target-db`, `target-migrate`, `target-web`, `target-worker`; anchors `x-target-*` | `db`, `migrate`, `web`, `worker`; `x-app-*` |
| volumes `grimoire-target-pgdata`, `grimoire-target-catalog-cache` (keys `target-pgdata`, `target-catalog-cache`); label `grimoire.target=disposable` | `grimoire-app-pgdata`, `grimoire-app-catalog-cache` (keys `pgdata`, `catalog-cache`); label `grimoire.disposable=false` (`true` on the `grimoire-validate-*` volumes) |
| image `grimoire-target:local`, `GRIMOIRE_TARGET_IMAGE` | `grimoire-app:local`, `GRIMOIRE_IMAGE` |
| `GRIMOIRE_TARGET_*` variables (passwords, port) | `GRIMOIRE_*`; the admin default `grimoire_target_admin_local_only` → `grimoire_admin_local_only` |
| `Target__Platform__WebRole` | `Platform__WebRole` |
| `.tmp/target-stack`, `phoenix-volume-baseline.json`, `PHOENIX_VOLUME` | `.tmp/stack`, `protected-volume-baseline.json`, `PROTECTED_VOLUME` |
| `Dockerfile.target`, `Dockerfile.target.dockerignore` | `Dockerfile`, `.dockerignore` |
| CI jobs `target-backend`, `target-frontend`, `target-browser`, `target-image` | `backend`, `frontend`, `browser`, `image` |
| `docs/operations/target-operations.md`, `docs/development/target-development.md` | `docs/operations/operations.md`, `docs/development/development.md` |
| `docs/decisions/0003-vue-frontend-for-target.md` | `docs/decisions/0003-vue-frontend.md` (title and index entry follow; body unchanged) |

The stack keeps refusing anything in the owner's Compose project `grimoire` or a volume whose name starts with `grimoire_`, and `verify` keeps proving `grimoire_postgres-data` unchanged; those names carry no banned term. The new project name `grimoire-app` uses a hyphen, so its resources (`grimoire-app-*`) never match the owner's `grimoire_` prefix.

**Owner data lives only in `grimoire-app`.** After the import, the `grimoire-app` database holds the owner's real data, while today `pnpm validate`, the restart gates, the perf tools, the operations evidence, and host runs all use that same volume or database. `grimoire-app` becomes the owner's day-to-day project and nothing else. B4 therefore:

- **Makes Compose project-scoped.** `compose.yml` reads the project name, volume names, host ports, `Identity__Issuer` and the other public-origin settings, and the image tag from required variables written `${VAR:?}`, so an unset value fails instead of falling back to any default (including the project `grimoire`). `scripts/stack/stack.mjs` sets those variables itself for exactly two profiles, passing them only in the environment of each `docker compose` call it makes, and refuses to run when any of them is already set in its inherited environment, except that a `stack.mjs` started by another `stack.mjs` accepts inherited values that match its own profile exactly: `app` (project `grimoire-app`, volumes `grimoire-app-*`, web port 4100, database port 55433, image `grimoire-app:local`) and `validate` (project `grimoire-validate`, volumes `grimoire-validate-pgdata` and `grimoire-validate-catalog-cache`, web port 4110, database port 55434, image `grimoire-validate:local`). `start`, `stop`, `status`, and `reset` take `--profile validate` for host runs, the perf tools, the operations evidence, and the import rehearsal; the default profile is `app`. CI's direct `docker compose` log and teardown steps go through `stack.mjs` too, and CI drops its own image-tag and database-port overrides in favor of the profile values. The import tool, the perf tools, and the operations evidence find containers by their Compose labels through `docker`, never through `docker compose`, so they need none of the profile variables.
- **Moves validation into `grimoire-validate`.** The validation stack step and the restart gates build and run the `validate` profile only, so validation never builds over `grimoire-app:local`, and never stops, resets, migrates, or reads `grimoire-app`. In the `validate` profile the destructive guard refuses any volume whose name starts with `grimoire-app-`.
- **Tests the separation.** `checkComposeConfig` resolves `docker compose config` for both profiles and proves the `validate` configuration names only `grimoire-validate-*` volumes, ports 4110 and 55434, and the `grimoire-validate:local` image, and the `app` configuration names only `grimoire-app-*` volumes. A further case proves `docker compose config` with none of the variables set fails.
- **Points tools away from owner data.** The host defaults in `src/backend/Grimoire.Server/appsettings.json` and `Properties/launchSettings.json`, `scripts/perf/**`, and `scripts/operations-evidence/**` target the `grimoire-validate` database and ports, never `grimoire-app`. The perf tools insert users and cards, and the operations evidence kills containers, resets, and forces catalog syncs, so none of them may reach real data.
- **Guards the reset (`app` profile only).** `pnpm reset`, and every other command that deletes `grimoire-app-pgdata`, first checks for users. When the volume does not exist, there are no users. Otherwise it starts only the `db` service on the existing volume (whether or not the stack was running) and counts rows in `users`; a missing `grimoire` database or `users` table also counts as no users. It refuses when there is any user, unless the run passes `--discard-data`; with the flag it first writes a `pg_dump -Fc` backup to `.tmp/backups/<UTC stamp>.dump`, checks it is non-empty, and prints its path. The check fails closed: when `db` cannot start or the count query fails for any other reason, the command refuses, and the only way past is `--discard-data --no-backup`, which says plainly that the data is discarded without a backup. The `validate` profile has no users guard, because its restart gates always create users and its data is always disposable. The operations guide documents restoring a backup: create an empty volume, `pg_restore` the dump into it, run `migrate --print-database-identity`, and then `migrate --restamp-database-marker` with the printed identity (Decision 3).

A database with no users stays disposable, so CI and fresh local stacks are unaffected.

**Old volumes.** After B4 integrates, the orchestrator deletes the old disposable volumes `grimoire-target-pgdata` and `grimoire-target-catalog-cache` (task 4.10). They hold only development data; neither starts with `grimoire_`, and nothing of the owner's project is touched.

**Ignore file.** B4 drops the `.gitignore` entries `target/` and `!scripts/target/`, which existed only to keep `scripts/target/` tracked.

Before B4 lands, it checks each new script name under pnpm 10.17.1 for a collision with a pnpm built-in command; any name that collides is documented as `pnpm run <name>` everywhere. Plan review confirmed that `start` and `stop` run package scripts and that `status`, `reset`, `verify`, `validate`, and `jobs` are not built-ins.

### 7. Parity tooling

| Path | Disposition |
| --- | --- |
| `scripts/target/catalog-parity/` | Deleted, except the app performance tools: `perf.mjs`, `index-trial.mjs`, `target-explain.mjs` → `explain.mjs`, `workloads.json`, and the shared libraries they import (`lib/cli.mjs`, `corpus.mjs`, `request.mjs`, `stats.mjs`, `admission.mjs`, `explain.mjs`, `docker.mjs`, `target-client.mjs` → `http-client.mjs`), which move to `scripts/perf/lib/` and `scripts/perf/catalog/`. `corpus.canonical.json` moves with them if `perf.mjs` still needs it; `corpus.full.json`, `reference.exs`, `import-rows.exs`, `import-equivalence.mjs`, `compare-results.mjs`, `run-target.mjs`, `lib/compare.mjs`, `lib/normalize.mjs`, `lib/record.mjs`, `lib/digest.mjs`, and `parity.test.mjs` are deleted. `admission.test.mjs` and `explain.test.mjs` move with their libraries; `digest.test.mjs` keeps only its `docker.mjs` cases, as `docker.test.mjs`. |
| `scripts/target/collection-parity/` | `reference.exs`, `reference.sh`, `spike.sh`, `compare-results.mjs`, `lib/compare.mjs`, `state.sql`, `run-target.mjs` (it replays the comparison corpus), and `corpus.json` (the comparison corpus) are deleted. `perf.mjs`, `fixture.sql`, `workloads.json`, `lib/perf.mjs`, and `lib/target-session.mjs` → `lib/session.mjs` move to `scripts/perf/collection/`. `lib/corpus.mjs` keeps only the directory constant and `loadJson` that `perf.mjs` imports; its corpus functions go. The test keeps only its performance cases, as `collection-perf.test.mjs`. The perf tool targets the `grimoire-validate` profile (Decision 6). |
| `scripts/target/operations-evidence/` | Moves to `scripts/operations-evidence/` (Decision 6). |
| `scripts/target/deck-parity/`, `scripts/target/analytics-parity/` | In flight. Their owning changes delete the `mix` generators and move what remains (Decision 11). |
| `tests/Fixtures/analytics/**`, `tests/Fixtures/decks/**` | In flight. They become app-owned fixtures with neutral names in their owning changes. |

Each moved README is rewritten to describe the tool, its budgets, and its last result without Phoenix comparison.

### 8. Spec deltas

The deltas make normal sync yield canonical main specs. Rules:

- **RENAMED + MODIFIED** for every requirement whose title carries a banned term; the MODIFIED block uses the new title and holds the complete requirement.
- **MODIFIED** for every requirement whose text carries a banned term or describes adoption, inspection, parity, or a Phoenix-only branch, with the complete rewritten requirement. The rewrite states the app's rule. A clause that only compares with Phoenix or justifies a deliberate difference drops out, and the app's side of it stays as the rule.
- **REMOVED** for a requirement that describes only Phoenix's implementation and whose behavior an app requirement already covers, with a reason and a pointer to that requirement.
- **ADDED** for the naming guard and the one-time data import.
- Behavior never widens or relaxes beyond what Decisions 3 and 4 and the finish label require.
- MTG "target" and the MTG Legacy format stay.
- `commander-playtesting`, `deck-management-and-import`, and `mtg-rules-capabilities` carry only MTG uses and need no delta.
- The governance spec's `Purpose` paragraph names a "legacy freeze", and sync never changes a `Purpose`. Task 7.3 edits it in the archive commit as a mechanical current-state correction.

**Requirement map** (RN = renamed and modified, M = modified, R = removed, A = added):

| Capability | Requirement today | Op | Requirement after |
| --- | --- | --- | --- |
| `analytics-and-operations` | Target Durable Job Record And Execution | RN | Durable Job Record And Execution |
| | Target Job Recovery, Schedules, And Retention | RN | Job Recovery, Schedules, And Retention |
| | Target Pricing And Refresh Signal Execution | RN | Pricing And Refresh Signal Execution |
| | Target Operator Console And Recovery | RN | Operator Console And Recovery |
| | Target Operator Job Commands | RN | Operator Job Commands |
| `catalog-management` | Selection-Provenance And Commander Catalog Readiness | M | same |
| | Catalog Card Presentation Semantics | M | same |
| | Target Catalog Ingestion | RN | Catalog Ingestion |
| | Target Seed Bootstrap And Symbology Refresh | RN | Seed Bootstrap And Symbology Refresh |
| `collection-management` | Catalog Finish Availability And Legacy Unknown Finish | RN | Catalog Finish Availability And Unknown Finish |
| | Finish-Aware And Condition-Aware Valuation | M | same |
| | Authenticated Collection Maintenance Journeys | M | same |
| | Catalog Replacement Keeps Collection Copies | M | same |
| | Target Serialized Group Mutation | RN | Serialized Group Mutation |
| | Target Collection Input Bounds | RN | Collection Input Bounds |
| `current-state-documentation` | Honest Implemented-State And Local-Topology Status | M | same |
| | Accepted-But-Not-Current Decision Records | RN | Decision Records With Current State |
| | Continuous Documentation Quality Checks | M | same (the docs index replaces the ExDoc extras list; no `mix` commands) |
| `delivery-and-operability` | Repeatable Target Local Topology | RN | Repeatable Local Topology |
| | Release-Shaped Target Image | RN | Release-Shaped Image |
| | Separate Liveness, Readiness, and Catalog Compatibility | M | same |
| | Structured Redacted Local Diagnostics | M | same |
| | Compact Target Validation Gate | RN | Compact Validation Gate (on the text `accelerate-target-validation` syncs) |
| | Local Reset and Recovery Boundaries | M | same |
| | Collection Diagnostics | M | same |
| | — | A | Canonical Naming Guard |
| | — | A | One-Time Data Import |
| `identity-and-access` | Unified Browser Access Entry, Durable Browser Session Lifecycle, Recent Authentication Boundary, Password Compatibility Boundary, Confirmed Email And Locale Settings | M | same |
| | First-Party OAuth And OIDC Surface | R | covered by First-Party OpenIddict Provider |
| | Seeded Documentation Client Compatibility | R | covered by Local Client Registration |
| | Strong Restart-Durable First-Party Signing Credentials | R | covered by Durable Signing And Data Protection Credentials |
| | Target Adopted Identity Persistence | RN | Identity Persistence And Database Guard |
| | Target Browser Session Protection | RN | Browser Session Protection |
| | Target External Identity Issuer Binding | RN | External Identity Issuer Binding |
| | Target First-Party OpenIddict Provider | RN | First-Party OpenIddict Provider |
| | Target Durable Signing And Data Protection Credentials | RN | Durable Signing And Data Protection Credentials |
| | Target Local Client Re-Registration | RN | Local Client Registration |
| | Target Server-Side Authorization Policies | RN | Server-Side Authorization Policies |
| | Cross-Runtime Identity Artifact Rejection And Forced Reauthentication | RN | Foreign Identity Artifact Rejection |
| | Target Development Mail Preview | RN | Development Mail Preview |
| | Target Credential Endpoint Abuse Controls | RN | Credential Endpoint Abuse Controls |
| | Target Local Administrator Provisioning | RN | Local Administrator Provisioning |
| `modern-dotnet-platform` | Feature-First .NET Modular Monolith, Catalog Read Feature, Operations Feature Owns Durable Execution | M | same |
| | Direct Target Runtime Boundary | RN | Self-Contained Runtime Boundary |
| | Target-Owned OpenAPI and Failure Contract | RN | OpenAPI and Failure Contract |
| | Accounts Feature Owns Target Identity | RN | Accounts Feature Owns Identity |
| | Explicit Target Persistence and Identity Inspection Ownership | RN | Explicit Persistence Ownership |
| | Collection Feature And Target-Owned Collection Table | RN | Collection Feature And Collection Table |
| `openspec-change-governance` | Exact deletion-only legacy freeze | RN | Exact deletion-only retired planning freeze |
| | OpenSpec-only structured-work authority | M | same |
| `public-api` | Bounded Public REST Surface, Bearer Actor and Scope Enforcement, MTG Catalog Search Contract, MTG Catalog Detail and Print Contracts | M | same |
| | Target Interactive API Documentation | RN | Interactive API Documentation |
| | Target Administrator Catalog Import | RN | Administrator Catalog Import Execution |
| | Target Collection Card Wire Contract | RN | Collection Card Wire Contract |
| `vue-frontend-application` | Vue 3 Strict-TypeScript Application, Generated Browser API Boundary, Same-Origin Release and Fast Development Loop, Catalog Browse, Search, And Detail Experience, Administrator Operations Console Experience, Collection Experience | M | same |

Every delta was drafted against the main specs as of 2026-11-23. Before archive, task 7.1 rebases the deltas on the then-current main specs, including whatever `accelerate-target-validation` and any other archived change synced.

### 9. Guard

**One check.** The guard is a repository text scan. Because it splits identifiers at case and separator boundaries, it sees every type, member, and file name that a reflection test would, so no architecture test is added.

**One term list.** `scripts/naming/terms.json` is the only place the banned terms, banned `target` forms, allowlist, MTG Legacy file list, MTG rules paths, and temporary exemptions are written. The scan's test cases live beside it in `scripts/naming/cases.json`. Because data files are not scanned, the scan needs no self-exemption, and no scanned source file has to spell a banned term; the one permanent exception is `legacy-planning-manifest` (Decision 5).

**Text scan.** `scripts/check_naming.mjs` with `scripts/check_naming.test.mjs`, run as `pnpm check:naming` and `pnpm test:naming` in the CI governance job. It reads tracked and non-ignored untracked files from `git ls-files`, offline and deterministic, and reports `path:line:column` with the matched term.

- **Scope:** `src/backend/**`, `src/frontend/**` (excluding `node_modules` and generated `src/api/generated/schema.ts`, which A2 regenerates clean), `tests/**`, `scripts/**`, `compose.yml`, `Dockerfile`, `.dockerignore`, `.github/workflows/**`, `package.json`, `README.md`, `AGENTS.md`, `docs/**`, and `openspec/specs/**`.
- **Not scanned:** `openspec/changes/**` (including `archive/**`), `tools/data-import/**`, `.codex/**`, and data files (`*.json`, `*.jsonl`, `*.tsv`, `*.sql`, `*.gz`, `*.png`, `*.ico`, and every file under a `Fixtures/` or `fixtures/` directory). `package.json` is scanned despite being JSON, because it holds script names. The rules assemblies are scanned like everything else, except that the `target` forms are off there (Decision 5).
- **Decision records:** for files in `docs/decisions/`, only the file name, the first heading, and `decision-index.md` are scanned; record bodies keep their text.
- **Terms:** Decision 5's banned terms (case-insensitive) and banned `target` forms (case-sensitive), with its allowlist, all read from `terms.json`.
- **MTG Legacy format:** allowed only as `Legacy` or `"legacy"` in an explicit file list: `src/backend/Grimoire.Server/Features/Catalog/Internal/Rules/LegalityProductRule.cs`, `tests/Grimoire.Server.IntegrationTests/Catalog/CatalogReadPresentationRuleTests.cs`, `openspec/specs/catalog-management/spec.md`, `openspec/specs/deck-management-and-import/spec.md`, and `openspec/specs/delivery-and-operability/spec.md` (whose naming-guard requirement names the exception). The owning changes add their format files to the list.
- **MTG targeting:** the banned `target` forms do not apply in the rules assemblies (`src/backend/Grimoire.GameRules*/**`, `tests/Grimoire.GameRules*/**`), `openspec/specs/mtg-rules-capabilities/spec.md`, `openspec/specs/commander-playtesting/spec.md`, and the playtesting and rules paths those changes add to the list. Elsewhere, MTG prose such as "target creature" or "single-target" matches no banned form.
- **Temporary exemptions:** each names its paths and its owning change, and the scan fails once the named change is no longer under `openspec/changes/` (archived or deleted), so every exemption expires with its change. The initial list:

  | Paths | Owning change |
  | --- | --- |
  | `openspec/specs/**` (main specs lose the old terms only when this change archives with normal sync) | `establish-canonical-app` |
  | `src/backend/Grimoire.Server/Features/Decks/**`, `tests/**/Decks/**`, `tests/Fixtures/decks/**`, `scripts/target/deck-parity/**` (after B4, `scripts/perf/decks/**` or wherever the owning change moves it), and `Infrastructure/Diagnostics/DiagnosticEvents.Decks.cs` | `migrate-decks-and-import` |
  | `src/backend/Grimoire.Server/Features/Analytics/**`, `tests/**/Analytics/**`, `tests/Fixtures/analytics/**`, `scripts/target/analytics-parity/**` (likewise), and `Infrastructure/Diagnostics/DiagnosticEvents.Analytics.cs` | `migrate-analytics` |
  | `src/backend/Grimoire.GameRules*/**`, `tests/Grimoire.GameRules*/**`, and other rules paths once they exist | `port-mtg-rules-kernel` |
  | playtesting paths, once they exist | `migrate-commander-playtesting` |

  Task 7.3 removes the `establish-canonical-app` row in the archive commit, so CI stays green from task 5.2 through the archive.
- **Tests:** `cases.json` holds positive and negative cases for every banned term and `target` form, every allowlist entry (including MTG rules text such as "target creature", "single-target", and "Legacy" in a format list), the case-sensitive `target` rule ("targets", "targeted"), identifier splitting (`parseTargetConnectionString`, `targetImage`), the decision-record split, data-file exclusion, the rules-assembly `target` allowance with the other terms still banned there, the docs and specs scope, the permanent `legacy-planning-manifest` entry, and exemption expiry. These cases replace a throwaway CI branch: they prove each scanned area fails on a seeded term.

The guard is wired into CI only after every lane has merged and the scan is clean apart from the temporary exemptions (task 5.2).

### 10. Documentation

- `README.md`, `AGENTS.md`, `docs/architecture.md`, `docs/development/development.md`, and `docs/operations/operations.md` describe the app only: its topology, commands, recovery, and features. Unbuilt features (decks, analytics, rules, playtesting) are described as not implemented, without naming where they came from.
- `AGENTS.md` loses the Phoenix sections and rules entirely (Phoenix Rules, the Phoenix parts of Working Rules and Architecture Rules, Docker and CI's two-entry-point rule, the `mix precommit` rule, the `@moduledoc`/`@doc` and `mix.exs` extras expectations). It keeps its OpenSpec governance and its stack rules, reworded canonically: "Legacy mappings against the preserved database stay read-only …" becomes the database rule of Decision 3; "Target Stack Rules" becomes "Stack Rules"; `pnpm target:validate` becomes `pnpm validate`.
- `docs/README.md` is a new index of every current guide under `docs/` except the decision records (indexed by `docs/decisions/decision-index.md`). `scripts/check_docs.mjs` replaces its `mix.exs` extras rule with a check that every such guide is listed exactly once and every listed path exists, and drops the `mix` task command check, the basename-uniqueness rule, and the misrouted-basename rule, which existed for ExDoc.
- Decision records keep their bodies. Record 0003 is renamed (Decision 6). Records 0003 and 0004 change `Current state` to `Current`, because the app they chose is now the only runtime; that is an in-place current-state update the decision-record rule allows.
- `scripts/check_openspec_governance.mjs` and its test rename their identifiers and messages from "legacy" to "retired planning"; the frozen path and hash pairs and the manifest's own path (`legacy-planning-manifest`, permanently allowed by Decision 5) are unchanged.
- `docs/operations/operations.md` documents `pnpm reset --discard-data`, the backups under `.tmp/backups/`, restoring a backup with a re-stamp (Decision 6), the `--profile validate` option, and that `grimoire-app` holds the owner's data.

### 11. Active changes and coordination

This change does not edit another change's artifacts. The orchestrator sends each owner a re-scope request when this plan commits (task 1.3), so the owners can adjust before Slice 2 lands:

| Change | Re-scope |
| --- | --- |
| `modernize-grimoire-platform` | Replace its task 6.2 (`cut-over-and-retire-phoenix`, built on in-place adoption) and its tasks 6.3, 6.4, 7.1, and 7.2 with this change and this change's import run (task 6.3 here); restate the program as building the app rather than migrating to it, wherever its remaining open tasks depend on that. |
| `migrate-decks-and-import` | Drop the Phoenix-shape adoption steps in favor of owned tables created by the app; replace the parity harness (`scripts/target/deck-parity/`) and its `mix` generator with app-owned fixtures; rename `DeckImportElixirText`; add the `decks` group (tables, column map, parents) to the import tool's table map and run that group's import once its tables exist (Decision 4). |
| `migrate-analytics` | The same for analytics and the `analytics` group; drop lane I (identity v2), because the canonical identity v1 already omits `analytics_access` (if lane I has already landed, canonical v1 is that shape, Decision 3); delete `analytics-parity/reference.exs`; rename `ElixirDecimal` and `AnalyticsText`'s Elixir references. |
| `port-mtg-rules-kernel` | Being rewritten in another session now; that session receives this design and applies the same rules. It owns no tables and no import group. Nothing here edits it. |
| `migrate-commander-playtesting` | Drop parity and adoption framing; add the `rules` group (tables, column map, `catalog` among its parents) to the import tool's table map, or mark its tables skipped and regenerate the data, and run that group's import once `migrate-decks-and-import` has created the banlist tables and this change's ruleset tables exist (Decision 4). |

**Import tool lifetime.** The last of `migrate-decks-and-import`, `migrate-analytics`, and `migrate-commander-playtesting` to import or skip its group deletes `tools/data-import/` and removes the "One-Time Data Import" requirement, after the owner confirms every group. Each request says so.

Each re-scope removes its exemption row from the guard when its change archives (the guard enforces that).

**`accelerate-target-validation`.** It edits only `scripts/target/stack.mjs` and its test, `src/frontend/e2e/support/*`, the Playwright config, two e2e specs, the test `[Collection]` attributes, and the two target guides; it does not edit `package.json` or CI. Work that touches those files waits for it to merge:

- **Waits:** every deletion, the seed move, and the doc edits (task 2.3, which edits `stack.mjs`, its test, and `docs/development/target-development.md`, and must land as one commit to keep `check:docs` green), lane A1 (gate SQL in `stack.mjs`, e2e harness names), lane A2 (`stack.mjs`, the e2e harness, renamed test classes), and Slice 4 lanes B1 to B5, which start from A2's commit anyway.
- **Starts after task 1.3:** the tag and the reference worktree (task 2.2), lane B6 (the scan and its cases touch no shared file until integration), and lane I1 (the import tool, built against this design's names; its rehearsal still waits for task 5.4).

**Owner data.** No step in this change starts, stops, removes, or writes `grimoire-db-1`, `grimoire_postgres-data`, or anything else in the owner's `grimoire` Compose project. `grimoire-db-1` is stopped now and stays stopped; there is no runbook step to start it. Only the import tool reads the source: `docker inspect`, a read-only mount of its volume into a labelled scratch copy while it is stopped, and, only if it is running, `pg_dump` and counts in one read-only snapshot.

### 12. Slices, lanes, and ownership

The orchestrator owns `openspec/changes/establish-canonical-app/**`, the task ledger, every commit, and integration. Every lane excludes the in-flight paths of other changes (`src/backend/Grimoire.Server/Features/Decks/**`, `Features/Analytics/**`, `Infrastructure/Diagnostics/DiagnosticEvents.Decks.cs`, `Infrastructure/Diagnostics/DiagnosticEvents.Analytics.cs`, `tests/**/Decks/**`, `tests/**/Analytics/**`, `tests/Fixtures/{decks,analytics}/**`, `scripts/target/deck-parity/**`, `scripts/target/analytics-parity/**`, `src/backend/Grimoire.GameRules*/**`, `tests/Grimoire.GameRules*/**`), except that lane A2 applies the shared renames of Decision 6 inside them.

| Slice | Lane | Write scope |
| --- | --- | --- |
| 1 | Orchestrator | This change's artifacts. |
| 2 | Orchestrator | The tag and worktree (task 2.2); the deletions of Decision 1, the seed move, and the minimal doc edits, in one commit (task 2.3). |
| 2 | A1, database model | Whatever Decision 3 needs, found by grep, anywhere outside the in-flight paths. A1 runs alone in Slice 2, so no other lane shares its files. Review found, besides `Infrastructure/Persistence/**`, `Configuration/**`, the shape steps, the manifests, the migrations, and `appsettings*.json`: `Features/Catalog/Internal/Persistence/CatalogEntities.cs` (`TargetJobId`, `ObanJobId`, `SnapshotJobId`), `Ingestion/CatalogImportAudits.cs`, `Summaries/CatalogStaleRefreshScan.cs`, `Summaries/CatalogRefreshJobSummaries.cs`, and the Signals and Pricing code for the job columns; `scripts/target/operations-evidence/lib/db.mjs` and its test; `AccountsReadinessCheck.cs`, `Provider/ProviderCredentials.cs`, `Credentials/CredentialProvisioningStep.cs`, and `CredentialMaterialAuditTests.cs` for `TargetCredential`; `Infrastructure/Diagnostics/TargetDiagnosticEvents.cs`, `TargetProcessFailureReporter.cs`, and `TargetProcessFailureBoundaryTests.cs` for the inspection mode; and the gate SQL in `scripts/target/stack.mjs`, the e2e harness's table, role, and configuration-key names, and `Target__Platform__WebRole` in `compose.target.yml`. |
| 3 | A2, mechanical renames | Decision 6's grep rule: every listed occurrence anywhere in the tracked tree, including `src/frontend/src/features/catalog/urlState.test.ts`, the `catalog.v3.data.sql` rename with its e2e consumers, the two OpenAPI description strings, `src/frontend/scripts/contract.mjs`, regenerated `schema.ts`, the database name in Compose, stack scripts, and the e2e harness, and path references in current docs. |
| 4 | B1a | Comments and prose in `Features/Accounts/**`. |
| 4 | B1b | Comments and prose in `Features/Catalog/**`. |
| 4 | B1c | Comments and prose in the rest of `src/backend/**`, except B4's host-default files. |
| 4 | B2 | Test comments, test-method and data-row names, and fixture renames under `tests/**`. |
| 4 | B3 | `src/frontend/**`: copy, the finish label, comments, the e2e harness names, and `GRIMOIRE_DEV_PROXY_ORIGIN`. |
| 4 | B4, tooling | `package.json`, `pnpm-lock.yaml`, `compose.yml`, `Dockerfile`, `.dockerignore`, `.gitignore`, `.editorconfig`, `scripts/**` except the docs and governance checks and B6's files, `.github/**` except the guard wiring, and the host defaults `src/backend/Grimoire.Server/appsettings.json` and `Properties/launchSettings.json`. |
| 4 | B5, docs | `README.md`, `AGENTS.md`, `docs/**`, `scripts/check_docs*.mjs`, `scripts/check_openspec_governance*.mjs`. B5 branches from B4's reviewed commit, because the docs name B4's commands and paths. |
| 4 | B6, guard | `scripts/check_naming*.mjs` and `scripts/naming/**`, plus the two package scripts, handed to B4's `package.json` through the orchestrator. B6 may start after task 1.3. |
| 5 | Orchestrator | Guard wiring in CI, integration, implementation review, the import rehearsal and run, and archive. |
| 5 | I1, import tool | `tools/data-import/**`. I1 may start after task 1.3; its rehearsal waits for task 5.4. |

A1 and A2 each run alone, so their sweeping edits never collide. B1 to B4 start from the A2 commit in their own worktrees. A file in two lanes' scopes belongs to the lane named first in the table; any other cross-lane edit goes through the orchestrator.

**When a lane is done.** B1 to B4 are judged in their own worktrees. B5 and B6 are judged after integration: B5's `check:docs` depends on B4's commands and paths, and B6's scan is clean only once every other lane has merged (task 5.1).

### 13. Validation and acceptance gates

- **Slice gates.** The Slice 2 and Slice 3 commits pass `pnpm target:validate`. In Slice 4, `pnpm validate` runs after B4 merges and again after the last lane merges; every lane merge passes `pnpm run check:openspec`, `pnpm run check:docs`, `git diff --check`, and the checks of the areas it touched. Every commit passes `git diff --check`.
- **Removal.** `git ls-files` shows none of Decision 1's deleted paths; the image builds; the clean stack starts and reports catalog `not_ready`; `pnpm catalog:bootstrap` (or `pnpm target:catalog-bootstrap` before B4) makes it `available`.
- **Database model.** Tests prove: a create run on an empty database; verification on a second run; refusal of an unmarked `public` schema with a relation (including a database built from a schema with Phoenix's table names); refusal of a marker mismatch; refusal of a superuser migration role; re-stamp of a restored database; an interrupted first run leaves no unmarked relation; every shape step's create, verify, partial, and mismatch cases; the web-role fact check; and the absence of `--adopt-existing-identity`, the inspection mode, and every `oban` name.
- **Renames.** The build, OpenAPI drift gate, and every test pass; the regenerated documents differ from the committed ones only by the file names, the title, the problem-instance URN, the renamed operation IDs, and the rewritten description strings (three, including the health tag; task 3.1).
- **Owner-data separation.** `checkComposeConfig` passes for both profiles and fails with no variables set; `pnpm validate` run while `grimoire-app` is started with a user leaves its containers, volumes, and data unchanged; `pnpm reset` (`app` profile) refuses a database with users, refuses when it cannot count them, treats a missing volume as empty, writes a backup first with `--discard-data`, and needs `--discard-data --no-backup` when the database cannot start.
- **Guard.** `pnpm check:naming` and `pnpm test:naming` pass; the `cases.json` cases cover a seeded banned term in every scanned area and an expired exemption.
- **Import tool.** Its tests pass, and a rehearsal into a clean `grimoire-validate` project, from a backup of the owner's stopped database, matches every count and digest and passes the spot checks.
- **Review.** One independent implementation review per lane, plus a broad review of the integrated result, each until no material feedback remains.
- **Owner data.** Before and after every slice, `docker volume inspect grimoire_postgres-data` and the `grimoire-db-1` container state are unchanged, read with `docker inspect` only.

## Risks / Trade-offs

- **[Lost behavior knowledge]** Deleting Phoenix removes the easy way to check old behavior. → The tag and the read-only worktree keep every file readable; vectors already produced become fixtures.
- **[Silent data loss in the import]** A column or table missed in the map would vanish. → The table-map completeness rule refuses unmapped columns and unmapped non-empty tables, and verification compares digests over every copied column.
- **[Owner data touched by accident]** A script bug could act on the owner's containers. → The stack keeps its `grimoire_` and project refusals, `migrate` refuses a superuser role, the import tool's source module allows only `docker inspect`, a read-only volume mount, and (for a running source) `pg_dump` and read-only counts, and every slice checks the owner's volume and container before and after.
- **[Over-broad `target` ban]** A blanket ban would hit MTG rules and framework names. → Only listed compounds and phrases are banned, with an explicit allowlist and tests for MTG text.
- **[Conflict with in-flight work]** Renames could collide with uncommitted deck and analytics work. → Their paths are excluded except for A2's shared renames, A2 runs alone, and exemptions expire only when those changes archive.
- **[Spec deltas drift before archive]** Other changes may sync text first. → Task 7.1 rebases every delta on the then-current main specs and re-runs strict validation.
- **[Squashed migrations lose upgrade paths]** A developer database from before this change cannot upgrade. → Every local app database is disposable; the guard refuses it with `unmarked_public_schema`, and `pnpm reset` recreates it.
- **[Routine commands wipe imported data]** `validate`, the restart gates, perf, and the operations evidence used the day-to-day volume. → They run in the `grimoire-validate` profile, whose Compose values only `stack.mjs` sets and `checkComposeConfig` tests; `reset` refuses a database with users unless `--discard-data`, fails closed when it cannot count, and backs up first.
- **[Writers during the import]** The app's worker or a sign-up could write while rows are copied. → `import` requires `web` and `worker` stopped, holds the migration lock, refuses while another session is connected, and the stack stays down until `verify` passes.
- **[Data for unbuilt features]** Deck and analytics rows have no app tables yet. → The import runs per table group; those groups import when their owning changes land, and the tool lives until the last of them.
- **[Stopped source]** `grimoire-db-1` is stopped, and starting it would write its volume. → `backup` copies the volume through a read-only mount and dumps the copy; nothing starts the source.
- **[Imported bcrypt hashes]** The app must keep bcrypt verification for imported users. → The password rule stays; only its framing changes.

## Migration Plan

1. Slice 1: write, review, and commit this plan.
2. Send the re-scope requests; create the tag and reference worktree; start lanes B6 and I1.
3. After `accelerate-target-validation` merges: one commit with every deletion, the seed move, and the minimal doc edits, then lane A1 (database model, squash, Data Protection).
4. Slice 3: mechanical renames.
5. Slice 4: six parallel lanes.
6. Slice 5: wire the guard, integrate, review, rehearse and run the import of the identity, catalog, and collection groups, rebase deltas, and archive with normal sync.

Rollback is fix-forward: each slice is a commit on top of the last, and the Phoenix code stays reachable at `phoenix-final`.

## Open Decisions

None. Decision points the Repository Owner did not settle are listed as orchestrator decisions below, with reasons, and plan review may challenge them.

## Repository Owner Decisions

Decided 2026-11-23:

1. Remove the Phoenix application from the branch, tag the last commit that has it `phoenix-final`, and read unported behavior from a read-only worktree of the tag outside tracked paths. The owner never needs to run Phoenix again.
2. The app always creates its own clean database. The owner's data comes over once through a separate, deletable import tool, read-only against the source and after a restore-tested backup. Adoption, the identity inspection mode, Phoenix-shape upgrades, `oban_*` handling, and the related tests go away. The guard keeps the marker match and refuses an unmarked non-empty `public` schema. Catalog rows are copied, not re-imported.
3. Retire migration-era naming in the app, tests, scripts, configuration, CI, and current docs, with the exceptions of Decision 5.
4. Phoenix is a behavior reference, not an oracle: no byte-exact parity tooling; harnesses that run `mix` are deleted; useful vectors become app-owned fixtures.
5. Local app databases may be reset; squash the platform migrations into one baseline; change the Data Protection purpose to a neutral one now.
6. The "Unknown (legacy)" finish label becomes "Unknown".

Running containers and volumes that hold the owner's data are never touched, stopped, or written.

## Orchestrator Decisions

| Decision | Reason |
| --- | --- |
| Shape manifests restart at version 1. | Every local database is reset and the marker table is renamed, so no database can carry an old version; version 1 says "first owned shape" plainly. |
| Drop the `origin` column from the marker and shape-version table. | Only `created` remains; a column with one value is noise. |
| Drop `users.analytics_access` from identity v1 now. | Owner decision OD-1 (2026-11-21) already drops it; without adoption, no upgrade step is needed, and `migrate-analytics` loses its lane I. |
| Remove Phoenix's `oban_job_id` and `snapshot_job_id`; rename the app's job columns to `job_id` and `snapshot_job_id`. | The app never wrote the Phoenix columns, and the canonical names would otherwise collide. |
| Keep the identity preflight and re-stamp, renamed. | Restoring a backup of the app's own database still needs them; only adoption is gone. |
| Keep the hardened read-only connection, renamed `ReadOnlyConnection`. | The preflight uses it; only the inspection use is removed. |
| Squash the Accounts migrations as well as the Platform ones; leave Operations alone. | Renaming `TargetCredential` rewrites the Accounts designer and snapshot anyway; Operations carries no banned name. |
| Move the seed bundle to `src/catalog-seed/mtg/`. | Deleting `src/priv` would delete it; it is a source asset shared by the host and the image, not backend build output. |
| Application OpenAPI document title "Grimoire Application API" in `openapi/grimoire.json`. | The public document is already titled "Grimoire API"; two documents with one title are indistinguishable in tooling. |
| Problem-instance URN `urn:grimoire:problem:app-api`. | It marks `/app-api` failures; `app-api` names the route family. |
| Host defaults point at the `validate` profile (database port 55434, development proxy :4110), except `appsettings.json`'s `Identity:Issuer`, which stays `http://localhost:4100`. | Native runs and design-time tools must never reach the owner's `grimoire-app` data; the issuer default stays because tests pin it, and the `http` and `migrate` launch profiles set the :4110 issuer for native runs. |
| Compose project `grimoire-app`, services `db`, `migrate`, `web`, `worker`. | The hyphenated name cannot collide with the owner's `grimoire` project or its `grimoire_` volumes. |
| Volume label `grimoire.disposable`, `true` on `grimoire-validate-*` and `false` on `grimoire-app-*` (from the required `GRIMOIRE_DISPOSABLE`). | The old label key carried `target`; the new one says what the label means. Review of lane B4 found that labelling the owner's only real data disposable invites a future cleanup by label to delete it, so the `app` profile says `false` and both the config check and the pre-delete volume check require the profile's value. |
| Import tool under `tools/data-import/`, with no package script and no CI job. | Deleting one directory removes it; it runs once. |
| The import reads only from a restored copy of the backup. | It proves the backup restores, and the source sees at most `docker inspect`, a read-only mount, or `pg_dump` and counts. |
| Import per table group, each group once, with parents verified first; the last owning change deletes the tool. | Deck and analytics data has no app tables yet; a single one-time import would lose it or hold this change open. |
| `import` runs with `web` and `worker` stopped, under the migration lock, refusing while other sessions are connected. | The daily-signal cron and sign-ups write the same tables; a quiet database keeps the copy and the digests exact. |
| A stopped source is copied through a read-only mount and dumped from the copy; nothing starts it. | `grimoire-db-1` is stopped, and starting it would write its volume. |
| The rehearsal destination is `grimoire-validate`, and the safety rule names it. | The rehearsal must not touch `grimoire-app` and must still be allowed by the tool. |
| `verify` runs once, before the stack starts; sign-in and readiness checks run after, as `spot-check`. | A sign-in rehashes the password and sets `last_login_at`, so it must follow the digest comparison. |
| The import keeps `source.dump` under the ignored run directory as the owner's backup; `discard --group` undoes a group that has not passed `verify`. | The owner keeps a restorable copy of the source, and a failed verification has a clean way back. |
| Import records are kept per destination marker: `.tmp/data-import/{imported,verified,spot-checked}/<marker id>/<group>.json`. | A rehearsal into `grimoire-validate` and the real run into `grimoire-app` must never satisfy or block each other's parent checks or single-shot `verify`. |
| `import` writes an in-flight record before it streams and finalizes it after the commit; `discard` accepts an in-flight record and `verify` refuses one. | A commit can succeed while the tool fails to read the result; without the record, the rows would exist with nothing to verify or discard them. |
| For a running source, `restore-test` writes `clients.json` from the restored copy. | Reading `oauth_clients` is outside the running source's statement allowlist (snapshot, table list, counts). |
| The identity shape version is read from `database_marker.manifest_version`. | `shape_versions` has rows only for `catalog` and `collection`; the identity manifest version lives on the marker. |
| `spot-check --group identity` signs in itself through `POST /app-api/account/password-sessions`, with the owner's password read without echo (the test password in a rehearsal), and fails when its input closes before Enter. An account with no password is checked by an emailed-link sign-in the owner makes, and the record names the `method`. | The owner's account has no password (it signs in by emailed link), which the first 6.3 attempt found. The browser has no password form by design, so "sign in, then press Enter" had nothing to sign in with; the 6.2 rehearsal also showed an unanswered prompt exiting 0 without a record. |
| `verify --group identity` reports issuer differences without failing. | Re-importing would copy the same value; a mismatch breaks external sign-in linking, so the README tells the owner to fix the provider configuration before starting the stack. |
| `migrate` refuses a superuser role. | A misconfigured run against another server's superuser must not create anything there. |
| `docs/README.md` replaces the ExDoc extras list; basename rules are dropped. | The owner asked for an app-owned list; the basename rules existed only for ExDoc. |
| Only work that touches `accelerate-target-validation`'s files waits for it (Decision 11). | It edits `stack.mjs` and its test, the e2e harness, the Playwright config, two e2e specs, test `[Collection]` attributes, and the two target guides; the rest can start. |
| Re-scope requests go out when this plan commits. | Owners can adjust their plans before Slice 2 lands. |
| A1 and A2 scopes are defined by grep, not by file lists. | Each runs alone, and a list would miss files (review found more than a dozen). |
| Self-expiring exemptions tied to change names. | No exemption can outlive the work that needs it. |
| A2 renames the database to `grimoire` across backend, tests, Compose, and stack scripts. | The name crosses lane boundaries; one lane changing all of it keeps the stack and host runs consistent. |
| `grimoire-app` holds owner data only. Validation, restart gates, perf, operations evidence, and host defaults use the `grimoire-validate` profile, whose Compose values (volumes, ports, issuer, image tag) only `stack.mjs` sets. In the `app` profile, `pnpm reset` refuses a database with users unless `--discard-data`, backs it up first, treats a missing volume as empty, and fails closed, with `--discard-data --no-backup` as the explicit way past a database that cannot start. | After the import, the day-to-day database holds the owner's real data, and no routine command may be the thing that deletes or changes it. |
| One text scan with one term list in `scripts/naming/terms.json`; no architecture test. | Identifier splitting already sees every name; a second check would add a test-project copy step and a lane conflict for no extra coverage. |
| `target` rules are case-sensitive and whole-word, with hyphenated forms limited to listed compounds. | Case-insensitive matching flagged "targets" and "targeted", and a broad `target-` rule flagged MTG "single-target". |
| Drop "port of/from/to" and "preserved" from the banned terms. | They match ordinary English and network wording. |
| `legacy-planning-manifest` is allowed permanently. | It names a frozen file that two checkers must spell. |
| The rules assemblies are scanned with only the `target` forms off, under a temporary exemption owned by `port-mtg-rules-kernel`. | Targeting is game language there, but the other banned terms must still be caught; the exemption covers that change's in-flight text until it archives. |
| A temporary exemption for `openspec/specs/**`, owned by this change. | Main specs lose the old terms only at archive; without it CI is red from task 5.2 to the archive. |
| `pnpm validate` runs after B4 and after the last merge, not after every lane. | The lanes in between change comments, names, and docs that the per-area checks cover. |
| Records 0003 and 0004 become `Current`. | The app they chose is the only runtime once Phoenix is gone. |

## Plan Review Evidence

### Round 1 (2026-11-23)

Two independent reviewers read the plan against the repository, the main specs, and a strict validation and normal-sync archive rehearsal of their own. The orchestrator decided every finding; the resolutions below are in this revision.

**Lane 1, data and import** (database model, import tool, owner-data protections): 6 material, 13 minor.

| Finding | Resolution |
| --- | --- |
| M1. Deck and analytics data had no way in after a one-time import into an empty destination. | Import runs per table group, with parents verified first; later groups import when their owning changes land; the last of them deletes the tool (Decisions 4 and 11). |
| M2. No mechanism kept `grimoire-validate` off `grimoire-app`'s volumes, ports, issuer, and image. | Compose reads those values from variables only `stack.mjs` sets, per profile; validate builds `grimoire-validate:local`; `checkComposeConfig` tests both profiles; the validate guard refuses `grimoire-app-*` volumes (Decision 6). |
| M3. Host defaults, perf, and operations evidence still targeted the day-to-day database. | `grimoire-app` holds owner data only; those tools and defaults use the `validate` profile, in B4's scope (Decisions 6 and 12). |
| M4. Nothing stopped other writers during the import. | `web` and `worker` stopped, migration lock held, `database_busy` while other sessions are connected, stack down until `verify` passes (Decision 4). |
| M5. No path if `grimoire-db-1` is stopped; starting it writes its volume. | A stopped source is copied through a read-only mount into a labelled scratch volume and dumped there; nothing starts it, and no runbook step does (Decisions 4 and 11). |
| M6. The rehearsal's throwaway project contradicted the tool's safety rule. | `grimoire-validate` is an allowed destination, named in the safety rule and the spec (Decision 4). |
| m1. Dump and counts came from different snapshots. | Running source: counts and `pg_dump --snapshot` share one `REPEATABLE READ READ ONLY` snapshot. |
| m2. Cleanup left an anonymous volume with owner data. | Scratch containers use labelled named volumes; cleanup uses `docker rm -v` and removes them. |
| m3. The spec forbade writing the destination. | The spec names the destination's group tables as the second allowed write. |
| m4. The digest could exceed PostgreSQL's 1 GB text limit. | Rows are hashed first, then the row hashes are aggregated in primary-key order. |
| m5. The sign-in spot check changes `users`; the rehearsal can't use the owner's password. | `verify` runs once before the stack starts; `spot-check` follows; `--rehearsal` sets a known test hash in the restored copy. |
| m6. Dropped OAuth clients were silent; issuer unchecked. | `backup` lists source client IDs and redirect URIs (no secrets); `verify` checks every stored issuer. |
| m7. Reset needed fail-closed and restore guidance. | Reset refuses when it cannot count users; the operations guide documents restore plus re-stamp (Decisions 6 and 10). |
| m8. Seed move missed hard-coded paths. | Decision 1 and task 2.4 name every reference, found by grep. |
| m9. `catalog.v3.data.sql` rename had no single owner. | A2 renames it with its e2e consumers. |
| m10. Re-scope requests went out too late; identity v2 timing. | Requests go out at task 1.3; if `migrate-analytics` lands identity v2 first, canonical v1 is that shape. |
| m11. Old `grimoire-target-*` volumes were orphaned. | Task 4.10 deletes them. |
| m12. An empty database on the owner's superuser passed the guard. | `migrate` refuses a superuser role (`migration_role_superuser`). |
| m13. Source `snapshot_job_id` collides by name with the app's column. | A table-map test proves the source column is dropped and never copied by name. |

**Lane 2, naming, specs, and lanes** (vocabulary, guard, spec deltas, docs, lane scopes): 7 material, 13 minor.

| Finding | Resolution |
| --- | --- |
| M1. CI would be red from task 5.2 to the archive because of `openspec/specs/**`. | A temporary exemption for `openspec/specs/**`, owned by this change, removed in the archive commit; the main-spec check moves after task 7.3. |
| M2. The `target` rules flagged "targets", "targeted", and MTG "single-target". | Case-sensitive, whole-word matching; hyphenated forms limited to listed compounds; the MTG rules and playtesting specs allowed (Decision 5). |
| M3. A1's file list couldn't hold its own work. | A1 runs alone with a grep-defined scope; the files review found are named (Decision 12). |
| M4. A2's table and sweep were incomplete. | A2's scope is a grep rule over every `Target…`, `target_…`, `grimoire_target`, and OpenAPI file-name occurrence; the table gives names only; `urlState.test.ts` is included (Decision 6). |
| M5. Lane scopes overlapped, and some done criteria couldn't be met in a lane. | B6's files are carved out of B4; the architecture test is dropped, ending the B2 overlap; B5 branches from B4; B5 and B6 are judged after integration. |
| M6. Slice 2's `check:docs` would fail on removed `mix` commands and Phoenix-guide links. | The deletion commits make the minimal doc edits (tasks 2.3 and 2.4). |
| M7. Same as lane 1 M2; reset also refuses `COMPOSE_*` variables. | Same resolution: variables set only by `stack.mjs`, never through `COMPOSE_*`. |
| 1. "port of/from/to" and "preserved" hit ordinary English. | Dropped; "ported" and "porting" stay. |
| 2. Mid-identifier `Target` escaped the scan. | Identifier splitting applies to `target`. |
| 3. Two checkers must spell `legacy-planning-manifest`. | Permanently allowed. |
| 4. Design and spec disagreed on the rules assemblies. | They are not scanned at all, in both (superseded in Round 2). |
| 5. B1c would rewrite the deck and analytics diagnostic files. | Both are in the in-flight exclusions. |
| 6. Fate of `collection-parity/run-target.mjs` and `corpus.json` unstated. | Both deleted; `lib/corpus.mjs` keeps only what `perf.mjs` imports (Decision 7). |
| 7. Seed move missed paths and `.gitignore` entries. | Named in Decision 1 and task 2.4; B4 drops `target/` and `!scripts/target/`. |
| 8. OpenAPI description strings feed the documents. | A2 rewrites both before regenerating. |
| 9. Recovery copy and the rollback scenario still said plain `pnpm reset`. | Both name `--discard-data`; reset fails closed. |
| 10. Add a `docker start grimoire-db-1` runbook step. | Overruled by the orchestrator: the source stays stopped, and `backup` copies it read-only. |
| 11. The wait for `accelerate-target-validation` was broader than needed. | Only work on its files waits; the rest starts after task 1.3 (Decision 11). |
| 12. Simplify: drop the architecture test, validate less often, replace the throwaway branch. | All three adopted. |
| 13. Finish scenario wording; 33 versus 34 renamed titles. | Scenario fixed; the count is 34 everywhere. |

**Validation after round 1 fixes:** `pnpm exec openspec validate establish-canonical-app --strict` reports the change valid. A normal-sync archive in a scratch copy of `openspec/` reports +2 added, 64 modified, 3 removed, and 34 renamed; the synced main specs carry no banned term or banned `target` form except the governance `Purpose` line (task 7.3) and the allowlisted MTG Legacy format. `pnpm run check:openspec`, `pnpm run check:docs`, and `git diff --check` pass.

### Round 2 (2026-11-23)

The same two lanes rereviewed the round 1 revision. Task numbers below are this revision's: the deletion moved into task 2.3, so Lane A1's tasks are now 2.4 and 2.5 and the Slice 2 commit is 2.6.

**Lane 1, data and import:** 1 material, 6 minor.

| Finding | Resolution |
| --- | --- |
| R2-M1. The fail-closed reset deadlocked on a stopped stack, and the validate profile always holds users. | Reset starts only `db` on an existing volume to count and back up; a missing volume counts as no users; `--discard-data --no-backup` is the documented way past a database that cannot start; the users check applies to the `app` profile only. The "Reset disposable state" and "Re-bootstrap after a reset" scenarios stay true (Decision 6, Local Reset requirement). |
| m1. An unset profile variable could fall back to a default project. | Compose uses `${VAR:?}`; a `checkComposeConfig` case proves `docker compose config` with no variables fails. |
| m2. The rehearsal left owner data in `grimoire-validate`, and the dump's fate was unstated. | Task 6.2 runs `pnpm reset --profile validate` after recording evidence; `source.dump` stays under `.tmp/data-import/<UTC stamp>/` as the owner's backup. |
| m3. The stopped-source copy could change file ownership, use the wrong server version, or miss a start in between. | The scratch container runs the source container's own image ID, the copy preserves ownership and modes, and `State.StartedAt`/`FinishedAt` are compared before and after. |
| m4. No way back from a group whose `verify` failed. | `discard --group` deletes the group's rows as the migration role, children first, and refuses for a verified group. |
| m5. Missing-parent rows, parent declarations, and shape checks were too rigid. | The import reports rows whose parent is missing; this change's groups refuse on them, later groups decide; parents are declared by the owning change (decks: `identity`, `catalog`); the shape check covers only the group's own and its parents' shapes. |
| m6. The lock, the busy check, and the copy could use different sessions. | All three run in one destination session. |

**Lane 2, naming, specs, and lanes:** 2 material, 4 minor.

| Finding | Resolution |
| --- | --- |
| R2-M1. Task 2.3 could not pass `check:docs` while the Phoenix guides and paths were still referenced. | Task 2.2 is only the tag and the reference worktree; every deletion, the seed move, and the doc edits (Phoenix guides, the Phoenix-source rule in `AGENTS.md`, the Phoenix row in `README.md`, the Phoenix data and layout lines in `docs/architecture.md`) land in one commit in task 2.3, after `accelerate-target-validation` merges. Decision 11's wait list says so. |
| R2-M2. The rules assemblies were left entirely outside the scan. | They are scanned with only the `target` forms off, under a temporary exemption owned by `port-mtg-rules-kernel`; the "own vocabulary check" wording is gone from the design and spec. |
| 1. The checked-in public document is `openapi/grimoire-public.json`. | It keeps its name; only the build's generated `obj/` copy follows `--file-name grimoire`. Task 3.1 and the rename table say so. |
| 2. A2's grep missed lowercase `target` identifiers. | A2's scope is every identifier the scan's splitting rule flags. |
| 3. "The target" at a sentence start escaped the prose rule. | The phrase's leading article matches in either case. |
| 4. CI's direct `docker compose` steps and inherited shell values could bypass the profiles. | CI's log and teardown steps go through `stack.mjs`, which sets the profile variables itself and refuses inherited values. |

**Validation after round 2 fixes:** `pnpm exec openspec validate establish-canonical-app --strict` reports the change valid. A normal-sync archive in a scratch copy of `openspec/` reports +2 added, 64 modified, 3 removed, and 34 renamed; the synced main specs carry no banned term or banned `target` form except the governance `Purpose` line (task 7.3) and the allowlisted MTG Legacy format. `pnpm run check:openspec`, `pnpm run check:docs`, and `git diff --check` pass.

### Round 3 (2026-11-23)

Both lanes rereviewed the round 2 revision and reported no material findings. The four minors are folded in:

| Lane | Finding | Resolution |
| --- | --- | --- |
| 1 | n1. Profile variables could leak to child processes, and tools that read Compose state needed them. | `stack.mjs` passes the variables only in each `docker compose` call's environment; a child `stack.mjs` accepts inherited values that match its own profile; the import, perf, and evidence tools find containers by Compose labels through `docker`, never `docker compose` (Decision 6). |
| 1 | n2. A fresh volume without the `grimoire` database or `users` table would fail the users check. | Both count as no users; the check fails closed only when `db` will not start or the query fails for another reason (Decision 6, Local Reset requirement). |
| 2 | 1. CI's own image-tag and database-port overrides bypass the profiles. | B4 drops them and uses the profile values (Decision 6, task 4.6). |
| 2 | 2. The round 1 minor-4 resolution was superseded. | Marked "(superseded in Round 2)" in the round 1 table. |

**Validation after round 3 fixes:** `pnpm exec openspec validate establish-canonical-app --strict` reports the change valid; `pnpm run check:openspec`, `pnpm run check:docs`, and `git diff --check` pass.

**Closeout.** Both review lanes report no further material feedback on this plan as of 2026-11-23. Plan review (task 1.2) is complete; committing the plan and sending the re-scope requests (task 1.3) remain with the orchestrator.
