# catalog-management Specification

## Purpose
TBD - created by archiving change baseline-grimoire-current-capabilities. Update Purpose after archive.
## Requirements
### Requirement: Scryfall-Current Normalized Source Boundary
The system SHALL use Scryfall as the sole active Magic: The Gathering catalog source and SHALL normalize its data as one Oracle concept per Scryfall `oracle_id`, one print per Scryfall card identifier, and one set per normalized set code. Every valid print MUST remain linked to its Oracle concept and retain its normalized set code. When matching set metadata is available, the system SHALL expose the corresponding normalized set record; absence of set metadata MUST NOT by itself prevent valid print import. Catalog consumers SHALL use normalized identities and fields for card and face names, set and release data, rarity, finishes, prices, variation lineage, and identity-based resolution. The current source boundary MUST NOT be represented as implemented multi-game, multi-provider, MTGJSON, or Gatherer ingestion.

#### Scenario: Multiple prints share one Oracle identity
- **WHEN** two valid Scryfall rows have different print identifiers and the same `oracle_id`
- **THEN** the system stores one Oracle concept linked to both distinct prints rather than duplicating the concept

#### Scenario: A print has multiple faces
- **WHEN** a valid Scryfall print contains multiple card faces
- **THEN** the system preserves the face names and provider-derived face data on the normalized concept and print so that the card can be searched and presented by either face

#### Scenario: A set belongs to a standard family
- **WHEN** a set's parent chain reaches a `core` or `expansion` root
- **THEN** the system deterministically classifies that set and its prints within the root's standard family, while a missing or cyclic parent chain remains safely unclassified instead of preventing catalog import

#### Scenario: A print's set metadata is absent
- **WHEN** a valid card row references a set code absent from the supplied or committed set metadata
- **THEN** the system imports the print with its normalized set code and Oracle linkage without inventing a normalized set record

### Requirement: Provider Provenance And Image-Independent Product Readiness
The system SHALL preserve the normalized game, provider, external identifiers, provider URI, and raw provider payload available for an imported print and its Oracle concept. Provider image URIs SHALL remain optional presentation metadata: a valid catalog row, concept-level search result, identifier-based detail result, and catalog-readiness decision MUST NOT depend on image availability. When an image is absent, the system MUST represent it as unavailable rather than inventing an image or discarding the catalog product. These current provider fields and fallbacks MUST NOT be represented as separate implemented metadata, valuation, or imagery-provider roles.

#### Scenario: A valid print has no provider image
- **WHEN** a Scryfall row has every required catalog identity field but no usable image URI
- **THEN** the system imports and resolves the print normally, keeps it eligible for search and readiness, and exposes an unavailable-image state for presentation

#### Scenario: A requested image size is unavailable
- **WHEN** the preferred provider image size is absent but another configured size or concept-level image is available
- **THEN** the system uses the available provider-derived fallback without changing the print's catalog identity

#### Scenario: Provider provenance is inspected
- **WHEN** a normalized Scryfall print or Oracle concept is resolved
- **THEN** the system exposes its stored game, provider, external identity, and available raw provider metadata without implying that another catalog provider supplied the record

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

### Requirement: Readiness-Gated Concept Search And Browse
The system SHALL expose catalog search and browse only after general catalog readiness is satisfied. An empty query or `*` MUST browse the catalog, while a text query MUST search card names and face names with deterministic exact, contiguous-substring, token-prefix, and bounded typo-tolerant matching that suppresses weak shared-token matches. Results MUST contain at most one row per Oracle concept, use a deterministic representative print, and paginate in deterministic pages of twenty concepts. Search text MUST remain limited to card and face names; rules text and flavor text SHALL NOT be treated as searchable catalog text.

#### Scenario: A ready catalog is browsed without text
- **WHEN** a caller submits an empty query or `*` after the catalog is ready
- **THEN** the system returns a deterministic page of Oracle concepts rather than requiring a name fragment

#### Scenario: A name or face name is searched
- **WHEN** a query exactly matches a card or face name, occurs within it as a contiguous substring, matches its token prefixes, or closely misspells it
- **THEN** the system returns the matching Oracle concept once even when multiple prints carry that name

#### Scenario: A query has only weak token overlap
- **WHEN** a query shares an incidental token with a card name but does not satisfy the bounded match thresholds
- **THEN** the system suppresses that weak result instead of presenting it as a fuzzy match

#### Scenario: Only rules or flavor text matches
- **WHEN** the query occurs in provider rules text or flavor text but not in a card name or face name
- **THEN** the system does not treat that text alone as a catalog-search match

### Requirement: Print-Aware Catalog Filtering
The system SHALL filter concept results by normalized set, rarity, color identity, card-type, and keyword values while preserving concept-level result identity. Set and rarity constraints MUST be satisfied by the same print, and a matching print MUST be eligible to become the displayed representative. Selected non-colorless colors MUST all occur in the concept's color identity; `C` alone MUST mean an empty color identity, and `C` combined with a colored selection MUST yield no matches. The system SHALL offer normalized top-level card-type options, while submitted type filters MUST be lowercased and applied with any-match, case-insensitive substring semantics against the concept's full type line. Submitted keyword filters MUST be trimmed and applied with any-match semantics: a concept satisfies them when its Oracle keyword list holds a value equal to any submitted keyword after both are lowercased with .NET's `ToLowerInvariant` and compared ordinally, never by substring; search text keeps its own case mapping. The system SHALL NOT offer keyword options. Ordinary browse and search MUST exclude concepts represented only by art-series or memorabilia products without deleting those imported print identities from detail and resolution paths.

#### Scenario: Set and rarity filters are combined
- **WHEN** a concept has one print in the requested set and a different print at the requested rarity but no single print satisfies both
- **THEN** the concept does not match the combined filters

#### Scenario: A print satisfies all print filters
- **WHEN** one print satisfies the requested set and rarity and its concept satisfies the requested color and type filters
- **THEN** the concept appears once and the matching print is eligible to represent it

#### Scenario: Colorless is selected
- **WHEN** `C` is the only selected color
- **THEN** the system returns concepts with an empty color identity, while combining `C` with a colored selection returns no concepts

#### Scenario: A submitted type fragment is not an offered top-level type
- **WHEN** a submitted type value occurs as a case-insensitive substring in a concept's full type line
- **THEN** the concept satisfies that type filter even when the value was not one of the offered top-level type options

#### Scenario: Keywords are filtered
- **WHEN** keyword filters `swampwalk` and `Islandwalk` are submitted
- **THEN** a concept whose keyword list holds `Swampwalk` matches, while a concept whose keyword list holds only `Swampwalkers` or no keyword does not

#### Scenario: Keywords with a non-ASCII letter are filtered
- **WHEN** a keyword filter spells a synthetic fixture keyword with an uppercase non-ASCII letter where the stored keyword has its lowercase form
- **THEN** the concept with that keyword matches, because both sides are lowercased with `ToLowerInvariant` before the ordinal comparison

#### Scenario: A special-product concept is searched
- **WHEN** an art-series or memorabilia-only concept would otherwise match an ordinary browse or search query
- **THEN** the system omits it from ordinary results while retaining its imported print for identifier-based detail and resolution

### Requirement: Oracle And Print Detail With Variation Families
The system SHALL resolve Oracle detail by Scryfall Oracle identifier and print detail by Scryfall print identifier. Oracle detail capability MUST provide access to its normalized multi-face concept data and locally imported prints in deterministic order. The system MUST group variation prints beneath a deterministic family representative, prefer an eligible base print over its variation sibling for featured presentation, and keep special-product prints distinguishable from ordinary print families. When search filters identify a matching print, detail presentation SHALL preserve that print context when possible.

#### Scenario: Oracle detail has several print families
- **WHEN** an Oracle concept has ordinary prints, variation children, and special-product prints
- **THEN** the system returns the concept once, nests each variation under its resolved family representative, and separates special-product prints from ordinary families

#### Scenario: A base print and its variation are both available
- **WHEN** featured presentation can choose either a base print or its variation sibling
- **THEN** the system deterministically prefers the eligible base print

#### Scenario: A print identifier is requested
- **WHEN** a locally imported Scryfall print identifier is resolved
- **THEN** the system returns that exact print with its stored Oracle-concept linkage and normalized provider metadata rather than substituting another printing

#### Scenario: A filtered result opens detail
- **WHEN** a concept result was represented by a print that satisfied the active set or rarity filters
- **THEN** the detail view preserves that matching print as the selected presentation when it is still available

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

### Requirement: Reproducible Local Catalog Seed
The system SHALL provide a committed local MTG bootstrap bundle containing the full valid `default_cards` seed, Scryfall set metadata, symbology metadata, and a manifest containing dataset selection, generation time, source provenance, counts, and set digest. Bootstrap MUST be reproducible without a live Scryfall request and MUST use the committed bundle rather than historical download caches. When the latest completed import is a seed, bootstrap MUST compare the committed card and set source identity and full selection before deciding whether to replace the catalog. When the latest completed import is any `full_default_cards` snapshot, bootstrap SHALL return a no-op without comparing that snapshot's provenance to the committed seed. The committed seed is a dated recovery baseline and MUST NOT be presented as proof that the database matches the latest Scryfall publication. The committed bundle MUST import with no skipped cards and no warning summary, and that import's set, Oracle, print, and standard-family print counts MUST equal the manifest's.

#### Scenario: An empty catalog is bootstrapped offline
- **WHEN** the database is empty and the committed seed bundle is available without network access
- **THEN** the system imports the bundle's valid concepts, prints, and sets and supplies `full_default_cards` selection provenance for catalog readiness

#### Scenario: The same committed seed is applied again
- **WHEN** the latest completed import is a seed whose compared card and set source identity and full selection match the committed bundle
- **THEN** bootstrap returns a no-op without rebuilding catalog rows

#### Scenario: A full snapshot is already completed
- **WHEN** the latest completed import is a snapshot selected as `full_default_cards`
- **THEN** bootstrap returns a no-op without comparing that snapshot's provenance to the committed seed

#### Scenario: The committed seed differs from the latest completed seed
- **WHEN** the latest completed import is a seed and a compared card or set provenance field or the selection differs
- **THEN** the system reimports the committed bundle rather than treating stale metadata as current

#### Scenario: A new committed seed is generated
- **WHEN** an operator refreshes the seed from Scryfall or supplies only a replacement card snapshot file
- **THEN** the system sorts the payloads and independently promotes replacement card, set, symbology, and manifest artifacts; no all-artifact atomicity is guaranteed, and a card-only source refresh still requires current Scryfall set and symbology metadata

#### Scenario: The committed bundle is replaced
- **WHEN** a change replaces the committed bundle
- **THEN** the new bundle imports with no skipped cards and no warning summary, and the import's set, Oracle, print, and standard-family print counts equal its manifest's

#### Scenario: An arbitrary runtime seed file is requested
- **WHEN** a seed import is requested through the supported source-selection interface with an arbitrary card-file override
- **THEN** the system rejects that override, while the bootstrap operation itself always reads the committed bundle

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

### Requirement: Seed Bootstrap And Symbology Refresh
The system SHALL always bootstrap from the committed seed bundle. `Catalog:SeedDirectory` only selects where the copy of that bundle lives: on the host it defaults to the repository's `src/catalog-seed/mtg`, and in the image it defaults to `/app/catalog-seed/mtg`, which the image copies from that directory. The application MUST only read the bundle at runtime and MUST NOT write it. The browser playtest test servers alone MAY set `Catalog:SeedDirectory` to a test fixture directory that holds only a rules support manifest ("Card Support Tiers From Parser And Engine Coverage"). They never bootstrap or refresh from it, and the build's symbology check still compares the embedded copy with the committed bundle. The image and production configuration MUST NOT name such a directory.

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

#### Scenario: A browser playtest test server reads a fixture support manifest
- **WHEN** a browser playtest test server starts with `Catalog:SeedDirectory` set to the fixture directory that holds only a support manifest
- **THEN** it reads that support manifest, reads no other seed file in web mode, and serves its playtest routes; no image or production configuration names that directory

#### Scenario: Seed regeneration updates the symbology copy
- **WHEN** an operator runs `catalog-seed-refresh` with `--update-symbology-copy`
- **THEN** the embedded `symbology.v1.json` is rewritten from the new bundle's `symbology_seed.json`, and the build check compares the embedded copy with the bundle the application reads

### Requirement: Catalog Data Date
The system SHALL report, with every Oracle-card detail, the date of the catalog data the read returns. Because every completed import replaces the whole catalog, that date is the source update time of the latest completed MTG Scryfall `default_cards` import of any source kind (seed, live snapshot, or local snapshot). The latest completed import is the one with the latest finish time (an unset finish time counts as latest), then the latest insertion time, then the greatest identifier. Started, failed, and skipped imports, and imports of another game, provider, or dataset, MUST NOT be considered.

- **Raw value.** The import's stored source update instant, in UTC. It is null when that import recorded no source update time or no completed import exists. The import's finish time MUST NOT stand in for a missing source time.
- **Display value.** The raw value's UTC calendar date in the reader's date display format (catalog-management "Catalog Card Presentation Semantics"), or null when the raw value is null.
- **Meaning.** The date says how old the stored provider data is, including the stored legalities. It MUST NOT be presented as proof that the catalog matches Scryfall's latest publication. It does not date prices, which the pricing refresh updates separately.

#### Scenario: The latest completed import recorded a source time
- **WHEN** the latest completed import's source update time is 2026-06-14 23:30:00 UTC and an `en-US` reader requests an Oracle-card detail
- **THEN** the detail reports that instant as the raw value and `Jun 14, 2026` as the display value, and an `en-GB` reader sees `14 Jun 2026`

#### Scenario: An older completed import has a later source time
- **WHEN** the latest completed import's source update time is 2026-06-14 and an older completed import of the same game, provider, and dataset recorded 2026-09-01
- **THEN** the detail reports 2026-06-14

#### Scenario: Later imports that did not complete
- **WHEN** a started, failed, or skipped import, or a completed import of another provider, has a later source update time than the latest completed MTG Scryfall `default_cards` import
- **THEN** the detail still reports the latest completed import's source update time

#### Scenario: The latest completed import has no source time
- **WHEN** the latest completed import recorded no source update time
- **THEN** the detail reports null raw and display values, even when that import has a finish time or an older completed import recorded a source update time

### Requirement: Card Rules Support Read Model
The `Catalog` feature SHALL report each stored Oracle card's rules support from the committed support manifest of `mtg-rules-capabilities` "Card Support Tiers From Parser And Engine Coverage", read from the seed bundle in `Catalog:SeedDirectory`, and SHALL aggregate it by format.

- **One loader.** The read model SHALL obtain the parsed manifest only through the `Catalog` contract that holds the server's one parsed copy, the same one the capability bundle builder of `mtg-rules-capabilities` "Validated Compiled Capability Grants" uses, and SHALL NOT read the file itself. Rules support SHALL be unavailable, with a fixed reason, when that contract reports the file missing (`manifest_missing`), unparseable or in a format the library does not read (`manifest_malformed`), or built by another parser version or grammar digest (`manifest_version_mismatch`). While it is unavailable, every rules support read SHALL return the rules-support-unavailable outcome with that reason.
- **Per card.** A card's status SHALL come from the rules library's published per-card support decision, the one its capability bundle builder applies: the `SupportManifest.Assess` result together with the catalog blocker the library's card snapshot normalizer reports. A card SHALL count as covered exactly when that decision grants it; its tier is then the row's tier, `covered` or `verified`. Every other card has the tier `not_supported`, including a `current` card whose row records `covered` or `verified` but whose card facts have a catalog blocker. A `not_assessed` card's reason is `not_commander_legal` when its stored Commander legality is not `legal`, and otherwise `not_in_seed`, read from the stored legality even when the card's facts withhold legalities. Tier reasons and face reasons SHALL be reported only for a `current` card, and the catalog blocker and blockers only for a `current` card that is not granted. The per-card read SHALL pass the library the same card facts the playtest adapter passes, withheld legalities included.
- **Counting.** Every count SHALL count Oracle cards, never faces. A card's reasons SHALL be the union of its faces' reasons. A manifest row whose Oracle ID is not stored SHALL be ignored.
- **Formats.** The formats SHALL be the thirteen of the catalog's legality list, in its order. A card is legal in a format when its stored status there is `legal` or `restricted`; a card legal in no format SHALL appear in no count. For each format the model SHALL report the legal cards and, among them, the covered, current not-supported, stale, and not-assessed cards, which together equal the legal cards, and the verified cards, which are a subset of the covered cards.
- **Blockers.** Each current card that is not granted SHALL have the distinct blocker keys its reasons produce: one `capability:<id>` for each capability a face reason names; `keyword:<name>` for a face reason whose detail is `keyword:<name>`, which then gives no `reason:` key; `production:<id>` for a `template_untested` tier reason; `characteristic:<detail>` for a `characteristic_not_modeled` face reason without a capability; `catalog:<code>` for its catalog blocker; `reason:<code>` for any other face reason or a tier reason other than `not_complete`, which is never a key; and, when none of these applies, `reason:<code>` for the decision's unsupported reason, so every such card has at least one key. Capability keys and all other keys SHALL be ranked as two separate groups; within each, a format's blockers SHALL rank by the number of its current, not-granted legal cards that have the key, descending, then by key in ordinal order.
- **Per-card data.** The snapshot SHALL keep, for internal callers in `Catalog` and not on any route, each read card's stored keywords, legal formats, decision, and effective tier.
- **Card lists.** For each format and status the model SHALL list the cards ordered by invariant-lowercased name compared ordinally, then Oracle ID, and each entry SHALL carry its first three blocker keys in ordinal key order.
- **Labels.** Every tier reason code, compilation reason code, and capability unsupported reason code in the rules library's published sets SHALL have one plain-language label, and every capability named by the manifest SHALL have its name from the committed capability taxonomy compiled into the server. A test SHALL fail when a code lacks a label or a named capability lacks a taxonomy entry.
- **Text.** The model SHALL return Oracle text only as the excerpt of a current card's span reason, cut from the stored Oracle text of that face, and SHALL return capability rules only as rule numbers.
- **Snapshot.** The per-format figures SHALL come from one immutable snapshot built from one consistent read of every stored Oracle card legal in at least one format, keyed by the latest completed catalog import identifier that same read observed. At most one build SHALL run at a time. In the web host, unless startup builds are turned off by configuration, a build SHALL start in the background once the manifest has loaded at startup and is available and the catalog is `available`, without delaying startup or readiness; no other role SHALL build one. A read that observes a newer import than the snapshot's SHALL wait for the build in flight, starting one if none runs, and SHALL accept a snapshot whose import completed no earlier than the one it observed; cancelling the read SHALL NOT cancel the build, a host shutdown SHALL cancel it without recording a failure, and a snapshot of an older import than the one observed SHALL NOT be served. A failed build SHALL be remembered against the import identifier its read observed, or, when it fails before that read, against the identifier observed by the request or startup service that started it: until a backoff that starts at 30 seconds and doubles with each further failure, up to 15 minutes, reads for that identifier SHALL return the remembered outcome without starting a build. A permission failure SHALL return the catalog-unavailable outcome as any catalog read does, and any other failure the rules-support-unavailable outcome with reason `snapshot_failed`. A card's own support read SHALL NOT wait for a snapshot.
- **Diagnostic only.** Reading the manifest and building the snapshot MUST NOT write any row and MUST NOT change any card's support, tier, catalog data, deck, or rules state.

#### Scenario: A covered card is read
- **WHEN** a stored card's manifest row records `covered`, the support check reports it `current`, and the per-card decision grants it
- **THEN** the card's support is `covered` and `current`, with no blockers

#### Scenario: A verified card is read
- **WHEN** a stored card's manifest row records `verified`, the support check reports it `current`, and the per-card decision grants it
- **THEN** the card's support is `verified` and `current`, and every format where it is legal counts it as covered and as verified

#### Scenario: A card has a catalog blocker
- **WHEN** a current card's stored facts have no type line, so its row records `not_supported` with outcome `failed`
- **THEN** the card's support is `not_supported` with the catalog blocker `missing_type_line` and the blocker `catalog:missing_type_line`, and no format counts it as covered

#### Scenario: A card is blocked by a capability
- **WHEN** a current card's row records `not_supported` with a `not_lowerable` face reason naming `cap.trample`
- **THEN** the card's support lists that reason with the capability's taxonomy name and the blocker `capability:cap.trample`

#### Scenario: The catalog changed after the manifest was generated
- **WHEN** a refresh changed a fact the compiler reads for a card, so the support check reports it `stale`
- **THEN** the card is `stale` and `not_supported`, and no reasons or blockers are reported for it

#### Scenario: A card is not in the manifest
- **WHEN** a stored card that is legal in Historic but not in Commander has no manifest row
- **THEN** the card is `not_assessed` with reason `not_commander_legal`, and Historic counts it as legal and not assessed

#### Scenario: A card has a keyword the engine cannot run
- **WHEN** a current card's face reason is `not_lowerable` with detail `keyword:devoid` and no capability
- **THEN** the card's blockers include `keyword:devoid` and not `reason:not_lowerable`

#### Scenario: A preview card has no manifest row
- **WHEN** a card whose legalities the deck facts withhold has no manifest row and its stored Commander legality is `legal`
- **THEN** the card is `not_assessed` with reason `not_in_seed`

#### Scenario: A double-faced card is counted
- **WHEN** a current, not-supported card's two faces both carry a reason naming the same capability
- **THEN** every format count includes the card once, and the capability's blocker count includes it once

#### Scenario: A restricted card is counted
- **WHEN** a card's stored Vintage status is `restricted`
- **THEN** Vintage counts the card as legal

#### Scenario: The manifest was built by another grammar
- **WHEN** the manifest header names a parser version or grammar digest other than the running library's
- **THEN** every rules support read returns the rules-support-unavailable outcome with reason `manifest_version_mismatch`, and no capability bundle grants support to any card

#### Scenario: One loader serves every feature
- **WHEN** the card support route and a playtest bundle build both need the manifest in one process
- **THEN** both use the one parsed manifest `Catalog` holds, and the file is read once

#### Scenario: Withheld legalities do not change the badge
- **WHEN** a card's legalities are withheld because its release is unsettled
- **THEN** its rules support equals its grant in a playtest bundle built from the same facts

#### Scenario: The support read agrees with a bundle
- **WHEN** a card's support is read and a capability bundle is built from the same facts and manifest
- **THEN** the card is reported covered or verified exactly when the bundle grants it support

#### Scenario: A catalog import completes
- **WHEN** concurrent format reads observe a latest completed import identifier other than the snapshot's
- **THEN** one build starts, every read waits for it and is answered from the new snapshot, and a read cancelled while waiting leaves the build running

#### Scenario: A snapshot build keeps failing
- **WHEN** the build for an import identifier fails, and a read for the same identifier arrives before the backoff expires
- **THEN** the read returns rules-support-unavailable with reason `snapshot_failed` at once and starts no build, and the next build after the backoff, if it fails again, doubles the backoff

#### Scenario: Reading support changes nothing
- **WHEN** the manifest is loaded and a snapshot is built
- **THEN** no row is written, and every card's support in a later capability bundle is unchanged

### Requirement: Keyword Browse Index
The `Catalog` feature SHALL answer the keyword browse that serves the mechanic glossary's example cards from an immutable in-memory index, and SHALL keep the catalog list routes on their SQL browse.

- **Key and contents.** The index SHALL be keyed by the latest completed catalog import, ordered as the rules support snapshot orders imports, and the UTC browse date. It SHALL hold every Oracle card that passes the catalog browse's base filter, in the catalog browse order for that date, together with the keyword-equality keys of each card's stored keywords. One read-only consistent read SHALL build it, and that read SHALL use the same filter and order expressions as the catalog list's SQL browse, so the database decides the order.
- **Same results.** For any keyword set, the total and the first cards the index answers SHALL equal the total and the first cards of the catalog list's keyword-filtered browse with that keyword set, on the same import and date.
- **Freshness.** Each read SHALL observe the latest completed import and the current UTC date first. It SHALL use the held index only when that index's import completed no earlier than the observed one and its date is the read's date; otherwise it SHALL wait for the build in flight, starting one if none runs, and SHALL use the index that build produced when it fits the read's import and date, checking again only when it does not. An index of an older import or of another date SHALL NOT be served.
- **Builds.** At most one index build SHALL run at a time. A completed build SHALL replace the held index unless the held index's import is newer, or is the same import with a later date. Cancelling a read SHALL NOT cancel the build, and a host shutdown SHALL cancel it. A failed build SHALL NOT be kept: its failure SHALL reach the waiting reads as a failure of the SQL browse would, a lost privilege as the catalog-unavailable outcome, and the next read SHALL start a new build.
- **Startup.** In the web host, the startup service that starts the rules support snapshot's background build SHALL also start an index build in the background once the catalog is `available`, under the same configuration switch, whether or not the support manifest is available, without delaying startup or readiness; no other role SHALL build one.
- **Memory.** The index SHALL hold only card identifiers, positions, keyword keys, its import, and its date, and the process SHALL keep at most the current index and one being built, apart from an index that a read in progress still holds. Stopping the host SHALL cancel and await every index build in flight, whichever started it.
- **Read only.** Building or reading the index MUST NOT write any row.

#### Scenario: Examples equal the catalog browse
- **WHEN** the glossary asks for example cards of a keyword set while the catalog is `available`
- **THEN** the total and the first cards equal those of the catalog list's keyword-filtered browse for the same keyword set

#### Scenario: Spellings that differ only by case
- **WHEN** stored keywords include `Flying` on one card and `flying` on another, and the glossary asks for `FLYING`
- **THEN** both cards are counted, in catalog browse order

#### Scenario: A newer import completes
- **WHEN** an index exists for one import and a newer import completes
- **THEN** the next read builds and uses an index of the newer import, and the older index is not served

#### Scenario: The UTC date changes
- **WHEN** a card's release date is the new UTC date and the first read of that date arrives
- **THEN** the read uses an index built for the new date, where that card sorts among released cards

#### Scenario: Concurrent reads share one build
- **WHEN** several reads of one import and date arrive while no index exists
- **THEN** one build runs and every read uses its index

#### Scenario: A build fails
- **WHEN** an index build fails for a reason other than a lost privilege
- **THEN** the waiting reads fail as the SQL browse would, no index is kept, and the next read starts a new build

#### Scenario: Startup builds the index
- **WHEN** the web host starts with startup builds on and the catalog `available`
- **THEN** an index build starts in the background, and readiness does not wait for it

#### Scenario: A read is cancelled during a build
- **WHEN** a read waiting for an index build is cancelled
- **THEN** the read ends, the build continues, and a later read uses the built index

#### Scenario: The host stops during a build
- **WHEN** the web host stops while an index build that a read started is running
- **THEN** the build is cancelled and awaited before the host's services are disposed

#### Scenario: A privilege is lost during a build
- **WHEN** the web role loses `SELECT` on a catalog table and an index build runs
- **THEN** catalog readiness is invalidated and the glossary detail reports the catalog-unavailable state instead of failing

#### Scenario: Startup builds are turned off
- **WHEN** the web host starts with startup builds turned off
- **THEN** no index build starts until the first read that needs one
