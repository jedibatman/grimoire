## MODIFIED Requirements

### Requirement: Catalog Read Feature
The application SHALL implement catalog reads in one `Catalog` feature with one read service behind two transports:

- `/api/v1/catalog/mtg/**` for bearer clients, through the shared `catalog:read` bearer policy and the public `errors` envelope;
- `/app-api/catalog/mtg/cards`, `/cards/{id}`, `/cards/{id}/prints`, `/cards/{id}/rules-support`, `/prints/{id}`, `/filter-options`, `/rules-support/formats`, `/rules-support/formats/{format}`, and `/rules-support/formats/{format}/cards` for the browser application, through the authenticated-session policy and Problem Details.

Both transports MUST return the same representations for the same request and locale. The `/api/v1` catalog routes MUST be mapped as literal routes that take precedence over the anonymous `/api/v1/{**path}` `404` fallback. Catalog reads MUST use `CatalogDbContext` on the platform connection without change tracking and honor request cancellation, except that a shared rules support snapshot build is exempt: a cancelled request stops waiting for it, and the build continues on the host's stopping token. They MUST also refuse service with the catalog-unavailable outcome while the catalog state is `absent`, `incompatible`, or `not_ready`. Rules support reads MUST additionally refuse service with the rules-support-unavailable outcome, `503` with the `urn:grimoire:problem:rules-support-unavailable` problem type and its `reason` on the browser transport and with `errors.reason` on the bearer transport, while catalog-management "Card Rules Support Read Model" reports rules support unavailable.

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

### Requirement: Explicit Persistence Ownership
The application SHALL use eight separately owned database contexts, all connected only to the application database: the platform context, the Accounts identity context, the Catalog context (`CatalogDbContext`), the Operations context (`OperationsDbContext`), the Collection context (`CollectionDbContext`), the Decks context (`DecksDbContext`), the Analytics context (`AnalyticsDbContext`), and the Playtesting context (`PlaytestingDbContext`). In the migration mode, every context, the Data Protection key repository, and the provider stores MUST use the migration-role connection. In the web, worker, administrator-promotion, `grant-analytics`, `catalog-bootstrap`, `catalog-sync`, `jobs`, `rules-ingest`, `banlist-ingest`, and `playtest-coverage` modes, they MUST use the platform connection, which authenticates as the web role; `playtest-coverage` uses it only through read-only database sessions. No runtime mode connects to any other database, and the application SHALL have no inspection mode, inspection connection, or second database connection setting.

- **Owned identity tables:** the Accounts context MAY write `users` and `external_identities` only on a database whose database marker matches the current server identity and database. The identity shape step of the migration role MUST be the only code that creates or verifies them, as the Identity Persistence And Database Guard requirement specifies, and they MUST be excluded from EF Core migrations and `EnsureCreated`.
- **Owned catalog tables:** `CatalogDbContext` maps `catalog_imports`, `catalog_sets`, `catalog_oracle_cards`, `catalog_prints`, `catalog_pricing_refreshes`, and `catalog_refresh_signal_evaluations` in `public`, and MUST exclude them from EF Core migrations and `EnsureCreated`. Only the migration role's catalog shape step MAY create or verify them. Application code MAY read or write them only while the database marker matches the current server identity and database and the `catalog` row of `grimoire_platform.shape_versions` names the current catalog manifest version.
- **Catalog shape manifest v1:** one checked-in exact manifest (`CatalogShape.v1.json`) MUST describe each of the six tables' columns, types, nullability, defaults, primary key, declared foreign keys, checks, and indexes, and require `pg_trgm` and `fuzzystrmatch` in `public`. It MUST include a nullable `job_id bigint` on `catalog_imports` and `catalog_pricing_refreshes` and a nullable `snapshot_job_id bigint` on `catalog_refresh_signal_evaluations`, each referencing `grimoire_operations.jobs(id) ON DELETE SET NULL` with an index of its own, and the `ix_catalog_*` read indexes that the read evidence admits. The manifest has no optional element.
- **Create and verify:** the catalog shape step MUST run in `migrate` under the existing advisory lock and preflight, after the platform migrations (including `shape_versions`), the identity shape step, and the Operations migration step, and before grants. On a database that has none of the six tables, it MUST create the v1 shape. When all six exist, it MUST verify v1 exactly. A partial table set, or a full set that does not match v1, MUST be refused with the differing object class, and the refusal MUST change nothing.
- **Catalog preflight:** the step's read-only preflight MUST tolerate a missing `shape_versions` table and a missing `grimoire_operations` schema on a first run. When any of the six tables exists, it MUST require the migration role to own all six, and refuse otherwise with the object class `ownership`. Every refusal of an existing catalog shape MUST happen in preflight, before any step of the run writes. A successful step MUST stamp the `catalog` row with the manifest version and the time. A later catalog shape change MUST ship as the next manifest version with a versioned upgrade step in `migrate`.
- **Owned collection table:** `CollectionDbContext` maps `public.cards` and MUST exclude it from EF Core migrations and `EnsureCreated`. Only the migration role's collection shape step, ordered after the catalog shape step, MAY create or verify it, as the Collection Feature And Collection Table requirement specifies, and the step SHALL stamp the `collection` row of `grimoire_platform.shape_versions`.
- **Owned deck tables:** `DecksDbContext` maps `decks`, `deck_entries`, `deck_commanders`, `mtg_banlist_snapshots`, and `mtg_banlist_entries` in `public` and MUST exclude them from EF Core migrations and `EnsureCreated`. Only the migration role's deck shape step, ordered after the collection shape step, MAY create or verify them, as the Decks Feature Owns Deck Persistence requirement specifies, and the step SHALL stamp the `decks` row of `grimoire_platform.shape_versions`.
- **Owned analytics tables:** `AnalyticsDbContext` maps `collection_value_snapshots`, `collection_value_snapshot_positions`, and `product_events` in `public` and MUST exclude them from EF Core migrations and `EnsureCreated`. Only the migration role's analytics shape step, ordered after the collection and deck shape steps, MAY create or verify them, as the Analytics Feature And Analytics Tables requirement specifies, and the step SHALL stamp the `analytics` row of `grimoire_platform.shape_versions`.
- **Owned ruleset tables:** `PlaytestingDbContext` maps `mtg_rulesets`, `mtg_rule_entries`, and `mtg_rule_texts` in `public`, and a write mapping of `mtg_banlist_snapshots` and `mtg_banlist_entries`, and MUST exclude all five from EF Core migrations and `EnsureCreated`. Only the migration role's rules shape step, ordered after the deck shape step, MAY create or verify the two ruleset tables, and only the rules text shape step, ordered after the rules shape step, MAY create or verify `mtg_rule_texts`, as the Playtesting Feature Owns Sessions And Rules Persistence requirement specifies. The steps SHALL stamp the `rules` and `rules_text` rows of `grimoire_platform.shape_versions`. The banlist tables stay in the deck shape, and `PlaytestingDbContext` only adds their rows through the `Playtesting` banlist writer.
- **Shape versions:** a platform migration MUST create `grimoire_platform.shape_versions` (`shape text` primary key, `manifest_version text`, `stamped_at timestamptz`). The identity shape keeps its version in the database marker.
- **Extensions:** extensions are per database. The migration role MUST install `pg_trgm` and `fuzzystrmatch` in `public` when the database does not have them, and MUST only verify them when the database already has them. The web role MUST NOT install an extension.
- **Operations schema:** `OperationsDbContext` MUST own the `grimoire_operations` schema through ordinary EF Core migrations applied by the migration role in an Operations migration step that runs after the identity steps and before the catalog shape step. Those migrations MUST also create the Quartz.NET tables from the pinned 4.7.3 PostgreSQL script with the `qrtz_` prefix. No runtime mode MAY provision the scheduler schema.
- **Web-role privileges:** after granting, the migration role MUST prove that the web role, which the web, worker, and command modes share, holds every privilege those processes need. That includes `SELECT`, `INSERT`, `UPDATE`, and `DELETE` on the six catalog tables, on `public.cards`, on `decks`, `deck_entries`, and `deck_commanders`, and on `grimoire_operations.jobs`, `SELECT` and `INSERT` on `mtg_banlist_snapshots`, `mtg_banlist_entries`, `mtg_rulesets`, `mtg_rule_entries`, and `mtg_rule_texts`, `SELECT`, `INSERT`, and `UPDATE` on `collection_value_snapshots`, `SELECT`, `INSERT`, and `DELETE` on `collection_value_snapshot_positions`, `SELECT` and `INSERT` on `product_events`, `TEMPORARY` on the application database for import staging, and `SELECT`, `INSERT`, `UPDATE`, and `DELETE` on the `qrtz_` tables. It MUST also prove that the web role has no DDL on `public`, `grimoire_identity`, or `grimoire_operations` (no `CREATE` on those schemas and ownership of no object in them), no `TRUNCATE` on any table, no `REFERENCES` or `TRIGGER` on the `qrtz_` tables, `public.cards`, the five deck tables, the three analytics tables, or the three ruleset tables, no `UPDATE` or `DELETE` on either banlist table or any ruleset table, no `DELETE` on `collection_value_snapshots` or `product_events`, no `UPDATE` on `collection_value_snapshot_positions` or `product_events`, only `SELECT` on the shape-version record, from which the grants explicitly revoke `INSERT`, `UPDATE`, and `DELETE`, no `DELETE` on `users`, no write on credentials, client and scope registrations, the marker, or migration history, no update or delete on the Data Protection key ring, and no privilege on any `public` table that is not registered as an owned table. A violation MUST roll back the grants.
- **Migrations:** EF Core migrations, the shape-version record, the Data Protection key ring, and the `grimoire_identity` and `grimoire_operations` schemas MUST live in the application database. The platform and Accounts contexts each start from a single baseline migration.

#### Scenario: Boot against a clean database
- **WHEN** the migration role and the web process start against an empty PostgreSQL 16 database
- **THEN** the platform objects, the identity tables, the identity schema, the v1 catalog shape, the v1 collection shape, the v1 deck shape, the v1 analytics shape, the v1 rules shape, the v1 rules text shape, the `grimoire_operations` schema, the provider credentials, and the declared clients are created, the application becomes ready, and catalog state is reported as `not_ready`

#### Scenario: Create the catalog shape
- **WHEN** `migrate` runs on a marked database that has none of the six catalog tables
- **THEN** the migration role creates the six tables exactly as manifest v1 describes, installs `pg_trgm` and `fuzzystrmatch` in `public` when they are absent, and stamps the `catalog` shape row with the v1 manifest version

#### Scenario: Refuse catalog tables the migration role does not own
- **WHEN** `migrate` finds the six catalog tables but the migration role does not own one of them
- **THEN** the catalog preflight refuses with the object class `ownership` before any step writes, and nothing changes

#### Scenario: Run Operations migrations before the catalog shape step
- **WHEN** `migrate` runs on a clean database
- **THEN** the platform migrations create `shape_versions`, the Operations step creates `grimoire_operations.jobs`, and only then does the catalog shape step create the tables whose job links reference it

#### Scenario: Refuse a partial or mismatched catalog table set
- **WHEN** `migrate` finds only some of the six catalog tables, or a full set that does not match manifest v1
- **THEN** the catalog shape step refuses with the differing object class before grants, and no table, index, constraint, extension, or shape-version row changes

#### Scenario: Verify a current catalog shape without change
- **WHEN** `migrate` runs again on a database whose six catalog tables already match manifest v1
- **THEN** the catalog shape step verifies them, applies no DDL, and leaves the `catalog` shape row naming the v1 manifest version

#### Scenario: Refuse catalog access on a shape version mismatch
- **WHEN** the `catalog` shape row is missing or names a manifest version other than the one the running code expects
- **THEN** catalog state is `absent` or `incompatible` respectively, and no catalog read or write reaches the six tables until `migrate` stamps the current version

#### Scenario: Grant the web role an excess privilege
- **WHEN** a test grant gives the web role any privilege the fact check forbids, such as `TRUNCATE` on a catalog table, `CREATE` on `grimoire_operations`, or any privilege on a `public` table that is not registered as owned
- **THEN** the migration role reports the violation by object class and rolls back the grants

#### Scenario: Prove the web role's catalog and job privileges
- **WHEN** the integration suite connects as the web role after `migrate`
- **THEN** it can select, insert, update, and delete catalog and job rows, create a temporary staging table, and schedule and fire a Quartz trigger, and it cannot create, alter, drop, or truncate any object in `public` or `grimoire_operations`

#### Scenario: Use only the application database
- **WHEN** the architecture and integration suites examine the runtime mode table, the configuration binding, and the Accounts, Catalog, Operations, Collection, Decks, Analytics, and Playtesting persistence configuration
- **THEN** each context resolves only the application database connection for its runtime mode, and no inspection mode, inspection connection, or second database connection setting exists

#### Scenario: Run migration steps as the migration role
- **WHEN** the migration mode applies platform, identity, and Operations migrations, runs the catalog, collection, deck, analytics, rules, and rules text shape steps, provisions credentials, and reconciles clients
- **THEN** each step runs as the migration role, while the web, worker, administrator-promotion, `grant-analytics`, `catalog-bootstrap`, `catalog-sync`, `jobs`, `rules-ingest`, `banlist-ingest`, and `playtest-coverage` modes run as the web role

### Requirement: Playtesting Feature Owns Sessions And Rules Persistence
The application backend SHALL implement Commander playtesting in one `Playtesting` feature that owns the in-process session store, the ruleset tables, the banlist writer, the `rules-ingest`, `banlist-ingest`, and `playtest-coverage` runtime modes, the playtest `/app-api` operations, and the mechanic glossary operations. It MUST own `PlaytestingDbContext`, which maps `mtg_rulesets`, `mtg_rule_entries`, and `mtg_rule_texts` in `public`, and a write mapping of `mtg_banlist_snapshots` and `mtg_banlist_entries`, on the platform connection, excluded from EF Core migrations and `EnsureCreated`. In the migration mode the context MUST use the migration-role connection, and in every other mode that resolves it, the web role. Ruleset reads and writes MUST require the database marker to match the current server identity and database and the `rules` row of `grimoire_platform.shape_versions` to name version 1, and rule text reads and writes MUST also require the `rules_text` row to name version 1. Banlist writes MUST also require the `decks` row to name the deck manifest version, because the deck shape step creates or verifies the banlist tables, and the `catalog` row to name the catalog manifest version the running code expects, because banlist entries reference catalog Oracle cards and resolution reads catalog names; a missing or mismatched row MUST refuse before any read or write.

- **Rules shape manifest v1:** one checked-in exact manifest (`RulesShape.v1.json`) MUST describe both ruleset tables' columns, types, nullability, defaults, primary keys, the `mtg_rule_entries.ruleset_id` foreign key to `mtg_rulesets` cascading, checks, and indexes, including the unique `(source_sha256, parser_version)` index on `mtg_rulesets` and the unique `(ruleset_id, number)` index on `mtg_rule_entries`. The manifest has no optional element. The banlist tables stay in the deck shape manifest.
- **Rules text shape manifest v1:** one checked-in exact manifest (`RulesTextShape.v1.json`) MUST describe `mtg_rule_texts`: `id uuid` primary key, `ruleset_id uuid NOT NULL` with a foreign key to `mtg_rulesets(id)` cascading on delete, `number character varying(255) NOT NULL`, `body text NOT NULL`, `examples jsonb NOT NULL` with a check that it is a JSON array, `inserted_at timestamp(0) without time zone NOT NULL`, a unique `(ruleset_id, number)` index, and nothing else. The manifest has no optional element. Adding this shape MUST NOT change `RulesShape.v1.json` or either ruleset table.
- **Create and verify:** a rules shape step MUST run in `migrate` under the existing advisory lock at order `RulesShape = 900`, after the deck shape step at 800, and before grants. On a database with neither table it MUST create the version 1 shape; when both exist it MUST verify version 1 exactly. It MUST record a `rules` row naming version 1 in the shape-version table. A partial table set or a mismatch MUST be refused with the differing object class, and the refusal MUST change nothing. The step never alters a shape it finds. A rules text shape step MUST run likewise at order `RulesTextShape = 950`, after the rules shape step, and MUST be registered only together with it, because its foreign key needs `mtg_rulesets`: on a database without `mtg_rule_texts` it MUST create the version 1 shape, including on a database whose ruleset tables already hold rows; when the table exists it MUST verify version 1 exactly; it MUST record a `rules_text` row naming version 1; and a mismatch MUST be refused with the differing object class and change nothing.
- **Preflight:** each step's read-only preflight MUST run with the other preflights, before any step writes, and when any of its tables exists MUST require the migration role to own all of them, refusing otherwise with the object class `ownership`.
- **Grants and facts:** the three ruleset tables MUST be registered as owned tables. The rules shape step's grant list MUST be the only source of the web role's privileges on `mtg_rulesets` and `mtg_rule_entries` and of its write privileges on the two banlist tables, and MUST contain exactly four entries: `SELECT` and `INSERT` on `mtg_rulesets`, `SELECT` and `INSERT` on `mtg_rule_entries`, `INSERT` on `mtg_banlist_snapshots`, and `INSERT` on `mtg_banlist_entries`. The rules text shape step's grant list MUST be the only source of the web role's privileges on `mtg_rule_texts`, and MUST contain exactly `SELECT` and `INSERT` on it. The fact check MUST fail on `UPDATE`, `DELETE`, `TRUNCATE`, `REFERENCES`, or `TRIGGER` on any of the five tables, and the deck shape step's fact check MUST require exactly the rules shape step's entries once that step is registered.
- **Feature-local availability:** when the marker or the `rules` row does not match, every playtest operation MUST answer `503` `playtest-unavailable` with `playtestState` of `absent` or `incompatible`, without touching the ruleset tables, and the rules shape and the rules text shape MUST NOT be inputs to the application readiness gate. The glossary operations MUST NOT answer `503` for the rules or rules text shape: they report the rules state `unavailable` and serve the rest of the glossary.
- **Glossary operations:** the feature MUST serve the mechanic glossary only through the browser operations of "Mechanic Glossary Browser Operations". It MUST NOT map a glossary route under `/api/v1`, and no bearer policy MUST reach stored rule text. Glossary reads MUST issue no write, MUST honor request cancellation, and MUST compute the model of "Mechanic Glossary Read Model" through the rules library. The service MAY keep the rule-dependent part of the model in memory keyed by the latest ruleset identifier once that ruleset has text rows, because entries are never updated and a ruleset's text rows are all added in one transaction.
- **Contracts consumed:** the feature MUST reach other features only through published contracts: the Accounts current-user contract and policy names; the Catalog readiness contract, the deck card facts contract, a Commander-legal card facts contract, an exact Oracle-name lookup, and the mechanic support contract; and the Decks construction reader, Commander validation contract, banlist reader, and card capability support contract, through which it builds every capability bundle. It MUST map the Catalog facts onto the rules library's `CatalogCardFacts` itself, and a test MUST prove its mapping equals the `Decks` mapping for the fixture catalog. Architecture tests MUST fail on a `Playtesting` reference to another feature's internals or persistence, on any other feature's reference to `Playtesting` internals, and on a `Playtesting` query of a deck, collection, or catalog table. The one exception to "a feature context maps only its own tables" MUST be exact: `PlaytestingDbContext` and `DecksDbContext` both map `mtg_banlist_snapshots` and `mtg_banlist_entries`, `DecksDbContext` owning their shape and reads, and `PlaytestingDbContext` only adding rows inside its banlist writer; any `Playtesting` LINQ query, raw SQL, find, update, or remove against those two entity types MUST fail the suite.
- **Session host:** the session store MUST be registered only in the `web` runtime mode, and the feature MUST publish no type for other features.

#### Scenario: Create the rules shape on a clean database
- **WHEN** `migrate` runs on an empty PostgreSQL 16 database
- **THEN** the rules shape step runs after the deck shape step, creates both tables exactly as manifest version 1 describes, and records the `rules` row with version 1

#### Scenario: Verify an existing rules shape
- **WHEN** `migrate` runs again on a database whose ruleset tables match version 1 and hold rows
- **THEN** the step verifies them without DDL, keeps every row, and leaves the `rules` row naming version 1

#### Scenario: Refuse a partial or mismatched ruleset table set
- **WHEN** `migrate` finds only one of the two ruleset tables, or a changed column, index, or delete action
- **THEN** the step refuses with the differing object class before grants, and no table, index, constraint, or shape-version row changes

#### Scenario: Refuse ruleset tables the migration role does not own
- **WHEN** `migrate` finds the ruleset tables owned by another role
- **THEN** the preflight refuses with the object class `ownership` before any step writes, and nothing changes

#### Scenario: Grant the web role an excess ruleset privilege
- **WHEN** a test grant gives the web role `UPDATE` or `DELETE` on `mtg_rule_entries`
- **THEN** the fact check reports the violation by object class and rolls back the grants

#### Scenario: Reach into another feature
- **WHEN** the architecture suite examines the `Playtesting` types
- **THEN** it fails on any reference to Decks, Catalog, Collection, or Accounts internals or persistence types

#### Scenario: Query a banlist table from Playtesting
- **WHEN** a `Playtesting` type queries, updates, or removes a banlist row through `PlaytestingDbContext`, or a third context maps a banlist table
- **THEN** the architecture suite fails, while the banlist writer's inserts and the `DecksDbContext` reads pass

#### Scenario: Ingest a banlist without the deck or catalog shape
- **WHEN** `banlist-ingest` runs while the `decks` or `catalog` shape row is missing or names another version
- **THEN** it exits `3`, reads no catalog name, and writes no banlist row

#### Scenario: Add the rules text shape to an existing database
- **WHEN** `migrate` runs on a database whose ruleset tables match version 1, hold rows, and have no `mtg_rule_texts` table
- **THEN** the rules shape step verifies the ruleset tables without DDL, the rules text shape step creates `mtg_rule_texts` as manifest version 1 describes and records the `rules_text` row, and every existing ruleset and entry row is kept

#### Scenario: Refuse a mismatched rules text table
- **WHEN** `migrate` finds `mtg_rule_texts` with a changed column, index, check, or delete action
- **THEN** the rules text shape step refuses with the differing object class before grants, and no table, index, constraint, or shape-version row changes

#### Scenario: Grant the web role an excess rule text privilege
- **WHEN** a test grant gives the web role `UPDATE` or `DELETE` on `mtg_rule_texts`
- **THEN** the fact check reports the violation by object class and rolls back the grants

#### Scenario: Look for a bearer glossary route
- **WHEN** the route table and the public OpenAPI document are examined
- **THEN** no `/api/v1` route or public operation serves the glossary or any stored rule text

#### Scenario: Refuse a bearer token on the browser glossary route
- **WHEN** a caller with a valid bearer token and no browser session requests an `/app-api/rules/mtg/mechanics` route
- **THEN** the application returns `401` Problem Details without reading any ruleset

#### Scenario: Read the glossary while the rules text shape is unavailable
- **WHEN** the `rules_text` shape row is missing or names another version and a signed-in user reads the glossary
- **THEN** the operation returns `200` with the rules state `unavailable` and no mechanics, and issues no query against `mtg_rule_texts`

#### Scenario: Read the glossary without writing
- **WHEN** the integration suite runs every glossary operation while capturing the statements issued on the platform connection
- **THEN** every statement is a read, and no ruleset, entry, text, or catalog row changes

## ADDED Requirements

### Requirement: Mechanic Glossary Browser Operations
The `Playtesting` feature SHALL serve the mechanic glossary through `GET /app-api/rules/mtg/mechanics` and `GET /app-api/rules/mtg/mechanics/{id}`, under the authenticated-session policy, with Problem Details failures, in the application OpenAPI document only. Each operation MUST authenticate first, then validate its input. The operations MUST NOT answer `503` because rules, rule text, card rules support data, or the catalog is unavailable; each reports that state in its body. Content follows "Mechanic Glossary Read Model"; this requirement governs the representation.

The list operation MUST accept the optional query keys `q`, `kind`, and `engine_status`. `q` is trimmed, and a blank `q` means no query. `q` longer than 100 Unicode code points after trimming, a `kind` other than `keyword_ability` or `keyword_action`, and an `engine_status` other than `implemented`, `partial`, `no_capability_needed`, or `not_implemented` MUST return `400` Problem Details. The `200` response MUST contain `data`, an array of every matching mechanic summary in the model's order, unpaginated, and `meta`. Each summary MUST contain: string `id`, `name`, `kind`, and `rule_number`; `engine_status`; `parser_recognition` of `lowerable`, `recognized`, or `catalog_only`; string array `catalog_keywords`; object-or-null `coverage` with integers `covered` and `total`; and string-or-null `match`, which is `name`, `keyword`, `rule_number`, or `rule_text` when `q` is present and null otherwise. `meta` MUST contain integer `total_entries`, the number of summaries in `data` after the query and filters are applied, which with no query or filter is every mechanic of the edition read; object `rules` with `state` (`available`, `no_text`, `no_ruleset`, or `unavailable`) and string-or-null `rules_version`, `effective_date`, and `parser_version` describing the edition read; and object `coverage` with `state` (`available` or `unavailable`).

The detail operation's `{id}` is a mechanic identifier of the edition read. An identifier that names no mechanic of that edition, including a malformed one and any identifier while the rules state is not `available`, MUST return `404` Problem Details of type `urn:grimoire:problem:mechanic-not-found` carrying the rules state. The `200` response MUST contain `data` with every summary field except `match`, plus: `rules`, an array of objects with string `number`, integer `depth`, string `text`, and string array `examples`; `capabilities`, an array of objects with string `id` and boolean `present`; and `examples`, an object with `catalog_state` (`available`, `absent`, `incompatible`, or `not_ready`), integer-or-null `total`, and an array `cards` of at most 12 objects with UUID-string `id`, string `name`, and string-or-null `type_line`, `mana_cost`, and `thumbnail_uri`, in catalog browse order. It MUST also contain the list's `meta` without `total_entries`.

#### Scenario: List the glossary with an edition
- **WHEN** a signed-in user lists mechanics after a synthetic edition with text was ingested
- **THEN** the operation returns `200` with one summary per keyword rule of that edition, and `meta.rules.state` of `available` with the edition's version and date

#### Scenario: List the glossary before any rules ingest
- **WHEN** a signed-in user lists mechanics while no completed ruleset exists
- **THEN** the operation returns `200` with an empty `data` array and `meta.rules.state` of `no_ruleset`

#### Scenario: Search the glossary
- **WHEN** a signed-in user sends `q` that matches one mechanic by name and another only by rule text
- **THEN** both are returned, the name match first with `match` of `name`, and the other with `match` of `rule_text`

#### Scenario: Refuse an overlong glossary query
- **WHEN** a signed-in user sends `q` longer than 100 Unicode code points
- **THEN** the operation returns `400` Problem Details and reads no ruleset

#### Scenario: Read one mechanic
- **WHEN** a signed-in user requests a mechanic while the catalog is `available`
- **THEN** the operation returns its rules in source order with their examples, its capabilities with presence, and up to 12 example cards with the total that the keyword-filtered catalog browse reports

#### Scenario: Read a mechanic before the catalog is ready
- **WHEN** a signed-in user requests a mechanic while the catalog is `not_ready`
- **THEN** the operation returns `200` with `examples.catalog_state` of `not_ready`, `examples.total` null, and no example cards

#### Scenario: Request an unknown mechanic
- **WHEN** a signed-in user requests `not-a-mechanic`, or any identifier while no edition with text is loaded
- **THEN** the operation returns `404` Problem Details of type `urn:grimoire:problem:mechanic-not-found` with the rules state
