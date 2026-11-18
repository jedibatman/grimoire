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
The system SHALL use Scryfall `default_cards` bulk metadata together with Scryfall set metadata for the current live MTG catalog selection. A full selection MUST include every input row that contains a print identifier, Oracle identifier, name, set code, and collector number; `full_default_cards` MUST mean all such valid rows rather than a curated gameplay subset. The system MUST apply a selected replacement atomically, normalize variation roots and featured prints before making it current, and remove provider concepts, prints, and sets absent from the replacement selection.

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
The system SHALL filter concept results by normalized set, rarity, color identity, and card-type values while preserving concept-level result identity. Set and rarity constraints MUST be satisfied by the same print, and a matching print MUST be eligible to become the displayed representative. Selected non-colorless colors MUST all occur in the concept's color identity; `C` alone MUST mean an empty color identity, and `C` combined with a colored selection MUST yield no matches. The system SHALL offer normalized top-level card-type options, while submitted type filters MUST be lowercased and applied with any-match, case-insensitive substring semantics against the concept's full type line. Ordinary browse and search MUST exclude concepts represented only by art-series or memorabilia products without deleting those imported print identities from detail and resolution paths.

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
The system SHALL derive general catalog readiness from the latest completed import state for game `mtg`, provider `scryfall`, and dataset `default_cards`, using its selection provenance and imported set count as inputs. General readiness MUST require a positive set count. Commander catalog readiness MUST additionally require selection `full_default_cards`; a missing or different selection MUST remain a legacy or partial catalog for Commander purposes. Readiness SHALL consume only completed import state and MUST NOT independently verify concept or print row counts, image availability, or source age.

#### Scenario: No completed catalog import exists
- **WHEN** no completed MTG Scryfall `default_cards` import exists
- **THEN** the system reports both general and Commander catalog readiness as false and refuses readiness-gated browse or search

#### Scenario: A full committed seed has completed
- **WHEN** the latest completed import is a seed with a positive set count and selection `full_default_cards`
- **THEN** the system reports both general and Commander catalog readiness as true

#### Scenario: A legacy partial selection has completed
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
The system SHALL provide a committed local MTG bootstrap bundle containing the full valid `default_cards` seed, Scryfall set metadata, symbology metadata, and a manifest containing dataset selection, generation time, source provenance, counts, and set digest. Bootstrap MUST be reproducible without a live Scryfall request and MUST use the committed bundle rather than historical download caches. When the latest completed import is a seed, bootstrap MUST compare the committed card and set source identity and full selection before deciding whether to replace the catalog. When the latest completed import is any `full_default_cards` snapshot, bootstrap SHALL return a no-op without comparing that snapshot's provenance to the committed seed. The committed seed is a dated recovery baseline and MUST NOT be presented as proof that the database matches the latest Scryfall publication.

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

#### Scenario: An arbitrary runtime seed file is requested
- **WHEN** a seed import is requested through the supported source-selection interface with an arbitrary card-file override
- **THEN** the system rejects that override, while the bootstrap operation itself always reads the committed bundle

### Requirement: Catalog Card Presentation Semantics
The system SHALL derive catalog presentation from stored catalog data with the following rules, evaluated against the current UTC date at request time:

- **Release status.** A print is released when its release date is on or before the current UTC date; otherwise, and when it has no release date, it is a preview. A search summary takes its release date and status from its displayed print, or from the concept's stored provider data when it has no displayed print. Oracle detail takes them from the concept's stored provider data, which import copies from the featured print.
- **Special prints.** A print is special when its set type is `art_series` or `memorabilia`, its layout is `art_series`, its set name contains "art series" in any letter case, or its type line, Oracle text, and mana cost are all blank and its layout is `art_series` or `token`. The same rule MUST decide print grouping. On the target application, it MUST also decide every reported special-print flag.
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
- **Purchase links.** These are the provider's purchase links exactly as stored. On the target application, they are an empty object when none are stored.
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
- **THEN** it appears among the special prints, and on the target application every representation of it reports itself as special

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
