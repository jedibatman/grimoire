## ADDED Requirements

### Requirement: Playtesting Feature Owns Sessions And Rules Persistence
The target backend SHALL implement Commander playtesting in one `Playtesting` feature that owns the in-process session store, the ruleset tables, the banlist writer, the `rules-ingest`, `banlist-ingest`, and `playtest-coverage` runtime modes, and the playtest `/app-api` operations. It MUST own `PlaytestingDbContext`, which maps `mtg_rulesets` and `mtg_rule_entries` in `public`, and a write mapping of `mtg_banlist_snapshots` and `mtg_banlist_entries`, on the target platform connection, excluded from EF Core migrations and `EnsureCreated`. In the migration mode the context MUST use the migration-role connection, and in every other mode that resolves it, the web role. Ruleset reads and writes MUST require the target-database marker match and the `rules` row of `grimoire_platform.target_shape_versions` at the current rules manifest version. Banlist writes MUST also require the `decks` row at the deck manifest version, because the deck shape step creates or verifies the banlist tables and their grants, and the `catalog` row at the version the running code expects, because banlist entries reference catalog Oracle cards and resolution reads catalog names; a missing or mismatched row MUST refuse before any read or write.

- **Rules shape manifest v1:** one checked-in exact manifest (`RulesShape.v1.json`), captured from a database built by the reference migrations run as the non-superuser migration role, MUST describe both ruleset tables' columns, types, nullability, defaults, keys, the `ruleset_id` cascade, checks, and indexes exactly as the reference migration leaves them, with no target additions. The banlist tables stay in the deck shape manifest.
- **Create and verify:** a rules shape step MUST run in `migrate` under the existing advisory lock at order `RulesShape = 900`, after the deck shape step at 800 and the analytics shape step at 850, and before grants. It MUST be registered only together with the decks fact-check exception for its grants. On a database with neither table it MUST create the v1 shape and stamp origin `created`. Otherwise it MUST verify v1 exactly and, on an adopted database whose tables match, stamp origin `adopted`. A partial set or a mismatch MUST be refused with the differing object class, changing nothing. Its read-only preflight MUST require the migration role to own both tables when either exists, and refuse with `ownership` otherwise.
- **Grants and facts:** the rules shape step's grant list MUST be the only source of the web role's ruleset and banlist write privileges, and MUST contain exactly four entries: `SELECT` and `INSERT` on `mtg_rulesets`, `SELECT` and `INSERT` on `mtg_rule_entries`, `INSERT` on `mtg_banlist_snapshots`, and `INSERT` on `mtg_banlist_entries`. The fact check MUST fail on `UPDATE`, `DELETE`, `TRUNCATE`, `REFERENCES`, or `TRIGGER` on any of the four tables, and the decks fact check MUST require exactly these entries once this step is registered.
- **Feature-local availability:** when the marker or the `rules` row does not match, every playtest operation MUST answer `503` `playtest-unavailable` with `playtestState` of `absent` or `incompatible`, without touching the ruleset tables, and the rules shape MUST NOT be an input to the application readiness gate.
- **Contracts consumed:** the feature MUST reach other features only through published contracts: the Accounts current-user contract and policy names; the Catalog readiness contract, the deck card facts contract, a Commander-legal card facts projection, and an exact Oracle-name lookup; and the Decks construction reader, Commander validation contract, and banlist reader. It MUST map the Catalog facts onto the rules kernel's `CatalogCardFacts` itself, and a test MUST prove its mapping equals the `Decks` mapping for the fixture catalog. Architecture tests MUST fail on a `Playtesting` reference to another feature's internals or persistence, on any other feature's reference to `Playtesting` internals, and on a `Playtesting` query of a deck, collection, or catalog table. The one exception to "a feature context maps only its own tables" MUST be exact: `PlaytestingDbContext` and `DecksDbContext` both map `mtg_banlist_snapshots` and `mtg_banlist_entries`, `DecksDbContext` owning their shape and reads, and `PlaytestingDbContext` only adding rows inside its banlist writer; any `Playtesting` LINQ query, raw SQL, find, update, or remove against those two entity types MUST fail the suite.
- **Session host:** the session store MUST be registered only in the `web` runtime mode, and the feature MUST publish no type for other features.

#### Scenario: Create the rules shape on a clean database
- **WHEN** `migrate` runs on an empty PostgreSQL 16 database
- **THEN** the rules shape step runs after the deck shape step, creates both tables exactly as manifest v1 describes, and stamps the `rules` shape row with origin `created`

#### Scenario: Adopt a Phoenix-migrated rules shape
- **WHEN** `migrate` adopts a database whose ruleset tables were built by the reference migration and are owned by the migration role
- **THEN** the step verifies them without DDL, keeps every row, and stamps the `rules` row with origin `adopted`

#### Scenario: Refuse unowned ruleset tables
- **WHEN** an adoption run finds the ruleset tables owned by another role
- **THEN** the preflight refuses with the object class `ownership` before the identity marker is stamped, and nothing changes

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
The target backend SHALL implement decks in one `Decks` feature that owns `DecksDbContext`, which maps `decks`, `deck_entries`, `deck_commanders`, `mtg_banlist_snapshots`, and `mtg_banlist_entries` in `public` on the target platform connection and excludes them from EF Core migrations and `EnsureCreated`. In the migration mode the context MUST use the migration-role connection, and in every other mode that resolves it, the web role. Target code MAY read the five tables, write the three deck tables, and insert into the two banlist tables only through the `Playtesting` feature's banlist writer, only while the target-database marker matches the current server identity and database, the `decks` row of `grimoire_platform.target_shape_versions` names the current deck manifest version, and the `catalog` row names the catalog manifest version the running code expects.

- **Deck shape manifest v1:** one checked-in exact manifest (`DeckShape.v1.json`) MUST describe each of the five tables' columns, types, nullability, defaults, primary key, declared foreign keys with their delete actions, checks, and indexes, including the partial unique indexes on `deck_entries`, exactly as the reference migrations define them, with no target additions. Its declared foreign keys MUST be `decks.user_id` to `users` cascading; `deck_entries.deck_id` and `deck_commanders.deck_id` to `decks` cascading; `deck_entries.oracle_card_id` and `deck_commanders.oracle_card_id` to `catalog_oracle_cards` cascading; `deck_entries.catalog_print_id` and `deck_commanders.catalog_print_id` to `catalog_prints` setting null; `mtg_banlist_entries.banlist_snapshot_id` to `mtg_banlist_snapshots` cascading; and `mtg_banlist_entries.oracle_card_id` to `catalog_oracle_cards` setting null.
- **Create and verify:** a deck shape step MUST run in `migrate` under the existing advisory lock at order `DeckShape = 800`, after the identity steps and the catalog shape step and before grants. On a database with none of the five tables it MUST create the v1 shape and stamp origin `created`, whether the database is created or adopted. Otherwise it MUST verify v1 exactly and, on a database stamped `adopted` whose five tables match, stamp origin `adopted`. A partial table set or a mismatch MUST be refused with the differing object class, and the refusal MUST change nothing.
- **Preflight:** the step's read-only preflight MUST run with the other preflights. When any of the five tables exists, it MUST require the migration role to own all five. It MUST also require the migration role to own, or hold `REFERENCES` on, `users`, `catalog_oracle_cards`, and `catalog_prints`. Either failure MUST refuse with the object class `ownership`. On an adoption run, every deck refusal MUST happen in preflight, before the identity step stamps the marker. A later deck shape change MUST ship as the next manifest version with a versioned upgrade step in `migrate`.
- **Grants and facts:** the migration role MUST grant the web role `SELECT`, `INSERT`, `UPDATE`, and `DELETE` on `decks`, `deck_entries`, and `deck_commanders`, and only `SELECT` on `mtg_banlist_snapshots` and `mtg_banlist_entries`. The `Playtesting` rules shape step at order 900, not this feature, grants `INSERT` on both banlist tables for its banlist writer, in the same grant list as its ruleset privileges. The post-grant fact check MUST prove those privileges and MUST fail on `UPDATE` or `DELETE` on either banlist table, and on `TRUNCATE`, `REFERENCES`, or `TRIGGER` on any of the five. It MUST detect that step as a registered migration step whose order is `TargetMigrationStepOrder.RulesShape`, without referencing `Playtesting` types, and once it is registered MUST require exactly that step's four entries: `SELECT` and `INSERT` on `mtg_rulesets` and `mtg_rule_entries`, and `INSERT` on both banlist tables.
- **Feature-local availability:** when the marker or either shape row does not match, every deck browser operation and published deck contract MUST answer a deck-unavailable outcome without touching the five tables, and the deck shape MUST NOT be an input to the application readiness gate, as for the Catalog and collection features. Catalog import readiness MUST NOT gate deck reads or construction.
- **Contracts consumed:** the `Decks` feature MUST reach other features only through published contracts: the Accounts current-user contract and policy names; the Catalog readiness contract and two Catalog contracts published for it, one for exact import resolution, including ordered `FOR KEY SHARE` locks on the caller's transaction, and one for deck card facts and display prints whose facts mirror the rules kernel's `CatalogCardFacts` record member for member; and a Collection owned-copy count contract. The `Catalog` feature MUST NOT reference `Grimoire.GameRules`; the `Decks` feature maps the Catalog facts onto the library record. Architecture tests MUST fail on a `Decks` reference to another feature's internals or persistence, on any other feature's reference to `Decks` internals, and on a `Decks` query of catalog or collection tables.
- **Rules kernel:** `Grimoire.Server` MUST reference the pure `Grimoire.GameRules` library, only from the `Decks` feature for Commander validation and from the `Playtesting` feature, and the target image build MUST restore and publish it.
- **Contracts published:** the `Decks` feature publishes the deck construction reader, including the owner's Commander deck summaries, the Commander validation contract, including its explicit-input form, and the Commander banlist reader for other features, and no other `Decks` type. A later change MAY add a published `Decks` seam through its own delta.

#### Scenario: Create the deck shape on a clean database
- **WHEN** `migrate` runs on an empty PostgreSQL 16 database
- **THEN** the deck shape step runs after the catalog shape step, creates the five tables exactly as manifest v1 describes, stamps the `decks` shape row with origin `created`, and the readiness gate opens

#### Scenario: Adopt a Phoenix-migrated deck shape
- **WHEN** `migrate` adopts a database whose deck and banlist tables were built by the reference migrations run as the non-superuser migration role
- **THEN** the step verifies them without DDL, keeps every existing row, and stamps the `decks` shape row with origin `adopted`

#### Scenario: Refuse a partial or mismatched deck table set
- **WHEN** `migrate` finds only some of the five tables, a changed delete action on a handed-off foreign key, or a missing partial unique index
- **THEN** the step refuses with the differing object class before grants, and no table, index, constraint, or shape-version row changes

#### Scenario: Refuse deck tables the migration role does not own
- **WHEN** an adoption run finds the five tables but the migration role does not own one of them
- **THEN** the preflight refuses with the object class `ownership` before the identity marker is stamped, and nothing changes

#### Scenario: Refuse deck access on a shape version mismatch
- **WHEN** the `decks` shape row is missing or names another manifest version, or the `catalog` row names another catalog manifest version
- **THEN** every deck operation answers the deck-unavailable outcome, no deck request reaches the five tables, and the application readiness result is unchanged

#### Scenario: Grant the web role an excess deck privilege
- **WHEN** a test grant gives the web role `DELETE` on `mtg_banlist_entries`, `UPDATE` on `mtg_banlist_snapshots`, or `TRUNCATE` on `deck_entries`
- **THEN** the fact check reports the violation by object class and rolls back the grants

#### Scenario: Query catalog tables from the Decks feature
- **WHEN** the architecture suite examines the `Decks` assembly types
- **THEN** it fails on any `Decks` reference to Catalog or Collection internals or persistence types, and on any other feature's reference to `Decks` internals
