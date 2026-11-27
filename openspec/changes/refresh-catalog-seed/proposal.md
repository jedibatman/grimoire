## Why

The committed MTG seed bundle under `src/catalog-seed/mtg` is Scryfall's `default_cards` from 2026-06-01: 37,474 Oracle cards, 114,166 prints, and 1,041 sets. The `analyze-rules-engine-architecture` change checked the seed's `edhrec_rank` against EDHREC's live staple pages, and the commander check came out low (Spearman 0.28), partly because several of today's top commanders were printed after the seed was taken. The owner chose to refresh the seed before ranking goes on, so that analysis is paused until this change lands.

**Status: drafted, reviewed, and implemented 2026-11-27.**

## What Changes

- **Replace the bundle.** Regenerate the four seed files with the repository's own host-only `catalog-seed-refresh` command against Scryfall's current `default_cards`, `/sets`, and `/symbology`, and replace `src/catalog-seed/mtg` with the result. The generated bundle is dated 2026-11-27: 39,412 Oracle cards, 120,184 prints, 1,069 sets, 84 symbols.
- **Refresh the embedded symbology copy.** Scryfall's symbology changed since June (only the `gatherer_alternates` field of existing symbols), so the command runs with `--update-symbology-copy` and the server's embedded `symbology.v1.json` moves with the bundle, as the "Seed Bootstrap And Symbology Refresh" requirement demands.
- **Update the tests that pin the committed bundle.** `CatalogSourcePreparerTests` and `CatalogSetResolverTests` assert the committed bundle's provenance and set count as literals; they get the new values.
- **Spec:** record in "Reproducible Local Catalog Seed" the import invariant the committed bundle already has to meet (design Decision 5).
- **Correct the regeneration guide.** `docs/development/development.md` shows `--output .tmp/catalog-seed`, but `dotnet run` runs the command from the server project folder, so that path lands in an unignored `src/backend/Grimoire.Server/.tmp/`. The guide gets an absolute path and says to commit only the command's unedited output. `scripts/perf/README.md` dates its Oracle-card count.

## Capabilities

### New Capabilities

<!-- None. -->

### Modified Capabilities

- `catalog-management`: "Reproducible Local Catalog Seed" states an invariant the tests already enforce but no spec records: the committed bundle imports with no skips or warnings and with counts equal to its manifest's (`CatalogSeedImportTests`, `CatalogBootstrapPostgreSqlTests`). It adds the scenario "The committed bundle is replaced". No requirement names the seed's date, counts, or digest.

## Impact

- **Data:** the four files in `src/catalog-seed/mtg` and `src/backend/Grimoire.Server/Features/Catalog/Internal/Symbology/symbology.v1.json`. The card file grows from about 53 MB to about 62 MB.
- **Tests:** `tests/Grimoire.Server.IntegrationTests/Catalog/Ingestion/CatalogSourcePreparerTests.cs` and `CatalogSetResolverTests.cs`. The tests that read the manifest's counts (`CatalogSeedImportTests`, `CatalogBootstrapPostgreSqlTests`) and the symbology byte-equality test need no edit and are the proof.
- **Docs:** `docs/development/development.md` and `scripts/perf/README.md`.
- **Unchanged:** the app, its schema, the import rules, and the image layout. Every Scryfall id the catalog performance corpus names is still in the new seed. Test fixtures copied from the old seed (`tests/Fixtures/**`) and synthetic test bundles stay as they are: they are self-contained. The `analyze-rules-engine-architecture` change keeps its own record of the old seed; its session reruns its gate after this lands.
- **Running stacks:** a `grimoire-app` catalog whose latest completed import is the old seed now differs from the committed bundle, so the next `catalog-bootstrap` would replace it. This change does not touch `grimoire-app`; the owner decides when to reimport.
