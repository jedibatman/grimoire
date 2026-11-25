## ADDED Requirements

### Requirement: Playtesting Feature Owns Sessions And Rules Persistence
The application backend SHALL implement Commander playtesting in one `Playtesting` feature that owns the in-process session store, the ruleset tables, the banlist writer, the `rules-ingest`, `banlist-ingest`, and `playtest-coverage` runtime modes, and the playtest `/app-api` operations. It MUST own `PlaytestingDbContext`, which maps `mtg_rulesets` and `mtg_rule_entries` in `public`, and a write mapping of `mtg_banlist_snapshots` and `mtg_banlist_entries`, on the platform connection, excluded from EF Core migrations and `EnsureCreated`. In the migration mode the context MUST use the migration-role connection, and in every other mode that resolves it, the web role. Ruleset reads and writes MUST require the database marker to match the current server identity and database and the `rules` row of `grimoire_platform.shape_versions` to name version 1. Banlist writes MUST also require the `decks` row to name the deck manifest version, because the deck shape step creates or verifies the banlist tables, and the `catalog` row to name the catalog manifest version the running code expects, because banlist entries reference catalog Oracle cards and resolution reads catalog names; a missing or mismatched row MUST refuse before any read or write.

- **Rules shape manifest v1:** one checked-in exact manifest (`RulesShape.v1.json`) MUST describe both ruleset tables' columns, types, nullability, defaults, primary keys, the `mtg_rule_entries.ruleset_id` foreign key to `mtg_rulesets` cascading, checks, and indexes, including the unique `(source_sha256, parser_version)` index on `mtg_rulesets` and the unique `(ruleset_id, number)` index on `mtg_rule_entries`. The manifest has no optional element. The banlist tables stay in the deck shape manifest.
- **Create and verify:** a rules shape step MUST run in `migrate` under the existing advisory lock at order `RulesShape = 900`, after the deck shape step at 800, and before grants. On a database with neither table it MUST create the version 1 shape; when both exist it MUST verify version 1 exactly. It MUST record a `rules` row naming version 1 in the shape-version table. A partial table set or a mismatch MUST be refused with the differing object class, and the refusal MUST change nothing. The step never alters a shape it finds.
- **Preflight:** the step's read-only preflight MUST run with the other preflights, before any step writes, and when either table exists MUST require the migration role to own both, refusing otherwise with the object class `ownership`.
- **Grants and facts:** both tables MUST be registered as owned tables. The rules shape step's grant list MUST be the only source of the web role's ruleset and banlist write privileges, and MUST contain exactly four entries: `SELECT` and `INSERT` on `mtg_rulesets`, `SELECT` and `INSERT` on `mtg_rule_entries`, `INSERT` on `mtg_banlist_snapshots`, and `INSERT` on `mtg_banlist_entries`. The fact check MUST fail on `UPDATE`, `DELETE`, `TRUNCATE`, `REFERENCES`, or `TRIGGER` on any of the four tables, and the deck shape step's fact check MUST require exactly these entries once this step is registered.
- **Feature-local availability:** when the marker or the `rules` row does not match, every playtest operation MUST answer `503` `playtest-unavailable` with `playtestState` of `absent` or `incompatible`, without touching the ruleset tables, and the rules shape MUST NOT be an input to the application readiness gate.
- **Contracts consumed:** the feature MUST reach other features only through published contracts: the Accounts current-user contract and policy names; the Catalog readiness contract, the deck card facts contract, a Commander-legal card facts contract, and an exact Oracle-name lookup; and the Decks construction reader, Commander validation contract, and banlist reader. It MUST map the Catalog facts onto the rules library's `CatalogCardFacts` itself, and a test MUST prove its mapping equals the `Decks` mapping for the fixture catalog. Architecture tests MUST fail on a `Playtesting` reference to another feature's internals or persistence, on any other feature's reference to `Playtesting` internals, and on a `Playtesting` query of a deck, collection, or catalog table. The one exception to "a feature context maps only its own tables" MUST be exact: `PlaytestingDbContext` and `DecksDbContext` both map `mtg_banlist_snapshots` and `mtg_banlist_entries`, `DecksDbContext` owning their shape and reads, and `PlaytestingDbContext` only adding rows inside its banlist writer; any `Playtesting` LINQ query, raw SQL, find, update, or remove against those two entity types MUST fail the suite.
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

## MODIFIED Requirements

### Requirement: Decks Feature Owns Deck Persistence
The application backend SHALL implement decks in one `Decks` feature that owns `DecksDbContext`, which maps `decks`, `deck_entries`, `deck_commanders`, `mtg_banlist_snapshots`, and `mtg_banlist_entries` in `public` on the platform connection and excludes them from EF Core migrations and `EnsureCreated`. In the migration mode the context MUST use the migration-role connection, and in every other mode that resolves it, the web role. Application code MAY read the five tables, write the three deck tables, and insert into the two banlist tables, the last only through the `Playtesting` feature's banlist writer, only while the database marker matches the current server identity and database, the `decks` row of `grimoire_platform.shape_versions` names version 1, and the `catalog` row names the catalog manifest version the running code expects.

- **Deck shape manifest v1:** one checked-in exact manifest (`DeckShape.v1.json`) MUST describe each of the five tables' columns, types, nullability, defaults, primary key, declared foreign keys with their delete actions, checks, and indexes, including the partial unique indexes on `deck_entries`. The manifest has no optional element. Its declared foreign keys MUST be `decks.user_id` to `users` cascading; `deck_entries.deck_id` and `deck_commanders.deck_id` to `decks` cascading; `deck_entries.oracle_card_id` and `deck_commanders.oracle_card_id` to `catalog_oracle_cards` cascading; `deck_entries.catalog_print_id` and `deck_commanders.catalog_print_id` to `catalog_prints` setting null; `mtg_banlist_entries.banlist_snapshot_id` to `mtg_banlist_snapshots` cascading; and `mtg_banlist_entries.oracle_card_id` to `catalog_oracle_cards` setting null.
- **Create and verify:** a deck shape step MUST run in `migrate` under the existing advisory lock at order `DeckShape = 800`, after the catalog and collection shape steps and before grants. On a database with none of the five tables it MUST create the version 1 shape; when all five exist it MUST verify version 1 exactly. It MUST record a `decks` row naming version 1 in the shape-version table. A partial table set or a mismatch MUST be refused with the differing object class, and the refusal MUST change nothing. The step never alters a shape it finds.
- **Preflight:** the step's read-only preflight MUST run with the other preflights, before any step writes. When any of the five tables exists, it MUST require the migration role to own all five. It MUST also require the migration role to own, or hold `REFERENCES` on, `users`, `catalog_oracle_cards`, and `catalog_prints`. Either failure MUST refuse with the object class `ownership`.
- **Grants and facts:** the five tables MUST be registered as owned tables. The migration role MUST grant the web role `SELECT`, `INSERT`, `UPDATE`, and `DELETE` on `decks`, `deck_entries`, and `deck_commanders`, and only `SELECT` on `mtg_banlist_snapshots` and `mtg_banlist_entries`. The post-grant fact check MUST prove those privileges and MUST fail on `UPDATE` or `DELETE` on either banlist table and on `TRUNCATE`, `REFERENCES`, or `TRIGGER` on any of the five. While no Commander playtesting rules shape step is registered, it MUST also fail on `INSERT` on either banlist table. It MUST detect that rules shape step as a registered migration step whose order is `MigrationStepOrder.RulesShape`, from the registered step orders that the migration runner passes to it, without referencing `Playtesting` types. From that registration onward it MUST require exactly that step's one grant list of four entries, `SELECT` and `INSERT` on `mtg_rulesets`, `SELECT` and `INSERT` on `mtg_rule_entries`, `INSERT` on `mtg_banlist_snapshots`, and `INSERT` on `mtg_banlist_entries`, and still fail on every other privilege named here. That step, not the `Decks` feature, grants the banlist `INSERT`.
- **Feature-local availability:** when the marker or either shape row does not match, every deck browser operation and published deck contract MUST answer a deck-unavailable outcome without touching the five tables, and the deck shape MUST NOT be an input to the application readiness gate, as for the Catalog and Collection features. Catalog import readiness MUST NOT gate deck reads or construction.
- **Contracts consumed:** the `Decks` feature MUST reach other features only through published contracts: the Accounts current-user contract and policy names; the Catalog readiness contract and two Catalog contracts published for it, one for exact import resolution, including ordered `FOR KEY SHARE` locks on the caller's transaction, and one for deck card facts and display prints whose facts mirror the `Grimoire.GameRules` `CatalogCardFacts` record member for member; and the Collection owned-copy count contract. The `Catalog` feature MUST NOT reference `Grimoire.GameRules`; the `Decks` feature maps the Catalog facts onto the library record. Architecture tests MUST fail on a `Decks` reference to another feature's internals or persistence, on any other feature's reference to `Decks` internals, and on a `Decks` query of catalog or collection tables.
- **Rules library:** `Grimoire.Server` MUST reference the pure `Grimoire.GameRules` library for Commander validation, and the image build MUST restore and publish it.
- **Contracts published:** the `Decks` feature SHALL publish, for other features, the deck construction reader with the caller's Commander deck summaries, the Commander validation contract with its default and explicit-input forms, and the Commander banlist reader, and no other `Decks` type. These are the contracts the Commander playtester consumes.

#### Scenario: Create the deck shape on a clean database
- **WHEN** `migrate` runs on an empty PostgreSQL 16 database
- **THEN** the deck shape step runs after the catalog and collection shape steps, creates the five tables exactly as manifest version 1 describes, records the `decks` row with version 1, and the readiness gate opens

#### Scenario: Verify an existing deck shape
- **WHEN** `migrate` runs again on a database whose five tables match version 1 and hold rows
- **THEN** the step verifies them without DDL, keeps every row, and leaves the `decks` row naming version 1

#### Scenario: Refuse a partial or mismatched deck table set
- **WHEN** `migrate` finds only some of the five tables, a changed delete action on a catalog foreign key, or a missing partial unique index
- **THEN** the step refuses with the differing object class before grants, and no table, index, constraint, or shape-version row changes

#### Scenario: Refuse deck tables the migration role does not own
- **WHEN** `migrate` finds the five tables but the migration role does not own one of them
- **THEN** the preflight refuses with the object class `ownership` before any step writes, and nothing changes

#### Scenario: Refuse deck access on a shape version mismatch
- **WHEN** the `decks` shape row is missing or names another manifest version, or the `catalog` row names another catalog manifest version
- **THEN** every deck operation answers the deck-unavailable outcome, no deck request reaches the five tables, and the application readiness result is unchanged

#### Scenario: Grant the web role an excess deck privilege
- **WHEN** a test grant gives the web role `INSERT` or `DELETE` on `mtg_banlist_entries`, `UPDATE` on `mtg_banlist_snapshots`, or `TRUNCATE` on `deck_entries`, with no Commander playtesting rules shape step registered
- **THEN** the fact check reports the violation by object class and rolls back the grants

#### Scenario: Register the playtesting rules shape step
- **WHEN** a migration step at order `MigrationStepOrder.RulesShape` is registered with its four-entry grant list, and a test grant then adds `UPDATE` on `mtg_rule_entries` or `DELETE` on `mtg_banlist_entries`
- **THEN** the check passes with exactly `SELECT` and `INSERT` on both ruleset tables and `INSERT` on both banlist tables, and fails on the extra privilege by object class

#### Scenario: Register the rules shape step with an incomplete grant list
- **WHEN** a migration step at order `MigrationStepOrder.RulesShape` is registered but the web role lacks `INSERT` on `mtg_banlist_entries` or `SELECT` on `mtg_rulesets`
- **THEN** the fact check reports the missing privilege by object class and rolls back the grants

#### Scenario: Query catalog tables from the Decks feature
- **WHEN** the architecture suite examines the `Decks` assembly types
- **THEN** it fails on any `Decks` reference to Catalog or Collection internals or persistence types, and on any other feature's reference to `Decks` internals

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
- **Owned ruleset tables:** `PlaytestingDbContext` maps `mtg_rulesets` and `mtg_rule_entries` in `public`, and a write mapping of `mtg_banlist_snapshots` and `mtg_banlist_entries`, and MUST exclude all four from EF Core migrations and `EnsureCreated`. Only the migration role's rules shape step, ordered after the deck shape step, MAY create or verify the two ruleset tables, as the Playtesting Feature Owns Sessions And Rules Persistence requirement specifies, and the step SHALL stamp the `rules` row of `grimoire_platform.shape_versions`. The banlist tables stay in the deck shape, and `PlaytestingDbContext` only adds their rows through the `Playtesting` banlist writer.
- **Shape versions:** a platform migration MUST create `grimoire_platform.shape_versions` (`shape text` primary key, `manifest_version text`, `stamped_at timestamptz`). The identity shape keeps its version in the database marker.
- **Extensions:** extensions are per database. The migration role MUST install `pg_trgm` and `fuzzystrmatch` in `public` when the database does not have them, and MUST only verify them when the database already has them. The web role MUST NOT install an extension.
- **Operations schema:** `OperationsDbContext` MUST own the `grimoire_operations` schema through ordinary EF Core migrations applied by the migration role in an Operations migration step that runs after the identity steps and before the catalog shape step. Those migrations MUST also create the Quartz.NET tables from the pinned 4.7.3 PostgreSQL script with the `qrtz_` prefix. No runtime mode MAY provision the scheduler schema.
- **Web-role privileges:** after granting, the migration role MUST prove that the web role, which the web, worker, and command modes share, holds every privilege those processes need. That includes `SELECT`, `INSERT`, `UPDATE`, and `DELETE` on the six catalog tables, on `public.cards`, on `decks`, `deck_entries`, and `deck_commanders`, and on `grimoire_operations.jobs`, `SELECT` and `INSERT` on `mtg_banlist_snapshots`, `mtg_banlist_entries`, `mtg_rulesets`, and `mtg_rule_entries`, `SELECT`, `INSERT`, and `UPDATE` on `collection_value_snapshots`, `SELECT`, `INSERT`, and `DELETE` on `collection_value_snapshot_positions`, `SELECT` and `INSERT` on `product_events`, `TEMPORARY` on the application database for import staging, and `SELECT`, `INSERT`, `UPDATE`, and `DELETE` on the `qrtz_` tables. It MUST also prove that the web role has no DDL on `public`, `grimoire_identity`, or `grimoire_operations` (no `CREATE` on those schemas and ownership of no object in them), no `TRUNCATE` on any table, no `REFERENCES` or `TRIGGER` on the `qrtz_` tables, `public.cards`, the five deck tables, the three analytics tables, or the two ruleset tables, no `UPDATE` or `DELETE` on either banlist table or either ruleset table, no `DELETE` on `collection_value_snapshots` or `product_events`, no `UPDATE` on `collection_value_snapshot_positions` or `product_events`, only `SELECT` on the shape-version record, from which the grants explicitly revoke `INSERT`, `UPDATE`, and `DELETE`, no `DELETE` on `users`, no write on credentials, client and scope registrations, the marker, or migration history, no update or delete on the Data Protection key ring, and no privilege on any `public` table that is not registered as an owned table. A violation MUST roll back the grants.
- **Migrations:** EF Core migrations, the shape-version record, the Data Protection key ring, and the `grimoire_identity` and `grimoire_operations` schemas MUST live in the application database. The platform and Accounts contexts each start from a single baseline migration.

#### Scenario: Boot against a clean database
- **WHEN** the migration role and the web process start against an empty PostgreSQL 16 database
- **THEN** the platform objects, the identity tables, the identity schema, the v1 catalog shape, the v1 collection shape, the v1 deck shape, the v1 analytics shape, the v1 rules shape, the `grimoire_operations` schema, the provider credentials, and the declared clients are created, the application becomes ready, and catalog state is reported as `not_ready`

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
- **WHEN** the migration mode applies platform, identity, and Operations migrations, runs the catalog, collection, deck, analytics, and rules shape steps, provisions credentials, and reconciles clients
- **THEN** each step runs as the migration role, while the web, worker, administrator-promotion, `grant-analytics`, `catalog-bootstrap`, `catalog-sync`, `jobs`, `rules-ingest`, `banlist-ingest`, and `playtest-coverage` modes run as the web role
