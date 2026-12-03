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
| Snapshot id read: cards legal in any of 13 formats | 2,168 ms |
| Payload text of those cards, with the legality predicate | 3,273 ms |
| The same cards with only the fields the facts read, built with `jsonb_build_object` | 7,532 ms |
| Payload text of every MTG card, no predicate: 39,412 cards | 1,291 ms |
| Browse index read: base filter, browse order, ids and keywords, every browsable card | 1,958 ms |
| Payload text of every MTG card in id order | 1,446 ms |
| The same read as 79 keyset batches of 500 (`id > @after ORDER BY id LIMIT 500`), twice | 1,347; 1,343 ms |
| The 12-card tail: Oracle rows and prints for 12 ids (execution time) | 0.07 ms; 0.56 ms |

The card table is 128 MB, and its payloads total 210 MB as text.

The first two snapshot rows came from a probe whose format list was wrong: it had `future` and `gladiator` where the app's 13 formats have `alchemy` and `brawl`, and it counted 33,390 cards. With the app's formats, the same predicate counts 33,383 cards (1,891 ms), which matches event `1510`. The SQL predicate and the .NET rule agree.

**Where the time goes:**

- **Warm detail is the keyword browse.** The browse count and page each read and detoast every payload, because the keyword filter, the base filter, and the browse order all read `payload` JSON. Restricting the page to candidate ids cuts it to 188 ms, but the count still scans. Coverage is already in memory, and the rules model is cached.
- **The first list is the snapshot build.** With the snapshot built, a cold list is about 97 ms.
- **The first detail is the snapshot build plus the browse,** because detail runs them one after the other.
- **Most of the snapshot build is two avoidable passes.** The legality predicate re-detoasts the payload for each of the 13 formats (2.2 s), and then the batch reads detoast every payload again (about 3.3 s). One pass over every card's payload text takes 1.3–1.45 s, including in keyset batches by id. The remaining roughly 2 s is .NET facts and assessment. Trimming the payload in SQL makes it slower, because building the JSON costs more than sending it.

## Goals / Non-Goals

**Goals:**
- Warm detail is fast for every mechanic, including the first visit to each one, not only repeat visits.
- The first glossary read after a start waits about half as long.
- Example cards and their total stay exactly equal to the catalog list's keyword-filtered browse.
- A committed, repeatable client measures the glossary, with budgets that gate this change.

**Non-Goals:**
- Speeding up the catalog's own `/cards` browse routes. They are 2.4–2.5 s today and are a follow-up (Decision 2).
- A non-blocking coverage state for the first read after a start. The owner chose to keep coverage blocking (Open Decisions).
- Any schema change, such as generated columns or a materialized browse order. Any new dependency or infrastructure, such as Redis or an on-disk snapshot.
- Changing the rules-support semantics, the diagnostic events, the API contracts, or the frontend.

## Decisions

### 1. A keyword browse index, keyed by import and browse date

`CatalogKeywordBrowseIndex` is a singleton in `Catalog/Internal/Reading/`. It holds one immutable index, tagged with the import it was read from (`RulesSupportImport`: id, finish time, insert time) and its UTC browse date:

- `Guid[] ids`: every browsable Oracle card in browse order. "Browsable" means it passes the browse base filter (`CatalogSearchSql` `BaseWhere`).
- `FrozenDictionary<string, int[]> positions`: for each keyword-equality key (`CatalogKeywords.Key` of each stored spelling), the ascending positions of the cards whose stored keywords include a spelling with that key.

**The build** is one read-only `REPEATABLE READ` transaction, marked `READ ONLY` through a raw `NpgsqlCommand` on the context's connection, because the context's read-only interceptor admits only `SELECT` and `SHOW`. The index keeps its own private `SetReadOnlyAsync`, like the three Catalog readers that already each keep one (`CatalogRulesSupportCards`, `CatalogDeckCards`, `CatalogCommanderLegalCards`). Merging those copies is out of scope. It reads the latest completed import (id, finish time and insert time, as `CatalogRulesSupportCards.ObserveAsync` reads them), then a new `CatalogSearchSql.KeywordBrowseIndexSql`:

```sql
SELECT c.id, ARRAY(SELECT jsonb_array_elements_text(c.payload -> 'keywords')) AS keywords
FROM public.catalog_oracle_cards AS c
WHERE <BaseWhere>
ORDER BY <BrowseOrder(today)>, c.id
```

It reuses the same `BaseWhere` and `BrowseOrder` fragments the page query uses. PostgreSQL therefore still decides the order, collation included. The read takes about 2 s on the full seed. PostgreSQL produces each element's text, exactly as the SQL filter's `jsonb_array_elements_text` does. The build never reuses `ProviderPayload.GetStrings`, which drops non-string elements. It computes keys in .NET with `CatalogKeywords.Key`, the same function behind spelling expansion. A null element, which the SQL filter never matches, is skipped, and a card's repeated keys, such as `Flying` and `flying`, give one position. A `keywords` value that is not an array makes both the SQL filter and the build fail, so it is outside the equivalence.

**Why the browse date is in the key.** `BrowseOrder` sorts cards released on or before today ahead of future-dated cards, so the order can change at UTC midnight. The first keyword browse of a new UTC day builds a new index, which costs about 2 s once a day. Storing release dates and a collation rank so .NET could re-sort was rejected: it moves ordering logic out of SQL for a once-a-day saving.

**Matching equals the SQL filter.** The SQL path expands the requested keys to every stored spelling with one of those keys, then keeps cards whose keywords hold one of those spellings. A card therefore matches exactly when one of its stored spellings has a requested key, which is what the positions lookup computes. The spelling universe also agrees:
- the spellings cache reads every MTG card;
- the index reads only browsable cards;
- a spelling found only on non-browsable cards can match no browsable card, so neither side returns it.

**A read.**
1. `KeywordBrowseAsync(keys, limit)` runs wholly inside the failure classification of `ReadAsync`, observation included. It reads the latest completed import (id, finish time and insert time) through the same indexed `CatalogImportAuditReads.LatestSuccessful` query the spellings cache uses. It takes today from the presenter's `TimeProvider`, the same date the SQL path uses.
2. It awaits the index for that key, building one if none exists.
3. It unions the positions of the requested keys: a k-way merge of sorted arrays, a few thousand entries at most.
4. The total is the union's size, and the page is its first `limit` positions mapped to ids.
5. It then loads those cards and their display prints through the existing tail of `SearchPageAsync`. That tail moves into a shared `SummariesAsync(context, ids, criteria, presenter)`, called with the same presenter, and so the same `Today`, as the index key. The presentation code stays the same for both paths, and the `/cards` routes change only by that refactor. Keyword-only criteria leave `PrintFiltersActive` false, so the display print is chosen as today.

**Single flight and lifetime.**
- **One build at a time.** The design copies `RulesSupportSnapshots`: one build slot (`_build ??= Start(...)` under a lock), held as a `Task` that reads await with their own cancellation token (`WaitAsync`). A read loops: observe the import and date, use the held index if it fits, otherwise await the build in flight, or start one. It uses the index that build produced when it fits, as `RulesSupportSnapshots` returns its awaited build's result, and checks again only when it does not. So a read near midnight that sees date D, after a D+1 index became the held one, still gets its own D index and never loops. Two keys never build at once, so the index keeps at most the current index and one being built; a read in progress may still hold an index it was handed.
- **Replacement.** A completed index replaces the held one unless the held index's import is newer (`RulesSupportImport.Compare`). A build carries the date of the read that started it, and with the same import a completed index replaces the held one only when its date is not earlier, so with the same import the held date never goes backwards near midnight. The old index is then released.
- **Failure.** A failed build is not remembered. Its exception reaches the awaiting requests exactly as an exception from today's SQL path would, and the next request starts a new build. The build's SQL runs inside the same failure classification `CatalogReadService.ReadAsync` applies: a permission failure invalidates readiness and becomes `CatalogReadUnavailableException` (Decision 7).
- **Shutdown.** A request cancelling never cancels the build; a host shutdown does. Like the snapshot, the index owns a stopping source linked to the host, and a `StopBuildsAsync()` that cancels and awaits the build in flight, whether the warm-up or a read started it. `CatalogSupportManifestWarmup.StopAsync` calls it, so the provider is never disposed under a running build. Today's SQL path also has no backoff and also costs about 2 s per failing request, so a failure costs no more than it does today.
- **Races.** If the build observes a newer import than the request did, the index carries the build's import, and the request uses it, because it is newer. The next request observes that id and reuses the index. If a newer import lands after the index was built but before the 12 cards load, a deleted card is skipped (`ids.Where(cards.ContainsKey)` today). The next read observes the new import and rebuilds. This is the same heal-on-next-read rule the spellings cache documents. It rests on an assumption that holds today: catalog rows change only through an import, which writes its rows and marks itself complete in one transaction (`CatalogImportService`). Pricing refreshes update prints only.

**Memory.** About 630 KB of ids (39,412 × 16 B) plus about 100 KB of positions (25,467 × 4 B) and 941 key strings: under 1 MiB per index, and under 2 MiB with two alive.

**Existing defect, not fixed here.** A JSON `null` keyword element would make the spellings cache throw today, because `CatalogKeywords.Key(null)` is reached from `CatalogKeywordSpellings`. The seed holds no such element. Fixing it is a separate small change.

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

Each batch is an index range scan on the primary key, so payloads are detoasted once, and only one batch is held at a time, as today. For each row, the reader builds the facts exactly as today and passes on only the cards that are legal or restricted in at least one of `LegalityProductRule.Formats`. That test is a new `CatalogRulesSupportCards.IsLegalAnywhere(facts)` helper. It applies the same per-format check that `RulesSupportSnapshot` applies to `facts.Legalities`: `CatalogRulesSupportCards.LegalStatuses` over `LegalityProductRule.Formats`. The equivalence test pins the two together, and `RulesSupportSnapshot.cs` is not edited. The sink sees the same cards in the same identifier order as today, and `Completed(visited)` still counts the cards passed to it, the legal ones (33,383 on the full seed). The builder already drops cards that are legal nowhere (`RulesSupportSnapshot.Add`), so the reader's filter only keeps `visited` and the sink's input as they are today.

The requirement says the snapshot is built "from one consistent read of every stored Oracle card legal in at least one format". One transaction that reads every card and keeps the legal ones satisfies that, so "Card Rules Support Read Model" is not modified.

**Expected build time:** about 1.35 s of reading (keyset batches, measured), plus about 2 s of facts and assessment, plus parsing about 6,000 more payloads that are then dropped. That is roughly 3.5 s instead of 7.3–8.2 s. Slice C measures it through event `1510`, and stops for the owner if the median of three builds is above 4,000 ms.

The snapshot does not depend on read order: `Build()` sorts its lists, and its cards are a frozen dictionary. An unordered streaming read is therefore a valid fallback if keyset batches miss, with the equivalence test comparing sets instead of order.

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
- `StopAsync` cancels it, then calls the index's `StopBuildsAsync()`, as it does for the snapshot.

The startup-build tests in `RulesSupportStartupBuildTests.cs` cover both builds. With the switch on, that host now also starts an index warm-up against its unreachable database, and the warm-up must swallow that failure as the snapshot's does.

**Why the existing switch.** One switch already means "build the catalog's in-memory read models at startup". The integration hosts already turn it off, so no test host changes. A second setting would add a configuration surface with no use. The operations guide names both builds under the switch.

**Why the two builds run at the same time.** On 2 CPUs they contend, but the first detail needs both, and running them one after the other would put about 5.5 s on the first detail's path.

### 6. The glossary perf client

`scripts/perf/glossary/` follows the playtest client's shape and shared helpers (`lib/docker.mjs`, `lib/limits.mjs`, `lib/stats.mjs`, `decks/lib/session.mjs`):

- **`perf.mjs --out .tmp/perf/glossary/perf.json [--only id,id] [--allow-unlimited] [--max-load 5] [--project grimoire-validate] [--base-url <origin>]`.**
  - **Guards, before anything reaches Docker or the network.** It refuses:
    - any project but `grimoire-validate`, any origin but `grimoire-validate`'s, and an `--out` outside `.tmp/`;
    - `web` and `db` containers not limited to 2 CPUs and 2 GiB, unless `--allow-unlimited` is given, which marks the run unlimited.
  - **Lock.** It holds the validate-profile lock for the whole run, through `acquireValidateLock`, because it restarts `web` and only one command at a time may act on the shared stack. It also accepts an inherited `GRIMOIRE_VALIDATE_LOCK_TOKEN`, so one wrapper can hold the lock across setup and measurement. It refuses, and never forces, a held lock. It is the first perf client that takes the lock, and the README says so.
  - **Load.** Before the run, and before each restart round, it waits up to 10 minutes for the 1-minute load to fall below `--max-load` (default 5, chosen for the 14-core development machine). It refuses if the load never falls, and records the load at each start.
  - **Fixture check.** A read-only check over HTTP requires `/health/ready` to report the catalog `available` and the glossary list to report rules `available`, which means a completed ruleset with text rows. It records the rules version, effective date, parser version, mechanic count and coverage state from the list. (As built in slice A: the plan named a `psql` check, but the two HTTP reads are the same facts the workloads depend on and need no database access.) The client never ingests rules: the edition text is the owner's local, uncommitted file (decision record 0006), and the committed five-line synthetic edition cannot stand in for it. A missing fixture refuses, with the setup commands.
  - **Mechanic ids.** The warm workloads read their ids from the list response.
  - **Output.** One JSON report with each workload's per-repetition p50, p95 and p99, its error count, and the loads, the rules facts, and the `1510` `elapsedMs` values read with `docker logs --since <run start>`. It exits 1 on any miss, error, or failed guard.
- **`workloads.json`.** These are the workloads and budgets of Decision 10. The latency workloads use the house shape: one session, concurrency 1, 5 warm-ups, then 3 repetitions of 20 requests, with a p95 per repetition, never pooled.
  - **`detail-repeat`** cycles `flying`, `landwalk`, `cycling`, `partner` and `scry`. The client refuses if any of them is missing.
  - **`detail-spread`** requests the list's mechanics in list order, a different one each time, so a per-mechanic cache cannot pass it.
  - **`first-list` and `first-detail`** run 3 rounds each. `first-detail` reads `flying`, a fixed id, so no list read warms the snapshot first. Each round:
    1. waits for the load ceiling;
    2. runs `docker restart` on the guarded `web` container (`docker update` limits survive a restart, as the perf README already relies on);
    3. polls `/health/ready` until it answers `200` with the catalog `available`;
    4. signs in;
    5. times one read.

    Each round is judged against the budget on its own.
- **`lib/`.** It holds the pure plan, workload and verdict helpers.
- **`glossary-perf.test.mjs`.** `node:test` coverage of the option guards, the load rule, the workload file, and the verdicts. It never calls Docker. The root `test:scripts` glob (`scripts/*/**/*.test.mjs`) already picks it up, so `package.json` does not change.
- **Documentation.** A Glossary section in `scripts/perf/README.md` gives the run command, the setup, and the latest result. A row is added to the Files table.

**Setup and validation order.** `pnpm validate` refuses a running validate stack and wipes its volumes. An evidence run therefore follows the slice's `pnpm validate` and redoes the setup first:
1. `pnpm reset --profile validate`;
2. `pnpm catalog:bootstrap --profile validate`;
3. copy the owner's edition into the worktree's ignored `.tmp/catalog-imports/` (the import mount is per checkout; never stage it), then `pnpm rules:ingest --profile validate --file <edition> …`;
4. apply the `docker update` limits.

Another session can take the stack between the setup and the client. If it resets the stack, the client's fixture check catches it, and the setup is redone.

### 7. Failure and availability behavior stay the same

The glossary keeps its rules:
- it never answers `503`;
- it reports `examples.catalog_state` from readiness before reading;
- it answers `unavailable` from the snapshot as today.

A revoked privilege during an index build invalidates readiness and reaches `KeywordCardsAsync` as `CatalogReadUnavailableException`, because the build runs inside the same failure classification as `ReadAsync` (Decision 1). So the detail still answers the catalog state instead of failing. A failed startup warm-up invalidates nothing; the first read retries.

### 8. Tests

- **Index equals SQL.** Most tests extend `tests/Grimoire.Server.IntegrationTests/Catalog/Keywords/` and its PostgreSQL fixtures. For a fixture catalog with varied keyword spellings, mixed case, a card holding both `Flying` and `flying`, multi-keyword cards, a non-string keyword element, future-dated cards, `art_series` rows, and cards with no keywords, each keyword set must give the same total and the same first 12 ids through the index as through the SQL path. The keyword sets cover one key, several keys, a key whose spellings differ only by case, an unknown key, and a key found only on non-browsable cards.
- **Test isolation.** `CatalogKeywordTestHost` inserts cards without completing a new import, so each test builds its index after its inserts. The new-import test removes its import row afterwards, so `CatalogKeywordSpellingTests` and the other tests in the collection never see it.
- **Rebuild on a new import.** Completing a newer import makes the next read use a new index, built on the new rows.
- **Rebuild on a new day.** With `ManualTimeProvider`, crossing UTC midnight gives a new index whose order puts a newly released card in its place.
- **One build at a time.** Concurrent reads start one build, counted through a test seam on the SQL read. A new import arriving during a build waits for it, then builds once more.
- **Cancellation and shutdown.** Cancelling a waiting read leaves the build running for the others. Stopping the host cancels and awaits a build that a read started, mirroring `WithItOffStoppingTheHostCancelsAndAwaitsABuildARequestStarted`.
- **Failure.** A failing build is not kept, and the next read retries. A revoked privilege invalidates readiness and answers the catalog state.
- **Startup.** In `RulesSupportStartupBuildTests.cs`: with the switch on, the index warm-up starts, also when the support manifest is missing, and swallows a failure; with it off, no build starts until a read needs one.
- **Snapshot equivalence.** `CatalogRulesSupportCardsPostgreSqlTests` gains a case that pins the one-pass read to the same cards, in the same order and with the same facts, as the id-query read it replaces. The test keeps test-local copies of `OrderedIdsSql` and `BatchSql` as its reference. It covers cards legal nowhere, a `restricted`-only card, a `banned`-everywhere card, and a card whose legalities omit a format. The existing snapshot and startup-build tests must pass unchanged, including the `Completed` count. `RulesSupportRoutePostgreSqlTests.cs` matches the deleted id query's text `unnest(@formats)` in four places: two statement assertions and two fault injections, for a lost privilege (42501) and a failed build (`1511`). Those matches are retargeted to the keyset batch SQL (for example `c.id > @after`), and each test keeps its intent.
- **Glossary routes.** The detail still returns the SQL path's total and cards. A test with a failing coverage read and a successful examples read, and the reverse, shows both are observed. `CatalogMechanicSupportPostgreSqlTests` already pins equivalence with the catalog list, read-only statements and privilege loss, and must pass unchanged.
- **Unchanged hosts.** `CatalogReadService` keeps its internal three-argument constructor, which builds its own index, so `tests/…/Catalog/CatalogReadTestHost.cs` does not change.
- **Collections.** No new xUnit collection is defined. New tests join the classes and collections they extend, so `track-and-shorten-validation`'s weight table, if it lands first, needs at most an updated weight.

### 9. Write sets and coordination

The `write-set.json` is in phase `planned`. One contributor, this change's session, builds the slices one after another, in the order A, C, B, D, each on `change/speed-up-mechanic-glossary/<a|c|b|d>` cut from `main`. With one contributor, each slice branch ticks its own tasks and records its own evidence and review in this design, so there is no shared-ledger conflict. The orchestrator claims, merges and narrows.

**Order.** C comes before B because C is small and settles the first-read estimate that the budget rests on.

| Slice | Owned | Shared |
| --- | --- | --- |
| A: perf client | `scripts/perf/glossary/**` | `scripts/perf/README.md` |
| C: one-pass snapshot read | `CatalogRulesSupportCards.cs`, `tests/…/Catalog/RulesSupport/CatalogRulesSupportCardsPostgreSqlTests.cs`, `tests/…/Catalog/RulesSupport/RulesSupportRoutePostgreSqlTests.cs` | none |
| B: index and concurrent detail | `CatalogKeywordBrowseIndex.cs` (new), `CatalogReadService.cs`, `CatalogSearchSql.cs`, `CatalogSupportManifestWarmup.cs`, `GlossaryReadService.cs`, `tests/…/Catalog/Keywords/**`, `tests/…/Catalog/RulesSupport/RulesSupportStartupBuildTests.cs`, `tests/…/Playtesting/Glossary/**`, `tests/…/Catalog/PlaytestSupport/PlaytestCatalogTestHost.cs`, `tests/…/Catalog/PlaytestSupport/CatalogMechanicSupportTests.cs` | `CatalogModule.cs` |
| D: evidence and docs | none | `docs/architecture.md`, `docs/development/development.md`, `docs/operations/operations.md`, `scripts/perf/README.md` |

**Claims.** `write-set.json` lists the union in phase `planned`. On approval, the orchestrator claims only slice A's files. Before each later slice it widens `owned` and `shared` to that slice's files with `pnpm change:claim`. After each slice merges, it narrows back to nothing. This follows the parallel-changes guide.

**Overlaps.**
- **`adopt-independent-change-conventions`.** It is `building` with an empty claim. Its slice E (task 6.1) will widen to own `Features/Catalog/Internal/CatalogModule.cs`, which slice B shares for one `AddSingleton` line. The two claims are serialized: whichever change claims the file second waits until the other has merged and narrowed. Neither change's work depends on the other's.
- **`track-and-shorten-validation`** (planned). It shares `docs/development/development.md`. This change adds only the format-snapshot sentence of that guide, so the two edits are own-line edits.
- **`package.json`.** It is not touched: the `test:scripts` glob already selects the new test.

**Not claimed:** no generated contract, no frontend file, no `eventIds`, because this change adds no diagnostic event. `CatalogReadTestHost.cs` and `PostgreSqlFixture.cs` are not touched.

### 10. Budgets and evidence

These are the gates. They apply with `web` and `db` each limited to 2 CPUs and 2 GiB, at a 1-minute load under the client's ceiling (5) when the run and each restart round start, measured by `scripts/perf/glossary/perf.mjs` on the full seed with the owner's ingested edition.

| Workload | Budget | Baseline |
| --- | --- | --- |
| `list` p95 | ≤ 50 ms per repetition | 7.6–8.6 ms |
| `search` p95 | ≤ 50 ms | 5.7–6.9 ms |
| `detail-repeat` p95 | ≤ 150 ms | 2,367–2,461 ms |
| `detail-spread` p95 | ≤ 150 ms | about 2,400 ms (not separately measured) |
| `first-list` | ≤ 5,000 ms each round | 6,984–7,460 ms |
| `first-detail` | ≤ 5,000 ms each round | 9,902–9,966 ms |

**Margins.**
- **Warm detail.** After this change it should cost one indexed import read, an in-memory union, and the existing load of 12 cards and their prints. Those two queries execute in under 1 ms in SQL. But the baseline's detail, minus its two browse queries, leaves about 130–220 ms nobody has accounted for: transfer, materialization, the presenter, the coverage lookup and HTTP. Slice A times the tail on its own: a detail for a mechanic with no catalog keywords against one with them. If that remainder is real, slice B finds it before the gate. 150 ms is the budget either way.
- **First read after a start.** It should cost about the 3.5 s build, so 5,000 ms is the tightest gate. In the baseline the build had started only about 0.3–0.7 s before the first read, so the read pays nearly the whole build. A miss is recorded, never tuned away, and stops for the owner.

**Recorded, not gated:**
- the `1510` build times;
- the index build time, about 2 s: the cost of the first glossary detail of a new UTC day. The client sees it inside the `first-detail` rounds, where it overlaps the snapshot wait, and does not measure a day change;
- `web` memory, from `docker stats` after readiness and after both startup builds finish.

The budgets in the spec and the client come from this table.

**Evidence.**
- Slice A runs the client on today's code and records a baseline, expected to miss the detail and first-read budgets.
- Slice D runs it on the finished change and records the pass.
- Both runs go into this design's Evidence section and the perf README.

## Risks / Trade-offs

- **[The index's order or total drifts from the SQL path]** → It shares the SQL fragments and the key function, and the equivalence tests compare both paths on varied fixtures. The SQL path stays in production for the catalog routes, so a drift would also show up there.
- **[The first browse of a new UTC day costs about 2 s]** → This happens once a day, only for the first glossary detail. Accepted for exact ordering (Decision 1).
- **[The startup builds contend on 2 CPUs]** → Both builds are needed for the first detail. The budget measures the combined effect, and a miss stops for the owner.
- **[The one-pass read parses about 6,000 payloads only to drop them]** → That costs well under a second, and the measured passes it replaces cost about 4 s.
- **[A stale index between an import's completion and the next read]** → Every read checks the latest import first. The rows of a deleted card are skipped, as today.
- **[The 5,000 ms first-read budget rests on an estimate]** → The keyset read is measured (1.35 s), but the .NET share (about 2 s) is inferred. Slice C runs second and measures the build. If the median of three builds is above 4,000 ms, it stops for the owner before slice B.

## Migration Plan

Nothing to migrate: no schema, shape, or contract changes, and no new setting. The existing `Catalog:RulesSupport:BuildAtStartup` switch now also covers the index warm-up, and the operations guide says so. The change ships with the next `web` image. Rolling back means reverting the merge, and nothing persists.

## Open Decisions

1. **Answered 2026-12-03: coverage keeps blocking.** The Repository Owner answered "this is fine" to the 5-second first read, and approved the plan ("Approve both") through the orchestrator the same day. The question was: is a 5-second first read after a restart acceptable, or should coverage stop blocking? This change halves the wait by making the snapshot build cheaper. The alternative is a fourth coverage state, `pending`:
   - the list and detail would answer at once, in about 0.1 s, while the build runs;
   - the frontend would show "Coverage loading" and refetch.

   That changes the glossary contract, the OpenAPI document, the frontend and three specs. The recommendation is to keep blocking: the wait happens only right after a restart or an import, and the budget makes it about 5 s or less. The non-blocking state can follow as its own change if 5 seconds still feels slow.
2. **Follow-up, not a choice for this change:** serving the catalog's keyword-only and unfiltered `/cards` browse from the same index. Those routes take 2.4–2.5 s today.

## Evidence

### Slice A Baseline (2026-12-03)

The glossary perf client ran on unchanged code: `node scripts/perf/glossary/perf.mjs --out .tmp/perf/glossary/baseline.json`, after the slice's setup on `grimoire-validate`, with the full seed (33,383 snapshot cards), the owner's 2026-11-06 edition (266 mechanics), and `web` and `db` each limited to 2 CPUs and 2 GiB. The 1-minute load was 4.39 at the start (after a 150 s wait) and 4.26–4.54 at each restart round. As planned, the run missed: `detail-repeat`, `detail-spread`, `first-list` and `first-detail` missed, and everything else passed with zero errors.

| Workload | Budget | Measured (p95 per repetition, or each round) | Verdict |
| --- | --- | --- | --- |
| `list` | 50 ms | 7.2 · 6.0 · 7.2 | Pass |
| `search` | 50 ms | 4.8 · 4.5 · 7.0 | Pass |
| `detail-repeat` | 150 ms | 2,242 · 2,278 · 2,273 | Miss |
| `detail-spread` | 150 ms | 2,315 · 2,235 · 2,278 | Miss |
| `detail-no-examples` | 150 ms, not gated | 2.9 · 2.8 · 2.5 | Recorded |
| `first-list` | 5,000 ms | 7,023 · 7,466 · 6,986 | Miss |
| `first-detail` | 5,000 ms | 9,938 · 9,821 · 9,974 | Miss |

**What it shows:**
- **The example-card tail is the whole cost.** A detail that skips the catalog browse (`absorb`, `activate`, `attach`, `cast`, `counter`, chosen by untimed probes of 3–6 ms) answers in about 3 ms. So the coverage lookup, the presenter and HTTP cost almost nothing, and the 130–220 ms that Decision 10 could not account for sits on the browse side: the two browse queries plus the 12-card load. Slice B removes the browse queries; the gate then judges what remains.
- **First reads wait on the snapshot build.** `web` was ready 1.8–2.0 s after each restart and sign-in took about 0.2 s, so each first read paid the rest of a 7.2–7.9 s build, and `first-detail` the browse on top.
- **Snapshot builds (`1510`):** 7,241–8,458 ms, each with `cardCount` 33,383. Slice C's stop rule compares its median of three against 4,000 ms.
- **`web` memory (`docker stats`):** 356 MB after the first readiness, 374 MB after `first-list` and 376 MB after `first-detail`.
- One probe (`abandon`, 514 ms, examples total 0) was left out by the 500 ms cut: it paid the keyword-spelling cache's first read, as the implementation review predicted.

### Slice C Snapshot Builds (2026-12-03): Stopped for the Owner

The slice's setup rebuilt the `grimoire-validate` image from the slice's source, then the glossary perf client ran `--only first-list,first-detail` under the same limits, at a 1-minute load of 4.18–4.70 at each round (`.tmp/perf/glossary/slice-c.json`).

| Measure | Baseline (slice A) | Slice C |
| --- | --- | --- |
| `1510` after each `first-list` restart | 7,423 · 7,855 · 7,381 ms | 7,349 · 7,196 · 7,617 ms |
| Median of three | 7,423 ms | 7,349 ms |
| All restart builds in the run | 7,241–7,855 ms | 6,858–7,697 ms |
| `cardCount` | 33,383 | 33,383 |
| `first-list` | 6,986–7,466 ms | 6,880–7,273 ms |
| `first-detail` | 9,821–9,974 ms | 9,444–10,249 ms |

The build that ran during setup, at a load above 30, took 41,212 ms and is left out.

**The median, 7,349 ms, is above the 4,000 ms stop line, so the slice stops for the owner before slice B, as task 3.3 requires.** The one-pass read is correct and reviewed, but it saves well under a second. The Risks section named the cause: the keyset read was measured at about 1.35 s, but the .NET share, estimated at about 2 s, was inferred. It is in fact about 6 s: parsing every payload into facts and deciding each card against the manifest, on 2 CPUs. Reading less SQL cannot meet the 5,000 ms first-read budget, so slice B alone would still miss both first-read gates.

## Plan Review Evidence

### Round 1 (2026-12-03)

Two independent reviewers read the committed plan (`29395d46`, `4e97eb45`): one checked technical correctness against the code, the other governance, the specs and the perf client plan. `openspec validate --strict` and `pnpm run check:openspec` passed.

**Material findings, all incorporated:**
1. **One build slot for the index.** One build per (import, date) key allowed two builds at once, which broke the spec's memory and build clauses. The index now copies `RulesSupportSnapshots`' single slot, read loop and replacement rule (Decision 1, spec "Builds").
2. **Import ordering.** "This import or a newer one" cannot be decided from a Guid. The index is now tagged with `RulesSupportImport` and compared with `RulesSupportImport.Compare` (Decision 1, spec "Freshness").
3. **Cancellation exemption.** The cancellation rule in "Catalog Read Feature" exempted only the snapshot build, so the index build conflicted with it. A MODIFIED delta extends the exemption, with a scenario.
4. **Coordination.**
   - The overlap with `adopt-independent-change-conventions` slice E on `CatalogModule.cs` is now named and serialized.
   - `package.json` left the write set, because the `test:scripts` glob selects the new test.
5. **Ledger rule.** Parallel slices would have had several branches ticking one ledger. One contributor now builds the slices in order, and the orchestrator claims and narrows per slice (Decision 9).
6. **Write-set gaps.** `RulesSupportStartupBuildTests.cs` was added for the startup tests. The two `PlaytestSupport` test files are now owned. `CatalogReadTestHost.cs` stays untouched, because the three-argument constructor stays.
7. **Load rule.** The client now waits a bounded time for a load ceiling before the run and before each restart round, refuses if the load never falls, and records each load. The ceiling is an option, and the spec says it fits this machine (Decision 6).

**Minor findings incorporated:**
- request-started builds are awaited at shutdown;
- the keyword text comes from PostgreSQL, with null elements and repeated keys handled;
- `first-detail` is pinned to `flying`;
- `docker logs --since` the run start;
- the setup and validate order is spelled out;
- the edition copy is per worktree;
- slice C's stop rule is set at 4,000 ms;
- the "Read only" label and the origin wording are fixed;
- scenarios were added for cancellation, shutdown, privilege loss and the switch turned off;
- the operations guide's "Slow first read" bullet was added to task 5.2;
- the Migration Plan's switch note;
- the `/cards` refactor note.

**Measured during review** (Measured Baseline):
- the keyset read takes 1,343–1,347 ms;
- the 12-card tail executes in under 1 ms;
- the 33,390-card count came from a probe with a wrong format list, and the app's formats give 33,383, which matches event `1510`.

### Round 2 (2026-12-03)

One fresh reviewer rechecked the revision (`59ce66d4`) against the code. It confirmed that round 1's seven material findings were resolved. It found that the MODIFIED "Catalog Read Feature" delta is a faithful copy, and that the per-slice claim flow fits `pnpm change:claim`. `openspec validate --strict` and `pnpm run check:openspec` passed.

**Material finding, incorporated:**
- Slice C would have broken `RulesSupportRoutePostgreSqlTests.cs`, which matches the deleted id query's SQL text in four places. The file is now in slice C's write set. Its matches are retargeted to the keyset SQL, and the tests keep their intent (Decisions 8 and 9, task 3.2).

**Minor findings, incorporated:**
- with the same import, the index date never goes backwards near midnight;
- the whole `KeywordBrowseAsync`, the import observation included, runs inside the failure classification;
- the equivalence test keeps test-local copies of the old SQL;
- the build's `READ ONLY` transaction uses its own private raw-command helper, as the existing readers do;
- the two "Shutdown" bullets are merged, and the proposal's key wording and documentation list are corrected;
- slice C's evidence also records `cardCount` 33,383.

### Round 3 (2026-12-03)

A narrow recheck of `48367cce` confirmed the route-test retarget is safe. Those tests capture only the snapshot reader's statements, so the keyset SQL cannot collide with other reads. It also confirmed the `SetReadOnlyAsync` choice and that the write set agrees everywhere.

**Material finding, incorporated:**
- The spec's Builds clause still let a same-import build with an earlier date replace the held index, against the design's date rule. The clause now reads "unless the held index's import is newer, or is the same import with a later date".

**Minor findings, incorporated:**
- a read uses the index its awaited build produced when it fits, so a read near midnight cannot loop;
- the place count of the route-test matches is corrected.

### Round 4 (2026-12-03): Closeout

A narrow recheck of `e412f6fb` confirmed all three round-3 fixes. It checked a new import and a date change arriving together, and found that no index of an older import or another date can be served; the worst case is one extra build.

**Minor findings, incorporated:**
- the Memory clause allows an index a read in progress still holds;
- "the date never goes backwards" is scoped to the same import;
- an equal key now replaces the held index in both the spec and the design.

No further material feedback remains, and plan review is closed.

**Not changed:**
- the requirement's placement in `modern-dotnet-platform`, which the reviewer found acceptable;
- the existing null-keyword defect in the spellings cache, recorded as a separate small fix.

## Implementation Review Evidence

### Slice A: Glossary Perf Client (2026-12-03)

An independent reviewer read the client against Decisions 6 and 10, the sibling clients, the shared helpers, and the server's glossary and logging code, over three rounds.

**Material findings, fixed:**
- **A fast degraded answer passed.** The checks accepted a `200` whose coverage or example catalog was not `available`, which the server returns at once after a failed build. Every answer now needs rules and coverage `available`, and a detail needs its example catalog `available`; the fixture check refuses the same. Tests cover a degraded list, detail and restart round.
- **`detail-no-examples` could time the wrong path.** The first baseline showed that every mechanic names catalog keywords, so the planned selection found none, and its error ended the run. The client now probes, untimed, up to ten mechanics with no Commander coverage and keeps those whose detail has no example cards and answered within 500 ms, because a total of 0 also comes back from a full browse that filters every card out, which costs seconds. Each probe is recorded in the report.

**Minor findings, fixed:** the output directory is made before the lock is taken; readiness polls time out after 5 s and always read the body; each round records its sign-in time; memory is sampled after the first readiness too, and a failed sample no longer replaces a measured record; a workload that cannot run is recorded with its error and the run goes on, a miss when gated; the README says the catalog size is not checked and points to the `1510` `cardCount`.

**Recorded, not changed:**
- the rounds already measured are lost when a later round of the same workload throws; the workload still misses;
- the first probe can pay the keyword-spelling cache's first read and be left out, which only drops a candidate;
- `parseMemoryUsage` is imported from the playtest client; moving it to `scripts/perf/lib/` is outside slice A's write set.

The final recheck found no further material feedback.

### Slice C: One-Pass Snapshot Read (2026-12-03)

An independent reviewer read the change against Decision 4, the "Card Rules Support Read Model" requirement, the snapshot builder, the facts parser, the table definition, and every source and sink of the stream. It also built and ran the rules-support tests (201 passed, 6 opt-in skipped).

It found no material issue. It confirmed:
- the same cards, order, facts and `Completed` count, in one read-only `REPEATABLE READ` transaction with the import first;
- that the keyset bound is the last raw row, so a batch of cards legal nowhere still moves on, and an exactly full batch ends on the next, empty one;
- that `IsLegalAnywhere` agrees with the replaced SQL and the builder on every payload shape (non-object maps, non-string and null statuses, duplicate keys, case);
- that the equivalence tests are not vacuous, and the four retargeted route-test matches (`c.id > @after`, sent only by the build's card read, right after the import read) keep each test's intent.

**Minor findings:** a stale class-comment comparison and the placement of the test's `BuildRead` constant, both fixed. **Recorded, not changed:** the first batch starts after the nil identifier, so a card stored with the all-zero identifier would be skipped; Scryfall Oracle identifiers are random version-4 identifiers, and the code comment states the assumption.

No further material feedback remains.
