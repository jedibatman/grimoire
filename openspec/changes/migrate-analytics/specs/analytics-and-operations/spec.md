## ADDED Requirements

### Requirement: Target Snapshot Capture

On the target application, after every committed collection create, update, or delete, the analytics feature SHALL capture the owner's snapshot for the current UTC date, synchronously and whatever the owner's tier, with capture source `collection_create`, `collection_update`, or `collection_delete`. A dashboard load SHALL capture with source `analytics_page` (see "Target Analytics Dashboard Contract").

- **Serialization:** every capture of one owner MUST take a per-owner transaction-scoped advisory lock before reading the collection, and MUST read the owner's grouped collection only after the lock is held, so that the last capture to commit reflects a collection state no older than any earlier capture's. Captures of different owners MUST NOT block each other.
- **One read:** the header aggregates (total value, total copies, unique cards, priced groups, missing-finish groups, and missing-price groups) MUST be computed from the same grouped read as the positions.
- **Upsert:** the header MUST be inserted or updated on the owner and snapshot date. Only a header the capture inserted reports outcome `captured`; an existing header reports `deduplicated`, keeps its identifier and insertion time, and takes the new capture source and aggregates. Every capture MUST set the header's update time to the capture time, even when no value changed, so the update time is the last time prices were applied.
- **Positions:** the snapshot's previous positions MUST be replaced by one position per collection group, carrying the group's game, name, set code, collector number, catalog print, finish, condition, notes, copy count, valuation status (`missing_price` when absent), unit price, estimated value, and stable position key. A capture MUST succeed for any number of groups.
- **Position key:** the key SHALL be the lowercase hexadecimal SHA-256 of the UTF-8 text formed by joining, with U+0000, the values `v1`, the catalog print identifier or `manual`, game, name, set code, collector number, notes, finish, and condition, each absent value as the empty string and each value trimmed of leading and trailing Unicode whitespace.
- **Atomicity:** a capture MUST commit the header and its complete position set together or change nothing.
- **Unavailable collection:** when the collection reader answers unavailable, the capture MUST fail and write nothing; it MUST NOT record an empty snapshot.
- **Unavailable analytics:** when the analytics shape gate fails, the post-mutation capture MUST be skipped and logged, and the mutation response MUST be unaffected.
- **Failure isolation:** a capture failure MUST NOT undo or fail the committed collection mutation, and MUST NOT be reported as a successful refresh.

#### Scenario: Capture after a collection create

- **WHEN** an owner with no snapshot today creates a collection card on the target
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
- **THEN** its position key is the SHA-256 of `v1`, `manual`, `mtg`, `Lightning Bolt`, three empty strings, finish, and condition joined by U+0000, matching the reference implementation's golden vector

#### Scenario: Capture an empty collection

- **WHEN** an owner whose collection reader answers available with no groups deletes their last card
- **THEN** today's header records zero totals and the snapshot has no positions

### Requirement: Target Snapshot Capture Retry

On the target application, when a post-mutation capture fails, the analytics feature SHALL enqueue, in its own transaction, one `analytics.snapshot_capture` Operations job on its own queue `analytics` with version 1 arguments naming the owner, the snapshot date, and the original capture source, and with unique key `{owner}:{snapshot date}` so that repeated failures for one owner and date share one incomplete job. The kind SHALL allow five attempts and MUST NOT be eligible for administrator retry, cancel, or the stale scan. The worker runtime SHALL be able to run the handler, including the collection reader and the catalog valuation it depends on. Job listings in the console and the jobs command, and Operations job diagnostics, MUST show the kind's arguments and unique key only as redacted, and the errors the handler records MUST be fixed stage names, so that no owner identifier leaves the database through them. The handler SHALL:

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

- **WHEN** an administrator requests retry or cancel of an `analytics.snapshot_capture` job from the console or CLI
- **THEN** the request answers as not found and the job is unchanged

### Requirement: Target Analytics Dashboard Contract

The target application SHALL serve the dashboard through `POST /app-api/analytics/dashboard` under the analytics capability policy and the application request protection. The owner MUST come only from the current user, and every row MUST belong to that owner.

- **Load capture:** when the owner's latest snapshot is not dated the current UTC date, the request SHALL first capture with source `analytics_page` and report this capture's outcome, `captured` or `deduplicated`, as the snapshot status; otherwise it SHALL write nothing and report `present`.
- **History:** the response SHALL list the owner's 30 most recent snapshots by date, then update time, then identifier, in chronological order.
- **Movement:** when the history holds at least two snapshots, movers and losers SHALL compare the latest snapshot with the newest snapshot dated before it: take the latest snapshot's priced positions ordered by estimated value descending then position key; set each delta to its value minus the matching priced prior position's value, or its whole value when none matches; sort stably by delta then value, descending for movers and ascending for losers; take 15; keep rows with a positive (movers) or negative (losers) delta; and take 5. With fewer than two snapshots, both lists MUST be empty and the response MUST say the comparison window is not ready.
- **Concentration:** when the latest snapshot's total value is positive, concentration SHALL list up to five priced positions by estimated value with each share equal to its value divided by the total, computed to 28 significant digits rounded half up; otherwise it MUST be empty.
- **Representation:** members SHALL be camelCase, decimals SHALL be strings, and currency and date display values SHALL be formatted in the resolved display locale. Shares SHALL display, whatever the locale, as the percentage rounded half up to one decimal place, written with a `.` separator, one fractional digit, and a `%` suffix (for example `12.5%` and `10.0%`), as the reference application does. Deltas SHALL display with a sign. Positions MUST NOT expose copy identifiers.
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

### Requirement: Target Valuation Freshness

The target dashboard response SHALL describe how fresh its valuation is, computed at read time from persisted rows and never from job history: the latest snapshot's capture time (its update time), its date and whether that is the current UTC date, the catalog pricing freshness at read time with its refresh time, and whether a pricing refresh completed after the capture. When prices were refreshed after the capture, the dashboard SHALL say so in the latest-value summary. Valuation freshness MUST NOT trigger a capture.

#### Scenario: Prices refreshed after the snapshot

- **WHEN** today's snapshot was captured at 09:00 UTC and a pricing refresh completed at 11:00 UTC
- **THEN** the response reports prices changed since capture, the dashboard shows "Prices were refreshed after this snapshot was captured.", and no snapshot row changes

#### Scenario: Prices unchanged since the snapshot

- **WHEN** the latest pricing refresh completed before the latest snapshot's capture time
- **THEN** the response reports prices unchanged since capture and the dashboard shows only the pricing caption

### Requirement: Target Product Event Recording

The target application SHALL record product events through `POST /app-api/analytics/events` under the authenticated-user policy and the application request protection, storing each accepted event under the current user and never under an owner named in the body. It SHALL accept only this vocabulary:

| Event | Allowed surfaces | Context |
| --- | --- | --- |
| `collection_add_context_selected` | `collection_index`, `catalog_index` | acquisition context required |
| `pack_set_selected` | `catalog_index` | acquisition context stored as `pack` |
| `collection_card_created` | `card_form`, `catalog_show` | acquisition context optional |
| `repeat_maintenance_saved` | `card_form` | acquisition context optional |
| `value_surface_engaged` | `collection_index`, `card_show` | value intent required; acquisition context optional |

- **Normalization:** device class SHALL normalize to `mobile`, `tablet`, `desktop`, or `unknown`, with any other value stored as `unknown`; acquisition context to `single_card`, `pack`, `manual`, or none; value intent to `collection_overview`, `highest_value_sort`, `card_detail`, or none.
- **Metadata:** only typed metadata members SHALL be stored, under the reference application's snake_case keys: `from` (`catalog_index`), `setCode` as `set_code` (trimmed, uppercased, 1–32 characters), `cardId` as `card_id`, `catalogPrintId` as `catalog_print_id`, `quantity` (the whole group's copy count, positive), `saveMode` as `save_mode` (`save` or `save_and_add_another`, default `save`), and `sort` (`value_desc`). Unknown metadata members MUST be dropped.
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

### Requirement: Target Product Access Administration

The target application SHALL let an internal administrator look up and change a user's product access through session routes under the internal-administrator policy and the application request protection, and SHALL provide a recovery command that grants the analytics capability. Neither the routes nor the command use the analytics capability policy, and neither depends on the analytics shape gate, because they touch only users through the Accounts contracts.

- **Lookup:** `POST /app-api/admin/product-access/lookup` SHALL take an email in the body, never in the URL, trim and lowercase it, and refuse with `400` validation under `email` when it is blank, longer than 160 characters, or lacks the `@` sign or contains spaces, commas, or semicolons. A match SHALL return the user identifier, email, product tier, derived capabilities, and administrator status, whatever the user's confirmation state. No match SHALL return `404` `urn:grimoire:problem:account-not-found` without echoing the email.
- **Update:** `PATCH /app-api/admin/product-access/users/{userId}` SHALL require both product tier and administrator status and apply them through the Accounts access service under its administrator lock. An unknown tier MUST answer `400` under `productTier`; removing the final administrator MUST answer `400` under `isAdministrator` with "must leave at least one internal admin in the system" and change nothing; an unknown or malformed identifier MUST answer `404` `account-not-found`. A successful update SHALL return the updated subject, and SHALL report when the actor removed their own administrator status.
- **Effect:** a tier change SHALL take effect on the user's next request, through the persisted-tier policy, without a new sign-in.
- **Audit:** each update SHALL log the actor's and target's internal identifiers, the resulting tier and administrator status, and the outcome, and MUST NOT log an email.
- **Recovery command:** `grant-analytics <email>` SHALL set an existing user's tier to `premium`, exit `0` when it grants or the user already holds the tier (writing nothing in that case), exit `1` without writing for a blank, malformed, or unknown email, and exit `2` on a usage error. It MUST refuse before writing when the target-database marker does not name the current identity manifest version. It MUST NOT create users or change administrator status, and MUST report only the internal identifier. It replaces the reference application's analytics grant task.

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

- **WHEN** the operator runs `grant-analytics` for an existing free-tier user and then runs it again
- **THEN** the first run sets `premium` and exits `0`, and the second writes nothing and exits `0`

#### Scenario: Grant analytics for an unknown email

- **WHEN** the operator runs `grant-analytics` with an email that has no account
- **THEN** the command exits `1` and no user changes

### Requirement: Target Usage And Analytics-Snapshot Diagnostics

The target application SHALL serve `GET /app-api/admin/analytics/usage` under the internal-administrator policy with two independently loaded sources and one merged feed:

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
