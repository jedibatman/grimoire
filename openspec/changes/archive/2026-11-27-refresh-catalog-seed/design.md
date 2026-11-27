## Context

`src/catalog-seed/mtg` holds the committed MTG seed bundle: `default_cards_seed.json.gz`, `sets_seed.json`, `symbology_seed.json`, and `default_cards_seed_manifest.json`. `catalog-bootstrap` imports it, the image carries a byte-identical copy at `/app/catalog-seed/mtg` that `pnpm verify` checks, the build fails unless the embedded `symbology.v1.json` is byte-equal to the bundle's `symbology_seed.json` (`SymbologyCopyTests`), and the catalog performance corpus (`scripts/perf/catalog/corpus.json`) names Scryfall ids from it.

The bundle was generated on 2026-06-01. The `analyze-rules-engine-architecture` change measured its `edhrec_rank` against EDHREC's live staple pages and found the commander check low, partly because commanders printed after June are missing. The owner chose to refresh the seed first.

Old bundle (from its manifest and files):

| Field | Old | New |
| --- | --- | --- |
| Card file SHA-256 | `04eeedfabeb1a0d14101d43cdc02203e1258837171ebdaf08eaf0d736d4c0e47` | `9fa16e97b944e6382cb892856acb55ed3a63e1255f356501cae1485b5fb3d555` |
| `generated_at` | `2026-06-01T23:44:57Z` | `2026-11-27T15:48:53Z` |
| `source_download_uri` | `…/default-cards-20260601213601.json` | `…/default-cards-20261127100622.jsonl.gz` |
| `source_updated_at` | `2026-06-01T21:36:01.654+00:00` | `2026-11-27T10:06:22.105+00:00` |
| `sets_updated_at` | `2026-06-01T23:44:22Z` | `2026-11-27T15:48:46Z` |
| `sets_digest` | `9f03da46…b734287` | `694e4fe4…a2083cf` |
| Oracle cards | 37,474 | 39,412 |
| Prints | 114,166 | 120,184 |
| Standard-family prints | 61,400 | 65,643 |
| Sets | 1,041 | 1,069 |
| Symbols | 84 | 84 |

## Goals / Non-Goals

**Goals:**

- Replace the committed bundle with one generated today by the repository's own `catalog-seed-refresh`, with no hand edits.
- Keep every check that reads the bundle passing, by updating the tests that pin its values and nothing else.
- Fix the regeneration guide so the documented command writes where the guide says.

**Non-Goals:**

- Any change to the import, the refresh command, or the schema, and any requirement beyond Decision 5's record of the existing import invariant.
- Reimporting the `grimoire-app` catalog. That is the owner's call.
- Rerunning the EDHREC gate; the `analyze-rules-engine-architecture` session does that after merging this.
- Rewriting test fixtures copied from the old seed (`tests/Fixtures/**`) or the synthetic bundles the ingestion tests write (`CatalogImportDatabase.WriteSeedBundle`). They carry their own data and do not read the committed bundle.

## Decisions

### 1. Generate with the repository's command, symbology copy included

From the worktree root:

```bash
dotnet run --project src/backend/Grimoire.Server --no-launch-profile -- \
  catalog-seed-refresh --output "$PWD/.tmp/catalog-seed" --update-symbology-copy
```

then copy the four files over `src/catalog-seed/mtg`. `--update-symbology-copy` is required: Scryfall changed `gatherer_alternates` on existing symbols since June, so `symbology_seed.json` differs and the embedded copy must move with it or `SymbologyCopyTests` fails. The symbol set itself (84 symbols) is unchanged.

The file diffs are much larger than the value changes. The old bundle came from Phoenix's seed builder, which wrote keys in Erlang map order (sorted for small objects such as sets and symbols, hash order for cards); the .NET command keeps Scryfall's key order. So `symbology.v1.json`, `symbology_seed.json`, and `sets_seed.json` show near-total rewrites, and old card objects start with `purchase_uris` where new ones start with `object`. Nothing reads key order: symbol tokens deserialize into typed records, and card payloads are canonicalized into `jsonb` on import.

The bundle is generated once and committed as is. Scryfall republishes daily, so a rerun later gives a different bundle; reproducibility is the command's property for the same responses and clock, not a promise that today's bundle can be rebuilt.

### 2. Absolute `--output` in the guide

`catalog-seed-refresh` resolves `--output` and `--from-file` with `Path.GetFullPath`, against the process's working directory. `dotnet run --project` starts the app in the server project folder, so the guide's `--output .tmp/catalog-seed` writes to `src/backend/Grimoire.Server/.tmp/catalog-seed`, which `.gitignore` (`/.tmp/`, root only) does not ignore. Observed on 2026-11-27 with SDK 11.0.100; the Web SDK's `Microsoft.NET.Sdk.Web.ProjectSystem.targets` sets `RunWorkingDirectory` to the project directory, and `--no-launch-profile` does not override it. (`.dockerignore` excludes `**/.tmp`, so a stray copy cannot reach the image.) The guide switches to `--output "$PWD/.tmp/catalog-seed"` run from the repository root and says that relative `--output` and `--from-file` paths resolve against the server project folder. It also says to commit only the command's unedited output (Decision 5). This is a documentation correction; the command's behavior does not change.

### 3. Tests: update the literal pins, keep the manifest-reading proofs

- `CatalogSourcePreparerTests.ASeedImportRecordsTheCommittedBundleProvenance` asserts the committed provenance and set count as literals → the new URI, source time (to whole seconds, as the preparer records it), set time, digest, and 1,069.
- `CatalogSourcePreparerTests.ALocalCardFileWithoutASetsFilePairsWithTheCommittedSetSeed` asserts the committed set time and digest → the new values.
- `CatalogSetResolverTests.TheCommittedSetSeedResolvesWithTheManifestCount` asserts 1,041 → 1,069.

The literals stay literals: they check that the preparer reads the manifest correctly, which reading the expected values from the same manifest would not. `CatalogSeedImportTests.TheCommittedSeedImportsWithTheManifestCounts` and `CatalogBootstrapPostgreSqlTests.TheCommittedSeedBootstrapsWithItsManifestCounts` already read the manifest and need no edit; passing, they prove the new bundle imports with zero skips and no warnings and matches its manifest counts. They are not date-sensitive: the import date only picks each concept's featured print, and the 94 prints released after the tests' fixed 2026-11-20 date cannot change a count.

Two fixture headers, `tests/Fixtures/catalog/catalog.v1.data.sql` and `tests/Fixtures/decks/deck-catalog.supplement.sql`, say their payloads were taken from the committed card file. The payloads stay; the headers gain "(the 2026-06-01 seed)" so they stay true. Nothing compares those fixtures with the committed bundle.

### 4. Performance corpus and docs

Every Scryfall id in `scripts/perf/**` that the old seed held is in the new one (54 distinct ids; the four that are in neither are synthetic test ids), so the corpus needs no edit. `scripts/perf/README.md` cites "37,474 cards in the seed" as the cost behind an accepted budget miss on 2026-11-24; it keeps that figure as the one measured and adds the new count. No budget is rerun or changed here: the performance runs are not part of `pnpm validate`, and the seed grows by about 5%.

### 5. Spec: record the import invariant; archive with normal sync

No requirement names the seed's date, counts, or digest, and none should: "Reproducible Local Catalog Seed" already calls the bundle a dated recovery baseline. One rule about the bundle is real, enforced, and unrecorded, though: the committed bundle imports with no skipped cards and no warning summary, and with set, Oracle, print, and standard-family print counts equal to its manifest's. `CatalogSeedImportTests.TheCommittedSeedImportsWithTheManifestCounts` and `CatalogBootstrapPostgreSqlTests.TheCommittedSeedBootstrapsWithItsManifestCounts` enforce it.

The delta MODIFIES "Reproducible Local Catalog Seed" to state it, with a new scenario "The committed bundle is replaced"; the rest of the requirement is unchanged. It adds no new behavior. `openspec validate --strict` needs at least one delta, so a data-only change cannot pass governance without one; this one is chosen because it is true and tested, not to fill the slot.

"Regenerate with `catalog-seed-refresh`, never hand-edit" goes into the development guide as guidance (Decision 2), not into the spec as a requirement: no test can check it, and the old bundle was not command output (it came from Phoenix's seed builder, and the archived `migrate-catalog-ingestion-operations` change only compared the .NET command's decoded rows against it). The change archives with normal spec sync.

### 6. Ownership and commits

One contributor (this session) owns every file in the change, on branch `data/refresh-catalog-seed` in its own worktree, based on `main` at `22d9675d`. Commits are signed: the approved plan alone (leaving the already-refreshed `symbology.v1.json` unstaged, since it fails `SymbologyCopyTests` against the old bundle); then the bundle, symbology copy, tests, docs, and task state together; then the archive move. Nothing is pushed.

## Risks / Trade-offs

- [The repository grows by about 62 MB of new blob, and the card file keeps growing] → Accepted for now. At 61,963,046 bytes it is over GitHub's 50 MB push warning (as the old 53 MB file was) and under the 100 MB hard limit. It grew 8.6 MB in six months, so it nears 100 MB in two to three years, and every refresh adds a permanent blob. Moving it to Git LFS or splitting it is left to a later change.
- [New cards may exercise import paths the old seed did not] → The committed-seed import and bootstrap tests run against the new bundle and require zero skips and no warning summary; a failure stops the change.
- [Rules and deck tests that use real cards] → They read their own fixtures, not the committed seed; `pnpm validate` runs them all.
- [`grimoire-app`'s catalog now differs from the committed seed] → `catalog-bootstrap` runs only on request, so nothing changes until the owner reimports.

## Migration Plan

None for the app. To use the new seed on a stack, run `pnpm catalog:bootstrap` (which replaces a catalog whose latest import is the old seed) or `--force`.

## Open Decisions

None.

## Plan Review Evidence

### Round 1 (2026-11-27)

Independent reviewer (general-purpose subagent, read-only). It searched every old value, confirmed no pin was missed (nothing outside this change names the old card SHA-256), confirmed all 50 real perf-corpus ids are in both seeds, confirmed Decision 2 against the installed Web SDK targets, and confirmed the manifest-count tests are not date-sensitive. One material finding, fixed:

- the delta's first rule ("a replacement is the unedited output of one `catalog-seed-refresh` run") was claimed as followed and enforced, but the old bundle came from Phoenix's seed builder and no test checks it → dropped from the delta; the development guide states it as guidance instead (Decision 5).

Minor findings, all incorporated: the symbology and sets diffs are mostly key order (Decision 1); two fixture headers would go stale (Decision 3); the plan commit must leave `symbology.v1.json` unstaged (Decision 6); the size risk now names the growth rate and the LFS escape route; the Decision 2 note covers `--from-file` and `.dockerignore`. The reviewer also noted that `TheCommittedSetSeedResolvesWithTheManifestCount` asserts a literal; the name is left as is, since the literal equals the manifest's count by Decision 3.

### Round 2 (2026-11-27)

Same reviewer, rereading the revised plan. No material findings: the delta differs from the main spec only by the invariant sentence and the new scenario, both enforced by `CatalogSeedImportTests` and `CatalogBootstrapPostgreSqlTests`, and every Round 1 fix landed. Minor wording fixes, all incorporated: Decision 1 now describes Phoenix's key order as Erlang map order rather than sorted; the Non-Goals name one invariant, not rules; the scenario's WHEN clause no longer names where the bundle came from; a comma in task 2.3.

Plan review closed at Round 2 with no material findings.

## Implementation Review Evidence

### Round 1 (2026-11-27)

Independent reviewer (general-purpose subagent, read-only, not the plan reviewer). No material findings. It confirmed that the four committed files are byte-identical to the command output and that `symbology.v1.json` is byte-equal to the new `symbology_seed.json`; recounted the manifest from the files (120,184 prints with distinct ids, 39,412 Oracle ids, 1,069 sets, 84 symbols, 65,643 standard-family prints); confirmed only `gatherer_alternates` changed, on 20 symbols; traced the new test literals through `CatalogSourcePreparer` (`ParseTruncated` drops sub-seconds); found no remaining pin on the old bundle outside synthetic test values and change records; and found no local paths or image or `verify` impact. Minor findings, all fixed:

- the re-wrapped `catalog.v1.data.sql` header left a stub line → re-flowed;
- Decision 5 and the Round 1 record said the never-hand-edit rule "stays" in the guide, but this change adds it → reworded, and the proposal and Decision 2 now name the addition;
- the guide's new sentence read awkwardly → reworded.

Implementation review closed at Round 1 with no material findings.

## Verification Evidence

### Bundle And Focused Tests (2026-11-27, tasks 2.1 and 3.1)

- Generated with `catalog-seed-refresh --output "$PWD/.tmp/catalog-seed" --update-symbology-copy` from Scryfall's `default-cards-20261127100622.jsonl.gz` (81,333,933 bytes downloaded); the command logged prints=120184, oracles=39412, sets=1069, symbols=84. Card file SHA-256 `9fa16e97b944e6382cb892856acb55ed3a63e1255f356501cae1485b5fb3d555`, 61,963,046 bytes; manifest as in the Context table.
- `dotnet test --project tests/Grimoire.Server.IntegrationTests -c Release --filter-namespace 'Grimoire.Server.IntegrationTests.Catalog.Ingestion*'`: 230 passed, 0 failed, including the committed-seed import and bootstrap tests. `SymbologyCopyTests`: 3 passed.

### Whole Gate (2026-11-27, task 3.1)

`pnpm validate` passed in 8m30s on the disposable `grimoire-validate` project: format, Release build, frontend checks (1,260 tests), .NET tests (Grimoire.Server.IntegrationTests 4,266 passed, Grimoire.Server.Tests 437 passed, Grimoire.GameRules.Tests 819 passed of 822 with none failed or skipped), the four EF pending-model checks, Playwright e2e, script tests, the image build, and the stack start, verify, restart gates, and stop (60 PASS lines, no FAIL, including "the image carries the committed catalog seed bundle for catalog-bootstrap - 4 files byte-identical by SHA-256"). `pnpm check:naming` reports no hits; `openspec validate --strict`, `check:openspec`, `check:docs`, and `git diff --check` pass. The review fixes that followed touched only comments, the guide, and change text. `grimoire-app` was not read, reset, or written.
