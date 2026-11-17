## Why

The target can sign users in and issue tokens, but its only catalog surface is the bootstrap probe: a signed-in list and detail under `/app-api/bootstrap/catalog/**` with plain name matching and no filters, print families, prices, or `/api/v1` operations. Every later feature child that resolves cards (collection, decks, playtesting) needs a complete target catalog read, and umbrella task 6.1 needs every catalog route and `/api/v1` catalog operation to exist in the target before cutover. Identity also handed this child the target API documentation page, the browser-local theme control, and the all-routes accessibility rule.

## What Changes

- Add a complete Catalog read feature on the target, behind two transports:
  - the four `/api/v1/catalog/mtg/**` reads for bearer clients with `catalog:read`;
  - matching session-protected `/app-api/catalog/mtg/**` reads, plus a filter-options read, for the Vue application.
- Port the baseline search, browse, filter, ranking, display-print, print-family, and readiness behavior from the Phoenix reference onto the same PostgreSQL functions, and pin it with a checked-in fixture database and a differential comparison against Phoenix on a seeded scratch database.
- Make catalog presentation normative in `catalog-management`: release status, standard-family and special-print flags, treatment labels, legalities, symbol tokens, Oracle-text segments, image fallbacks, purchase links, and localized price and date display.
- Widen the read-only legacy catalog shape manifest to v2 (`catalog_sets`, every column the reads use, and the `pg_trgm` and `fuzzystrmatch` extensions). Existing verifications must be refreshed with `inspect-legacy`.
- Add `GET /api/health`, a public OpenAPI document at `/api/openapi`, and the interactive documentation page at `/api/docs`. The page uses the registered documentation client with authorization code and S256 PKCE.
- Replace the Vue bootstrap catalog with the full catalog list, Oracle detail, and print detail routes at the baseline paths. Replace the bootstrap landing with the home page. Add the sticky header with the API documentation link and the browser-local light, dark, and system theme control.
- **BREAKING** Remove `/app-api/bootstrap/catalog/**`, the bootstrap OpenAPI tagging, the probe copy, and the `/catalog/cards/:id` route. Tests that used the bootstrap route as a signed-in probe move to the account session route.
- Fix four Phoenix defects deliberately rather than copying them: unescaped `%` and `_` in substring search, nondeterministic ordering on tied keys, `is_special_print` disagreeing with special-print grouping, and leading-integer page parsing such as `2junk`.

## Capabilities

### New Capabilities

<!-- None. Every enduring outcome lands in capabilities the umbrella assigns to this child. -->

### Modified Capabilities

- `catalog-management`: adds the catalog presentation requirement that `public-api` already defers to.
- `public-api`:
  - carves the documentation page out of the REST-surface exclusion and adds the target interactive documentation requirement with its PKCE flow;
  - pins the malformed-identifier `400` and the readiness-before-lookup order on the catalog detail operations;
  - pins target-only page parsing, plain repeated filter keys, and the search-text bound.
- `modern-dotnet-platform`:
  - removes the representative catalog vertical slice and drops bootstrap wording;
  - adds the Catalog read feature with its two transports;
  - extends the legacy fingerprint to extensions and reader privileges;
  - splits the OpenAPI contract into application and public documents.
- `vue-frontend-application`: replaces the bootstrap catalog experience with the full catalog experience; extends URL state to filters and print context; widens accessibility to every application route in both color schemes; lets the development proxy serve `/api/**`; and permits exactly one browser-storage key, the theme preference.
- `delivery-and-operability`: replaces the two scenarios that still describe the bootstrap request and bootstrap rollback, and adds a catalog-read diagnostics scenario. The umbrella row for this child gains this capability in the same planning commit.

## Impact

- **Backend:** `Features/Catalog` is rewritten from the bootstrap probe into a read feature with product rules, a readiness contract that other features can consume, and both transports. The legacy catalog mapping and manifest move to v2. Catalog also publishes a display-locale contract, built on the existing Accounts current-user locale, without changing Accounts. `PublicApiFailures` gains the generic `400`, `404`, and `503` envelope writers. A second OpenAPI document is added, and the target serves its committed copy.
- **Dependencies:** `Swashbuckle.AspNetCore.SwaggerUI`, serving only the documentation UI; `Microsoft.AspNetCore.OpenApi` still generates both documents. There are no new frontend dependencies.
- **Frontend:** new catalog routes and views, the home page, the header and theme control, a light palette, and the storage allowlist. The Vite proxy also forwards `/api`.
- **Data:** read-only access to the preserved database is unchanged. The legacy catalog reader also needs `SELECT` on `catalog_sets` and `EXECUTE` on the search extension functions, and inspection now checks both. No target migration is added, and nothing writes a catalog table.
- **Validation:** the fixture database replaces the 29-card e2e fixture. New gates cover the differential run, performance, the canonical read-only pass, and the PKCE flow through the documentation page.
- **Documentation:** `README.md`, `docs/architecture.md`, `docs/development/target-development.md`, and the operations guide for `inspect-legacy`.
- **Unchanged:** Phoenix code and the canonical runtime. The only canonical access is one owner-approved, read-only catalog pass behind before-and-after snapshots.
