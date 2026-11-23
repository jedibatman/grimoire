## RENAMED Requirements

- FROM: `### Requirement: Target Catalog Ingestion`
- TO: `### Requirement: Catalog Ingestion`

- FROM: `### Requirement: Target Seed Bootstrap And Symbology Refresh`
- TO: `### Requirement: Seed Bootstrap And Symbology Refresh`

## MODIFIED Requirements

### Requirement: Selection-Provenance And Commander Catalog Readiness
The system SHALL derive general catalog readiness from the latest completed import state for game `mtg`, provider `scryfall`, and dataset `default_cards`, using its selection provenance and imported set count as inputs. General readiness MUST require a positive set count. Commander catalog readiness MUST additionally require selection `full_default_cards`; a missing or different selection MUST remain a partial catalog for Commander purposes. Readiness SHALL consume only completed import state and MUST NOT independently verify concept or print row counts, image availability, or source age.

#### Scenario: No completed catalog import exists
- **WHEN** no completed MTG Scryfall `default_cards` import exists
- **THEN** the system reports both general and Commander catalog readiness as false and refuses readiness-gated browse or search

#### Scenario: A full committed seed has completed
- **WHEN** the latest completed import is a seed with a positive set count and selection `full_default_cards`
- **THEN** the system reports both general and Commander catalog readiness as true

#### Scenario: A partial selection has completed
- **WHEN** the latest completed import has a positive set count but its selection is not `full_default_cards`
- **THEN** the system reports general readiness but withholds Commander catalog readiness

#### Scenario: A newer noncompleted import state exists
- **WHEN** a started, failed, or skipped import is newer than the latest completed import
- **THEN** readiness continues to consume the latest completed import's selection and set count rather than treating the newer state as current catalog provenance

#### Scenario: Completed provenance does not prove catalog row presence
- **WHEN** the latest completed import reports a positive set count but concept or print rows are absent or the source is old
- **THEN** the current readiness calculation may still report ready because it does not re-count catalog rows or apply source age

#### Scenario: Service health is checked before catalog bootstrap
- **WHEN** application health is queried while no completed catalog import exists
- **THEN** application health may report healthy while catalog readiness remains false, and health MUST NOT be interpreted as catalog readiness

### Requirement: Catalog Card Presentation Semantics
The system SHALL derive catalog presentation from stored catalog data with the following rules, evaluated against the current UTC date at request time:

- **Release status.** A print is released when its release date is on or before the current UTC date; otherwise, and when it has no release date, it is a preview. A search summary takes its release date and status from its displayed print, or from the concept's stored provider data when it has no displayed print. Oracle detail takes them from the concept's stored provider data, which import copies from the featured print.
- **Special prints.** A print is special when its set type is `art_series` or `memorabilia`, its layout is `art_series`, its set name contains "art series" in any letter case, or its type line, Oracle text, and mana cost are all blank and its layout is `art_series` or `token`. The same rule MUST decide print grouping and every reported special-print flag.
- **Standard family.** Reads report each print's stored standard-family flag, its standard release root, and each concept's stored standard-family print count. Import derives them by walking the set's parent chain to a `core` or `expansion` root.
- **Humanizing.** A provider value is humanized by splitting it on underscores and whitespace, upper-casing the first letter of each word, lower-casing the rest of the word, and joining the words with spaces.
- **Treatment labels.** A print's treatment labels are, in order and without duplicates, each humanized:
  - its first promotion type;
  - its first frame effect;
  - its provider finish list, deduplicated in provider order, as one value or all values joined by " / " (omitted when the provider has no finish list);
  - its layout, unless the layout is `normal` or `transform`.
- **Available finishes.** These come from the stored nonfoil, foil, and etched availability flags in that order. When no flag is set, the provider finish data is used instead.
- **Legalities.** Exactly thirteen formats are listed, in this order: Standard, Alchemy, Pioneer, Historic, Modern, Brawl, Legacy, Timeless, Vintage, Pauper, Commander, Penny, and Oathbreaker. A format the provider omits is not legal. The display status is Legal, Not legal, Restricted, Banned, or the humanized provider value.
- **Symbols.** Mana costs and Oracle text are tokenized on brace-delimited symbols against a versioned, checked-in copy of the Scryfall symbology metadata.
  - A known symbol's token carries that symbol's metadata.
  - An unknown symbol's token carries the symbol, its own text as the English description, mana representation, and no image or mana value.
  - An empty color identity is presented as the single colorless symbol.
- **Oracle text.** Oracle text is split into lines that keep interior blank lines and trim leading and trailing blank lines. The scalar Oracle text joins only the non-empty lines.
- **Faces.** A card face takes each missing face field from the card-level value.
- **Images.** Face image data is consulted before card-level data. The preferred sizes are tried in these orders: small, normal, large for thumbnails; normal, large, small for standard images; and large, normal, small for enlarged images. When none is available the image is `null`. The one exception is a print representation's `image_uri`, which is the print's stored image link.
- **Purchase links.** These are the provider's purchase links exactly as stored, or an empty object when none are stored.
- **Prices.** Raw prices are the stored decimal values. When no price is stored, they come from the provider price data.
- **Price display.**
  - Displayed prices use one currency group per print. For `en-GB` it is EUR when any EUR price exists, otherwise USD. For other locales it is USD when any USD price exists, otherwise EUR.
  - The display object contains only the chosen group's non-null prices. Every other key, including `tix`, is absent, and the object is empty when no USD or EUR price exists.
  - Values are rounded half up to two decimals, with comma thousands separators and a `$` (en-US), `US$` (en-GB), or `€` prefix.
- **Date display.** Dates display as `Jul 16, 2010` for `en-US` and `16 Jul 2010` for `en-GB`, without zero-padding the day.

#### Scenario: A print is released today
- **WHEN** a print's release date equals the current UTC date
- **THEN** it is presented as released, and a print dated tomorrow is presented as a preview

#### Scenario: A blank token print is grouped as special
- **WHEN** a print has layout `token` and blank type line, Oracle text, and mana cost
- **THEN** it appears among the special prints, and every representation of it reports itself as special

#### Scenario: A print has several treatments
- **WHEN** a print has promotion types, frame effects, a provider finish list of `nonfoil` and `foil`, and the `adventure` layout
- **THEN** its treatment labels are the first humanized promotion type, the first humanized frame effect, `Nonfoil / Foil`, and `Adventure`, in that order without duplicates

#### Scenario: A format is absent from provider legalities
- **WHEN** the provider legality data omits Oathbreaker
- **THEN** the thirteen-row legality list still contains Oathbreaker as not legal

#### Scenario: Oracle text contains symbols and blank lines
- **WHEN** Oracle text contains a known brace-delimited mana symbol, an unknown brace-delimited symbol, and an interior blank line
- **THEN** the presentation contains a symbol segment carrying the known symbol's metadata, a symbol segment carrying the unknown-symbol defaults, a blank line in position, and no leading or trailing blank line

#### Scenario: Only EUR prices exist for a US-English reader
- **WHEN** an `en-US` reader views a print whose only stored prices are EUR prices
- **THEN** the displayed prices are the non-null EUR values with a `€` prefix, no USD key is present, and the raw price values remain unchanged

#### Scenario: A British-English reader views a dual-priced print
- **WHEN** an `en-GB` reader views a print with both USD and EUR prices
- **THEN** only the EUR prices are displayed and the release date reads day, abbreviated month, then year

#### Scenario: A print has no image at any size
- **WHEN** neither the print's faces nor its card-level provider data has a small, normal, or large image
- **THEN** thumbnail and enlarged images are `null`, while the print representation's `image_uri` still reports its stored image link, which may also be `null`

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
  - chooses each Oracle concept's featured print: it builds the concept's variation families, takes each family's base print (its first non-variation print), orders the base prints by the display sort key built from the compact record's sort-key inputs, using the current UTC date from the application clock, and takes the first. A print counts as special in this pick exactly when its set type is `memorabilia` or `art_series`, its layout is `art_series` or `token`, or its set name contains "art series" in any letter case;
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

The import SHALL also keep the unvalidated cache reuse, the unfinished `started` audit after a preparation failure, the whole-import rollback when a set row lacks its identifier, and the second-precision provenance comparison.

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

### Requirement: Seed Bootstrap And Symbology Refresh
The system SHALL always bootstrap from the committed seed bundle. `Catalog:SeedDirectory` only selects where the copy of that bundle lives: on the host it defaults to the repository's `src/catalog-seed/mtg`, and in the image it defaults to `/app/catalog-seed/mtg`, which the image copies from that directory. The application MUST only read the bundle at runtime and MUST NOT write it.

- **Bootstrap.** The `catalog-bootstrap` mode MUST import the bundle inline through the catalog ingestion path, under the catalog write lock and as the web role, and MUST write no job row. It returns a no-op when the latest completed import is any `full_default_cards` snapshot, or when it is a seed whose compared card and set provenance and selection match the bundle. `--force` MUST reimport in either case. The mode exits `0` after an import or a no-op and `1` on failure.
- **Seed refresh as a job.** A seed refresh requested from the operator console MUST enqueue `catalog.refresh` with `source_kind` `seed`, which the worker runs through the same path with the same no-op rules. A seed request that carries a card or set file override MUST be rejected.
- **Seed regeneration.** The `catalog-seed-refresh` host command MUST run without a database. It requires `--output <dir>` and accepts `--from-file`. It fetches Scryfall `default_cards` (unless a card file is given), `/sets`, and `/symbology`. It sorts cards in descending order of the seed sort key (release date, set type, set code, collector number, name, then print identifier, with fixed defaults for missing values, compared ordinally). It writes the gzipped card seed, `sets_seed.json`, `symbology_seed.json`, and the manifest, each to a temporary file that is then renamed, with the manifest last. Each artifact is promoted on its own, and no all-artifact atomicity is promised. The generation time, and the set update time when the response carries none, MUST come from the application clock. For the same clock and the same response bodies and headers, the output MUST be byte-for-byte identical across runs.
- **Symbology copy.** With `--update-symbology-copy`, the command MUST also rewrite the embedded `symbology.v1.json` from the new bundle's symbology. The build MUST fail unless the embedded copy is byte-equal to the `symbology_seed.json` of the bundle the application reads, so a refreshed copy travels with its bundle.

#### Scenario: An empty catalog is bootstrapped
- **WHEN** an operator runs `catalog-bootstrap` against a database with no completed import and no network access
- **THEN** the application imports the configured bundle inline, records a completed seed import with `full_default_cards` selection, creates no job row, and exits `0`

#### Scenario: Bootstrap finds a completed snapshot
- **WHEN** an operator runs `catalog-bootstrap` without `--force` and the latest completed import is a `full_default_cards` snapshot
- **THEN** the application returns a no-op without comparing provenance, records no audit, and exits `0`

#### Scenario: Bootstrap is forced over a matching seed
- **WHEN** an operator runs `catalog-bootstrap --force` and the latest completed import is a seed matching the bundle
- **THEN** the application reimports the bundle instead of returning a no-op

#### Scenario: An administrator queues a seed refresh
- **WHEN** an administrator queues a seed refresh from the operator console
- **THEN** the application persists a `catalog.refresh` job with `source_kind` `seed`, and the worker, not the web process, runs the seed import with the bootstrap no-op rules

#### Scenario: A seed is regenerated twice from the same input
- **WHEN** an operator runs `catalog-seed-refresh --output <dir>` twice with the same clock against the same Scryfall responses and headers
- **THEN** both runs write byte-identical card seed, set, symbology, and manifest files, with cards in descending seed sort-key order and the manifest written last

#### Scenario: Seed regeneration updates the symbology copy
- **WHEN** an operator runs `catalog-seed-refresh` with `--update-symbology-copy`
- **THEN** the embedded `symbology.v1.json` is rewritten from the new bundle's `symbology_seed.json`, and the build check compares the embedded copy with the bundle the application reads
