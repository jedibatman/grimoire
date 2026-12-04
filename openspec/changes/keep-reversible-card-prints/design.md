## Context

Scryfall's `reversible_card` layout is a single physical card with the same card printed on both sides, usually with different art. Its JSON has no top-level `oracle_id`, `oracle_text`, `type_line`, `mana_cost`, or `image_uris`; each `card_faces` entry carries its own. The import's validity rule (`CatalogPrintNormalizer.MissingRequiredFields`) requires a top-level `oracle_id`, and both of its callers skip a print that lacks one: `CatalogSeedRefreshCommand.SelectCardsAsync` drops it from the seed, and `CatalogCardStreamProcessor` counts it into the skip summary as "missing oracle_id".

Measured on Scryfall's `default-cards-20261127100622.jsonl.gz`, the bulk file the committed seed was generated from (its manifest's `source_download_uri`; a copy sits in the local import cache):

| Fact | Value |
| --- | --- |
| `reversible_card` rows | 92 (87 `en`, 5 `tlh`) |
| Sets | `sld` 75 (set type `box`), `tdm` 6 and `ecl` 5 (`expansion`), `rex` 6 (`eternal`, parent `lci`, so Standard family) |
| Rows with a top-level `oracle_id` | 0 |
| Rows whose faces all carry the same `oracle_id` | 92 |
| Distinct Oracle IDs | 81, every one also held by a non-reversible print |
| Rows whose two faces share a name | 89; the 3 Tarkir: Dragonstorm Dragons (`tdm` 378, 379, 381) have an adventure-style creature face and a spell face |
| Rows with top-level `image_uris` | 0; every face has its own |
| Commander-legal | 91 of 92 |

The archived `compile-cards-from-oracle-text` design (Decision 11 and its review record) dropped a reversible-card Oracle ID fallback from the rules library's seed reader "to match the import" and noted that the seed held no reversible card. This change reopens the import side only; the seed reader keeps its rule (Decision 4).

## Goals / Non-Goals

**Goals:** reversible prints are valid catalog prints in the seed and in every import, so a collection can hold Overgrown Tomb ECL 350; no Oracle concept's name, payload, deck facts, or rules support changes because of them.

**Non-Goals:**
- Any other layout without a top-level `oracle_id`. None exists in the 2026-11-27 data.
- Presenting reversible prints differently in the UI, such as a "reversible" badge.
- Rebuilding the recognition lab's gallery (a separate repository).
- A live `default_cards` refresh. The seed stays on the 2026-11-27 card data (Decision 5).

## Decisions

### 1. A reversible print's Oracle ID comes from its faces when they all agree (2026-12-04)

The Oracle ID of a print is its top-level `oracle_id` when that is a non-empty string, as today. When it is anything else (absent, null, empty, or not a string) and the print's `layout` is the string `reversible_card`, the Oracle ID is taken from `card_faces` when that is an array of at least one element, every element is an object whose `oracle_id` is a non-empty string, and all of those strings are equal (ordinal comparison). Otherwise the print has no Oracle ID and is skipped as "missing oracle_id", exactly as today, so the skip summary keeps its wording.

- One helper, `CatalogPrintNormalizer.OracleId(ProviderPayload)`, returns the Oracle ID text or `null`. `MissingRequiredFields` uses it for the `oracle_id` field, `Normalize` parses it as the Oracle UUID, and the seed refresh counts distinct Oracle IDs through it. A face `oracle_id` that is not a UUID fails the import the way a malformed top-level one does (`CatalogSourceFormatException`, field `oracle_id`).
- A top-level `oracle_id` wins even when faces carry a different one. Scryfall does not publish that shape; keeping the top-level rule first leaves every existing print's identity untouched.

Alternatives rejected:
- **Any layout falls back to faces.** Broader than the data needs, and the featured-pick guard (Decision 3) keys on the layout; an unknown future layout without top-level Oracle fields would enter the catalog unguarded. Keeping both rules on `reversible_card` makes them cover exactly the same prints. A future layout is skipped and shows in the skip summary, which is the signal to extend this.
- **The first face's `oracle_id`.** It would silently link a print whose faces disagree to one of two cards.

### 2. Stored as Scryfall gives it (2026-12-04)

No field is invented or rewritten:

- **Name:** Scryfall's `name`, "Overgrown Tomb // Overgrown Tomb". It is provenance, and search already finds the print by its face name through the search text.
- **Face names:** the normalizer's existing rule, each face's non-null name without repeats, so `["Overgrown Tomb"]`, and for `tdm 381` `["Bloomvine Regent", "Claim Territory"]`.
- **Image URI:** the existing fallback, the first face with a truthy `image_uris.normal`, which is the front.
- **Payload:** whole, as for every print. The read side already builds one presented face per `card_faces` entry, each with its own image (`CardFaceProductRule.Faces`), so print detail shows both sides.
- **Search text:** the existing rule, name plus face names, lowercased.

Rejected: storing the deduplicated face name as the print name. It hides the provider's value and changes nothing a reader needs.

### 3. A reversible print never becomes the featured print while another base print exists (2026-12-04)

The featured pick takes an Oracle concept's name, face names, search text, and payload from its featured print, and deck facts (`CatalogDeckCards`), rules support (`IRulesSupportCardReads`), and the keyword browse index read that payload. A reversible print's payload has no top-level `oracle_text`, `type_line`, or `mana_cost`, so a reversible featured print would rename the concept "X // X" and strip its deck facts.

Simulating the pick on the 2026-11-27 data (base prints, display sort key, standard-family membership from the set seed) shows 9 concepts whose first base print would be reversible: Estrid, the Masked (`sld` 1327), Krark, the Thumbless, Okaun, Eye of Chaos, Zndrsplt, Eye of Wisdom, Mechtitan, Anje Falkenrath, Tuvasa the Sunlit, Estrid's Invocation, and Lu Xun, Scholar General. Each is a recent Secret Lair print beating older non-Standard prints on release date.

So `CatalogFinalizePlanner.Facts` marks a print special in the pick when its layout is `reversible_card`, in addition to the existing special-print rule. Special prints sort after every non-special print, so a concept with any non-special base print features one. Among special prints the rest of the display key decides, Standard-family membership first. 80 of the 81 concepts have a non-special base print. The 81st, Mechtitan, has only `sld 1969` (reversible) and `tneo 14` (a `token`-layout print, special); `tneo` belongs to the `neo` Standard family and `sld` does not, so the token stays featured, as it is today. A concept whose every base print is special and whose reversible print wins the rest of the key would feature it; none exists, and in that case the concept takes the reversible name and payload and its deck facts read the two faces. It is accepted and named here rather than handled.

The read-time special rule (`SpecialPrintProductRule`) does not change: a reversible print is a legal game printing, so print lists show it among the ordinary variation families, not under special prints. The deck legality-release check likewise treats it as a released game print, which it is.

Rejected: changing `SpecialPrintProductRule` itself, which would also move reversible prints into the "special prints" group on every print list and change the deck import resolver.

### 4. Per-card facts still come from non-reversible prints (2026-12-04)

| Reader | Today | After |
| --- | --- | --- |
| Deck facts, rules support, keyword browse (concept payload) | Featured print | Unchanged; Decision 3 keeps the featured print non-reversible |
| Deck import resolver (set and collector number) | Cannot find ECL 350 | `Overgrown Tomb (ECL) 350` resolves to the print. A line spelling Scryfall's print name, `Overgrown Tomb // Overgrown Tomb (ECL) 350`, does not: the resolver requires the row's name among the Oracle concept's names (`CatalogImportResolver.ResolveByPrintHint`). Accepted |
| Rules library seed reader (`tests/Grimoire.GameRules.Tests/Compilation/Seed/CatalogSeedReader.cs`), glossary seed keywords (`SeedKeywords.cs`), rules-support test seed (`RulesSupportSeed.cs`) | Skip a print without a top-level `oracle_id`; first remaining print in seed order supplies the facts | Unchanged. Reversible prints are skipped, so the facts and the rules support manifest rows do not change. `CatalogSeedReader`'s doc comment, which says it skips such prints "as the import does", is corrected |
| Rules coverage tool (`scripts/rules-coverage/staple-coverage.mjs`, `loadUniverse` and `loadDeckCards`) | Falls back to `card_faces[0].oracle_id`; first print per Oracle ID in seed order supplies name, type line, and commander candidacy | Skips `layout === "reversible_card"` before that fallback. Without the skip, a reversible print that sorts first would give a card the name "X // X" and no type line, changing the staple ranking and the milestone decks |

The rules support manifest is regenerated only because its header pins the seed's digests (`ManifestsPinTheirSources`); every row must stay byte-identical, which the regeneration's printed summary shows.

### 5. Regenerate the seed from the same bulk file (2026-12-04)

```bash
dotnet run --project src/backend/Grimoire.Server --no-launch-profile -- \
  catalog-seed-refresh --output "$PWD/.tmp/catalog-seed" \
  --from-file "<cache>/default-cards-20261127100622.jsonl.gz"
```

`--from-file` with the cached copy of the committed seed's source keeps the card data on the 2026-11-27 publication: the name maps back to the same `source_download_uri`. Run 2026-12-04 before any code change (task 2.0), the command reproduced the committed `default_cards_seed.json.gz` byte for byte (61,963,046 bytes, 120,184 prints, 39,412 Oracle IDs), which proves the cache is that source. After the code change, the new card file must equal the old one plus the 92 reversible rows: the decoded print IDs are a superset by exactly those 92, and every common row's bytes are equal (task 3.2).

`--from-file` takes `source_updated_at` from the file's modification time in whole UTC seconds (`LocalCardsDataset`). The cache copy was written at download, `2026-11-27T15:47:47Z`, while the committed manifest holds Scryfall's `2026-11-27T10:06:22.105+00:00`. So the command reads a scratch copy of the file, under the same name, whose modification time is set to `2026-11-27T10:06:22Z`: the manifest keeps the publication second and loses only the milliseconds, and the bundle is still the command's unedited output. Rejected: accepting the download time, which would misstate the data's date in the manifest and every seed-import audit.

The command always fetches live `/sets` and `/symbology`, so `sets_seed.json`, its digest and update time move to the run date. The task 2.0 run measured the drift: one new set (`stla`, a token set under `tla`), a new cache-busting query on every set's `icon_svg_uri`, `card_count` on two sets, and `nonfoil_only` on one; no set's type, parent, name, or release date changed, so standard-family membership and the featured pick's other inputs are unchanged. `symbology_seed.json` was byte-identical, so `--update-symbology-copy` is not needed unless a later run differs. The tests that pin them as literals (`CatalogSourcePreparerTests`, `CatalogSetResolverTests`) take the new values, as the `refresh-catalog-seed` change did. If the symbology changed, the command also runs with `--update-symbology-copy` so `SymbologyCopyTests` holds.

Expected manifest: `print_count` 120,276 (+92), `oracle_count` 39,412 (unchanged), `standard_family_print_count` 65,660 (+17: `tdm` 6, `ecl` 5, `rex` 6), `set_count` 1,070 (or as Scryfall reports on the run date), `source_updated_at` `2026-11-27T10:06:22Z`.

Then the Seed Refresh steps of `scripts/rules-coverage/README.md`, in order: `pin`, `deck-reseed` (must change nothing), `pin`, the rules support manifest regeneration, a fresh catalog coverage report in `grimoire-validate` (never `grimoire-app`), `extract` and `deck-support`, `pin --coverage`, and `rank`, `deck`, and `check`. Because the staple list and support facts must not change, step 7 (the maps) should change nothing; if the report's capability version changes, the change stops and the cause is found.

Rejected: a live `default_cards` refresh, which would add a week of new cards and their support rows to this change; and serving the committed set file to the command through `Catalog:Scryfall:ApiBaseUrl`, which would not be the command's unedited output either.

## Global Constraints

- The skip reason stays "missing oracle_id" for a reversible print whose faces disagree or lack one.
- Existing prints keep their Oracle IDs: the top-level rule runs first.
- No concept's featured print changes in the 2026-11-27 data. The committed-seed import test asserts that no featured print is reversible, and a one-off comparison of every concept's featured print between the old and new bundles (task 3.2) shows none moved.
- The rules support manifest rows and the rules coverage outputs are unchanged; only pins and headers move.
- Tests run in disposable stacks only: the integration tests' containers and `grimoire-validate`. Never `grimoire-app`.

## Interfaces

| Task Group | Consumes | Produces |
| --- | --- | --- |
| 2. Code | Scryfall payloads | `CatalogPrintNormalizer.OracleId`; reversible prints valid in both callers; the featured-pick guard |
| 3. Seed | Group 2; the cached bulk file; live `/sets` and `/symbology` | The regenerated bundle, manifest headers, coverage pins |
| 4. Review | Groups 2 and 3 | Review record; task ticks |

## Review Focus

- The Oracle ID rule's edge cases: empty `card_faces`, a non-object face, a null or non-string face `oracle_id`, disagreement, and a top-level value beside face values.
- That no concept's featured print changes on the real seed.
- That the coverage tool's skip leaves its outputs byte-identical.
- That the regenerated card file differs from the old one only by the 92 rows.

## Risks / Trade-offs

- **A concept with no non-special base print** whose reversible print wins the rest of the display key gets a "X // X" name and face-derived deck facts (Decision 3). None exists today; Mechtitan, the one concept without a non-special print, keeps its Standard-family token.
- **Mixed-date bundle.** Cards from 2026-11-27, sets and symbology from the run date. Sets only add rows; cards reference none of the new ones.
- **Rules-coverage refresh needs a stack.** Step 5 bootstraps `grimoire-validate` and builds the image; it waits for any other session's validate run (the validate-profile lock).

## Review Record

| Round | Reviewer | Material Findings | Changes |
| --- | --- | --- | --- |
| 1 (2026-12-04) | Independent general-purpose subagent, read-only. It re-measured the data facts, re-ran the featured-pick simulation (9 concepts without the guard, 0 with it), checked the fixture against the bulk rows, and diffed the MODIFIED blocks against the main spec | M1: `--from-file` sets `source_updated_at` from the cache file's modification time, so the manifest would misstate the publication time. M2: the featured-pick scenario and Decision 3 assumed the other print is non-special; Mechtitan's only other print is a token | M1: Decision 5 regenerates from a copy whose modification time is the publication second; task 3.2 checks the field. M2: the scenario says "a non-special print"; Decision 3 explains special-versus-special ordering with Mechtitan; Risks widened; task 2.3 tests the shape |

| 2 (2026-12-04) | The same reviewer, against the revised artifacts | None. "No further material findings" | Two wording points taken: task 3.1 sets the time in UTC; the proposal's owner note says when a plain bootstrap reimports and that `--force` over a live snapshot rolls the card data back |

Round 1 minor findings, all taken: the expected standard-family count is +17 (`rex` is Standard family through `lci`); the baseline run is task 2.0, before the code; a featured-ID comparison between the bundles backs the "no featured print changes" constraint; `SeedKeywords.cs` needs no comment fix and left the write set; a non-string top-level `oracle_id` on a reversible row falls back to the faces (Decision 1, task 2.2); the deck-import name limitation is stated (Decision 4); the proposal says how an existing catalog gets the prints.
