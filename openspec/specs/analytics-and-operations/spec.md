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
