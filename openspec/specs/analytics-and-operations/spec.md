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

### Requirement: Target Durable Job Record And Execution
On the target application, the system SHALL persist every accepted catalog, pricing, signal, and retention job as a row in `grimoire_operations.jobs`, the job that operators see. Its integer `id` MUST be the job identity that job summaries report. The row MUST record:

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
- **WHEN** a business transaction on the target enqueues a job and then throws before commit
- **THEN** no business row, job row, or execution trigger remains

#### Scenario: The process stops between commit and first fire
- **WHEN** an enqueue commits on the target and the worker stops before the job's first attempt fires
- **THEN** the job runs exactly once after the worker restarts

#### Scenario: A job fires again after its business commit
- **WHEN** a handler's final business transaction has committed the job as `completed` and the same attempt fires again
- **THEN** the second fire finds a non-claimable state, exits as a duplicate, and the domain effect count stays 1

#### Scenario: An attempt runs past its timeout
- **WHEN** every attempt of a target job runs longer than one hour
- **THEN** each attempt is cancelled and records its error, the job is retried after the `15 + 2^attempt` second backoff with jitter, and after its fifth attempt it is `discarded` with five recorded errors and no orphaned trigger

#### Scenario: Fifty enqueues race in one partition
- **WHEN** 50 enqueues of `catalog.refresh` with the same source kind run in parallel on the target
- **THEN** exactly one job exists, and every other enqueue returns that job with the conflict flag set and its arguments unchanged

#### Scenario: Web and worker schedulers both exist
- **WHEN** the target web process and one started worker share the job store and jobs are enqueued from web
- **THEN** the web process never executes a job, and the worker executes each trigger once

#### Scenario: A job arrives with an unknown argument version
- **WHEN** the worker claims a target job whose arguments are malformed or whose `args_version` it does not know
- **THEN** the job becomes `cancelled` with the reason recorded in its `errors`, and no catalog, pricing, or signal audit is created

#### Scenario: A fire carries a stale attempt number
- **WHEN** an execution trigger fires for a target job whose stored `attempt` is not one less than the trigger's expected attempt
- **THEN** the claim changes no row and the fire exits without a domain effect

### Requirement: Target Job Recovery, Schedules, And Retention
On the target application, the system SHALL recover interrupted work, run the baseline schedules, and prune final execution history as follows:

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
- **Retention.** The prune MUST delete `completed`, `cancelled`, and `discarded` jobs whose final timestamp (`completed_at`, `cancelled_at`, or `discarded_at`) is more than seven days old. Foreign keys MUST set the audit job links to null, and the catalog-import, pricing-refresh, and signal-evaluation audit rows MUST remain.

#### Scenario: The worker is killed after claiming a job
- **WHEN** the target worker is killed after claiming an import attempt and before it commits
- **THEN** the previous catalog stays current, the attempt's `started` audit stays unfinished, either the scheduler's recovery or the reconciler's rescue records the stopped attempt exactly once, and the job runs once more

#### Scenario: The worker stops gracefully mid-attempt
- **WHEN** the target worker is stopped gracefully while an attempt runs, and then starts again
- **THEN** the attempt is interrupted without writing any job or audit state, after the next start either recovery path records the stopped attempt exactly once, and the job runs once more

#### Scenario: A recovered attempt runs longer than five minutes
- **WHEN** a recovering fire claims a target job and its attempt runs longer than five minutes with its fired-trigger entry live
- **THEN** the reconciler does not rescue it, and the attempt finishes under its own outcome

#### Scenario: The database connection drops after a claim
- **WHEN** a target attempt loses its database connection after claiming the job, leaving it `executing` while its stored fired-trigger entry is absent or belongs to a scheduler instance that is not checked in
- **THEN** after the five-minute grace period the reconciler records the stopped attempt and retries or discards the job

#### Scenario: A stuck signal job would block the daily signal
- **WHEN** a `catalog.signal` job is stuck `executing` with no live attempt before the next daily signal fires
- **THEN** the reconciler rescues it, so the next daily signal enqueues into a free partition

#### Scenario: A job has lost its trigger
- **WHEN** an `available` target job has no execution trigger and the reconciler runs
- **THEN** the reconciler recreates the trigger at the job's `scheduled_at` and the job runs exactly once

#### Scenario: The reconciler meets a recovery trigger
- **WHEN** the reconciler runs while a scheduler recovery trigger is pending for a target job
- **THEN** it creates no second trigger, and the job runs once

#### Scenario: A stale scan discards a still-running attempt
- **WHEN** the console's stale scan discards a target job whose attempt is still running, and that attempt later reaches its final write
- **THEN** the final write changes no row, the attempt's business transaction rolls back, and the job stays `discarded`

#### Scenario: A schedule fires while an operator job is queued
- **WHEN** the weekly snapshot schedule fires while an operator-submitted snapshot refresh is still incomplete
- **THEN** the schedule reuses the existing job and does not create a second one

#### Scenario: The runtime is stopped across three daily occurrences
- **WHEN** no target worker runs across three daily schedule times and then starts
- **THEN** none of the missed occurrences fires, and the next daily occurrence fires at its normal time

#### Scenario: Final jobs pass the retention boundary
- **WHEN** the prune runs seven days and one second after a job's final timestamp
- **THEN** that job row is deleted, its linked audit row remains with a null job link, and a job exactly seven days old is kept

### Requirement: Target Pricing And Refresh Signal Execution
On the target application, the system SHALL port pricing refresh and refresh-signal evaluation as follows.

- **Pricing readiness.** When catalog state is `not_ready`, or the pricing dataset cannot be fetched, the refresh MUST record a `failed` pricing audit. When catalog state is `absent` or `incompatible`, the refresh and the signal evaluation MUST instead refuse with no audit or evaluation row, as "Refuse catalog access on a shape version mismatch" requires.
- **Pricing skip.** An unforced refresh whose source matches the latest completed or skipped refresh MUST record a `skipped` audit.
- **Pricing update.** The refresh MUST read the dataset in chunks of 250 and load only prints that already exist. A print changes when any price differs under decimal comparison, any finish flag differs, or the merged payload differs under `jsonb` equality on any of the keys `prices`, `finishes`, `nonfoil`, `foil`, and `etched`. For each changed print, it updates the six price columns, the finish flags, the merged `prices`, `finishes`, `nonfoil`, `foil`, and `etched` payload keys, and `updated_at`. A rerun on unchanged prices updates nothing.
- **Pricing counts.** The audit reports matched, updated, and missing prints, where missing is the local print count minus matched.
- **Pricing transaction and lock.** The refresh is not one overall transaction. It MUST hold the catalog write lock for its whole run.
- **Pricing triggers.** Only the browser control and the daily schedule MAY enqueue pricing. An on-demand fire of that schedule through `jobs run-schedule daily-pricing` counts as the daily schedule: it runs the same schedule enqueue. Neither the REST API nor any other operator command enqueues it.
- **Signal baseline.** Signals compare against the latest completed snapshot as the reference does, with the signal keys `bulk_metadata_updated` and `released_set_delta`. The released-set delta covers only well-formed sets that are already released.
- **Signal bounds.** Reasons MUST be bounded to 280 characters and errors to 500. An evaluation records at most 8 signal keys and at most 64 observed set codes, each uppercased.
- **Signal atomicity.** A `queue` decision MUST enqueue `catalog.refresh` with `source_kind` `snapshot` and `force` false in the same transaction as the evaluation row. A partition conflict MUST become a `reuse` decision linked to the existing job, whose arguments stay unchanged.
- **Bad evaluator output.** An evaluator that raises or returns an invalid result MUST produce a `failed` decision and enqueue nothing.

#### Scenario: Pricing runs against a catalog that is not ready
- **WHEN** a target pricing job runs while no decisive completed catalog import exists
- **THEN** the system records a `failed` pricing audit and updates no print

#### Scenario: Pricing reruns on unchanged prices
- **WHEN** a forced target pricing refresh runs with prices and finishes identical to the stored values
- **THEN** it reports the matched prints, updates zero prints, and leaves every `updated_at` unchanged

#### Scenario: Only a merged payload key changes
- **WHEN** a target pricing refresh reads a print whose prices and finish flags are unchanged but whose `prices` payload object differs from the stored one
- **THEN** the print counts as updated, and its merged payload keys and `updated_at` are written

#### Scenario: Pricing triggers are enumerated
- **WHEN** the target's public REST operations and operator commands are enumerated
- **THEN** none of them enqueues pricing except `jobs run-schedule daily-pricing`, which fires the daily schedule, and pricing jobs come only from the console control or the daily schedule

#### Scenario: A queue decision meets incomplete snapshot work
- **WHEN** a target signal evaluation decides to queue while a snapshot refresh with `force` true is incomplete
- **THEN** the evaluation row records `reuse` linked to that job in the same transaction, and the job's `force` argument stays true

#### Scenario: The signal evaluator raises
- **WHEN** the target signal evaluator raises an exception
- **THEN** the system records a `failed` decision with an error of at most 500 characters and enqueues no snapshot job

### Requirement: Target Operator Console And Recovery
On the target application, the system SHALL serve the operator console through these session-authenticated routes. Each route requires the internal-administrator policy, which reads the current persisted user on every request. Unsafe methods follow the antiforgery and expected-user rules of the target browser session. Request and response members are camelCase; the browser job summary carries the same data as the public job summary.

- `POST /app-api/admin/operations/console` runs the best-effort stale scan, then returns the console sections.
- `GET /app-api/admin/operations/jobs/{id}` returns a `catalog.refresh` or `catalog.pricing_refresh` job with its audit outcome. Any other kind, or a missing id, returns `404` Problem Details of type `urn:grimoire:problem:job-not-found`.
- `POST /app-api/admin/catalog/mtg/import` accepts `source`, `force`, `fromFile`, and `setsFromFile`, and enqueues a snapshot, seed, or local import with the same normalization and validation as the REST import. On failure it returns `400` in the target's existing validation Problem Details status and shape (type `urn:grimoire:problem:validation`), with field messages under the camelCase keys `sourceKind`, `fromFile`, and `setsFromFile`.
- `POST /app-api/admin/catalog/mtg/pricing-refresh` enqueues pricing. It returns `409` Problem Details of type `urn:grimoire:problem:catalog-not-ready` when the catalog is not ready.
- `POST /app-api/admin/operations/jobs/{id}/retry` and `POST /app-api/admin/operations/jobs/{id}/cancel` return `200` with the job summary; `409` Problem Details of type `urn:grimoire:problem:job-ineligible`, with an extension member `job` holding the current summary, when the job is ineligible; or `404` of type `urn:grimoire:problem:job-not-found` when it is missing or is not a `catalog.refresh` or `catalog.pricing_refresh` job.

**Sections.** The console MUST return:

- refresh health per domain: freshness, latest success, source timestamp, open failure count, the latest two failures, and queue counts;
- card data: snapshot freshness, the latest snapshot job, eight recent jobs, the snapshot, seed, and local-import controls, and eight rows of smart-signal evidence;
- pricing: freshness, the ready gate, the enqueue control, the schedule label, the latest attempt, and eight recent jobs with retry and cancel.

Each section MUST load independently, and a failing source MUST render its own degraded state. Smart-signal evidence that does not load within 250 ms MUST render as degraded. Until the analytics capability provides them on the target, product-access controls, usage summaries, and analytics-snapshot diagnostics MUST be absent rather than shown as empty or zero.

**Stale scan.** The scan keeps the baseline's best-effort behavior. It discards `catalog.refresh` and `catalog.pricing_refresh` jobs that have been `executing` for more than two hours, appends a stale diagnostic, and fails any linked `started` audit. It does not re-check eligibility transactionally.

**Recovery.** Retry and cancel MUST apply only to `catalog.refresh` and `catalog.pricing_refresh` jobs and MUST treat any other kind as missing. They MUST lock the job row before touching the scheduler, re-check eligibility, and log the actor and outcome. A missing or ineligible job MUST change nothing.

- **Retry** applies to `retryable` or `discarded` jobs. The job becomes `available` with `max_attempts` set to the larger of `max_attempts` and `attempt + 1`, its discarded state cleared, and the trigger `job-{id}-{attempt+1}` created or replaced to fire now, so a pending backoff trigger never runs beside it.
- **Cancel** applies to `available` or `scheduled` jobs. The job becomes `cancelled` with `cancelled_at`, and its trigger is removed in the same transaction.

#### Scenario: An administrator opens the target console
- **WHEN** an internal administrator posts to `/app-api/admin/operations/console`
- **THEN** the target runs the stale scan and returns refresh health, card-data, and pricing sections with no product-access, usage, or analytics-snapshot section

#### Scenario: Signal evidence is slow
- **WHEN** smart-signal evidence takes longer than 250 ms to load while the other sources respond
- **THEN** the card-data signal evidence renders as degraded and the other sections render normally

#### Scenario: An administrator is demoted while the console is open
- **WHEN** a user loses internal-administrator status and then sends a retry or cancel request from an already-loaded console
- **THEN** the target denies the request and changes no job

#### Scenario: An administrator queues pricing before the catalog is ready
- **WHEN** an internal administrator posts to `/app-api/admin/catalog/mtg/pricing-refresh` while the catalog is not ready
- **THEN** the target returns `409` Problem Details of type `urn:grimoire:problem:catalog-not-ready` and creates no job

#### Scenario: An administrator submits an invalid browser import
- **WHEN** an internal administrator posts `{"source": "seed", "fromFile": "/imports/cards.json"}` to `/app-api/admin/catalog/mtg/import`
- **THEN** the target returns `400` validation Problem Details with a message array under `errors.fromFile` and enqueues nothing

#### Scenario: An administrator requests the detail of a non-catalog job
- **WHEN** an internal administrator requests `/app-api/admin/operations/jobs/{id}` for a `catalog.signal` or `operations.prune` job, or for a missing id
- **THEN** the target returns `404` Problem Details of type `urn:grimoire:problem:job-not-found`

#### Scenario: An administrator retries or cancels a non-catalog job
- **WHEN** an internal administrator posts retry or cancel for a `catalog.signal` or `operations.prune` job
- **THEN** the target returns `404` Problem Details of type `urn:grimoire:problem:job-not-found` and the job is unchanged

#### Scenario: An administrator retries a discarded job that used every attempt
- **WHEN** an administrator retries a target job that is `discarded` after five of five attempts
- **THEN** the job becomes `available` with `max_attempts` 6, its discarded state is cleared, a trigger is scheduled for now, and the actor and success are logged

#### Scenario: An administrator retries a job waiting on its backoff
- **WHEN** an administrator retries a `retryable` target job whose backoff trigger is still pending
- **THEN** that trigger is replaced by one that fires now, and the job runs exactly once

#### Scenario: A retry and a cancel race
- **WHEN** a retry and a cancel, or two cancels, target the same job concurrently
- **THEN** the row lock serializes them, at most one action changes the job, and the other returns `409` Problem Details of type `urn:grimoire:problem:job-ineligible` whose `job` member holds the current summary, without mutating it

### Requirement: Target Operator Job Commands
On the target application, the system SHALL provide these operator commands:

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
