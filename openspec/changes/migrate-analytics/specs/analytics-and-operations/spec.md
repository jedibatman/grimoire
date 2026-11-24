## ADDED Requirements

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

When a post-mutation capture fails, the analytics feature SHALL enqueue, in its own transaction, one `analytics.snapshot_capture` Operations job on its own queue `analytics` with version 1 arguments naming the owner, the snapshot date, and the original capture source, and with unique key `{owner}:{snapshot date}` so that repeated failures for one owner and date share one incomplete job. The kind SHALL allow five attempts and MUST NOT be eligible for administrator retry, cancel, or the stale scan. The worker runtime SHALL be able to run the handler, including the collection reader and the catalog valuation it depends on. Job listings in the console and the jobs command, and Operations job diagnostics, MUST show the kind's arguments and unique key only as redacted, and the errors the handler records MUST be fixed stage names, so that no owner identifier leaves the database through them. The handler SHALL:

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
- **THEN** the listing shows that job's kind, queue, and state, and shows its arguments and unique key only as redacted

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
| `collection_card_created` | `card_form`, `catalog_show` | acquisition context optional |
| `repeat_maintenance_saved` | `card_form` | acquisition context optional |
| `value_surface_engaged` | `collection_index`, `card_show` | value intent required; acquisition context optional |

- **Normalization:** device class SHALL normalize to `mobile`, `tablet`, `desktop`, or `unknown`, with any other value stored as `unknown`; acquisition context to `single_card`, `pack`, `manual`, or none; value intent to `collection_overview`, `highest_value_sort`, `card_detail`, or none.
- **Metadata:** only typed metadata members SHALL be stored, under snake_case keys: `from` (`catalog_index`), `setCode` as `set_code` (trimmed, uppercased, 1–32 characters), `cardId` as `card_id`, `catalogPrintId` as `catalog_print_id` (JSON `null` when absent), `quantity` (the whole group's copy count, positive), `saveMode` as `save_mode` (`save` or `save_and_add_another`, default `save`), and `sort` (`value_desc`). Unknown metadata members MUST be dropped.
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

#### Scenario: Refuse a surface the event does not allow

- **WHEN** a user posts `pack_set_selected` on `card_show`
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

## MODIFIED Requirements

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
