# Catalog Parity Harness

Evidence harness for `migrate-catalog-read-api` Tasks 4.1 (differential comparison), 4.2 (performance), and 4.3 (canonical read-only pass), following design Decisions 4 and 10 in `openspec/changes/archive/2026-11-18-migrate-catalog-read-api/design.md`. `migrate-catalog-ingestion-operations` reruns it for its differential and performance evidence (design Decisions 13 and 14).

The target no longer reads Phoenix's database. It reads only the catalog it imported into its own database, so each run compares Phoenix reading its own seeded import with the target reading the same committed seed imported by the target. Nothing here changes Phoenix; the only databases written are the disposable parity database and the disposable target database. All output goes under the ignored `.tmp/` directory.

## Files

| File | Description |
| --- | --- |
| `reference.exs` | Phoenix side. Run with `mix run --no-start` from the repository root (the Mix project root). Starts only `Grimoire.Repo` with one read-only connection, refuses a superuser or a writable session, and calls `Grimoire.Catalog` and `GrimoireWeb.CatalogJSON` as `CatalogController` does. `--explain` times the captured Phoenix statements of each workload with `EXPLAIN (ANALYZE, BUFFERS, SETTINGS, FORMAT JSON)`. |
| `corpus.full.json` | The Decision 10 corpus for the committed MTG seed: browse pages, 37 searches, filter combinations, and detail, prints, and print reads for 25 identifiers each, plus not-found and malformed-identifier probes. Both locales. |
| `corpus.canonical.json` | The Task 4.3 corpus: browse, ten searches, and ten detail, prints, and print reads whose identifiers come from browse page 1. |
| `workloads.json` | The Task 4.2 workloads, naming corpus entries, with the Gate-0 client shape and the budgets. |
| `run-target.mjs` | Target side. Signs a fresh user in per locale, gets a `catalog:read` token from the documentation client's PKCE flow, and calls `/api/v1/catalog/mtg/**`. `--mode record` writes statuses, totals, and the URL hosts seen instead of expecting a Phoenix side. |
| `compare-results.mjs` | Normalizes both sides (key order only; numbers by value, strings exactly), diffs them, and classifies every difference against the Decision 4 list. Exits 1 on any unsanctioned difference or a UTC-day mismatch. |
| `perf.mjs` | Gate-0 client: 10 warm-ups, then 3 × 50 requests at concurrency 1 and 5, per-repetition p50/p95/p99 and errors, checked against the budgets. |
| `lib/` | Pure helpers (`request`, `normalize`, `compare`, `stats`, `record`, `corpus`) and the token client. |
| `parity.test.mjs` | `node:test` coverage of the pure helpers, run by `pnpm test:target-scripts`. |

## Rerun

Prerequisites: Docker, `mise`, Node 24, and the target image (`pnpm target:start` builds it). Steps 5 and 6 need the target's catalog import commands, which arrive in a later slice of `migrate-catalog-ingestion-operations`; until then the target catalog stays `not_ready` and those steps cannot run. Set every variable on the command line; never source the repository `.env`. `$ADMIN_PW` and `$READER_PW` stand for local throwaway passwords you generate.

1. Disposable database, limited like the target (2 CPUs, 2 GiB), on a free loopback port:

   ```sh
   docker run -d --name grimoire-catalog-parity-db --label grimoire.lane=catalog-parity \
     --cpus 2 --memory 2g --memory-swap 2g -e POSTGRES_USER=postgres \
     -e POSTGRES_PASSWORD="$ADMIN_PW" -e POSTGRES_DB=grimoire_parity \
     -p 127.0.0.1:55471:5432 postgres:16.14-alpine
   ```

2. Compile, migrate, and seed offline from `src/priv/catalog/mtg` (seeding starts the Phoenix application, Oban included, against this database only; `SCRYFALL_API_BASE_URL` points at a closed port so no network fetch can succeed):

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

5. Target, reading the committed seed it imported into its own database. Start from a clean target, which is ready with catalog `not_ready`, then import the seed with the target's catalog bootstrap command (`pnpm target:catalog-bootstrap`, arriving with the import slice). Once readiness reports catalog `available`, record and compare:

   ```sh
   pnpm target:reset
   pnpm target:catalog-bootstrap   # arrives with the import slice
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

## Canonical Pass (Task 4.3)

The archived Task 4.3 pass read the preserved database through the retired legacy catalog connection, and its evidence stays with the archived change. The target can no longer read another database, so that pass cannot run again as written. `--mode record` still works against any running target, without a Phoenix side, for example one that imported the committed seed in step 5:

```sh
node scripts/target/catalog-parity/run-target.mjs --corpus canonical --mode record --out .tmp/catalog-parity/canonical
```

`record-summary.<locale>.json` lists every status, each index total (compare these with direct read-only `count(*)` queries against the database the target read), and the image hosts seen.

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
