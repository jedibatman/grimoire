## MODIFIED Requirements

### Requirement: Commander Banlist Read Access
The `Decks` feature SHALL read the `mtg_banlist_snapshots` and `mtg_banlist_entries` tables through a reader that selects the latest completed snapshot for a format, preferring the latest effective date over an undated snapshot and ordering undated snapshots by second-truncated ingestion time, and Commander validation SHALL use that reader. The `Decks` feature SHALL publish that reader as an in-process contract that returns the snapshot (identifier, format, source kind, source URI, source version, source SHA-256, effective date, status, ingestion time, entry count, and unresolved entry count) with its entries (Oracle card identifier, source name, normalized name, restriction kind, condition text, category, resolution status, and resolution notes) ordered by normalized name and then source name. The web role MUST hold only `SELECT` on both tables, granted by the deck shape step, until the Commander playtesting rules shape step at order 900 is registered; from that step onward the web role MUST hold exactly `SELECT` and `INSERT` on both, the `INSERT` granted by that rules shape step in its own grant list for its banlist writer, never by the `Decks` feature, and no code MAY update or delete a banlist row. The `Decks` feature MUST NOT write either table and MUST NOT provide a banlist ingestion service, browser operation, public API operation, or command-line seam; banlist writing and ingestion belong to the `Playtesting` feature's `banlist-ingest` runtime mode, the only runtime mode that inserts into either table, and no browser or public API operation ingests or lists banlist snapshots.

#### Scenario: Select the latest snapshot
- **WHEN** completed dated and undated Commander snapshots exist
- **THEN** the reader prefers the latest effective date, then the latest second-truncated ingestion time, as "Versioned Rules And Banlist Provenance Without Verbatim Redistribution" specifies

#### Scenario: Read the published banlist contract
- **WHEN** another feature reads the latest Commander snapshot through the published reader
- **THEN** it receives the snapshot's listed fields and its entries in normalized-name then source-name order, and nothing is written

#### Scenario: Validate without a banlist snapshot
- **WHEN** no completed Commander banlist snapshot exists
- **THEN** Commander validation records the banlist-snapshot warning and the reader writes nothing

#### Scenario: Attempt a banlist write as the web role
- **WHEN** application code running as the web role inserts, updates, or deletes a banlist snapshot or entry before the playtesting rules shape step is registered, or updates or deletes one after it
- **THEN** PostgreSQL refuses the statement for lack of privilege and no banlist row changes

#### Scenario: Reach the banlist from outside the process
- **WHEN** the route table, the public document, and the runtime modes are examined
- **THEN** no operation or mode of the `Decks` feature ingests or lists banlist snapshots, and `banlist-ingest` is the only runtime mode that inserts them
