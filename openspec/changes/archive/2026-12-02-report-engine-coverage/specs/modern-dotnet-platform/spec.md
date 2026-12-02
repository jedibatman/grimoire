## MODIFIED Requirements

### Requirement: Catalog Read Feature
The application SHALL implement catalog reads in one `Catalog` feature with one read service behind two transports:

- `/api/v1/catalog/mtg/**` for bearer clients, through the shared `catalog:read` bearer policy and the public `errors` envelope;
- `/app-api/catalog/mtg/cards`, `/cards/{id}`, `/cards/{id}/prints`, `/cards/{id}/rules-support`, `/prints/{id}`, `/filter-options`, `/rules-support/formats`, `/rules-support/formats/{format}`, and `/rules-support/formats/{format}/cards` for the browser application, through the authenticated-session policy and Problem Details.

Both transports MUST return the same representations for the same request and locale. The `/api/v1` catalog routes MUST be mapped as literal routes that take precedence over the anonymous `/api/v1/{**path}` `404` fallback. Catalog reads MUST use `CatalogDbContext` on the platform connection without change tracking and honor request cancellation, except that a shared rules support snapshot build is exempt: a cancelled request stops waiting for it, and the build continues on the host's stopping token. They MUST also refuse service with the catalog-unavailable outcome while the catalog state is `absent`, `incompatible`, or `not_ready`. Rules support reads MUST additionally refuse service with the rules-support-unavailable outcome, `503` with the `urn:grimoire:problem:rules-support-unavailable` problem type and its `reason` on the browser transport and with `errors.reason` on the bearer transport, while catalog-management "Card Rules Support Read Model" reports rules support unavailable.

Reads MUST be enabled only while the database marker matches the current server identity and database and the `catalog` shape-version row names the current manifest version. A row that names another manifest version MUST leave the catalog `incompatible` until `migrate` runs again. A permission failure (`42501`) during a read MUST produce the catalog-unavailable outcome, never an unexpected error. The read path MUST issue no write. The feature MUST publish a readiness contract reporting general and Commander catalog readiness for other features. Presentation that depends on the date MUST use an injectable clock.

#### Scenario: Serve the same result to both transports
- **WHEN** a signed-in browser and a bearer client with `catalog:read` request the same catalog search, detail, grouped prints, print, or rules support read with the same locale
- **THEN** both receive identical representations, wrapped in each transport's success shape

#### Scenario: Refuse a bearer token on the browser transport
- **WHEN** a caller with a valid bearer token and no browser session requests an `/app-api/catalog/mtg/**` route
- **THEN** the application returns `401` Problem Details without reading the catalog

#### Scenario: Prefer a literal catalog route over the fallback
- **WHEN** a caller requests an `/api/v1/catalog/mtg/**` operation with any credentials
- **THEN** the catalog endpoint answers with its own outcome, and only paths without a literal route reach the `/api/v1` `404` fallback

#### Scenario: Read through an outdated catalog shape version
- **WHEN** the `catalog` shape-version row names an earlier manifest version
- **THEN** catalog state is `incompatible` with a reason requiring `migrate`, and catalog reads return the catalog-unavailable outcome

#### Scenario: Leave no bootstrap catalog route
- **WHEN** the route table and both OpenAPI documents are examined
- **THEN** no `/app-api/bootstrap/**` route, bootstrap tag, or bootstrap operation remains

#### Scenario: Lose a catalog privilege at runtime
- **WHEN** the web role loses `SELECT` on a catalog table while the catalog is `available` and a catalog read runs
- **THEN** the read returns the catalog-unavailable outcome with a trace identifier instead of an unexpected-error response

#### Scenario: Read the catalog without writing
- **WHEN** the integration suite runs every catalog read operation, rules support reads included, on both transports while capturing the statements issued on the platform connection
- **THEN** every statement is a read, and no catalog, job, or audit row changes

#### Scenario: Cancel a request that waits for a snapshot build
- **WHEN** a browser cancels a format request while it waits for a rules support snapshot build
- **THEN** the request ends, the build continues, and a later request is served from the built snapshot

#### Scenario: Read rules support from a misconfigured seed directory
- **WHEN** a signed-in browser requests a rules support route while `Catalog:SeedDirectory` holds no support manifest
- **THEN** the application returns `503` Problem Details of type `urn:grimoire:problem:rules-support-unavailable` with reason `manifest_missing`, and the other catalog routes still answer normally
