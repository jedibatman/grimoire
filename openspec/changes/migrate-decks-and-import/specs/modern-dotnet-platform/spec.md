## ADDED Requirements

### Requirement: Decks Feature Owns Deck Persistence
The target backend SHALL implement decks in one `Decks` feature that owns `DecksDbContext`, which maps `decks`, `deck_entries`, `deck_commanders`, `mtg_banlist_snapshots`, and `mtg_banlist_entries` in `public` on the target platform connection and excludes them from EF Core migrations and `EnsureCreated`. In the migration mode the context MUST use the migration-role connection, and in every other mode that resolves it, the web role. Target code MAY read the five tables, and write the three deck tables, only while the target-database marker matches the current server identity and database, the `decks` row of `grimoire_platform.target_shape_versions` names the current deck manifest version, and the `catalog` row names the catalog manifest version the running code expects.

- **Deck shape manifest v1:** one checked-in exact manifest (`DeckShape.v1.json`) MUST describe each of the five tables' columns, types, nullability, defaults, primary key, declared foreign keys with their delete actions, checks, and indexes, including the partial unique indexes on `deck_entries`, exactly as the reference migrations define them, with no target additions. Its declared foreign keys MUST be `decks.user_id` to `users` cascading; `deck_entries.deck_id` and `deck_commanders.deck_id` to `decks` cascading; `deck_entries.oracle_card_id` and `deck_commanders.oracle_card_id` to `catalog_oracle_cards` cascading; `deck_entries.catalog_print_id` and `deck_commanders.catalog_print_id` to `catalog_prints` setting null; `mtg_banlist_entries.banlist_snapshot_id` to `mtg_banlist_snapshots` cascading; and `mtg_banlist_entries.oracle_card_id` to `catalog_oracle_cards` setting null.
- **Create and verify:** a deck shape step MUST run in `migrate` under the existing advisory lock at order `DeckShape = 800`, after the identity steps and the catalog shape step and before grants. On a database with none of the five tables it MUST create the v1 shape and stamp origin `created`, whether the database is created or adopted. Otherwise it MUST verify v1 exactly and, on a database stamped `adopted` whose five tables match, stamp origin `adopted`. A partial table set or a mismatch MUST be refused with the differing object class, and the refusal MUST change nothing.
- **Preflight:** the step's read-only preflight MUST run with the other preflights. When any of the five tables exists, it MUST require the migration role to own all five. It MUST also require the migration role to own, or hold `REFERENCES` on, `users`, `catalog_oracle_cards`, and `catalog_prints`. Either failure MUST refuse with the object class `ownership`. On an adoption run, every deck refusal MUST happen in preflight, before the identity step stamps the marker. A later deck shape change MUST ship as the next manifest version with a versioned upgrade step in `migrate`.
- **Grants and facts:** the migration role MUST grant the web role `SELECT`, `INSERT`, `UPDATE`, and `DELETE` on `decks`, `deck_entries`, and `deck_commanders`, and only `SELECT` on `mtg_banlist_snapshots` and `mtg_banlist_entries`. The post-grant fact check MUST prove those privileges and MUST fail on `UPDATE` or `DELETE` on either banlist table and on `TRUNCATE`, `REFERENCES`, or `TRIGGER` on any of the five. While no `Playtesting` rules shape step is registered, it MUST also fail on `INSERT` on either banlist table and on any privilege on `mtg_rulesets` or `mtg_rule_entries`, which stay unadopted. It MUST detect the `migrate-commander-playtesting` rules shape step as a registered migration step whose order is `TargetMigrationStepOrder.RulesShape`, without referencing `Playtesting` types. From that registration onward it MUST require exactly that step's one grant list of four entries, `SELECT` and `INSERT` on `mtg_rulesets`, `SELECT` and `INSERT` on `mtg_rule_entries`, `INSERT` on `mtg_banlist_snapshots`, and `INSERT` on `mtg_banlist_entries`, and still fail on every other privilege named here. That step, not the `Decks` feature, grants the banlist `INSERT`.
- **Feature-local availability:** when the marker or either shape row does not match, every deck browser operation and published deck contract MUST answer a deck-unavailable outcome without touching the five tables, and the deck shape MUST NOT be an input to the application readiness gate, as for the Catalog and collection features. Catalog import readiness MUST NOT gate deck reads or construction.
- **Contracts consumed:** the `Decks` feature MUST reach other features only through published contracts: the Accounts current-user contract and policy names; the Catalog readiness contract and two Catalog contracts published for it, one for exact import resolution, including ordered `FOR KEY SHARE` locks on the caller's transaction, and one for deck card facts and display prints whose facts mirror the rules kernel's `CatalogCardFacts` record member for member; and a Collection owned-copy count contract. The `Catalog` feature MUST NOT reference `Grimoire.GameRules`; the `Decks` feature maps the Catalog facts onto the library record. Architecture tests MUST fail on a `Decks` reference to another feature's internals or persistence, on any other feature's reference to `Decks` internals, and on a `Decks` query of catalog or collection tables.
- **Rules kernel:** `Grimoire.Server` MUST reference the pure `Grimoire.GameRules` library for Commander validation, only from the `Decks` feature in this change, and the target image build MUST restore and publish it.
- **Contracts published:** this change publishes, for other features, the deck construction reader with the caller's Commander deck summaries, the Commander validation contract with its default and explicit-input forms, and the Commander banlist reader, and no other `Decks` type. These are the contracts the `migrate-commander-playtesting` handoff names. A later change MAY add a published `Decks` seam through its own delta.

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
- **WHEN** a test grant gives the web role `INSERT` or `DELETE` on `mtg_banlist_entries`, `UPDATE` on `mtg_banlist_snapshots`, `TRUNCATE` on `deck_entries`, or any privilege on `mtg_rulesets`, with no `Playtesting` rules shape step registered
- **THEN** the fact check reports the violation by object class and rolls back the grants

#### Scenario: Register the playtesting rules shape step
- **WHEN** a migration step at order `TargetMigrationStepOrder.RulesShape` is registered with its four-entry grant list, and a test grant then adds `UPDATE` on `mtg_rule_entries` or `DELETE` on `mtg_banlist_entries`
- **THEN** the check passes with exactly `SELECT` and `INSERT` on both ruleset tables and `INSERT` on both banlist tables, and fails on the extra privilege by object class

#### Scenario: Register the rules shape step with an incomplete grant list
- **WHEN** a migration step at order `TargetMigrationStepOrder.RulesShape` is registered but the web role lacks `INSERT` on `mtg_banlist_entries` or `SELECT` on `mtg_rulesets`
- **THEN** the fact check reports the missing privilege by object class and rolls back the grants

#### Scenario: Query catalog tables from the Decks feature
- **WHEN** the architecture suite examines the `Decks` assembly types
- **THEN** it fails on any `Decks` reference to Catalog or Collection internals or persistence types, and on any other feature's reference to `Decks` internals
