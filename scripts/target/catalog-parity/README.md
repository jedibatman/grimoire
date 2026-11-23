# Catalog Parity Harness

Evidence harness for `migrate-catalog-read-api` Tasks 4.1 (differential comparison), 4.2 (performance), and 4.3 (canonical read-only pass), following design Decisions 4 and 10 in `openspec/changes/archive/2026-11-18-migrate-catalog-read-api/design.md`. `migrate-catalog-ingestion-operations` reruns it for its differential and performance evidence (design Decisions 13 and 14), adds the Phoenix side of its import and seed comparisons (Tasks 4.2 and 4.3; see [Import And Seed Comparisons](#import-and-seed-comparisons)), and adds the Slice 6 tools for import equivalence, target plans, and index admission (Tasks 6.1 and 6.2; see [Import Equivalence](#import-equivalence-task-61) and [Target Plans And Index Admission](#target-plans-and-index-admission-task-62)).

The target no longer reads Phoenix's database. It reads only the catalog it imported into its own database, so each run compares Phoenix reading its own seeded import with the target reading the same committed seed imported by the target. Nothing here changes Phoenix; the only databases written are the disposable parity database and the disposable target database. All output goes under the ignored `.tmp/` directory.

## Files

| File | Description |
| --- | --- |
| `reference.exs` | Phoenix side. Run with `mix run --no-start` from the repository root (the Mix project root). Starts only `Grimoire.Repo` with one read-only connection, refuses a superuser or a writable session, and calls `Grimoire.Catalog` and `GrimoireWeb.CatalogJSON` as `CatalogController` does. `--explain` times the captured Phoenix statements of each workload with `EXPLAIN (ANALYZE, BUFFERS, SETTINGS, FORMAT JSON)`. |
| `import-rows.exs` | Phoenix side of the import row comparison. Runs Phoenix's own `print_row/4`, set family resolution, skip summary, variation roots, and featured-print pick over a card file and a sets file, with no database and nothing started, and writes the canonical rows the target's import tests compare with. It produced `tests/Grimoire.Server.IntegrationTests/Catalog/Ingestion/Fixtures/phoenix-edge-rows.tsv`. |
| `corpus.full.json` | The Decision 10 corpus for the committed MTG seed: browse pages, 37 searches, filter combinations, and detail, prints, and print reads for 25 identifiers each, plus not-found and malformed-identifier probes. Both locales. |
| `corpus.canonical.json` | The Task 4.3 corpus: browse, ten searches, and ten detail, prints, and print reads whose identifiers come from browse page 1. |
| `workloads.json` | The Task 4.2 workloads, naming corpus entries, with the Gate-0 client shape and the budgets. |
| `run-target.mjs` | Target side. Signs a fresh user in per locale, gets a `catalog:read` token from the documentation client's PKCE flow, and calls `/api/v1/catalog/mtg/**`. `--mode record` writes statuses, totals, and the URL hosts seen instead of expecting a Phoenix side. |
| `compare-results.mjs` | Normalizes both sides (key order only; numbers by value, strings exactly), diffs them, and classifies every difference against the Decision 4 list. Exits 1 on any unsanctioned difference or a UTC-day mismatch. |
| `perf.mjs` | Gate-0 client: 10 warm-ups, then 3 × 50 requests at concurrency 1 and 5, per-repetition p50/p95/p99 and errors, checked against the budgets. `--only id,id` limits the workloads and `--concurrency 1` replaces the concurrency list; the report shape is unchanged. |
| `import-equivalence.mjs` | Task 6.1. Digests every business row of `catalog_sets`, `catalog_oracle_cards`, and `catalog_prints` in SQL on both databases, over the Decision 7 canonical text, and diffs the digests by primary key. Compares the audit rows and reports the set digest separately. `--fingerprint` records the target catalog alone: row counts, `catalog_import_id` histograms, business digests, and the audit rows with their durations. `--against` compares a fingerprint with an earlier one. |
| `target-explain.mjs` | Task 6.2. Captures the target's own plans for every workload through `auto_explain` on the `grimoire_web` role, and reports, by workload, each sequential scan on a catalog table and each sort above one. Restores the role settings and checks them against a snapshot. |
| `index-trial.mjs` | Task 6.2. Applies the three Decision 13 admission rules to a candidate index, from two `target-explain.mjs` reports, two `perf.mjs` reports, and two lists of three bootstrap durations. Writes an `admit` or `reject` verdict with each rule's numbers. |
| `lib/` | Pure helpers (`request`, `normalize`, `compare`, `stats`, `record`, `corpus`, `digest`, `explain`, `admission`, `cli`), the token client, and `docker` (the container guard and the `docker exec … psql` runner). |
| `parity.test.mjs` | `node:test` coverage of the pure helpers, run by `pnpm test:target-scripts`. |
| `digest.test.mjs`, `explain.test.mjs`, `admission.test.mjs` | `node:test` coverage of the Slice 6 helpers. `node --test scripts/target/catalog-parity/*.test.mjs` runs them with `parity.test.mjs`. |

## Rerun

Prerequisites: Docker, `mise`, Node 24, and the target image (`pnpm target:start` builds it). Steps 5 and 6 import the committed seed with `pnpm target:catalog-bootstrap`. Set every variable on the command line; never source the repository `.env`. `$ADMIN_PW` and `$READER_PW` stand for local throwaway passwords you generate.

1. Disposable database, limited like the target (2 CPUs, 2 GiB), on a free loopback port:

   ```sh
   docker run -d --name grimoire-catalog-parity-db --label grimoire.lane=catalog-parity \
     --cpus 2 --memory 2g --memory-swap 2g -e POSTGRES_USER=postgres \
     -e POSTGRES_PASSWORD="$ADMIN_PW" -e POSTGRES_DB=grimoire_parity \
     -p 127.0.0.1:55471:5432 postgres:16.14-alpine
   ```

2. Compile, migrate, and seed offline from `src/catalog-seed/mtg` (seeding starts the Phoenix application, Oban included, against this database only; `SCRYFALL_API_BASE_URL` points at a closed port so no network fetch can succeed):

   ```sh
   export MIX_ENV=dev MIX_BUILD_PATH=.tmp/catalog-parity/_build GRIMOIRE_CODE_RELOADER=false
   mise exec elixir@1.19.5-otp-28 erlang@28.4.2 -- sh -c 'mix deps.compile && mix compile'
   DATABASE_URL="ecto://postgres:$ADMIN_PW@127.0.0.1:55471/grimoire_parity" \
     mise exec elixir@1.19.5-otp-28 erlang@28.4.2 -- mix ecto.migrate
   DATABASE_URL="ecto://postgres:$ADMIN_PW@127.0.0.1:55471/grimoire_parity" SCRYFALL_API_BASE_URL=http://127.0.0.1:9 \
     mise exec elixir@1.19.5-otp-28 erlang@28.4.2 -- mix catalog.bootstrap mtg
   ```

3. A read-only reader for the Phoenix reference, then fresh statistics:

   ```sh
   docker exec -i grimoire-catalog-parity-db psql -v ON_ERROR_STOP=1 -U postgres -d grimoire_parity -v pw="$READER_PW" <<'SQL'
   CREATE ROLE phoenix_reader LOGIN PASSWORD :'pw' NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
   ALTER ROLE phoenix_reader IN DATABASE grimoire_parity SET default_transaction_read_only = on;
   GRANT USAGE ON SCHEMA public TO phoenix_reader;
   GRANT SELECT ON public.catalog_imports, public.catalog_sets, public.catalog_oracle_cards, public.catalog_prints TO phoenix_reader;
   GRANT EXECUTE ON FUNCTION public.similarity(text, text), public.word_similarity(text, text), public.levenshtein_less_equal(text, text, integer) TO phoenix_reader;
   ANALYZE;
   SQL
   ```

4. Phoenix reference, both locales, as the reader:

   ```sh
   for locale in en-US en-GB; do
     DATABASE_URL="ecto://phoenix_reader:$READER_PW@127.0.0.1:55471/grimoire_parity" \
       mise exec elixir@1.19.5-otp-28 erlang@28.4.2 -- mix run --no-start scripts/target/catalog-parity/reference.exs \
       --corpus scripts/target/catalog-parity/corpus.full.json --locale "$locale" --out ".tmp/catalog-parity/run/reference.$locale.json"
   done
   ```

5. Target, reading the committed seed it imported into its own database. Start from a clean target, which is ready with catalog `not_ready`, then import the seed with the target's catalog bootstrap command, `pnpm target:catalog-bootstrap`. Once readiness reports catalog `available`, record and compare:

   ```sh
   pnpm target:reset
   pnpm target:catalog-bootstrap
   node scripts/target/catalog-parity/run-target.mjs --corpus full --out .tmp/catalog-parity/run
   node scripts/target/catalog-parity/compare-results.mjs --dir .tmp/catalog-parity/run
   ```

   Run steps 4 and 5 on the same UTC day; `compare-results.mjs` fails otherwise.

6. Performance, after the step 5 import. Time the Phoenix statements first, limit `target-web` and `target-db` (which now holds the target's catalog) like the parity database, then run the client:

   ```sh
   DATABASE_URL="ecto://phoenix_reader:$READER_PW@127.0.0.1:55471/grimoire_parity" \
     mise exec elixir@1.19.5-otp-28 erlang@28.4.2 -- mix run --no-start scripts/target/catalog-parity/reference.exs \
     --explain scripts/target/catalog-parity/workloads.json --runs 7 --out .tmp/catalog-parity/run/explain.json
   docker update --cpus 2 --memory 2g --memory-swap 2g grimoire-target-target-db-1
   docker update --cpus 2 --memory 2g --memory-swap 2g --pids-limit 256 grimoire-target-target-web-1
   docker restart grimoire-target-target-web-1   # .NET sizes its GC from cgroup limits at start; without this it was OOM-killed
   node scripts/target/catalog-parity/perf.mjs --baseline .tmp/catalog-parity/run/explain.json \
     --out .tmp/catalog-parity/run/perf.json --containers grimoire-target-target-web-1,grimoire-target-target-db-1
   ```

7. Clean up: `pnpm target:stop`, then `docker rm -fv grimoire-catalog-parity-db` (the only container this harness creates; `-v` also removes the image's anonymous data volume). `pnpm target:reset` discards the imported target catalog.

## Import Equivalence (Task 6.1)

`import-equivalence.mjs` reads both databases only through `docker exec <container> psql`, as `postgres` over the container's socket. Each read runs in a `REPEATABLE READ READ ONLY` transaction, with `default_transaction_read_only` also set for the session. The tool accepts only a container labelled `com.docker.compose.project=grimoire-target` or `grimoire.lane=catalog-parity`. It always refuses `grimoire-db-1`, the Phoenix Compose project, and any container mounting the Phoenix volume. On the target it also takes the catalog write lock (`CatalogWriteLock.Key`) in shared mode for the read, so it refuses while an import, bootstrap, or pricing run holds the lock.

A row's canonical text is its business columns, every column except `catalog_import_id`, `inserted_at`, and `updated_at`. They appear as `name=value` pairs in column-name byte order, joined by U+001F. Each value comes from the column's `information_schema` type:

- `jsonb::text` and `numeric::text`;
- arrays as `::text`;
- timestamps as UTC ISO 8601 with microseconds, and dates as ISO dates;
- anything else as `::text`;
- U+001E for null.

The session pins `TimeZone`, `DateStyle`, `IntervalStyle`, and `extra_float_digits`, so each cast reads the same on both servers. The audit rows pair up oldest first. They compare on every column except the ids, timestamps, job links, `error_summary`, and `sets_digest`. `sets_digest` is reported on its own, because Decision 10 changes it.

1. Disposable parity database: [Rerun](#rerun) step 1.
2. Migrate and seed it as a non-superuser migration role that owns the database, then add the reader from Rerun step 3. `$MIGRATOR_PW` is another local throwaway password:

   ```sh
   docker exec -i grimoire-catalog-parity-db psql -v ON_ERROR_STOP=1 -U postgres -d grimoire_parity -v pw="$MIGRATOR_PW" <<'SQL'
   CREATE ROLE phoenix_migrator LOGIN PASSWORD :'pw' NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
   ALTER DATABASE grimoire_parity OWNER TO phoenix_migrator;
   ALTER SCHEMA public OWNER TO phoenix_migrator;
   SQL
   export MIX_ENV=dev MIX_BUILD_PATH=.tmp/catalog-parity/_build GRIMOIRE_CODE_RELOADER=false
   mise exec elixir@1.19.5-otp-28 erlang@28.4.2 -- sh -c 'mix deps.compile && mix compile'
   DATABASE_URL="ecto://phoenix_migrator:$MIGRATOR_PW@127.0.0.1:55471/grimoire_parity" \
     mise exec elixir@1.19.5-otp-28 erlang@28.4.2 -- mix ecto.migrate
   DATABASE_URL="ecto://phoenix_migrator:$MIGRATOR_PW@127.0.0.1:55471/grimoire_parity" SCRYFALL_API_BASE_URL=http://127.0.0.1:9 \
     mise exec elixir@1.19.5-otp-28 erlang@28.4.2 -- mix catalog.bootstrap mtg
   ```

3. On the same UTC day, import the committed seed into a clean target, then compare:

   ```sh
   pnpm target:reset
   pnpm target:catalog-bootstrap
   node scripts/target/catalog-parity/import-equivalence.mjs --phoenix grimoire-catalog-parity-db \
     --out .tmp/catalog-parity/run/import-equivalence.json
   ```

   `--phoenix-db` (default `grimoire_parity`), `--target` (default `grimoire-target-target-db-1`), and `--target-db` (default `grimoire_target`) name the databases. Per table, the report has:

   - both row counts, and both set digests (SHA-256 over the sorted `pk<TAB>digest` lines);
   - any column or type present on one side only;
   - the keys found on one side only or with differing digests, each list capped by `--cap` (default 50);
   - for the first `--detail` changed keys (default 5), the differing columns, with values clipped.

   The pass condition is zero differences, equal audits apart from the set digest, and both imports on the same UTC day. Anything else exits 1.

**Fingerprint.** For the target alone, for example before and after the Task 6.3 kill of an import:

```sh
node scripts/target/catalog-parity/import-equivalence.mjs --fingerprint --out .tmp/catalog-parity/run/fingerprint.before.json
node scripts/target/catalog-parity/import-equivalence.mjs --fingerprint --out .tmp/catalog-parity/run/fingerprint.after.json \
  --against .tmp/catalog-parity/run/fingerprint.before.json
```

Each business table records its row count, a histogram of `catalog_import_id`, and its business digest. The audit rows carry their status, counts, timestamps, and `durationMs`. `--against` exits 1 when a count, digest, or histogram changed.

## Target Plans And Index Admission (Task 6.2)

**Target plans.** Start the target, import the seed, and apply the Rerun step 6 limits (a restart keeps them). Then:

```sh
node scripts/target/catalog-parity/target-explain.mjs --out .tmp/catalog-parity/run/target-explain.json [--only search-exact,detail] [--runs 1]
```

The tool:

1. snapshots `pg_db_role_setting` and runs `LOAD 'auto_explain'`;
2. sets `session_preload_libraries=auto_explain`, `auto_explain.log_min_duration=0`, `log_analyze`, `log_buffers`, and `log_format=json` with `ALTER ROLE grimoire_web IN DATABASE grimoire_target SET`;
3. restarts `grimoire-target-target-web-1`, so every new connection loads them;
4. signs a parity user in and records an idle window (`--idle-ms`, default 7000);
5. requests every entry of each workload `--runs` times inside the workload's own time window, `--gap-ms` (default 1500) apart;
6. reads `docker logs --timestamps` from the database container and assigns each plan to the window it was logged in;
7. resets the five settings, restarts web again, and requires `pg_db_role_setting` to equal the snapshot, or exits 1.

The reset also runs on Ctrl-C. After any other interruption, run `target-explain.mjs --reset-only`. A capture refuses to start while any of the five settings is still present.

Per workload, the report lists the plans captured, the indexes they used, and each finding. A finding is a `Seq Scan` on a `catalog_*` relation or a `Sort` above one, with its relation, filter or sort key, rows, loops, statement text, and occurrences. The worker shares the web role, and the health check reads the catalog state, so a finding also seen in the idle window is marked `background` and does not count for admission.

**Index admission.** For each candidate, gather the evidence without and with the index on the same host. The with-index side runs on an image whose manifest v3 and its DDL include the candidate (`pnpm target:start` rebuilds it). Do not create the index by hand, because the exact v3 shape check covers indexes. On each side:

1. Three times: `pnpm target:reset`, `pnpm target:catalog-bootstrap`, and `import-equivalence.mjs --fingerprint`. Keep each completed audit's `durationMs`.
2. Apply the Rerun step 6 limits, then run `target-explain.mjs` and `perf.mjs`. Both may use `--only` for the workloads the index is for, and `perf.mjs --concurrency 1` is enough, because the rule reads concurrency 1.

Then:

```sh
node scripts/target/catalog-parity/index-trial.mjs --index ix_catalog_example \
  --explain-without .tmp/catalog-parity/trial/without/target-explain.json --explain-with .tmp/catalog-parity/trial/with/target-explain.json \
  --perf-without .tmp/catalog-parity/trial/without/perf.json --perf-with .tmp/catalog-parity/trial/with/perf.json \
  --bootstrap-without 41200,40800,41900 --bootstrap-with 43000,42600,43900 \
  [--for search-exact] --out .tmp/catalog-parity/trial/index-trial.json
```

`--spec trials.json` judges several candidates at once; the script's header gives the format. The rules:

1. A non-background finding on a budgeted workload is gone with the index, and that workload's with-index plans use the candidate.
2. For each workload the index is for (`--for`, or else each workload rule 1 qualified), the median of the concurrency-1 per-repetition p95s is lower with the index. Each side needs three repetitions and no errors.
3. The median of the three bootstrap durations grows by at most 10%.

The verdict is `admit` only when all three pass. Once the indexes are decided, rerun `perf.mjs` with no overrides, as in Rerun step 6. A remaining budget miss stops for the Repository Owner's decision.

## Canonical Pass (Task 4.3)

The archived Task 4.3 pass read the preserved database through the retired legacy catalog connection, and its evidence stays with the archived change. The target can no longer read another database, so that pass cannot run again as written. `--mode record` still works against any running target, without a Phoenix side, for example one that imported the committed seed in step 5:

```sh
node scripts/target/catalog-parity/run-target.mjs --corpus canonical --mode record --out .tmp/catalog-parity/canonical
```

`record-summary.<locale>.json` lists every status, each index total (compare these with direct read-only `count(*)` queries against the database the target read), and the image hosts seen.

## Import And Seed Comparisons

Two opt-in tests in `tests/Grimoire.Server.IntegrationTests/Catalog/Ingestion` compare the target with Phoenix's own code. Both run Phoenix through `mix run --no-start` from the repository root, read Phoenix code only, never start Phoenix through Compose, and need no database. Keep the Mix build in a scratch copy so nothing in the checkout changes:

```sh
export MIX_ENV=dev SCRATCH=.tmp/catalog-compare
mkdir -p "$SCRATCH" && cp -R _build/dev "$SCRATCH/build"
# cp keeps each lib/*/priv link relative; repoint it at the checkout's deps, or NIF-backed deps such as Jaxon fail to load.
for link in "$SCRATCH"/build/lib/*/priv; do
  target=$(readlink "$link") && case "$target" in ../../../../deps/*) ln -sfn "$PWD/deps/${target#../../../../deps/}" "$link";; esac
done
export MIX_DEPS_PATH="$PWD/deps" MIX_BUILD_PATH="$SCRATCH/build"
```

A checkout without its own compiled `_build/dev` and `deps` can point `MIX_DEPS_PATH` and `MIX_BUILD_PATH` at compiled ones from another checkout instead.

**Import rows** (`CatalogSeedImportComparisonTests`). Dump Phoenix's rows for the committed seed, then point `GRIMOIRE_PHOENIX_IMPORT_ROWS` at the dump. The test imports the same files with the target's streaming reader, set resolution, print normalization, and finalize passes, using the dump's UTC date, and requires every set, Oracle, and print line to match:

```sh
mix run --no-start --no-compile scripts/target/catalog-parity/import-rows.exs \
  src/catalog-seed/mtg/default_cards_seed.json.gz src/catalog-seed/mtg/sets_seed.json "$SCRATCH/seed-rows.tsv"
GRIMOIRE_PHOENIX_IMPORT_ROWS="$SCRATCH/seed-rows.tsv" dotnet test --project tests/Grimoire.Server.IntegrationTests -c Release \
  --filter-class Grimoire.Server.IntegrationTests.Catalog.Ingestion.CatalogSeedImportComparisonTests
```

Regenerate the committed edge fixture the same way, from `Fixtures/phoenix-edge-cards.json` and `Fixtures/phoenix-edge-sets.json` into `Fixtures/phoenix-edge-rows.tsv`. Its first line is the UTC date of the featured-print pick, which the edge tests reuse, so only that line changes on a later day.

**Seed refresh** (`CatalogSeedRefreshPhoenixComparisonTests`). Set `GRIMOIRE_SEED_COMPARISON_MIX=1`, with `mix` on the path and the Mix variables above. The test serves fixed `/sets` and `/symbology` bodies from a local stub, runs Phoenix's `SeedBuilder` with `SCRYFALL_API_BASE_URL` at the stub and every seed path redirected to a temporary directory through app-env overrides, runs `catalog-seed-refresh` against the same stub and card file, and compares the decoded rows, their order, and the manifest. The test passes its environment to `mix`, so `MIX_BUILD_PATH` keeps any compilation in the scratch copy:

```sh
GRIMOIRE_SEED_COMPARISON_MIX=1 dotnet test --project tests/Grimoire.Server.IntegrationTests -c Release \
  --filter-class Grimoire.Server.IntegrationTests.Catalog.Ingestion.CatalogSeedRefreshPhoenixComparisonTests
```

Without their variables, both tests skip. Remove `$SCRATCH` afterwards.

## Sanctioned Differences

`lib/compare.mjs` accepts only these, each under a narrow condition:

- **Fix 1:** order, membership, and paging totals differ for a query containing `%`, `_`, or `\`.
- **Fix 2:** `data` order differs only where the names at each position are equal (a name tie; the identifier set may differ when the tie straddles a page edge).
- **Fix 3:** `is_special_print` is `false` on Phoenix and `true` on the target, on a detail, prints, or print entry.
- **Fix 4:** a non-canonical `page` value, with the target answering page 1.
- **Fix 5:** Phoenix raised `42P10` for a tokenless query; the target answered `200`.
- **Fix 6:** Phoenix raised `22021` for NUL or unpaired-surrogate text (phoenix_ecto answers `400`); the target answered `200`.
- **Target-only:** `400` for search text over 200 code points, `400` or `404` for a non-hyphenated identifier, and `purchase_links` `{}` where Phoenix has `null`.

Everything else is unsanctioned and fails the run. Do not widen these rules to make a run pass; investigate the difference instead.
