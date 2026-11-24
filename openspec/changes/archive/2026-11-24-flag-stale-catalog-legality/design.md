## Context

Legality on the catalog detail page comes from the Oracle concept's stored Scryfall payload (`legalities`), mapped to thirteen formats by `LegalityProductRule`. The page shows the list once any family print is released (`hasReleasedGameplayPrint` in `src/frontend/src/features/catalog/prints.ts`, using each print's server-computed `is_released` from `ReleaseStatusProductRule`), and a release-pending explanation otherwise.

Scryfall publishes a card before its release with every format `not_legal`, and changes that on release. Grimoire only learns the change at its next completed catalog import. So when the latest import predates a card's release, the release-date rule turns the legality list on while the payload still holds the pre-release placeholder. On 2026-11-24 the owner saw exactly that: a June 2026 catalog showing cards released 2026-10-02 as Not legal everywhere.

Every completed import (seed, live snapshot, or local snapshot) replaces the whole catalog (the catalog ingestion requirement of `catalog-management`). So the latest completed MTG Scryfall `default_cards` import's `source_updated_at` is the provider publication time behind every Oracle and print row a detail read returns. Live imports record Scryfall's bulk `updated_at`, local files their modification time, and seeds the manifest's `source_updated_at`. It can be null only when a seed manifest leaves it out. `CatalogImportAuditReads.LatestSuccessful` already selects that import for readiness-adjacent reads and the console.

## Goals / Non-Goals

**Goals:**

- Stop presenting a pre-release legality placeholder as a released card's legality, and say why.
- Tell the reader how old the legality they are looking at is.
- Keep the rule cheap: one extra small read per Oracle-detail request, no schema change.

**Non-Goals:**

- Refreshing the catalog automatically, or changing the weekly snapshot or daily signal schedule.
- Per-row provenance. Every row comes from the same import, so one catalog-wide date is exact.
- Dating prices. The daily pricing refresh updates prices after an import, so they are usually newer than the catalog data date. The date line sits in the Legality region, not beside prices.
- Changing legality mapping, release status, search results, or any route's authorization.
- Deck reports. `DeckReportCalculator` also reads the stored `legalities`, so a deck report shows the same placeholder for a card the catalog has not caught up with. That is a deferred follow-up for the deck feature, not part of this change.

## Decisions

### 1. The date is the latest completed import's source update time

`catalog_data_as_of` is `source_updated_at` of the first row of `CatalogImportAuditReads.LatestSuccessful(context)` with no source-kind filter: completed MTG Scryfall `default_cards` imports, by `finished_at DESC` (nulls first, as PostgreSQL sorts them), then `inserted_at DESC`, then `id DESC`. The column is `timestamp(0) without time zone` holding UTC wall-clock time, so EF reads an unmarked `DateTime`; the value goes through `CatalogFreshness.Utc`, as the console's job summaries do, and the representation holds a `DateTimeOffset?` so the wire string always carries `+00:00`. It is null when that import has no source time or there is no completed import.

- Why not the console's snapshot freshness (`CatalogFreshness.Snapshot`)? It looks only at `snapshot` imports and dates them by `finished_at`. A seed also replaces the catalog, and the finish time says when Grimoire imported, not how old the data is. A June file imported in November would look current.
- Why not fall back to `finished_at` when the source time is null? `finished_at` is later than the data, so it would hide exactly the staleness this change exists to show. An unknown date keeps today's behavior instead (Decision 4).

### 2. Exposed on Oracle-card detail, on both transports

`CatalogOracleCardDetail` gains `catalog_data_as_of` (`DateTimeOffset?`, serialized as an ISO 8601 date-time with offset `+00:00`, such as `2026-06-14T23:30:00+00:00`, or null) and `catalog_data_as_of_display` (the instant's UTC date through `DateDisplayProductRule`, so `Jun 14, 2026` for `en-US` and `14 Jun 2026` for `en-GB`, or null). `CatalogReadService.GetCardAsync` reads the date in the same context after it finds the card, and skips the read when the card is absent. `CatalogPresenter.Detail` takes it as a parameter.

- Both transports already share the representation and service, so `GET /app-api/catalog/mtg/cards/{id}` (policy `AuthenticatedUser`) and `GET /api/v1/catalog/mtg/cards/{id}` (policy `ApiScope:catalog:read`) both carry it. The fields are additive. Scope check, readiness check, identifier check, and their order are unchanged.
- Why not a new browser-only route? The detail page already reads the card, an API caller judging legality needs the same date, and a new route would need its own policy, adapter, query, and states for no gain.
- Why not compute the verdict on the server? The verdict needs the card's earliest released gameplay print, which the detail read does not load. The grouped-prints read the page already makes has it, and the page already decides legality visibility from it. The server reports facts (the date, each print's `released_at` and `is_released`); the page combines them, as it does today.

### 3. The browser compares the data date with the earliest released gameplay print

`prints.ts` gains `legalityState(grouped, catalogDataAsOf)`:

- `release-pending` when no family print (base or variation, special prints excluded) has `is_released`;
- `refresh-pending` with that print when the data date is known and its UTC date (`YYYY-MM-DD`) is on or before the earliest `released_at` among released family prints that carry one;
- `current` otherwise, including an unknown data date.

- **Earliest, not featured.** The featured print can be a recent reprint of an old card. Comparing with the earliest released family print asks the right question: did Scryfall's data postdate the card's first release?
- **On or before, not strictly before.** Scryfall regenerates bulk data daily, and a file published on release day may still hold the pre-release placeholder. Being cautious costs at most one extra refresh cycle of notice for a card released on the data date. The other mistake, presenting placeholder legality as real, is the bug this change fixes. ISO dates compare correctly as strings.
- **Undated released prints.** A print's `is_released` can come from the payload's `released_at` while its wire `released_at` comes only from the stored column, so a released print can arrive without a date. `legalityState` skips such prints when finding the earliest release, and returns `current` when no released family print carries a date, so the notice never names a missing date.
- `hasReleasedGameplayPrint` stays and keeps driving the release badge.

### 4. Presentation

The Legality region (heading "Legality", `aria-labelledby` as today) shows whenever a released gameplay print exists:

- `current` with a known date: the table, then `Catalog data as of <catalog_data_as_of_display>.`
- `current` with an unknown date: the table only, as today.
- `refresh-pending`: no table, and in its place one paragraph: `Legality isn't shown because the catalog data, from <catalog_data_as_of_display>, may predate this card's release on <print.released_at_display>. A catalog refresh will update it.`

`release-pending` keeps the Release Pending region unchanged. The notice is static text in an existing landmark-labelled region, so it needs no live region. Styles reuse the panel's text tokens in both color schemes.

### 5. Tests and evidence

- **PostgreSQL read tests** (`CatalogReadPostgreSqlTests`): the fixture's latest completed import (`…002`, a seed whose null `finished_at` sorts first) has no source time, so detail reports both fields null even though older completed imports exist. A new fixture helper, `SetImportSourceUpdatedAtAsync(Guid, DateTime?)`, run as the migration role in the style of `SetLatestImportReadyAsync`, sets times on rows; tests restore them in `finally`. The read tests run one at a time in their own collection, so this is safe; the `CatalogReadTestHost` comment that the tests only read is updated. Cases:
  - `…002`'s time is reported, with `en-US` and `en-GB` display, while the older completed MTG Scryfall rows `…001` and `…004` hold later source times (this tells "latest completed import" apart from "largest source time");
  - later times on the fixture's `started`, `failed`, `skipped`, and other-provider rows are ignored;
  - with `…002` untimed and `…001` timed, the result is still null (no fallback to an older import or to `finished_at`);
  - an absent card makes no import read;
  - every statement is still a read.
- **Transport tests:** the contract tests' samples (`CatalogTransportTestHost`) carry both fields, and both transports' wire bodies carry them. `CatalogTransportPostgreSqlTests` asserts, against the real database, the exact wire string `2026-06-14T23:30:00+00:00` and `Jun 14, 2026` on both transports, because the read tests compare C# values and cannot see a missing offset. The public document test asserts both properties are string-or-null, and the regenerated OpenAPI documents pass the build-time drift check.
- **Vue unit tests** (`prints.test.ts`):
  - earliest-print selection ignores special prints and unreleased prints;
  - the boundary: data date one day before, equal to, and one day after the release date;
  - an unknown date is `current`;
  - an instant late on the UTC day still yields that UTC date;
  - released prints with no `released_at` are skipped, and with none dated the state is `current`, which the component test shows with the as-of line.
- **Vue component tests** (`app/catalog.test.ts`): the notice replaces the table, the as-of line appears with a known date (also when no released print carries a date), and nothing is added with an unknown date.
- **Browser tests:**
  - `catalog-states.e2e.ts` reshapes the real Lightning Bolt detail body with `catalog_data_as_of` before its first release and asserts the notice and the missing table;
  - the accessibility matrix gains the row "Legality pending refresh" (the same reshaped body on `/catalog/mtg/cards/{bolt}`) in every scheme and viewport project. The real Oracle detail row covers the unknown-date state.
  - The shared fixture SQL does not change, so no other suite's expectations move.
- **Gate:** `pnpm validate` passes.

### 6. Sequencing with `establish-canonical-app`

`establish-canonical-app` also modifies "Catalog Browse, Search, And Detail Experience" and "MTG Catalog Detail and Print Contracts", and is being archived concurrently. This change's MODIFIED text for both starts from that change's delta text, which is what the main specs will hold after its archive. So this change archives only after `establish-canonical-app`. That happened at `4daf77b` (2026-11-24); this branch is rebased onto it, and both MODIFIED requirements differ from the synced main specs only by the intended edits. If it archived first, its sync would land that change's wording early, and the later archive would then find its own delta already applied. Before archiving, diff each MODIFIED requirement against the main spec, and rebase it if the main text moved. This change edits no file under `openspec/changes/establish-canonical-app/`.

### 7. Ownership, slices, and archive

One contributor (this session) owns every file listed in the proposal's Impact. There are two slices, each committed with its task state:

1. the approved plan;
2. the implementation, tests, docs, review evidence, and validation.

Archive is normal spec sync. All three deltas are enduring.

## Risks / Trade-offs

- **[Release-day caution]** A card released on the data date shows the notice until the next import. → Accepted (Decision 3). The weekly snapshot, or `pnpm catalog:sync`, clears it.
- **[Scryfall changes legality later than release]** Bans and rotations can change legality after release. → The as-of line dates the table, so the reader can judge. Flagging every possible later change is out of scope.
- **[Local snapshot file times]** A local snapshot records the file's modification time, so a file copied or touched after Scryfall published it looks newer than its data, which can hide the notice. → Accepted: local imports are an operator tool, and the live snapshot and seed record Scryfall's own times.
- **[Seed manifest without a source time]** No date means no notice. → Today's committed manifest records one. The case is covered by a test that keeps today's behavior.
- **[Concurrent import between the two reads]** An import can finish between the card read and the date read. → The date can then be newer than the card row. Both reads are fresh at request time, and a refetch settles it. Not worth a transaction.

## Migration Plan

None. The fields are additive, there is no schema or data change, and rollback is a revert.

## Open Decisions

None.

## Plan Review Evidence

### Round 1 (2026-11-24)

The reviewer was an independent general-purpose subagent, which read the artifacts against the code. It found two material problems and five minor ones. All are incorporated.

- **Material: the wire value had no UTC offset.** The column is `timestamp(0) without time zone`. The field now goes through `CatalogFreshness.Utc` as a `DateTimeOffset?` (Decision 1), and a database-backed transport test asserts the exact `+00:00` wire string (Decision 5).
- **Material: the tests could not tell "latest completed import" apart from "largest source time".** The older completed rows `…001` and `…004` now hold later source times in the tests, and "Catalog Data Date" gains a matching scenario. Another test proves there is no fallback from an untimed latest import.
- **Minor: deck reports read the same legalities.** Recorded as a deferred follow-up in Non-Goals and the proposal.
- **Minor: a released print can arrive with no `released_at`.** `legalityState` skips undated prints and returns `current` when none has a date (Decision 3, the Vue delta, and a unit test).
- **Minor: the Impact list was missing files.** It now names `catalogFixtures.ts`, `CatalogTransportTestHost.cs`, `CatalogReadTestHost.cs` (its read-only comment), and the public document test.
- **Minor: spec gaps.** The Vue delta gains the unknown-date scenario. The Context no longer cites the "Target Catalog Ingestion" name that `establish-canonical-app` retires.
- **Minor: local snapshot file times.** Recorded in Risks.

The reviewer also offered optional wording tweaks for the notice. They were not taken: the notice stays true on the release day itself, and docs name `pnpm catalog:sync`.

### Round 2 (2026-11-24)

The same reviewer confirmed all seven round 1 findings were resolved. It found one new material problem.

- **Material: the spec and the design disagreed.** With a known data date and no dated released print, the Vue delta said the table shows without a date, while Decisions 3 and 4 show it with the as-of line. The delta now says the table shows "and states the catalog data date when it is known" in every non-notice case. A `prints.test.ts` case (`current` when no released print is dated) and a component case (the as-of line still shows) cover it.


### Round 3 (2026-11-24)

The same reviewer confirmed the round 2 fix and found no further material feedback. One minor wording gap was fixed: Decision 5's component-test list now names the undated-print case.

## Implementation Review Evidence

### Round 1 (2026-11-24)

The reviewer was an independent general-purpose subagent. It read the uncommitted diff against Decisions 1–5 and the deltas, ran nothing, and found no material findings. It confirmed:

- the import read, the UTC conversion, the skipped read for an absent card, and the `+00:00` wire format;
- that the tests prove the latest-versus-largest distinction and that restoring in `finally` is safe in the shared serial collection;
- the e2e route reshape and the matrix conventions;
- the accessibility tokens, and that no route or policy changed.

It raised six minor findings:

1. **Weak exclusion test.** The `prints.test.ts` exclusion test could not tell an unreleased print apart. The unreleased base is now dated earlier than the first released print, and an unparseable-date case was added.
2. **Truncated quote.** `docs/operations/operations.md` quoted the notice without its last sentence. It now quotes it in full.
3. **Date compared with a print.** `docs/architecture.md` compared a date with a print. It now names the print's release date.
4. **Matrix Route column.** The new row's Route column described setup instead of a path. It now names the path.
5. **Closeout state.** Tasks and evidence were unfilled. Done at closeout.
6. **Duplicate helper.** `datedCardDetail` mirrors `reshapeConsole`. Left as is, since folding it into a shared helper was optional.

### Round 2 (2026-11-24)

The same reviewer confirmed fixes 1–4. It also confirmed the fix for the first validate failure: the e2e regexes were anchored with `^`/`$`, but the notice paragraph's text keeps leading template whitespace, so the anchors are now dropped. After the rebase onto `4daf77b`, it confirmed both MODIFIED requirements differ from the synced main specs only by the intended edits. No further material findings.

## Verification Evidence

### Targeted Runs (2026-11-24)

- **Backend:** the catalog read, transport, transport contract, and both OpenAPI document test classes passed, 177 tests.
- **Vue:** `prints.test.ts` (20) and `app/catalog.test.ts` (54) passed. Lint and typecheck are clean.

### Whole Gate (2026-11-24, task 4.1)

**First run (failed).** The branch was rebased onto `main` at `4daf77b`, after `establish-canonical-app` archived. The first `pnpm validate` failed only in the e2e lane: 8 cases, the "legality pending refresh" matrix row in 3 schemes × 2 viewports and the matching `catalog-states` test in 2 viewports. Playwright's error context showed the notice rendered correctly ("…from Jan 1, 1990, may predate this card's release on Apr 23, 2021. A catalog refresh will update it."). The regexes were anchored with `^`, though, and the paragraph text starts with condensed template whitespace. The anchors were dropped.

**Second run (passed).** `pnpm validate` passed on every lane:

| Step | Result |
| --- | --- |
| Prefix | format, Release build with the OpenAPI drift check, `frontend:check` (contract drift, lint, boundaries, types, 878 Vue tests, build, budgets) |
| .NET | 2,569 of 2,569 integration tests; 383 of 383 server tests; GameRules 808 passed of 811 with 0 failed and 0 skipped (the same counts as the earlier run on this branch); EF pending-model checks |
| Playwright | 559 passed, 1 skipped |
| Stack | script tests, image build, and the clean-volume Compose start, verify, restart gates, and stop |

Total wall-clock time was 5m12s.
