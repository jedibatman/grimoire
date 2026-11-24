## Why

The owner imported their data on 2026-11-24 into a catalog built from a June 2026 Scryfall snapshot. Cards released since then, such as Bloodline Recollector and Reality Fracture (released 2026-10-02), showed Not legal in every format. The legality logic is right: it reads the stored Scryfall payload's `legalities`. The problem is timing. The detail page shows the legality list as soon as a family print's release date is on or before today, but the payload still holds what Scryfall published before the release, when every format is `not_legal`. The page presents that pre-release placeholder as the card's real legality, and nothing on it says how old the data is.

## What Changes

- **Expose the catalog data date.** Oracle-card detail gains `catalog_data_as_of`, the source update instant of the latest completed catalog import (any source kind), and `catalog_data_as_of_display`, its UTC date in the reader's date format. Both are null when that import recorded no source time or no completed import exists. The field is additive on the existing `GET /app-api/catalog/mtg/cards/{id}` (policy `AuthenticatedUser`) and `GET /api/v1/catalog/mtg/cards/{id}` (policy `ApiScope:catalog:read`) routes, so both OpenAPI documents and the generated browser types change. No route, policy, schema, or migration is added.
- **Flag legality the catalog has not caught up with.** The detail page finds the earliest release date among its released gameplay (family) prints. When the catalog data date is on or before that date, the Legality region shows a notice in place of the table: legality isn't shown because the catalog data, from the data date, may predate this card's release on the release date, and a catalog refresh will update it.
- **Date the legality table.** When the legality table shows and the catalog data date is known, the region says "Catalog data as of <date>."
- **Unchanged when the date is unknown.** With no catalog data date, the table shows as it does today, with no date line. A card with no released gameplay print still shows the release-pending explanation.
- **Tests and docs.** Backend read and transport tests, Vue unit and component tests, a catalog-states browser test, an accessibility-matrix row for the new state, and updates to `README.md`, `docs/architecture.md`, and `docs/operations/operations.md`.

## Capabilities

### New Capabilities

<!-- None. -->

### Modified Capabilities

- `catalog-management`: adds the "Catalog Data Date" requirement, which defines the date an Oracle-card detail reports.
- `public-api`: the "MTG Catalog Detail and Print Contracts" requirement adds `catalog_data_as_of` and `catalog_data_as_of_display` to Oracle-card detail.
- `vue-frontend-application`: the "Catalog Browse, Search, And Detail Experience" requirement adds the refresh-pending legality notice and the dated legality table.

## Impact

- **Backend:** `src/backend/Grimoire.Server/Features/Catalog/Internal/Reading/` (`CatalogReadService.cs`, `CatalogPresenter.cs`, `CatalogRepresentations.cs`), and the checked-in `src/backend/Grimoire.Server/openapi/grimoire.json` and `grimoire-public.json`.
- **Frontend:** `src/frontend/src/api/generated/schema.ts`, `src/frontend/src/features/catalog/prints.ts` and `CatalogDetailView.vue`, and their tests.
- **Tests:** `tests/Grimoire.Server.IntegrationTests/Catalog/` read and transport tests and their hosts (`CatalogReadTestHost.cs`, `CatalogTransportTestHost.cs`), `tests/Grimoire.Server.IntegrationTests/OpenApi/PublicOpenApiDocumentTests.cs`, a fixture helper in `tests/Grimoire.Server.IntegrationTests/Persistence/PostgreSqlFixture.cs`, `src/frontend/src/app/catalogFixtures.ts`, `src/frontend/src/app/catalog.test.ts`, `src/frontend/src/features/catalog/prints.test.ts`, `src/frontend/e2e/catalog-states.e2e.ts`, and `src/frontend/e2e/accessibility-matrix.e2e.ts`. The shared catalog fixture SQL does not change.
- **Docs:** `README.md`, `docs/architecture.md`, `docs/operations/operations.md`.
- **Deferred:** deck reports read the same stored legalities and keep showing the placeholder for such cards; a follow-up for the deck feature.
- **Unchanged:** legality mapping and its thirteen formats, release status, import and refresh behavior, pricing, search results, the database shape, and route authorization.
- **Sequencing:** the two MODIFIED requirements start from the text `establish-canonical-app` gives them, so this change archives after that one (design Decision 6).
