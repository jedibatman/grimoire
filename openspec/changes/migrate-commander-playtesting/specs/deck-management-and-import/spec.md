## MODIFIED Requirements

### Requirement: Target Commander Banlist Read Access
On the target application, the `Decks` feature SHALL read the `mtg_banlist_snapshots` and `mtg_banlist_entries` tables through a reader that selects the latest completed snapshot for a format with the baseline ordering, and Commander validation SHALL use that reader. The `Decks` feature SHALL publish that reader as an in-process contract that returns the snapshot (identifier, format, source kind, source URI, source version, source SHA-256, effective date, status, ingestion time, entry count, and unresolved entry count) with its entries (Oracle card identifier, source name, normalized name, restriction kind, condition text, category, resolution status, and resolution notes) ordered by normalized name and then source name, as the reference lists them. The target web role MUST hold exactly `SELECT` and `INSERT` on both tables: the deck shape step grants the `SELECT`, and the `Playtesting` rules shape step grants the `INSERT` in its own grant list, for its `banlist-ingest` command. No code MAY update or delete a banlist row. The `Decks` feature MUST NOT write either table and MUST NOT provide a banlist ingestion service, browser operation, public API operation, or command-line seam. Banlist ingestion is the `Playtesting` feature's `banlist-ingest` runtime mode, and no browser or public API operation ingests or lists banlist snapshots.

#### Scenario: Select the latest snapshot
- **WHEN** completed dated and undated Commander snapshots exist
- **THEN** the reader prefers the latest effective date, then the latest second-truncated ingestion time, as the baseline specifies

#### Scenario: Read the published banlist contract
- **WHEN** another target feature reads the latest Commander snapshot through the published reader
- **THEN** it receives the snapshot's listed fields and its entries in normalized-name then source-name order, and nothing is written

#### Scenario: Validate without a banlist snapshot
- **WHEN** no completed Commander banlist snapshot exists
- **THEN** Commander validation records the baseline banlist-snapshot warning and the reader writes nothing

#### Scenario: Attempt a banlist change as the web role
- **WHEN** target code running as the web role updates, deletes, or truncates a banlist snapshot or entry
- **THEN** PostgreSQL refuses the statement for lack of privilege and no banlist row changes

#### Scenario: Reach the banlist from outside the target process
- **WHEN** the route table, the public document, and the runtime modes are examined
- **THEN** no browser or public operation ingests or lists banlist snapshots, and `banlist-ingest` is the only mode that writes them
