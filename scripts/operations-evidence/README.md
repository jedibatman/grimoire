# Operations Evidence Harness

**TL;DR:** three scripts produce real-process evidence for the job runtime against a started `grimoire-validate` stack (`pnpm start --profile validate`). `fault-injection.mjs` kills the worker at three points, `live-import.mjs` runs the limited live import and the signal evaluation after it, and `recovery-rehearsal.mjs` walks the developer recovery commands. Each writes JSON evidence to `.tmp/operations-evidence/<run>/` and exits `0` only when every assertion passes. The harness never touches the day-to-day `grimoire-app` project, which holds real data.

## Safety

- **Profile:** every stack command the harness runs carries `--profile validate`, so it starts, stops, resets, and imports into the disposable `grimoire-validate` project only.
- **Containers:** containers are found by their Compose labels through `docker`, never through `docker compose`. Every kill, start, stop, restart, and `docker update` names a container by ID after a fresh `docker inspect` proves it is a long-lived container of the `grimoire-validate` project. Containers of the `grimoire-app` project, the owner's protected `grimoire` project (`grimoire-db-1`), and the `grimoire_postgres-data` volume are refused and never touched.
- **Database:** every query runs through `docker exec` in the project's `db` container with `default_transaction_read_only=on`. The harness writes no table, Quartz's `qrtz_*` tables included. Job ids come from the database; command output is recorded but never parsed beyond its exit code.
- **Destructive steps:** F1–F3 SIGKILL `worker`. L1 limits it to 2 CPUs and 2 GiB, which lasts until the container is recreated (`pnpm stop --profile validate`, then `pnpm start --profile validate`). R1 runs `pnpm reset --profile validate`, which deletes `grimoire-validate-pgdata` and `grimoire-validate-catalog-cache`, and refuses to run without `--allow-reset`. R3 and R4 run `pnpm stop --profile validate`.
- **Inputs:** card and set files live under `.tmp/catalog-imports/operations-evidence/`, which web and worker see read-only at `/imports/operations-evidence/`. By default the harness copies the committed seed bundle there as `cards.json.gz` and `sets.json`.

## Files

| File | Description |
| --- | --- |
| `fault-injection.mjs` | Scenarios F1, F2, and F3. |
| `live-import.mjs` | Scenarios L1 and S1. |
| `recovery-rehearsal.mjs` | Scenarios R1–R5. |
| `lib/containers.mjs` | Guarded `docker kill`, `start`, `stop`, `restart`, `update`, `inspect`, `stats`, `logs`, and cgroup file reads. |
| `lib/db.mjs` | Read-only `psql` queries: jobs, attempt and recovery triggers, fired entries, scheduler check-ins, import audits, signal evaluations, the catalog fingerprint, web-role `COPY` progress, and the catalog write lock (`classid=1198681411`, `objid=1635014514`, `objsubid=1`). |
| `lib/poll.mjs` | Bounded polling; a timeout records the last observed value. |
| `lib/evidence.mjs` | The JSON evidence writer. |
| `lib/logs.mjs` | Reads the application's JSON console events from `docker logs`. |
| `lib/app.mjs` | Argument parsing, the documented stack commands, input files, and shared preconditions. |
| `lib/exec.mjs` | The one process runner; tests replace it. |
| `operations-evidence.test.mjs` | `node:test` coverage of the pure logic, with mocked exec and fake stacks. |

## Prerequisites

- A started stack: `pnpm start --profile validate`, then `pnpm catalog:bootstrap --profile validate`. R1 makes this state itself.
- The `pnpm catalog:sync` and `pnpm jobs` commands, including `pnpm jobs --profile validate run-schedule <name>` (exit `0` on enqueue or reuse, `2` for an unknown name, and `1` when no worker runs the fire within 60 seconds, which withdraws the fire, or when the fire runs but queues no job).
- No incomplete `catalog_refresh` job, so each enqueue creates a new job instead of reusing one.
- L1 and S1 need network access to Scryfall.

Never source the repository `.env`; nothing here reads it.

## Run

Run the scripts from the repository root. Scenario ids are optional and run in the listed order; without any, a script runs all of its scenarios. Every script takes `--run <id>` (default `<UTC stamp>-<script>`) and `--timeout-minutes <n>` for its long waits. In the tables below, every `pnpm` command also carries `--profile validate`.

### Fault Injection

```sh
node scripts/operations-evidence/fault-injection.mjs [F1] [F2] [F3] \
  [--cards-file <path>] [--sets-file <path>] [--force] [--timeout-minutes 20]
```

`--cards-file` and `--sets-file` must lie inside `.tmp/catalog-imports`; use a larger card file for a longer stream window. `--force` applies to F1 (needed when a completed snapshot of the same file already exists). F2 and F3 always pass `--force`.

| Scenario | Steps | Pass Conditions |
| --- | --- | --- |
| F1 | `GET /health/ready`; SIGKILL the worker; `pnpm catalog:sync --from-file … --sets-from-file …`; check; `GET /health/ready` again; `docker start` the worker; wait for the job to finish | while the worker is down: the job is `available` with `attempt = 0`, its only trigger is `job-{id}-1` in `WAITING`, and there is no fired entry and no audit. Readiness answers `200` before the kill and again while the worker is down (read at least one readiness-cache lifetime later), with the same `catalog.state`. After start: the job is `completed` with `attempt = 1` and no errors, one `completed` audit, and no attempt trigger, recovery trigger, or fired entry left |
| F2 | fingerprint the catalog; enqueue with `--force`; SIGKILL the worker once the job's `started` audit exists and a `grimoire_web` backend shows in `pg_stat_progress_copy`; wait for that backend to exit; check; restart; wait | after the kill: the catalog fingerprint (row counts and per-row digests of sets, Oracle cards, and prints) is unchanged, the job is still `executing` at attempt 1, and its one audit is still `started`. After restart: the job is `completed` at `attempt = 2`, its only error is one `worker stopped during attempt 1` for attempt 1, the first audit is still `started` and the second `completed`, and no trigger or fired entry is left |
| F3 | as F2, but SIGKILL once the catalog write lock is granted to a `grimoire_web` backend | as F2. It also records `lockReleaseLatencyMs`, the time from the kill until PostgreSQL no longer shows the lock granted to that backend |

Each recovered scenario also records which recovery path recorded the stopped attempt (events 1607 and 1613, with their route) and how long the job took to finish after the restart. Quartz recovery usually acts within seconds; the reconciler's rescue waits out its five-minute grace period, so keep `--timeout-minutes` above about 10.

### Live Import And Signal

```sh
node scripts/operations-evidence/live-import.mjs [L1] [S1] [--force] [--after-job <id>] [--timeout-minutes <n>]
```

| Scenario | Steps | Pass Conditions |
| --- | --- | --- |
| L1 | `docker update --cpus 2 --memory 2147483648 --memory-swap 2147483648` on the worker; `docker restart`; wait for its new scheduler check-in; sample `docker stats` every 2 seconds; `pnpm catalog:sync [--force]`; wait (default 90 minutes) | the limits are applied; the job is a live snapshot (no `from_file`) that `completed` in one attempt with one `completed` audit; the worker was not OOM-killed and is still running; cgroup `memory.events` shows `oom_kill 0`; peak memory (`memory.peak`, or the largest sample when it is unreadable) is below 2 GiB; events 1553 and 1560 were logged |
| S1 | read the `schedule-daily-signal` trigger; `pnpm jobs run-schedule daily-signal`; wait for the new `catalog.signal` job (default 15 minutes); read the trigger again | the reference import (L1's job, `--after-job`, or the latest completed `catalog.refresh`) is a completed live snapshot; the signal job `completed`; exactly one new `catalog_refresh_signal_evaluations` row exists and decides `skip` with no linked snapshot job; no new `catalog.refresh` job was queued; and the trigger's `next_fire_time` is the same before and after |

L1 records the job timestamps (queued to completed, attempt to completed), the `elapsedMs` of events 1550 (download), 1553 (stream), and 1560 (import completed), `memory.peak`, `memory.events`, `OOMKilled`, the `docker stats` samples (`stats.jsonl`), and the audit row. When the worker reuses a cached bulk file it logs 1551 instead of 1550, and the durations exclude the download; start from a fresh cache volume (`pnpm reset --profile validate`) for a full download. No numeric duration budget applies, so duration is recorded, not judged. A failed L1 prints a `STOP` line, and the repository owner decides how to proceed.

### Recovery Rehearsal

```sh
node scripts/operations-evidence/recovery-rehearsal.mjs [R1] [R2] [R3] [R4] [R5] \
  [--allow-reset] [--no-build] [--timeout-minutes 20]
```

`--no-build` is passed to `reset`, `catalog:bootstrap`, and `start`.

| Scenario | Commands | Pass Conditions |
| --- | --- | --- |
| R1 | `pnpm reset`; `GET /health/ready`; `pnpm catalog:bootstrap`; poll `GET /health/ready`; `pnpm catalog:bootstrap` again | after reset: no audit, print, or job, a worker checks in, and readiness answers `200` with catalog `not_ready`. After the first bootstrap (exit `0`): one `completed` `seed` audit with no linked job, no `catalog.refresh` job, a non-empty catalog, and readiness reaches catalog `available` within 60 s (twelve readiness-cache lifetimes). The second bootstrap (exit `0`) adds no audit |
| R2 | `pnpm catalog:sync --force --from-file /imports/operations-evidence/r2-cards.json.gz …` with a gzip of truncated JSON; wait; replace the file with the seed copy; `pnpm jobs retry <id>` | before the retry: the job is `discarded` after 5 attempts, with 5 errors and 5 `failed` audits, and the catalog fingerprint is unchanged. After the retry (exit `0`): the job is `completed` at attempt 6 with `max_attempts = 6`, its last audit `completed`, and nothing left in Quartz |
| R3 | `pnpm stop`; `pnpm catalog:sync --force …`; `pnpm jobs cancel <id>`; `cancel` and `retry` again | the queued job waits as in F1; after cancel (exit `0`) it is `cancelled` with `cancelled_at`, never ran, has no trigger, and has no audit. The second `cancel` and the `retry` exit `2` and leave it `cancelled` |
| R4 | `pnpm stop`; `pnpm catalog:sync --force …`; `pnpm start` | the job waits as `available` while the worker is down; after start every job that was incomplete finishes, and the queued import `completed` in one attempt with one `completed` audit and nothing left in Quartz |
| R5 | `pnpm jobs list`, `list --queue catalog_refresh`, `list --state completed`, `list --queue catalog_refresh --state cancelled`; then `retry` and `cancel` of a missing id, a completed and a cancelled `catalog.refresh` job, and a job of another kind; `run-schedule no-such-schedule` | every `list` exits `0`; every other case exits `2` and leaves its job row unchanged. A case whose job does not exist on the stack is listed under `skippedCases` |

R3 and R4 rely on `pnpm catalog:sync` and `pnpm jobs` starting `db` (and `migrate`) as one-shot Compose runs do, while leaving the worker down.

## Evidence

| File | Description |
| --- | --- |
| `<scenario>.json` | assertions (`name`, `pass`, `expected`, `actual`), observations, and any error with the last polled value |
| `summary.json` | every scenario's outcome; `passed` is true only when all passed |
| `commands.jsonl` | each stack command, its exit code and duration, and a bounded tail of its output |
| `steps.jsonl` | the step log |
| `stats.jsonl` | L1's `docker stats` samples |
| `inputs.json` | the container paths F1–F3 imported |

## Tests

```sh
node --test scripts/operations-evidence/operations-evidence.test.mjs
```

The tests use mocked exec functions and fake stacks only; they start no Docker, Compose, `pnpm`, `psql`, or `dotnet` process.
