## MODIFIED Requirements

### Requirement: Full Default-Cards Dataset Selection
The system SHALL use Scryfall `default_cards` bulk metadata together with Scryfall set metadata for the current live MTG catalog selection. A full selection MUST include every input row that contains a print identifier, Oracle identifier, name, set code, and collector number; a row's Oracle identifier is its top-level `oracle_id` when that is a non-empty string, and otherwise, only for a row whose `layout` is `reversible_card`, the `oracle_id` shared by every entry of its `card_faces`, when that array holds at least one entry and every entry is an object whose `oracle_id` is the same non-empty string; `full_default_cards` MUST mean all such valid rows rather than a curated gameplay subset. The system MUST apply a selected replacement atomically, normalize variation roots and featured prints before making it current, and remove provider concepts, prints, and sets absent from the replacement selection.

#### Scenario: A current live snapshot succeeds
- **WHEN** Scryfall publishes valid `default_cards` and set metadata that differ from the latest completed snapshot import
- **THEN** the system imports all valid concepts, prints, and sets in one atomic replacement and removes stale provider rows

#### Scenario: A row lacks a required catalog identity field
- **WHEN** a snapshot row lacks its print identifier, Oracle identifier, name, set code, or collector number
- **THEN** the system excludes that row from the full valid selection and continues applying the remaining valid rows

#### Scenario: A fatal snapshot error occurs
- **WHEN** source paths have resolved and decoding or normalization fails inside the transactional import
- **THEN** the replacement rolls back and leaves the previously current catalog state unchanged

#### Scenario: Source identity is unchanged
- **WHEN** a non-forced live refresh with no local card or set override has a card URI, card update timestamp, card size, set URI, set digest, and full selection matching the latest completed snapshot import
- **THEN** the system consumes that completed provenance as an equivalent selection and leaves the normalized catalog unchanged

#### Scenario: Live source preparation fails before transactional import
- **WHEN** live metadata retrieval, bulk download, or cache preparation fails before transactional source processing begins
- **THEN** catalog replacement does not begin and no new catalog rows become current

#### Scenario: A cached bulk artifact already exists
- **WHEN** the cache path derived from the Scryfall download URI already exists
- **THEN** the system reuses that file without independently validating its size or digest, so the available upstream metadata does not prove that the cached bytes match the publication

#### Scenario: A local card snapshot omits set metadata
- **WHEN** an operator imports a card snapshot file without supplying a corresponding set snapshot
- **THEN** the system pairs the supplied cards with the committed set seed and MUST NOT treat that hybrid as card and set metadata fetched together from the current live source

#### Scenario: A reversible print carries its Oracle identifier on its faces
- **WHEN** a row with layout `reversible_card` has no top-level `oracle_id` and every entry of its `card_faces` carries the same `oracle_id`
- **THEN** the row is valid and is stored as a print of that Oracle concept, with the provider's name, its face names without repeats, its first face's image, and its whole payload, and seed regeneration keeps it

#### Scenario: A reversible print's faces disagree on their Oracle identifier
- **WHEN** a row with layout `reversible_card` has no top-level `oracle_id` and its `card_faces` entries carry different `oracle_id` values, or one carries none
- **THEN** the row lacks its Oracle identifier and is excluded and counted as `missing oracle_id`, as any other row without one


### Requirement: Catalog Ingestion
The system SHALL run every catalog import (a live snapshot, a local snapshot file, and the committed seed) through one ingestion path that applies the selection, normalization, provenance, skip, audit, and replacement rules of this capability. The import MUST work in three phases:

- **Prepare, outside the import transaction.** The import resolves its source first:
  - for live work, it fetches the `default_cards` bulk metadata and `/sets`, then downloads the bulk file into the configured cache through a `.part` file that is renamed when complete, and reuses an existing cache file without validating it;
  - for a local snapshot, it uses the confined server-local file, paired with the committed set seed and that seed's manifest provenance when no sets file is given;
  - for a seed, it uses the committed seed bundle.

  It then applies the unchanged-source rule, which records a `skipped` audit, and the seed no-op rules, which return a no-op without an audit. Otherwise it records a `started` audit. A failure in this phase MUST NOT begin replacement and MUST leave that `started` audit unfinished.
- **Load sets.** After the `started` audit and before streaming, the import parses the set source and resolves each set's name, type, parent, icon, standard release root, and standard-family membership in memory, with the standard-family derivation and cycle protection. A failure to parse the set source MUST mark the audit `failed`.
- **Stream once.** The import reads the card source a single time, decompressing a gzipped file as it streams and decoding one card element at a time. For each element it applies the validity rule, counting invalid rows into the skip summary in its fixed wording and order; normalizes the print by the Scryfall-Current Normalized Source Boundary rules, using the resolved sets; binary-copies the print, raw payload included, into a session-scoped staging table; and keeps a compact per-print record. The compact record holds only the print and Oracle identifiers, the variation flag and parent, the display sort-key inputs (standard-family membership, release date, standard release root, set code, and collector number), and the special-print inputs (layout, set type, and set name). Memory MUST be bounded by those compact records and MUST NOT grow with payload size. Duplicate print identifiers in one source MUST be deduplicated in staging, keeping the last occurrence, and each MUST count once toward the print count and the per-Oracle counts. A failure while streaming MUST mark the audit `failed` with a bounded error summary and discard the staged rows.
- **Finalize, inside one transaction that holds the catalog write lock.** In order, the import:
  - re-evaluates the seed no-op and unchanged-source rules against the locked catalog and, when one now applies, replaces nothing: an unchanged-source skip converts the `started` audit to `skipped` with `finished_at` set and its set, Oracle, print, standard-family print, and card counts all 0, `skipped_count` 0, and `warning_summary` null, and a seed no-op deletes its own `started` audit in the same transaction, so no audit remains;
  - upserts the resolved sets;
  - normalizes variation roots, including parents outside this import and cycles, choosing the smallest print identifier, in UUID order, as the root of a cycle;
  - chooses each Oracle concept's featured print: it builds the concept's variation families, takes each family's base print (its first non-variation print), orders the base prints by the display sort key built from the compact record's sort-key inputs, using the current UTC date from the application clock, and takes the first. A print counts as special in this pick exactly when its set type is `memorabilia` or `art_series`, its layout is `art_series`, `token`, or `reversible_card`, or its set name contains "art series" in any letter case;
  - takes each Oracle concept's name, face names, search text, and payload from its featured print's staged row;
  - upserts Oracle concepts and then prints as set-based statements;
  - deletes the provider prints, Oracle concepts, and sets absent from the replacement;
  - completes the audit and, when the import runs as a job, the job.

  Any exception MUST roll back the whole transaction. A separate statement then marks the audit `failed` with a bounded error summary.

String parts of the display and seed sort keys MUST compare in ordinal UTF-8 byte order.

The import also follows these rules:

- **Catalog write lock.** Catalog import, seed bootstrap, and pricing refresh MUST each hold one PostgreSQL advisory lock, keyed by a fixed 64-bit constant named in code (`CatalogWriteLock.Key`), while they write. A second writer waits for the lock instead of running alongside the first.
- **Set digest.** The set digest MUST be the SHA-256 of the fetched `/sets` response bytes, or of the local sets file bytes, rather than of a re-encoding of the parsed rows.
- **Missing source timestamp.** A null source update timestamp MUST never match in the unchanged-source comparison, so the import proceeds instead of failing.
- **Server-local files.** A server-local card or set file MUST be a regular file inside the configured import directory, as the operations and public API requirements specify. When no import directory is configured, every server-local file MUST be refused.
- **Bounded error summary.** The audit's error summary MUST be bounded.
- **Duplicate print identifiers** are deduplicated, keeping the last occurrence and counting once, rather than failing a batch.
- **Variation cycles** resolve deterministically to the smallest print identifier in UUID order.
- **Seed no-op under the lock.** A seed no-op found only after the write lock is acquired deletes the import's own `started` audit, so the outcome still records no audit.
- **Scryfall bulk format.** Scryfall's bulk metadata may omit `download_uri` and `size`. The application MUST read a bulk row's download URI and size as a pair: `download_uri` with `size` when `download_uri` is a present (non-blank) string, otherwise `jsonl_download_uri` with `compressed_size` when that URI is a present string, and otherwise `download_uri` with `size`, so a row with neither reports those fields missing. Imports, pricing refresh, refresh signals, and seed regeneration all read the pair this way, and seed regeneration maps a local `default-cards-<stamp>.jsonl[.gz]` file name to its `.jsonl.gz` Scryfall URI. A card file whose name ends in `.jsonl` or `.jsonl.gz` MUST be read as JSON Lines, where every top-level value MUST be a JSON object; a card file with any other name stays a single JSON array. A JSON Lines file with no values, a top-level value that is not an object, and a gzipped card file, read as a single gzip member, whose decompressed length does not match its gzip trailer MUST each fail the import as a card-source decode failure.

The import SHALL also have the unvalidated cache reuse, the unfinished `started` audit after a preparation failure, the whole-import rollback when a set row lacks its identifier, and the second-precision provenance comparison.

#### Scenario: Pricing refresh starts while an import is finalizing
- **WHEN** a pricing refresh starts while a catalog import holds the catalog write lock
- **THEN** the pricing refresh waits for the lock and does not update print rows until the import transaction has committed or rolled back

#### Scenario: A fatal error occurs during finalization
- **WHEN** an exception is raised after the `started` audit is recorded and while the replacement transaction is open
- **THEN** the whole replacement rolls back, the previously current catalog stays unchanged, and the audit is marked `failed` with a bounded error summary

#### Scenario: The card source fails to decode while streaming
- **WHEN** the import meets a fatal decode error partway through streaming a card source after recording the `started` audit
- **THEN** the audit is marked `failed` with a bounded error summary, the staged rows are discarded, and the current catalog is unchanged

#### Scenario: A bootstrap and a snapshot race for the write lock
- **WHEN** a seed bootstrap has recorded its `started` audit and acquires the catalog write lock only after a snapshot import has committed
- **THEN** the bootstrap re-evaluates its no-op rules under the lock, finds a completed `full_default_cards` snapshot, deletes its own `started` audit in the same transaction, replaces nothing, and leaves no audit row for the bootstrap

#### Scenario: An unchanged source is found under the write lock
- **WHEN** an unforced snapshot import has recorded its `started` audit and, under the write lock, finds that an import of the same source has completed meanwhile
- **THEN** its audit becomes `skipped` with `finished_at` set, every count including `skipped_count` 0, and `warning_summary` null, and the catalog is unchanged

#### Scenario: A token print with Oracle text is special in the featured pick
- **WHEN** an Oracle concept's base prints include a `token`-layout print with Oracle text that would otherwise sort first by the display sort key
- **THEN** that print counts as special in the featured pick, and a non-special base print is featured instead

#### Scenario: A reversible print is special in the featured pick
- **WHEN** an Oracle concept's base prints include a `reversible_card`-layout print that would otherwise sort first by the display sort key, and a non-special print
- **THEN** that reversible print counts as special in the featured pick, the non-special print is featured, and the Oracle row's name, face names, search text, and payload come from it

#### Scenario: A featured print is chosen from variation families
- **WHEN** an Oracle concept's prints include a variation whose base print sorts first by the display sort key, and a variation whose parent lies outside the import
- **THEN** the featured print is the first base print by the display sort key, and the Oracle row's name, face names, search text, and payload come from it

#### Scenario: The latest completed snapshot has no source timestamp
- **WHEN** an unforced live refresh compares its source with a latest completed snapshot whose source update timestamp is null
- **THEN** the comparison does not match and the import proceeds instead of failing

#### Scenario: Scryfall sends only the JSON Lines bulk file
- **WHEN** the `default_cards` bulk metadata carries `jsonl_download_uri` and `compressed_size` but no `download_uri`
- **THEN** a live snapshot downloads the gzipped JSON Lines file into the cache, streams one card per line, and records that URI and `compressed_size` as the audit's download URI and size

#### Scenario: A JSON Lines card file is empty, cut short, or holds a non-object
- **WHEN** a card file named `.jsonl` or `.jsonl.gz` holds no values, holds a top-level value that is not a JSON object, or is a gzip file cut short of its trailer
- **THEN** the import fails as a card-source decode failure and replaces nothing

#### Scenario: The import records a set digest
- **WHEN** the application fetches `/sets` for a snapshot import
- **THEN** the audit's set digest is the SHA-256 of the response bytes exactly as fetched

#### Scenario: A full live snapshot is imported under a memory limit
- **WHEN** a worker limited to 2 CPUs and 2 GiB of memory imports the full live `default_cards` dataset
- **THEN** the import completes without exhausting memory, because card payloads are streamed to staging rather than held in memory
