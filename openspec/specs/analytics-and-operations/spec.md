# analytics-and-operations Specification

## Purpose
TBD - created by archiving change baseline-grimoire-current-capabilities. Update Purpose after archive.
## Requirements
### Requirement: Tier-Derived Analytics Entitlement
The system SHALL derive access to personal collection analytics from the canonical user's persisted product tier. The `premium` tier SHALL grant the analytics capability, the `free` tier SHALL NOT grant it, and any superseded compatibility flag SHALL NOT override the tier. Internal-administrator access and analytics access MUST remain independent: an administrator is not implicitly entitled to analytics, and an entitled user need not be an administrator.

#### Scenario: Premium user opens personal analytics
- **WHEN** an authenticated user whose persisted product tier is `premium` opens the analytics experience
- **THEN** the system allows the user to view analytics derived only from that user's collection and snapshots

#### Scenario: Free user attempts direct analytics access
- **WHEN** an authenticated user whose persisted product tier is `free` attempts to open analytics directly
- **THEN** the system denies the analytics capability, returns the user to the collection experience with an explanatory outcome, and does not expose analytics content

#### Scenario: Administrator and analytics entitlement differ
- **WHEN** a free internal administrator or a premium non-administrator is authorized
- **THEN** the administrator role controls operator surfaces while the product tier independently controls analytics access

#### Scenario: Operator changes analytics entitlement
- **WHEN** an internal administrator changes an existing user's product tier, or the recovery command grants analytics access by normalized email
- **THEN** the system persists the tier change, derives analytics access from the new tier, and treats an already-premium grant as idempotent

#### Scenario: Entitlement target or tier is invalid
- **WHEN** an operator supplies a missing user, blank or unknown email, or unsupported product tier
- **THEN** the system reports the applicable validation or not-found outcome and leaves existing product access unchanged

### Requirement: Durable Daily Collection Value Snapshots
The system SHALL persist owner-scoped daily collection-value snapshots independently of whether the owner can currently view premium analytics. It MUST keep at most one snapshot header per user and UTC calendar date, and each successful capture MUST atomically store the header and a complete replacement set of position rows derived from that user's grouped collection. The snapshot SHALL retain its capture source, total USD value, total copies, unique groups, priced-group count, missing-finish count, missing-price count, and each position's stable identity, copy count, valuation status, unit price, and estimated value.

#### Scenario: First capture for a user and date succeeds
- **WHEN** the system captures a user's collection for a date with no existing snapshot
- **THEN** it creates one snapshot and all corresponding position rows in one transaction and reports the outcome as captured

#### Scenario: Same-day capture runs again
- **WHEN** a snapshot already exists for the user and date and another capture succeeds
- **THEN** the system refreshes that same snapshot row, replaces its position rows with the current grouped collection, preserves the one-row-per-user-per-date invariant, and reports the outcome as deduplicated

#### Scenario: Collection mutation refreshes today's snapshot
- **WHEN** a user successfully creates, updates, or deletes owned collection copies
- **THEN** the system attempts a current-day snapshot after the collection mutation with the corresponding create, update, or delete capture source, regardless of the user's analytics entitlement

#### Scenario: Post-mutation snapshot capture fails
- **WHEN** a collection mutation has succeeded but its subsequent snapshot capture fails
- **THEN** the collection mutation remains committed, the snapshot failure is emitted to diagnostics, and the system does not claim that the current-day snapshot was refreshed

#### Scenario: Analytics load finds no current-day snapshot
- **WHEN** an entitled user opens analytics and no snapshot exists for the current date
- **THEN** the system attempts an analytics-page capture before loading the dashboard and redirects back to the collection with an error if that capture or subsequent analytics query fails

#### Scenario: Analytics load finds an existing current-day snapshot
- **WHEN** an entitled user opens analytics and a current-day snapshot already exists
- **THEN** the system reads the persisted snapshot without creating a duplicate or promising a second reconciliation capture

### Requirement: Owner-Scoped Snapshot Analytics
The system SHALL compute personal analytics only from the authenticated owner's persisted snapshots and positions. The current dashboard MUST bound history to the 30 most recent daily snapshots, compare current priced positions with the prior daily snapshot by stable position identity, rank at most five positive movers and five negative movers, and show at most five current priced positions by share of total value. It MUST preserve zero-value and missing-price history without inventing prices or ranking unpriced positions.

#### Scenario: Two valued snapshots are available
- **WHEN** an entitled owner has at least two daily snapshots containing priced positions
- **THEN** the dashboard shows chronological value history, current-position gains and losses against the prior snapshot, and concentration shares based on the latest priced total

#### Scenario: Position identity survives representative-copy changes
- **WHEN** the representative physical-copy identifier changes but the position's catalog or manual identity, finish, condition, notes, and other grouping fields remain equivalent
- **THEN** the system matches the positions across snapshots by the stable position key rather than treating the replacement copy identifier as a new holding

#### Scenario: History has fewer than two snapshots
- **WHEN** the owner has no prior daily snapshot
- **THEN** the dashboard reports that a comparison window is not yet available and does not present a first snapshot as a visible mover or loser

#### Scenario: Latest snapshot contains unpriced positions
- **WHEN** positions are missing a usable finish price or price value
- **THEN** the snapshot retains their copies and missing-valuation status, excludes them from movement and concentration rankings, and presents stable zero-value or missing-pricing states

#### Scenario: Another user has snapshots
- **WHEN** an authenticated owner loads history, movement, or concentration data while other users also have persisted snapshots
- **THEN** the analytics result contains only snapshots and positions owned by the authenticated user

### Requirement: Durable Product-Usage Evidence
The system SHALL persist owner-associated product events from the bounded implemented vocabulary of add-context selection, pack-set selection, collection-card creation, repeat maintenance, and value-surface engagement. Each accepted event MUST use a known event and surface, normalize device, acquisition, value-intent, and metadata values, and emit a non-payload telemetry notification after persistence. Product-event records and analytics snapshots SHALL remain durable business evidence until explicitly removed with their owning user rather than being governed by execution-job retention.

#### Scenario: Implemented product interaction is recorded
- **WHEN** an authenticated user performs an instrumented collection or value-surface interaction with valid event attributes
- **THEN** the system persists the normalized event for that user and emits a recorded-event notification containing normalized categorical metadata

#### Scenario: Unknown product event is submitted
- **WHEN** an event name or required event shape is not part of the implemented event vocabulary
- **THEN** the system rejects the event, logs the recording failure, and does not persist an invented event category

#### Scenario: Operator requests the current usage projection
- **WHEN** an internal administrator loads operator usage visibility
- **THEN** the system reports seven-day event and snapshot counts, distinct active-user counts, latest activity times, and a bounded recent activity list assembled from persisted product events and analytics snapshots

#### Scenario: One usage source fails
- **WHEN** either product-event aggregation or analytics-snapshot aggregation fails while the other remains readable
- **THEN** the operator view marks the failed source as degraded, logs the failure, and continues to show the independently available source without representing the missing source as trustworthy zero activity

### Requirement: Audit-Backed Catalog And Pricing Freshness
The system SHALL calculate catalog and pricing freshness at read time from durable domain audit rows rather than from retained execution jobs. Snapshot-catalog freshness SHALL use the latest completed snapshot import, use the current seven-day stale window, and ignore seed, failed, started, and skipped imports as freshness baselines. Pricing freshness SHALL use the latest completed or skipped pricing refresh and the current 24-hour stale window. A value exactly at its stale boundary SHALL remain fresh; it SHALL become stale only after the boundary has passed.

#### Scenario: Recent completed snapshot import exists
- **WHEN** the latest completed snapshot import finished no more than seven days ago
- **THEN** catalog snapshot freshness is fresh and includes the retained import provenance, source timestamps, catalog counts, and warning summary

#### Scenario: Only seed, failed, started, or skipped snapshot rows exist
- **WHEN** no completed snapshot import is available even though other catalog audit rows exist
- **THEN** catalog snapshot freshness is missing and does not treat those other outcomes as a successful snapshot baseline

#### Scenario: Successful pricing check is current
- **WHEN** the latest completed or skipped pricing refresh finished no more than 24 hours ago
- **THEN** pricing freshness is fresh and identifies that refresh, its outcome, source timestamp, stale boundary, and configured window

#### Scenario: Later pricing attempt failed
- **WHEN** a failed pricing attempt is newer than the latest completed or skipped pricing refresh
- **THEN** freshness continues to use the latest successful or skipped refresh while operator diagnostics separately expose the newer failure

#### Scenario: Freshness boundary passes
- **WHEN** the current time advances from exactly the stale boundary to any later instant
- **THEN** the applicable catalog or pricing freshness changes from fresh to stale

### Requirement: Full-Catalog Refresh Across Every Operator Seam
The system SHALL expose the same validated MTG full-catalog snapshot operation through the current internal-admin browser control, privileged automation endpoint, operator command, weekly schedule, and smart-signal dispatch path. Browser, automation, and operator-command submissions MUST persist accepted work before reporting it queued and MUST NOT execute the import inline. The operation SHALL distinguish snapshot refreshes from committed-seed refreshes, validate source and server-local file inputs before enqueue, and preserve the exact arguments of reused incomplete work.

#### Scenario: Operator queues a snapshot refresh
- **WHEN** an authorized operator uses the browser, privileged automation, or catalog synchronization command with valid snapshot inputs
- **THEN** the system persists snapshot refresh work, reports its job identity and queued or reused state, and defers catalog mutation to background execution

#### Scenario: Weekly catalog schedule fires
- **WHEN** the current local scheduler evaluates the configured weekly catalog entry
- **THEN** it requests the same plain snapshot refresh operation used by the other operator seams

#### Scenario: Incomplete catalog work already exists
- **WHEN** another catalog refresh with the same source kind is queued, scheduled, or running
- **THEN** the system reuses the existing incomplete job, reports the conflict/reuse outcome, and does not rewrite that job's force or file arguments

#### Scenario: Snapshot source is invalid
- **WHEN** a submission names an unsupported source, a blank or missing file, or a server-local file path that does not exist
- **THEN** the system rejects the submission before enqueueing work and returns field-level validation where the seam supports it

### Requirement: Auditable Catalog And Pricing Operations
The system SHALL retain catalog-import and pricing-refresh business audit rows separately from background execution history. Catalog audits MUST distinguish started, completed, failed, and skipped outcomes and retain available source provenance, selection, timestamps, counts, warnings, errors, and an optional execution-job link. Pricing audits MUST distinguish the same outcome family and retain available source provenance, timestamps, matched, updated, and missing-print counts, errors, and an optional execution-job link. This capability owns the durable operational outcome and diagnostic record; catalog selection, normalization, replacement, and bootstrap semantics belong to the catalog capability.

#### Scenario: Catalog operation completes
- **WHEN** a catalog refresh reports a completed domain result
- **THEN** the system marks its audit completed with the available source, selection, lifecycle, count, skip, warning, and execution-link evidence

#### Scenario: Transactional catalog processing fails after audit start
- **WHEN** catalog decoding, normalization, or persistence returns a failure from the transactional import after source preparation has completed
- **THEN** the system marks the started audit failed with its finished time and error summary without redefining the catalog capability's mutation semantics

#### Scenario: Catalog source preparation fails after audit start
- **WHEN** a catalog audit has started but bulk download, cache preparation, or set-source preparation raises before transactional import begins
- **THEN** execution history records the worker failure or retry while the catalog audit may remain started without a finished time or error summary, and diagnostics MUST NOT represent that audit as finalized

#### Scenario: Catalog operation is skipped
- **WHEN** a catalog refresh reports that no domain refresh was required
- **THEN** the system records a finished skipped import with the applicable source and lifecycle evidence

#### Scenario: Pricing refresh runs against a ready catalog
- **WHEN** pricing work receives a valid dataset after a completed catalog import exists
- **THEN** the system updates matching local print pricing and finish-availability inputs and records a completed audit with matched, changed, and locally missing print counts

#### Scenario: Pricing refresh is unchanged
- **WHEN** an unforced remote pricing dataset matches the latest completed or skipped pricing provenance
- **THEN** the system records a finished skipped pricing audit and treats that check as a successful freshness outcome

#### Scenario: Work fails before domain audit creation
- **WHEN** job arguments are malformed or source acquisition fails before a catalog audit can start
- **THEN** execution diagnostics record the cancellation or failure, and the system does not invent a completed or failed domain audit that was never started

### Requirement: Conservative Catalog Refresh Signals
The system SHALL evaluate a bounded, fail-closed set of catalog-refresh signals each day. It MUST compare Scryfall `default_cards` download identity, source update time, and size against the latest comparable completed snapshot baseline, and MUST compare already-released set metadata against the current local set state. It SHALL ignore unreleased-set differences. Every evaluation MUST persist a bounded decision of `queue`, `reuse`, `skip`, or `failed` with reason, observed metadata, signal keys, optional error, and an optional snapshot-job link.

#### Scenario: Bulk metadata or released-set state changes
- **WHEN** a comparable snapshot baseline exists and either the `default_cards` metadata changes or already-released set metadata differs from local state
- **THEN** the system atomically persists a `queue` decision with the applicable signal keys and a newly queued plain snapshot job, or a `reuse` decision linked to an existing incomplete snapshot job

#### Scenario: Existing snapshot work has custom arguments
- **WHEN** a queue-worthy evaluation encounters an incomplete snapshot job that was submitted with force or server-local file arguments
- **THEN** the evaluation links to and reuses that job without replacing its existing arguments

#### Scenario: No comparable baseline exists
- **WHEN** no successful snapshot baseline exists or its required comparison metadata is incomplete
- **THEN** the system persists a `skip` decision with no snapshot job and does not infer that a refresh is required

#### Scenario: Upstream signal data is unavailable or malformed
- **WHEN** bulk or set metadata cannot be fetched, parsed, or normalized into a valid bounded evaluation
- **THEN** the system persists a `failed` decision with bounded diagnostic detail, links no snapshot job, and does not enqueue refresh work

#### Scenario: Only unreleased sets differ
- **WHEN** remote set differences apply only to sets whose release date is in the future
- **THEN** the system excludes those differences from the released-set signal and does not queue work on that basis

### Requirement: Persistent Work With Prunable Execution History
The system SHALL persist accepted catalog, pricing, and signal work as background jobs with explicit queue state, attempt state, timestamps, and errors before execution. Incomplete-work uniqueness MUST remain scoped to the configured partitions: catalog refreshes by source kind, pricing refreshes by server-local source-file input with default remote work sharing one empty-input partition, and signal evaluations as one global signal-work partition. Distinct partitions and worker queues MAY coexist. The current local scheduler SHALL request a snapshot catalog refresh weekly, a catalog signal evaluation daily, and a pricing refresh daily while the application runtime is running. Final execution-job rows SHALL be prunable after seven days; catalog-import, pricing-refresh, and signal-evaluation audit rows MUST remain independently durable, and their optional job links MAY become absent when execution history is pruned. These cadences, partitions, and persistence semantics SHALL NOT be represented as a global single-writer, hosted availability, external scheduler, exactly-once, continuous realtime, or performance guarantee.

#### Scenario: Accepted background work has not run yet
- **WHEN** an operator submission or schedule successfully creates work
- **THEN** the persisted job exposes an available or scheduled state and no domain mutation is implied until a worker executes it

#### Scenario: Duplicate work targets the same uniqueness partition
- **WHEN** incomplete catalog work has the same source kind, incomplete pricing work has the same source-file input, or another incomplete signal-evaluation job already exists
- **THEN** the applicable worker reports or reuses the existing job within that partition instead of creating a duplicate there

#### Scenario: Work targets distinct partitions or queues
- **WHEN** catalog seed and snapshot work, pricing work for different source-file inputs, or work assigned to different catalog, pricing, and signal queues is submitted concurrently
- **THEN** those jobs may coexist as distinct persisted work, and partitioned uniqueness does not collapse them into one global operation

#### Scenario: Worker reports a recoverable failure
- **WHEN** valid catalog or pricing work fails after its domain path has finalized a started audit and automatic attempts remain
- **THEN** the job exposes a retryable state and error history while that finalized domain audit exposes its failed outcome; source-preparation failure before transactional import retains the separate unfinished-audit boundary above

#### Scenario: Final execution history exceeds retention
- **WHEN** completed, cancelled, or discarded execution rows pass the configured seven-day retention boundary and pruning runs
- **THEN** those job rows may disappear, retained business audit rows remain, and nullable execution links no longer imply that the business outcome was deleted

#### Scenario: Application runtime is not running
- **WHEN** the single current local application runtime is stopped at a scheduled time
- **THEN** no external or highly available scheduler is promised to create that occurrence merely because a cron expression exists

#### Scenario: Operator view remains open after background state changes
- **WHEN** job, freshness, or usage state changes after an analytics or operator view has loaded without a navigation or user action
- **THEN** the current capability makes no continuous push-update promise; subsequent loads and operator actions re-read persisted state

### Requirement: Internal-Admin Diagnostics And Recovery
The system SHALL restrict operational diagnostics and recovery controls to authenticated internal administrators. The operator experience MUST derive point-in-time domain summaries from persisted freshness, retained jobs, durable audits, and usage evidence; expose bounded recent catalog, pricing, signal, failure, and activity results; and show explicit degraded states when a source cannot be trusted. Administrator-requested retry and cancel actions MUST re-check current job state transactionally and MUST fail closed if the job disappeared or changed eligibility. The ordinary stale-job scan SHALL retain its current best-effort discard behavior and SHALL NOT be represented as transactionally rechecking stale eligibility after candidate selection.

#### Scenario: Internal administrator opens the operator console
- **WHEN** an authenticated internal administrator opens the operator experience
- **THEN** the system shows separate card-data and pricing freshness, latest success, active queue counts, open failures, recent job and signal outcomes, product access controls, and bounded usage summaries

#### Scenario: Non-admin requests an operator surface
- **WHEN** an anonymous or authenticated non-admin user requests the operator console or a job-detail view
- **THEN** the system redirects to the appropriate login or signed-in destination and exposes no operational controls or job details

#### Scenario: Executing refresh is stale on console load
- **WHEN** catalog or pricing work has remained executing for more than the current two-hour timeout when the operator console loads
- **THEN** the system marks the job discarded, appends a stale diagnostic, marks any linked started audit failed with the same outcome, and shows the discarded state to the administrator

#### Scenario: Stale-job selection races with another transition
- **WHEN** a selected stale candidate changes state after the scan reads it but before the discard update completes
- **THEN** the current capability provides no guaranteed eligibility re-check for that stale-discard path, so concurrency safety for the race is not part of the current capability

#### Scenario: Administrator retries eligible work
- **WHEN** an administrator retries a retained catalog or pricing job currently in retryable or discarded state
- **THEN** the system requeues that same job as available, permits a further attempt, clears discarded completion state, logs the actor and success, and refreshes the operator summaries

#### Scenario: Administrator cancels eligible work
- **WHEN** an administrator cancels a retained catalog or pricing job currently in available or scheduled state
- **THEN** the system marks it cancelled before execution, records the cancellation time, logs the actor and success, and refreshes the operator summaries

#### Scenario: Retry or cancel races with another state change
- **WHEN** a retry or cancel request targets a job that is missing or no longer in an eligible state at the transactional re-check
- **THEN** the system performs no recovery mutation, reports the current or missing outcome, logs the denied action, and refreshes diagnostics from persisted state

#### Scenario: Diagnostic source fails
- **WHEN** freshness, job, smart-signal, product-event, or analytics-snapshot data cannot be loaded reliably
- **THEN** the affected operator section displays an explicit error or degraded state and directs the operator to retry or inspect logs rather than presenting unavailable evidence as healthy

### Requirement: Durable Job Record And Execution
The system SHALL persist every accepted catalog, pricing, signal, retention, and analytics-snapshot job as a row in `grimoire_operations.jobs`, the job that operators see. Its integer `id` MUST be the job identity that job summaries report. The row MUST record:

- `kind` and `queue`: `catalog.refresh` on `catalog_refresh`, `catalog.pricing_refresh` on `pricing_refresh`, `catalog.signal` on `catalog_signal`, `operations.prune` on `operations`, or `analytics.snapshot_capture` on `analytics`;
- `args` with an integer `args_version`;
- `state`: one of `available`, `scheduled`, `executing`, `retryable`, `completed`, `discarded`, or `cancelled`, where `scheduled` is produced only for a job inserted with a future `scheduled_at` and a retry uses `retryable` with a future `scheduled_at`;
- `attempt` and `max_attempts`, where `max_attempts` starts at 5;
- a nullable `unique_key` partition;
- `errors`, an array of `{attempt, at, error}` entries, each error bounded to 2,000 characters;
- UTC `inserted_at`, `scheduled_at`, `attempted_at`, `completed_at`, `cancelled_at`, and `discarded_at`, the nullable worker instance `attempted_by`, and the nullable `fire_instance_id` of the scheduler fire that claimed the current attempt.

**Partitions.** At most one job in `available`, `scheduled`, `executing`, or `retryable` MAY exist per queue and `unique_key`. The key is the normalized source kind on `catalog_refresh`, the confined `from_file` path or the empty string for remote work on `pricing_refresh`, `global` on `catalog_signal`, `global` on `operations`, and `{user_id}:{snapshot_date}` on `analytics`. An enqueue that meets an existing incomplete job in its partition MUST return that job unchanged with a conflict flag, and MUST NOT rewrite its arguments.

**Atomic enqueue.** An enqueue MUST run on the caller's open database transaction at `READ COMMITTED`. The caller's business writes, the job row, and the new job's first execution trigger MUST commit or roll back together. A conflict schedules no trigger. The insert's conflict target MUST repeat the partial unique index's state predicate. When the insert returns no row, the enqueue selects the existing incomplete job, repeating insert-then-select until one returns a row, for at most three rounds before it fails.

**Execution.** Only the `worker` runtime mode SHALL execute jobs. The web process MAY schedule triggers inside enlisted transactions but MUST NOT start execution. Exactly one worker is supported, and each queue runs one job at a time. Every execution trigger MUST carry the job id and the attempt number it expects to run.

- **Claim.** An attempt MUST move the job to `executing`, increment `attempt`, and record `attempted_at`, `attempted_by`, and the claiming fire's scheduler fire instance id as `fire_instance_id`, but only from `available`, `scheduled`, or `retryable`, and only when the stored `attempt` is one less than the trigger's expected attempt. A fire whose claim changes no row MUST exit without a domain effect, except as the recovery rules specify.
- **Guarded final writes.** Every final state write MUST require the job to be `executing` at the trigger's attempt. When it changes no row, the handler's business transaction MUST roll back. A standalone final state write, outside a handler's business transaction, MUST retry transient database errors a bounded number of times. A transient error inside a handler's business transaction is an ordinary attempt failure.
- **Timeout.** Each attempt MUST be cancelled cooperatively after one hour, and that timeout MUST record an ordinary attempt failure. Every database command and HTTP call in a handler MUST have its own timeout and honour the cancellation.
- **Success.** When the handler has a final business transaction (import replacement, signal evaluation, prune, or snapshot capture), the job MUST become `completed` inside that transaction. Otherwise it becomes `completed` after the domain operation, which MUST be idempotent.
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

#### Scenario: Two snapshot retries for one owner and day
- **WHEN** two inline captures for the same owner fail on the same UTC day and each enqueues `analytics.snapshot_capture`
- **THEN** one incomplete job exists in the `analytics` partition `{user_id}:{snapshot_date}`, and the second enqueue returns it with the conflict flag set and its arguments unchanged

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

Each section MUST load independently, and a failing source MUST render its own degraded state. Smart-signal evidence that does not load within 250 ms MUST render as degraded. The console response MUST NOT carry product-access controls, usage summaries, or analytics-snapshot diagnostics. Those are served by their own routes, as the "Product Access Administration" and "Usage And Analytics-Snapshot Diagnostics" requirements specify, so each loads and degrades independently of the console response.

**Stale scan.** The scan is best-effort. It discards `catalog.refresh` and `catalog.pricing_refresh` jobs that have been `executing` for more than two hours, appends a stale diagnostic, and fails any linked `started` audit. It does not re-check eligibility transactionally.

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

### Requirement: Snapshot Capture After Collection Changes

After every committed collection create, update, or delete, the analytics feature SHALL capture the owner's snapshot for the current UTC date, synchronously and whatever the owner's tier, with capture source `collection_create`, `collection_update`, or `collection_delete`. A dashboard load SHALL capture with source `analytics_page` (see "Analytics Dashboard Contract").

- **Serialization:** every capture of one owner MUST take a per-owner transaction-scoped advisory lock before reading the collection, and MUST read the owner's grouped collection only after the lock is held, so that the last capture to commit reflects a collection state no older than any earlier capture's. Captures of different owners MUST NOT block each other.
- **One read:** the header aggregates (total value, total copies, unique cards, priced groups, missing-finish groups, and missing-price groups) MUST be computed from the same grouped read as the positions.
- **Upsert:** the header MUST be inserted or updated on the owner and snapshot date. Only a header the capture inserted reports outcome `captured`; an existing header reports `deduplicated`, keeps its identifier and insertion time, and takes the new capture source and aggregates. Every capture MUST set the header's update time to the capture time, even when no value changed, so the update time is the last time prices were applied.
- **Positions:** the snapshot's previous positions MUST be replaced by one position per stable position key, carrying the group's game, name, set code, collector number, catalog print, finish, condition, notes, copy count, valuation status (`missing_price` when absent), unit price, and estimated value. When two groups yield the same key, the capture MUST store one position for that key whose copy count and estimated value are the sums of the groups' values, and whose other fields are those of the first such group in the reader's order. A capture MUST succeed for any number of groups.
- **Position key:** the key SHALL be the lowercase hexadecimal SHA-256 of the UTF-8 text formed by joining, with U+0000, the values `v1`, the catalog print identifier or `manual`, game, name, set code, collector number, notes, finish, and condition, each absent value as the empty string and each value trimmed of leading and trailing Unicode whitespace.
- **Atomicity:** a capture MUST commit the header and its complete position set together or change nothing.
- **Unavailable collection:** when the collection reader answers unavailable, the capture MUST fail and write nothing; it MUST NOT record an empty snapshot.
- **Unavailable analytics:** when the analytics shape gate fails, the post-mutation capture MUST be skipped and logged, and the mutation response MUST be unaffected.
- **Failure isolation:** a capture failure MUST NOT undo or fail the committed collection mutation, and MUST NOT be reported as a successful refresh.

#### Scenario: Capture after a collection create

- **WHEN** an owner with no snapshot today creates a collection card
- **THEN** one header for today exists with source `collection_create`, outcome `captured`, aggregates matching the owner's grouped collection, and one position per group

#### Scenario: Refresh today's snapshot after a later update

- **WHEN** the same owner updates a card later the same UTC day
- **THEN** the same header row now has source `collection_update`, outcome `deduplicated`, unchanged identifier and insertion time, a later update time, and positions matching the updated collection

#### Scenario: Recapture an unchanged collection

- **WHEN** a capture runs later the same UTC day for an owner whose collection and prices have not changed
- **THEN** the header reports `deduplicated` with unchanged aggregates and a later update time

#### Scenario: Serialize concurrent captures of one owner

- **WHEN** two mutations by one owner commit in order and their captures run concurrently
- **THEN** after both captures commit, today's snapshot matches the collection after the second mutation

#### Scenario: Fail partway through a capture

- **WHEN** a capture fails after its header upsert and before its positions are written
- **THEN** today's header and positions are exactly as they were before that capture began

#### Scenario: Capture while the collection is unavailable

- **WHEN** a capture runs while the collection reader answers unavailable
- **THEN** no header or position is written and the capture is logged as failed at stage `collection-unavailable`

#### Scenario: Capture a large collection

- **WHEN** an owner's collection has 5,000 groups
- **THEN** the capture stores 5,000 positions in one committed snapshot

#### Scenario: Key a manual group

- **WHEN** a group has no catalog print, game `mtg`, name `  Lightning Bolt `, and absent set code, collector number, and notes
- **THEN** its position key is the SHA-256 of `v1`, `manual`, `mtg`, `Lightning Bolt`, three empty strings, finish, and condition joined by U+0000, matching the committed position-key vectors

#### Scenario: Merge two groups that share a key

- **WHEN** an owner holds two groups whose fields differ only by whitespace that the key trims, with 2 and 3 copies valued at 4.00 and 6.00
- **THEN** the capture commits one position for that key with 5 copies and an estimated value of 10.00

#### Scenario: Capture an empty collection

- **WHEN** an owner whose collection reader answers available with no groups deletes their last card
- **THEN** today's header records zero totals and the snapshot has no positions

### Requirement: Snapshot Capture Retry Job

When a post-mutation capture fails, the analytics feature SHALL enqueue, in its own transaction, one `analytics.snapshot_capture` Operations job on its own queue `analytics` with version 1 arguments naming the owner, the snapshot date, and the original capture source, and with unique key `{owner}:{snapshot date}` so that repeated failures for one owner and date share one incomplete job. The kind SHALL allow five attempts and MUST NOT be eligible for administrator retry, cancel, or the stale scan. The worker runtime SHALL be able to run the handler, including the collection reader and the catalog valuation it depends on. Job listings in the console and the jobs command, and Operations job diagnostics, MUST NOT show the kind's arguments or unique key except as redacted, and the errors the handler records MUST be fixed stage names, so that no owner identifier leaves the database through them. The handler SHALL:

- complete without capturing when the snapshot date is no longer the current UTC date;
- complete without capturing when the owner no longer exists;
- fail the attempt, so that it retries, when the analytics shape gate fails;
- otherwise run the capture with the original source, completing the job on the capture's final transaction.

A failure to enqueue the retry MUST be logged and MUST NOT fail the collection mutation. Pruning final job rows MUST NOT remove snapshots.

#### Scenario: Retry after a failed capture

- **WHEN** a capture fails after a committed mutation and the cause clears before the next attempt
- **THEN** one retry job exists for that owner and date, and its next attempt captures today's snapshot and completes the job

#### Scenario: Share one retry for repeated failures

- **WHEN** two captures for one owner fail on the same UTC date while the first retry is still incomplete
- **THEN** exactly one incomplete retry job exists for that owner and date

#### Scenario: Expire a retry on a later date

- **WHEN** a retry job for yesterday's date runs today
- **THEN** it completes without writing any snapshot and logs `expired`

#### Scenario: Run a retry on the worker

- **WHEN** the worker runtime claims an `analytics.snapshot_capture` job for today
- **THEN** it resolves the handler and the collection reader, captures the snapshot, and completes the job

#### Scenario: List a retry job without its owner

- **WHEN** an operator lists recent jobs through the jobs command while an `analytics.snapshot_capture` job exists
- **THEN** the listing shows that job's kind, queue, and state, and does not show its arguments or unique key

#### Scenario: Refuse administrator recovery of a retry

- **WHEN** an administrator requests retry or cancel of an `analytics.snapshot_capture` job from the console or the jobs command
- **THEN** the request answers as not found and the job is unchanged

### Requirement: Analytics Dashboard Contract

The application SHALL serve the dashboard through `POST /app-api/analytics/dashboard` under the analytics capability policy and the application request protection. The owner MUST come only from the current user, and every row MUST belong to that owner.

- **Load capture:** when the owner's latest snapshot is not dated the current UTC date, the request SHALL first capture with source `analytics_page` and report this capture's outcome, `captured` or `deduplicated`, as the snapshot status; otherwise it SHALL write nothing and report `present`.
- **History:** the response SHALL list the owner's 30 most recent snapshots by date, then update time, then identifier, in chronological order.
- **Movement:** when the history holds at least two snapshots, movers and losers SHALL compare the latest snapshot with the newest snapshot dated before it: take the latest snapshot's priced positions ordered by estimated value descending then position key; set each delta to its value minus the matching priced prior position's value, or its whole value when none matches; sort stably by delta then value, descending for movers and ascending for losers; take 15; keep rows with a positive (movers) or negative (losers) delta; and take 5. With fewer than two snapshots, both lists MUST be empty and the response MUST say the comparison window is not ready.
- **Concentration:** when the latest snapshot's total value is positive, concentration SHALL list up to five priced positions by estimated value with each share equal to its value divided by the total, computed to 28 significant digits rounded half up; otherwise it MUST be empty.
- **Representation:** members SHALL be camelCase, decimals SHALL be strings, and currency and date display values SHALL be formatted in the resolved display locale. Shares SHALL display, whatever the locale, as the percentage rounded half up to one decimal place, written with a `.` separator, one fractional digit, and a `%` suffix (for example `12.5%` and `10.0%`). Deltas SHALL display with a sign. Positions MUST NOT expose copy identifiers.
- **Failure:** when the analytics gate fails or the load capture fails, the route SHALL answer `503` Problem Details `urn:grimoire:problem:analytics-unavailable` with `analyticsState` set to `absent`, `incompatible`, `collection-unavailable`, or `capture-failed`. A caller without the capability SHALL receive `403`, and a bearer-token caller `401`.

#### Scenario: Load with no snapshot today

- **WHEN** a premium owner whose latest snapshot is from yesterday loads the dashboard
- **THEN** today's snapshot is captured with source `analytics_page` and the response reports `captured` with today last in the history

#### Scenario: Display a share in another locale

- **WHEN** a premium owner whose display locale is `en-GB` has a position worth 1.00 of a 8.00 total
- **THEN** the concentration row displays the share as `12.5%`

#### Scenario: Load with a current snapshot

- **WHEN** a premium owner whose latest snapshot is dated today loads the dashboard
- **THEN** no snapshot row changes and the response reports `present`

#### Scenario: Compare against the prior snapshot

- **WHEN** a position's priced value rose from 10.00 to 14.00 between two snapshots and another position is new at 3.00
- **THEN** movers list the first with delta 4.00 and the second with delta 3.00, and neither appears in losers

#### Scenario: Show a single snapshot

- **WHEN** a premium owner has exactly one snapshot
- **THEN** movers and losers are empty and the comparison window is reported as not ready

#### Scenario: Scope the dashboard to the owner

- **WHEN** another owner has snapshots and the caller loads the dashboard
- **THEN** no history row, position, or aggregate from the other owner appears

#### Scenario: Load without the capability

- **WHEN** a free-tier user, including a free-tier administrator, posts to the dashboard route
- **THEN** the response is `403` and no snapshot is written

#### Scenario: Load while capture fails

- **WHEN** the load capture fails
- **THEN** the response is `503` `analytics-unavailable` with `analyticsState` `capture-failed` or `collection-unavailable`, and no partial snapshot exists

### Requirement: Valuation Freshness

The dashboard response SHALL describe how fresh its valuation is, computed at read time from persisted rows and never from job history: the latest snapshot's capture time (its update time), its date and whether that is the current UTC date, the catalog pricing freshness at read time with its refresh time, and whether a pricing refresh completed after the capture. When prices were refreshed after the capture, the dashboard SHALL say so in the latest-value summary. Valuation freshness MUST NOT trigger a capture.

#### Scenario: Prices refreshed after the snapshot

- **WHEN** today's snapshot was captured at 09:00 UTC and a pricing refresh completed at 11:00 UTC
- **THEN** the response reports prices changed since capture, the dashboard shows "Prices were refreshed after this snapshot was captured.", and no snapshot row changes

#### Scenario: Prices unchanged since the snapshot

- **WHEN** the latest pricing refresh completed before the latest snapshot's capture time
- **THEN** the response reports prices unchanged since capture and the dashboard shows only the pricing caption

### Requirement: Product Event Recording

The application SHALL record product events through `POST /app-api/analytics/events` under the authenticated-user policy and the application request protection, storing each accepted event under the current user and never under an owner named in the body. It SHALL accept only this vocabulary:

| Event | Allowed surfaces | Context |
| --- | --- | --- |
| `collection_add_context_selected` | `collection_index`, `catalog_index` | acquisition context required |
| `pack_set_selected` | `catalog_index` | acquisition context stored as `pack` |
| `collection_card_created` | `card_form`, `catalog_show`, `quick_add` | acquisition context optional |
| `collection_add_undone` | `quick_add`, `catalog_show` | acquisition context optional |
| `repeat_maintenance_saved` | `card_form` | acquisition context optional |
| `value_surface_engaged` | `collection_index`, `card_show` | value intent required; acquisition context optional |

- **Normalization:** device class SHALL normalize to `mobile`, `tablet`, `desktop`, or `unknown`, with any other value stored as `unknown`; acquisition context to `single_card`, `pack`, `manual`, or none; value intent to `collection_overview`, `highest_value_sort`, `card_detail`, or none.
- **Metadata:** only typed metadata members SHALL be stored, under snake_case keys: `from` (`catalog_index`), `setCode` as `set_code` (trimmed, uppercased, 1–32 characters), `cardId` as `card_id`, `catalogPrintId` as `catalog_print_id` (JSON `null` when absent), `quantity` (the whole group's copy count, positive), `saveMode` as `save_mode` (`save`, `save_and_add_another`, or `add_one`, default `save`), and `sort` (`value_desc`). Unknown metadata members MUST be dropped. `collection_add_undone` SHALL store no metadata.
- **Refusal:** an unknown event name, a surface not allowed for the event, a missing required context, or an invalid known metadata value MUST answer `400` validation naming the field and store nothing. A body over 4 KiB MUST answer `413`. While the analytics gate fails the route MUST answer `503` `analytics-unavailable`.
- **Success:** an accepted event MUST answer `204` and record a non-payload diagnostic carrying only its categorical fields.

#### Scenario: Record a pack set selection

- **WHEN** a signed-in user posts `pack_set_selected` on `catalog_index` with `setCode` ` mh3 `
- **THEN** one event is stored under that user with acquisition context `pack` and metadata `set_code` `MH3`, and the response is `204`

#### Scenario: Record a group-sized creation

- **WHEN** a create brings a group to 4 copies and the page posts `collection_card_created` on `card_form` with `quantity` 4 and `saveMode` `save_and_add_another`
- **THEN** the stored metadata records `quantity` 4 and `save_mode` `save_and_add_another`

#### Scenario: Record a creation with its acquisition context

- **WHEN** a user saves a new card from the card form reached in the manual add context, and the page posts `collection_card_created` with `acquisitionContext` `manual`
- **THEN** the stored event has acquisition context `manual`

#### Scenario: Record a quick add and its undo

- **WHEN** a user posts `collection_card_created` on `quick_add` with `saveMode` `add_one` and `quantity` 2, and then `collection_add_undone` on `quick_add`
- **THEN** both events are stored, the first with `save_mode` `add_one` and `quantity` 2, the second with no metadata

#### Scenario: Refuse a surface the event does not allow

- **WHEN** a user posts `pack_set_selected` on `card_show`, or `collection_add_undone` on `card_form`
- **THEN** the response is `400` naming `surface`, and no event is stored

#### Scenario: Ignore a body-supplied owner

- **WHEN** a user posts an accepted event whose metadata carries an unknown `userId` member naming another user
- **THEN** the event is stored under the caller with no `userId` metadata

#### Scenario: Normalize an unknown device class

- **WHEN** a user posts `value_surface_engaged` with device class `watch`
- **THEN** the stored device class is `unknown`

### Requirement: Product Access Administration

The application SHALL let an internal administrator look up and change a user's product access through session routes under the internal-administrator policy and the application request protection, and SHALL provide a recovery command that grants the analytics capability. Neither the routes nor the command use the analytics capability policy, and neither depends on the analytics shape gate, because they touch only users through the Accounts contracts.

- **Lookup:** `POST /app-api/admin/product-access/lookup` SHALL take an email in the body, never in the URL, trim and lowercase it, and refuse with `400` validation under `email` when it is blank, longer than 160 characters, or lacks the `@` sign or contains spaces, commas, or semicolons. A match SHALL return the user identifier, email, product tier, derived capabilities, and administrator status, whatever the user's confirmation state. No match SHALL return `404` `urn:grimoire:problem:account-not-found` without echoing the email.
- **Update:** `PATCH /app-api/admin/product-access/users/{userId}` SHALL require both product tier and administrator status and apply them through the Accounts access service under its administrator lock. An unknown tier MUST answer `400` under `productTier`; removing the final administrator MUST answer `400` under `isAdministrator` with "must leave at least one internal admin in the system" and change nothing; an unknown or malformed identifier MUST answer `404` `account-not-found`. A successful update SHALL return the updated subject, and SHALL report when the actor removed their own administrator status.
- **Effect:** a tier change SHALL take effect on the user's next request, through the persisted-tier policy, without a new sign-in.
- **Audit:** each update SHALL log the actor's and the affected user's internal identifiers, the resulting tier and administrator status, and the outcome, and MUST NOT log an email.
- **Recovery command:** the `grant-analytics --email <address>` one-shot mode SHALL run as the web role behind the database guard, verify the identity shape read-only before it writes, and set an existing user's tier to `premium`, whatever the user's confirmation state. It SHALL exit `0` when it grants the tier or the user already holds it, writing nothing in that case; `2` when no user has that email, changing nothing; and `1` on a process failure, including a missing or repeated `--email` and a database that the guard or the identity shape check refuses, changing nothing. It MUST NOT create users or change administrator status, and MUST report only the internal identifier, never the email.

#### Scenario: Grant premium from the console

- **WHEN** an administrator looks up a free-tier user and updates the tier to `premium` with administrator status unchanged
- **THEN** the response returns the subject with capability `analytics`, and that user's next dashboard request succeeds

#### Scenario: Refuse removing the final administrator

- **WHEN** the only administrator submits an update removing their own administrator status
- **THEN** the response is `400` under `isAdministrator` with the final-administrator message and nothing changes

#### Scenario: Remove one's own administrator status

- **WHEN** one of two administrators removes their own administrator status
- **THEN** the update succeeds, the response reports that the actor's administrator status was removed, and the actor's next console request is `403`

#### Scenario: Look up an unknown email

- **WHEN** an administrator looks up an email with no account
- **THEN** the response is `404` `account-not-found` and contains no email

#### Scenario: Deny a non-administrator

- **WHEN** a premium non-administrator posts to either product-access route
- **THEN** the response is `403` and nothing changes

#### Scenario: Grant analytics from the command line

- **WHEN** the operator runs `grant-analytics --email` for an existing free-tier user and then runs it again
- **THEN** the first run sets `premium` and exits `0`, and the second writes nothing and exits `0`

#### Scenario: Grant analytics for an unknown email

- **WHEN** the operator runs `grant-analytics --email` with an email that has no account
- **THEN** the command exits `2` and no user changes

#### Scenario: Run the grant against an unmarked database

- **WHEN** `grant-analytics` runs against a database whose marker is missing or does not match
- **THEN** the guard refuses before any write and the command exits `1`

### Requirement: Usage And Analytics-Snapshot Diagnostics

The application SHALL serve `GET /app-api/admin/analytics/usage` under the internal-administrator policy with two independently loaded sources and one merged feed:

- **Product events:** for the seven days before the request, the event count, distinct users, and latest event time; and, whatever their age, the eight newest events with event name, surface, device class, acquisition context, value intent, and time, without metadata values or user identity.
- **Analytics snapshots:** for the same window by update time, the count, distinct users, and latest time; and, whatever their age, the eight newest refreshes by update time with capture source, snapshot date, unique cards, priced groups, missing-price groups, total value, and time, plus the analytics-snapshot diagnostic section: the number of `analytics.snapshot_capture` jobs waiting (available, scheduled, or retryable) and abandoned (discarded).
- **Recent activity:** both newest lists merged newest first, limited to eight.

Each source SHALL report status `ok` or `error`. A source that fails or does not answer within 250 ms MUST report `error` with zeroed fields that the console MUST NOT present as zero activity, while the other source still returns. While the analytics gate fails the route MUST answer `503` `analytics-unavailable`.

#### Scenario: Show recent usage

- **WHEN** an administrator opens the console after users recorded events and snapshots this week
- **THEN** both sources report `ok` with their counts, and the activity feed lists the eight newest items from both sources newest first

#### Scenario: List activity older than the window

- **WHEN** the newest product event is ten days old
- **THEN** the product-event count for the window is zero and the recent list still shows that event

#### Scenario: Degrade one source

- **WHEN** the product-event query fails while the snapshot query succeeds
- **THEN** the product-event source reports `error`, the snapshot source and retry counts still return, and the console names the failed source instead of showing zero events

#### Scenario: Report waiting and abandoned retries

- **WHEN** one `analytics.snapshot_capture` job is retryable and one is discarded
- **THEN** the analytics-snapshot section reports one waiting and one abandoned retry
