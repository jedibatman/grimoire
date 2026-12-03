## Context

The mechanic glossary shipped in `archive/2026-12-03-add-mechanic-glossary`. Its design recorded:
- **Warm detail:** a p95 of about 2.35 s.
- **First read after a start:** 7–10 s.

It recorded both as evidence, without a budget. On 2026-12-03 the owner asked to "start a caching change for the glossary performance". This change finds where the time goes, fixes the two slow paths with in-process caches and one cheaper read, and makes budgets the gate. It adds no new infrastructure.

How a glossary read flows today:

- **The list.**
  1. `GlossaryReadService` reads the latest ruleset.
  2. `GlossaryModelCache` caches the rules model per ruleset id.
  3. The service asks `ICatalogMechanicSupport.KeywordCoverageAsync` for every mechanic's coverage. That call awaits the rules-support snapshot (`RulesSupportSnapshots`): one build per import, single-flight, started at startup by `CatalogSupportManifestWarmup` unless `Catalog:RulesSupport:BuildAtStartup` is off.
- **The detail.** It does the same, then asks `KeywordCardsAsync` for 12 example cards. That call runs `CatalogReadService.KeywordBrowseAsync`, the catalog list's keyword-filtered browse:
  1. the stored spellings are expanded from the per-import `CatalogKeywordSpellings` cache;
  2. one SQL count runs;
  3. one SQL page of ids runs, in browse order;
  4. the 12 cards and their prints are loaded.

  Nothing in that path is cached.

## Measured Baseline

**Setup.** All runs used `grimoire-validate` on 2026-12-03, held under the validate-profile lock:
- `pnpm reset --profile validate`;
- `pnpm catalog:bootstrap --profile validate`: 120,184 prints and 39,412 Oracle cards;
- `pnpm rules:ingest --profile validate` of the owner's local 2026-11-06 edition: 3,339 rules, `structural-v2`, 266 mechanics.

`web` and `db` were each limited to 2 CPUs and 2 GiB (`docker update --cpus 2 --memory 2g --memory-swap 2g`, plus `--pids-limit 256` for `web`). The machine has 14 cores. Every run waited for a 1-minute load under 5 first, and the load is recorded with each line.

**Client shape.** A scratch client was used, which slice A replaces with `scripts/perf/glossary/`. It used one signed-in session, concurrency 1, 10 warm-ups, then 3 repetitions of 50 requests, with a p95 per repetition.

| Workload | p95 per repetition (ms) | Load |
| --- | --- | --- |
| List | 8.6, 7.6, 7.7 | 4.9 |
| Search (`walk`, `cycling`, `702.9`, `counter`) | 5.9, 6.9, 5.7 | 4.9 |
| Detail (`flying`, `landwalk`, `cycling`, `partner`, `scry`) | 2,461.1, 2,452.9, 2,366.8 | 3.6 |
| Catalog `/cards?keywords[]=Flying` | 2,397.5, 2,405.3, 2,396.3 | 2.8 |
| Catalog `/cards` (no filter) | 2,494.8, 2,477.4, 2,482.2 | 2.5 |

**First read after a start.** Each round:
1. runs `docker restart` on `web`;
2. polls `/health/ready` until it answers `200` with the catalog `available`;
3. signs in;
4. times one read.

| Read | Readiness after restart (ms) | First read (ms) | Load |
| --- | --- | --- | --- |
| List, 3 rounds | 1,915; 1,800; 1,910 | 6,984; 7,158; 7,460 | 2.9–3.9 |
| Detail `flying`, 3 rounds | 1,748; 1,745; 1,771 | 9,914; 9,966; 9,902 | 3.3–3.7 |

**First read once the snapshot exists.** The same rounds, with a 20-second wait after readiness:

| Read | First read (ms) | Second read (ms) |
| --- | --- | --- |
| List (3 rounds) | 96.6; 95.7; 98.8 | 10.2; 13.1; 10.1 |
| Detail `flying`, then `scry` (3 rounds) | 2,969; 2,943; 2,981 | 2,133; 2,204; 2,123 |

The snapshot build logged event `1510` with `elapsedMs` of 7,348–8,230 for 33,383 cards.

**SQL breakdown.** Each query was run once in `psql` against the same database, at load 2.5–3.9:

| Query | Time |
| --- | --- |
| Keyword browse count, Flying | 1,100 ms |
| Keyword browse page of 12, Flying | 1,140 ms |
| Unfiltered browse page of 12 | 1,634 ms |
| Distinct stored keyword spellings: 941 spellings, the per-import read that is already cached | 422 ms |
| Every (card, keyword) pair: 25,467 pairs over 18,159 cards | 541 ms |
| Page of 12 restricted to Flying's 3,529 candidate ids | 188 ms |
| Snapshot id read: cards legal in any of 13 formats, 33,390 cards | 2,168 ms |
| Payload text of those cards, with the legality predicate | 3,273 ms |
| The same cards with only the fields the facts read, built with `jsonb_build_object` | 7,532 ms |
| Payload text of every MTG card, no predicate: 39,412 cards | 1,291 ms |
| Browse index read: base filter, browse order, ids and keywords, every browsable card | 1,958 ms |

The card table is 128 MB, and its payloads total 210 MB as text.

**Where the time goes:**

- **Warm detail is the keyword browse.** The browse count and page each read and detoast every payload, because the keyword filter, the base filter, and the browse order all read `payload` JSON. Restricting the page to candidate ids cuts it to 188 ms, but the count still scans. Coverage is already in memory, and the rules model is cached.
- **The first list is the snapshot build.** With the snapshot built, a cold list is about 97 ms.
- **The first detail is the snapshot build plus the browse,** because detail runs them one after the other.
- **Most of the snapshot build is two avoidable passes.** The legality predicate re-detoasts the payload for each of the 13 formats (2.2 s), and then the batch reads detoast every payload again (about 3.3 s). One pass over every card's payload text takes 1.3 s. The remaining roughly 2 s is .NET facts and assessment. Trimming the payload in SQL makes it slower, because building the JSON costs more than sending it.

## Goals / Non-Goals

**Goals:**
- Warm detail is fast for every mechanic, including the first visit to each one, not only repeat visits.
- The first glossary read after a start waits about half as long.
- Example cards and their total stay exactly equal to the catalog list's keyword-filtered browse.
- A committed, repeatable client measures the glossary, with budgets that gate this change.

**Non-Goals:**
- Speeding up the catalog's own `/cards` browse routes. They are 2.4–2.5 s today and are a follow-up (Decision 2).
- A non-blocking coverage state for the first read after a start: an owner choice (Open Decisions).
- Any schema change, such as generated columns or a materialized browse order. Any new dependency or infrastructure, such as Redis or an on-disk snapshot.
- Changing the rules-support semantics, the diagnostic events, the API contracts, or the frontend.

## Decisions

### 1. A keyword browse index, keyed by import and browse date

`CatalogKeywordBrowseIndex` is a singleton in `Catalog/Internal/Reading/`. It holds one immutable index entry per (latest completed import id, UTC browse date):

- `Guid[] ids`: every browsable Oracle card in browse order. "Browsable" means it passes the browse base filter (`CatalogSearchSql` `BaseWhere`).
- `FrozenDictionary<string, int[]> positions`: for each keyword-equality key (`CatalogKeywords.Key` of each stored spelling), the ascending positions of the cards whose stored keywords include a spelling with that key.

**The build** is one read-only `REPEATABLE READ` transaction. It reads the latest completed import id, then a new `CatalogSearchSql.KeywordBrowseIndexSql`:

```sql
SELECT c.id, c.payload -> 'keywords'
FROM public.catalog_oracle_cards AS c
WHERE <BaseWhere>
ORDER BY <BrowseOrder(today)>, c.id
```

It reuses the same `BaseWhere` and `BrowseOrder` fragments the page query uses. PostgreSQL therefore still decides the order, collation included. The read takes about 2 s on the full seed. The build parses each keyword array as text and computes keys in .NET with `CatalogKeywords.Key`, the same function behind spelling expansion.

**Why the browse date is in the key.** `BrowseOrder` sorts cards released on or before today ahead of future-dated cards, so the order can change at UTC midnight. The first keyword browse of a new UTC day builds a new index, which costs about 2 s once a day. Storing release dates and a collation rank so .NET could re-sort was rejected: it moves ordering logic out of SQL for a once-a-day saving.

**Matching equals the SQL filter.** The SQL path expands the requested keys to every stored spelling with one of those keys, then keeps cards whose keywords hold one of those spellings. A card therefore matches exactly when one of its stored spellings has a requested key, which is what the positions lookup computes. The spelling universe also agrees:
- the spellings cache reads every MTG card;
- the index reads only browsable cards;
- a spelling found only on non-browsable cards can match no browsable card, so neither side returns it.

**A read.**
1. `KeywordBrowseAsync(keys, limit)` reads the latest completed import id through the same indexed `CatalogImportAuditReads.LatestSuccessful` query the spellings cache uses. It takes today from the presenter's `TimeProvider`, the same date the SQL path uses.
2. It awaits the index for that key, building one if none exists.
3. It unions the positions of the requested keys: a k-way merge of sorted arrays, a few thousand entries at most.
4. The total is the union's size, and the page is its first `limit` positions mapped to ids.
5. It then loads those cards and their display prints through the existing tail of `SearchPageAsync`. That tail moves into a shared `SummariesAsync(context, ids, criteria, presenter)`, so the presentation code stays the same for both paths.

**Single flight and lifetime.**
- **One build per key.** At most one build runs per key, held as a `Task` the requests await with their own cancellation token (`WaitAsync`).
- **Shutdown.** The build runs on the host's stopping token, so a request cancelling never cancels it, and a host shutdown does.
- **Replacement.** A completed index for a newer key replaces the held one, and the old one is released. At most two indexes are alive: the held one and one building.
- **Failure.** A failed build is not remembered. Its exception reaches the awaiting requests exactly as an exception from today's SQL path would, a revoked privilege included (Decision 7), and the next request starts a new build. Today's SQL path also has no backoff and also costs about 2 s per failing request, so a failure costs no more than it does today.
- **Races.** If the build observes a newer import than the request did, the index carries the build's import id, and the request uses it, because it is newer. The next request observes that id and reuses the index. If a newer import lands after the index was built but before the 12 cards load, a deleted card is skipped (`ids.Where(cards.ContainsKey)` today). The next read observes the new import and rebuilds. This is the same heal-on-next-read rule the spellings cache documents.

**Memory.** About 630 KB of ids (39,412 × 16 B) plus about 100 KB of positions (25,467 × 4 B) and 941 key strings: under 1 MiB per index, and under 2 MiB with two alive.

### 2. Only the glossary uses the index in this change

`KeywordBrowseAsync` serves only `ICatalogMechanicSupport.KeywordCardsAsync`. The catalog list route keeps its SQL path, including `/cards?keywords[]=…` (2.4 s) and the unfiltered browse (2.5 s). Moving those routes onto the index would also change the public `/api/v1` catalog read path and its perf workloads. It is a separate, owner-visible change, recorded as a follow-up. The integration tests still pin the glossary's results to the SQL path's (Decision 8). That proves the spec's "the total that the keyword-filtered catalog browse reports" and keeps the two paths honest while both exist.

### 3. Detail reads coverage and examples at the same time

`GlossaryReadService.GetAsync` starts `CoverageAsync([mechanic])` and `support.KeywordCardsAsync(...)` together and awaits both. They share no context: each `Catalog` read opens its own from the factory, and the glossary's ruleset transaction has committed by then. If either throws, `Task.WhenAll` still observes both, and the request fails as it would today. The first detail after a start then costs the longer of the snapshot wait and the index build, not their sum.

### 4. The snapshot reads every card in one pass

`CatalogRulesSupportCards.ReadAsync` keeps its read-only `REPEATABLE READ` transaction and its import-first order. It drops `OrderedIdsSql` and the id-list batches, and reads keyset batches instead:

```sql
SELECT c.id, c.name, c.face_names, c.payload::text
FROM public.catalog_oracle_cards AS c
WHERE c.game = 'mtg' AND c.provider = 'scryfall' AND c.id > @after
ORDER BY c.id
LIMIT @batch_size
```

Each batch is an index range scan on the primary key, so payloads are detoasted once, and only one batch is held at a time, as today. For each row, the reader builds the facts exactly as today and passes on only the cards that are legal or restricted in at least one of `LegalityProductRule.Formats`. That test is a new `CatalogRulesSupportCards.IsLegalAnywhere(facts)` helper. It applies the same per-format check that `RulesSupportSnapshot` applies to `facts.Legalities`: `CatalogRulesSupportCards.LegalStatuses` over `LegalityProductRule.Formats`. The equivalence test pins the two together, and `RulesSupportSnapshot.cs` is not edited. The sink sees the same cards in the same identifier order as today.

The requirement says the snapshot is built "from one consistent read of every stored Oracle card legal in at least one format". One transaction that reads every card and keeps the legal ones satisfies that, so "Card Rules Support Read Model" is not modified.

**Expected build time:** about 1.3 s of reading, plus about 2 s of facts and assessment, plus parsing about 6,000 more payloads that are then dropped. That is roughly 3.5 s instead of 7.3–8.2 s. Slice C measures it through event `1510`.

**Rejected alternatives:**
- trimming the payload in SQL (measured slower);
- one unbatched streaming query (no better than keyset batches, and it gives up the batch bound);
- an on-disk snapshot cache (new infrastructure plus serialization, for a once-per-start saving).

### 5. Startup warm-up under the existing switch

`CatalogSupportManifestWarmup.StartAsync` also starts `CatalogKeywordBrowseIndex.WarmAsync` in the background when `Catalog:RulesSupport:BuildAtStartup` is on. It runs alongside the snapshot warm-up and does not depend on the support manifest's availability, because the index never reads the manifest. Like the snapshot warm-up:
- it observes the catalog through readiness;
- it builds only when the catalog is `available`;
- it never delays startup or readiness;
- it swallows its own failure, so the first glossary detail retries;
- `StopAsync` cancels it and awaits it.

**Why the existing switch.** One switch already means "build the catalog's in-memory read models at startup". The integration hosts already turn it off, so no test host changes. A second setting would add a configuration surface with no use. The operations guide names both builds under the switch.

**Why the two builds run at the same time.** On 2 CPUs they contend, but the first detail needs both, and running them one after the other would put about 5.5 s on the first detail's path.

### 6. The glossary perf client

`scripts/perf/glossary/` follows the playtest client's shape and shared helpers (`lib/docker.mjs`, `lib/limits.mjs`, `lib/stats.mjs`, `decks/lib/session.mjs`):

- **`perf.mjs --out .tmp/perf/glossary/perf.json [--only id,id] [--allow-unlimited] [--project grimoire-validate] [--base-url <origin>]`.**
  - **Guards, before anything reaches Docker or the network.** It refuses:
    - any project but `grimoire-validate`, any origin but its own, and an `--out` outside `.tmp/`;
    - `web` and `db` containers not limited to 2 CPUs and 2 GiB, unless `--allow-unlimited` is given, which marks the run unlimited.
  - **Lock.** It holds the validate-profile lock for the whole run: through `acquireValidateLock`, or under an inherited `GRIMOIRE_VALIDATE_LOCK_TOKEN`. It refuses, and never forces, a held lock.
  - **Fixture check.** A read-only `psql` check requires a completed catalog import and a completed ruleset with text rows, and records the rules version. The client never ingests rules: the edition text is the owner's local, uncommitted file (decision record 0006). A missing fixture refuses, with the setup commands.
  - **Mechanic ids.** Each run reads its mechanic ids from the list response.
  - **Output.** One JSON report with each workload's per-repetition p50, p95 and p99, its error count, the load at start, the rules version, and the `1510` `elapsedMs` values read from `docker logs` during the run. It exits 1 on any miss, error, or failed guard.
- **`workloads.json`.** These are the workloads and budgets of Decision 10. The latency workloads use the house shape: one session, concurrency 1, 5 warm-ups, then 3 repetitions of 20 requests, with a p95 per repetition, never pooled.
  - **`detail-repeat`** cycles `flying`, `landwalk`, `cycling`, `partner` and `scry`. The client refuses if any of them is missing.
  - **`detail-spread`** requests the list's mechanics in list order, a different one each time, so a per-mechanic cache cannot pass it.
  - **`first-list` and `first-detail`** run 3 rounds each:
    1. `docker restart` of the guarded `web` container; `docker update` limits survive a restart;
    2. poll `/health/ready` until it answers `200` with the catalog `available`;
    3. sign in;
    4. time one read.

    Each round is judged against the budget on its own.
- **`lib/`.** It holds the pure plan, workload and verdict helpers.
- **`glossary-perf.test.mjs`.** `node:test` coverage of the option guards, the workload file, and the verdicts. It never calls Docker, and it joins `test:scripts`.
- **Documentation.** A Glossary section in `scripts/perf/README.md` gives the run command, the setup, and the latest result. A row is added to the Files table.

### 7. Failure and availability behavior stay the same

The glossary keeps its rules:
- it never answers `503`;
- it reports `examples.catalog_state` from readiness before reading;
- it answers `unavailable` from the snapshot as today.

A revoked privilege during an index build reaches `KeywordCardsAsync` as `CatalogReadUnavailableException`, through the same `ReadAsync` wrapper that invalidates readiness today. So the detail still answers the catalog state instead of failing.

### 8. Tests

- **Index equals SQL.** Most tests extend `tests/Grimoire.Server.IntegrationTests/Catalog/Keywords/` and its PostgreSQL fixtures. For a fixture catalog with varied keyword spellings, mixed case, multi-keyword cards, future-dated cards, `art_series` rows, and cards with no keywords, each keyword set must give the same total and the same first 12 ids through the index as through the SQL path. The keyword sets cover one key, several keys, a key whose spellings differ only by case, an unknown key, and a key found only on non-browsable cards.
- **Rebuild on a new import.** Completing a newer import makes the next read use a new index, built on the new rows.
- **Rebuild on a new day.** With `ManualTimeProvider`, crossing UTC midnight gives a new index whose order puts a newly released card in its place.
- **Single flight.** Concurrent reads of one key start one build, counted through a test seam on the SQL read.
- **Cancellation.** Cancelling a waiting request leaves the build running for the others, and stopping the host cancels it.
- **Failure.** A failing build is not kept, and the next read retries. A revoked privilege answers the catalog state.
- **Snapshot equivalence.** `CatalogRulesSupportCardsPostgreSqlTests` gains a case that pins the one-pass read to the same cards, in the same order and with the same facts, as the id-query read it replaces. It covers cards legal nowhere, a `restricted`-only card, a `banned`-everywhere card, and a card whose legalities omit a format. The existing snapshot, route and startup-build tests must pass unchanged.
- **Glossary routes.** The detail still returns the SQL path's total and cards. A test with a failing coverage read and a successful examples read, and the reverse, shows both are observed.
- **Collections.** No new xUnit collection is defined. New tests join the classes and collections they extend, so `track-and-shorten-validation`'s weight table, if it lands first, needs at most an updated weight.

### 9. Write sets and coordination

The `write-set.json` is in phase `planned`.

| Slice | Owned | Shared |
| --- | --- | --- |
| A: perf client | `scripts/perf/glossary/**` | `scripts/perf/README.md`, `package.json` |
| B: index and concurrent detail | `CatalogKeywordBrowseIndex.cs` (new), `CatalogReadService.cs`, `CatalogSearchSql.cs`, `CatalogSupportManifestWarmup.cs`, `GlossaryReadService.cs`, `tests/…/Catalog/Keywords/**`, `tests/…/Playtesting/Glossary/**` | `CatalogModule.cs`, `tests/…/Catalog/PlaytestSupport/PlaytestCatalogTestHost.cs`, `tests/…/Catalog/PlaytestSupport/CatalogMechanicSupportTests.cs` |
| C: one-pass snapshot read | `CatalogRulesSupportCards.cs`, `tests/…/Catalog/RulesSupport/CatalogRulesSupportCardsPostgreSqlTests.cs` | none |
| D: evidence and docs | none | `docs/architecture.md`, `docs/development/development.md`, `docs/operations/operations.md`, `scripts/perf/README.md` |

**Parallel slices.** Slices A, B and C touch disjoint files and may be built in parallel worktrees. D runs last, after all three have merged.

**Shared files.**
- `track-and-shorten-validation` (planned) also shares `package.json` and `docs/development/development.md`. Each change adds only its own lines: one `test:scripts` entry here, and the format-snapshot sentence of the development guide.
- `CatalogModule.cs` gets one `AddSingleton` line.
- The two `PlaytestSupport` test files construct `CatalogReadService` and change only in that constructor call.

**Claim.** The write set is claimed as a whole when the plan is approved, so the parallel slices are covered.

**Not claimed:** no generated contract, no frontend file, no `eventIds`, because this change adds no diagnostic event.

### 10. Budgets and evidence

These are the gates. They apply with `web` and `db` each limited to 2 CPUs and 2 GiB, at a 1-minute load under 5 when the run starts, measured by `scripts/perf/glossary/perf.mjs` on the full seed with the owner's ingested edition.

| Workload | Budget | Baseline |
| --- | --- | --- |
| `list` p95 | ≤ 50 ms per repetition | 7.6–8.6 ms |
| `search` p95 | ≤ 50 ms | 5.7–6.9 ms |
| `detail-repeat` p95 | ≤ 150 ms | 2,367–2,461 ms |
| `detail-spread` p95 | ≤ 150 ms | about 2,400 ms (not separately measured) |
| `first-list` | ≤ 5,000 ms each round | 6,984–7,460 ms |
| `first-detail` | ≤ 5,000 ms each round | 9,902–9,966 ms |

**Margins.**
- **Warm detail.** After this change it should cost one indexed import-id read, an in-memory union, and the existing load of 12 cards and their prints. That should land well under 50 ms, so 150 ms leaves room for load.
- **First read after a start.** It should cost about the 3.5 s build, so 5,000 ms is the tightest gate. A miss is recorded, never tuned away, and stops for the owner.

**Recorded, not gated:**
- the `1510` build times;
- the index build time, about 2 s: the cost of the first glossary detail of a new UTC day. The client sees it inside the `first-detail` rounds, where it overlaps the snapshot wait, and does not measure a day change;
- `web` memory, from `docker stats` before and after the index build. Budgets in the spec and the client come from this table.

**Evidence.**
- Slice A runs the client on today's code and records a baseline, expected to miss the detail and first-read budgets.
- Slice D runs it on the finished change and records the pass.
- Both runs go into this design's Evidence section and the perf README.

## Risks / Trade-offs

- **[The index's order or total drifts from the SQL path]** → It shares the SQL fragments and the key function, and the equivalence tests compare both paths on varied fixtures. The SQL path stays in production for the catalog routes, so a drift would also show up there.
- **[The first browse of a new UTC day costs about 2 s]** → This happens once a day, only for the first glossary detail. Accepted for exact ordering (Decision 1).
- **[The startup builds contend on 2 CPUs]** → Both builds are needed for the first detail. The budget measures the combined effect, and a miss stops for the owner.
- **[The one-pass read parses about 6,000 payloads only to drop them]** → That costs well under a second, and the measured passes it replaces cost about 4 s.
- **[A stale index between an import's completion and the next read]** → Every read checks the import id first. The rows of a deleted card are skipped, as today.
- **[The 5,000 ms first-read budget rests on an estimate]** → Slice C measures the build early. If the one-pass read alone does not bring the build near 3.5 s, the slice stops for the owner before slice D.

## Migration Plan

Nothing to migrate: no schema, shape, configuration, or contract changes. The change ships with the next `web` image. Rolling back means reverting the merge, and nothing persists.

## Open Decisions

1. **Owner choice: is a 5-second first read after a restart acceptable, or should coverage stop blocking?** This change halves the wait by making the snapshot build cheaper. The alternative is a fourth coverage state, `pending`:
   - the list and detail would answer at once, in about 0.1 s, while the build runs;
   - the frontend would show "Coverage loading" and refetch.

   That changes the glossary contract, the OpenAPI document, the frontend and three specs. The recommendation is to keep blocking: the wait happens only right after a restart or an import, and the budget makes it about 5 s or less. The non-blocking state can follow as its own change if 5 seconds still feels slow.
2. **Follow-up, not a choice for this change:** serving the catalog's keyword-only and unfiltered `/cards` browse from the same index. Those routes take 2.4–2.5 s today.

## Plan Review Evidence

Pending.
