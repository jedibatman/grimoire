## ADDED Requirements

### Requirement: MTG Card Rules Support Contract
The system SHALL expose the catalog rules support read model of catalog-management "Card Rules Support Read Model" through four bearer operations, each requiring `catalog:read`:

- `GET /api/v1/catalog/mtg/cards/{id}/rules-support` for one Oracle card;
- `GET /api/v1/catalog/mtg/rules-support/formats` for every format;
- `GET /api/v1/catalog/mtg/rules-support/formats/{format}` for one format;
- `GET /api/v1/catalog/mtg/rules-support/formats/{format}/cards` for one format's cards.

Each operation MUST check the caller's scope first, then catalog readiness, then its parameters, then rules support availability, and then the card for the card operation or the format snapshot for the format operations. An identifier MUST follow the malformed-identifier rule of "MTG Catalog Detail and Print Contracts". `{format}` MUST be one of the thirteen lowercase legality keys of the catalog's legality list, and any other value MUST return `404` with string `errors.detail`. The card list MUST accept optional `status` (`covered`, which includes verified cards, `verified`, `not_supported`, `stale`, or `not_assessed`; absent or empty means `not_supported`), optional `blocker` (at most 200 code points; a `kind:code` key, split at its first colon and matched case-sensitively, whose kind is `capability`, `keyword`, `production`, `characteristic`, `catalog`, or `reason` and whose code is not empty, allowed when `status` is absent, empty, or `not_supported`; empty means none), and `page`, bound as catalog search binds it with twenty cards per page; a `status` or `blocker` outside those rules, or either one repeated, MUST return `400` with string `errors.detail`. While rules support is unavailable, each operation MUST return `503` with string `errors.detail` and string `errors.reason` naming the read model's reason, where the reason is `manifest_missing`, `manifest_malformed`, `manifest_version_mismatch`, or `snapshot_failed`.

Every success MUST carry a `provenance` object with string `parser_version` and `grammar_digest`, taken from the manifest header; ISO 8601 date-time-string-or-null `seed_data_as_of` and `catalog_data_as_of`, and localized-string-or-null `seed_data_as_of_display` and `catalog_data_as_of_display`, which follow "Locale-Aware Additive Presentation Fields". A blocker object MUST contain string `key`, `kind` (`capability`, `keyword`, `production`, `characteristic`, `catalog`, or `reason`), `code`, and `label`, and a string array `rules` holding a capability blocker's rule numbers and empty for every other kind, and in an every-format or one-format result also integer `cards`.

- **Card support** `data` MUST contain UUID-string `oracle_card_id`; string `name`; `verified`, `covered`, or `not_supported` string `tier`; `current`, `stale`, or `not_assessed` string `assessment`; `not_commander_legal`, `not_in_seed`, or null `not_assessed_reason`; `complete`, `partial`, `failed`, or null `outcome`, null unless `current`; a `catalog_blocker` object with string `code` and `label`, or null; a `tier_reasons` array of objects with string `code` and `label` and string-or-null `detail`; a `blockers` array; a `faces` array of objects with integer `index`, string-or-null `name`, and a `reasons` array of objects with string `code` and `label`, string-or-null `capability`, `capability_label`, `detail`, and `excerpt`, and integer-or-null `start` and `end`, holding every face of a `current` card and no face otherwise; and `provenance`.
- **Format counts** MUST contain string `key` and `label` and integer `legal_cards`, `covered_cards` (covered and verified cards), `verified_cards` (a subset of `covered_cards`), `not_supported_cards`, `stale_cards`, and `not_assessed_cards`; `covered_cards`, `not_supported_cards`, `stale_cards`, and `not_assessed_cards` sum to `legal_cards`.
- **Every format** `data` MUST contain `provenance` and a `formats` array in legality-list order, each holding the format counts and `top_capability_blockers` and `top_other_blockers` arrays of at most five each, the first holding only `capability` blockers and the second every other kind.
- **One format** `data` MUST contain `provenance`, a `format` object of format counts, and ranked `capability_blockers` and `other_blockers` arrays, and no per-capability or per-keyword counts.
- **Card list** MUST return a `data` array ordered by invariant-lowercased name compared ordinally, then Oracle ID, of objects with UUID-string `oracle_card_id`, string `name`, `tier`, and `assessment`, and a `blockers` array holding the card's first three blockers in ordinal key order, plus a `meta` object with integer `page`, `page_size`, `total_entries`, and `total_pages`, boolean `has_more`, and integer-or-null `next_page`.

#### Scenario: Read one card's rules support
- **WHEN** a caller with `catalog:read` requests the rules support of a stored card while the catalog is ready and the manifest is loaded
- **THEN** the system returns `200` with the card's tier, assessment, reasons, blockers, and provenance under `data`

#### Scenario: Read every format
- **WHEN** a caller with `catalog:read` requests the format overview from a built snapshot
- **THEN** the system returns `200` with thirteen formats in legality-list order, each with its counts, at most five top capability blockers, and at most five other top blockers

#### Scenario: Read one format
- **WHEN** a caller with `catalog:read` requests `vintage` from a built snapshot
- **THEN** the system returns `200` with the format's counts and its ranked capability and other blockers, each blocker with its card count

#### Scenario: Check readiness before parameters
- **WHEN** a caller with `catalog:read` requests an unknown format or sends an invalid filter while the catalog is `not_ready`
- **THEN** the system returns the catalog-unavailable `503`, not `404` or `400`

#### Scenario: List a format's cards by blocker
- **WHEN** a caller with `catalog:read` requests `status=not_supported&blocker=capability:cap.trample` for a format
- **THEN** the system returns `200` with that format's current, not-granted legal cards blocked by `cap.trample` under `data` and pagination under `meta`

#### Scenario: Request an unknown format
- **WHEN** a caller with `catalog:read` requests a format key that is not in the legality list while the catalog is ready
- **THEN** the system returns `404` with `errors.detail`

#### Scenario: Send an invalid filter
- **WHEN** a caller with `catalog:read` sends `status=unknown`, a `blocker` with `status=covered`, or a `blocker` longer than 200 code points
- **THEN** the system returns `400` with `errors.detail` without reading the snapshot

#### Scenario: Read after a failed snapshot build
- **WHEN** a caller with `catalog:read` requests a format operation while the snapshot build for the current import is remembered as failed for a reason other than a permission failure
- **THEN** the system returns `503` with `errors.detail` and `errors.reason` `snapshot_failed`

#### Scenario: Read rules support without the scope
- **WHEN** a caller whose token lacks `catalog:read` requests any rules support operation
- **THEN** the system returns the `403` `insufficient_scope` envelope naming `catalog:read`

## MODIFIED Requirements

### Requirement: Bounded Public REST Surface
The system SHALL expose the public REST capability through `GET /api/health` and the following versioned operations only:

- `GET /api/v1/catalog/mtg/cards`
- `GET /api/v1/catalog/mtg/cards/{id}`
- `GET /api/v1/catalog/mtg/cards/{id}/prints`
- `GET /api/v1/catalog/mtg/cards/{id}/rules-support`
- `GET /api/v1/catalog/mtg/prints/{id}`
- `GET /api/v1/catalog/mtg/rules-support/formats`
- `GET /api/v1/catalog/mtg/rules-support/formats/{format}`
- `GET /api/v1/catalog/mtg/rules-support/formats/{format}/cards`
- `GET /api/v1/cards`
- `POST /api/v1/cards`
- `GET /api/v1/cards/{id}`
- `PATCH /api/v1/cards/{id}`
- `PUT /api/v1/cards/{id}`
- `DELETE /api/v1/cards/{id}`
- `POST /api/v1/admin/catalog/mtg/import`

The interactive documentation page and its public OpenAPI document are governed by the `Interactive API Documentation` requirement of this capability and are not REST operations. Interactive browser and session routes, other documentation, OAuth/OIDC protocol, development, and non-REST transport routes MUST remain outside this capability specification.

#### Scenario: Enumerate the public REST operations
- **WHEN** a client discovers the complete supported public REST surface
- **THEN** it contains every method and path listed by this requirement, including both `PATCH` and `PUT` for card updates and the four rules support operations

#### Scenario: Read lightweight health
- **WHEN** any caller sends `GET /api/health`
- **THEN** the system returns `200` with `{"status":"ok","service":"grimoire"}` without requiring authentication

### Requirement: JSON Envelopes and Error Outcomes
The system SHALL return JSON resource results under a top-level `data` member, except that catalog search and the rules support card list MUST return both `data` and `meta` and the health response MUST use its direct lightweight object. A card create or update request that omits the required top-level `card` object MUST return `400` with string `errors.detail`. A catalog read with a malformed identifier or overlong search text, as defined by the catalog contracts, or a rules support read with an invalid filter, as defined by "MTG Card Rules Support Contract", MUST return `400` with string `errors.detail`. A present top-level `card` object whose values fail collection validation MUST return `422` with a top-level `errors` object whose field entries are arrays of strings. Missing or hidden resources MUST return `404` with string `errors.detail`, and unavailable catalog reads, including rules support reads while rules support is unavailable, MUST return `503` with string `errors.detail`.

#### Scenario: Return a validation error envelope
- **WHEN** an authenticated card mutation contains a top-level `card` object whose values fail collection validation
- **THEN** the system returns `422` with field-specific message arrays under `errors`

#### Scenario: Reject a missing card wrapper
- **WHEN** an authenticated card create or update request omits the required top-level `card` object
- **THEN** the system returns `400` with string `errors.detail`

#### Scenario: Return a missing-resource envelope
- **WHEN** an authenticated caller requests a resource that is absent or not visible to that caller
- **THEN** the system returns `404` with `errors.detail` and does not reveal a different response for another owner's resource

#### Scenario: Return a catalog-readiness envelope
- **WHEN** an authenticated caller invokes a catalog read before the local MTG catalog is ready
- **THEN** the system returns `503` with `errors.detail` instead of an empty successful catalog result

#### Scenario: Return a rules-support-unavailable envelope
- **WHEN** an authenticated caller invokes a rules support read while the manifest is unavailable
- **THEN** the system returns `503` with `errors.detail` and `errors.reason` instead of a result that reports every card as not supported
