## MODIFIED Requirements

### Requirement: Catalog Read Feature
The application SHALL implement catalog reads in one `Catalog` feature with one read service behind two transports:

- `/api/v1/catalog/mtg/**` for bearer clients, through the shared `catalog:read` bearer policy and the public `errors` envelope;
- `/app-api/catalog/mtg/cards`, `/cards/{id}`, `/cards/{id}/prints`, `/cards/{id}/rules-support`, `/prints/{id}`, `/filter-options`, `/rules-support/formats`, `/rules-support/formats/{format}`, and `/rules-support/formats/{format}/cards` for the browser application, through the authenticated-session policy and Problem Details.

Both transports MUST return the same representations for the same request and locale. The `/api/v1` catalog routes MUST be mapped as literal routes that take precedence over the anonymous `/api/v1/{**path}` `404` fallback. Catalog reads MUST use `CatalogDbContext` on the platform connection without change tracking and honor request cancellation, except that a shared rules support snapshot build and a shared keyword browse index build (catalog-management "Keyword Browse Index") are exempt: a cancelled request stops waiting for the build, and the build continues on the host's stopping token. They MUST also refuse service with the catalog-unavailable outcome while the catalog state is `absent`, `incompatible`, or `not_ready`. Rules support reads MUST additionally refuse service with the rules-support-unavailable outcome, `503` with the `urn:grimoire:problem:rules-support-unavailable` problem type and its `reason` on the browser transport and with `errors.reason` on the bearer transport, while catalog-management "Card Rules Support Read Model" reports rules support unavailable.

Reads MUST be enabled only while the database marker matches the current server identity and database and the `catalog` shape-version row names the current manifest version. A row that names another manifest version MUST leave the catalog `incompatible` until `migrate` runs again. A permission failure (`42501`) during a read MUST produce the catalog-unavailable outcome, never an unexpected error. The read path MUST issue no write. The feature MUST publish a readiness contract reporting general and Commander catalog readiness for other features, and a mechanic support contract with three reads. Capability presence answers every capability of the embedded taxonomy, in taxonomy order, with its present flag and its rule anchors. Keyword coverage answers, for each given set of catalog keyword names, the card rules support state (`available` or `unavailable`) and, while `available`, the number of distinct Oracle cards legal or restricted in Commander whose stored keyword list holds a keyword equal to any name in the set and the number of those counted as covered under catalog-management "Card Rules Support Read Model"; it MUST be computed from the same snapshot as the rules support reads, awaiting the same shared build and reporting a remembered build failure or an unavailable support manifest as `unavailable`. Keyword coverage MUST also answer `unavailable` while the catalog state is `absent`, `incompatible`, or `not_ready`, and when a permission failure (`42501`) ends its read. Keyword equality here, and in the keyword filter, means equal after both names are lowercased in .NET with `ToLowerInvariant`, as the Oracle compiler lowers catalog keywords, and compared ordinally; catalog search text keeps its own case mapping. Keyword cards answers, given catalog keyword names and a limit of at most 24, the catalog state and, while the catalog is `available`, the total number of concepts the keyword-filtered browse matches and that browse's first concepts up to the limit, in browse order, each with its identifier, name, type line, mana cost, and thumbnail image address; it MUST apply exactly the keyword filter of "Print-Aware Catalog Filtering" and the same browse exclusions as the list operation. Presentation that depends on the date MUST use an injectable clock.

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

#### Scenario: Read keyword cards through the published contract
- **WHEN** another feature asks the mechanic support contract for the keyword cards of two catalog keyword names with a limit of 12 while the catalog is `available`
- **THEN** it receives the same total and the same first 12 concepts, in the same order, as the list operation filtered by those two keywords returns on its first page

#### Scenario: Count a keyword set once per card
- **WHEN** another feature asks for the keyword coverage of a set of two keyword names while the support data is `available`, and one Commander-legal card holds both, one of them with different letter case
- **THEN** that card is counted once in the total, and once in the covered count when it counts as covered

#### Scenario: Ask for keyword coverage while rules support is unavailable
- **WHEN** another feature asks for keyword coverage while the support manifest is unavailable, the snapshot build for the current import has failed, or the catalog is `not_ready`
- **THEN** the contract answers `unavailable` without counts, and the keyword cards read still answers

#### Scenario: Read keyword cards before the catalog is ready
- **WHEN** another feature asks the mechanic support contract for keyword cards while the catalog is `absent`, `incompatible`, or `not_ready`
- **THEN** it receives that catalog state and no total or concepts, and no catalog table is read

#### Scenario: Cancel a request that waits for a keyword browse index build
- **WHEN** a glossary detail request is cancelled while its example cards wait for a keyword browse index build
- **THEN** the request ends, the build continues, and a later request is served from the built index

## ADDED Requirements

### Requirement: Mechanic Glossary Resource Budget
With the app and database each limited to 2 CPUs and 2 GiB, the full catalog seed bootstrapped, a completed ruleset with text ingested, and a 1-minute load under the client's load ceiling (5 by default on the 14-core development machine) when the run and each restart round start, the glossary perf client under `scripts/perf/glossary/` SHALL measure the glossary operations and the glossary SHALL meet these budgets:

- **Warm reads.** On one signed-in session at concurrency 1, after 5 warm-up requests, in each of 3 repetitions of 20 requests: the list at or below 50 ms p95; a search, cycling fixed queries, at or below 50 ms p95; a detail cycling five fixed mechanics at or below 150 ms p95; and a detail of a different mechanic on every request, in list order, at or below 150 ms p95.
- **First read after a start.** In each of 3 rounds that restart the web container, wait until readiness reports the catalog `available`, and sign in: the first list at or below 5,000 ms, and in 3 further rounds the first detail at or below 5,000 ms.

The client SHALL refuse any Compose project but `grimoire-validate`, any origin but `grimoire-validate`'s, and containers not limited as stated unless told to record an unlimited run; SHALL hold the validate-profile lock for its run; SHALL wait a bounded time for the load ceiling before the run and before each restart round and refuse when it is not reached; SHALL ingest nothing; and SHALL record per-repetition percentiles, errors, the load at each start, the rules version and mechanic count, and the rules support snapshot build times logged during the run. A missed budget MUST NOT be relaxed without the Repository Owner's decision.

#### Scenario: Measure the glossary budgets
- **WHEN** the glossary perf client runs under the stated limits
- **THEN** every warm p95 and every first-read round is within its budget, and the results are recorded as evidence

#### Scenario: Refuse an unprepared stack
- **WHEN** the client runs while no completed ruleset with text exists
- **THEN** it refuses before measuring and names the setup commands, and it ingests nothing
