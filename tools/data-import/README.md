# One-Time Data Import

## TL;DR

`node tools/data-import/import.mjs` copies the owner's data from the old database into the app database once, one table group at a time: `backup`, `restore-test`, then `import` and `verify` for `identity`, `catalog`, and `collection` in that order, then `spot-check` and `cleanup`. A later group (`decks`, `banlists`, `analytics`, `rules`) comes from the same backup: `restore-test --destination` restores the cleaned run's kept dump again, then `import`, `verify`, and `cleanup` run as before. Rows whose parent the destination no longer has (a catalog refresh removed it, or the user is gone) get the shape's own delete actions, and the import records each dropped or nulled key. The source is only inspected, copied through a read-only mount while it is stopped, or read in one read-only snapshot while it is running; the import reads only from a restored copy of the backup. Every step refuses to run out of order. No package script, CI job, or app code uses this directory, so deleting it removes the tool. The last change to import or skip its group (`migrate-decks-and-import`, `migrate-analytics`, or `migrate-commander-playtesting`) deletes it, together with the "One-Time Data Import" requirement of `delivery-and-operability`, once the owner confirms every group.

**Issuer warning.** `verify --group identity` reports, and never fails on, a stored external-identity issuer that differs from `--upstream-issuer`. Such an identity cannot link on external sign-in until a provider whose `Authority` equals that issuer is configured, so read that warning before starting the stack.

The design is Decision 4 of `openspec/changes/archive/2026-11-24-establish-canonical-app/design.md`. The source schema is the one at the `phoenix-final` tag (its `src/priv/repo/migrations`).

## Table Groups

Each group imports once into a database, and only after its parent groups passed `verify` into the same database (the same database marker).

| Group | App Tables, In Copy Order | Parents | Shape Checked |
| --- | --- | --- | --- |
| `identity` | `users`, `external_identities` | none | marker `manifest_version` = `v1` |
| `catalog` | `catalog_imports`, `catalog_sets`, `catalog_oracle_cards`, `catalog_prints`, `catalog_pricing_refreshes`, `catalog_refresh_signal_evaluations` | none | `shape_versions.catalog` = `v1` |
| `collection` | `cards` | `identity`, `catalog` | `shape_versions.collection` = `v1`, plus both parents' shapes |
| `decks` | `decks`, `deck_entries`, `deck_commanders` | `identity`, `catalog` | `shape_versions.decks` = `v1`, plus both parents' shapes |
| `banlists` | `mtg_banlist_snapshots`, `mtg_banlist_entries` | `catalog` | `shape_versions.decks` = `v1`, plus the parent's shape |
| `analytics` | `collection_value_snapshots`, `collection_value_snapshot_positions`, `product_events` | `identity` | `shape_versions.analytics` = `v1`, plus the marker's `manifest_version` = `v1` |
| `rules` | `mtg_rulesets`, `mtg_rule_entries` | none | `shape_versions.rules` = `v1` |

`decks` and `banlists` share one shape and one manifest (`DeckShape.v1.json`); each maps its own tables of it.

The checked-in [table map](tables.json) names, for every table, the source and app tables, the key, each copied column as a `[source, app]` pair, the source columns dropped, the app columns left at their default (`appOnly`), and the references whose parent rows must exist. A reference may also declare its `deleteAction` (`cascade` or `set null`), which must equal the manifest's foreign-key delete action; see [Parents Missing From the Destination](#parents-missing-from-the-destination).

- **Dropped:** `users.analytics_access`; the job-queue identifier columns of `catalog_imports`, `catalog_pricing_refreshes`, and `catalog_refresh_signal_evaluations` (the source's `snapshot_job_id` is dropped even though the app has a column of that name). The app's `job_id` and `snapshot_job_id` stay null.
- **Copied unchanged:** everything else, including the bcrypt `hashed_password`, external-identity issuers and subjects, the catalog rows (collection and deck rows reference catalog identifiers, so the catalog is copied, not re-imported), and every column of the deck, banlist, analytics, and ruleset tables, under its own name. A position's `catalog_print_id` has no foreign key, so it is copied as it is and never adjusted.
- **Skipping a group.** The owner may skip a group instead of importing it, and records that in the owning change. Skipping `rules` means running `pnpm rules:ingest` once the feature is on `main` (`migrate-commander-playtesting` OD-3).
- **Pending:** none. `pending` stays in `tables.json` for a group a later change adds, with its parents, its missing-parent rule (`refuse` or `omit`), and its references' delete actions.
- **Skipped:** `users_tokens` (users sign in again), every `oauth_` table (the app declares its clients from configuration and issues its own tokens), every job-queue table, and `schema_migrations`.

The tool refuses when a source column of a mapped table is neither copied nor dropped, when a mapped column or table is missing from the source, when a source table that holds rows is neither mapped, pending, nor skipped, and when an app table has a column that is neither copied nor `appOnly`.

## Parents Missing From the Destination

A parent missing from the **restored copy** means a broken source: every mapped group declares `missingParents: refuse`, so the import refuses (`missing_parents`), naming the table, column, and row count.

A parent missing from the **destination** is expected for a later group. The owner's `identity`, `catalog`, and `collection` were imported first, and each catalog refresh since then can remove Oracle cards and prints. The import then does what the shape's own foreign keys would have done to rows already in the app, as each reference's `deleteAction` declares:

| Reference Missing in the Destination | Adjustment |
| --- | --- |
| `decks.user_id` (user gone) | drop the deck, and with it its entries and commanders |
| `deck_entries.oracle_card_id`, `deck_commanders.oracle_card_id` (Oracle card gone) | drop the row |
| `deck_entries.catalog_print_id`, `deck_commanders.catalog_print_id` (print gone) | set the column to null |
| `mtg_banlist_entries.oracle_card_id` (Oracle card gone) | set the column to null |
| `collection_value_snapshots.user_id` (user gone) | drop the snapshot, and with it its positions |
| `product_events.user_id` (user gone) | drop the event |

Inside the import transaction the tool copies the group into temporary staging tables, applies the delete actions table by table in foreign-key order (drops before nulls, and a dropped row's children in the same group follow their own `cascade`), and inserts the staged rows with foreign keys enforced. The import record lists, per table, the rows dropped and nulled and their primary keys, never other row data; the log shows the counts. `verify` replays the same adjustment on the restored copy's side of its digest (it leaves out the dropped keys and nulls the adjusted columns of the listed keys), so both sides digest the same rows.

One adjustment cannot apply: nulling an entry's print collides with the partial unique index `deck_entries_deck_id_section_oracle_card_id_index` when the deck already has a no-print entry for that card in that section. A catalog refresh fails on the same rows. The import then refuses (`adjustment_collision`), naming the table, the constraint, and the key with its deck identifier, and rolls back, so every table in the group stays empty. That refusal stops for the owner's decision.

A reference without a `deleteAction` (the `identity`, `catalog`, and `collection` groups declare none) gets no adjustment: its foreign key fails the copy, and the group rolls back. A group that declares any delete action can drop rows, so the table map must declare one on each of that group's same-group references too, and the tool refuses a map that does not.

## Safety

- **Source access.** One module ([lib/source.mjs](lib/source.mjs)) names the source container, and [lib/guard.mjs](lib/guard.mjs) checks every Docker call the tool makes. The source container and its volume can be reached only by `docker inspect --type container <source>`; while it is stopped, a removed, unnetworked `cp -a` container that mounts its volume read-only (`:ro`); and while it is running, `psql` over stdin and `pg_dump --snapshot`, both with `default_transaction_read_only=on`. A running source receives only `BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY`, `SELECT pg_export_snapshot()`, one fixed table-list query, `SELECT count(*)` per table, and `ROLLBACK`. Nothing ever starts, stops, removes, or execs into a stopped source. The owner's `grimoire-db-1` and `grimoire_postgres-data` get these rules even when another container is named as the source.
- **Strict Docker arguments.** Each allowed Docker command accepts only the options the tool itself builds, in the same spelling (`run`: `--rm`, `--detach`, `--name`, `--label`, `--network`, `--user`, `-e`, `-v`, `--entrypoint`; `exec`: `-i`, `-e`; and so on). Any other option, an `=` form such as `-v=…`, a joined form such as `-vname:/d`, `--volumes-from`, `--mount`, or `--restart` is refused.
- **Pinned session settings.** Every `psql` session sets `DateStyle=ISO`, `TimeZone=UTC`, and `extra_float_digits=3`, so the restored copy and the destination render values alike for the digests.
- **Writes.** The tool writes only its own scratch containers and volumes (named `grimoire-import-*`, labelled `grimoire.import=disposable`, no published port, `--network none`), the destination's group tables (`import` and `discard`, through `psql` as `grimoire_migrator`), and files under the ignored `.tmp/data-import/`. It never runs `docker compose`.
- **Destinations.** `--destination` accepts only `app` (`grimoire-app`) and `validate` (`grimoire-validate`). A source in either project is refused.
- **Docker endpoint.** Every command refuses a set `DOCKER_HOST` and any Docker context other than `default` or `desktop-linux`.

## Commands

Run each from the repository root as `node tools/data-import/import.mjs <command> [options]`. Exit codes: 0 done, 1 failed (including a failed verification or spot check), 2 refused or bad arguments. A refusal names its reason and every problem, and changes nothing it was asked to change.

### `backup --source-container <name> --source-database <name>`

Both options are required; there are no defaults. Creates a run directory `.tmp/data-import/<UTC stamp>/`.

- **Stopped source** (`exited` or `created`): records `State.StartedAt` and `State.FinishedAt`, copies the data volume read-only into the scratch volume `grimoire-import-pgcopy-<stamp>` with `cp -a` from the source's own image ID (ownership and modes kept), and inspects the source again. If it is now running, is a different container, or either timestamp changed, it deletes the copy and refuses (`source_changed`). Otherwise it starts a scratch server from the source's image ID on the copy (PostgreSQL's recovery writes only the copy), counts every table, lists the OAuth clients, runs `pg_dump --format=custom`, and removes the scratch server and volume.
- **Running source:** opens one read-only snapshot transaction, counts every table in it, and runs `pg_dump --snapshot` while it stays open, then rolls it back.
- **Writes:** `source.dump`, `source.dump.sha256.json`, `counts.json`, and `clients.json` (client identifiers, names, and redirect URIs, never secrets; for a running source, `restore-test` writes it from the restored copy).
- **Refuses:** a container in `grimoire-app` or `grimoire-validate`, one of the tool's own scratch containers, a paused, restarting, or dead container, and a stopped container whose data directory is not on a named volume (`source_container`).

### `restore-test [--run <stamp>] [--destination <app|validate>] [--rehearsal --rehearsal-user <email>]`

Restores `source.dump` with `pg_restore --exit-on-error --no-owner --no-privileges` into the scratch container `grimoire-import-source-<stamp>` (`postgres:16.14-alpine`, the stack's own image, on a labelled scratch volume, no published port), then compares every table's count with the backup's. `--run` defaults to the newest run.

- **Refuses:** no backup or a run already restore-tested (`step_order`), a dump whose SHA-256 changed (`dump_changed`), any count difference (`restore_count_mismatch`), and an incomplete table map (`table_map_incomplete`).
- **After a failure:** a failed `restore-test` leaves its scratch container behind, and the run cannot be restore-tested again until `cleanup` runs. For a run nothing was imported from, run `cleanup` and take a new `backup`; for a run whose first groups were imported, run `cleanup` and restore it again as below.
- **`--rehearsal`:** accepted only with `--destination validate` (`rehearsal_destination`). It replaces `--rehearsal-user`'s `hashed_password` in the restored copy with a bcrypt (cost 12) hash of a generated test password and writes the password to `rehearsal-account.json` (mode 0600). It refuses unless exactly one account has that email (`rehearsal_user`). A rehearsal run can never be imported into `grimoire-app`.

**Restore a cleaned run again.** `cleanup` marks every run cleaned, and `import` refuses a cleaned run because its restored copy is gone. A later group still comes from the same backup, because every group in one database comes from the one run that imported its first group, and the source is never backed up twice. `restore-test --run <stamp> --destination <app|validate>` on a cleaned run checks the kept `source.dump` against its recorded SHA-256, restores it into a fresh scratch container and volume as above, compares the counts with the backup's, and records the new restore on the run (the earlier restore and its cleanup stay under `restores` in `state.json`). `import` and `verify` then read from the new copy, and `cleanup` removes it as before.

- `--destination` is required for a cleaned run and names the database whose import records decide the rule (the `db` service must be running and `migrate` completed). Without `--rehearsal`, it is refused for a run that was never cleaned.
- The restore is accepted only while that database holds groups imported from this run and from no other run, and a mapped group is not yet imported there. Each failure refuses with `step_order`, before anything is created.
- A rehearsal run stays a rehearsal: it needs `--rehearsal --rehearsal-user <its account> --destination validate` again, and the new copy gets the same test password from `rehearsal-account.json`. A normal run refuses `--rehearsal`.
- Every check that needs only the run's own files (the step order, the rehearsal rule, and the dump's SHA-256) runs before the tool opens a session on the destination, so a cleaned rehearsal run aimed at `grimoire-app` never reads it.

### `import --group <group> --destination <app|validate> [--run <stamp>]`

**Preconditions,** each refused before anything is copied. The stack check refuses with `stack_state`; the run, destination, and parent checks refuse together with `import_preconditions`, one line per problem; the last two have their own reasons.

- `db` running, `migrate` exited 0, `web` and `worker` not running;
- the run is restore-tested and not cleaned up, and the group was not already imported into this database (an unfinished import counts; `discard` it first);
- every group in one database comes from one run: `--run` defaults to the run the groups already imported into this database used (the newest run when none is), and another run is refused;
- the session is `grimoire_migrator` and not a superuser; the marker exists and names this server's system identifier and database;
- the group's own and its parents' shapes are the versions in the table above (other groups' shapes are not checked);
- every table in the group is empty and has exactly the mapped columns;
- every parent group passed `verify` into this database;
- no other session is connected;
- the restored copy still satisfies the table map (`table_map_incomplete`), and no source row's parent is missing from it (`missing_parents`, reported by table and column; every group refuses rather than omits).

The copy session checks the role, lock, other sessions, marker, and emptiness again inside its transaction and refuses with `migration_role`, `database_busy`, `marker_mismatch`, or `group_not_empty`. A group whose tables hold any row is refused, so `decks` must be imported before the owner creates a deck in the app, `banlists` before any banlist ingest, `analytics` before any snapshot capture, dashboard load, or product event, and `rules` before any `pnpm rules:ingest`.

**Copy.** One `psql` session as `grimoire_migrator` runs one transaction: it checks the role, takes the migration advisory lock (`pg_try_advisory_xact_lock`, the key `migrate` holds), refuses with `database_busy` while any other session is connected, checks the marker again, locks the group's tables against writes, and checks they are empty. It creates one temporary staging table per app table (only the mapped columns, with their types, dropped at commit, so app-only columns take their defaults at the insert) and, table by table in foreign-key order, pipes `COPY (SELECT <mapped columns> FROM <source table>) TO STDOUT` from the restored copy into `COPY <staging table> (<mapped columns>) FROM STDIN`. It then applies the declared delete actions to the staged rows ([Parents Missing From the Destination](#parents-missing-from-the-destination)), inserts the staged rows into the app tables in foreign-key order with foreign keys enforced (a unique violation there refuses with `adjustment_collision` when the adjustment nulled a column in that table, and with `unique_violation` otherwise), advances every identity or serial sequence past the largest copied value (the current groups have none), prints the adjustment rows, and commits. `COMMIT` is written only after every step finished, so any failure rolls the group back and leaves its tables empty; the tool reads the counts again and says so.

**Import record.** Before it sends anything, `import` writes `.tmp/data-import/imported/<marker id>/<group>.json` with `state: "in-flight"`, the run, the marker id, and a new import id. After the commit it rewrites the record as `state: "imported"` with the row counts and `adjustments`: per table, the `dropped` count of rows, the `nulled` count of column values set to null (a row nulled in two columns counts twice, once per entry under `nulledKeys`), `droppedKeys`, and `nulledKeys` by column (primary keys only). If the counts cannot be read back, the record is still finalized (with `rows: null`) and `verify` runs as usual. If the adjustment rows cannot be read, the record is finalized with `adjustments: null`, `verify` refuses it, and the group must be discarded and imported again. If the session fails, every group table is empty, and no other session is connected, the record is removed; with another session still connected it stays, and `discard` clears the empty group. If the session fails and rows remain, or the tables cannot be read, the record stays in flight: `verify` refuses it, and `discard --group <group>` deletes the rows and the record so the group can be imported again.

Keep `web` and `worker` stopped until `verify` passes.

### `verify --group <group> --destination <app|validate> [--upstream-issuer <url>]`

Runs once per import, with the stack still down (a sign-in changes `users`). For every table in the group it compares the row count and a content digest between the restored copy and the destination: each row's copied columns, cast to the app column types, are hashed with `md5`, and the row hashes are joined in byte order of the key and hashed again. On the restored copy's side it first replays the import's recorded adjustment (it leaves out the dropped keys and digests the nulled columns of the listed keys as null), so a table the import adjusted matches. It matches those keys as text after casting its own key columns to the app types, the text the import recorded them from; the report records each such table's `adjusted` counts. Group checks:

- `identity`: pass `--upstream-issuer` with the `Authority` of the configured external provider (`Identity:ExternalProviders:<slug>:Authority`). When no external provider is configured, leave it out. Either way, every stored issuer that differs is logged as a `WARNING` and recorded under `checks.issuer`. It is reported, not failed, because re-importing would copy the same value; but such an identity cannot link on external sign-in until a provider with that `Authority` is configured. With no stored external identities there is nothing to report.
- `collection` compares every user's copy count and group count (copies grouped by `game`, `name`, `set_code`, `collector_number`, `catalog_print_id`, `finish`, `condition`, and `notes`) between the restored copy and the destination.

`decks`, `banlists`, `analytics`, and `rules` have no group check beyond the counts and digests.

It writes `.tmp/data-import/verified/<marker id>/<group>.json` with the marker identity, counts, and digests, never row data, and exits 1 when anything differs. **Refuses:** a group not imported into this database, an import still in flight ("never recorded its result"; run `discard` and import again), an import whose adjustment report was not read, or a second run for the same import (`verify_preconditions`), and a running stack (`stack_state`).

### `spot-check --group <group> --destination <app|validate> [--email <email>]`

Runs after the group passed `verify` and the owner started the stack with `pnpm start` (`web` must be running).

- `catalog`: readiness (`/health/ready`) must report catalog `available`.
- `identity`: `--email` names the account. In a rehearsal the tool always uses the rehearsal account: leave out `--email` or give that account's email. The tool records a digest of its stored hash and its `last_login_at`, then signs in through the app's password-session endpoint (`POST /app-api/account/password-sessions`, with an antiforgery token), because the browser has no password form. It asks for the account's existing password without showing it, or reads the test password from `rehearsal-account.json` in a rehearsal, and never stores it. The check passes when the endpoint answers 200, a sign-in was recorded, and the copied bcrypt hash was replaced by the app's own format. It refuses an account whose hash is no longer bcrypt, because that account already signed in. An account with no password (it signs in by emailed link) is checked instead by a link sign-in the owner makes in the browser, through `/users/log-in` and `/dev/mailbox`; the check passes when the app recorded that sign-in. Run it from a terminal: input that closes before Enter fails the step.
- `collection`, `decks`, `banlists`, `analytics`, and `rules`: no spot check; `verify` covers them.

Each attempt writes `.tmp/data-import/spot-checked/<marker id>/<group>.json`; a failed check can be run again.

### `discard --group <group> --destination <app|validate>`

For a group whose verification failed or never ran, including an import still in flight: with the stack down, in one guarded transaction as `grimoire_migrator`, deletes the group's rows, after first deleting those of any child group imported after it, so `import` can run again. The import and verification records move to `.tmp/data-import/discarded/`. **Refuses:** a group that passed `verify`, a child that passed, a group never imported, a descendant group the tool never imported whose tables hold rows (those rows came from elsewhere), or another connected session (`discard_preconditions`), and a running stack (`stack_state`).

### `cleanup`

Removes every container labelled `grimoire.import=disposable` whose name starts with `grimoire-import-`, together with its volumes (`docker rm --force --volumes`), and every such volume, then marks every run cleaned up so its restored copy is not used again. It keeps the run directories: `source.dump` stays under `.tmp/data-import/<stamp>/` as the owner's backup of the source, and `restore-test --destination` can restore it again for a later group.

## Owner-Operated Run

This is task 6.3 of `establish-canonical-app`. It runs only after the owner's explicit go-ahead and after the rehearsal (task 6.2). `grimoire-db-1` stays stopped throughout, and nothing here starts it.

1. Start a fresh app stack and stop its `web` and `worker`, so `db` is up and `migrate` has completed:

   ```sh
   pnpm start
   docker stop grimoire-app-web-1 grimoire-app-worker-1
   ```

   The database must be new: if any group table already holds rows (for example a catalog refresh evaluation written while the worker ran), run `pnpm reset --no-build` while it has no users and stop `web` and `worker` again.
2. Back up and restore-test the source:

   ```sh
   node tools/data-import/import.mjs backup --source-container grimoire-db-1 --source-database <source database>
   node tools/data-import/import.mjs restore-test
   ```

   Read `clients.json` and re-declare any personal OAuth client in the app's client manifest.
3. Import and verify each group in order:

   ```sh
   node tools/data-import/import.mjs import --group identity --destination app
   node tools/data-import/import.mjs verify --group identity --destination app --upstream-issuer <provider Authority>
   node tools/data-import/import.mjs import --group catalog --destination app
   node tools/data-import/import.mjs verify --group catalog --destination app
   node tools/data-import/import.mjs import --group collection --destination app
   node tools/data-import/import.mjs verify --group collection --destination app
   ```

   Leave out `--upstream-issuer` when no external provider is configured. Read every issuer `WARNING` from the identity verify: those identities will not link on external sign-in until their provider is configured. If a verification fails, or an import stopped without recording its result, run `discard --group <group> --destination app`, find the cause, and import that group again. Do not start the stack until all three pass.
4. Start the stack and spot-check:

   ```sh
   pnpm start
   node tools/data-import/import.mjs spot-check --group catalog --destination app
   node tools/data-import/import.mjs spot-check --group identity --destination app --email <owner account>
   ```

   The identity check asks for that account's password and signs in with it. For an account with no password, it asks the owner to sign in by emailed link in the browser and then press Enter.

5. Remove the scratch copies:

   ```sh
   node tools/data-import/import.mjs cleanup
   ```

6. Record the files under `.tmp/data-import/verified/<marker id>/` (counts and digests only) and the owner's confirmation in the change's task 6.3.

## Later-Group Run

This is task 7.3 of `migrate-decks-and-import` for `decks` and `banlists`; `migrate-analytics` runs its `analytics` group, and `migrate-commander-playtesting` (its task 7.3) its `rules` group, the same way. It imports into the database that already holds `identity`, `catalog`, and `collection`, from the run that imported them (the `establish-canonical-app` task 6.3 run, whose `source.dump` was kept), and runs only after the rehearsal and the owner's explicit go-ahead. The source is not backed up again, and nothing here touches `grimoire-db-1`.

1. Stop `web` and `worker`, so `db` is up and `migrate` has completed (it creates the deck, analytics, and rules shapes on start):

   ```sh
   docker stop grimoire-app-web-1 grimoire-app-worker-1
   ```

   Each group's tables must still be empty: import `decks` before creating a deck in the app, `banlists` before any banlist ingest, `analytics` before any snapshot capture, dashboard load, or product event, and `rules` before any `pnpm rules:ingest`.
2. Restore the kept run again:

   ```sh
   node tools/data-import/import.mjs restore-test --run <stamp> --destination app
   ```

3. Import and verify each group:

   ```sh
   node tools/data-import/import.mjs import --group decks --destination app
   node tools/data-import/import.mjs verify --group decks --destination app
   node tools/data-import/import.mjs import --group banlists --destination app
   node tools/data-import/import.mjs verify --group banlists --destination app
   node tools/data-import/import.mjs import --group analytics --destination app
   node tools/data-import/import.mjs verify --group analytics --destination app
   node tools/data-import/import.mjs import --group rules --destination app
   node tools/data-import/import.mjs verify --group rules --destination app
   ```

   `analytics` needs only `identity` verified, so it can run without the deck groups; `rules` has no parent, so it can run on its own. Each import logs the rows it dropped or nulled because their user, Oracle card, or print is gone from the app; the import record keeps their keys. An `adjustment_collision` refusal changed nothing and stops for the owner's decision. If a verification fails, run `discard --group <group> --destination app`, find the cause, and import it again.
4. Start the stack with `pnpm start`. `verify` covers every later group, so there is no `spot-check`; once the deck pages are on `main`, open the deck list and one deck.
5. Remove the scratch copy:

   ```sh
   node tools/data-import/import.mjs cleanup
   ```

6. Record the verification reports' counts and digests and the import records' adjustment counts (no keys or row data) in the owning change's task.

## Rehearsal

Task 6.2 runs the same sequence with `--destination validate` against a clean `grimoire-validate` project. Its step 1 is `pnpm reset --profile validate` (the validate volumes are disposable) or, on a project that was never started, `pnpm start --profile validate`, then `docker stop grimoire-validate-web-1 grimoire-validate-worker-1` (Compose names each container `<project>-<service>-1`). It uses `restore-test --rehearsal --rehearsal-user <email> --destination validate`, and ends with `cleanup` and `pnpm reset --profile validate`. Because records are kept per database marker, the rehearsal's records never satisfy a parent check or block `verify` for `grimoire-app`.

A later-group rehearsal (task 7.2 of `migrate-decks-and-import`) imports and verifies the first groups, runs `cleanup`, then restores the run again with `restore-test --run <stamp> --rehearsal --rehearsal-user <email> --destination validate` and imports and verifies the later groups. To exercise the adjustments it first deletes, as the migration role, catalog rows the rehearsal's decks and banlist entries reference; `migrate-analytics` task 6.2 deletes one user that owns snapshots and events, and checks that the import drops and reports that user's rows. `migrate-commander-playtesting` task 7.2 imports and verifies `rules` the same way; its only reference is inside the group, so it adjusts nothing.

## Assumptions

- The source runs the official PostgreSQL image with local socket connections trusted for its `POSTGRES_USER` (default `postgres`), and its data directory (`PGDATA`, default `/var/lib/postgresql/data`) is on a named volume.
- The source's PostgreSQL is version 16 or older; `pg_restore` in the 16.14 restore container cannot read a newer dump.
- The digest joins one 32-character hash per row into one string, which stays far below PostgreSQL's 1 GB text limit for any table under about 30 million rows.

## Tests

```sh
node --test tools/data-import
```

The suite runs no process except small `node` children for the real runner. Docker, `psql`, and `pg_dump` are replaced by a recording fake ([testing/fakes.mjs](testing/fakes.mjs)), and [testing/source-schema.json](testing/source-schema.json) holds the source columns replayed from its migrations. The table-map tests also read the app's shape manifests, one per shape: each manifest's groups map disjoint tables whose union is the manifest's tables, and keys, references, delete actions, and columns are checked per group against it, so a change to an app table fails the suite until the map follows.
