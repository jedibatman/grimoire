## Why

Grimoire's catalog drops every reversible card. Scryfall's `reversible_card` layout puts no `oracle_id` at the top of the card; each entry of `card_faces` carries its own. The validity rule requires a top-level `oracle_id` (`CatalogPrintNormalizer.RequiredFields`), so the seed refresh and the import both skip these prints as "missing oracle_id".

Scryfall's 2026-11-27 `default_cards` bulk holds 92 of them (87 English and 5 Klingon), 75 from Secret Lair, 6 each from Tarkir: Dragonstorm and Remastered Lost Caverns of Ixalan (`rex`), and 5 from Lorwyn Eclipsed. The owner's Overgrown Tomb ECL 350 (`307fdde3-43f6-4d80-884a-4a85314ab8e4`) is one. It is in neither the committed seed nor the app's catalog, so the owner cannot add it to a collection, and the recognition lab, whose gallery is built from the seed, named a different card from a photo of it.

The archived `compile-cards-from-oracle-text` design dropped a reversible-card Oracle ID fallback from its seed reader "to match the import" and noted that the seed holds no reversible card. That was true only because the seed refresh skipped them too.

**Status: plan review closed after two rounds and claimed 2026-12-04; built, merged into `main` (`a39dfe79`), and archived with spec sync 2026-12-04.**

## What Changes

- **Validity rule.** A print whose `layout` is `reversible_card` and whose top-level `oracle_id` is not a non-empty string takes its Oracle ID from its faces, when every face carries the same non-empty one. Faces that disagree, or a face without one, leave the print invalid as today ("missing oracle_id"). Every other layout keeps requiring a top-level `oracle_id` (design Decision 1).
- **Stored shape.** Nothing new: the print keeps Scryfall's name ("Overgrown Tomb // Overgrown Tomb"), its face names deduplicated as for any multi-face print, its first face's image as its image, and its whole payload. The read side already presents each face with its own image (Decision 2).
- **Featured print.** In the featured pick, a reversible print counts as special, so it never becomes an Oracle concept's featured print while the concept has a non-special base print. Without this, 9 concepts in the 2026-11-27 data (Estrid, the Masked, Mechtitan, and others) would take a Secret Lair reversible print as featured and with it the name "X // X" and a payload with no top-level Oracle text, which deck facts and rules support read (Decision 3).
- **Deck support, coverage, and the rules compiler** read the Oracle concept's payload, so they do not change. The seed readers that derive per-card facts (the rules library's seed reader, the glossary's seed keywords, the rules-support test seed, and the rules coverage tool) take facts from non-reversible prints only; the coverage tool gains an explicit skip, because it already falls back to the first face's `oracle_id` and would otherwise take a reversible print's name and missing type line (Decision 4).
- **Committed seed.** Regenerated with `catalog-seed-refresh --from-file` from the same 2026-11-27 bulk file (a copy whose modification time is set to Scryfall's publication second, so the manifest's source time stays true), so it gains the 92 reversible prints and no other card changes. The rules support manifest headers and the rules coverage pins follow (Decision 5).

## Capabilities

### New Capabilities

<!-- None. -->

### Modified Capabilities

- `catalog-management`: "Full Default-Cards Dataset Selection" defines where a reversible print's Oracle identifier comes from, with two scenarios; "Catalog Ingestion" counts a reversible print as special in the featured pick, with one scenario.

## Impact

- **Backend:** `CatalogPrintNormalizer.cs` (the Oracle ID rule), `CatalogFinalizePlanner.cs` (the featured pick), `CatalogSeedRefreshCommand.cs` (counts the Oracle ID through the same rule). `CatalogCardStreamProcessor.cs` needs no edit: it calls the normalizer.
- **Tests:** a real-payload fixture `tests/Fixtures/catalog/reversible-cards/payloads.json` (Overgrown Tomb ECL 350, Estrid SLD 1327, and Estrid C18 40, unchanged from the 2026-11-27 bulk), and tests for the normalizer, the featured pick, the seed refresh, the committed seed, and the PostgreSQL import. Literal set pins in `CatalogSourcePreparerTests.cs` and `CatalogSetResolverTests.cs` move with the regenerated set seed.
- **Data:** `src/catalog-seed/mtg/**` (cards, sets, symbology, manifest, rules support manifest), `scripts/rules-coverage/data/**`, and, if Scryfall's symbology changed, the embedded `symbology.v1.json`.
- **Tools:** `scripts/rules-coverage/staple-coverage.mjs` skips reversible prints, with a test.
- **Owner's catalog:** the print reaches a catalog through an import on this code. When the latest completed import is an older seed, a plain `catalog-bootstrap` reimports, because the bundle's provenance differs. When it is a full `default_cards` snapshot, a plain bootstrap is a no-op and the next live Scryfall sync brings the prints; `--force` would instead roll the card data back to 2026-11-27. This change touches no `grimoire-app` data; the owner decides when to refresh it.
- **Deck import:** a deck line `Overgrown Tomb (ECL) 350` resolves to the print. A line that spells Scryfall's print name, `Overgrown Tomb // Overgrown Tomb (ECL) 350`, does not, because the resolver matches the row's name against the Oracle concept's names; accepted.
- **Unchanged:** the API, the read side, deck and playtest behavior, the schema, `README.md`, `docs/architecture.md`, and the `grimoire-app` project. Reimporting the new seed into an existing catalog adds the prints; no migration.
- **Follow-up (not this change):** rebuilding the recognition lab's gallery from the new seed.
