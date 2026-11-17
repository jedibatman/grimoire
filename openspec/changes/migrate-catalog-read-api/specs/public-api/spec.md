## MODIFIED Requirements

### Requirement: JSON Envelopes and Error Outcomes
The system SHALL return JSON resource results under a top-level `data` member, except that catalog search MUST return both `data` and `meta` and the health response MUST use its direct lightweight object. A card create or update request that omits the required top-level `card` object MUST return `400` with string `errors.detail`. A catalog read with a malformed identifier or overlong search text, as defined by the catalog contracts, MUST return `400` with string `errors.detail`. A present top-level `card` object whose values fail collection validation MUST return `422` with a top-level `errors` object whose field entries are arrays of strings. Missing or hidden resources MUST return `404` with string `errors.detail`, and unavailable catalog reads MUST return `503` with string `errors.detail`.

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

### Requirement: MTG Catalog Search Contract
The system SHALL expose catalog browsing and search through `GET /api/v1/catalog/mtg/cards`, delegating result selection, matching, filtering, and display-print choice to the `catalog-management` capability. The wire contract MUST accept optional scalar query keys `q` and `page` and optional bracket-array keys `sets[]`, `rarities[]`, `colors[]`, and `types[]`. A client MUST encode two set values as `sets[]=a&sets[]=b`, and the same bracket-array form applies to every multi-value filter. The API MUST interpret a syntactically valid positive-integer `page` as that page selector and normalize an absent or nonpositive selector to page `1`, and a page beyond the last result page MUST return an empty `data` array. An absent, blank, or `*` `q` MUST produce wire mode `browse`; other query text MUST produce wire mode `search`.

On the target application, a `page` consisting only of decimal digits whose value is between 1 and 2147483647 MUST select that page and every other value, including an oversized or partly numeric value such as `2junk`, MUST select page `1`. On the target application, plain repeated filter keys such as `sets=a&sets=b` MUST bind to the same ordered array as the bracket form, filter values MUST be trimmed with blanks dropped, and search text longer than 200 Unicode code points after trimming MUST return `400` with `errors.detail` after the scope and readiness checks.

The `200` response MUST contain a `data` array and a `meta` object. `meta.page`, `page_size`, `total_entries`, and `total_pages` MUST be integers; `has_more` MUST be a boolean; `next_page` MUST be an integer or null; and `mode` MUST be `browse` or `search`. Each Oracle-card summary MUST contain the following fields and wire types: UUID-string `id`; string `name` and `oracle_text`; string arrays `face_names`, `keywords`, and `color_identity`; integer `print_count`, `standard_family_print_count`, and `face_count`; UUID-string-or-null `featured_print_id` and `display_print_id`; print-representation-or-null `display_print`; string-or-null `image_uri`, `thumbnail_uri`, `scryfall_uri`, `mana_cost`, `type_line`, `released_at`, and `released_at_display`; symbol-object arrays `mana_symbols` and `color_identity_symbols`; Oracle-text line and segment arrays `oracle_text_lines` and `oracle_text_segments`; boolean `is_released`; `released` or `preview` string `release_status`; and a card-face object array `card_faces`.

#### Scenario: Return a browse-mode response
- **WHEN** a caller with `catalog:read` omits `q`, supplies a blank `q`, or supplies `q=*`
- **THEN** the system returns `200` with the catalog-management summaries under `data` and pagination metadata whose `mode` is `browse`

#### Scenario: Return a search-mode response
- **WHEN** a caller with `catalog:read` supplies nonblank search text
- **THEN** the system returns `200` with the catalog-management summaries under `data` and pagination metadata whose `mode` is `search`

#### Scenario: Preserve two values for one filter
- **WHEN** a caller sends `GET /api/v1/catalog/mtg/cards?sets[]=a&sets[]=b`
- **THEN** the API passes `sets` to catalog management as the ordered two-value array `["a", "b"]` rather than overwriting either value

#### Scenario: Normalize a partly numeric page on the target
- **WHEN** a caller with `catalog:read` sends `page=2junk`, `page=0`, or `page=2147483648` to the target
- **THEN** the target returns page `1`, while `page=2147483647` returns an empty page with that page number

#### Scenario: Bind plain repeated filter keys on the target
- **WHEN** a caller with `catalog:read` sends `sets=a&sets=b` to the target
- **THEN** the target filters by the ordered array `["a", "b"]`

#### Scenario: Refuse overlong search text on the target
- **WHEN** a caller with `catalog:read` sends search text longer than 200 Unicode code points to the ready target catalog
- **THEN** the target returns `400` with `errors.detail` without running the search

### Requirement: Bounded Public REST Surface
The system SHALL expose the public REST capability through `GET /api/health` and the following versioned operations only:

- `GET /api/v1/catalog/mtg/cards`
- `GET /api/v1/catalog/mtg/cards/{id}`
- `GET /api/v1/catalog/mtg/cards/{id}/prints`
- `GET /api/v1/catalog/mtg/prints/{id}`
- `GET /api/v1/cards`
- `POST /api/v1/cards`
- `GET /api/v1/cards/{id}`
- `PATCH /api/v1/cards/{id}`
- `PUT /api/v1/cards/{id}`
- `DELETE /api/v1/cards/{id}`
- `POST /api/v1/admin/catalog/mtg/import`

The interactive documentation page and its public OpenAPI document are governed on the target by the `Target Interactive API Documentation` requirement of this capability and are not REST operations. Interactive browser and session routes, other documentation, OAuth/OIDC protocol, development, and non-REST transport routes MUST remain outside this capability specification.

#### Scenario: Enumerate the public REST operations
- **WHEN** a client discovers the complete supported public REST surface
- **THEN** it contains every method and path listed by this requirement, including both `PATCH` and `PUT` for card updates

#### Scenario: Read lightweight health
- **WHEN** any caller sends `GET /api/health`
- **THEN** the system returns `200` with `{"status":"ok","service":"grimoire"}` without requiring authentication

### Requirement: MTG Catalog Detail and Print Contracts
The system SHALL expose Oracle-card detail through `GET /api/v1/catalog/mtg/cards/{id}`, grouped prints through `GET /api/v1/catalog/mtg/cards/{id}/prints`, and individual print detail through `GET /api/v1/catalog/mtg/prints/{id}`. Record selection and the meaning of concepts, print families, variations, featured prints, special prints, releases, treatments, prices, and retained source data MUST be governed by `catalog-management`; this requirement governs only their REST representation. Each operation MUST check the caller's scope first, then catalog readiness, then the identifier: a malformed identifier MUST return `400` with string `errors.detail`. On the target application, an identifier is malformed unless it is a UUID in its 36-character hyphenated hexadecimal form, in either letter case, and a well-formed identifier absent from a ready catalog MUST return `404`.

Oracle-card detail MUST contain the following fields and wire types under `data`: UUID-string `id`; string `name`; string arrays `face_names`, `keywords`, and `color_identity`; integer `print_count`, `standard_family_print_count`, and `face_count`; UUID-string-or-null `featured_print_id`; string-or-null `image_uri`, `thumbnail_uri`, `scryfall_uri`, `mana_cost`, `type_line`, `released_at`, and `released_at_display`; string `oracle_text`; symbol-object arrays `mana_symbols` and `color_identity_symbols`; Oracle-text line and segment arrays `oracle_text_lines` and `oracle_text_segments`; boolean `is_released`; `released` or `preview` string `release_status`; a legality-object array `legalities`; a card-face object array `card_faces`; and object `payload`.

Grouped-print `data` MUST contain UUID-string `oracle_card_id`, UUID-string-or-null `featured_print_id`, a `print_families` array, and a `special_prints` array of print representations. Each family object MUST contain UUID-string-or-null `root_print_id`, object `base_print`, and a `variations` array of print representations.

Every print representation MUST contain UUID-string `id` and `oracle_card_id`; string `name`, `set_code`, `set_name`, and `collector_number`; string arrays `face_names`, `available_finishes`, and `treatment_labels`; string-or-null `released_at`, `released_at_display`, `set_type`, `parent_set_code`, `standard_release_root_code`, `type_line`, `mana_cost`, `thumbnail_uri`, `layout`, `rarity`, `image_uri`, `icon_svg_uri`, `scryfall_uri`, `printed_text`, and `flavor_text`; symbol-object arrays `mana_symbols` and `color_identity_symbols`; object `prices` with decimal-string-or-null values and object `prices_display` with localized-string-or-null values; booleans `is_released`, `is_standard_family_print`, `is_variation`, and `is_special_print`; `released` or `preview` string `release_status`; UUID-string-or-null `variation_of_print_id` and `variation_root_print_id`; integer `face_count`; and a card-face object array `card_faces`. Every card-face object MUST contain integer `index`; string `name`; string-or-null `mana_cost`, `type_line`, `oracle_text`, `image_uri`, `modal_image_uri`, and `thumbnail_uri`; a symbol-object array `mana_symbols`; an Oracle-text line array `oracle_text_lines`; and an Oracle-text segment array `oracle_text_segments`. An individual print detail MUST additionally contain string-valued object `purchase_links` and object `payload`.

An Oracle-text line object MUST contain boolean `blank?`, string `text`, and an array `segments`; `oracle_text_segments` MUST be an array of those segment arrays. A segment MUST be either a text object with string `kind=text` and string `text` or a symbol object with string `kind=symbol` and object `token`. A symbol object MUST contain string `symbol`, string-or-null `svg_uri` and `english`, boolean `represents_mana`, and number-or-null `cmc`. A legality object MUST contain string `key`, `label`, `status`, and `display_status`.

#### Scenario: Read an Oracle-card detail
- **WHEN** a caller with `catalog:read` requests an existing Oracle-card identifier while the catalog is ready
- **THEN** the system returns `200` with the Oracle-card detail under `data`

#### Scenario: Read grouped print families
- **WHEN** a caller with `catalog:read` requests prints for an existing Oracle-card identifier
- **THEN** the system returns `200` with `oracle_card_id`, `featured_print_id`, `print_families`, and `special_prints` under `data`

#### Scenario: Read an individual print
- **WHEN** a caller with `catalog:read` requests an existing print identifier
- **THEN** the system returns `200` with the individual print representation, `purchase_links`, and `payload` under `data`

#### Scenario: Request an unknown catalog identifier
- **WHEN** a caller with `catalog:read` requests an Oracle-card or print identifier that is not present in a ready catalog
- **THEN** the system returns `404` with `errors.detail`

#### Scenario: Request a malformed catalog identifier
- **WHEN** a caller with `catalog:read` requests Oracle-card detail, grouped prints, or print detail with an identifier that is not a UUID while the catalog is ready
- **THEN** the system returns `400` with `errors.detail` and does not fall through to another route

#### Scenario: Request a catalog detail before readiness
- **WHEN** a caller with `catalog:read` requests any catalog detail operation, with a known, unknown, or malformed identifier, before the catalog is ready
- **THEN** the system returns the `503` catalog-readiness envelope

## ADDED Requirements

### Requirement: Target Interactive API Documentation
The target application SHALL serve an interactive documentation page at `GET /api/docs` and the public OpenAPI document it renders at `GET /api/openapi`, both without authentication. The document MUST describe exactly the public REST operations the target implements, with an OAuth 2.0 authorization-code security scheme naming the target's authorization and token endpoints and the public scopes. The page MUST authorize through the registered documentation client using the authorization-code grant with S256 PKCE and the issuer-relative callback `{issuer}/api/docs/oauth2-redirect`, which the target MUST serve. It MUST NOT use a client secret, and it MUST NOT place a token in browser storage or a URL. The callback MUST return the authorization result only to the documentation page that opened it.

#### Scenario: Read the public document anonymously
- **WHEN** an unauthenticated caller requests `GET /api/openapi`
- **THEN** the target returns the public OpenAPI document containing the implemented public REST operations and the authorization-code security scheme, and no browser-session or protocol route

#### Scenario: Authorize from the documentation page
- **WHEN** a signed-in user authorizes the documentation page with `catalog:read`
- **THEN** the page completes the authorization-code flow with an S256 code challenge through `{issuer}/api/docs/oauth2-redirect`, redeems the code without a client secret, and calls a catalog read with the resulting bearer token

#### Scenario: Refresh the documentation page
- **WHEN** a browser directly requests or refreshes `/api/docs` or its callback path
- **THEN** the target serves the documentation page or callback rather than the browser application shell or an API error

#### Scenario: Keep documentation tokens out of storage
- **WHEN** the documentation page has completed authorization and called an operation
- **THEN** no access token, refresh token, authorization code, or code verifier remains in Local Storage, Session Storage, IndexedDB, the page URL, or the history entries

#### Scenario: Open the callback without its documentation page
- **WHEN** a browser opens `{issuer}/api/docs/oauth2-redirect` in a window that has no documentation-page opener
- **THEN** the target shows a static instruction to return to the documentation page and delivers the authorization result nowhere
