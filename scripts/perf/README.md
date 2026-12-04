# Performance Tools

TL;DR: six clients time the application's catalog reads, collection operations, deck operations, analytics, playtesting, and mechanic glossary against the `grimoire-validate` Compose project, on containers limited to 2 CPUs and 2 GiB, and judge each workload's concurrency-1 p95 against a fixed budget. Two more catalog tools capture query plans and decide whether a candidate index earns its place. The catalog, collection, analytics, and playtest runs passed every budget. The deck run missed two import budgets, which the owner accepted as a recorded limitation. The glossary run passed every budget after the `speed-up-mechanic-glossary` change.

- **Catalog reads, 2026-11-21:** every workload passed at every concurrency-1 repetition with zero errors. The tightest margin was filter-browse at 3,212 ms against 3,913 ms.
- **Collection, 2026-11-23:** every workload passed at every concurrency-1 repetition with zero errors. The worst concurrency-1 p95 was 32.3 ms against a 500 ms list budget.
- **Decks, 2026-11-24:** three of five workloads passed with zero errors. The 100-line import preview (1,471.8 ms against 500 ms) and the 100-line replace-all apply (1,479.1 ms against 750 ms) missed, and the miss is recorded, not tuned away.
- **Analytics, 2026-11-25:** every workload passed at every concurrency-1 repetition with zero errors. The tightest margin was the dashboard load at 138.8 ms against 750 ms.
- **Playtesting, 2026-11-25:** every workload passed with zero errors. The worst p95 was an action with AI at 29.7 ms against 400 ms, and 16 sessions at 500 log steps added no measurable memory (−8.2 MiB, within garbage-collector noise) against 512 MiB. A rerun after the AI gained attacks and blocks also passed: the worst action p95 was 26.9 ms, and memory grew 8.4 MiB.
- **Mechanic glossary, 2026-12-04:** every workload passed with zero errors. Warm details answered at 17.2 ms p95 or less against 150 ms, down from 2.2–2.3 s in the 2026-12-03 baseline, and the first list and detail after a restart at 3.5–3.7 s against 5,000 ms, down from 7.0–7.5 s and 9.8–10.0 s.

The tools never touch the day-to-day `grimoire-app` project. They find their containers by Compose labels in `grimoire-validate` and refuse a container of any other project. The collection client inserts and deletes rows, the deck client creates and deletes decks through `/app-api/decks`, the analytics client inserts and deletes collection, snapshot, and product-event rows and grants its own fresh user premium with `grant-analytics` in the `grimoire-validate` web container, and the plan capture changes the web role's settings, so they must only ever reach disposable data. All output goes under the ignored `.tmp/` directory; the deck and analytics clients refuse any project or origin but `grimoire-validate`'s, and an `--out` that resolves anywhere else, symbolic links followed, before they reach Docker (exit 64).

## Files

| File | Description |
| --- | --- |
| `catalog/perf.mjs` | Catalog read client: 10 warm-ups, then 3 repetitions of 50 requests at concurrency 1 and 5, with per-repetition p50, p95, and p99 and errors, checked against each workload's budget. `--only id,id` limits the workloads, `--concurrency 1` replaces the concurrency list, and `--containers db,web` records those services' limits in the report. |
| `catalog/explain.mjs` | Captures the plans PostgreSQL ran for every catalog workload through `auto_explain` on the `grimoire_web` role, and reports each sequential scan on a catalog table and each sort above one. Restores the role settings and checks them against a snapshot. |
| `catalog/index-trial.mjs` | Applies the three index admission rules to a candidate index, from two `explain.mjs` reports, two `perf.mjs` reports, and two lists of three bootstrap durations. Writes an `admit` or `reject` verdict with each rule's numbers. |
| `catalog/workloads.json` | The twelve catalog workloads, their budgets, and the client shape. |
| `catalog/corpus.json` | The catalog requests the workloads name, against the committed MTG seed in `src/catalog-seed/mtg`. |
| `collection/perf.mjs` | Collection client. It refuses unlimited containers, seeds `fixture.sql` for a fresh user, checks the fixture through both lists, runs the workloads, and deletes the fixture afterwards. |
| `collection/workloads.json` | The seven collection workloads, their budgets, and the client shape. |
| `collection/fixture.sql` | The synthetic owner: 1,000 groups of 5 copies (5,000 rows), 333 of them catalog-backed. |
| `collection/lib/` | `perf.mjs` (request sources and verdicts), `session.mjs` (PKCE sign-in that keeps the session cookies for `/app-api`), and `corpus.mjs` (file helpers). |
| `decks/perf.mjs` | Deck client. It refuses unlimited containers and any project or origin but `grimoire-validate`'s, reads card names read-only through `fixture.sql`, signs in one fresh user, creates the fixture decks through `/app-api/decks`, runs the workloads, and deletes the decks afterwards, also on SIGINT or SIGTERM. |
| `decks/workloads.json` | The five deck workloads, their budgets, the client shape, and the fixture sizes. |
| `decks/fixture.sql` | A read-only query for commander and card names that resolve by name alone and are legal in Commander. |
| `decks/lib/` | `run.mjs` (fixture lifecycle and cleanup), `workloads.mjs` (request sources and verdicts), `plan.mjs` (options and the project guard), `fixture.mjs` (deck lists and checks), and `session.mjs` (magic-link sign-in for `/app-api`). |
| `analytics/perf.mjs` | Analytics client. It refuses unlimited containers and any project or origin but `grimoire-validate`'s, signs in one fresh user, seeds and grows its collection, grants it premium, seeds its snapshot history, runs the workloads, reads the capture events from the web container's log, and deletes the user's rows afterwards, also on SIGINT or SIGTERM. |
| `analytics/workloads.json` | The six analytics workloads, their budgets, what each budget judges, the capture sources and group counts each mutation must log, the client shape, and the fixture sizes. |
| `analytics/extension.sql` | Grows the owner from the collection fixture's 1,000 groups to 5,000 with one-copy groups, up to half on priced catalog prints. |
| `analytics/history.sql` | Copies the owner's current-day snapshot into 29 earlier days with moved values, in one transaction. |
| `analytics/lib/` | `run.mjs` (fixture lifecycle and cleanup), `workloads.mjs` (request sources, the measurement loop, and verdicts), `captures.mjs` (capture events from the web log, matched to requests), `plan.mjs` (options and the project guard), and `session.mjs` (magic-link sign-in for `/app-api` that returns its address). |
| `playtest/perf.mjs` | Playtest client. It refuses unlimited containers and any project or origin but `grimoire-validate`'s, checks the catalog holds the seed commander, Caelorna, Coral Tyrant, ingests `rules.txt` and `banlist.json` through the real `rules-ingest` and `banlist-ingest` modes when no completed ruleset or banlist exists, signs in six fresh users with four ready Commander decks each, runs the workloads, then ends every session and deletes the decks, also on SIGINT or SIGTERM. It writes no catalog row. |
| `playtest/workloads.json` | The memory workload and the four latency workloads, their budgets, and the client shape. Memory runs first. |
| `playtest/fixture.sql` | A read-only check of the catalog rows the decks need: one Island and the seed commander. |
| `playtest/lib/` | `run.mjs` (fixture lifecycle, ordering, and cleanup), `workloads.mjs` (request sources, the measurement loop, and verdicts), `plan.mjs` (options and the project guard), and `fixture.mjs` (deck lists and readiness checks). |
| `glossary/perf.mjs` | Mechanic glossary client. It refuses unlimited containers (unless `--allow-unlimited`, which marks the run unlimited) and any project or origin but `grimoire-validate`'s, holds the validate-profile lock for the whole run, waits for the 1-minute load to fall under `--max-load`, checks over HTTP that the catalog and the glossary's rules text are available, runs the warm latency workloads on one session, restarts `web` for the first-read rounds, and reads the rules support snapshot build times (event `1510`) from the web log. It ingests nothing and writes no row. |
| `glossary/workloads.json` | The five warm workloads and the two first-read workloads, their budgets, the client shape, and the readiness and load waits. |
| `glossary/lib/` | `plan.mjs` (options, the project guard, and the plan check) and `workloads.mjs` (request sources, the measurement loops, the load wait, and verdicts). |
| `lib/limits.mjs` | The container limit policy every client shares: `containerLimits` reads each container's CPU, memory, and PID limits with `docker inspect`, and `limitProblems` requires 2 CPUs and 2 GiB without extra swap. The collection, deck, and analytics clients refuse on its problems; the catalog client records the limits. |
| `lib/` | Other shared helpers: `docker` (the container guard, the label lookup, and the `docker exec … psql` runner), `http-client` (the bearer-token flow), `request`, `corpus`, `stats`, `cli` (origin, workload, and `--out` checks), `explain`, and `admission`. |
| `lib/*.test.mjs`, `collection/collection-perf.test.mjs`, `decks/decks-perf.test.mjs`, `analytics/analytics-perf.test.mjs`, `playtest/playtest-perf.test.mjs`, `glossary/glossary-perf.test.mjs` | `node:test` coverage of the pure helpers and the checked-in workloads, run by `pnpm test:scripts`. None of them calls Docker. |

## Prerequisites

Docker, Node 24, and `pnpm install`. Run every command from the repository root, and never source the repository `.env`.

1. Start a clean `grimoire-validate` stack and import the committed seed:

   ```sh
   pnpm reset --profile validate
   pnpm catalog:bootstrap --profile validate
   ```

   The stack serves `http://localhost:4110`, the issuer origin the token flow needs, so the tools default to it. Wait until `pnpm status --profile validate` reports catalog `available`.

2. Limit `web` and `db` to 2 CPUs and 2 GiB without extra swap, then restart `web`, because .NET sizes its garbage collector from the cgroup limits at start:

   ```sh
   db=$(docker ps -q --filter label=com.docker.compose.project=grimoire-validate --filter label=com.docker.compose.service=db)
   web=$(docker ps -q --filter label=com.docker.compose.project=grimoire-validate --filter label=com.docker.compose.service=web)
   docker update --cpus 2 --memory 2g --memory-swap 2g "$db"
   docker update --cpus 2 --memory 2g --memory-swap 2g --pids-limit 256 "$web"
   docker restart "$web"
   ```

3. Clean up with `pnpm stop --profile validate`. A later start recreates the containers, which drops the limits. `pnpm reset --profile validate` discards the imported catalog.

## Catalog Reads

After the prerequisites:

```sh
node scripts/perf/catalog/perf.mjs --out .tmp/perf/catalog/perf.json --containers db,web
```

Each workload names entries in `corpus.json`; a workload with several entries cycles through them. A workload passes when every concurrency-1 repetition's p95 is at or below its `budgetMs` and no request at either concurrency failed or answered other than 200. Detail, prints, and print have a 300 ms budget. The browse and search budgets are frozen at the values recorded on 2026-11-21. A miss is recorded, never tuned away, and the exit code is 1.

**Last result (2026-11-21).** Worst concurrency-1 p95 in ms, with zero errors everywhere:

| Workload | Budget | Worst p95 | Verdict |
| --- | --- | --- | --- |
| `browse-p1` | 2,896 | 2,585 | Pass |
| `browse-deep` | 2,815 | 2,366 | Pass |
| `search-exact` | 2,878 | 2,391 | Pass |
| `search-typo` | 2,789 | 2,416 | Pass |
| `search-substring` | 2,616 | 2,314 | Pass |
| `search-prefix` | 3,060 | 2,323 | Pass |
| `search-weak-overlap` | 2,907 | 2,598 | Pass |
| `search-filtered` | 1,154 | 867 | Pass |
| `filter-browse` | 3,913 | 3,212 | Pass |
| `detail` | 300 | 3 | Pass |
| `prints` | 300 | 16 | Pass |
| `print` | 300 | 4 | Pass |

## Catalog Plans And Index Admission

**Plans.** After the prerequisites (a restart keeps the limits):

```sh
node scripts/perf/catalog/explain.mjs --out .tmp/perf/catalog/explain.json [--only search-exact,detail] [--runs 1]
```

The tool:

1. snapshots `pg_db_role_setting` and runs `LOAD 'auto_explain'`;
2. sets `session_preload_libraries=auto_explain`, `auto_explain.log_min_duration=0`, `log_analyze`, `log_buffers`, and `log_format=json` with `ALTER ROLE grimoire_web IN DATABASE grimoire SET`;
3. restarts `web`, so every new connection loads them;
4. signs a fresh user in and records an idle window (`--idle-ms`, default 7000);
5. requests every entry of each workload `--runs` times inside the workload's own time window, `--gap-ms` (default 1500) apart;
6. reads `docker logs --timestamps` from the `db` container and assigns each plan to the window it was logged in;
7. resets the five settings, restarts `web` again, and requires `pg_db_role_setting` to equal the snapshot, or exits 1.

The reset also runs on Ctrl-C. After any other interruption, run `explain.mjs --reset-only`. A capture refuses to start while any of the five settings is still present.

Per workload, the report lists the plans captured, the indexes they used, and each finding. A finding is a `Seq Scan` on a `catalog_*` relation or a `Sort` above one, with its relation, filter or sort key, rows, loops, statement text, and occurrences. The worker shares the web role, and the health check reads the catalog state, so a finding also seen in the idle window is marked `background` and does not count for admission. The 2026-11-21 capture showed sequential scans and sorts on the browse, filter, and search workloads and none on detail, prints, and print; every budget passed without an index, so no candidate has been trialled.

**Index admission.** For each candidate, gather the evidence without and with the index on the same host. The with-index side runs on an image whose catalog shape manifest and its DDL include the candidate (`pnpm start --profile validate` rebuilds it). Do not create the index by hand, because the exact shape check covers indexes. On each side:

1. Three times: `pnpm reset --profile validate`, then `pnpm catalog:bootstrap --profile validate`, timing each bootstrap in milliseconds.
2. Apply the prerequisite limits, then run `explain.mjs` and `perf.mjs`. Both may use `--only` for the workloads the index is for, and `perf.mjs --concurrency 1` is enough, because the rule reads concurrency 1.

Then:

```sh
node scripts/perf/catalog/index-trial.mjs --index ix_catalog_example \
  --explain-without .tmp/perf/trial/without/explain.json --explain-with .tmp/perf/trial/with/explain.json \
  --perf-without .tmp/perf/trial/without/perf.json --perf-with .tmp/perf/trial/with/perf.json \
  --bootstrap-without 41200,40800,41900 --bootstrap-with 43000,42600,43900 \
  [--for search-exact] --out .tmp/perf/trial/index-trial.json
```

`--spec trials.json` judges several candidates at once; the script's header gives the format. The rules:

1. A non-background finding on a budgeted workload is gone with the index, and that workload's with-index plans use the candidate.
2. For each workload the index is for (`--for`, or else each workload rule 1 qualified), the median of the concurrency-1 per-repetition p95s is lower with the index. Each side needs three repetitions and no errors.
3. The median of the three bootstrap durations grows by at most 10%.

The verdict is `admit` only when all three pass. Once the indexes are decided, rerun `perf.mjs` with no overrides. A remaining budget miss stops for the Repository Owner's decision.

## Collection

After the prerequisites:

```sh
node scripts/perf/collection/perf.mjs --out .tmp/perf/collection/perf.json
```

It refuses unless `web` and `db` are each limited to 2 CPUs and 2 GiB (`--allow-unlimited` records the run anyway, marked unlimited). It signs in one fresh user (a browser session for the browser list, a bearer token for the rest), inserts `fixture.sql` for that user through `docker exec … psql`, runs `ANALYZE`, and checks that the API lists 1,000 groups and 5,000 copies. Afterwards it deletes the user's cards unless `--keep-fixture`. A workload passes when every concurrency-1 repetition's p95 is within its `budgetMs` and every request at either concurrency answers the workload's expected status. The mutations run last, and `delete` removes the one-copy groups `create-one` made, so the synthetic groups stay intact.

**Last result (2026-11-23).** Release image, `web` and `db` each limited to 2 CPUs and 2 GiB (no extra swap), 1,000 groups and 5,000 copies. Each cell is p50/p95/p99 in ms for repetitions 1, 2, and 3, with 50 requests each after 10 warm-ups. Errors were 0 everywhere.

| Workload | Budget | Concurrency 1 | Concurrency 5 | Verdict |
| --- | --- | --- | --- | --- |
| `api-list` | 500 | 19.1/32.3/36.1 · 16.6/19.5/23.5 · 17.1/20.6/24.8 | 25.8/69.0/70.5 · 30.5/65.9/71.1 · 31.4/38.0/41.3 | Pass |
| `browser-list-name` | 500 | 17.1/19.4/21.0 · 15.6/19.5/27.9 · 14.8/17.6/19.1 | 17.0/47.0/47.4 · 20.6/26.2/27.3 · 21.3/30.9/35.7 | Pass |
| `browser-list-value` | 500 | 22.1/25.0/27.3 · 21.5/22.9/23.5 · 20.5/25.3/27.8 | 14.8/26.4/29.9 · 17.0/20.6/21.4 · 16.0/19.2/19.7 | Pass |
| `item-read` | 250 | 2.5/2.9/3.1 · 2.5/3.1/3.3 · 2.6/3.6/3.7 | 4.0/6.3/6.3 · 3.5/5.0/5.5 · 2.6/4.5/5.2 | Pass |
| `update-quantity` | 250 | 4.0/4.9/5.0 · 4.1/5.5/5.6 · 4.2/6.6/7.0 | 8.7/11.7/15.6 · 9.5/12.7/12.8 · 10.9/13.8/14.3 | Pass |
| `create-one` | 250 | 2.8/3.6/4.3 · 3.0/4.0/7.6 · 3.0/3.8/3.9 | 5.0/7.4/10.1 · 5.7/27.5/31.9 · 4.9/19.1/19.5 | Pass |
| `delete` | 250 | 2.2/2.8/3.2 · 2.3/3.0/3.2 · 2.6/5.0/5.6 | 4.4/8.8/8.9 · 4.2/5.7/6.5 · 4.9/12.7/13.9 | Pass |

## Decks

After the prerequisites:

```sh
node scripts/perf/decks/perf.mjs --out .tmp/perf/decks/perf.json
```

It refuses unless `web` and `db` are each limited to 2 CPUs and 2 GiB (`--allow-unlimited` records the run anyway, marked unlimited). It reads card names with `fixture.sql`, signs in one fresh user, and creates three Commander decks through `/app-api/decks`: a workspace deck with one commander and 100 mainboard entries, an identical deck for entry changes, and a deck for imports. Every list is Commander-shaped: the import lists are exactly 100 or 1,000 lines long, and the workspace deck holds 103 lines. Previews run in `replace_all` mode against the workspace deck. Each apply follows an untimed preview whose fingerprints it presents, and alternates two disjoint lists, so every apply replaces the whole deck. The decks are deleted afterwards unless `--keep-fixture`, and each delete's result is in the report's `cleanup`. A workload passes when every concurrency-1 repetition's p95 is within its `budgetMs` and every request answers its expected status, with every preview complete and fully resolved.

**Last result (2026-11-24).** Release image, `web` and `db` each limited to 2 CPUs and 2 GiB (no extra swap). Each cell is p50/p95/p99 in ms for repetitions 1, 2, and 3, with 20 requests each after 5 warm-ups at concurrency 1. Errors were 0 everywhere, and all three fixture decks were deleted.

| Workload | Budget | Concurrency 1 | Verdict |
| --- | --- | --- | --- |
| `workspace-read` | 300 | 22.7/27.1/43.2 · 22.4/24.7/25.0 · 21.5/23.2/24.0 | Pass |
| `preview-100` | 500 | 1425.0/1458.6/1458.7 · 1428.3/1471.8/1472.6 · 1415.8/1448.4/1464.4 | Miss |
| `preview-1000` | 2,000 | 721.5/759.0/762.6 · 716.0/737.6/756.4 · 716.8/752.6/765.7 | Pass |
| `apply-replace-all-100` | 750 | 1429.0/1456.9/1459.4 · 1428.0/1441.2/1449.7 · 1428.3/1479.1/1601.8 | Miss |
| `entry-change` | 200 | 22.9/24.2/25.3 · 23.7/31.9/38.3 · 22.6/24.8/26.4 | Pass |

**Accepted limitation.** The two 100-line import workloads miss their budgets, and the owner accepted the miss on 2026-11-24 rather than changing the budgets or the resolver. Name resolution (`CatalogImportResolver.NameSql`) normalizes every Oracle card name and face name on each request (37,474 cards in the 2026-06-01 seed these runs used; the 2026-11-27 seed has 39,412), a cost that does not grow with the list's length. That explains the cause only in part: it does not explain why the 100-line preview is about twice as slow as the 1,000-line one, and a different query plan at the smaller key count is likely but unconfirmed. Two fixes were considered and not taken: prefiltering through the existing trigram index on `search_text`, which collapses whitespace differently from the import's name key, and an expression index on the normalized name, which changes the catalog shape that `migrate` only creates or verifies.

## Analytics

After the prerequisites:

```sh
node scripts/perf/analytics/perf.mjs --out .tmp/perf/analytics/perf.json
```

`--only id,id` limits the workloads (`delete` needs `create-one`), `--allow-unlimited` records a run on unlimited containers, marked unlimited, and `--keep-fixture` leaves the user's rows in place. `--project` and `--base-url` accept only `grimoire-validate` and its origin. Each workload runs 10 warm-ups, then 3 repetitions of 50 requests at concurrency 1 and 5, on one browser session, with a 1-second idle gap between phases. The report records `workloadsPath`, the container limits, the fixture, every repetition's p50, p95, and p99, and its captures.

The four measurements of design Decision 18 in the `migrate-analytics` change, each judged on every concurrency-1 repetition's p95:

| Workload | Measurement | Budget | Judged on |
| --- | --- | --- | --- |
| `update-quantity`, `create-one`, `delete` | Collection create, quantity update, and delete at 1,000 groups (5,000 copies), each followed inline by the capture subscriber | 600 ms each | The request |
| `capture-5000` | A quantity update whose capture covers 5,000 groups | 1,500 ms | The elapsed time the capture itself logs |
| `dashboard-load` | `POST /app-api/analytics/dashboard` over 30 snapshots of 5,000 positions, with the current day's snapshot present | 750 ms | The request |
| `event-post` | `POST /app-api/analytics/events` with one valid event | 50 ms | The request |

Every request at both concurrencies must also answer its expected status; each dashboard answer must say `present` with 30 snapshots and 5,000 unique cards.

**Fixture lifecycle.** The run signs in one fresh user, checks it holds no rows, and seeds the collection client's `collection/fixture.sql` (1,000 groups, 5,000 copies) through `docker exec … psql`. The three collection workloads run on it. `extend()` in `lib/run.mjs` then removes the groups `create-one` left and clears the user's snapshots, and `extension.sql` adds 4,000 one-copy groups, for 5,000 groups, before `capture-5000`. Before `dashboard-load`, `grant-analytics --email <address>` runs in the `grimoire-validate` web container for the exact address the run signed in with; an untimed load captures or finds the current day's snapshot, and `history.sql` copies it into 29 earlier days in one transaction. Afterwards, unless `--keep-fixture`, the run deletes the user's cards, snapshots (positions cascade), product events, and `analytics.snapshot_capture` retry jobs not being executed, also on SIGINT (exit 130) or SIGTERM (exit 143), then counts again; `cleanup` in the report holds what was removed and what remained, and anything remaining fails the run (exit 1, or the signal's exit code). The user itself stays, with the premium tier.

**Capture evidence.** Every timed request carries its own `traceparent`. After each workload the client reads the web container's log with `docker logs` and matches the capture events (`2010`–`2015`) to requests by trace. Each repetition records how many captures completed or failed, their sources and group counts, and their own elapsed time. A mutation passes only when every request made exactly one completed capture with the expected source (`collection_update`, `collection_create`, or `collection_delete`) and, for the two quantity updates, the expected group count (1,000 or 5,000), all matched by trace. A read passes only when it captured nothing. When no event carries one of the client's traces, events are matched to the phase windows instead, as a diagnostic only: such a mutation workload does not pass.

A miss is recorded, never tuned away, and the exit code is 1. A miss stops for the owner's decision; the recorded fallback is to always enqueue the snapshot retry job instead of capturing inline. A run that crosses midnight UTC fails the dashboard check, because the load then captures the new day instead of finding a present snapshot; run it again.

**Last result (2026-11-25).** Release image, `web` and `db` each limited to 2 CPUs and 2 GiB (no extra swap), 1,000 groups (5,000 copies) grown to 5,000 groups, and 30 snapshots of 5,000 positions. Each cell is p50/p95/p99 in ms for repetitions 1, 2, and 3, with 50 requests each after 10 warm-ups. Errors and capture problems were 0 everywhere, every mutation's capture was matched by trace, and cleanup left no rows.

| Workload | Budget | Concurrency 1 | Capture p95 | Verdict |
| --- | --- | --- | --- | --- |
| `update-quantity` | 600 | 24.3/30.2/32.0 · 24.9/28.4/28.7 · 24.2/27.0/27.8 | 20.9 · 20.9 · 20.4 | Pass |
| `create-one` | 600 | 23.1/26.3/33.7 · 24.2/31.4/64.8 · 24.1/27.7/33.9 | 20.8 · 24.3 · 22.6 | Pass |
| `delete` | 600 | 29.5/34.3/36.9 · 25.1/30.0/42.7 · 24.9/30.6/38.2 | 29.1 · 24.4 · 25.1 | Pass |
| `capture-5000` | 1,500 (capture) | 80.0/102.5/153.0 · 78.8/98.2/104.5 · 79.5/93.1/94.7 | 96.7 · 91.2 · 82.0 | Pass |
| `dashboard-load` | 750 | 116.2/138.8/147.4 · 116.5/127.3/128.2 · 25.0/121.8/125.5 | | Pass |
| `event-post` | 50 | 2.7/3.7/4.5 · 2.0/2.9/4.2 · 2.5/3.7/6.3 | | Pass |

At concurrency 5 the worst p95 was 1,495.4 ms for `capture-5000`'s request, which waits on five 5,000-group captures of one owner; budgets judge concurrency 1 only.

## Playtesting

After the prerequisites, on a `web` freshly restarted by step 2:

```sh
node scripts/perf/playtest/perf.mjs --out .tmp/perf/playtest/perf.json
```

The budgets are design Decision 17 of the `migrate-commander-playtesting` change: at concurrency 1, five warm-ups, then three repetitions of 20 requests, each repetition's p95 at or below the budget; and 16 live sessions advanced to 500 action-log steps adding at most 512 MiB to `web`. A miss exits 1 and stops for the owner.

- **Memory runs first.** Its baseline comes after the decks are built and before the run starts any session, and the run refuses if one already exists. It reads `docker stats` memory usage, which is not the .NET working set and includes uncollected garbage, so a small negative growth is noise. Sessions are capped at 3 per user and 16 in all, so it signs in six users.
- **Action samples are commands with AI work.** Every command is timed, but only an answer with `aiSteps` above 0 enters the action percentile; the others are counted as `withoutAi`. A repetition that cannot collect 20 such samples is incomplete, which is a miss.
- **The seed commander.** Every deck's commander is Caelorna, Coral Tyrant, a vanilla mono-blue legendary creature from the committed seed that compiled support covers (`src/catalog-seed/mtg/rules_support_manifest.jsonl`). The run writes no catalog row: it refuses unless the catalog holds exactly one row of that card, so bootstrap the committed seed first.

| Workload | Budget (ms) | Concurrency-1 p50/p95/p99 per repetition | Verdict |
| --- | --- | --- | --- |
| `readiness` | 1,500 | 7.8/8.1/8.2 · 8.2/9.5/9.8 · 7.6/9.2/10.2 | Pass |
| `start` | 2,000 | 12.4/16.4/19.0 · 10.9/12.1/13.0 · 11.4/13.3/13.9 | Pass |
| `action` (with AI) | 400 | 17.9/27.2/34.9 · 17.4/27.9/31.8 · 20.0/29.7/33.2 | Pass |
| `read` | 50 | 3.2/3.9/4.2 · 2.7/4.0/5.7 · 2.4/3.4/5.4 | Pass |
| `memory` | 512 MiB | 16 of 16 sessions at 500 steps; −8.2 MiB | Pass |

## Mechanic Glossary

Between prerequisite steps 1 and 2, ingest the owner's Comprehensive Rules edition. Copy it into the ignored `.tmp/catalog-imports/` first, and never stage it. After step 2, run the client:

```sh
pnpm rules:ingest --profile validate --file <edition> --rules-version <version> --effective-date <date>
node scripts/perf/glossary/perf.mjs --out .tmp/perf/glossary/perf.json
```

The client checks the fixture over HTTP and names these steps when it is missing. The budgets are design Decision 10 of the `speed-up-mechanic-glossary` change. A miss exits 1 and stops for the owner.

- **It takes the validate-profile lock.** This is the only perf client that does, because it restarts `web`. It refuses a held lock and never forces one. A wrapper that already holds the lock passes its token in `GRIMOIRE_VALIDATE_LOCK_TOKEN`, so setup and measurement can run under one hold.
- **It waits for a quiet machine.** Before the run and before each restart round it waits up to 10 minutes for the 1-minute load to fall under `--max-load` (default 5), and records the load.
- **Warm workloads** use the house shape: one session, five warm-ups, then three repetitions of 20 requests, each repetition's p95 at or below the budget. `detail-repeat` cycles five fixed mechanics; `detail-spread` asks for a different mechanic each time, in list order, so a per-mechanic cache cannot pass it. `detail-no-examples` reads mechanics whose detail has no example cards and skips the catalog browse, found by probing up to ten mechanics with no Commander coverage and keeping those answered within 500 ms (the report's `fixture.noExampleProbes`); it is recorded, not gated, and sizes the example-card tail against the others. A workload that cannot run is recorded with its error, and the run goes on.
- **A fast degraded answer is a miss.** Every answer must report the rules and the keyword coverage `available`, and a detail must report its example catalog `available`. The fixture check requires the same, but it does not check the catalog's size: read `cardCount` in the report's `snapshotBuilds` (33,383 on the committed seed).
- **First-read workloads** run three rounds each: restart `web`, wait for `/health/ready` with the catalog available, sign in, and time one read. `first-detail` reads `flying`, so no list read warms the snapshot first. Every round must be within budget.

**Last result (2026-12-04).** The finished `speed-up-mechanic-glossary` change, release image, `web` and `db` each limited to 2 CPUs and 2 GiB, the full seed, and the owner's 2026-11-06 edition (266 mechanics). The load was 4.97 at the start and 4.78–5.00 at each round. Errors were 0 everywhere. The change's design records the analysis. The baseline column is the 2026-12-03 run on the code before the change.

| Workload | Budget (ms) | Baseline | Concurrency-1 p95 per repetition, or each round | Verdict |
| --- | --- | --- | --- | --- |
| `list` | 50 | 7.2 · 6.0 · 7.2 | 6.7 · 6.0 · 6.5 | Pass |
| `search` | 50 | 4.8 · 4.5 · 7.0 | 4.9 · 4.4 · 4.6 | Pass |
| `detail-repeat` | 150 | 2,242 · 2,278 · 2,273 | 17.2 · 16.7 · 15.7 | Pass |
| `detail-spread` | 150 | 2,315 · 2,235 · 2,278 | 8.1 · 9.7 · 10.8 | Pass |
| `detail-no-examples` | 150, not gated | 2.9 · 2.8 · 2.5 | 4.4 · 3.5 · 3.5 | Recorded |
| `first-list` | 5,000 | 7,023 · 7,466 · 6,986 | 3,558 · 3,536 · 3,632 | Pass |
| `first-detail` | 5,000 | 9,938 · 9,821 · 9,974 | 3,661 · 3,644 · 3,634 | Pass |

Snapshot builds (`1510`) took 4,250–4,320 ms after each restart, each with 33,383 cards, against 7,241–7,855 ms after the baseline's restarts. The image's `DOTNET_TC_CallCountingDelayMs=0` accounts for most of that ([Rules Support Snapshot](../../docs/operations/operations.md#rules-support-snapshot)). `web` used 365 MB after readiness and 382 MB at most after the restart rounds, against 356 and 376 MB.
