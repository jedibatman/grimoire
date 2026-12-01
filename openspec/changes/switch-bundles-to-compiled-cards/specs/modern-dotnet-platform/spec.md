## MODIFIED Requirements

### Requirement: Pure Game Rules Library
The application SHALL host its MTG rules kernel in one pure class library, `Grimoire.GameRules`, beside the single ASP.NET Core composition root. The library is the only backend project that is not the composition root, and it SHALL NOT be a feature, a feature module, or an independently deployed service.

- **References:** the library MUST have no package or project references, MUST reference only assemblies of the shared .NET framework, and MUST use only allowlisted framework types and members. It therefore cannot reference ASP.NET Core, EF Core, Npgsql, `Microsoft.Extensions.*`, or `Grimoire.Server`.
- **Ambient state:** it MUST NOT read a clock, a random source, the environment, the file system, or the network. It MUST NOT convert to or from local time. It MUST NOT hold mutable static state, and a static array counts as mutable.
- **Culture:** it MUST NOT use the current culture. Culture-sensitive comparison, formatting, and case-mapping calls SHALL fail the build, and no library source, project setting, or applicable analyzer configuration MAY suppress or lower those rules. Numbers SHALL be formatted only with the invariant culture, and case-insensitive regular expressions SHALL NOT be used.
- **Ordering:** no hash code SHALL decide an order or an output. The library MUST NOT use a hash-ordered collection (a hashed dictionary or set, whether immutable, frozen, concurrent, or mutable), because such collections enumerate in an order that varies by process. Every keyed collection SHALL be a sorted collection with ordinal string comparison. Ordinal comparison through the framework's ordinal comparer SHALL be the only string ordering. Every sort SHALL be stable and SHALL name its comparer; unstable sorts, and sorts or minimums or maximums that fall back to a default comparer for strings or generic keys, are forbidden.
- **Vocabulary:** the identifiers and comments of the library's and its tests' sources SHALL NOT name an earlier implementation, its languages or runtimes, or migration-only vocabulary. String literals and test data are exempt, so card and format names stay usable.
- **Public surface:** its public types and members SHALL be pinned by a checked-in surface list, so that every change to them is reviewed.
- **Consumers:** only the `Catalog`, `Decks`, and `Playtesting` features MAY reference the library, through its public surface. `Catalog` MAY use only the library's read surface: the support manifest model (`SupportManifest` and `SupportManifestParse`), to read, parse, and hold the committed support manifest, excluding `SupportManifest.Assess` and `SupportManifest.FromRows`; the `CatalogCardFacts` and `CatalogCardFace` records, which it MAY construct; `CapabilityBundle.Decide` and its `CardSupportDecision`, to show one card's support exactly as a bundle would grant it; the published reason sets `CapabilityUnsupportedReasons.All`, `SupportTierReasons.All`, and `CompilationReasons.All`; and, read-only, the public types reachable from those members' signatures, such as `SupportAssessment` and `CardCapability` with its records. `Catalog` MUST NOT assess, compile, or grant a card except by calling `CapabilityBundle.Decide`, MUST NOT build a capability bundle, and MUST NOT construct a reachable type. The reference rule SHALL inspect method bodies, including asynchronous methods and top-level statements, as well as signatures.
- **Enforcement:** architecture tests SHALL enforce each rule. The scans SHALL read every metadata table that can name a type or member, include compiler-generated code, and fall back to source scans where compiled metadata cannot show a rule. Each scan SHALL be proven against probe types or files that it must report exactly.

#### Scenario: The library references a forbidden assembly
- **WHEN** the architecture tests find a package or project reference in the library project, a referenced assembly outside the shared framework, or a referenced type or member outside the allowlist
- **THEN** the tests fail and name the reference

#### Scenario: The library calls an ambient source
- **WHEN** the IL scan finds a member reference to a clock, local-time conversion, random source, environment, file, network, thread, current-culture, or hash-code API
- **THEN** the tests fail and name the calling type and member

#### Scenario: The library uses a hash-ordered collection or a non-ordinal string order
- **WHEN** the scans find any of these:
  - a reference to a hashed dictionary or set type;
  - a sorted collection created without the library's ordinal comparer;
  - an unstable sort;
  - a comparer-less sort, minimum, maximum, or binary search over strings or generic keys;
  - a string comparison other than the ordinal comparer;
  - a case-insensitive regular expression.
- **THEN** the tests fail and name the calling type and member or the source file

#### Scenario: A build setting weakens the analyzers
- **WHEN** the library project, a library source file, or an analyzer configuration file that applies to the library suppresses a warning, stops treating warnings as errors, overrides the analysis level or mode, lowers a diagnostic's severity, or sets a code-quality option
- **THEN** the tests fail and name the file and setting

#### Scenario: Sources use replaced-technology vocabulary
- **WHEN** the vocabulary scan finds a banned word in an identifier or comment of a library or library-test source file
- **THEN** the tests fail and name the file, line, and word

#### Scenario: The public surface changes
- **WHEN** a public type or member of the library is added, removed, or changed without updating the checked-in surface list
- **THEN** the surface test fails until the list is updated in a reviewed change

#### Scenario: Another feature references the library
- **WHEN** a feature other than `Catalog`, `Decks`, or `Playtesting` references a type from `Grimoire.GameRules`, in a signature, a method body, or an asynchronous method
- **THEN** the architecture tests fail

#### Scenario: A scan misses a probe
- **WHEN** a purity, vocabulary, or reference-boundary scan runs over its probes
- **THEN** it reports exactly the violations the probes contain, or the tests fail

#### Scenario: Catalog reads the support manifest through the library
- **WHEN** the architecture suite examines the `Catalog` feature's references to `Grimoire.GameRules`
- **THEN** it passes for the read surface, including construction of the card facts and face records and member reads of the types reachable from the read surface's signatures, and fails on a call to `SupportManifest.Assess`, on construction of a reachable type such as `CardCapability`, and on any other library type or member

### Requirement: Decks Feature Owns Deck Persistence
The application backend SHALL implement decks in one `Decks` feature that owns `DecksDbContext`, which maps `decks`, `deck_entries`, `deck_commanders`, `mtg_banlist_snapshots`, and `mtg_banlist_entries` in `public` on the platform connection and excludes them from EF Core migrations and `EnsureCreated`. In the migration mode the context MUST use the migration-role connection, and in every other mode that resolves it, the web role. Application code MAY read the five tables, write the three deck tables, and insert into the two banlist tables, the last only through the `Playtesting` feature's banlist writer, only while the database marker matches the current server identity and database, the `decks` row of `grimoire_platform.shape_versions` names version 1, and the `catalog` row names the catalog manifest version the running code expects.

- **Deck shape manifest v1:** one checked-in exact manifest (`DeckShape.v1.json`) MUST describe each of the five tables' columns, types, nullability, defaults, primary key, declared foreign keys with their delete actions, checks, and indexes, including the partial unique indexes on `deck_entries`. The manifest has no optional element. Its declared foreign keys MUST be `decks.user_id` to `users` cascading; `deck_entries.deck_id` and `deck_commanders.deck_id` to `decks` cascading; `deck_entries.oracle_card_id` and `deck_commanders.oracle_card_id` to `catalog_oracle_cards` cascading; `deck_entries.catalog_print_id` and `deck_commanders.catalog_print_id` to `catalog_prints` setting null; `mtg_banlist_entries.banlist_snapshot_id` to `mtg_banlist_snapshots` cascading; and `mtg_banlist_entries.oracle_card_id` to `catalog_oracle_cards` setting null.
- **Create and verify:** a deck shape step MUST run in `migrate` under the existing advisory lock at order `DeckShape = 800`, after the catalog and collection shape steps and before grants. On a database with none of the five tables it MUST create the version 1 shape; when all five exist it MUST verify version 1 exactly. It MUST record a `decks` row naming version 1 in the shape-version table. A partial table set or a mismatch MUST be refused with the differing object class, and the refusal MUST change nothing. The step never alters a shape it finds.
- **Preflight:** the step's read-only preflight MUST run with the other preflights, before any step writes. When any of the five tables exists, it MUST require the migration role to own all five. It MUST also require the migration role to own, or hold `REFERENCES` on, `users`, `catalog_oracle_cards`, and `catalog_prints`. Either failure MUST refuse with the object class `ownership`.
- **Grants and facts:** the five tables MUST be registered as owned tables. The migration role MUST grant the web role `SELECT`, `INSERT`, `UPDATE`, and `DELETE` on `decks`, `deck_entries`, and `deck_commanders`, and only `SELECT` on `mtg_banlist_snapshots` and `mtg_banlist_entries`. The post-grant fact check MUST prove those privileges and MUST fail on `UPDATE` or `DELETE` on either banlist table and on `TRUNCATE`, `REFERENCES`, or `TRIGGER` on any of the five. While no Commander playtesting rules shape step is registered, it MUST also fail on `INSERT` on either banlist table. It MUST detect that rules shape step as a registered migration step whose order is `MigrationStepOrder.RulesShape`, from the registered step orders that the migration runner passes to it, without referencing `Playtesting` types. From that registration onward it MUST require exactly that step's one grant list of four entries, `SELECT` and `INSERT` on `mtg_rulesets`, `SELECT` and `INSERT` on `mtg_rule_entries`, `INSERT` on `mtg_banlist_snapshots`, and `INSERT` on `mtg_banlist_entries`, and still fail on every other privilege named here. That step, not the `Decks` feature, grants the banlist `INSERT`.
- **Feature-local availability:** when the marker or either shape row does not match, every deck browser operation and published deck contract MUST answer a deck-unavailable outcome without touching the five tables, and the deck shape MUST NOT be an input to the application readiness gate, as for the Catalog and Collection features. Catalog import readiness MUST NOT gate deck reads or construction.
- **Contracts consumed:** the `Decks` feature MUST reach other features only through published contracts: the Accounts current-user contract and policy names; the Catalog readiness contract and two Catalog contracts published for it, one for exact import resolution, including ordered `FOR KEY SHARE` locks on the caller's transaction, and one for deck card facts and display prints whose facts mirror the `Grimoire.GameRules` `CatalogCardFacts` record member for member, and the Catalog support manifest contract, which holds the process's parsed support manifest; and the Collection owned-copy count contract. The `Catalog` feature MAY reference `Grimoire.GameRules` only for the read surface "Pure Game Rules Library" allows it, and its deck card facts contract MUST stay free of library types; the `Decks` feature maps the Catalog facts onto the library record. Architecture tests MUST fail on a `Decks` reference to another feature's internals or persistence, on any other feature's reference to `Decks` internals, and on a `Decks` query of catalog or collection tables.
- **Rules library:** `Grimoire.Server` MUST reference the pure `Grimoire.GameRules` library for Commander validation, and the image build MUST restore and publish it.
- **Contracts published:** the `Decks` feature SHALL publish, for other features, the deck construction reader with the caller's Commander deck summaries, the Commander validation contract with its default and explicit-input forms, the Commander banlist reader, and the card capability support contract, which builds a capability bundle from card facts and a build time, and returns each card's support decision with its tier, both through the rules library's compiled grants, and no other `Decks` type. These are the contracts the Commander playtester consumes.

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

### Requirement: Playtesting Feature Owns Sessions And Rules Persistence
The application backend SHALL implement Commander playtesting in one `Playtesting` feature that owns the in-process session store, the ruleset tables, the banlist writer, the `rules-ingest`, `banlist-ingest`, and `playtest-coverage` runtime modes, and the playtest `/app-api` operations. It MUST own `PlaytestingDbContext`, which maps `mtg_rulesets` and `mtg_rule_entries` in `public`, and a write mapping of `mtg_banlist_snapshots` and `mtg_banlist_entries`, on the platform connection, excluded from EF Core migrations and `EnsureCreated`. In the migration mode the context MUST use the migration-role connection, and in every other mode that resolves it, the web role. Ruleset reads and writes MUST require the database marker to match the current server identity and database and the `rules` row of `grimoire_platform.shape_versions` to name version 1. Banlist writes MUST also require the `decks` row to name the deck manifest version, because the deck shape step creates or verifies the banlist tables, and the `catalog` row to name the catalog manifest version the running code expects, because banlist entries reference catalog Oracle cards and resolution reads catalog names; a missing or mismatched row MUST refuse before any read or write.

- **Rules shape manifest v1:** one checked-in exact manifest (`RulesShape.v1.json`) MUST describe both ruleset tables' columns, types, nullability, defaults, primary keys, the `mtg_rule_entries.ruleset_id` foreign key to `mtg_rulesets` cascading, checks, and indexes, including the unique `(source_sha256, parser_version)` index on `mtg_rulesets` and the unique `(ruleset_id, number)` index on `mtg_rule_entries`. The manifest has no optional element. The banlist tables stay in the deck shape manifest.
- **Create and verify:** a rules shape step MUST run in `migrate` under the existing advisory lock at order `RulesShape = 900`, after the deck shape step at 800, and before grants. On a database with neither table it MUST create the version 1 shape; when both exist it MUST verify version 1 exactly. It MUST record a `rules` row naming version 1 in the shape-version table. A partial table set or a mismatch MUST be refused with the differing object class, and the refusal MUST change nothing. The step never alters a shape it finds.
- **Preflight:** the step's read-only preflight MUST run with the other preflights, before any step writes, and when either table exists MUST require the migration role to own both, refusing otherwise with the object class `ownership`.
- **Grants and facts:** both tables MUST be registered as owned tables. The rules shape step's grant list MUST be the only source of the web role's ruleset and banlist write privileges, and MUST contain exactly four entries: `SELECT` and `INSERT` on `mtg_rulesets`, `SELECT` and `INSERT` on `mtg_rule_entries`, `INSERT` on `mtg_banlist_snapshots`, and `INSERT` on `mtg_banlist_entries`. The fact check MUST fail on `UPDATE`, `DELETE`, `TRUNCATE`, `REFERENCES`, or `TRIGGER` on any of the four tables, and the deck shape step's fact check MUST require exactly these entries once this step is registered.
- **Feature-local availability:** when the marker or the `rules` row does not match, every playtest operation MUST answer `503` `playtest-unavailable` with `playtestState` of `absent` or `incompatible`, without touching the ruleset tables, and the rules shape MUST NOT be an input to the application readiness gate.
- **Contracts consumed:** the feature MUST reach other features only through published contracts: the Accounts current-user contract and policy names; the Catalog readiness contract, the deck card facts contract, a Commander-legal card facts contract, and an exact Oracle-name lookup; and the Decks construction reader, Commander validation contract, banlist reader, and card capability support contract, through which it builds every capability bundle. It MUST map the Catalog facts onto the rules library's `CatalogCardFacts` itself, and a test MUST prove its mapping equals the `Decks` mapping for the fixture catalog. Architecture tests MUST fail on a `Playtesting` reference to another feature's internals or persistence, on any other feature's reference to `Playtesting` internals, and on a `Playtesting` query of a deck, collection, or catalog table. The one exception to "a feature context maps only its own tables" MUST be exact: `PlaytestingDbContext` and `DecksDbContext` both map `mtg_banlist_snapshots` and `mtg_banlist_entries`, `DecksDbContext` owning their shape and reads, and `PlaytestingDbContext` only adding rows inside its banlist writer; any `Playtesting` LINQ query, raw SQL, find, update, or remove against those two entity types MUST fail the suite.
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
