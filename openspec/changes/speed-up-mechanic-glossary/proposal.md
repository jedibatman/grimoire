## Why

The mechanic glossary (`archive/2026-12-03-add-mechanic-glossary`) is slow in two places. On 2026-12-03 the owner asked to "start a caching change for the glossary performance".

Measured on `grimoire-validate` with the full seed, 2 CPUs and 2 GiB per container, at a 1-minute load of 2.5–4.9 (design, Measured Baseline):

- **A mechanic's detail page takes about 2.4 seconds every time.** Warm detail p95 was 2,367–2,461 ms. Nearly all of it is the example cards. They come from the catalog's keyword browse, which is uncached and runs a count and a sorted page that each read all 39,412 card payloads (1.1 s each in SQL).
- **The first glossary read after `web` starts takes 7–10 seconds.** That read waits for the rules-support snapshot, which `web` starts building at startup and which takes 7.3–8.2 s. The first list took 6,984–7,460 ms. The first detail took 9,902–9,966 ms, because it waits for the snapshot and then runs the browse. Once the snapshot exists, a cold list takes about 97 ms.
- **The old numbers can't be reproduced.** They came from a one-off script.

## What Changes

- **A keyword browse index per catalog import and day.** `Catalog` keeps an in-memory, ordered list of every browsable Oracle card with its stored keyword spellings. One SQL read builds it, using the existing browse filter and browse order so PostgreSQL still decides the order, in about 2 seconds. It is keyed by the latest completed import, ordered as the snapshot orders imports, and by the UTC browse date, because the browse order depends on today's date. The glossary's example cards and their total then come from the index in memory, and only the 12 shown cards are loaded from the database. The catalog's own `/cards` routes keep their SQL path (design Decision 2).
- **Detail reads coverage and examples at the same time.** Today they run one after the other.
- **One-pass snapshot read.** The snapshot build stops running a separate legality query (2.2 s) and then re-reading payloads by identifier (3.3 s). It reads every card once, in identifier-ordered batches, and drops cards that are legal nowhere using the rule the snapshot already uses for its counts. Expected build time was about 3.5 s instead of 7.5 s; slice C measured 7.3 s, because the build's .NET work dominates, which slice P now profiles and cuts (design Decision 11).
- **Startup warm-up.** `web` also builds the keyword browse index in the background at startup. The existing `Catalog:RulesSupport:BuildAtStartup` setting turns this off, as it does for the snapshot, and stopping `web` cancels and awaits any index build.
- **A profiled cut of the snapshot build's .NET share** (added 2026-12-03, design Decision 11). Slice C showed the build's .NET work, not its SQL, takes about 6 of its 7.3 seconds, so slice P profiles that work and cuts what the profile names, without changing the snapshot's content. As built, one runtime setting in the image was enough: the runtime now starts counting calls, and so recompiling hot code with optimization, at once instead of waiting for startup to go quiet.
- **A repeatable glossary perf client.** `scripts/perf/glossary/` measures the glossary's latency workloads and its first read after a restart against fixed budgets, in the style of the existing playtest client.
- **Budgets as acceptance gates:**
  - warm list and search p95 at most 50 ms each;
  - warm detail p95 at most 150 ms, both repeating mechanics and a different mechanic for each request;
  - the first list and the first detail after a restart at most 5,000 ms in each round.

No route, response field, status code, or frontend behavior changes. No schema, shape, or migration changes. No new dependency and no new infrastructure.

**Status: approved 2026-12-03 (design, Open Decisions). Slices A, C, B and P are merged, slice P having been added after slice C stopped (design Decision 11). Slice D, the final run and documentation, is reviewed and awaits its merge and the archive.**

## Capabilities

### New Capabilities

<!-- None. -->

### Modified Capabilities

- `catalog-management`: a new "Keyword Browse Index" requirement covers the in-memory index: its key, its build, how it must match the SQL browse exactly, its startup warm-up under the snapshot's existing switch, and its memory. "Card Rules Support Read Model" keeps its wording; the one-pass read already satisfies it (design Decision 4).
- `modern-dotnet-platform`:
  - a new "Mechanic Glossary Resource Budget" requirement sets the glossary's latency and first-read budgets and the perf client that measures them;
  - "Catalog Read Feature" extends its cancellation exemption from the snapshot build to the index build.

## Impact

- **Backend:**
  - `Catalog/Internal/Reading/`: a new `CatalogKeywordBrowseIndex.cs`, and `CatalogReadService.cs` serving `KeywordBrowseAsync` from it.
  - `Catalog/Internal/Persistence/CatalogSearchSql.cs`: the index read.
  - `Catalog/Internal/RulesSupport/CatalogRulesSupportCards.cs`: the one-pass read.
  - `Catalog/Internal/Seed/CatalogSupportManifestWarmup.cs`: the index warm-up.
  - the snapshot build's .NET work: `Catalog/Internal/RulesSupport/`, `CatalogDeckCards.cs` and `Grimoire.GameRules`' `Compilation/`, `Snapshots/` and `Capabilities/` folders, and the `Dockerfile`; as built, only the `Dockerfile`'s runtime stage changed (design Decision 11).
  - `Playtesting/Internal/Glossary/GlossaryReadService.cs`: concurrent detail reads.
- **Tests:**
  - integration tests that prove the index matches the SQL browse, plus its rebuild on a new import, a new day and failure, single build, shutdown, and startup;
  - snapshot equivalence tests for the one-pass read, and the rules support route tests' SQL matches retargeted to the new read;
  - the glossary route tests.
- **Scripts:** new `scripts/perf/glossary/`, and a Glossary section in `scripts/perf/README.md`. The root `test:scripts` glob already selects the new test, so `package.json` does not change.
- **Documentation:**
  - `docs/architecture.md`: the format snapshot and glossary paragraphs;
  - `docs/development/development.md`: the startup build note;
  - `docs/operations/operations.md`: the startup build and its switch, and the glossary's "Slow first read" bullet.
- **Coordination** (design Decision 9):
  - One contributor builds slices A, C, B, P and D in that order, and the claim is widened and narrowed for each slice.
  - `CatalogModule.cs` is not touched: the index is owned by the singleton `CatalogReadService`, so slice B needs no registration and no claim shared with `adopt-independent-change-conventions` (design Decision 1).
  - `track-and-shorten-validation` (planned) shares `docs/development/development.md`, and its xUnit weight table needs at most an updated weight, because this change creates no new collection.
- **Unchanged:**
  - the glossary and catalog HTTP contracts and the generated OpenAPI documents;
  - the frontend;
  - the catalog `/cards` SQL path;
  - the rules-support semantics and diagnostic events;
  - the Compose topology;
  - the `grimoire-app` project.
