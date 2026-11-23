## RENAMED Requirements

- FROM: `### Requirement: Target Durable Job Record And Execution`
- TO: `### Requirement: Durable Job Record And Execution`

- FROM: `### Requirement: Target Job Recovery, Schedules, And Retention`
- TO: `### Requirement: Job Recovery, Schedules, And Retention`

- FROM: `### Requirement: Target Pricing And Refresh Signal Execution`
- TO: `### Requirement: Pricing And Refresh Signal Execution`

- FROM: `### Requirement: Target Operator Console And Recovery`
- TO: `### Requirement: Operator Console And Recovery`

- FROM: `### Requirement: Target Operator Job Commands`
- TO: `### Requirement: Operator Job Commands`

## MODIFIED Requirements

### Requirement: Durable Job Record And Execution
The system SHALL persist every accepted catalog, pricing, signal, and retention job as a row in `grimoire_operations.jobs`, the job that operators see. Its integer `id` MUST be the job identity that job summaries report. The row MUST record:

- `kind` and `queue`: `catalog.refresh` on `catalog_refresh`, `catalog.pricing_refresh` on `pricing_refresh`, `catalog.signal` on `catalog_signal`, or `operations.prune` on `operations`;
- `args` with an integer `args_version`;
- `state`: one of `available`, `scheduled`, `executing`, `retryable`, `completed`, `discarded`, or `cancelled`, where `scheduled` is produced only for a job inserted with a future `scheduled_at` and a retry uses `retryable` with a future `scheduled_at`;
- `attempt` and `max_attempts`, where `max_attempts` starts at 5;
- a nullable `unique_key` partition;
- `errors`, an array of `{attempt, at, error}` entries, each error bounded to 2,000 characters;
- UTC `inserted_at`, `scheduled_at`, `attempted_at`, `completed_at`, `cancelled_at`, and `discarded_at`, the nullable worker instance `attempted_by`, and the nullable `fire_instance_id` of the scheduler fire that claimed the current attempt.

**Partitions.** At most one job in `available`, `scheduled`, `executing`, or `retryable` MAY exist per queue and `unique_key`. The key is the normalized source kind on `catalog_refresh`, the confined `from_file` path or the empty string for remote work on `pricing_refresh`, `global` on `catalog_signal`, and `global` on `operations`. An enqueue that meets an existing incomplete job in its partition MUST return that job unchanged with a conflict flag, and MUST NOT rewrite its arguments.

**Atomic enqueue.** An enqueue MUST run on the caller's open database transaction at `READ COMMITTED`. The caller's business writes, the job row, and the new job's first execution trigger MUST commit or roll back together. A conflict schedules no trigger. The insert's conflict target MUST repeat the partial unique index's state predicate. When the insert returns no row, the enqueue selects the existing incomplete job, repeating insert-then-select until one returns a row, for at most three rounds before it fails.

**Execution.** Only the `worker` runtime mode SHALL execute jobs. The web process MAY schedule triggers inside enlisted transactions but MUST NOT start execution. Exactly one worker is supported, and each queue runs one job at a time. Every execution trigger MUST carry the job id and the attempt number it expects to run.

- **Claim.** An attempt MUST move the job to `executing`, increment `attempt`, and record `attempted_at`, `attempted_by`, and the claiming fire's scheduler fire instance id as `fire_instance_id`, but only from `available`, `scheduled`, or `retryable`, and only when the stored `attempt` is one less than the trigger's expected attempt. A fire whose claim changes no row MUST exit without a domain effect, except as the recovery rules specify.
- **Guarded final writes.** Every final state write MUST require the job to be `executing` at the trigger's attempt. When it changes no row, the handler's business transaction MUST roll back. A standalone final state write, outside a handler's business transaction, MUST retry transient database errors a bounded number of times. A transient error inside a handler's business transaction is an ordinary attempt failure.
- **Timeout.** Each attempt MUST be cancelled cooperatively after one hour, and that timeout MUST record an ordinary attempt failure. Every database command and HTTP call in a handler MUST have its own timeout and honour the cancellation.
- **Success.** When the handler has a final business transaction (import replacement, signal evaluation, or prune), the job MUST become `completed` inside that transaction. Otherwise it becomes `completed` after the domain operation, which MUST be idempotent.
- **Failure.** A failed attempt MUST append its bounded error. With attempts left, the job becomes `retryable` and its next attempt is scheduled after `15 + 2^attempt` seconds plus up to 10% added random jitter. Otherwise it becomes `discarded` with `discarded_at`.
- **Bad arguments.** Malformed arguments or an unknown `args_version` MUST cancel the job without creating a domain audit, and MUST record the reason in the job's `errors`.

#### Scenario: The caller's transaction rolls back after an enqueue
- **WHEN** a business transaction enqueues a job and then throws before commit
- **THEN** no business row, job row, or execution trigger remains

#### Scenario: The process stops between commit and first fire
- **WHEN** an enqueue commits and the worker stops before the job's first attempt fires
- **THEN** the job runs exactly once after the worker restarts

#### Scenario: A job fires again after its business commit
- **WHEN** a handler's final business transaction has committed the job as `completed` and the same attempt fires again
- **THEN** the second fire finds a non-claimable state, exits as a duplicate, and the domain effect count stays 1

#### Scenario: An attempt runs past its timeout
- **WHEN** every attempt of a job runs longer than one hour
- **THEN** each attempt is cancelled and records its error, the job is retried after the `15 + 2^attempt` second backoff with jitter, and after its fifth attempt it is `discarded` with five recorded errors and no orphaned trigger

#### Scenario: Fifty enqueues race in one partition
- **WHEN** 50 enqueues of `catalog.refresh` with the same source kind run in parallel
- **THEN** exactly one job exists, and every other enqueue returns that job with the conflict flag set and its arguments unchanged

#### Scenario: Web and worker schedulers both exist
- **WHEN** the web process and one started worker share the job store and jobs are enqueued from web
- **THEN** the web process never executes a job, and the worker executes each trigger once

#### Scenario: A job arrives with an unknown argument version
- **WHEN** the worker claims a job whose arguments are malformed or whose `args_version` it does not know
- **THEN** the job becomes `cancelled` with the reason recorded in its `errors`, and no catalog, pricing, or signal audit is created

#### Scenario: A fire carries a stale attempt number
- **WHEN** an execution trigger fires for a job whose stored `attempt` is not one less than the trigger's expected attempt
- **THEN** the claim changes no row and the fire exits without a domain effect

### Requirement: Job Recovery, Schedules, And Retention
The system SHALL recover interrupted work, run the baseline schedules, and prune final execution history as follows:

- **Recovery rule.** A fire that the scheduler marks as recovering and that finds the job `executing` at the trigger's expected attempt MUST record the error `worker stopped during attempt N`, then retry or discard the job by the ordinary failure rules. A non-recovering fire that finds the job `executing` MUST exit quietly. A fire for a missing job MUST exit quietly. A recovering fire that finds a final state MUST do nothing.
- **Shutdown.** A graceful worker stop MUST interrupt the running attempt. The runner MUST tell the scheduler's shutdown cancellation apart from its own timeout: on shutdown it MUST write nothing and rethrow the cancellation, so the scheduler stores a recovery firing that runs as recovering on the next start. The worker's host shutdown timeout is 25 seconds, and Compose MUST give it a 30-second stop grace period.
- **Reconciler.** A hosted timer in the worker, not a scheduler job, MUST run at worker start and every minute, handling one job per transaction and locking the job row before it touches the scheduler:
  - for any `available`, `scheduled`, or `retryable` job, it MUST count every trigger and fired trigger for the job, including scheduler recovery triggers, and only when there is none create the deterministic trigger at the job's `scheduled_at`;
  - for an `executing` job whose stored `fire_instance_id` names no fired-trigger entry, or names one that belongs to a scheduler instance that is not checked in, it MUST wait a five-minute grace period counted from when it first observed that state, then record `worker stopped during attempt N` and retry or discard the job by the ordinary failure rules. An attempt whose fired entry is live MUST NOT be rescued, however long it runs. The grace period is tracked in the worker's memory and restarts with the worker.

  Automatic recovery, by either path, consumes an attempt and records the stopped attempt exactly once.
- **Schedules.** The worker MUST register these UTC cron schedules idempotently at start. Each fires a separate enqueue job, not the per-queue runner, which enqueues through the ordinary enqueue path so partition reuse applies:
  - `0 0 0 ? * SUN` enqueues `catalog.refresh` with `source_kind` `snapshot` and `force` false;
  - `0 0 0 * * ?` enqueues `catalog.signal`;
  - `0 0 0 * * ?` enqueues `catalog.pricing_refresh` with `force` false;
  - `0 30 0 * * ?` enqueues `operations.prune`.

  Every schedule MUST skip occurrences missed while no worker ran, with no catch-up, and fire its next occurrence normally. Only a fire late by more than the 60-second misfire threshold counts as missed, and a running job MUST NOT delay a schedule fire.
- **Retention.** The prune MUST delete `completed`, `cancelled`, and `discarded` jobs whose final timestamp (`completed_at`, `cancelled_at`, or `discarded_at`) is more than seven days old. Foreign keys MUST set the audit rows' job links (`job_id` on catalog-import and pricing-refresh audits, `snapshot_job_id` on signal evaluations) to null, and the catalog-import, pricing-refresh, and signal-evaluation audit rows MUST remain.

#### Scenario: The worker is killed after claiming a job
- **WHEN** the worker is killed after claiming an import attempt and before it commits
- **THEN** the previous catalog stays current, the attempt's `started` audit stays unfinished, either the scheduler's recovery or the reconciler's rescue records the stopped attempt exactly once, and the job runs once more

#### Scenario: The worker stops gracefully mid-attempt
- **WHEN** the worker is stopped gracefully while an attempt runs, and then starts again
- **THEN** the attempt is interrupted without writing any job or audit state, after the next start either recovery path records the stopped attempt exactly once, and the job runs once more

#### Scenario: A recovered attempt runs longer than five minutes
- **WHEN** a recovering fire claims a job and its attempt runs longer than five minutes with its fired-trigger entry live
- **THEN** the reconciler does not rescue it, and the attempt finishes under its own outcome

#### Scenario: The database connection drops after a claim
- **WHEN** an attempt loses its database connection after claiming the job, leaving it `executing` while its stored fired-trigger entry is absent or belongs to a scheduler instance that is not checked in
- **THEN** after the five-minute grace period the reconciler records the stopped attempt and retries or discards the job

#### Scenario: A stuck signal job would block the daily signal
- **WHEN** a `catalog.signal` job is stuck `executing` with no live attempt before the next daily signal fires
- **THEN** the reconciler rescues it, so the next daily signal enqueues into a free partition

#### Scenario: A job has lost its trigger
- **WHEN** an `available` job has no execution trigger and the reconciler runs
- **THEN** the reconciler recreates the trigger at the job's `scheduled_at` and the job runs exactly once

#### Scenario: The reconciler meets a recovery trigger
- **WHEN** the reconciler runs while a scheduler recovery trigger is pending for a job
- **THEN** it creates no second trigger, and the job runs once

#### Scenario: A stale scan discards a still-running attempt
- **WHEN** the console's stale scan discards a job whose attempt is still running, and that attempt later reaches its final write
- **THEN** the final write changes no row, the attempt's business transaction rolls back, and the job stays `discarded`

#### Scenario: A schedule fires while an operator job is queued
- **WHEN** the weekly snapshot schedule fires while an operator-submitted snapshot refresh is still incomplete
- **THEN** the schedule reuses the existing job and does not create a second one

#### Scenario: The runtime is stopped across three daily occurrences
- **WHEN** no worker runs across three daily schedule times and then starts
- **THEN** none of the missed occurrences fires, and the next daily occurrence fires at its normal time

#### Scenario: Final jobs pass the retention boundary
- **WHEN** the prune runs seven days and one second after a job's final timestamp
- **THEN** that job row is deleted, its linked audit row remains with a null job link, and a job exactly seven days old is kept

### Requirement: Pricing And Refresh Signal Execution
The system SHALL run pricing refresh and refresh-signal evaluation as follows.

- **Pricing readiness.** When catalog state is `not_ready`, or the pricing dataset cannot be fetched, the refresh MUST record a `failed` pricing audit. When catalog state is `absent` or `incompatible`, the refresh and the signal evaluation MUST instead refuse with no audit or evaluation row, as "Refuse catalog access on a shape version mismatch" requires.
- **Pricing skip.** An unforced refresh whose source matches the latest completed or skipped refresh MUST record a `skipped` audit.
- **Pricing update.** The refresh MUST read the dataset in chunks of 250 and load only prints that already exist. A print changes when any price differs under decimal comparison, any finish flag differs, or the merged payload differs under `jsonb` equality on any of the keys `prices`, `finishes`, `nonfoil`, `foil`, and `etched`. For each changed print, it updates the six price columns, the finish flags, the merged `prices`, `finishes`, `nonfoil`, `foil`, and `etched` payload keys, and `updated_at`. A rerun on unchanged prices updates nothing.
- **Pricing counts.** The audit reports matched, updated, and missing prints, where missing is the local print count minus matched.
- **Pricing transaction and lock.** The refresh is not one overall transaction. It MUST hold the catalog write lock for its whole run.
- **Pricing triggers.** Only the browser control and the daily schedule MAY enqueue pricing. An on-demand fire of that schedule through `jobs run-schedule daily-pricing` counts as the daily schedule: it runs the same schedule enqueue. Neither the REST API nor any other operator command enqueues it.
- **Signal baseline.** Signals compare against the latest completed snapshot, with the signal keys `bulk_metadata_updated` and `released_set_delta`. The released-set delta covers only well-formed sets that are already released.
- **Signal bounds.** Reasons MUST be bounded to 280 characters and errors to 500. An evaluation records at most 8 signal keys and at most 64 observed set codes, each uppercased.
- **Signal atomicity.** A `queue` decision MUST enqueue `catalog.refresh` with `source_kind` `snapshot` and `force` false in the same transaction as the evaluation row. A partition conflict MUST become a `reuse` decision linked to the existing job, whose arguments stay unchanged.
- **Bad evaluator output.** An evaluator that raises or returns an invalid result MUST produce a `failed` decision and enqueue nothing.

#### Scenario: Pricing runs against a catalog that is not ready
- **WHEN** a pricing job runs while no decisive completed catalog import exists
- **THEN** the system records a `failed` pricing audit and updates no print

#### Scenario: Pricing reruns on unchanged prices
- **WHEN** a forced pricing refresh runs with prices and finishes identical to the stored values
- **THEN** it reports the matched prints, updates zero prints, and leaves every `updated_at` unchanged

#### Scenario: Only a merged payload key changes
- **WHEN** a pricing refresh reads a print whose prices and finish flags are unchanged but whose `prices` payload object differs from the stored one
- **THEN** the print counts as updated, and its merged payload keys and `updated_at` are written

#### Scenario: Pricing triggers are enumerated
- **WHEN** the application's public REST operations and operator commands are enumerated
- **THEN** none of them enqueues pricing except `jobs run-schedule daily-pricing`, which fires the daily schedule, and pricing jobs come only from the console control or the daily schedule

#### Scenario: A queue decision meets incomplete snapshot work
- **WHEN** a signal evaluation decides to queue while a snapshot refresh with `force` true is incomplete
- **THEN** the evaluation row records `reuse` linked to that job in the same transaction, and the job's `force` argument stays true

#### Scenario: The signal evaluator raises
- **WHEN** the signal evaluator raises an exception
- **THEN** the system records a `failed` decision with an error of at most 500 characters and enqueues no snapshot job

### Requirement: Operator Console And Recovery
The system SHALL serve the operator console through these session-authenticated routes. Each route requires the internal-administrator policy, which reads the current persisted user on every request. Unsafe methods follow the antiforgery and expected-user rules of the browser session. Request and response members are camelCase; the browser job summary carries the same data as the public job summary.

- `POST /app-api/admin/operations/console` runs the best-effort stale scan, then returns the console sections.
- `GET /app-api/admin/operations/jobs/{id}` returns a `catalog.refresh` or `catalog.pricing_refresh` job with its audit outcome. Any other kind, or a missing id, returns `404` Problem Details of type `urn:grimoire:problem:job-not-found`.
- `POST /app-api/admin/catalog/mtg/import` accepts `source`, `force`, `fromFile`, and `setsFromFile`, and enqueues a snapshot, seed, or local import with the same normalization and validation as the REST import. On failure it returns `400` in the application's validation Problem Details status and shape (type `urn:grimoire:problem:validation`), with field messages under the camelCase keys `sourceKind`, `fromFile`, and `setsFromFile`.
- `POST /app-api/admin/catalog/mtg/pricing-refresh` enqueues pricing. It returns `409` Problem Details of type `urn:grimoire:problem:catalog-not-ready` when the catalog is not ready.
- `POST /app-api/admin/operations/jobs/{id}/retry` and `POST /app-api/admin/operations/jobs/{id}/cancel` return `200` with the job summary; `409` Problem Details of type `urn:grimoire:problem:job-ineligible`, with an extension member `job` holding the current summary, when the job is ineligible; or `404` of type `urn:grimoire:problem:job-not-found` when it is missing or is not a `catalog.refresh` or `catalog.pricing_refresh` job.

**Sections.** The console MUST return:

- refresh health per domain: freshness, latest success, source timestamp, open failure count, the latest two failures, and queue counts;
- card data: snapshot freshness, the latest snapshot job, eight recent jobs, the snapshot, seed, and local-import controls, and eight rows of smart-signal evidence;
- pricing: freshness, the ready gate, the enqueue control, the schedule label, the latest attempt, and eight recent jobs with retry and cancel.

Each section MUST load independently, and a failing source MUST render its own degraded state. Smart-signal evidence that does not load within 250 ms MUST render as degraded. Until the analytics capability provides them, product-access controls, usage summaries, and analytics-snapshot diagnostics MUST be absent rather than shown as empty or zero.

**Stale scan.** The scan keeps the baseline's best-effort behavior. It discards `catalog.refresh` and `catalog.pricing_refresh` jobs that have been `executing` for more than two hours, appends a stale diagnostic, and fails any linked `started` audit. It does not re-check eligibility transactionally.

**Recovery.** Retry and cancel MUST apply only to `catalog.refresh` and `catalog.pricing_refresh` jobs and MUST treat any other kind as missing. They MUST lock the job row before touching the scheduler, re-check eligibility, and log the actor and outcome. A missing or ineligible job MUST change nothing.

- **Retry** applies to `retryable` or `discarded` jobs. The job becomes `available` with `max_attempts` set to the larger of `max_attempts` and `attempt + 1`, its discarded state cleared, and the trigger `job-{id}-{attempt+1}` created or replaced to fire now, so a pending backoff trigger never runs beside it.
- **Cancel** applies to `available` or `scheduled` jobs. The job becomes `cancelled` with `cancelled_at`, and its trigger is removed in the same transaction.

#### Scenario: An administrator opens the console
- **WHEN** an internal administrator posts to `/app-api/admin/operations/console`
- **THEN** the application runs the stale scan and returns refresh health, card-data, and pricing sections with no product-access, usage, or analytics-snapshot section

#### Scenario: Signal evidence is slow
- **WHEN** smart-signal evidence takes longer than 250 ms to load while the other sources respond
- **THEN** the card-data signal evidence renders as degraded and the other sections render normally

#### Scenario: An administrator is demoted while the console is open
- **WHEN** a user loses internal-administrator status and then sends a retry or cancel request from an already-loaded console
- **THEN** the application denies the request and changes no job

#### Scenario: An administrator queues pricing before the catalog is ready
- **WHEN** an internal administrator posts to `/app-api/admin/catalog/mtg/pricing-refresh` while the catalog is not ready
- **THEN** the application returns `409` Problem Details of type `urn:grimoire:problem:catalog-not-ready` and creates no job

#### Scenario: An administrator submits an invalid browser import
- **WHEN** an internal administrator posts `{"source": "seed", "fromFile": "/imports/cards.json"}` to `/app-api/admin/catalog/mtg/import`
- **THEN** the application returns `400` validation Problem Details with a message array under `errors.fromFile` and enqueues nothing

#### Scenario: An administrator requests the detail of a non-catalog job
- **WHEN** an internal administrator requests `/app-api/admin/operations/jobs/{id}` for a `catalog.signal` or `operations.prune` job, or for a missing id
- **THEN** the application returns `404` Problem Details of type `urn:grimoire:problem:job-not-found`

#### Scenario: An administrator retries or cancels a non-catalog job
- **WHEN** an internal administrator posts retry or cancel for a `catalog.signal` or `operations.prune` job
- **THEN** the application returns `404` Problem Details of type `urn:grimoire:problem:job-not-found` and the job is unchanged

#### Scenario: An administrator retries a discarded job that used every attempt
- **WHEN** an administrator retries a job that is `discarded` after five of five attempts
- **THEN** the job becomes `available` with `max_attempts` 6, its discarded state is cleared, a trigger is scheduled for now, and the actor and success are logged

#### Scenario: An administrator retries a job waiting on its backoff
- **WHEN** an administrator retries a `retryable` job whose backoff trigger is still pending
- **THEN** that trigger is replaced by one that fires now, and the job runs exactly once

#### Scenario: A retry and a cancel race
- **WHEN** a retry and a cancel, or two cancels, target the same job concurrently
- **THEN** the row lock serializes them, at most one action changes the job, and the other returns `409` Problem Details of type `urn:grimoire:problem:job-ineligible` whose `job` member holds the current summary, without mutating it

### Requirement: Operator Job Commands
The system SHALL provide these operator commands, run locally through `pnpm catalog:sync …` and `pnpm jobs …`:

- **`catalog-sync`** accepts `--force`, `--from-file`, and `--sets-from-file`, validates them with the same rules as the other operator seams, and enqueues a snapshot `catalog.refresh` through the web role. It then prints the job summary, including any partition conflict. It MUST NOT execute the import. It exits `0` after an enqueue or reuse and `2` on a validation failure.
- **`jobs list`** accepts `--queue` and `--state` and prints recent jobs of every kind, newest first, bounded to 50.
- **`jobs retry <id>`** and **`jobs cancel <id>`** apply the console's retry and cancel recovery with the actor `cli`, to `catalog.refresh` and `catalog.pricing_refresh` jobs only. They exit `0` on success and `2` when the job is ineligible, missing, or of any other kind, changing nothing.

#### Scenario: An operator synchronizes the catalog from the command line
- **WHEN** an operator runs `catalog-sync` with valid arguments while no snapshot refresh is incomplete
- **THEN** the command persists a `catalog.refresh` job with `source_kind` `snapshot`, prints its summary, exits `0`, and leaves the import to the worker

#### Scenario: An operator passes an unconfined file to catalog-sync
- **WHEN** an operator runs `catalog-sync --from-file` with a path outside the configured import directory
- **THEN** the command reports the field error, enqueues nothing, and exits `2`

#### Scenario: An operator cancels a running job from the command line
- **WHEN** an operator runs `jobs cancel <id>` for an `executing` job
- **THEN** the job is unchanged, the command reports its current state, logs the denied action with actor `cli`, and exits `2`

#### Scenario: An operator retries a non-catalog job from the command line
- **WHEN** an operator runs `jobs retry <id>` for an `operations.prune` or `catalog.signal` job
- **THEN** the command reports the job as not found, changes nothing, and exits `2`, while `jobs list` still shows that job
