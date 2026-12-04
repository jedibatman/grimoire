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

`CatalogKeywordBrowseIndex`, in `Catalog/Internal/Reading/`, is owned by the singleton `CatalogReadService`, which creates it and disposes it. (As built in slice B: the plan registered the index as its own singleton in `CatalogModule.cs`, but another change had claimed that file. The read service is already the one instance every caller shares, so it can own the index, and no registration changes.) It holds one immutable index, tagged with the import it was read from (`RulesSupportImport`: id, finish time, insert time) and its UTC browse date:

- `Guid[] ids`: every browsable Oracle card in browse order. "Browsable" means it passes the browse base filter (`CatalogSearchSql` `BaseWhere`).
- `FrozenDictionary<string, int[]> positions`: for each keyword-equality key (`CatalogKeywords.Key` of each stored spelling), the ascending positions of the cards whose stored keywords include a spelling with that key.

**The build** is one read-only `REPEATABLE READ` transaction, marked `READ ONLY` through a raw `NpgsqlCommand` on the context's connection, because the context's read-only interceptor admits only `SELECT` and `SHOW`. The index keeps its own private `SetReadOnlyAsync`, like the three Catalog readers that already each keep one (`CatalogRulesSupportCards`, `CatalogDeckCards`, `CatalogCommanderLegalCards`). Merging those copies is out of scope. It reads the latest completed import (id, finish time and insert time, as `CatalogRulesSupportCards.ObserveAsync` reads them), then a new `CatalogSearchSql.KeywordBrowseIndex(today)`:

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
- **Shutdown.** A request cancelling never cancels the build; a host shutdown does. The index owns a stopping source and a `StopBuildsAsync()` that cancels it and awaits the build in flight, whether the warm-up or a read started it. (As built, the source is not linked to `ApplicationStopping` as the snapshot's is: the web host's stop reaches it through `StopBuildsAsync`, which is the only stop path.) `CatalogSupportManifestWarmup.StopAsync` calls it, so the provider is never disposed under a running build. Today's SQL path also has no backoff and also costs about 2 s per failing request, so a failure costs no more than it does today.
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

**Expected build time:** about 1.35 s of reading (keyset batches, measured), plus about 2 s of facts and assessment, plus parsing about 6,000 more payloads that are then dropped. That is roughly 3.5 s instead of 7.3–8.2 s. (Superseded: slice C measured 7,349 ms, because the .NET share is about 6 s, not 2 s; see Risks and Decision 11.) Slice C measures it through event `1510`, and stops for the owner if the median of three builds is above 4,000 ms.

The snapshot does not depend on read order: `Build()` sorts its lists, and its cards are a frozen dictionary. An unordered streaming read is therefore a valid fallback if keyset batches miss, with the equivalence test comparing sets instead of order.

**Rejected alternatives:**
- trimming the payload in SQL (measured slower);
- one unbatched streaming query (no better than keyset batches, and it gives up the batch bound);
- an on-disk snapshot cache (new infrastructure plus serialization, for a once-per-start saving).

### 5. Startup warm-up under the existing switch

`CatalogSupportManifestWarmup.StartAsync` also starts `CatalogReadService.WarmKeywordIndexAsync` in the background, reaching the index through the injected read service, when `Catalog:RulesSupport:BuildAtStartup` is on. It runs alongside the snapshot warm-up and does not depend on the support manifest's availability, because the index never reads the manifest. Like the snapshot warm-up:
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

A revoked privilege during an index build invalidates readiness and reaches `KeywordCardsAsync` as `CatalogReadUnavailableException`, because the build runs inside the same failure classification as `ReadAsync` (Decision 1). So the detail still answers the catalog state instead of failing. A failed startup warm-up is not remembered, and the first read retries. Because the warm-up reads through `ReadAsync`, a privilege denied during it invalidates readiness, as the snapshot warm-up's denied observation does.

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

The `write-set.json` is in phase `planned`. One contributor, this change's session, builds the slices one after another, in the order A, C, B, P, D, each on `change/speed-up-mechanic-glossary/<a|c|b|p|d>` cut from `main`. With one contributor, each slice branch ticks its own tasks and records its own evidence and review in this design, so there is no shared-ledger conflict. The orchestrator claims, merges and narrows.

**Order.** C comes before B because C is small and settles the first-read estimate that the budget rests on. Slice P was added after slice C stopped, and comes after B and before D, as the owner chose (Open Decision 3).

| Slice | Owned | Shared |
| --- | --- | --- |
| A: perf client | `scripts/perf/glossary/**` | `scripts/perf/README.md` |
| C: one-pass snapshot read | `CatalogRulesSupportCards.cs`, `tests/…/Catalog/RulesSupport/CatalogRulesSupportCardsPostgreSqlTests.cs`, `tests/…/Catalog/RulesSupport/RulesSupportRoutePostgreSqlTests.cs` | none |
| B: index and concurrent detail | `CatalogKeywordBrowseIndex.cs` (new), `CatalogReadService.cs`, `CatalogSearchSql.cs`, `CatalogSupportManifestWarmup.cs`, `GlossaryReadService.cs`, `tests/…/Catalog/Keywords/**`, `tests/…/Catalog/RulesSupport/RulesSupportStartupBuildTests.cs`, `tests/…/Playtesting/Glossary/**`, `tests/…/Catalog/PlaytestSupport/PlaytestCatalogTestHost.cs`, `tests/…/Catalog/PlaytestSupport/CatalogMechanicSupportTests.cs` | none (as built; the plan shared `CatalogModule.cs`) |
| P: snapshot build profiling | none as built (claimed: `Features/Catalog/Internal/RulesSupport/**`, `CatalogDeckCards.cs`, `Grimoire.GameRules/{Compilation,Snapshots,Capabilities}/**` and their tests, Decision 11) | `Dockerfile` |
| D: evidence and docs | none | `docs/architecture.md`, `docs/development/development.md`, `docs/operations/operations.md`, `scripts/perf/README.md` |

**Claims.** `write-set.json` lists the union in phase `planned`. On approval, the orchestrator claims only slice A's files. Before each later slice it widens `owned` and `shared` to that slice's files with `pnpm change:claim`. After each slice merges, it narrows back to nothing. This follows the parallel-changes guide.

**Overlaps.**
- **`adopt-independent-change-conventions`.** Its slice E owns `Features/Catalog/Internal/CatalogModule.cs`. The plan had slice B share that file for one `AddSingleton` line; as built, slice B leaves it alone (Decision 1), so the two changes no longer overlap.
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
- **First read after a start.** It should cost about the 3.5 s build (superseded by slice C's measurement; see Risks and Decision 11), so 5,000 ms is the tightest gate. In the baseline the build had started only about 0.3–0.7 s before the first read, so the read pays nearly the whole build. A miss is recorded, never tuned away, and stops for the owner.

**Recorded, not gated:**
- the `1510` build times;
- the index build time, about 2 s: the cost of the first glossary detail of a new UTC day. The client sees it inside the `first-detail` rounds, where it overlaps the snapshot wait, and does not measure a day change;
- `web` memory, from `docker stats` after readiness and after both startup builds finish.

The budgets in the spec and the client come from this table.

**Which slice each budget gates.** Slice B gates `detail-repeat` and `detail-spread`, and records `first-list` and `first-detail` without gating them. Slice P gates `first-list` and `first-detail`, with the warm budgets still passing. Slice D runs every workload on the finished change. (Set 2026-12-03 with Open Decision 3: the plan had slice D alone gate everything, but slice C showed that slice B cannot meet the first-read budgets.)

**Evidence.**
- Slice A runs the client on today's code and records a baseline, expected to miss the detail and first-read budgets.
- Slices B and P each run it for the budgets they gate.
- Slice D runs it on the finished change and records the pass.
- Each run goes into this design's Evidence section, and the slice A and D runs also into the perf README.

### 11. Slice P: profile the snapshot build and cut its .NET share

Added 2026-12-03 with Open Decision 3. Slice C showed that the build's SQL is no longer the problem. Its .NET work is inferred at about 6 s of the 7.3 s build on 2 CPUs: the build time less the measured keyset read (Evidence). Per card, that work is:
- payload text to facts: `CatalogRulesSupportCards.Facts`, through `CatalogDeckCards.Facts`;
- the support decision, `CapabilityBundle.Decide` in `Grimoire.GameRules`, which runs `CardSnapshotNormalizer.Normalize` (`Snapshots/`) and `SupportManifest.Assess`, which compiles the card with `OracleCompiler.Compile` and checks it with `Agrees` (`Compilation/`);
- the snapshot's bookkeeping: `RulesSupportSnapshot.Add` less the decision it calls, and `Build`.

**What the in-process profile found** (Evidence, Slice P In-Process Stage Profile). On one thread, with the host's other cores free, the warm build is about 3.3 s: facts about 1.25 s, the support decision about 1.8 s (mostly `Assess`), and `Build` about 0.15 s. The first pass after start adds about 2.3 s, mostly in the Oracle compiler, because its code still runs unoptimized until the JIT recompiles it. That is the state the startup build runs in. A build allocates about 2.6 GB. Only about 10% of legal cards share their Oracle text with another, so a per-card cache of the decision saves little. The owner's instruction named caching as an example, not a requirement, and the orchestrator confirmed "start warm" is in scope (2026-12-03).

**Profile in the container too.** This is scratch work, and nothing from it is committed. It confirms the split under the real limits:
- It runs on `grimoire-validate`, after the slice's setup, under the 2-CPU, 2 GiB limits and the load ceiling.
- **Tracing.** The build starts within about 2 s of launch, so a tool that attaches to a running process misses it. Instead the runtime writes the trace itself: a scratch `web` container started with the EventPipe environment variables (`DOTNET_EnableEventPipe=1`, `DOTNET_EventPipeConfig` naming `Microsoft-DotNETCore-SampleProfiler` and the runtime's GC and JIT events, `DOTNET_EventPipeOutputPath` on a mounted directory under the ignored `.tmp/`), through a Compose override file kept in `.tmp/`. The override sets the 2-CPU, 2 GiB limits itself, the run holds the validate-profile lock, and the output directory is writable by the container's non-root `APP_UID` user. Afterwards `web` is recreated from the committed Compose file and the limits reapplied. The trace is read locally, outside the repository, with the `dotnet-trace` global tool and a scratch program on the TraceEvent library, both from nuget.org, so nothing new enters the image.
- Three builds traced and three untraced, so the Evidence shows the tracing overhead next to each `1510` `elapsedMs`.
- The Evidence records the inclusive share of: facts, `Normalize`, `Compile`, `Agrees` and the rest of `Assess`, the snapshot's bookkeeping, the SQL read, JIT, and garbage collection.

**Cut what the profiles name.** Candidates are applied one at a time, in this order, and each is kept only if it removes the cost the profiles showed while the snapshot's content stays the same:
1. **Start warm.** Planned: first a free pre-check, running the scratch container with the runtime's tiered-compilation environment variables to see how much of the first-pass cost is unoptimized code rather than compiling. Then publish the hot assemblies precompiled with ReadyToRun, on the Dockerfile's publish line only, with an architecture-mapped runtime identifier, and keep it only under a cost rule of at most 30 s more `docker build` or stack-lane time and 50 MB more image.

   **Outcome (2026-12-04; Evidence, Slice P Container Profile And Start Warm).** ReadyToRun did not help: precompiling the two Grimoire assemblies, or every assembly in the publish output, left the build at 7.8–8.1 s against 7.4–7.8 s without it, and added 11 MB or 45 MB of image. So it is dropped, and its cost rule is moot. The pre-check found the cause instead. The runtime's tiered compilation waits until no new method has been compiled for 100 ms before it starts counting calls and recompiling hot methods with optimization. A startup that keeps compiling new methods, as the snapshot build does from about 2 s after launch, keeps restarting that wait, so the build ran mostly on unoptimized code. `DOTNET_TC_CallCountingDelayMs=0` removes the wait: the build's median fell to 3,914 ms on the unchanged image. Turning profile-guided optimization off as well (`DOTNET_TieredPGO=0`) reached 3,374 ms, but it would give up that optimization for the life of every process, so it is not taken.
   - **Where.** One `ENV DOTNET_TC_CallCountingDelayMs=0` in the Dockerfile's runtime stage, beside `ASPNETCORE_HTTP_PORTS`, so it reaches every role the image runs: `web`, `worker`, `migrate` and the one-shot commands. Hot methods of each are recompiled sooner. Results cannot change, but optimized code can: with profile-guided optimization on, a method's optimized code is built from the profile it gathers just after it turns hot, which is now during the startup build rather than after it, and methods hot only during startup now get optimized too, at some JIT and code-memory cost. The warm budgets and a comparison with slice B's warm figures guard steady-state requests (task 5.5). Local runs, tests and `release:prepare` do not see it.
   - **Costs.** None to the build: an `ENV` line adds 198 bytes of image metadata and no build step, so `docker build`, the stack lane and `release:prepare` are unchanged and are not re-measured.
2. **Parse less.** Read only the fields the facts use, with `Utf8JsonReader`, instead of building the whole document (about 1.25 s and 0.5 GB in the in-process profile, measured on raw Scryfall card JSON rather than the stored payload).
3. **Allocate less in the decision.** Cut the allocation in `Compile` and `Assess` (about 1.8 GB per build today), which costs garbage collection on 2 CPUs. Examples: reusing buffers, and avoiding intermediate strings and lists.
4. **Cache the manifest check within one build.** This applies only where the profile shows a repeated input: about 10% of legal cards repeat their whole Oracle text, but about 39% of Oracle lines repeat, so a cache below the card, such as per line, may hit more if the compiler's cost is per line. Each Oracle card appears once per build, and the gate restarts `web`, which empties any in-process cache. So only hits inside one build count, and a cache across builds cannot help the gate. The cache memoizes a pure function, such as compiling one face's rules text, whose key is its complete input. The slice shows, in the code and a test, that the key covers everything the function reads.
5. **Use both CPUs.** Decide batches on two workers and hand the sink the cards in the same id order. The index warm-up of Decision 5 runs on the same 2 CPUs at the same time, so the gate run, not the build time alone, judges this one.

**Stop rule.** After each candidate, three untraced builds are timed, as in slice C. The slice moves to the perf gate once their median is at most 4,000 ms. After slice B those startup builds already contend with the index warm-up, so the 1,000 ms margin covers the offset between restart and build start, and the detail's tail. Otherwise it tries the next candidate. When none remains, it records the profile and the best median, and stops for the owner (Risks).

**Constraints.** The snapshot keeps every card, assessment, blocker key, list and count it has today. No change to the support manifest, the rules-support semantics, the diagnostic events, the API contracts, or the app's settings; no new dependency, schema or infrastructure. The runtime setting is an image environment variable, not an app setting: the app reads no new configuration, and nothing outside the image changes.

**Write set.** Profiling writes nothing, so it needs no claim. The orchestrator claims slice P's files in one go:
- owned: `Features/Catalog/Internal/RulesSupport/**`, `Features/Catalog/Internal/DeckSupport/CatalogDeckCards.cs`, `src/backend/Grimoire.GameRules/{Compilation,Snapshots,Capabilities}/**`, `tests/…/Catalog/RulesSupport/**`, and `tests/Grimoire.GameRules.Tests/{Compilation,Snapshots,Capabilities}/**`;
- shared: `Dockerfile`, and `tests/Grimoire.GameRules.Tests/PublicSurface.txt` (only if a cut changes public `GameRules` API, which the slice avoids). As built, slice P changed only the `Dockerfile`, and narrows its claim to it.

The orchestrator narrows the claim on `main` to the files the slice actually changed, after its merge.

**Tests and full-seed check.**
- For a cut that changes code, an equivalence test builds the snapshot with and without the cut over the rules-support PostgreSQL fixtures. It compares every card's assessment, blocker keys and list membership, and the counts. The runtime setting changes no code, so it needs no equivalence test, only the full-seed check.
- Small fixtures cannot catch a cache key that collides on real data, or a runtime setting that changes behavior. So the slice also compares the full-seed snapshot on `grimoire-validate` before and after, with a scratch script over the rules-support read routes. It compares every list's count, and a SHA-256 digest of every card's assessment and blocker keys in id order. The result goes into the Evidence section.
- The existing snapshot, route and startup-build tests pass unchanged.

**Gates.** `first-list` and `first-detail` at most 5,000 ms in each round (Decision 10), with every warm budget still passing, and the `1510` times recorded. A miss is recorded, never tuned away, and stops for the owner.

## Risks / Trade-offs

- **[The index's order or total drifts from the SQL path]** → It shares the SQL fragments and the key function, and the equivalence tests compare both paths on varied fixtures. The SQL path stays in production for the catalog routes, so a drift would also show up there.
- **[The first browse of a new UTC day costs about 2 s]** → This happens once a day, only for the first glossary detail. Accepted for exact ordering (Decision 1).
- **[The startup builds contend on 2 CPUs]** → Both builds are needed for the first detail. The budget measures the combined effect, and a miss stops for the owner.
- **[The one-pass read parses about 6,000 payloads only to drop them]** → That costs well under a second, and the measured passes it replaces cost about 4 s.
- **[A stale index between an import's completion and the next read]** → Every read checks the latest import first. The rows of a deleted card are skipped, as today.
- **[The 5,000 ms first-read budget rests on an estimate]** → The keyset read is measured (1.35 s), but the .NET share (about 2 s) is inferred. Slice C runs second and measures the build. If the median of three builds is above 4,000 ms, it stops for the owner before slice B. **Realized:** the median was 7,349 ms and the .NET share is about 6 s. Slice P profiles and cuts it (Decision 11).
- **[The call-counting setting stops working silently]** → `TC_CallCountingDelayMs` is a runtime configuration knob, not a documented app setting, so a later .NET runtime could rename or ignore it, and the build would return to about 7.5 s with nothing failing. The `1510` build time is the signal. Slice P's gate run records the setting in the `web` container's environment beside the `1510` times, and the operations guide (task 6.2) says to rerun the `first-list` workload after any bump of the `aspnet` runtime image or the SDK, expecting a build of about 4 s. It is measured on arm64 only; amd64 is checked only by CI's image job building and serving.
- **[Earlier recompilation costs elsewhere]** → Every role now starts counting calls at once, so the runtime recompiles hot methods while startup is still busy, on a background thread. On 2 CPUs that is what made the build faster. Which methods are optimized, and from which profile, also changes (Decision 11). The gate run checks that warm requests stay within budget, and its comparison with slice B's warm p95s and `web` memory shows any change.
- **[Profiling finds no cut that reaches 5,000 ms]** → Slice P records the profile and its best measured build, and stops for the owner. The non-blocking coverage state of Open Decision 1 remains the fallback, as its own change.

## Migration Plan

Nothing to migrate: no schema, shape, or contract changes, and no new app setting. The image sets the runtime's `DOTNET_TC_CallCountingDelayMs=0` (Decision 11); a container can override it. The existing `Catalog:RulesSupport:BuildAtStartup` switch now also covers the index warm-up, and the operations guide says so. The change ships with the next `web` image. Rolling back means reverting the merge, and nothing persists.

## Open Decisions

1. **Answered 2026-12-03: coverage keeps blocking.** The Repository Owner answered "this is fine" to the 5-second first read, and approved the plan ("Approve both") through the orchestrator the same day. The question was: is a 5-second first read after a restart acceptable, or should coverage stop blocking? This change halves the wait by making the snapshot build cheaper. The alternative is a fourth coverage state, `pending`:
   - the list and detail would answer at once, in about 0.1 s, while the build runs;
   - the frontend would show "Coverage loading" and refetch.

   That changes the glossary contract, the OpenAPI document, the frontend and three specs. The recommendation is to keep blocking: the wait happens only right after a restart or an import, and the budget makes it about 5 s or less. The non-blocking state can follow as its own change if 5 seconds still feels slow.
2. **Follow-up, not a choice for this change:** serving the catalog's keyword-only and unfiltered `/cards` browse from the same index. Those routes take 2.4–2.5 s today.
3. **Answered 2026-12-03: slice B, then profile.** After slice C stopped (Evidence), the Repository Owner answered "Slice B, then profile" through the orchestrator: build slice B now, gated only by the warm detail budgets, then add a slice that profiles the snapshot build's .NET share and cuts it to bring the first read under 5 s. The first-read budgets gate that slice (Decision 11), not slice B.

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

### Slice B Warm Detail (2026-12-03)

After the slice's `pnpm validate` passed, the setup was redone on a `grimoire-validate` image rebuilt from the slice's source, and the glossary perf client ran every workload under the same limits (`.tmp/perf/glossary/slice-b.json`). The 1-minute load was 4.47 at the start (after a 165 s wait) and 3.95–4.71 at each restart round. An earlier attempt refused because other work held the load at 25–34 for the whole 10-minute wait; it measured nothing.

| Workload | Budget | Baseline (slice A) | Slice B (p95 per repetition, or each round) | Verdict |
| --- | --- | --- | --- | --- |
| `list` | 50 ms | 6.0–7.2 | 8.0 · 6.6 · 7.3 | Pass |
| `search` | 50 ms | 4.5–7.0 | 4.9 · 6.7 · 6.6 | Pass |
| `detail-repeat` | 150 ms | 2,242–2,278 | 21.0 · 17.4 · 17.8 | Pass |
| `detail-spread` | 150 ms | 2,235–2,315 | 8.3 · 9.8 · 12.1 | Pass |
| `detail-no-examples` | not gated | 2.5–2.9 | 2.4 · 2.4 · 2.3 | Recorded |
| `first-list` | 5,000 ms, gated in slice P | 6,986–7,466 | 7,066 · 6,777 · 6,871 | Recorded (miss) |
| `first-detail` | 5,000 ms, gated in slice P | 9,821–9,974 | 7,131 · 7,073 · 7,360 | Recorded (miss) |

**What it shows:**
- **Warm detail now costs the 12-card tail and nothing more.** Both gated detail workloads sit at 8–21 ms, about a hundredth of the baseline, and a different mechanic each request (`detail-spread`) is as fast as a repeated one, so no per-mechanic cache is doing the work.
- **The first detail lost its browse.** It now waits about as long as the first list (0.1–0.5 s more), because the index builds alongside the snapshot (Decisions 3 and 5) instead of after it. Both first reads still wait on the snapshot build, which is slice P's work.
- **Snapshot builds (`1510`):** 7,142–7,661 ms across the six restarts, each with `cardCount` 33,383, about the same as slice C. The build during setup, at a load above 25, took 43,036 ms and is left out.
- **`web` memory (`docker stats`):** 369 MB after the first readiness, 371 MB after `first-list` and 377 MB after `first-detail`, within 20 MB of the baseline.
- **Validation:** the slice's first `pnpm validate` failed one test outside this change, `DashboardSnapshotStatusAndFreshnessPostgreSqlTests.APricingRefreshAtOrBeforeTheCaptureIsNotReported(refreshHoursAgo: -3)`, at a host load near 9. It passed twice on its own, and the second full `pnpm validate` passed on every lane.

### Slice P In-Process Stage Profile (2026-12-03)

A scratch harness, not committed, timed the snapshot build's .NET stages in the test process, with no database. It used the committed seed, one print per Oracle id, which gives 39,412 cards, 33,383 of them legal. Each stage ran on one thread, with the host's other cores free for the runtime's background JIT and garbage collection, so the first-pass cost under 2 CPUs may be higher. Raw Scryfall card JSON stood in for the stored payload. In the first pass `Compile` and `Assess` ran before `Add`, so the first-pass cost of `Add` itself was not measured. It ran while no measurement needed a quiet machine. It ran each stage over every card twice; the first pass pays the JIT.

| Stage | First pass (ms) | Second pass (ms) | Allocated |
| --- | --- | --- | --- |
| Facts from payload, with the legality filter | 1,214 | 1,274 | 0.52 GB |
| `CardSnapshotNormalizer.Normalize` | 283 | 101 | 0.15 GB |
| `OracleCompiler.Compile` (run first, so it pays the compiler's JIT) | 3,146 | 851 | 1.75 GB |
| `SupportManifest.Assess` (compiles, then `Agrees`) | 1,708 | 1,791 | 1.85 GB |
| `RulesSupportSnapshotBuilder.Add` over every card | 1,845 | 1,937 | 2.06 GB |
| `RulesSupportSnapshotBuilder.Build` | 388 | 145 | 0.01 GB |

**Repeats:** 30,164 distinct Oracle texts among 33,383 legal cards, 1,555 distinct face texts of 1,726, and 37,516 distinct lines of 61,825.

**What it shows:**
- On a fast core the warm build is about 3.3 s: facts and `Add`.
- The first pass adds about 2.3 s, mostly while the compiler's code is still unoptimized.
- A build allocates about 2.6 GB.

Inside the 2-CPU container, with the 1.35 s keyset read, that is consistent with the measured 7.1–7.7 s. Decision 11 orders its candidates from this.

### Slice P Container Profile And Start Warm (2026-12-04)

Scratch runs on `grimoire-validate` after the slice's setup (reset, catalog bootstrap, rules ingest), under the 2-CPU, 2 GiB limits, each holding the validate-profile lock. Each row is the `1510` `elapsedMs` of startup builds after `docker restart web` or a recreate, three per row unless noted, each with `cardCount` 33,383. The first restart build after a setup, about a minute after the import and rules ingest, took 12.0–13.0 s each time the run waited 30 s first (8.0 s and 35.9 s when it did not), so the later runs discard it as a warm-up; the first pre-cut median (7,805) and the first precompiled run include it. The perf client's restart rounds come minutes later, after its latency workloads, and slice B's rounds showed no such outlier.

**Traced builds.** Three builds ran with the EventPipe variables (sample profiler, runtime GC and JIT events) at 8,830, 9,059 and 8,517 ms, against 7,551–8,687 ms untraced on the same precompiled image (the six matrix builds, median 7,911, plus 8,052, 8,072 and 7,596 from other runs), so tracing adds about 0.5–1 s. Each trace's build window held about 5,700–6,000 working samples (about 1 ms each, threads parked in a wait left out). A sample counts toward every frame on its stack, so nested rows overlap, and the rows do not add up: the JIT inlines some methods, which then appear under their callers. The SQL read cannot be separated, because the whole build runs inside the read's asynchronous loop, so every sample also carries its Npgsql and EF Core frames. The analyzer's output for all three traces is kept beside them in the ignored `.tmp/p/traces/analysis.txt`.

| Frame on the stack | Share of working samples |
| --- | --- |
| `CatalogRulesSupportCards.Facts` | 21–22% |
| `CatalogDeckCards.Facts` | 31% |
| Any `System.Text.Json` frame (payload parsing) | 29% |
| `RulesSupportSnapshotBuilder.Add` | 65–66% |
| — `CapabilityBundle.Decide` | 57–59% |
| — — `OracleCompiler.Compile` | 41–42% |
| — — `CardSnapshotNormalizer.Normalize` | 14% |
| — — `SupportManifest.Agrees` | 9–10% |
| `RulesSupportSnapshotBuilder.Build` | 2–3% |

In each build window the runtime spent 1.9–2.3 s of CPU compiling about 10,500 methods across all threads, and paused 155–204 ms for 29–30 collections of about 3.1 GB allocated. A deviation from task 5.1: the pre-check and the traces ran on the image that precompiled the Grimoire assemblies, not the pre-cut image. The run's `catalog:bootstrap` and `rules:ingest` steps rebuild the image, and they picked up the ReadyToRun `Dockerfile` edit made while the run was going. The first three untraced builds and the "before" digest ran on the pre-cut image, because `docker restart` keeps a container's image. The matrix below, run afterwards on separately tagged images, shows the precompiled image builds no faster than the plain one.

**Tiered-compilation pre-check and ReadyToRun.** Medians of three builds:

| Image | Runtime setting | Median (ms) |
| --- | --- | --- |
| Pre-cut | none | 7,805, 7,369, 7,468 (three runs of three) |
| Pre-cut | `DOTNET_TieredPGO=0` | 5,265, 5,414 |
| Pre-cut | `DOTNET_TC_CallCountingDelayMs=0` | 3,914 |
| Pre-cut | both | 3,374 |
| Grimoire assemblies precompiled | none | 8,007, 7,814; and 8,072 in a first run whose median includes a 35.9 s warm-up build (its other two: 8,072 and 7,596) |
| Grimoire assemblies precompiled | `DOTNET_TieredPGO=0` | 5,871, 5,586, 5,694, 5,435 |
| Grimoire assemblies precompiled | `DOTNET_TC_QuickJitForLoops=0` | 7,688 |
| Grimoire assemblies precompiled | `DOTNET_TieredCompilation=0` | 6,527 |
| Every assembly precompiled | none | 8,133 |
| Every assembly precompiled | `DOTNET_TieredPGO=0` | 5,760 |
| **As committed:** pre-cut plus `ENV DOTNET_TC_CallCountingDelayMs=0` | — | **3,943** (4,091, 3,930, 3,943) |

Image sizes: 368,603,296 bytes pre-cut; 379,773,509 (+11.2 MB) with the Grimoire assemblies precompiled; 413,792,194 (+45.2 MB) with every assembly precompiled; 368,603,494 (+198 bytes) as committed.

**What it shows.** Compiling is not the main cost: precompiling either set of assemblies left the build no faster, while removing the delay, which adds optimized recompiling during the build, halved it. The cost was running unoptimized code for most of the build, because the runtime's call counting waits for a 100 ms pause in new compilation that startup never gives it. The precompiled code was present (each Grimoire assembly 2.4–2.7 times its IL size), but no trace checked that the runtime used it rather than compiling those methods again. The median, 3,943 ms, is under the 4,000 ms stop line, so the slice goes to the full-seed check and the perf gate with this one candidate.

**Full-seed check (task 5.4).** A scratch script signed in to `grimoire-validate` and read `/app-api/catalog/mtg/rules-support/formats`, each format's detail, and every page of each format's card list for all five statuses: 13 formats, 12,775 requests, 254,448 listed cards. This differs from the plan's single digest of assessments and blocker keys in id order, and is stricter: it hashed each response's whole data, without provenance, in list order, with SHA-256, so names, tiers, assessments and every blocker field count. The pre-cut image and the committed image gave the same totals and the same digest for the format summary, every format detail and every list; the two digest files (`.tmp/p/digest-before.json` and `digest-after.json`, ignored) are identical except for the run time. One SHA-256 over the format summary's digest followed by the per-format digests as JSON is `8575bcc8243a5c3e1fe9c767131fb9505eefbc5d28cd9187043fb1ba41dcc822` on both.

### Slice P Gate Run (2026-12-04)

After the slice's `pnpm validate` passed on every lane, the setup was redone on a `grimoire-validate` image rebuilt from the slice's source, and the glossary perf client ran every workload under the limits (`.tmp/perf/glossary/slice-p.json`). The gated `web` container's environment held `DOTNET_TC_CallCountingDelayMs=0`, read with `docker inspect` during the run (not saved); the image config was the same as the "as committed" run's, where `docker exec` printed the value. The 1-minute load was 4.93 at the start, after a 330 s wait, and 4.17–4.71 at each restart round.

| Workload | Budget | Slice B | Slice P (p95 per repetition, or each round) | Verdict |
| --- | --- | --- | --- | --- |
| `list` | 50 ms | 8.0 · 6.6 · 7.3 | 7.6 · 10.5 · 5.8 | Pass |
| `search` | 50 ms | 4.9 · 6.7 · 6.6 | 4.4 · 4.7 · 4.9 | Pass |
| `detail-repeat` | 150 ms | 21.0 · 17.4 · 17.8 | 16.7 · 15.8 · 16.1 | Pass |
| `detail-spread` | 150 ms | 8.3 · 9.8 · 12.1 | 7.8 · 10.2 · 7.8 | Pass |
| `detail-no-examples` | not gated | 2.4 · 2.4 · 2.3 | 2.9 · 4.6 · 2.2 | Recorded |
| `first-list` | 5,000 ms | 7,066 · 6,777 · 6,871 | 3,559 · 3,640 · 3,648 | Pass |
| `first-detail` | 5,000 ms | 7,131 · 7,073 · 7,360 | 3,587 · 3,664 · 3,646 | Pass |

**What it shows:**
- **Both first reads now meet the 5,000 ms budget in every round,** at about half of slice B's time. Readiness came 2.0–2.1 s after each restart, and the timed read waits on the rest of the build.
- **Warm requests stay far inside their budgets.** `list` (10.5 ms against slice B's worst 8.0) had one higher repetition, and the ungated `detail-no-examples` (2.9 and 4.6 against 2.4) had two; a p95 of 20 requests is close to the slowest request, and every other repetition is in or below slice B's range. The gated detail workloads are a little faster than slice B's.
- **Snapshot builds (`1510`):** 4,255–4,340 ms across the six restarts, each with `cardCount` 33,383. That is about 0.35 s above the isolated 3,943 ms median on the same image; the cause was not isolated. The build during setup, at a load above 40, took 41,379 ms and is left out.
- **`web` memory (`docker stats`):** 359 MB after the first readiness, 382 MB after `first-list` and 389 MB after `first-detail`, against slice B's 369, 371 and 377 MB: 9 MB lower at readiness and 11–12 MB higher after the first reads, possibly from more methods getting optimized code; the cause was not isolated.
- **Validation:** `pnpm validate` passed on every lane in 11m58s, 25% over its 7-run baseline. The host's 5- and 15-minute load averages were 46 and 38 right after it. The compose stack step, which runs the image, was 54% slower, but the .NET test collections, which never run it, were slower too (18 of them, accounts-postgresql +35% by the most time), the browser tests were 35% slower, and validate's history records a peak load of 158 during the run, so the slowdown is load, not the setting.

### Slice D Final Run (2026-12-04)

After slices A, C, B and P merged, slice D was cut from `main` (`0c4b26aa`, whose tree holds every slice), the setup was redone on a `grimoire-validate` image built from it, and the glossary perf client ran every workload under the limits (`.tmp/perf/glossary/slice-d.json`). The 1-minute load was 4.97 at the start, after a 240 s wait, and 4.78–5.00 at each restart round. The 2026-11-06 edition gave 266 mechanics. Errors were 0 everywhere.

| Workload | Budget | Baseline (slice A) | Final (p95 per repetition, or each round) | Verdict |
| --- | --- | --- | --- | --- |
| `list` | 50 ms | 7.2 · 6.0 · 7.2 | 6.7 · 6.0 · 6.5 | Pass |
| `search` | 50 ms | 4.8 · 4.5 · 7.0 | 4.9 · 4.4 · 4.6 | Pass |
| `detail-repeat` | 150 ms | 2,242 · 2,278 · 2,273 | 17.2 · 16.7 · 15.7 | Pass |
| `detail-spread` | 150 ms | 2,315 · 2,235 · 2,278 | 8.1 · 9.7 · 10.8 | Pass |
| `detail-no-examples` | not gated | 2.9 · 2.8 · 2.5 | 4.4 · 3.5 · 3.5 | Recorded |
| `first-list` | 5,000 ms | 7,023 · 7,466 · 6,986 | 3,558 · 3,536 · 3,632 | Pass |
| `first-detail` | 5,000 ms | 9,938 · 9,821 · 9,974 | 3,661 · 3,644 · 3,634 | Pass |

- **Every budget is met.** Warm detail went from about 2.3 s to 8–17 ms, and the first list and detail after a restart from 7.0–7.5 s and 9.8–10.0 s to about 3.6 s.
- **Snapshot builds (`1510`):** 4,250–4,320 ms across the six restarts, each with `cardCount` 33,383. The build during setup, at a load near 40, took 42,386 ms and is left out.
- **`web` memory (`docker stats`):** 365 MB after the first readiness, 382 MB after `first-list` and 377 MB after `first-detail`, against the baseline's 356 MB after readiness and 376 MB after the last round.
- **Validation:** this slice changes only documents, so it ran the docs checks (`check:openspec`, `check:docs`, `check:naming`, `git diff --check`), as the orchestrator directed; the code it measures passed `pnpm validate` in slice P.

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
- the operations guide's "Slow first read" bullet was added to task 5.2 (now 6.2);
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

### Slice P Addition (2026-12-03)

One independent reviewer read the slice P addition (Decision 11, the gate split in Decision 10, Open Decision 3, tasks 4.8 and section 5, the proposal) against the owner's instruction and the code it names, over two rounds.

**Material findings, fixed:**
- **A cache across builds cannot help the gate,** because each card appears once per build and the gate restarts `web`. Decision 11 now counts only hits within one build, requires a pure function keyed by its complete input with a test proving it, and names the decision's real parts (`Normalize`, `Compile`, `Agrees`) and their folders.
- **An attaching profiler misses a build that starts within 2 s of launch.** The trace now comes from the runtime's EventPipe variables on a scratch `web` container, read on the host, with `web` recreated afterwards.
- **No stop rule across candidates.** Candidates now go largest share first, each followed by three timed builds against a 4,000 ms median, and the slice stops for the owner when none remains.
- **Small fixtures cannot catch a key collision on real data.** Task 5.4 adds a full-seed before-and-after digest.

**Minor findings, fixed:** the expected first-read miss in slice B's run, "Each run", the superseded 3.5 s estimates, the inferred 6 s, the CPU contention note, a renumbered task reference, the before digest's timing, the rebuilt image, and the scratch container's limits, lock and writable output.

The second round found no further material feedback.

### Slice P Start Warm (2026-12-03)

The in-process profile put cold JIT and payload parsing ahead of a per-card cache, and the orchestrator confirmed that "start warm" is in scope, with its costs measured. One independent reviewer read the rewritten Decision 11, the new Evidence section, the Risks bullet, tasks 5.0–5.3 and the proposal against the repository's `Dockerfile`, the two csproj files, the validate steps in `scripts/stack/stack.mjs`, and the profile harness and its output. The review took two rounds.

**Material findings, fixed:**
- **ReadyToRun was to be set in a csproj file or the Dockerfile.** It needs a runtime identifier, so it is now set only on the Dockerfile's publish and restore lines. A csproj setting would reach validate's `release:prepare` publish, and a `RuntimeIdentifier` would turn off the OpenAPI drift check. The two csproj files left the write set.
- **One Dockerfile builds arm64 here and amd64 in CI.** The publish stage now maps `TARGETARCH` to the runtime identifier, and the risk of a silent fallback to JIT is stated.
- **The cost measurement named the wrong lane and hid the download.** It now measures `release:prepare` (unchanged) and the stack lane, takes the median of three runs, clears the NuGet cache mount for the cold build, and adds CI's image job in slice D.

**Minor findings, fixed:**
- the widening step names the NuGet package assemblies, not the framework;
- the fallback order;
- the profile's caveats (one thread with free cores, raw card JSON, the unmeasured first-pass `Add`);
- the per-line cache note;
- the tiered-compilation pre-check;
- the Decision 9 row and the proposal's Impact and example;
- the arm64-only startup measurement.

The second round left no material finding.

### Slice P Outcome Revision (2026-12-04)

After the container profile, slice P dropped ReadyToRun and set one runtime variable in the image instead. One independent reviewer read the revised Decision 11, Constraints, Tests, Gates, Risks, Migration Plan, the Decision 9 row, the new Evidence section, tasks 5.1–5.4 and 6.2, the proposal and the `Dockerfile` diff, against `compose.yml` and the main specs. It judged the switch in scope: start warm already held the tiered-compilation pre-check and the `Dockerfile`, and the setting adds no build step. It confirmed the runtime claims (the 100 ms default, the wait restarting with each new tier-0 compile, profile-guided optimization) and that the setting reaches every role.

**Material finding, fixed:** "steady-state code is unchanged" overstated it. With profile-guided optimization on, a method's optimized code is built from the profile it gathers just after it turns hot, now during the startup build, and methods hot only at startup now get optimized too. The `Dockerfile` comment, Decision 11 and the Risks now say results are unchanged and optimized code can differ, with the warm budgets and a slice B comparison as the guard.

**Minor findings, fixed:** "compiling is not the cost" now reads "not the main cost", and the Evidence says ReadyToRun use was not traced; the 7.4–7.8 s range; which build is the discarded warm-up, and why the perf client's rounds miss it; the Migration Plan names the setting; task 5.5 compares warm p95s and memory with slice B and records the setting in the gated container; task 6.2 documents the rerun after a runtime bump and adds `docs/architecture.md`; the proposal's wording; the 5.1 image deviation and the 5.4 digest method, totals and value; "Planned:" on the ReadyToRun text; the tasks status line.

A recheck of the fixes confirmed all eleven resolved and found no further material feedback; its four wording points (this sentence, the tracing overhead's comparison, "mostly", and a repeated rollback sentence) were fixed.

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

### Slice B: Keyword Browse Index And Concurrent Detail (2026-12-03)

An independent reviewer read the change against Decisions 1, 2, 3, 5, 7 and 8, the spec deltas, and the sibling `RulesSupportSnapshots`, over two rounds, without running anything; the slice's own runs and `pnpm validate` supplied the test evidence.

It found no correctness defect. It confirmed:
- **The index's single flight:** the build slot is set and cleared under the lock, before the completion is set; the read loop cannot spin, because each pass waits on a build that started after its observation or with its own date; near midnight a read gets its own date's index without replacing a later one; and a newer import mid-build makes the waiting read build exactly once more.
- **Shutdown and disposal:** `StopBuildsAsync` cancels and awaits the build in the slot, builds started after a stop end at once, and the warm-up is disposed before the read service it depends on.
- **Failure classification:** a `42501` from the build reaches each waiting read, which `ReadAsync` turns into `CatalogReadUnavailableException` with readiness invalidated; failed builds are not remembered.
- **Equivalence:** the same `BaseWhere`, `BrowseOrder(today)` plus `c.id`, element text and key function as the SQL path, with display prints from the shared `SummariesAsync` and the same presenter date.
- **Concurrent detail:** coverage and examples open their own contexts, and `Task.WhenAll` observes both failures.

**Material finding, fixed:** no test showed that the host's stop cancels and awaits an index build a request started; removing the warm-up's `StopBuildsAsync` call failed nothing. `WithItOffStoppingTheHostCancelsAndAwaitsAnIndexBuildARequestStarted` now holds such a build, and fails when that call is removed (checked).

**Minor findings, fixed:**
- a build that fails after every waiting read has cancelled now has its exception observed, so it never surfaces as an unobserved task exception;
- Decisions 1 and 7 now match the code: the index's stop source is not linked to `ApplicationStopping`, and a privilege denied to the warm-up invalidates readiness;
- the switch-on startup test now fails the warm-up's context at once and asserts the read was attempted, instead of asserting facts that could not fail.

**Recorded, not changed:**
- the failure-order test's `false` case (examples fail) would also pass with sequential reads; the `true` case is the one that catches a return to them;
- the switch-on startup test pins exactly one catalog context creation, which holds while nothing else in the web host reads the catalog at startup.

The second round found no further material feedback.

### Slice P: Start Warm With One Runtime Setting (2026-12-04)

An independent reviewer read the `Dockerfile` change against `compose.yml`, the stack tests and the naming checks, and checked every number in Decision 11's Outcome, the two slice P Evidence sections, the Risks and tasks 5.1–5.5 against the raw build log, the before and after digest files, the gate report, the scratch run scripts, the trace analyzer and the run logs.

It confirmed:
- the `ENV` is in the runtime stage, chained with the existing variables, and reaches `migrate`, `web`, `worker` and the one-shot commands, and no check reads the `Dockerfile` text this changes;
- every recorded median, image size and gate figure matched the raw files, apart from the findings below, and the gate run built the same image config as the "as committed" run;
- the full-seed digest covers every format, its detail, and every page of all five list statuses, with only provenance left out, so a changed assessment or blocker would show; before and after are identical;
- the 5.1 image deviation is real and recorded.

**Material finding, fixed:** the Gate Run claimed every warm p95 stayed within slice B's spread. `list` (10.5 ms against 8.0) and the ungated `detail-no-examples` (4.6 against 2.4) each had one higher repetition. The bullet now says so, and adds the memory comparison the Risks promise.

**Minor findings, fixed:** the gate run's build overhead is no longer put down to the index warm-up; the precompiled-image rows and the tracing comparison name every measured run; which runs discard the warm-up build; the combined digest's formula; the trace table lists frames as measured, says why rows overlap and why the SQL read cannot be separated, and the analyzer output is kept beside the traces; the validate load figures and which steps slowed; the source of the `docker inspect` claim; who narrows the claim; the tasks status line.

A recheck confirmed all ten fixes and found four wording points, fixed: `detail-no-examples` had two higher repetitions, not one; which .NET test collections slowed, and the peak load of 158 in validate's history; readiness memory 9 MB lower, not 10; and this record's own wording. The final `check:openspec`, `check:docs`, `check:naming` and `git diff --check` passed on the committed text, and `check:write-set` ran after the commit. No further material feedback remains.

### Slice D: Final Run And Documentation (2026-12-04)

An independent reviewer read slice D's changes to `docs/architecture.md`, `docs/development/development.md`, `docs/operations/operations.md` and `scripts/perf/README.md` against the merged code (the keyword browse index, the read service, the browse SQL, the startup warm-up, the snapshot reader, the glossary read service, the `Dockerfile` and the perf client), checked the Final Run section and the README's last result against the raw report and the baseline, and checked the whole change for archive: every task, the spec deltas against the main specs, the tests behind each new scenario, and the review record of each slice.

It found no material issue. It confirmed that every documented behavior matches the code, that task 6.2's list is covered, that every number matches the raw report, and that the spec deltas sync without overwriting other changes.

**Minor findings, fixed:**
- the operations guide says the index warm-up starts even when the manifest is unavailable;
- the README compares the restart builds with the baseline's restart builds only (7,241–7,855 ms);
- the rerun note says which `snapshotBuilds` entries count;
- warm detail is 8–17 ms;
- the development guide's 4 seconds is the image's;
- the architecture guide's read order;
- the status lines of `tasks.md` and `proposal.md`;
- the "Catalog Read Feature" delta says a shared build continues until the host stops, not on the host's stopping token, because the index's stop comes through the warm-up's `StopAsync`.

No further material feedback remains. Slice D changes only documents, so it ran `check:openspec`, `check:docs`, `check:naming` and `git diff --check`, as the orchestrator directed.
