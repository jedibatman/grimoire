# Operations

TL;DR: `/health/ready` tells you whether the app can serve, and the catalog, collection, deck, analytics, and playtest states tell you what to run next. Playtest sessions live only in the `web` process's memory, so any `web` restart ends them all. The `grimoire-app` stack on `http://localhost:4100` holds your real data: `pnpm reset` refuses to delete a database with users unless you pass `--discard-data`, which writes a backup to `.tmp/backups` first. The `grimoire-validate` stack on `http://localhost:4110` is always disposable. Start, stop, and validation commands are in [Development](../development/development.md). The normative behavior is in the `delivery-and-operability` main spec, especially [Separate Liveness, Readiness, and Catalog Compatibility](../../openspec/specs/delivery-and-operability/spec.md#requirement-separate-liveness-readiness-and-catalog-compatibility).

Commands below use the default `app` profile. Add `--profile validate` to any `pnpm` stack command to act on `grimoire-validate` instead, and replace `grimoire-app` with `grimoire-validate` in container, image, and network names (`grimoire-validate_default`) and port 4100 with 4110, including in `Identity__Issuer`.

## Health Endpoints

- `/health/live` reports process liveness only.
- `/health/ready` returns `200` once the readiness gate is open: the database is reachable, migrated, and accepted by the database guard, the identity shape matches, and both credentials exist and pass their audit. Otherwise it returns `503` with one of these `reasonCode` values:

| Reason Code | Meaning |
| --- | --- |
| `database_unreachable` | The platform database cannot be reached. |
| `migrations_out_of_date` | The database is reachable but pending: migrations not applied, no database marker, a missing credential, or `migrate` holding its lock. Run `migrate`, or let a running one finish; readiness recovers without a restart. |
| `readiness_probe_failed` | The readiness probe failed for another reason. |
| `database_refused` | The database guard, the identity shape, or the credential audit refused a reachable database. The `1205` event names the reason. |

The readiness body also carries `status`, `platform` (database and migration state), `catalog.state`, and `traceId`. `pnpm status` prints it.

Catalog state never makes readiness fail, so a clean database is ready with catalog `not_ready`. Readiness waits at most 2 seconds for the catalog check and reports `incompatible` if it has not answered, so a slow catalog query cannot hold up the health check. Readiness never depends on the worker: a stopped or unhealthy worker leaves web ready with the same catalog state. Worker liveness is its Compose process check, which `pnpm status` shows.

`/api/health` is the public lightweight check for API clients: anonymous, always `200` `{"status":"ok","service":"grimoire"}`, and it reports nothing about the database or the catalog. Use `/health/ready` to diagnose the app.

## Catalog States

The catalog state comes from the database alone. Catalog reads reuse one observation for up to 5 seconds, so a `migrate` run, a restored grant, or a completed import can take that long to show. The caller's credentials are checked before the catalog state:

- **Browser routes** (`/app-api/catalog/mtg/**`): an anonymous request gets `401` `urn:grimoire:problem:unauthenticated` with no catalog state. For a signed-in user, the routes answer `503` Problem Details (`urn:grimoire:problem:catalog-unavailable`) with `catalogState` and `catalogReason` members until the state is `available`.
- **Public routes** (`/api/v1/catalog/mtg/**`): a missing or invalid token gets `401` and a token without `catalog:read` gets `403`, both in the `errors` envelope. A valid token gets `503` `{"errors":{"detail":"The MTG catalog is unavailable. Run the migrate step, then the catalog bootstrap."}}` until the state is `available`. The envelope carries no state or reason. `/health/ready` and the request log (found through the `X-Trace-Id` header) carry the state; the browser route's `503` `catalogReason` member gives the reason.

| State | Reason | Meaning | Remedy |
| --- | --- | --- | --- |
| `available` | `catalog_available` | The catalog shape is current and the latest completed `mtg`/`scryfall`/`default_cards` import recorded sets. | None. Once you sign in, the catalog page shows results. |
| `not_ready` | `catalog_import_not_ready` | The shape is current, but no completed import with sets is recorded. This is the normal clean-start state. | Run `pnpm catalog:bootstrap` to import the committed seed ([Catalog Bootstrap](#catalog-bootstrap)), or `pnpm catalog:sync` to queue a snapshot that the worker imports ([Catalog Sync](#catalog-sync)). A failed or stalled import leaves the state unchanged ([Job And Import Recovery](#job-and-import-recovery)). |
| `absent` | `catalog_shape_absent` | `grimoire_platform.shape_versions` has no `catalog` row: `migrate` has not run its catalog shape step on this database. | Run `migrate` (`pnpm start` runs it). |
| `incompatible` | `catalog_shape_incompatible` | The `catalog` row names a manifest version other than the one this build expects (`v1`, from `CatalogShape.v1.json`). | Run `migrate`. It restamps the row when the tables match v1 and refuses otherwise. |
| `incompatible` | `catalog_marker_unverified`, `catalog_privilege_denied`, `catalog_probe_failed` | The database marker has not been verified for this server, the web role was refused a catalog read (`42501`), or the observation failed. | Run `migrate`, which reapplies the web-role grants, then check `/health/ready`. |

`migrate` creates the six catalog tables in `public` on a clean database, or verifies the current shape, then stamps the `catalog` row. A partial or mismatched table set makes `migrate` fail rather than fit the tables; the refusal names the differing object class. A grant lost after readiness passed turns catalog reads into the catalog-unavailable outcome with reason `catalog_privilege_denied`, never a `500`, until the grant is restored. If nothing else works, [Reset And Recovery](#reset-and-recovery) starts over.

## Collection States

The collection state comes from the database on every collection request, with no cache, so a fix shows on the next request. It is never a readiness input: `/health/ready` stays `200` and does not report it ([Collection Routes](../architecture.md#collection-routes)). The caller's credentials are checked first, so an anonymous browser request gets `401` `urn:grimoire:problem:unauthenticated`, and a missing or invalid token gets `401` and a token without `cards:read` or `cards:write` gets `403` in the `errors` envelope, all without the state. Past that check, while the collection is unavailable:

- **Browser routes** (`/app-api/collection/cards/**`, the import routes `/app-api/collection/import/{format}/preview` and `/apply`, the export routes `/app-api/collection/export/{format}` and `/app-api/collection/export/{format}/summary`, `/app-api/collection/owned-counts`, and `/app-api/collection/undo-add`) answer `503` Problem Details (`urn:grimoire:problem:collection-unavailable`) with a `collectionState` member, `absent` or `incompatible`, and no reason. An export answers it before any byte of the file. Every collection page except Quick Add (the Import And Export page included), and the add-print dialog, show an in-place unavailable state. Owned counts and Add One on the catalog pages show nothing, and Quick Add's options show no count. Quick Add, and an Add One pressed just before the collection went unavailable, say the card was not added because the collection is unavailable.
- **Public routes** (`/api/v1/cards/**` and the export route `/api/v1/collection/export/{format}`) answer `503` `{"errors":{"detail":"The collection is unavailable. Run the migrate step."}}`, with no state or reason; an export answers it before any byte of the file.

The reason is in the log: event `1720` (`absent`) or `1721` (`incompatible`) carries it, and the request event, found through the `X-Trace-Id` header on `/api/v1`, carries `collectionState`.

| State | Reason | Meaning | Remedy |
| --- | --- | --- | --- |
| `available` | `collection_available` | The database marker matches, the `collection` row names `v1`, and the `catalog` row names the catalog manifest this build expects (`v1`). | None. |
| `absent` | `collection_shape_absent` | `grimoire_platform.shape_versions` has no `collection` row: `migrate` has not run the collection shape step on this database. | Run `migrate` (`pnpm start` runs it). |
| `incompatible` | `collection_shape_incompatible` | The `collection` row names a version other than `v1`. | Run `migrate`. It restamps the row when `cards` matches v1 and refuses otherwise ([Collection Shape Refusals](#collection-shape-refusals)). |
| `incompatible` | `collection_catalog_shape_incompatible` | The `catalog` row is missing or names a manifest other than `v1`, so the catalog state is `absent` or `incompatible` as well. | Recover the catalog as [Catalog States](#catalog-states) describes; the collection recovers with it. |
| `incompatible` | `collection_marker_unverified`, `collection_probe_failed` | The database marker has not been verified for this server and database, or the shape rows could not be read. | Run `migrate`, then check `/health/ready`. |

Reload open browser tabs after deploying or rolling back a build that changes the browser create answer (`{data, added_copy_ids, print_copy_count}`): a tab loaded before the change reads a saved create as failed, and pressing again adds a second copy.

A write that finds the readiness gate shut partway through logs reason `collection_unavailable` and answers the same `503`. Catalog readiness does not matter here: with the catalog `not_ready`, the collection still lists, values unlinked or unpriced groups `missing_price`, and refuses an MTG create with a `catalog_print_id` field error because no print resolves. `pnpm verify` checks that every collection route answers an anonymous caller with `401` and no state, and that the `catalog` and `collection` rows both name `v1`.

## Collection Shape Refusals

`migrate`'s collection shape step creates `public.cards` on a database without it, or verifies an existing one exactly against `CollectionShape.v1.json`, then stamps the `collection` row ([Persistence And Database Roles](../architecture.md#persistence-and-database-roles)). It never alters an existing `cards`. Its checks also run in the read-only preflight, so a refusal comes before any step writes. Each refusal logs `1702` or `1703`, then `1205` with the same `reason` and `objectClass`, then `1900` `database_refused`, and `migrate` exits `1`.

| Event | Reason | Object Class | Cause |
| --- | --- | --- | --- |
| `1702` | `collection_shape_mismatch` | The first of `table`, `column`, `index`, `constraint`, `trigger`, `rule`, or `policy` that differs | An existing `cards` differs from v1, such as a `catalog_print_id` key that does not `SET NULL`, an extra index or trigger, or a renamed constraint. |
| `1702` | `collection_name_collision` | `index` or `type` | Before a create, another relation in `public` already holds the name of an index the create would add, or a standalone type is named `cards`. |
| `1703` | `collection_ownership` | `ownership` | The migration role does not own an existing `cards`, or, before a create, it neither owns nor holds `REFERENCES` on `users` or `catalog_prints`. A `catalog_prints` it can neither own nor reference is usually refused first by the catalog step's own ownership check. |

`migrate` created `cards`, so a refusal means someone changed it by hand. To recover:

- **A mismatch.** Find the differing object with `\d public.cards` in `psql` as the database administrator (`docker exec -it grimoire-app-db-1 psql -U postgres -d grimoire`), compare it with the manifest, and undo the change. On the `validate` profile, `pnpm reset --profile validate` is quicker.
- **Ownership.** Transfer `cards` to the migration role (`grimoire_migrator`), or before a create, give that role ownership of or `REFERENCES` on `users` and `catalog_prints`, then rerun `migrate`.
- **A name collision.** Rename or drop the colliding relation or type, then rerun `migrate`.

## Deck States

The deck state comes from `grimoire_platform.shape_versions` on every deck request, with no cache, and is never a readiness input ([Deck Routes](../architecture.md#deck-routes)). The session and request protection are checked first, so an anonymous request gets `401` without the state. Past that, while decks are unavailable, every `/app-api/decks/**` route answers `503` Problem Details (`urn:grimoire:problem:decks-unavailable`) with a `decksState` member, `absent` or `incompatible`, and every deck page shows an in-place unavailable state. Event `1804` logs the object class that failed.

| State | Object Class | Meaning | Remedy |
| --- | --- | --- | --- |
| `available` | | The `decks` row names `v1`, the `catalog` row names the catalog manifest this build expects (`v1`), and the database marker has been verified. | None. |
| `absent` | `decks_shape` | `shape_versions` has no `decks` row: `migrate` has not run the deck shape step on this database. | Run `migrate` (`pnpm start` runs it). |
| `incompatible` | `decks_shape` | The `decks` row names a version other than `v1`. | Run `migrate`. It stamps `v1` when the five tables match it and refuses otherwise (below). |
| `incompatible` | `catalog_shape` | The `catalog` row is missing or names a manifest other than `v1`. | Recover the catalog as [Catalog States](#catalog-states) describes; decks recover with it. |
| `incompatible` | `database_marker` | The database marker has not been verified for this server and database, so the readiness gate is shut. | Check `/health/ready` and follow its `reasonCode` ([Health Endpoints](#health-endpoints)). |
| `incompatible` | `probe` | The shape rows could not be read, for example after a lost grant. | Run `migrate`, which reapplies the web-role grants, then check `/health/ready`. |

Catalog readiness does not matter here: with the catalog `not_ready`, decks still list and render, and an import preview reports `catalog_not_synced`.

**Deck shape refusals.** `migrate`'s deck shape step creates the five deck and banlist tables on a database with none of them, or verifies all five exactly against `DeckShape.v1.json`, then stamps the `decks` row. It never alters a table it finds, and its checks also run in the read-only preflight, so a refusal comes before any step writes. Each refusal logs `1802` or `1803`, then `1205` with the same `reason` and `objectClass`, then `1900` `database_refused`, and `migrate` exits `1`.

| Event | Reason | Object Class | Cause |
| --- | --- | --- | --- |
| `1802` | `deck_shape_mismatch` | The differing object class, or `table` for a partial set | Some but not all five tables exist, or an existing table differs from v1. |
| `1802` | `deck_name_collision` | `index` or `type` | Before a create, another relation in `public` holds the name of an index the create would add, or a standalone type holds a table's name. |
| `1803` | `deck_ownership` | `ownership` | The migration role does not own an existing deck or banlist table, or it neither owns nor holds `REFERENCES` on `users`, `catalog_oracle_cards`, or `catalog_prints`. |

The recovery matches [Collection Shape Refusals](#collection-shape-refusals): undo the hand change (`\d public.decks` and the other four tables in `psql`), transfer ownership to `grimoire_migrator` or grant it `REFERENCES`, or rename or drop the colliding relation or type, then rerun `migrate`. On the `validate` profile, `pnpm reset --profile validate` is quicker.

## Analytics States

The analytics state comes from the database on every dashboard, product-event, and usage request, and on every capture, with no cache, and is never a readiness input ([Analytics Routes](../architecture.md#analytics-routes)). The session, policy, and request protection are checked first, so an anonymous request gets `401` without the state. Past that, while analytics is unavailable:

- `POST /app-api/analytics/dashboard`, `POST /app-api/analytics/events`, and the console's `GET /app-api/admin/analytics/usage` answer `503` Problem Details (`urn:grimoire:problem:analytics-unavailable`) with an `analyticsState` member, `absent` or `incompatible`. The dashboard sends the browser back to `/cards` with "Premium analytics could not be loaded right now. Please try again from your collection page.", and the console's usage section renders degraded.
- The capture after a collection write is skipped (event `2013`, with the state) and no retry is queued; the collection write itself succeeds. A queued retry's attempt fails with `analytics-unavailable` and retries ([Analytics Snapshot Retries](#analytics-snapshot-retries)).
- The product-access routes and `grant-analytics` do not depend on it: they touch only users.

The dashboard logs `2031` with the state as its stage, and product events log `2042` with the state. No log names which cause below made the state `incompatible`.

| State | Cause | Remedy |
| --- | --- | --- |
| `available` | The database marker matches this server and database, and the `analytics` row of `grimoire_platform.shape_versions` names `v1`. | None. |
| `absent` | There is no `analytics` row: `migrate` has not run the analytics shape step on this database. | Run `migrate` (`pnpm start` runs it). |
| `incompatible` | The `analytics` row names a version other than `v1`. | Run `migrate`. It restamps the row when the three tables match v1 and refuses otherwise (below). |
| `incompatible` | The database marker has not been verified for this server and database, so the readiness gate is shut, or the shape row could not be read, for example after a lost grant. | Check `/health/ready` and follow its `reasonCode` ([Health Endpoints](#health-endpoints)); run `migrate`, which reapplies the web-role grants. |

Catalog and collection readiness do not gate analytics. A dashboard load that captures needs the collection, though: while the collection is unavailable, the load answers `503` with `analyticsState` `collection-unavailable` and writes nothing, and a load whose capture fails for any other reason answers `capture-failed`. `pnpm verify` checks that the dashboard route answers an anonymous caller with `401` and no state, and that the `analytics` row names `v1`.

## Analytics Shape Refusals

`migrate`'s analytics shape step creates `collection_value_snapshots`, `collection_value_snapshot_positions`, and `product_events` on a database with none of them, or verifies all three exactly against `AnalyticsShape.v1.json`, then stamps the `analytics` row ([Persistence And Database Roles](../architecture.md#persistence-and-database-roles)). It never alters a table it finds, and has no upgrade path. Its checks also run in the read-only preflight, so a refusal comes before any step writes. Each refusal logs `2002` or `2003`, then `1205` with the same `reason` and `objectClass`, then `1900` `database_refused`, and `migrate` exits `1`.

| Event | Reason | Object Class | Cause |
| --- | --- | --- | --- |
| `2002` | `analytics_shape_mismatch` | The differing object class, or `table` for a partial set | Some but not all three tables exist, or an existing table differs from v1, such as an extra index, a changed column, or a foreign key that does not cascade. |
| `2002` | `analytics_name_collision` | `index` or `type` | Before a create, another relation in `public` holds the name of an index the create would add, or a standalone type holds a table's name. |
| `2003` | `analytics_ownership` | `ownership` | The migration role does not own an existing analytics table, or, before a create, it neither owns nor holds `REFERENCES` on `users`. |

The recovery matches [Collection Shape Refusals](#collection-shape-refusals): undo the hand change (`\d public.collection_value_snapshots` and the other two tables in `psql`), transfer ownership to `grimoire_migrator` or grant it `REFERENCES` on `users`, or rename or drop the colliding relation or type, then rerun `migrate`. The three tables hold the owner's snapshot history and product events, so on the `app` profile take a backup before dropping anything; on the `validate` profile, `pnpm reset --profile validate` is quicker.

## Analytics Snapshot Retries

After every committed collection create, update, or delete, the app captures the owner's snapshot for the current UTC day inline. When that capture fails, it rolls back, logs `2012` (warning) with the source and a fixed `stage` (`lock`, `read`, `collection-unavailable`, `write`, or `cancelled`), and queues one `analytics.snapshot_capture` job on the `analytics` queue for that owner and day (`2014`). A second failure the same day shares the job already waiting. If queueing fails too, it logs `2015` (error) and no retry is queued for that failure. Neither failure changes the collection write or its response.

The worker runs the job like any other ([Worker](#worker)), with five attempts and the usual backoff:

| Outcome | Events | Meaning |
| --- | --- | --- |
| Captured | `2010` or `2011`, then `1603` | The day's snapshot was written, and the job completed in the same transaction. |
| Expired | `2016`, then `1603` | The snapshot date is no longer the current UTC day, so it completed without capturing. Missed days are never caught up. |
| User missing | `2017`, then `1603` | The user was deleted, so it completed without capturing. |
| Attempt failed | `1604`, or `1605` after the fifth | The capture failed, or the analytics gate was shut (`2013`). The job's error is `AnalyticsSnapshotRetryException: <stage>`, with `analytics-unavailable` as the stage for a shut gate. |

To see them:

- `pnpm jobs list --queue analytics` lists the jobs with their state and attempt. It prints no job's arguments or partition. No console view lists these jobs, because their arguments and partition name the owner.
- The console's usage section counts **Waiting retries** (`available`, `scheduled`, or `retryable`) and **Abandoned retries** (`discarded`).

Retry and cancel do not apply to these jobs: `pnpm jobs retry` and `pnpm jobs cancel` exit `2` for them, and the console has no job page for them. Nothing needs to be run by hand. A discarded or expired retry leaves that day's snapshot as it was; the owner's next collection change captures again, and a dashboard load captures when the owner has no snapshot dated today. While the worker is down, the jobs wait as `available`, and any whose day has passed when it starts complete as expired. The daily prune deletes finished jobs after seven days; snapshots are never pruned.

## Playtest States

The playtest state comes from `grimoire_platform.shape_versions` on every `/app-api/playtests/**` request, with no cache, and is never a readiness input ([Playtest Routes](../architecture.md#playtest-routes)). The session and request protection are checked first, so an anonymous request gets `401` without the state. Past that, while playtesting is unavailable, every playtest route answers `503` Problem Details (`urn:grimoire:problem:playtest-unavailable`) with a `playtestState` member, `absent` or `incompatible`, and no readiness report. The page shows "Playtesting Not Set Up" or "Playtesting Not Readable", each telling you to run `migrate`. Event `2152` logs the route, the dependency (`rules`), and the state.

| State | Cause | Remedy |
| --- | --- | --- |
| `available` | The database marker matches this server and database, and the `rules` row names `v1`. | None. |
| `absent` | There is no `rules` row: `migrate` has not run the rules shape step on this database. | Run `migrate` (`pnpm start` runs it). |
| `absent` | The database marker has not been verified for this server and database, so the readiness gate is shut. | Check `/health/ready` and follow its `reasonCode` ([Health Endpoints](#health-endpoints)). |
| `incompatible` | The `rules` row names a version other than `v1`. | Run `migrate`. It restamps the row when both ruleset tables match v1 and refuses otherwise (below). |
| `incompatible` | The shape rows could not be read, for example after a lost grant. | Run `migrate`, which reapplies the web-role grants, then check `/health/ready`. |

The playtester also depends on decks and the catalog. Every deck read goes through the Decks contracts, so a shut deck gate answers `503` `decks-unavailable` ([Deck States](#deck-states)), and catalog facts that cannot be read answer `503` `catalog-unavailable` on the readiness and start routes; `2152` names `decks` or `catalog` as the dependency.

**Readiness blockers.** With the state `available`, a table can still be blocked. The readiness panel lists each blocker, and a start answers `422` `playtest-not-ready` with the same report:

| Blocker | Scope | Remedy |
| --- | --- | --- |
| `ruleset_missing` | Table | No completed ruleset exists. Load one with `pnpm rules:ingest` ([Rules And Banlist Ingest](#rules-and-banlist-ingest)). |
| `banlist_snapshot_missing` | Table | No completed Commander banlist snapshot exists. Load one with `pnpm banlist:ingest`. |
| `banlist_unresolved_entries` | Table | The latest banlist has entries that matched no Oracle card or several. Fix the names in the snapshot file, or sync the catalog, then ingest a new snapshot. Readiness uses the latest completed Commander snapshot by `effectiveDate` (undated last), then by ingestion time, so give the new one a date no earlier than the old one's. |
| `catalog_insufficient` | Table | The catalog is not `available`. Follow [Catalog States](#catalog-states). |
| `banlist_violation`, `unsupported_card_capabilities`, and the Commander validation codes | Deck | Edit the deck, or pick another opponent. Unsupported cards are ones the rules engine cannot play yet; `pnpm playtest:coverage` lists them ([Playtest Coverage](#playtest-coverage)). If every card is unsupported, see [Rules Support Manifest](#rules-support-manifest). |

## Rules Shape Refusals

`migrate`'s rules shape step (order 900) creates `mtg_rulesets` and `mtg_rule_entries` on a database with neither, or verifies both exactly against `RulesShape.v1.json`, then stamps the `rules` row ([Persistence And Database Roles](../architecture.md#persistence-and-database-roles)). It never alters a table it finds, and its checks also run in the read-only preflight, so a refusal comes before any step writes. Each refusal logs `2172` or `2173`, then `1205` with the same `reason` and `objectClass`, then `1900` `database_refused`, and `migrate` exits `1`.

| Event | Reason | Object Class | Cause |
| --- | --- | --- | --- |
| `2172` | `rules_shape_mismatch` | The differing object class, or `table` for a partial set | One ruleset table exists without the other, or an existing table differs from v1. |
| `2172` | `rules_name_collision` | `index` or `type` | Before a create, another relation in `public` holds the name of an index the create would add, or a standalone type holds a table's name. |
| `2173` | `rules_ownership` | `ownership` | The migration role does not own an existing ruleset table. |

The rules text shape step (order 950) runs right after it. It creates `mtg_rule_texts` where the table is missing, including on a database that already holds rulesets, or verifies it exactly against `RulesTextShape.v1.json`, then stamps the `rules_text` row. It logs `2174` when it created the table and `2175` when it verified it. It never alters a table it finds, its checks run in the same read-only preflight, and each refusal logs `2176` or `2177`, then `1205` and `1900`, and `migrate` exits `1`:

| Event | Reason | Object Class | Cause |
| --- | --- | --- | --- |
| `2176` | `rules_text_shape_mismatch` | The differing object class | The existing `mtg_rule_texts` differs from v1. A text table left behind when the ruleset tables were dropped has lost its foreign key, so it is refused as `constraint`. |
| `2176` | `rules_text_name_collision` | `index` or `type` | Before a create, another relation in `public` holds the name of an index the create would add, or a standalone type holds the table's name. |
| `2177` | `rules_text_ownership` | `ownership` | The migration role does not own an existing `mtg_rule_texts`. |

The recovery matches [Collection Shape Refusals](#collection-shape-refusals): undo the hand change (`\d public.mtg_rulesets`, `\d public.mtg_rule_entries`, and `\d public.mtg_rule_texts` in `psql`), transfer ownership to `grimoire_migrator`, or rename or drop the colliding relation or type, then rerun `migrate`. The three tables hold the owner's ruleset rows and rules text, so on the `app` profile take a backup before dropping anything; on the `validate` profile, `pnpm reset --profile validate` is quicker.

## Glossary States

The glossary at `/glossary` and `/glossary/:id` never answers `503` for its own data: every rules and coverage state is reported in the body, and both pages keep their heading and controls ([Glossary Routes](../architecture.md#glossary-routes)). Its rules state is `meta.rules.state` on the list, and `rulesState` on the detail's `404` `mechanic-not-found`.

| Rules State | Cause | Remedy |
| --- | --- | --- |
| `available` | The latest completed ruleset has rules text. | None. |
| `no_ruleset` | No completed ruleset exists. | Download the rules file by hand into `.tmp/catalog-imports/` and run `pnpm rules:ingest --file <name> --rules-version <version> --effective-date <yyyy-mm-dd>` ([Rules And Banlist Ingest](#rules-and-banlist-ingest)). |
| `no_text` | The latest completed ruleset has no rules text: it came from `--url`, or it was stored by the previous parser (`structural-v1`) before this table existed. | Ingest the same hand-downloaded file with `--file`, repeating its version and date (below). |
| `unavailable` | The `rules` or `rules_text` row is missing or names another version, so no rules table is read. | Run `migrate` (`pnpm start` runs it), then follow [Rules Shape Refusals](#rules-shape-refusals) if it refuses. |

With rules `available`, the counts and example cards can still be missing:

- **Coverage unknown** (`meta.coverage.state` `unavailable`). Coverage counts come from the rules support snapshot: they are unknown while the catalog is not `available` ([Catalog States](#catalog-states)), while the support manifest is unavailable ([Rules Support Manifest](#rules-support-manifest)), after a failed snapshot build until its backoff passes ([Rules Support Snapshot](#rules-support-snapshot)), or after a lost privilege. Engine status and the rules text are still shown.
- **No example cards.** The detail's `examples.catalog_state` names the catalog state instead of cards while the catalog is not `available`; follow [Catalog States](#catalog-states).
- **Slow first read.** The first glossary read after a start or a catalog import waits for the snapshot build, as the Engine Coverage format pages do, and the page says the counts are being prepared. On the full seed that is about 4 seconds. A detail also waits for the keyword browse index, which builds alongside the snapshot after a start or an import, and again for the first detail of each new UTC day, which costs about 2 seconds once.

## Playtest Sessions

Playtest sessions live only in the memory of the one `web` process. Nothing about a session is written to the database, a file, or the browser, apart from the tab's opaque handle in the Session Storage entry `grimoire:playtest`. So:

- **Restart loss.** Stopping, restarting, or crashing `web` ends every session: `pnpm stop`, `pnpm reset`, any restart or recreation of the `web` container (such as `docker restart grimoire-app-web-1`), a crash, and in the native loop a backend restart or `dotnet watch` reload. Nothing is flushed on a graceful stop, and nothing catches up after a start. The next request with an old handle gets `404` `playtest-session-not-found`, and the page removes the handle, returns to setup, and announces "This playtest has ended. Check readiness and start again." A new start works at once.
- **One web process.** Two `web` processes behind one origin would split sessions at random, so every stack command that starts a container refuses a Compose configuration whose `web` declares `deploy.replicas` or `scale` other than one, or whose `worker` runs anything but the `worker` mode. The worker and the one-shot modes never hold sessions.
- **Expiry.** A session ends 2 hours after its owner's last request that found it, or 12 hours after it started, whichever comes first. Lookups check expiry at once, and a sweep every minute removes expired sessions. The limits are the `Playtesting:IdleTimeout` and `Playtesting:MaxLifetime` settings (`hh:mm:ss`), which Compose leaves at their defaults; each must be between 1 minute and 24 hours, or `web` fails at startup.
- **Caps.** A user holds at most 3 live sessions; a fourth start ends that user's least recently used one (`2101` with reason `evicted`). The process holds at most 16; a start beyond that answers `503` `playtest-capacity` with `Retry-After: 60` (`2102`), ends no one else's session, and the page says "Too many playtests are running right now. Try again in a minute."
- **Explicit end.** Leaving the playtest page, or signing out from it, sends `DELETE /app-api/playtests/sessions/{sessionId}`, which ends the session at once. A closed tab, or a sign-out in another tab, sends nothing, so its session waits for expiry or the user's cap.
- **Stale decks.** Before each action the server reloads all four decks. If one changed, was deleted, or stopped being Commander, it ends the session and answers `409` `playtest-stale`; the page returns to setup.

To end every session on purpose, restart `web` (`docker restart grimoire-app-web-1`). There is no command to list or end one session from the outside, and no log carries a session identifier.

## Rules Support Manifest

The rules engine plays a card only when the rules support manifest rates it Covered or Verified and its row still matches the card's catalog facts ([Platform Shape](../architecture.md#platform-shape)). The manifest is `rules_support_manifest.jsonl` in the catalog seed directory. The image carries it beside the seed bundle, at `/app/catalog-seed/mtg/`, copied from `src/catalog-seed/mtg/`, and `pnpm verify` checks that copy with the rest of the seed. `web` reads it once while it starts, before it serves requests, and each `playtest-coverage` run reads it once; the worker and the other modes never read it. Each process that reads it logs one event: `1500` when it loaded, or `1501` (warning) with a reason when it did not.

An unavailable manifest never stops `web` and never changes `/health/ready`. Until the next start, every card without a catalog blocker is unsupported with the reason `support_manifest_unavailable`: deck reports warn about those cards, every playtest table is blocked with `unsupported_card_capabilities`, and `pnpm playtest:coverage` reports them all as unsupported. The rules support routes answer `503` rules-support-unavailable with the `1501` reason, as the Problem Details `reason` member in the browser and as `errors.reason` on `/api/v1`, so the Engine Coverage page and the card detail region say which fix below applies.

| `1501` Reason | Cause | Remedy |
| --- | --- | --- |
| `manifest_missing` | The seed directory has no readable `rules_support_manifest.jsonl`: an image built without it, or a `Catalog:SeedDirectory` that names a directory without it. | Rebuild and start from a checkout that has the committed file (`pnpm start`), or remove the `Catalog:SeedDirectory` override. |
| `manifest_malformed` | The file is not a well-formed `rules-support-manifest-v2` file: it was damaged, edited, or is an older format. | Restore the committed file (`git restore src/catalog-seed/mtg/rules_support_manifest.jsonl`), then rebuild and start. With a `Catalog:SeedDirectory` override, check that it names an intact seed. |
| `manifest_version_mismatch` | The header names another parser version or grammar digest than the server's rules library: the manifest and the server came from different revisions. | Build the image from one clean revision. The rules tests keep the committed manifest in step with the code at every commit. |

The server reads the manifest only at start, so a fix takes effect when `web` starts again, which ends every playtest session ([Playtest Sessions](#playtest-sessions)). Check that the new start logged `1500`. Never edit or regenerate the manifest to clear the warning: it changes only in a reviewed change that runs the regeneration in [Rules Library Tests](../development/development.md#rules-library-tests).

With the manifest loaded, a card can still be unsupported for a reason of its own:

- `capability_not_covered`: the manifest rates the card `not_supported`; the engine cannot play it yet.
- `support_manifest_stale`: the card's catalog facts no longer match its row, because its text, parsed form, compile outcome, or lowered records changed. This usually follows a `pnpm catalog:sync` that brought newer Scryfall data than the committed seed. A change to legalities alone never makes a card stale.
- `capability_not_assessed`: the manifest has no row for the card, such as a card newer than the committed seed.

None of these is an operator fault. They clear when a reviewed change refreshes the seed and regenerates the manifest.

## Rules Support Snapshot

The Engine Coverage format pages and the three `rules-support/formats` routes read one in-memory snapshot of every card legal in at least one format, built for the latest completed catalog import ([Catalog Routes](../architecture.md#catalog-routes)). Card detail and the card route never use it.

- **Startup build.** `web` starts a build in the background once the manifest has loaded and the catalog is `available`, and, once the catalog is `available`, starts the glossary's keyword browse index build too, even when the manifest is unavailable; startup and `/health/ready` never wait for either. `Catalog:RulesSupport:BuildAtStartup` is on by default and covers both. Set `Catalog__RulesSupport__BuildAtStartup=false` on `web` to turn them off, and the first format request builds the snapshot instead, and the first glossary detail the index. Stopping `web` cancels and awaits both. The worker and the one-shot modes never build either.
- **Build time.** A full-seed build takes about 4 seconds on 2 CPUs (`1510` `elapsedMs`). That depends on the image's `DOTNET_TC_CallCountingDelayMs=0`: without it the .NET runtime holds back optimizing hot code while startup keeps compiling new methods, and the build takes about 7.5 seconds, with nothing failing. After any bump of the `aspnet` runtime image or the .NET SDK, rerun the glossary perf client with `--only first-list` ([`scripts/perf/README.md`](../../scripts/perf/README.md#mechanic-glossary)) and expect each restart round's `1510` in `snapshotBuilds` to be about 4 seconds (an entry from a build already running when the client started does not count).
- **Requests wait.** A format request after a newer completed import, or before the first build finishes, waits for the one build in flight, starting it if none runs. A full-seed build takes seconds, and the page says the counts may take a moment.
- **Logs.** Each build logs `1510` when built or `1511` when it failed ([Diagnostics](#diagnostics)). Stopping `web` cancels a build without a `1511`.
- **Failures are remembered.** A failed build is remembered for its import. Until a backoff passes, starting at 30 seconds and doubling with each further failure up to 15 minutes, format requests for that import get the same answer at once and start no build. A new completed import starts fresh.

| Answer | Cause | Remedy |
| --- | --- | --- |
| `503` rules-support-unavailable, reason `snapshot_failed` (`1511` outcome `snapshot_failed`) | The build failed for any reason other than a lost privilege, such as a dropped database connection. | Read the `1511` `errorType` and fix its cause. Retry from the page once the backoff passes, or restart `web` (`docker restart grimoire-app-web-1`), which clears the remembered failure but ends every playtest session ([Playtest Sessions](#playtest-sessions)). |
| `503` catalog-unavailable, reason `catalog_privilege_denied` (`1511` outcome `catalog_unavailable`) | The web role was refused a catalog read (`42501`) during the build. | Run `migrate`, which reapplies the web-role grants ([Catalog States](#catalog-states)), then retry after the backoff. |

## Catalog Replacement And Collection Copies

An import that drops a print that collection copies reference completes as usual; collection rows never make it refuse or warn. In its finalize transaction, `ON DELETE SET NULL` clears `catalog_print_id` on every affected copy of every owner ([Collection Mutations And Concurrency](../architecture.md#collection-mutations-and-concurrency)). No collection event is logged; the logs show only the import's own events, such as `1560` for a completed import.

- **What owners see.** The copies keep their rows, name, set code, collector number, finish, condition, notes, and timestamps, and form their own group apart from copies still linked to a print. That group is valued `missing_price` ("Unavailable" in the list) and adds nothing to the collection value.
- **Repair.** Editing the group in the browser sends the owner to the catalog search with the re-identification banner, to pick the matching print. Over `/api/v1`, an update of the group without a valid `catalog_print_id` gets `422` on that field and changes nothing. A later import that brings the print back does not relink the copies.
- **Held import previews.** A collection import preview held in the browser describes the catalog it was built from. Saving it after a replacement that changes how any row resolves answers stale (event `1732`, or `1754` for a Grimoire backup, reason `preview_fingerprint`), and the owner chooses the file again; nothing is written.
- **Concurrent saves.** A collection save in flight holds its print with a key-share lock, so finalize waits for that save to commit. If a save is aborted as a deadlock victim twice, it answers `409` (event `1714`) and the owner retries. If the import is ever the one aborted, it fails like any other failed import and retries ([Job And Import Recovery](#job-and-import-recovery)).

## Catalog Replacement And Deck Entries

An import that drops an Oracle card or print that decks reference normally completes. In its finalize transaction, entries and commanders naming a dropped Oracle card are deleted, a dropped exact print is cleared on entries and commanders, which keep their card, section, and quantity, and a banlist entry whose Oracle card is dropped keeps its row with no Oracle card ([Deck Routes](../architecture.md#deck-routes)). No deck event is logged.

**The collision.** A deck can hold several entries for the same card in the same section, one per exact print plus at most one with no print. If an import clears prints so that two of them end up with no print, the unique index `deck_entries_deck_id_section_oracle_card_id_index` forbids it. That happens when an entry with no print has a twin whose print the import drops, or when the import drops the prints of two twins at once. The whole import then rolls back: the previous catalog and every deck row stay as they were, the import's audit is `failed` with an error naming that index, and event `1561` is logged. A `catalog.refresh` job fails the same way on every retry until the deck changes. To recover:

1. Find the entries. The audit's error names only the index, not the deck. This read-only query, run as the database administrator, lists every deck, section, and card with more than one entry, with how many have no print and the prints the others name:

   ```bash
   docker exec grimoire-app-db-1 psql -U postgres -d grimoire -c "
     SELECT d.name AS deck, e.section, o.name AS card, count(*) AS entries,
       count(*) FILTER (WHERE e.catalog_print_id IS NULL) AS without_print,
       string_agg(p.set_code || ' ' || p.collector_number, ', ') AS prints
     FROM deck_entries e
     JOIN decks d ON d.id = e.deck_id
     JOIN catalog_oracle_cards o ON o.id = e.oracle_card_id
     LEFT JOIN catalog_prints p ON p.id = e.catalog_print_id
     GROUP BY e.deck_id, d.name, e.section, e.oracle_card_id, o.name
     HAVING count(*) > 1
     ORDER BY deck, card;"
   ```

   The colliding group is the one where the new catalog data drops one or more of the listed prints and would leave more than one entry with no print.
2. In that deck's workspace, of the group's entries that have no print or whose print the import drops, keep one: add the others' quantities to it, then remove them.
3. Rerun the import: `pnpm jobs retry <id>` for the failed refresh job ([Job And Import Recovery](#job-and-import-recovery)), or rerun the command that started it.

## Worker

The `worker` service runs the `worker` mode from the same image as web, as the web role, and serves no HTTP. It waits for the readiness gate, registers the four schedules, and starts the job scheduler; it is the only process that runs jobs ([Operations And Jobs](../architecture.md#operations-and-jobs)). Web, `catalog-sync`, and `jobs` only queue work for it.

- **Health.** Its Compose health check only checks that the process is alive. `pnpm status` shows its state, and `pnpm verify` also checks that its scheduler has a current check-in. Web readiness never depends on it ([Health Endpoints](#health-endpoints)).
- **Logs.** Job events (`1600`–`1699`) and import, pricing, and signal events come from the worker. `pnpm logs` prints every container's logs; `docker logs grimoire-app-worker-1` prints only the worker's.
- **Stop and start.** `pnpm stop` stops it with web. A stop interrupts a running attempt. After the next start, the job records `worker stopped during attempt N` and retries, or is discarded if that was its fifth attempt. While the worker is down, queued jobs wait as `available`, and a schedule whose time passes creates no job; the next occurrence fires normally.
- **Start failure.** The worker retries a transient database error at start (event `1619`), then exits. Like web, it exits when the database guard refuses the database (`1205`, then `1900`).

## Diagnostics

Logs are single-line JSON on the console with UTC timestamps and fixed event IDs. Specs: [Structured Redacted Local Diagnostics](../../openspec/specs/delivery-and-operability/spec.md#requirement-structured-redacted-local-diagnostics) and, for the collection events (`1700`–`1799`), [Collection Diagnostics](../../openspec/specs/delivery-and-operability/spec.md#requirement-collection-diagnostics). The deck events (`1800`–`1899`) follow [Deck Diagnostics](../../openspec/specs/delivery-and-operability/spec.md#requirement-deck-diagnostics), the analytics events (`2000`–`2099`) [Analytics Diagnostics](../../openspec/specs/delivery-and-operability/spec.md#requirement-analytics-diagnostics), and the playtest events (`2100`–`2199`) [Playtest Diagnostics](../../openspec/specs/delivery-and-operability/spec.md#requirement-playtest-diagnostics).

| Event ID | Event |
| --- | --- |
| `1000` | Request completed |
| `1001` | Request failed |
| `1100`, `1101` | Process started, process stopping |
| `1200` | Platform migration completed |
| `1201` | Platform readiness probe failed |
| `1202` | Web-role privileges granted and the post-grant fact check passed |
| `1205` | Database refused, with a fixed `reason` and `objectClass` |
| `1206` | Readiness gate opened |
| `1207` | Readiness pending, with a fixed `reason` (logged when the reason changes) |
| `1208` | Database marker stamped (`created`, `restamped`, or `verified`) |
| `1209` | Credentials provisioned, with the number created by this run |
| `1210` | Catalog shape refused by `migrate`'s catalog shape step, with a fixed `reason`, the differing `objectClass`, and the expected `manifestVersion`; it precedes the `1205` for the same refusal |
| `1400` | `AccountAccessRequested`: an access request was accepted, with outcome `sent` or `suppressed` (the per-email mail cap) |
| `1401` | `AccountMagicLinkConsumed`: outcome `signed_in`, `confirmed`, `invalid`, or `refused_mixed_state` (an unconfirmed user with a stored password) |
| `1402` | `AccountSessionIssued`: a browser session was created, with its authentication method |
| `1403` | `AccountSessionReissued`: a session at least 7 days old was reissued under a new key |
| `1404` | `AccountSessionEnded`: a logout request (`DELETE /app-api/account/session`) |
| `1405` | `IdentityRateLimited` (warning): an identity limit refused a request; the route names it (`identity-access-requests`, `identity-password-sessions`, `identity-password-failures`, `identity-email-change-requests`, `identity-external-starts`, `identity-external-approval-previews`, or `accounts-oauth-token`) |
| `1406` | `AccountMailUndelivered` (warning): account mail was dropped because no mail adapter is configured outside the Development preview |
| `1407` | `AccountSessionsPruned`: expired sessions and one-time tokens were deleted, with both counts; a failed run logs a warning with outcome `failed` and zero counts |
| `1408` | `AccountPasswordSignIn`: outcome `signed_in`, `signed_in_rehashed`, or `invalid` |
| `1409` | `AccountPasswordReplaced`: a password was replaced and the user's other sessions and links revoked |
| `1410` | `AccountEmailChange`: outcome `requested`, `confirmed`, `invalid`, or `session_gone` |
| `1411` | `AccountLocaleChanged`: a locale preference was saved |
| `1412` | `AccountAdministratorPromoted`: a `promote-admin` outcome, `promoted` or `already_administrator`, or `user_not_found` as a warning |
| `1413` | `AccountAccessUpdated`: an administrator-status or product-tier update, from the console's product-access section or `grant-analytics`, with the user ID and outcome `updated`, `unchanged`, `user_not_found`, `final_administrator`, or `unknown_product_tier` |
| `1414` | `AccountExternalStart`: an external sign-in or link start, with the provider slug, the intent (`login` or `link`), and an outcome such as `redirected`, `unknown_provider`, `antiforgery`, `reauthentication_required`, or `provider_unreachable` |
| `1415` | `AccountExternalCallbackFailed` (warning): a provider callback or discovery document was refused, with a fixed reason: `failed`, `issuer_mismatch` (the discovery issuer is not the configured `Authority`), `response_invalid` (not a GET with only a `code` or `error`), `state_replayed`, `state_expired`, `state_unconsumed`, `state_store_full`, `claims_too_large`, `ticket_invalid`, or `ticket_store_full`. The underlying error is never logged. |
| `1416` | `AccountExternalCompleted`: a completed external ceremony, with an outcome such as `signed_in`, `provisioned`, `approval_sent`, `approval_suppressed` (the approval mail cap), `linked`, or a refusal such as `email_unverified`, `owned_elsewhere`, or `provider_mismatch` (an identity stored under another provider) |
| `1417` | `AccountExternalApproval`: an approval preview or consumption, such as `previewed`, `approved`, `invalid`, or `provider_mismatch` |
| `1418` | `AccountExternalIdentityUnlinked`: outcome `unlinked`, `not_found`, `last_sign_in_method`, or `session_gone` |
| `1419` | `ProviderClientsReconciled`: `migrate` reconciled the client manifest, with outcome `reconciled` or `unchanged` and the counts created, updated, rotated, and unchanged; never a client ID or secret |
| `1420` | `ProviderEntriesPruned`: the hourly pruning removed provider tokens and authorizations, with both counts; a failed run logs a warning with outcome `failed` and zero counts |
| `1430` | `AuthorizationGranted`: a signed-in browser got an authorization code, with the client ID and user ID |
| `1431` | `AuthorizationContinuationStored`: an authorization request was kept and the browser sent to sign-in, with outcome `sign_in_required`, `prompt_login`, or `max_age_expired` (the last two also signed the session out) |
| `1432` | `AuthorizationLoginRequired`: a `prompt=none` request got `login_required` |
| `1433` | `AuthorizationResumed`: `/openid/authorize/continue` sent the browser back to its stored request |
| `1434` | `AuthorizationRefused` (warning): an authorization request was refused. The local error page logs a fixed refusal (`request_too_large`, `repeated_parameter`, `continuation_missing`, `continuation_invalid`, or `continuation_expired`) or the OAuth error code, such as `invalid_request` for an unknown client or redirect URI; `invalid_max_age` is a malformed `max_age` returned to the client as `invalid_request` |
| `1500`–`1599` | Catalog operations block, in sub-blocks: catalog support (`1500`–`1509`), rules support snapshots (`1510`–`1519`), administrator actions (`1520`–`1549`), ingestion (`1550`–`1579`), and recurring work (`1580`–`1599`). |
| `1500`, `1501` | The rules support manifest, once in each process that reads it: loaded, with the format, parser version, and card and row counts (`1500`); or unavailable, with the reason `manifest_missing`, `manifest_malformed`, or `manifest_version_mismatch` and the header's parser version and grammar digest, each `none` when the file has no readable header (`1501`, warning) ([Rules Support Manifest](#rules-support-manifest)) |
| `1510`, `1511` | The rules support format snapshot, from `web`: built, with the import id, card count, and elapsed time (`1510`); or failed, with the import id, the failure count for that import, the backoff in seconds, the outcome `snapshot_failed` or `catalog_unavailable`, the `errorType` token, and elapsed time (`1511`, error) ([Rules Support Snapshot](#rules-support-snapshot)) |
| `1520`–`1525` | Administrator actions on either transport or from `catalog-sync`: an import enqueued, rejected with its field names, or refused for its body (`1520`–`1522`); a pricing refresh enqueued or refused because the catalog is not ready (`1523`, `1524`); and the console loaded, with each section's degraded flag (`1525`) |
| `1550`–`1565` | Catalog ingestion: a bulk file downloaded or reused from the cache, an import path refused, and a card source streamed (`1550`–`1553`); a seed refresh completed or failed, and the embedded symbology copy updated (`1554`–`1556`); an import started, skipped, a no-op, completed, or failed (`1557`–`1561`); a catalog write-lock wait that expired, an import, pricing refresh, or signal evaluation refused because the catalog shape is absent, incompatible, or unverified (no audit row is written), and the write lock acquired (`1562`–`1564`); and a failed `catalog-bootstrap` run (`1565`) |
| `1580`–`1586` | Recurring catalog work: a pricing refresh completed, skipped, or failed (`1580`–`1582`); a signal decision (`1583`); a degraded console section (`1584`); stale audits failed by the console's stale scan (`1585`); and a stale scan that failed while the console still loaded (`1586`) |
| `1600`–`1619` | Jobs, from the worker and the job store (the block runs to `1699`): enqueued or reused (`1600`, `1601`), claimed, completed, retry scheduled, discarded, and cancelled (`1602`–`1606`), a stopped attempt recorded, a trigger reconciled, and jobs pruned (`1607`–`1609`), an administrator action with its actor (`1610`), a skipped fire, an interrupted or lost attempt, and the worker started (`1611`–`1614`), a final write that failed after its retries (with the attempt and retry count), a failed reconciler phase (with the phase), and stale jobs discarded (`1615`–`1617`), an errored Quartz trigger removed by the reconciler (`1618`), and a worker start retried after a transient database error (`1619`) |
| `1700`–`1703` | Collection shape step, with the expected `manifestVersion`: created (`1700`), verified (`1701`), refused with a fixed `reason` and the differing `objectClass` (`1702`), and refused for `ownership` (`1703`). A refusal precedes the `1205` for the same refusal ([Collection Shape Refusals](#collection-shape-refusals)) |
| `1710`–`1716` | Collection mutations, with the transport (`api_v1` or `app_api`) and kind (`create`, `update`, or `delete`): committed, with copies added and removed, the resulting group size, and elapsed time (`1710`); refused by validation, with the field keys only (`1711`); a mutation observer that threw after the commit, with the exception type (`1712`, warning); a retry after a deadlock or a failed re-verification, with the attempt and reason `deadlock` or `reverify` (`1713`); retries exhausted and answered with the `409` collection conflict (`1714`, warning); the addressed copy not found (`1715`); and the print-lock backstop, a print foreign-key failure answered as the `catalog_print_id` field error (`1716`, warning). A deadlock retry and an exhausted retry of an exact add undo log `1713` and `1714` with kind `undo_add`, and those of a Grimoire backup import apply with kind `backup` |
| `1720`, `1721` | Collection unavailable on either transport, as warnings, with the transport and a fixed `reason`: state `absent` (`1720`) or `incompatible` (`1721`) ([Collection States](#collection-states)) |
| `1730`–`1732` | Collection import of a ManaBox CSV file, with route `collection_import` and counts only (rows read, importable, and skipped, and the skipped-row issue codes as a `code:count` list) and elapsed time; `1730` and `1732` add the file-level issue codes: a preview, with its completeness (`1730`); an apply committed, with the copies added (`1731`); and an apply refused as `stale`, with the reason `preview_fingerprint` or `catalog_reference`, or as `incomplete` (`1732`). Names, set codes, numbers, identifiers, and file text are never logged. A deadlock retry and an exhausted retry log `1713` and `1714` with kind `import` |
| `1740`, `1741` | Collection lookups and undo, with counts and field keys only: an exact add undo, with the distinct copies requested, removed, kept as changed, and missing, and elapsed time, whether or not it removed a copy (`1740`); a refused search, owned count, or undo request, with the route (`list`, `owned_counts`, or `undo_add`) and the failing field keys (`1741`). Search text, names, set codes, numbers, and identifiers are never logged |
| `1750`–`1754` | Collection export and Grimoire backup import, with tokens and counts only. An export, with route `collection_export`, the `format` (`grimoire-backup` or `manabox-csv`), and the transport (`api_v1` or `app_api`): written in full, with the copies written (for ManaBox CSV, the sum of its rows' quantities), the copies the format left out, and elapsed time (`1750`); or aborted after its headers were sent, with the reason `database`, `write_timeout`, or `client_disconnected`, the copies flushed before the abort, and elapsed time (`1751`, warning). A backup import, with route `collection_import`, the `mode` (`merge` or `replace`), and, except on `1754`, the `account` match and the `ids` it writes: a preview, with its completeness, `account` `same`, `none`, `other`, or `unknown` (the header was not read, its version is not 1, or its `account` is invalid), `ids` `file`, `new`, or `unknown`, the seven totals (copies read, to create, to update, unchanged, kept newer, skipped, and to delete), the row issue codes as a `code:count` list, the file-level issue code, and elapsed time (`1752`); an apply that ended, whether or not it wrote, with `account` `same`, `none`, or `other`, `ids` `file` or `new`, the created, updated, deleted, unchanged, kept-newer, and skipped counts, and elapsed time (`1753`); and an apply refused as `stale`, with the reason `preview_fingerprint` or `catalog_reference`, or as `incomplete` (`1754`). `ids` is `new` for another account's file and for a file naming no account imported with "Add every copy as new", else `file`. The `account` field is the match token, never the marker, and no event says whether an insert met an id another account holds. The export summary and the export-running header log nothing. `1755`–`1759` stay reserved |
| `1800`–`1803` | Deck shape step, with the expected `manifestVersion`: created (`1800`), verified (`1801`), refused with a fixed `reason` (`deck_shape_mismatch` or `deck_name_collision`) and the differing `objectClass` (`1802`), and refused for `deck_ownership` (`1803`). A refusal precedes the `1205` for the same refusal |
| `1804` | Deck feature unavailable (warning), with the transport (`app_api` or `contract`, a published Decks contract), the state (`absent` or `incompatible`), and the object class that failed: `decks_shape`, `catalog_shape`, `database_marker`, or `probe`. The browser gets `503` `decks-unavailable` with the same state |
| `1820`–`1825` | Deck editing: a deck created, with whether it imported a list (`1820`), updated (`1821`), or deleted (`1822`); an entry added, updated, or removed, with its section (`1823`); a commander designated or removed, with the commander count (`1824`); and a deadlock retried once, with the mutation kind and the retry's outcome, `committed`, `stale`, or `conflict` (`1825`, warning) |
| `1850`–`1853` | Deck import: a preview, with the mode, the source (`text`, `file`, or `create`), completeness, row count, and error and warning counts (`1850`); an apply or create-with-import committed, with the mode and the inserted, updated, and deleted counts (`1851`); an apply or create-with-import rejected as stale, with the reason `deck_fingerprint`, `preview_fingerprint`, `catalog_reference`, or `deadlock` (`1852`); and one rejected as incomplete, with the error count (`1853`). `1854`–`1879` stay reserved for import events, and `1880`–`1899` are unused |
| `2000`–`2003` | Analytics shape step, with the expected `manifestVersion`: created (`2000`), verified (`2001`), refused with a fixed `reason` (`analytics_shape_mismatch` or `analytics_name_collision`) and the differing `objectClass` (`2002`), and refused for `analytics_ownership` (`2003`). A refusal precedes the `1205` for the same refusal ([Analytics Shape Refusals](#analytics-shape-refusals)) |
| `2010`–`2017` | Snapshot capture, each with the capture source, snapshot date, group count, and elapsed time: captured (`2010`), refreshed an existing day (`2011`), failed with a `stage` and exception type (`2012`, warning), skipped because analytics is unavailable, with the state (`2013`, warning), a retry queued (`2014`) or its queueing failed (`2015`, error), and a retry that expired (`2016`) or found its user missing (`2017`) ([Analytics Snapshot Retries](#analytics-snapshot-retries)) |
| `2030`, `2031` | Dashboard loaded, with the snapshot status and history length (`2030`); load failed, with the stage (`2031`, warning) |
| `2040`–`2042` | Product events: recorded, with only the event name, surface, device class, acquisition context, and value intent (`2040`); rejected, with the reason and failing field keys only (`2041`); refused because analytics is unavailable, with the state (`2042`, warning) |
| `2050`, `2051` | Console product access: a lookup outcome, `found`, `not_found`, or `invalid` (`2050`); an update outcome, with the actor's and the affected user's internal identifiers, the resulting tier and administrator status, and whether the actor removed their own administrator status (`2051`) |
| `2060` | A usage source failed or timed out, with the source name (warning) |
| `2070`–`2072` | `grant-analytics`: granted (`2070`) or already premium (`2071`), with the internal user ID, or no such user (`2072`, warning) ([Analytics Grant](#analytics-grant)) |
| `2100`–`2103` | Playtest session store, each with the live count: a session started, with the user's live count, whether it evicted one, the AI policy and capability versions, and a fingerprint prefix (`2100`); ended, with the reason `deleted`, `idle_expired`, `lifetime_expired`, `evicted`, or `stale` and its age (`2101`); a start refused at the global cap (`2102`, warning); and a sweep, with the count removed (`2103`, debug) ([Playtest Sessions](#playtest-sessions)) |
| `2120`–`2126` | Playtest commands: applied, with the stop reason and AI step count (`2120`); rejected, with the reason code (`2121`); a state conflict or gate timeout, with the cause (`2122`); stale, with the stale deck count (`2123`); a reused command identifier (`2124`, warning); a replayed command (`2125`); and an AI advance, with its steps, stop reason, policy version, and any error code (`2126`) |
| `2150`–`2152` | Playtest readiness and start: readiness evaluated, with the table and deck blocker counts (`2150`); a request rejected, with the reason, such as an opponent check (`2151`); and a dependency unavailable, with the route, the dependency (`rules`, `decks`, or `catalog`), and its state (`2152`, warning) ([Playtest States](#playtest-states)) |
| `2170`–`2173` | Rules shape step, with the manifest version: created (`2170`), verified (`2171`), refused with a fixed `reason` (`rules_shape_mismatch` or `rules_name_collision`) and the differing `objectClass` (`2172`), and refused for `rules_ownership` (`2173`). A refusal precedes the `1205` for the same refusal ([Playtest States](#playtest-states)) |
| `2174`–`2177` | Rules text shape step, with the manifest version: created (`2174`), verified (`2175`), refused with a fixed `reason` (`rules_text_shape_mismatch` or `rules_text_name_collision`) and the differing `objectClass` (`2176`), and refused for `rules_text_ownership` (`2177`). A refusal precedes the `1205` for the same refusal ([Rules Shape Refusals](#rules-shape-refusals)) |
| `2180`–`2184` | Ingest commands: `rules-ingest` completed, with the source kind, the rule, heading, and text-row counts, and the outcome `completed` or, for text added to an existing ruleset, `text_added` (`2180`), stored as failed provenance (`2181`, warning), or refused with a reason such as `unavailable` (`2182`, warning); `banlist-ingest` completed, with the entry, unresolved, ambiguous, and category counts (`2183`), or refused (`2184`, warning) ([Rules And Banlist Ingest](#rules-and-banlist-ingest)) |
| `2190`, `2191` | `playtest-coverage` completed, with the mode and card, unsupported, and group counts (`2190`), or refused, with the mode and reason (`2191`, warning) ([Playtest Coverage](#playtest-coverage)) |
| `1900` | Process failure, written to standard error |

- Identity events (`1400`–`1420` and `1430`–`1434`) log under the `Grimoire.Server.Identity` category at information level unless marked as warnings; `1419` is written by `migrate` under its client step's own category. They never carry an email, token, code, cookie, key material, or request parameter apart from the validated client ID. The OpenID Connect handler's own log category is silenced, because its errors carry upstream exception text, and the `OpenIddict` and `Microsoft.IdentityModel` categories log only warnings and errors.
- Catalog and job events carry, where they apply, the job id, kind, queue, attempt, audit id, counts, and elapsed time. They never carry job arguments or other payloads, file contents, a server-local path beyond its base name, set codes beyond the bounded signal summary, or connection details. The support manifest events (in `src/backend/Grimoire.Server/Infrastructure/Diagnostics/DiagnosticEvents.CatalogSupport.cs`) name the file only by its base name and carry no card data. The snapshot events (in `src/backend/Grimoire.Server/Infrastructure/Diagnostics/DiagnosticEvents.CatalogRulesSupport.cs`) carry no card name, card identifier, filter value, or Oracle text. Job events log under the `Grimoire.Server.Jobs` category.
- Request events carry `traceId`, the route template, an outcome (`success`, `client_error`, `server_error`, or `cancelled`), `elapsedMs`, `catalogState`, and `collectionState`. A catalog read on either transport, refused or not, logs only this one event, with the catalog state it saw; nothing logs the search text, filter values, identifiers, or catalog payloads. A collection request records the collection state once its gate has been consulted, so a request refused for its credentials carries none.
- Collection events never carry a card name, set code, collector number, note, card, copy, print, or owner identifier, an account marker, a submitted value, a request body, or file content.
- Deck events (in `src/backend/Grimoire.Server/Infrastructure/Diagnostics/DiagnosticEvents.Decks.cs`) carry the trace identifier, a fixed outcome, the elapsed time, and otherwise only counts, flags, and tokens from closed sets. They never carry import text, a file name or its contents, a card, deck, or note text, an Oracle card, print, deck, or owner identifier, or a fingerprint.
- Analytics events (in `src/backend/Grimoire.Server/Infrastructure/Diagnostics/DiagnosticEvents.Analytics.cs`) never carry an email, a card name, set code, collector number, note, card, print, or owner identifier, a monetary amount, an event metadata value, or a request body. The only user identifiers they carry are the actor and affected user of a product-access update (`2051`) and the user a `grant-analytics` run granted (`2070`, `2071`).
- Playtest events (in `src/backend/Grimoire.Server/Infrastructure/Diagnostics/DiagnosticEvents.Playtesting.cs`) carry the trace identifier, the route, a fixed outcome, the elapsed time, counts, tokens from closed sets, the AI policy and capability versions, and at most a 12-character prefix of the session fingerprint. They never carry a session, deck, card, or action identifier, a deck or card name, a seed, a choice value, a state hash, a read model, rules text, a URL beyond its host, or a file path beyond its base name. The playtest commands write their logs to standard error.
- Every `/api/v1/**` and `/api/health` response carries an `X-Trace-Id` header holding the request event's `traceId`, so a public client can quote it while the `errors` envelope stays free of diagnostics.
- A process failure (`1900`) carries a fixed reason: `migration_connection_missing`, `migration_web_role_missing` (`migrate` without `Platform:WebRole`), `database_refused` (the database guard, the identity shape, or the credential audit refused the database, at startup or after it), `migration_failed`, `promotion_failed` (any other `promote-admin` failure, such as an unreachable database), `grant_failed` (any other `grant-analytics` failure), `configuration_invalid` (including a `migrate` flag such as `--restamp-database-marker` passed to another mode, and any `migrate` argument that is neither one of its flags nor a configuration key, such as a retired flag), `client_manifest_invalid` (`migrate` found no usable `Identity:Issuer`, a malformed client, or an unset secret variable, before any change, or a stored confidential client declared public, before writing any client), or `startup_failed`.
- A credential-audit refusal (`1205` with reason `credential_audit_failed`) names the failed check as its object class, for example `signing_unprotect`, `encryption_key_size`, or `jwks_key_id`, never key material.
- EF Core, Npgsql, static-file, and exception-middleware logging is silenced. When the Data Protection key ring cannot load (for example before the first `migrate`), its warning carries only a fixed message and SQLSTATE, not the Npgsql exception. Logs never include request bodies, cookies, tokens, connection strings, or catalog rows.
- Every failure response outside `/api/v1`, except the OAuth and OpenID Connect protocol errors and the local authorization error page, is RFC 9457 Problem Details with a `traceId` that matches the log, a fixed `type`, and a fixed `instance` URN. Unhandled exceptions become a redacted `500`. The writer falls back to `application/problem+json` even for an `Accept: text/html` request.
- `/api/v1` failures use the `errors` envelope. An unhandled exception there returns `500` `{"errors":{"detail":"Internal Server Error"}}`, still logged as `1001` with the `traceId` from `X-Trace-Id`.
- The generated OpenAPI documents are the wire authority for these responses: `src/backend/Grimoire.Server/openapi/grimoire.json` for the application routes and `src/backend/Grimoire.Server/openapi/grimoire-public.json` for `/api/health` and `/api/v1`.

## Reset And Recovery

Spec: [Local Reset and Recovery Boundaries](../../openspec/specs/delivery-and-operability/spec.md#requirement-local-reset-and-recovery-boundaries).

The two profiles treat data differently:

- **`grimoire-app` holds your data.** Its volumes, `grimoire-app-pgdata` (the database) and `grimoire-app-catalog-cache` (the worker's download cache), are labelled `grimoire.disposable=false`. Only `pnpm reset` deletes them, and only after the checks below.
- **`grimoire-validate` is disposable.** Its volumes, `grimoire-validate-pgdata` and `grimoire-validate-catalog-cache`, are labelled `grimoire.disposable=true`. `pnpm reset --profile validate` and `pnpm validate` delete both with no users check, and so do a direct `node scripts/stack/stack.mjs restart-gates` run, whose last phase resets them, and a direct `node scripts/stack/stack.mjs validate-lane stack` run, which is `validate`'s Compose lane.

`pnpm reset` in the `app` profile works like this:

| Command | What Happens |
| --- | --- |
| `pnpm reset` | Starts only `db` and counts the users. With none (or no database or users table yet), it deletes both volumes and starts clean. With any, it refuses and deletes nothing. If it cannot count, it refuses too. |
| `pnpm reset --discard-data` | Counts the users and, if there are any, first writes a `pg_dump -Fc` backup of the `grimoire` database to `.tmp/backups/<UTC timestamp>.dump`, such as `.tmp/backups/20261123T171500Z.dump`. It checks that the file is not empty, then deletes both volumes and starts clean. A failed or empty backup deletes nothing. |
| `pnpm reset --discard-data --no-backup` | Deletes both volumes without counting users or taking a backup, whether or not the database can start. Use it only for a database that cannot start; nothing can bring that data back. |

`--no-backup` without `--discard-data` is refused. Counting users starts the `db` service; a refused reset leaves it running, so run `pnpm stop` afterwards if the stack was stopped before. Every reset also runs the [stack guards](../development/development.md#stack-guards) first.

- `pnpm stop` stops web and the worker and never deletes a volume.
- No stack command deletes or changes the host import directory `.tmp/catalog-imports`; web and worker mount it read-only.
- The catalog and the jobs live in the database, so a reset discards them with everything else; run `pnpm catalog:bootstrap` afterward to load the seed again. Rulesets and banlist snapshots go too ([Rules And Banlist Ingest](#rules-and-banlist-ingest)).
- Playtest sessions are not in the database or any volume: every stop, reset, or `web` restart ends them, and no backup or restore brings them back ([Playtest Sessions](#playtest-sessions)).
- If a re-stamp (`--restamp-database-marker`) fails its post-grant fact check, the marker stays re-stamped and web stays pending until you fix the offending grant and rerun `migrate`.
- Dropping and recreating the database while web runs with its readiness gate open needs a web restart; web checks the database again only while the gate is closed.
- To undo a code change, check out the previous revision and run `pnpm start`. `migrate` never alters a shape it did not create, so a revision whose manifests differ refuses the database rather than damage it; restore a backup taken under that revision instead.
- To leave no local trace, run `pnpm stop` and `pnpm stop --profile validate`, then `docker volume rm` the four volumes above and `docker image rm grimoire-app:local grimoire-validate:local`, and delete `.tmp/backups`. That deletes your data with no backup.

### Restoring A Backup

A collection backup file (`.grimoirebackup`), which the Import And Export page downloads, is not this kind of backup: it holds one owner's copies, and the owner restores it in the app. A `pg_dump` database backup holds the whole database, including the Data Protection key ring and the identity credentials, so handle it as a secret; an operator restores it as below. It keeps each account's `users.id`, and with it the account's backup marker, so the owner's collection backups still match their account after a restore. The restored database was stamped on another PostgreSQL server (the old volume), so it needs a re-stamp before the app accepts it. From the repository root:

1. Reset to a clean stack. If the current database has users, `pnpm reset --discard-data` backs it up first.
2. Stop web and the worker, and drop the clean database:

   ```bash
   docker stop grimoire-app-web-1 grimoire-app-worker-1
   docker exec grimoire-app-db-1 dropdb -U postgres grimoire
   ```

3. Restore the backup, which recreates the database with its owner and grants:

   ```bash
   docker exec -i grimoire-app-db-1 pg_restore -U postgres --create --exit-on-error -d postgres \
     < .tmp/backups/<timestamp>.dump
   ```

4. Re-stamp it as [Re-Stamping A Restored Database](#re-stamping-a-restored-database) describes.
5. Start the stack: `pnpm start --no-build`. Then check `/health/ready` and sign in.

## Identity Credentials

The provider ([Identity Provider](../architecture.md#identity-provider)) signs with one RSA-3072 key using RS512 and encrypts codes and refresh tokens with one AES-256 key. Both live in `grimoire_identity.credentials`, with their private material protected by the Data Protection key ring in `grimoire_platform.data_protection_keys`, so a dump of the database alone can forge cookies and tokens. `migrate` creates each key only when none exists, and web never creates one. Web audits both before its readiness gate opens and refuses the database if the audit fails ([Health Endpoints](#health-endpoints)). Because the keys live in the database, key identifiers and refresh tokens survive web restarts; sessions do too. Web reads the keys once, when its gate opens, so changing the rows needs a web restart.

No rotation command ships. To replace both keys, which rejects every access and refresh token issued before, run these from the repository root:

1. Stop web and the worker, leaving the database running. Deleting the rows under a running web is not enough, because it keeps the keys it read. In the native loop, stop the `http` profile instead.

   ```bash
   docker stop grimoire-app-web-1 grimoire-app-worker-1
   ```

2. Delete the rows as the database administrator:

   ```bash
   docker exec grimoire-app-db-1 psql -U postgres -d grimoire -c 'DELETE FROM grimoire_identity.credentials;'
   ```

3. Run `migrate`, then start web: `pnpm start --no-build` does both, or run the `migrate` and then the `http` launch profile.

Browser sessions survive the rotation. A reset also produces new keys, along with everything else in the volume.

- **Client secrets.** A confidential client names the environment variable that holds its secret ([Configuring Local Clients](../development/development.md#configuring-local-clients)), and the client store keeps only a hash. To rotate it, stop web, change the variable, rerun `migrate`, and start web again. A web left running can issue a token under the old secret while `migrate`'s transaction is open, and that token survives. In one transaction, `migrate` revokes that client's authorizations and tokens first and replaces the hash last, so the old secret and everything issued under it stop working at once; a failed rotation leaves that client unchanged, and the next run repeats it. `migrate` fails with `client_manifest_invalid` while the variable is unset, and Compose passes no such variable to the `migrate` service.
- **Issuer.** Registered redirect URIs resolve against the `Identity:Issuer` that `migrate` reads, so after changing the issuer, rerun `migrate` with the value web uses. Compose sets `Identity__Issuer` to the profile's origin, `http://localhost:4100` or `http://localhost:4110`, on both `migrate` and `web`.
- **Expired key ring.** Web reads the credentials before its readiness gate opens, while nothing may write. If Data Protection wants a new key at that moment (there is no usable default key, or the default key has about 72 hours or less left with no successor), the write is refused, and web refuses the database with `1205` `credential_audit_failed` (object class `signing_unprotect` or `encryption_unprotect`) and exits. A web that uses Data Protection in that period adds the successor itself, so this follows a long stop or an idle web, about 87 days after the newest key was created. To recover, stop web, run `migrate`, which loads the key ring with write access so Data Protection adds the key it wants, then start web soon after. `pnpm start` runs `migrate` before web; in the native loop, run the `migrate` and then the `http` launch profile. Nothing is deleted, and the credentials and their key identifiers stay the same.

### Database Identity

Every runtime mode that writes to the database runs the database guard first; the read-only preflight below does not. The guard identifies a database by the server's `system_identifier` and the database name so another host alias for the same database does not hide it, and compares it with the identity stamped on the `grimoire_platform.database_marker` row ([Persistence And Database Roles](../architecture.md#persistence-and-database-roles)). Each refusal logs `1205` with a fixed reason, then `1900` `database_refused`, and changes nothing:

- `identity_unreadable`: the server identity cannot be read.
- `migration_role_superuser`: `migrate` connected as a superuser, or as a session whose login role is one.
- `unmarked_public_schema`: the database has no marker but its `public` schema holds a table, view, materialized view, sequence, or foreign table. `migrate` creates only on an empty `public` schema, and stamps the marker in the same transaction as the identity tables.
- `marker_missing`: web stays pending until `migrate` runs; a writing one-shot mode refuses.
- `marker_mismatch`: the marker names another server or database, as after a restore.
- `marker_version_unsupported` or `identity_shape_mismatch`: the marker's manifest version or the identity tables differ from the manifest.

- **Preflight.** `migrate --print-database-identity` opens a read-only session on the migration connection, runs no migration or guard rule, writes nothing, and prints `<server-identity>:<database>`. It works on any database, marked or not.
- **Session check.** A re-stamp takes the `migrate` lock, then refuses with `database_busy` while any other client session is connected to the database. Stop web and the worker first. An autovacuum worker can cause the same refusal; retry.

#### Re-Stamping A Restored Database

A database restored from a backup onto another server, which includes a new volume, or under another database name, no longer matches its marker: web and `migrate` refuse it with `marker_mismatch`. To accept it, run `migrate` from the app image on the project's network, with web and the worker stopped and the database running.

Set `GRIMOIRE_MIGRATOR_PASSWORD` and `GRIMOIRE_WEB_PASSWORD` in your shell to the values the stack uses: your overrides, or the local-only defaults in `compose.yml`. Then print the identity and re-stamp with exactly that value:

```bash
docker run --rm --network grimoire-app_default \
  -e ASPNETCORE_ENVIRONMENT=Development \
  -e ConnectionStrings__Platform="Host=db;Port=5432;Database=grimoire;Username=grimoire_web;Password=$GRIMOIRE_WEB_PASSWORD" \
  -e ConnectionStrings__PlatformMigrations="Host=db;Port=5432;Database=grimoire;Username=grimoire_migrator;Password=$GRIMOIRE_MIGRATOR_PASSWORD" \
  -e Platform__WebRole=grimoire_web \
  -e Identity__Issuer=http://localhost:4100 \
  grimoire-app:local migrate --print-database-identity
```

Run the same command again with `migrate --restamp-database-marker <server-identity>:<database>` in place of the last line's `migrate --print-database-identity`, then start the stack with `pnpm start --no-build`.

The re-stamp records the previous identity, verifies the identity shape, and logs `1208` `restamped`. It then runs the remaining `migrate` steps, including the grants and the post-grant fact check, which a restore onto another server needs. It refuses with `restamp_marker_missing` when there is no marker, `restamp_identity_mismatch` when the value differs from the printed identity, and `identity_shape_mismatch` when the identity tables differ from the manifest. [Reset And Recovery](#reset-and-recovery) covers a re-stamp whose fact check fails.

## Identity Administration

`promote-admin` grants internal-administrator status to an existing confirmed user; it is how a clean database gets its first administrator. It runs as the web role behind the database guard, then checks the marker's manifest version and the identity shape before it writes. With the stack running (`pnpm start`), run it in the web container:

```bash
docker exec grimoire-app-web-1 dotnet Grimoire.Server.dll promote-admin --email <address>
```

In the native loop, with the database up and `migrate` run, use the `http` launch profile instead:

```bash
dotnet run --project src/backend/Grimoire.Server --launch-profile http -- promote-admin --email <address>
```

| Exit Code | Meaning |
| --- | --- |
| `0` | The user was promoted or was already an administrator (event `1412`). |
| `2` | No confirmed user has that email; nothing changed. Sign in once with a magic link to confirm the account, then rerun. |
| `1` | A process failure (`1900`): `configuration_invalid` for a missing or repeated `--email`, `database_refused` when the guard, marker version, or identity shape refuses the database, or `promotion_failed` otherwise. Nothing changed. |

Logs never include the email. There is no demotion command.

## Analytics Grant

`grant-analytics` grants the `premium` product tier, which opens the analytics dashboard at `/analytics`, to an existing account. It is the recovery path when no administrator can use the console's product-access section. It runs as the web role behind the database guard, then checks the marker's manifest version and the identity shape before it writes, exactly as `promote-admin` does. Unlike `promote-admin`, it finds the account in any confirmation state. It never creates a user or changes administrator status. With the stack running, run it in the web container:

```bash
docker exec grimoire-app-web-1 dotnet Grimoire.Server.dll grant-analytics --email <address>
```

In the native loop, with the database up and `migrate` run:

```bash
dotnet run --project src/backend/Grimoire.Server --launch-profile http -- grant-analytics --email <address>
```

| Exit Code | Meaning |
| --- | --- |
| `0` | The tier was granted (events `1413` `updated` and `2070`), or the account was already premium and nothing was written (`1413` `unchanged` and `2071`). |
| `2` | No account has that email; nothing changed (`2072`). |
| `1` | A process failure (`1900`): `configuration_invalid` for a missing or repeated `--email`, `database_refused` when the guard, marker version, or identity shape refuses the database, or `grant_failed` otherwise. Nothing changed. |

Logs carry the internal user ID, never the email. The tier applies on the user's next request: the dashboard's policy and the session status both read it from the stored user. To take the tier away, an administrator sets it to `free` in the console's product-access section; no command does.

## Catalog Bootstrap

`catalog-bootstrap` imports the committed seed bundle (`src/catalog-seed/mtg`) into the catalog inline. It runs as the web role behind the database guard and writes import audits but no job row. It is a no-op when the latest completed import is a full `default_cards` snapshot or a seed whose provenance matches the bundle; `--force` reimports.

With Compose:

```bash
pnpm catalog:bootstrap [--force] [--no-build]
```

It builds the profile's image unless `--no-build` is given, then runs a one-shot, removed `web` container in `catalog-bootstrap` mode. Compose starts `db` and runs `migrate` first, so it works whether or not the stack is up. The container reads the image's copy of the bundle at `/app/catalog-seed/mtg`, publishes no port, and mounts no cache. The script exits with the container's code. `pnpm verify` checks that the image's seed copy matches the committed one.

In the native loop, with the database up and `migrate` run:

```bash
dotnet run --project src/backend/Grimoire.Server --launch-profile http -- catalog-bootstrap [--force]
```

| Exit Code | Meaning |
| --- | --- |
| `0` | The seed was imported (event `1560`), or the run was a no-op (`1559`). |
| `1` | The import failed (`1561`, then `1565`), including a catalog write-lock wait that expired (`1562`), or a process failure (`1900`), such as `database_refused` when the guard refuses the database. |
| `2` | An argument other than `--force`; nothing ran. `pnpm catalog:bootstrap` also exits `2`, without calling Docker, for an argument other than `--force`, `--no-build`, or `--profile`. |

## Catalog Sync

`catalog-sync` checks its arguments with the same rules as the administrator import routes, then queues one snapshot `catalog.refresh` job as the web role, behind the database guard. It never runs the import; the worker does. While an incomplete snapshot refresh already holds the partition, it reports that job instead of adding one.

```bash
pnpm catalog:sync [--force] [--from-file <path>] [--sets-from-file <path>] [--no-build]
```

- Like `catalog-bootstrap`, it builds the image unless `--no-build` is given, then runs a one-shot, removed `web` container. Compose starts `db` and runs `migrate` first, but does not start the worker, so the job waits until one runs.
- Without a file, the worker downloads Scryfall's current `default_cards` bulk file and `/sets`. `--from-file` and `--sets-from-file` take container paths under `/imports`, the read-only mount of `.tmp/catalog-imports`, and each must be a regular file there.
- `--force` imports even when the source is unchanged since the latest completed snapshot, which otherwise ends in a `skipped` audit.
- It prints a one-line outcome and the job summary, as snake_case JSON, on standard output. Logs go to standard error.

A catalog older than a card's release still holds Scryfall's pre-release legality, which is not legal in every format. The card's detail page then shows "Legality isn't shown because the catalog data, from <date>, may predate this card's release on <date>. A catalog refresh will update it." in place of the legality table. A completed snapshot whose Scryfall data is dated after the release day clears it. The weekly snapshot job does that on its own, and `pnpm catalog:sync` does it now.

In the native loop, run `dotnet run --project src/backend/Grimoire.Server --launch-profile http -- catalog-sync` with the same options. The native loop sets no `Catalog:ImportDirectory`, so only the Scryfall form works there.

| Exit Code | Meaning |
| --- | --- |
| `0` | A job was queued (event `1600`), or the incomplete snapshot refresh was reused (`1601`). |
| `2` | Nothing was queued: an argument other than the three options, an option without its value, or a value that failed validation, such as a path outside `/imports`. The field errors go to standard error. |
| `1` | A process failure (`1900`), such as `database_refused` when the guard refuses the database. |

## Deck Legality For New Cards

Decks follow the same rule as the card page's notice above. Catalog withholds a card's legality from decks while it may still be Scryfall's pre-release placeholder: when none of the card's gameplay prints is released yet, or when the earliest stored release date of its released gameplay prints falls on or after the UTC day of the catalog data date. Otherwise decks get the stored legality, including when the data date is unknown.

While a card's legality is withheld:

- the deck workspace and its report show the card's legality as **Unavailable**, and the report counts its copies as unavailable rather than not legal;
- Commander validation gives the `commander_legality_unavailable` warning instead of a legality error, so that card alone does not make a Commander deck invalid.

Nothing in the deck needs fixing. A completed snapshot whose Scryfall data is dated after the release day brings the legality back: the weekly snapshot job does that on its own, and `pnpm catalog:sync` does it now.

## Job Commands

```bash
pnpm jobs list [--queue <queue>] [--state <state>]
pnpm jobs retry <id>
pnpm jobs cancel <id>
pnpm jobs run-schedule <name>
```

Each runs like `catalog-sync`, in a one-shot `web` container behind the database guard, as the web role, and accepts `--no-build`. Results go to standard output and logs to standard error. None of them runs a job.

- **`list`** prints at most 50 jobs of every kind, newest first, as a tab-separated table: id, kind, queue, state, attempt out of the maximum, and insertion time in UTC. `--state` must be one of `available`, `scheduled`, `executing`, `retryable`, `completed`, `discarded`, or `cancelled`; `--queue` takes a queue name such as `catalog_refresh`.
- **`retry`** and **`cancel`** apply the console's recovery with actor `cli` (event `1610`), to `catalog.refresh` and `catalog.pricing_refresh` jobs only. Retry takes a `retryable` or `discarded` job, makes it `available`, allows one more attempt if it used them all, and fires it now. Cancel takes an `available` or `scheduled` job and removes its trigger.
- **`run-schedule`** fires one registered schedule now, through Quartz, with the schedule's stored data, so its job is queued under the same enqueue and partition rules as a cron fire and the next cron time does not move. The worker must be running: the command waits up to 60 seconds for it to run the fire, then prints the queued or reused job and its summary as camelCase JSON. The schedules are `weekly-snapshot`, `daily-pricing`, `daily-signal`, and `daily-prune` ([Operations And Jobs](../architecture.md#operations-and-jobs)); the worker registers them when it starts.

| Exit Code | Meaning |
| --- | --- |
| `0` | `list` printed its table, or `No jobs found.`; `retry` or `cancel` changed the job; `run-schedule` queued a job, or reused the incomplete job that held the partition before the fire. |
| `2` | Nothing changed: `retry` or `cancel` named a missing job, a job of another kind, or a job in an ineligible state; `run-schedule` named an unknown schedule and fired nothing; or the command was malformed, such as a missing subcommand, an unknown option, an unknown `--state`, or an id that is not a positive integer. |
| `1` | `run-schedule` got no result. Either no worker ran the fire within 60 seconds, so the fire was withdrawn and never runs later: start the worker (`pnpm start --no-build`) and rerun. Or the fire ran but queued no job, because the worker's enqueue failed: check the [worker log](#worker). Any command also exits `1` on a process failure (`1900`). |

## Job And Import Recovery

Retry and cancel work the same from a console job page (`/admin/jobs/:id`) and from `pnpm jobs`, and apply only to catalog and pricing refresh jobs. `pnpm jobs list --queue catalog_refresh` finds a job's id. [Operations And Jobs](../architecture.md#operations-and-jobs) has the retry, timeout, and recovery rules.

- **A failed import.** A failed attempt leaves the previous catalog in place and retries after a backoff. A failure while streaming or finalizing marks its audit `failed`. A failure while preparing the source, such as a Scryfall fetch, a download, or a file refused before streaming, leaves its audit `started` and unfinished; the job's error says why. After the fifth failure the job is `discarded`. Fix the cause, such as a bad file under `.tmp/catalog-imports`, then run `pnpm jobs retry <id>`.
- **An unwanted queued job.** Run `pnpm jobs cancel <id>` while it is `available` or `scheduled`. A job in any other state, running included, cannot be cancelled.
- **A stuck import.** A job stays `executing` while its attempt runs, for at most the one-hour attempt timeout. If the worker died mid-attempt, Quartz recovery on the next start, or the worker's reconciler five minutes after it sees the attempt lost, records `worker stopped during attempt N` (event `1607` names the path) and retries the job. The previous catalog stays in place, and the lost attempt's `started` audit stays unfinished. Opening the console also discards any catalog or pricing job that has been `executing` for more than two hours and fails its `started` audit (events `1617` and `1585`); retry it afterward.
- **The worker is down.** Queued jobs wait as `available`. `pnpm start --no-build` starts it again, and the backlog drains one job at a time per queue. A schedule missed while it was down is not made up; `pnpm jobs run-schedule <name>` runs one now.
- **Bootstrap gave up on the write lock.** `catalog-bootstrap` exits `1` after waiting 15 minutes for the catalog write lock (event `1562`) while a worker import or pricing refresh holds it. Wait for that job to finish (`pnpm jobs list --state executing`), then rerun.
- **Start over.** A reset deletes the database, with every job, audit, and account, and the catalog cache, then starts clean ([Reset And Recovery](#reset-and-recovery)). Run `pnpm catalog:bootstrap` afterward.

## Rules And Banlist Ingest

`rules-ingest` stores one Comprehensive Rules source, and `banlist-ingest` one banlist snapshot, for playtest readiness ([Playtest Commands](../architecture.md#playtest-commands)). Each runs like `catalog-sync`, in a one-shot, removed `web` container behind the database guard, as the web role, and accepts `--no-build`. Compose starts `db` and runs `migrate` first. Results go to standard output and logs to standard error.

```bash
pnpm rules:ingest (--file <name> | --url <https-url>) [--rules-version <v>] [--effective-date <yyyy-mm-dd>]
pnpm banlist:ingest --file <name>
```

- **Files.** Put the file under `.tmp/catalog-imports` on the host and name it relative to `/imports`, usually by its base name; an absolute path must lie inside `/imports`. The file must be a regular file of at most 10 MiB, and a link or `..` that leaves the directory is refused. The native loop sets no `Playtesting:ImportDirectory`, so it refuses every `--file`.
- **Rules from a URL.** `--url` must be HTTPS with no user info; the fetch has a 30-second timeout and a 10 MiB limit, and a fetch that fails stores nothing. Only the URL's host is ever logged.
- **What is stored.** `rules-ingest` stores the source's provenance and SHA-256 and its structural entries (rule numbers, titles, and depth). A `--file` source also stores each rule's text and examples, one `mtg_rule_texts` row per entry, for the glossary; a `--url` source stores the structure only, so the glossary reads it as `no_text`. The parser (`structural-v2`) skips the file's table of contents and drops the end-of-file glossary, so each rule is stored from its line in the rules body. Without `--rules-version`, the version is the SHA-256. A source that does not parse, or that holds an entry, text, or example the table cannot store, is kept as `failed` provenance with no entries, which readiness ignores. Output and events carry counts only, never rules text. `banlist-ingest` reads a `banlist-snapshot-v1` JSON file: the game `format` (readiness uses only `commander` snapshots), an optional `effectiveDate`, `entries` of `sourceName`, and optional source and restriction members (`tests/Fixtures/playtest/e2e-ingest/banlist.json` is a small example). It resolves each name against the catalog's Oracle cards, so ingest a banlist after the catalog is `available`.
- **Duplicates.** The same rules source (the same SHA-256 and parser version), or a banlist snapshot with the same format and fingerprint, is refused with exit `2`; nothing is written. One exception: a `--file` of the same bytes as a completed ruleset that has no text, such as one fetched by `--url`, adds that ruleset's text rows and changes nothing else. It prints `Added rule text to completed ruleset …` and logs `2180` with the outcome `text_added`. When two such runs race, one adds the text and the other exits `2`.
- **Re-ingest after an upgrade.** A ruleset stored before rules text existed reads as `no_text`. Ingest the same file again with `--file`, repeating the `--rules-version` and `--effective-date` given the first time, because without them the version falls back to the SHA-256. The new parser version makes it a new source, so it is stored as a new completed ruleset that becomes the latest; the old one is kept. Playtest sessions started afterwards record `structural-v2` in their ruleset manifest and so a different snapshot digest from earlier sessions, though the rules engine is unchanged; running sessions keep theirs.

| Exit Code | `rules-ingest` | `banlist-ingest` |
| --- | --- | --- |
| `0` | Stored as `completed` (event `2180`). | Stored (`2183`). |
| `1` | Stored as `failed` provenance, such as a source that does not parse (`2181`), or an unexpected failure (`1900`). | An unexpected failure (`1900`). |
| `2` | Nothing written: a malformed argument, a file or URL refused, a failed fetch, or a duplicate (`2182`). | Nothing written: a malformed argument, a refused file, an invalid snapshot, or a duplicate (`2184`). |
| `3` | Nothing read or written: the database guard refused the database, or the `rules` or `rules_text` row is not `v1`; the message names the shape ([Playtest States](#playtest-states)). | Nothing read or written: the guard refused the database, or the `rules`, `decks`, or `catalog` row is not current. |

**Imported rows.** The owner's ruleset rows and banlists were imported into `grimoire-app` before any ingest ran there ([Owner Data Import](#owner-data-import)). Both commands add rows beside the imported ones.

## Playtest Coverage

`playtest-coverage` reports which cards the rules engine can play, as capability groups with supported and unsupported counts. It runs like the ingest commands, but on read-only database sessions, and writes no row and no file.

```bash
pnpm playtest:coverage --user-email <e> --human-deck-id <id> --opponent-deck-id <id> --opponent-deck-id <id> --opponent-deck-id <id> [--json <path>]
pnpm playtest:coverage --commander-catalog [--json <path>]
```

- **Table mode** builds the same readiness and coverage as a playtest start of that user's four decks, with the same opponent checks. The summary names seats (`p1 (human)`, `p2 (ai)`, and so on) with their unsupported card counts, never decks.
- **Catalog mode** covers every Oracle card whose stored Commander legality is `legal`.
- **Output.** Without `--json`, the compact summary goes to standard output. With `--json <path>`, the container prints only the report JSON on standard output, the summary goes to standard error, and the wrapper streams the report into a temporary file beside that host path. It renames the file over the path only when the run succeeds and the file parses as JSON, so the catalog report (about 97 MB) arrives whole. A report too large to check as JSON in one string (about 512 MiB) is not written. A run interrupted with Ctrl+C can leave `<path>.<pid>.tmp` behind; delete it. The container never writes a file.

| Exit Code | Meaning |
| --- | --- |
| `0` | The report was printed (event `2190`). |
| `2` | Nothing printed: a malformed argument, no user with that email (the message never repeats it), the human deck not found, or an opponent check failed (`2191`). |
| `3` | The database guard refused the database, or the `decks`, `catalog`, or `rules` shape is unavailable (`2191`). |

## Owner Data Import

The owner's data was imported into `grimoire-app` once, one table group at a time, by a one-time import tool that has since been deleted: `identity`, `catalog`, `collection`, `decks`, and `banlists` on 2026-11-24, and `analytics` and `rules` on 2026-11-25. Every group came from the same backup of the owner's old database and passed its verification with matching row counts and digests, and no group was skipped. The old database's sessions, sign-in links, OAuth tables, job tables, and migration ledger were left out by design: users signed in again, and the app declares its own clients and runs its own jobs.

| Group | Tables |
| --- | --- |
| `identity` | `users`, `external_identities` |
| `catalog` | `catalog_imports`, `catalog_sets`, `catalog_oracle_cards`, `catalog_prints`, `catalog_pricing_refreshes`, `catalog_refresh_signal_evaluations` |
| `collection` | `cards` |
| `decks` | `decks`, `deck_entries`, `deck_commanders` |
| `banlists` | `mtg_banlist_snapshots`, `mtg_banlist_entries` |
| `analytics` | `collection_value_snapshots`, `collection_value_snapshot_positions`, `product_events` |
| `rules` | `mtg_rulesets`, `mtg_rule_entries` |

Nothing is left to import, and nothing here can restore the old data: by the owner's decision on 2026-11-25, the old database, its volume, and the import dumps were deleted. The only remaining copies are backups the owner holds outside the repository. The tool is in Git history, removed by the [`migrate-commander-playtesting`](../../openspec/changes/archive/2026-11-25-migrate-commander-playtesting/) change.

## Local Security Boundary

- Every port binds to loopback: Compose publishes the `app` profile's database on `127.0.0.1:55433` and web on `127.0.0.1:4100`, and the `validate` profile's on `127.0.0.1:55434` and `127.0.0.1:4110`. The native `http` profile listens on `localhost:4110`, and Vite on `127.0.0.1:5173`.
- The default database passwords in `compose.yml` are local-only and protect nothing beyond this machine. Override them with `GRIMOIRE_DB_ADMIN_PASSWORD`, `GRIMOIRE_MIGRATOR_PASSWORD`, and `GRIMOIRE_WEB_PASSWORD`; the stack script never reads the repository `.env`.
- Compose runs the app in the Development environment, which turns on the `/dev/mailbox` mail preview. The preview shows every sign-in link, so anyone who can reach the web port can sign in as any account; that is why the ports stay on loopback. Host filtering accepts only `localhost`, `127.0.0.1`, and the `Identity:Issuer` host, so a DNS-rebinding page in your browser gets `400` instead of reaching `/dev/mailbox` or `/app-api/**`. Startup refuses the preview in any other environment.
- Backups under `.tmp/backups` hold the key ring and credentials as well as your data. `.tmp` is ignored by Git and kept out of the image build context; keep backups off shared storage.
