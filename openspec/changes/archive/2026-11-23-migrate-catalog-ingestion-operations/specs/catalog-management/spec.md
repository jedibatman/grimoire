## ADDED Requirements

### Requirement: Target Catalog Ingestion
On the target application, the system SHALL run every catalog import (a live snapshot, a local snapshot file, and the committed seed) through one ingestion path that keeps the selection, normalization, provenance, skip, audit, and replacement rules of the reference import. The import MUST work in three phases:

- **Prepare, outside the import transaction.** The import resolves its source first:
  - for live work, it fetches the `default_cards` bulk metadata and `/sets`, then downloads the bulk file into the configured cache through a `.part` file that is renamed when complete, and reuses an existing cache file without validating it;
  - for a local snapshot, it uses the confined server-local file, paired with the committed set seed and that seed's manifest provenance when no sets file is given;
  - for a seed, it uses the committed seed bundle.

  It then applies the unchanged-source rule, which records a `skipped` audit, and the seed no-op rules, which return a no-op without an audit. Otherwise it records a `started` audit. A failure in this phase MUST NOT begin replacement and MUST leave that `started` audit unfinished.
- **Load sets.** After the `started` audit and before streaming, the import parses the set source and resolves each set's name, type, parent, icon, standard release root, and standard-family membership in memory, with the standard-family derivation and cycle protection. A failure to parse the set source MUST mark the audit `failed`.
- **Stream once.** The import reads the card source a single time, decompressing a gzipped file as it streams and decoding one card element at a time. For each element it applies the validity rule, counting invalid rows into the skip summary with the reference wording and ordering; normalizes the print as the reference does, using the resolved sets; binary-copies the print, raw payload included, into a session-scoped staging table; and keeps a compact per-print record. The compact record holds only the print and Oracle identifiers, the variation flag and parent, the display sort-key inputs (standard-family membership, release date, standard release root, set code, and collector number), and the special-print inputs (layout, set type, and set name). Memory MUST be bounded by those compact records and MUST NOT grow with payload size. Duplicate print identifiers in one source MUST be deduplicated in staging, keeping the last occurrence, and each MUST count once toward the print count and the per-Oracle counts. A failure while streaming MUST mark the audit `failed` with a bounded error summary and discard the staged rows.
- **Finalize, inside one transaction that holds the catalog write lock.** In order, the import:
  - re-evaluates the seed no-op and unchanged-source rules against the locked catalog and, when one now applies, replaces nothing: an unchanged-source skip converts the `started` audit to `skipped` with `finished_at` set and its set, Oracle, print, standard-family print, and card counts all 0, `skipped_count` 0, and `warning_summary` null, and a seed no-op deletes its own `started` audit in the same transaction, so no audit remains;
  - upserts the resolved sets;
  - normalizes variation roots, including parents outside this import and cycles, choosing the smallest print identifier, in UUID order, as the root of a cycle;
  - chooses each Oracle concept's featured print in the reference order: it builds the concept's variation families, takes each family's base print (its first non-variation print), orders the base prints by the reference display sort key using the current UTC date from the application clock, and takes the first. As in the reference, a print counts as special in this pick exactly when its set type is `memorabilia` or `art_series`, its layout is `art_series` or `token`, or its set name contains "art series" in any letter case;
  - takes each Oracle concept's name, face names, search text, and payload from its featured print's staged row;
  - upserts Oracle concepts and then prints as set-based statements;
  - deletes the provider prints, Oracle concepts, and sets absent from the replacement;
  - completes the audit and, when the import runs as a job, the job.

  Any exception MUST roll back the whole transaction. A separate statement then marks the audit `failed` with a bounded error summary.

String parts of the display and seed sort keys MUST compare in ordinal UTF-8 byte order, which matches the reference's binary ordering.

A target import MUST be equivalent to the reference import of the same input on the same UTC day. Per-row SHA-256 digests, compared sorted by primary key, over every business column of `catalog_sets`, `catalog_oracle_cards`, and `catalog_prints`, excluding `catalog_import_id`, `inserted_at`, and `updated_at`, MUST show zero differences. Each digest covers a canonical text that renders payloads as `jsonb` text, decimals as `numeric` text, arrays as text, timestamps as UTC ISO 8601, dates as ISO dates, and nulls as a fixed token. The audit rows MUST match on status, selection, counts, skip summary, and provenance, except for the set digest.

The target deliberately differs from the reference in these ways:

- **Catalog write lock.** Catalog import, seed bootstrap, and pricing refresh MUST each hold one PostgreSQL advisory lock, keyed by a fixed 64-bit constant named in code (`CatalogWriteLock.Key`), while they write. A second writer waits for the lock instead of running alongside the first.
- **Set digest.** The set digest MUST be the SHA-256 of the fetched `/sets` response bytes, or of the local sets file bytes, rather than of a re-encoding of the parsed rows.
- **Missing source timestamp.** A null source update timestamp MUST never match in the unchanged-source comparison, so the import proceeds instead of failing.
- **Server-local files.** A server-local card or set file MUST be a regular file inside the configured import directory, as the operations and public API requirements specify. When no import directory is configured, every server-local file MUST be refused.
- **Bounded error summary.** The audit's error summary MUST be bounded.
- **Duplicate print identifiers** are deduplicated, keeping the last occurrence and counting once, rather than failing a batch.
- **Variation cycles** resolve deterministically to the smallest print identifier in UUID order.
- **Seed no-op under the lock.** A seed no-op found only after the write lock is acquired deletes the import's own `started` audit, so the outcome still records no audit.
- **Scryfall bulk format.** Scryfall's bulk metadata no longer sends `download_uri` or `size`, so the reference can no longer import live. The target MUST read a bulk row's download URI and size as a pair: `download_uri` with `size` when `download_uri` is a present (non-blank) string, otherwise `jsonl_download_uri` with `compressed_size` when that URI is a present string, and otherwise `download_uri` with `size`, so a row with neither reports those fields missing. Imports, pricing refresh, refresh signals, and seed regeneration all read the pair this way, and seed regeneration maps a local `default-cards-<stamp>.jsonl[.gz]` file name to its `.jsonl.gz` Scryfall URI. A card file whose name ends in `.jsonl` or `.jsonl.gz` MUST be read as JSON Lines, where every top-level value MUST be a JSON object; a card file with any other name stays a single JSON array. A JSON Lines file with no values, a top-level value that is not an object, and a gzipped card file, read as a single gzip member, whose decompressed length does not match its gzip trailer MUST each fail the import as a card-source decode failure.

Every other reference behavior SHALL stay, including the unvalidated cache reuse, the unfinished `started` audit after a preparation failure, the whole-import rollback when a set row lacks its identifier, and the second-precision provenance comparison.

#### Scenario: The target and the reference import the same seed
- **WHEN** the target and the reference each import the committed seed into a disposable database on the same UTC day
- **THEN** the sorted per-row business-column digests of sets, Oracle concepts, and prints show zero differences, and the audit rows match on status, selection, counts, skip summary, and provenance other than the set digest

#### Scenario: Pricing refresh starts while an import is finalizing
- **WHEN** a pricing refresh starts on the target while a catalog import holds the catalog write lock
- **THEN** the pricing refresh waits for the lock and does not update print rows until the import transaction has committed or rolled back

#### Scenario: A fatal error occurs during finalization
- **WHEN** an exception is raised on the target after the `started` audit is recorded and while the replacement transaction is open
- **THEN** the whole replacement rolls back, the previously current catalog stays unchanged, and the audit is marked `failed` with a bounded error summary

#### Scenario: The card source fails to decode while streaming
- **WHEN** the target meets a fatal decode error partway through streaming a card source after recording the `started` audit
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

#### Scenario: A featured print is chosen from variation families
- **WHEN** an Oracle concept's prints include a variation whose base print sorts first by the display sort key, and a variation whose parent lies outside the import
- **THEN** the featured print is the first base print by the display sort key, and the Oracle row's name, face names, search text, and payload come from it

#### Scenario: The latest completed snapshot has no source timestamp
- **WHEN** an unforced live refresh on the target compares its source with a latest completed snapshot whose source update timestamp is null
- **THEN** the comparison does not match and the import proceeds instead of failing

#### Scenario: Scryfall sends only the JSON Lines bulk file
- **WHEN** the `default_cards` bulk metadata carries `jsonl_download_uri` and `compressed_size` but no `download_uri`
- **THEN** a live snapshot downloads the gzipped JSON Lines file into the cache, streams one card per line, and records that URI and `compressed_size` as the audit's download URI and size

#### Scenario: A JSON Lines card file is empty, cut short, or holds a non-object
- **WHEN** a card file named `.jsonl` or `.jsonl.gz` holds no values, holds a top-level value that is not a JSON object, or is a gzip file cut short of its trailer
- **THEN** the import fails as a card-source decode failure and replaces nothing

#### Scenario: The target records a set digest
- **WHEN** the target fetches `/sets` for a snapshot import
- **THEN** the audit's set digest is the SHA-256 of the response bytes exactly as fetched

#### Scenario: A full live snapshot is imported under a memory limit
- **WHEN** a target worker limited to 2 CPUs and 2 GiB of memory imports the full live `default_cards` dataset
- **THEN** the import completes without exhausting memory, because card payloads are streamed to staging rather than held in memory

### Requirement: Target Seed Bootstrap And Symbology Refresh
On the target application, the system SHALL always bootstrap from the committed seed bundle. `Catalog:SeedDirectory` only selects where the copy of that bundle lives: on the host it defaults to the repository's `src/priv/catalog/mtg`, and in the image it defaults to `/app/catalog-seed/mtg`, which the image copies from that directory. The target MUST only read the bundle at runtime and MUST NOT write it.

- **Bootstrap.** The `catalog-bootstrap` mode MUST import the bundle inline through the target ingestion path, under the catalog write lock and as the web role, and MUST write no job row. It returns a no-op when the latest completed import is any `full_default_cards` snapshot, or when it is a seed whose compared card and set provenance and selection match the bundle. `--force` MUST reimport in either case. The mode exits `0` after an import or a no-op and `1` on failure.
- **Seed refresh as a job.** A seed refresh requested from the operator console MUST enqueue `catalog.refresh` with `source_kind` `seed`, which the worker runs through the same path with the same no-op rules. A seed request that carries a card or set file override MUST be rejected.
- **Seed regeneration.** The `catalog-seed-refresh` host command MUST run without a database. It requires `--output <dir>` and accepts `--from-file`. It fetches Scryfall `default_cards` (unless a card file is given), `/sets`, and `/symbology`. It sorts cards in descending order of the reference key (release date, set type, set code, collector number, name, then print identifier, with the reference defaults for missing values, compared ordinally). It writes the gzipped card seed, `sets_seed.json`, `symbology_seed.json`, and the manifest, each to a temporary file that is then renamed, with the manifest last. Each artifact is promoted on its own, and no all-artifact atomicity is promised. The generation time, and the set update time when the response carries none, MUST come from the application clock. For the same clock and the same response bodies and headers, the output MUST be byte-for-byte identical across runs and MUST contain the same rows in the same order as the reference output, without being byte-equal to it.
- **Symbology copy.** With `--update-symbology-copy`, the command MUST also rewrite the embedded `symbology.v1.json` from the new bundle's symbology. The build MUST fail unless the embedded copy is byte-equal to the `symbology_seed.json` of the bundle the target reads, so a refreshed copy travels with its bundle.

#### Scenario: An empty target catalog is bootstrapped
- **WHEN** an operator runs `catalog-bootstrap` against a target database with no completed import and no network access
- **THEN** the target imports the configured bundle inline, records a completed seed import with `full_default_cards` selection, creates no job row, and exits `0`

#### Scenario: Bootstrap finds a completed snapshot
- **WHEN** an operator runs `catalog-bootstrap` without `--force` and the latest completed import is a `full_default_cards` snapshot
- **THEN** the target returns a no-op without comparing provenance, records no audit, and exits `0`

#### Scenario: Bootstrap is forced over a matching seed
- **WHEN** an operator runs `catalog-bootstrap --force` and the latest completed import is a seed matching the bundle
- **THEN** the target reimports the bundle instead of returning a no-op

#### Scenario: An administrator queues a seed refresh
- **WHEN** an administrator queues a seed refresh from the target operator console
- **THEN** the target persists a `catalog.refresh` job with `source_kind` `seed`, and the worker, not the web process, runs the seed import with the bootstrap no-op rules

#### Scenario: A seed is regenerated twice from the same input
- **WHEN** an operator runs `catalog-seed-refresh --output <dir>` twice with the same clock against the same Scryfall responses and headers
- **THEN** both runs write byte-identical card seed, set, symbology, and manifest files, with cards in the reference descending order and the manifest written last

#### Scenario: A regenerated seed matches the reference builder
- **WHEN** the target command and the reference seed builder each regenerate a seed into scratch directories from the same stubbed Scryfall responses
- **THEN** the decoded card, set, and symbology rows and their order are the same in both outputs

#### Scenario: Seed regeneration updates the symbology copy
- **WHEN** an operator runs `catalog-seed-refresh` with `--update-symbology-copy`
- **THEN** the embedded `symbology.v1.json` is rewritten from the new bundle's `symbology_seed.json`, and the build check compares the embedded copy with the bundle the target reads
