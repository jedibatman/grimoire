## ADDED Requirements

### Requirement: Decks Feature Owns Deck Persistence
The application backend SHALL implement decks in one `Decks` feature that owns `DecksDbContext`, which maps `decks`, `deck_entries`, `deck_commanders`, `mtg_banlist_snapshots`, and `mtg_banlist_entries` in `public` on the platform connection and excludes them from EF Core migrations and `EnsureCreated`. In the migration mode the context MUST use the migration-role connection, and in every other mode that resolves it, the web role. Application code MAY read the five tables, and write the three deck tables, only while the database marker matches the current server identity and database, the `decks` row of `grimoire_platform.shape_versions` names version 1, and the `catalog` row names the catalog manifest version the running code expects.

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
