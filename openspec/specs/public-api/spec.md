# public-api Specification

## Purpose
TBD - created by archiving change baseline-grimoire-current-capabilities. Update Purpose after archive.
## Requirements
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
- `GET /api/v1/collection/export/{format}`
- `POST /api/v1/admin/catalog/mtg/import`

The interactive documentation page and its public OpenAPI document are governed by the `Interactive API Documentation` requirement of this capability and are not REST operations. Interactive browser and session routes, other documentation, OAuth/OIDC protocol, development, and non-REST transport routes MUST remain outside this capability specification.

#### Scenario: Enumerate the public REST operations
- **WHEN** a client discovers the complete supported public REST surface
- **THEN** it contains every method and path listed by this requirement, including both `PATCH` and `PUT` for card updates, the four rules support operations, and the collection export

#### Scenario: Read lightweight health
- **WHEN** any caller sends `GET /api/health`
- **THEN** the system returns `200` with `{"status":"ok","service":"grimoire"}` without requiring authentication

### Requirement: Bearer Actor and Scope Enforcement
The system MUST require a valid bearer access token for every `/api/v1/**` operation. The token subject MUST resolve to an existing internal user, and authorization MUST use the scopes granted to that token. Catalog reads SHALL require `catalog:read`; card reads SHALL require `cards:read`; card creates, updates, and deletes SHALL require `cards:write`; and catalog import SHALL require `catalog:admin` plus an internal administrator user.

A valid bearer token MUST have been issued by the application's own configured issuer and signed by a key the application provisioned, and it MUST still have an active token entry in the application's token store. A revoked, expired, or redeemed token, a token whose user no longer exists, and a token from any other issuer MUST be treated as invalid. The internal-administrator check MUST read the current persisted user rather than token claims. `/api/v1/**` operations MUST be protected only through the shared bearer policies, which produce the envelopes below. Browser-session cookies MUST NOT satisfy them.

#### Scenario: Reject a missing or invalid bearer actor
- **WHEN** a caller invokes any `/api/v1/**` operation without a valid bearer token or with a token whose subject does not resolve to an internal user
- **THEN** the system returns `401`, sets `WWW-Authenticate` to `Bearer error="invalid_token"`, and returns a string `errors.detail` JSON value without executing the operation

#### Scenario: Reject a token without the required scope
- **WHEN** an authenticated caller invokes an operation without every scope required by that operation
- **THEN** the system returns `403`, sets `WWW-Authenticate` to `Bearer error="insufficient_scope"`, and returns string `errors.detail` plus string-array `errors.required_scopes` containing the missing operation scopes

#### Scenario: Reject a non-administrator catalog importer
- **WHEN** a caller has `catalog:admin` but the resolved internal user is not an administrator
- **THEN** `POST /api/v1/admin/catalog/mtg/import` returns `403` with an `errors.detail` JSON value and does not enqueue an import

#### Scenario: Authorize each resource class independently
- **WHEN** an authenticated caller has only one of `catalog:read`, `cards:read`, `cards:write`, or `catalog:admin`
- **THEN** the system authorizes only the operations assigned to that scope and does not infer one scope from another

#### Scenario: Present a revoked, expired, or foreign token
- **WHEN** a caller presents to a bearer policy a revoked, expired, or redeemed token, a token for a deleted user, a token the application did not issue, or a token signed by a key the application did not provision
- **THEN** the application returns the same `401` `invalid_token` envelope without executing the operation

#### Scenario: Present a browser session to a bearer operation
- **WHEN** a browser with a valid application session cookie and no bearer token calls a bearer-protected operation
- **THEN** the application returns the `401` `invalid_token` envelope

#### Scenario: Demote an administrator after token issuance
- **WHEN** a token carrying `catalog:admin` is used after its user has lost internal-administrator status
- **THEN** an administrator-protected operation returns `403` with `errors.detail`

### Requirement: JSON Envelopes and Error Outcomes
The system SHALL return JSON resource results under a top-level `data` member, except that catalog search and the rules support card list MUST return both `data` and `meta`, the health response MUST use its direct lightweight object, and the collection export MUST return the exported file itself, unwrapped, as "Collection Export Contract" defines. A card create or update request that omits the required top-level `card` object MUST return `400` with string `errors.detail`. A catalog read with a malformed identifier or overlong search text, as defined by the catalog contracts, or a rules support read with an invalid filter, as defined by "MTG Card Rules Support Contract", MUST return `400` with string `errors.detail`. A present top-level `card` object whose values fail collection validation MUST return `422` with a top-level `errors` object whose field entries are arrays of strings. Missing or hidden resources MUST return `404` with string `errors.detail`, and unavailable catalog reads, including rules support reads while rules support is unavailable, MUST return `503` with string `errors.detail`.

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

#### Scenario: Return an unwrapped backup
- **WHEN** a caller with `cards:read` exports their collection as `grimoire-backup`
- **THEN** the body's top-level object is the backup document, with `format` and `copies` members and no `data` member

### Requirement: Owner-Hidden Collection Access
The public API MUST pass the authenticated internal user to the `collection-management` capability for every card list, lookup, update, and deletion. It MUST expose only results visible to that owner, and an identifier owned by another user MUST be indistinguishable on the wire from a nonexistent identifier.

#### Scenario: List only the caller's collection
- **WHEN** a caller with `cards:read` sends `GET /api/v1/cards`
- **THEN** the system returns `200` with a `data` array containing only grouped collection summaries owned by that caller

#### Scenario: Hide another owner's card
- **WHEN** a caller uses another user's card identifier with `GET`, `PATCH`, `PUT`, or `DELETE /api/v1/cards/{id}`
- **THEN** the system returns the same `404` `errors.detail` envelope used for a nonexistent card

### Requirement: MTG Catalog Search Contract
The system SHALL expose catalog browsing and search through `GET /api/v1/catalog/mtg/cards`, delegating result selection, matching, filtering, and display-print choice to the `catalog-management` capability. The wire contract MUST accept optional scalar query keys `q` and `page` and optional bracket-array keys `sets[]`, `rarities[]`, `colors[]`, `types[]`, and `keywords[]`. A client MUST encode two set values as `sets[]=a&sets[]=b`, and the same bracket-array form applies to every multi-value filter. Plain repeated filter keys such as `sets=a&sets=b` MUST bind to the same ordered array as the bracket form, and filter values MUST be trimmed with blanks dropped. A `page` consisting only of decimal digits whose value is between 1 and 2147483647 MUST select that page, and every other value, including an absent, nonpositive, oversized, or partly numeric value such as `2junk`, MUST select page `1`. A page beyond the last result page MUST return an empty `data` array. An absent, blank, or `*` `q` MUST produce wire mode `browse`; other query text MUST produce wire mode `search`. Search text longer than 200 Unicode code points after trimming MUST return `400` with `errors.detail` after the scope and readiness checks.

The `200` response MUST contain a `data` array and a `meta` object. `meta.page`, `page_size`, `total_entries`, and `total_pages` MUST be integers; `has_more` MUST be a boolean; `next_page` MUST be an integer or null; and `mode` MUST be `browse` or `search`. Each Oracle-card summary MUST contain the following fields and wire types: UUID-string `id`; string `name` and `oracle_text`; string arrays `face_names`, `keywords`, and `color_identity`; integer `print_count`, `standard_family_print_count`, and `face_count`; UUID-string-or-null `featured_print_id` and `display_print_id`; print-representation-or-null `display_print`; string-or-null `image_uri`, `thumbnail_uri`, `scryfall_uri`, `mana_cost`, `type_line`, `released_at`, and `released_at_display`; symbol-object arrays `mana_symbols` and `color_identity_symbols`; Oracle-text line and segment arrays `oracle_text_lines` and `oracle_text_segments`; boolean `is_released`; `released` or `preview` string `release_status`; and a card-face object array `card_faces`.

#### Scenario: Return a browse-mode response
- **WHEN** a caller with `catalog:read` omits `q`, supplies a blank `q`, or supplies `q=*`
- **THEN** the system returns `200` with the catalog-management summaries under `data` and pagination metadata whose `mode` is `browse`

#### Scenario: Return a search-mode response
- **WHEN** a caller with `catalog:read` supplies nonblank search text
- **THEN** the system returns `200` with the catalog-management summaries under `data` and pagination metadata whose `mode` is `search`

#### Scenario: Keep two values for one filter
- **WHEN** a caller sends `GET /api/v1/catalog/mtg/cards?sets[]=a&sets[]=b`
- **THEN** the API passes `sets` to catalog management as the ordered two-value array `["a", "b"]` rather than overwriting either value

#### Scenario: Filter by a mechanic's catalog keywords
- **WHEN** a caller with `catalog:read` sends `keywords[]=Swampwalk&keywords[]=Islandwalk`
- **THEN** the API passes `keywords` to catalog management as the ordered two-value array and returns only concepts whose keyword list holds either value

#### Scenario: Normalize a partly numeric page
- **WHEN** a caller with `catalog:read` sends `page=2junk`, `page=0`, or `page=2147483648`
- **THEN** the application returns page `1`, while `page=2147483647` returns an empty page with that page number

#### Scenario: Bind plain repeated filter keys
- **WHEN** a caller with `catalog:read` sends `sets=a&sets=b`
- **THEN** the application filters by the ordered array `["a", "b"]`

#### Scenario: Refuse overlong search text
- **WHEN** a caller with `catalog:read` sends search text longer than 200 Unicode code points to a ready catalog
- **THEN** the application returns `400` with `errors.detail` without running the search

### Requirement: MTG Catalog Detail and Print Contracts
The system SHALL expose Oracle-card detail through `GET /api/v1/catalog/mtg/cards/{id}`, grouped prints through `GET /api/v1/catalog/mtg/cards/{id}/prints`, and individual print detail through `GET /api/v1/catalog/mtg/prints/{id}`. Record selection and the meaning of concepts, print families, variations, featured prints, special prints, releases, treatments, prices, and retained source data MUST be governed by `catalog-management`; this requirement governs only their REST representation. Each operation MUST check the caller's scope first, then catalog readiness, then the identifier: a malformed identifier MUST return `400` with string `errors.detail`. An identifier is malformed unless it is a UUID in its 36-character hyphenated hexadecimal form, in either letter case, and a well-formed identifier absent from a ready catalog MUST return `404`.

Oracle-card detail MUST contain the following fields and wire types under `data`: UUID-string `id`; string `name`; string arrays `face_names`, `keywords`, and `color_identity`; integer `print_count`, `standard_family_print_count`, and `face_count`; UUID-string-or-null `featured_print_id`; string-or-null `image_uri`, `thumbnail_uri`, `scryfall_uri`, `mana_cost`, `type_line`, `released_at`, and `released_at_display`; string `oracle_text`; symbol-object arrays `mana_symbols` and `color_identity_symbols`; Oracle-text line and segment arrays `oracle_text_lines` and `oracle_text_segments`; boolean `is_released`; `released` or `preview` string `release_status`; a legality-object array `legalities`; a card-face object array `card_faces`; object `payload`; ISO 8601 date-time-string-or-null `catalog_data_as_of`, a UTC instant with offset `+00:00`; and string-or-null `catalog_data_as_of_display`. `catalog-management` governs the meaning of the catalog data date.

Grouped-print `data` MUST contain UUID-string `oracle_card_id`, UUID-string-or-null `featured_print_id`, a `print_families` array, and a `special_prints` array of print representations. Each family object MUST contain UUID-string-or-null `root_print_id`, object `base_print`, and a `variations` array of print representations.

Every print representation MUST contain UUID-string `id` and `oracle_card_id`; string `name`, `set_code`, `set_name`, and `collector_number`; string arrays `face_names`, `available_finishes`, and `treatment_labels`; string-or-null `released_at`, `released_at_display`, `set_type`, `parent_set_code`, `standard_release_root_code`, `type_line`, `mana_cost`, `thumbnail_uri`, `layout`, `rarity`, `image_uri`, `icon_svg_uri`, `scryfall_uri`, `printed_text`, and `flavor_text`; symbol-object arrays `mana_symbols` and `color_identity_symbols`; object `prices` with decimal-string-or-null values and object `prices_display` with localized-string-or-null values; booleans `is_released`, `is_standard_family_print`, `is_variation`, and `is_special_print`; `released` or `preview` string `release_status`; UUID-string-or-null `variation_of_print_id` and `variation_root_print_id`; integer `face_count`; and a card-face object array `card_faces`. Every card-face object MUST contain integer `index`; string `name`; string-or-null `mana_cost`, `type_line`, `oracle_text`, `image_uri`, `modal_image_uri`, and `thumbnail_uri`; a symbol-object array `mana_symbols`; an Oracle-text line array `oracle_text_lines`; and an Oracle-text segment array `oracle_text_segments`. An individual print detail MUST additionally contain string-valued object `purchase_links` and object `payload`.

An Oracle-text line object MUST contain boolean `blank?`, string `text`, and an array `segments`; `oracle_text_segments` MUST be an array of those segment arrays. A segment MUST be either a text object with string `kind=text` and string `text` or a symbol object with string `kind=symbol` and object `token`. A symbol object MUST contain string `symbol`, string-or-null `svg_uri` and `english`, boolean `represents_mana`, and number-or-null `cmc`. A legality object MUST contain string `key`, `label`, `status`, and `display_status`.

#### Scenario: Read an Oracle-card detail
- **WHEN** a caller with `catalog:read` requests an existing Oracle-card identifier while the catalog is ready
- **THEN** the system returns `200` with the Oracle-card detail under `data`

#### Scenario: Read the catalog data date
- **WHEN** a caller with `catalog:read` requests an existing Oracle-card identifier while the latest completed catalog import recorded a source update time
- **THEN** the Oracle-card detail carries that instant as `catalog_data_as_of` and its localized date as `catalog_data_as_of_display`, and both are `null` when no source update time is recorded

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

### Requirement: Locale-Aware Additive Presentation Fields
The system SHALL retain machine-readable raw dates and decimal price strings while adding localized display strings. For an authenticated API actor with a saved locale, the saved locale MUST take precedence over request language preferences when rendering catalog and collection display fields.

#### Scenario: Prefer the saved actor locale
- **WHEN** an authenticated actor's saved locale differs from the request's `Accept-Language` preference
- **THEN** localized date and currency display fields use the saved locale while the corresponding raw fields remain unchanged

### Requirement: Grouped Collection Representation
Card list, read, create, and update responses SHALL use a `data` envelope containing collection summaries supplied by `collection-management`; that capability owns grouping, copy identity, finish and condition meaning, and valuation calculation. `GET /api/v1/cards` MUST return an array of summaries, while the item, create, and update operations MUST return one summary object.

Each summary MUST contain UUID-string `id`; UUID-string-or-null `catalog_print_id`; string `name`; `mtg`, `pokemon`, `lorcana`, `yugioh`, or `other` string `game`; string-or-null `set_code`, `collector_number`, and `notes`; integers `copy_count` and `quantity`; `unknown`, `nonfoil`, `foil`, or `etched` string `finish`; `mint`, `near_mint`, `light_played`, `moderately_played`, `heavily_played`, or `damaged` string `condition`; decimal-string-or-null `unit_price_usd` and `estimated_value_usd`; localized-string-or-null `unit_price_usd_display` and `estimated_value_usd_display`; and `priced`, `missing_finish`, `missing_price`, or null `valuation_status`. `quantity` MUST remain a wire-compatibility alias with the same integer value as `copy_count`.

#### Scenario: Read a grouped card summary
- **WHEN** a caller with `cards:read` sends `GET /api/v1/cards/{id}` for an owned card identifier
- **THEN** the system returns `200` with one grouped summary under `data` and equal `copy_count` and `quantity` values

#### Scenario: Read collection valuation fields
- **WHEN** collection management supplies raw or localized valuation values for a summary
- **THEN** the API serializes raw values as decimal strings or null and localized values as strings or null without replacing one representation with the other

### Requirement: Collection Card Creation Contract
The system SHALL accept `POST /api/v1/cards` with a required top-level `card` object. The create transport MUST require integer `quantity` and `unknown`, `nonfoil`, `foil`, or `etched` string `finish` fields inside that object. It MUST permit optional UUID-string-or-null `catalog_print_id`; `mtg`, `pokemon`, `lorcana`, `yugioh`, or `other` string `game`; string-or-null `name`, `set_code`, `collector_number`, and `notes`; and `mint`, `near_mint`, `light_played`, `moderately_played`, `heavily_played`, or `damaged` string `condition`. The transport MUST permit `game` and `condition` to be omitted. `collection-management` owns their defaults, conditional identity requirements, finish availability, copy creation, and resulting summary.

#### Scenario: Return a created collection summary
- **WHEN** a caller with `cards:write` posts a create document accepted by collection management
- **THEN** the system returns `201` with a `Location` header and the resulting collection summary under `data`

#### Scenario: Pass omitted optional create fields
- **WHEN** a caller supplies `quantity` and `finish` but omits `game` or `condition`
- **THEN** the API passes those fields as omitted to collection management rather than requiring transport-level values

#### Scenario: Reject a collection-invalid create document
- **WHEN** a caller supplies a top-level `card` object whose values collection management rejects
- **THEN** the system returns `422` with field-specific message arrays under `errors`

#### Scenario: Omit the create card wrapper
- **WHEN** a caller sends `POST /api/v1/cards` without the required top-level `card` object
- **THEN** the system returns `400` with string `errors.detail`

### Requirement: PUT and PATCH Partial-Merge Compatibility
The system MUST expose both `PATCH /api/v1/cards/{id}` and `PUT /api/v1/cards/{id}` as wire-compatible update operations. Each request MUST contain a top-level `card` object and MUST permit every field inside that object to be omitted. Supported inner fields and their wire types MUST be UUID-string-or-null `catalog_print_id`; integer `quantity`; `mtg`, `pokemon`, `lorcana`, `yugioh`, or `other` string `game`; string-or-null `name`, `set_code`, `collector_number`, and `notes`; `unknown`, `nonfoil`, `foil`, or `etched` string `finish`; and `mint`, `near_mint`, `light_played`, `moderately_played`, `heavily_played`, or `damaged` string `condition`. For both verbs, omission MUST mean that the client supplied no value for that field; it MUST NOT request nulling or full-replacement clearing. `collection-management` owns merge behavior, validation against the resulting state, atomicity, and the returned summary.

#### Scenario: Partially update with PATCH
- **WHEN** a caller with `cards:write` sends `PATCH /api/v1/cards/{id}` for an owned card with only `notes` supplied
- **THEN** the system returns `200`, changes `notes`, preserves every omitted field, and returns the updated grouped summary under `data`

#### Scenario: Partially update with PUT
- **WHEN** a caller with `cards:write` sends `PUT /api/v1/cards/{id}` for an owned card with only `notes` supplied
- **THEN** the system returns `200`, changes `notes`, preserves every omitted field, and returns the same partial-merge representation used by `PATCH`

#### Scenario: Submit an empty partial-update object
- **WHEN** a caller with `cards:write` sends either update verb with an empty `card` object for an owned valid card
- **THEN** the system returns `200` with the existing grouped state rather than clearing fields or rejecting omitted mutable fields

#### Scenario: Reject an invalid resulting update state
- **WHEN** a caller supplies a top-level `card` object with update fields that make the resulting card state invalid
- **THEN** both update verbs return `422` with the same field-error envelope

#### Scenario: Omit the update card wrapper
- **WHEN** a caller sends either update verb without the required top-level `card` object
- **THEN** the system returns `400` with string `errors.detail`

### Requirement: Collection Deletion Transport
The system SHALL expose `DELETE /api/v1/cards/{id}` and delegate the owner-visible identifier and deletion semantics to `collection-management`.

#### Scenario: Delete a grouped card
- **WHEN** a caller with `cards:write` deletes an owned grouped card identifier
- **THEN** the system returns `204` with an empty response body after collection management accepts the deletion

#### Scenario: Delete an absent or hidden group
- **WHEN** a caller with `cards:write` deletes a nonexistent or another user's grouped card identifier
- **THEN** the system returns `404` with `errors.detail`

### Requirement: Administrator Catalog Import Contract
The system SHALL accept `POST /api/v1/admin/catalog/mtg/import` with required top-level string `source`, optional boolean `force`, and optional string-or-null `from_file` and `sets_from_file`. `source` MUST be the wire value `seed` or `snapshot`; omitted `force` MUST be represented to the operation owner as `false`. The `analytics-and-operations` capability owns import validation, scheduling, conflicts, audit linkage, and job lifecycle. An accepted request MUST return `202` with its normalized job summary under `data`; a rejected request MUST return `422` with field-specific message arrays under `errors`.

The job summary MUST contain integer `id`, `attempt`, and `max_attempts`; string `domain`, `domain_label`, `operation`, `operation_label`, `queue`, `worker`, `state`, and `state_label`; string-or-null `source_kind` and `last_error`; boolean `conflict`; and date-time-string-or-null `inserted_at`, `scheduled_at`, `attempted_at`, `cancelled_at`, `completed_at`, and `discarded_at`.

The same summary MUST contain UUID-string-or-null `import_id`; string-or-null `import_status`, `import_error_summary`, and `import_warning_summary`; date-time-string-or-null `import_started_at`, `import_finished_at`, `import_source_updated_at`, and `import_sets_updated_at`; and integer-or-null `import_card_count`, `import_oracle_count`, `import_print_count`, `import_set_count`, and `import_skipped_count`. It MUST also contain UUID-string-or-null `pricing_refresh_id`; string-or-null `pricing_refresh_status` and `pricing_refresh_error_summary`; date-time-string-or-null `pricing_refresh_started_at` and `pricing_refresh_finished_at`; and integer-or-null `pricing_refresh_matched_print_count`, `pricing_refresh_updated_print_count`, and `pricing_refresh_missing_print_count`. Every nullable audit field MUST remain present with JSON null when no linked audit result exists.

#### Scenario: Return an accepted import summary
- **WHEN** an administrator with `catalog:admin` submits an import request accepted by analytics and operations
- **THEN** the system returns `202` with the complete job summary under `data`

#### Scenario: Reject an unsupported import source
- **WHEN** an authorized administrator submits a source other than `seed` or `snapshot`
- **THEN** the system returns `422` with a field error under `errors.source_kind`

#### Scenario: Default an omitted force flag at the transport boundary
- **WHEN** an authorized administrator omits `force`
- **THEN** the API passes `false` to analytics and operations for that field

### Requirement: Interactive API Documentation
The application SHALL serve an interactive documentation page at `GET /api/docs` and the public OpenAPI document it renders at `GET /api/openapi`, both without authentication. The document MUST describe exactly the public REST operations the application implements, with an OAuth 2.0 authorization-code security scheme naming the application's authorization and token endpoints and the public scopes. The page MUST authorize through the registered documentation client using the authorization-code grant with S256 PKCE and the issuer-relative callback `{issuer}/api/docs/oauth2-redirect`, which the application MUST serve. It MUST NOT use a client secret, and it MUST NOT place a token in browser storage or a URL. The callback MUST return the authorization result only to the documentation page that opened it.

#### Scenario: Read the public document anonymously
- **WHEN** an unauthenticated caller requests `GET /api/openapi`
- **THEN** the application returns the public OpenAPI document containing the implemented public REST operations and the authorization-code security scheme, and no browser-session or protocol route

#### Scenario: Authorize from the documentation page
- **WHEN** a signed-in user authorizes the documentation page with `catalog:read`
- **THEN** the page completes the authorization-code flow with an S256 code challenge through `{issuer}/api/docs/oauth2-redirect`, redeems the code without a client secret, and calls a catalog read with the resulting bearer token

#### Scenario: Refresh the documentation page
- **WHEN** a browser directly requests or refreshes `/api/docs` or its callback path
- **THEN** the application serves the documentation page or callback rather than the browser application shell or an API error

#### Scenario: Keep documentation tokens out of storage
- **WHEN** the documentation page has completed authorization and called an operation
- **THEN** no access token, refresh token, authorization code, or code verifier remains in Local Storage, Session Storage, IndexedDB, the page URL, or the history entries

#### Scenario: Open the callback without its documentation page
- **WHEN** a browser opens `{issuer}/api/docs/oauth2-redirect` in a window that has no documentation-page opener
- **THEN** the application shows a static instruction to return to the documentation page and delivers the authorization result nowhere

### Requirement: Administrator Catalog Import Execution
The application SHALL map `POST /api/v1/admin/catalog/mtg/import` as a literal route ahead of the `/api/v1` fallback, keeping the administrator catalog import contract. The `catalog:admin` scope check MUST run first and the internal-administrator check second, each with its existing envelope.

- **Request binding.** The body MUST bind loosely as a raw JSON object, so a loosely typed value is normalized rather than rejected by the binder. An empty body, JSON `null`, or a JSON value that is not an object MUST fail with `422` under `errors.source_kind`. Malformed JSON MUST return `400` with string `errors.detail`. A request that carries a non-JSON `Content-Type` MUST return `415` with string `errors.detail`, and a body over 16 KiB MUST return `413` with string `errors.detail`; a request with no `Content-Type` is read as JSON, so an empty one fails with `422` under `errors.source_kind`.
- **Request normalization.** `source` MUST be trimmed and lowercased before it is checked against `seed` and `snapshot`. A missing or unsupported source fails under `errors.source_kind`. `force` MUST be true only for JSON `true`, the string `"true"`, the string `"1"`, or the number `1`; any other value, or omission, is false. `from_file` and `sets_from_file` MUST be trimmed, and a blank or non-string value is treated as absent.
- **Server-local paths.** Each present file path MUST be absolute and MUST canonicalize, with symbolic links resolved, to a regular file inside the directory configured as `Catalog:ImportDirectory`. Otherwise, or when no import directory is configured, the request fails with `422` under the field's own name, `errors.from_file` or `errors.sets_from_file`. Files are accepted only for `snapshot`; a file path on a `seed` request fails with `422` under the field's own name.
- **Accepted response.** An accepted request returns `202` with the complete job summary under `data`. The summary's `id` MUST be the job identity from `grimoire_operations.jobs`, and `worker` MUST be the job kind, such as `catalog.refresh`. When incomplete work already exists in the request's partition, the response MUST still be `202`, carrying the existing job's summary with `conflict` true and that job's arguments unchanged.
- **Summary values.** `domain` and `domain_label` MUST be `card_data` and `Card Data` for `catalog.refresh`, and `pricing` and `Pricing` for `catalog.pricing_refresh`. `operation` MUST be `catalog_refresh` or `pricing_refresh`. `operation_label` MUST be `Seed refresh`, `Snapshot refresh`, or `Catalog refresh` by source kind, or `Pricing refresh`. `state_label` MUST be `Queued`, `Scheduled`, `Running`, `Retryable`, `Completed`, `Cancelled`, or `Discarded` for the states `available`, `scheduled`, `executing`, `retryable`, `completed`, `cancelled`, and `discarded`.
- **Documented contract.** The public OpenAPI document MUST describe the request body with a `CatalogImportRequest` schema and the `202` response with a `CatalogRefreshJobSummary` schema that lists every job-summary field of the administrator catalog import contract with its wire type and nullability. This includes every `import_*` and `pricing_refresh_*` field, and a `domain` enumeration of `card_data` and `pricing`.

#### Scenario: Return the job identity
- **WHEN** an internal administrator with `catalog:admin` submits `{"source": "snapshot"}`
- **THEN** the application returns `202` with a summary whose `id` is the new `grimoire_operations.jobs` row's id, whose `worker` is `catalog.refresh`, whose `operation_label` is `Snapshot refresh`, whose `state_label` is `Queued`, and whose `conflict` is false

#### Scenario: Reuse incomplete import work
- **WHEN** an administrator submits a snapshot import with `force` true while a snapshot refresh without force is still incomplete
- **THEN** the application returns `202` with the existing job's summary, `conflict` true, and the existing job's `force` argument still false

#### Scenario: Check the scope before administrator status
- **WHEN** a caller who is neither granted `catalog:admin` nor an internal administrator calls the import
- **THEN** the application returns the `403` `insufficient_scope` envelope with `catalog:admin` in `errors.required_scopes`, not the administrator-required envelope

#### Scenario: Normalize loosely typed request values
- **WHEN** an administrator submits `source` as `" Snapshot "`, `force` as `"yes"`, and `from_file` as a blank string
- **THEN** the application accepts a snapshot import with `force` false and no card file

#### Scenario: Submit an import body that is not an object
- **WHEN** an administrator submits an empty body (with a JSON `Content-Type` or none), JSON `null`, or a JSON array to the import
- **THEN** the application returns `422` with a message array under `errors.source_kind` and enqueues nothing

#### Scenario: Submit malformed JSON or another media type
- **WHEN** an administrator submits a body that is not valid JSON, or a form-encoded body
- **THEN** the application returns `400` or `415` respectively, each with string `errors.detail`, and enqueues nothing

#### Scenario: Submit an oversized import body
- **WHEN** an administrator submits an import body over 16 KiB
- **THEN** the application returns `413` with string `errors.detail` before validation, and enqueues nothing

#### Scenario: Refuse a path outside the import directory
- **WHEN** an administrator submits a snapshot import whose `sets_from_file` is relative, names a directory, or resolves through a symbolic link to a file outside `Catalog:ImportDirectory`
- **THEN** the application returns `422` with a message array under `errors.sets_from_file` and enqueues nothing

#### Scenario: Refuse a file on a seed request
- **WHEN** an administrator submits `{"source": "seed", "from_file": "/imports/cards.json"}` and that file exists in the import directory
- **THEN** the application returns `422` with a message array under `errors.from_file` and enqueues nothing

#### Scenario: Document the complete job summary
- **WHEN** a client reads the application's public OpenAPI document
- **THEN** the import operation's request body references `CatalogImportRequest`, and its `202` response references `CatalogRefreshJobSummary`, which lists every job-summary field of the administrator catalog import contract, including the `pricing_refresh_*` fields, and a `domain` enumeration of `card_data` and `pricing`

### Requirement: Collection Card Wire Contract

The six `/api/v1/cards` operations SHALL be literal routes that take precedence over the versioned not-found fallback, and SHALL apply their checks in this order: OAuth scope; then the collection availability check; then, for create and update, the request media type and the body envelope (valid JSON, a top-level object, and a present `card` member); then the card identifier; then ownership; then, for update, the type of the `card` member; then field validation. A malformed body with a missing, invalid, or under-scoped token therefore answers `401` or `403`, never `400`.

- **Body:** a body that is not valid JSON, a top-level value that is not an object, and a missing `card` member MUST answer `400` with `errors.detail` `Bad Request`. A present `card` member that is `null` or not an object MUST answer the same `400` on create, and on update only after the identifier and ownership checks, so an absent or another owner's card answers `404`. A request whose `Content-Type` is present and is not JSON MUST answer `415` with an `errors.detail` message. A request without a `Content-Type` SHALL be read as JSON.
- **Identifier:** only the 36-character hyphenated UUID form, in either letter case, SHALL identify a card. Any other identifier MUST answer `400` with `errors.detail` `Bad Request`. An absent card and another owner's card MUST answer the same `404` body and headers.
- **Casting:** members of `card` other than the collection fields, including `id`, `user_id`, and `copy_count`, SHALL be ignored. An empty string SHALL cast to the field's default: `game` `mtg`, `finish` `unknown`, `condition` `near_mint`, and no value for every other field. `quantity` SHALL accept a JSON integer or a string holding a base-10 integer, which casts to that integer before the positive-integer rule applies; other values fail with `is invalid`. Text fields SHALL accept JSON strings or `null`; other values fail with `is invalid`.
- **Validation:** field failures MUST answer `422` with `errors` mapping each field to its messages.
- **Conflict:** a create, update, or delete whose deadlock retry is exhausted MUST answer `409` with `errors.detail` `Conflict` and write nothing.
- **Availability:** when the collection or catalog shape is not current, every operation MUST answer `503` with an `errors.detail` message and write nothing.
- **Documentation:** the public OpenAPI document SHALL describe PATCH and PUT as two operations with distinct operation identifiers sharing one update request schema whose fields are all optional, SHALL describe create with a separate request schema requiring `quantity` and `finish`, and SHALL declare the `400`, `401`, `403`, `404`, `409`, `415`, `422`, and `503` outcomes the operations can return.

#### Scenario: Missing card wrapper on update

- **WHEN** a client with `cards:write` sends PATCH for another owner's card with a body lacking `card`
- **THEN** the API answers `400` before reading the card

#### Scenario: Null card member on update of an absent card

- **WHEN** a client with `cards:write` sends PATCH with `card` set to `null` for a card identifier that names no card of the actor
- **THEN** the API answers `404`, the same as for another owner's card

#### Scenario: Null card member on update of an owned card

- **WHEN** a client with `cards:write` sends PATCH with `card` set to `null` for one of the actor's cards
- **THEN** the API answers `400` with `errors.detail` `Bad Request` and writes nothing

#### Scenario: Malformed card identifier

- **WHEN** a client with `cards:read` requests a card whose identifier is not a hyphenated UUID
- **THEN** the API answers `400` with `errors.detail` `Bad Request`

#### Scenario: Missing scope before ownership

- **WHEN** a client without `cards:write` deletes any card identifier
- **THEN** the API answers `403` before reading any card

#### Scenario: Form-encoded body

- **WHEN** a client sends a create with a form-encoded `Content-Type`
- **THEN** the API answers `415` and writes nothing

#### Scenario: Owner field in the body

- **WHEN** a client creates a card with a `user_id` naming another user
- **THEN** the card belongs to the authenticated actor

#### Scenario: String quantity

- **WHEN** a client creates a card with quantity `"3"`
- **THEN** the API creates three copies

#### Scenario: Collection shape not current

- **WHEN** a client calls a collection operation while the collection shape is absent or incompatible
- **THEN** the API answers `503` and writes nothing

#### Scenario: Inspect the documented update operations

- **WHEN** the generated public OpenAPI document is inspected
- **THEN** PATCH and PUT on `/api/v1/cards/{id}` have distinct operation identifiers, share an update schema with all fields optional, and create uses a separate schema requiring `quantity` and `finish`

### Requirement: MTG Card Rules Support Contract
The system SHALL expose the catalog rules support read model of catalog-management "Card Rules Support Read Model" through four bearer operations, each requiring `catalog:read`:

- `GET /api/v1/catalog/mtg/cards/{id}/rules-support` for one Oracle card;
- `GET /api/v1/catalog/mtg/rules-support/formats` for every format;
- `GET /api/v1/catalog/mtg/rules-support/formats/{format}` for one format;
- `GET /api/v1/catalog/mtg/rules-support/formats/{format}/cards` for one format's cards.

Each operation MUST check the caller's scope first, then catalog readiness, then its parameters, then rules support availability, and then the card for the card operation or the format snapshot for the format operations. An identifier MUST follow the malformed-identifier rule of "MTG Catalog Detail and Print Contracts". `{format}` MUST be one of the thirteen lowercase legality keys of the catalog's legality list, and any other value MUST return `404` with string `errors.detail`. The card list MUST accept optional `status` (`covered`, which includes verified cards, `verified`, `not_supported`, `stale`, or `not_assessed`; absent or empty means `not_supported`), optional `blocker` (at most 200 code points; a `kind:code` key, split at its first colon and matched case-sensitively, whose kind is `capability`, `keyword`, `production`, `characteristic`, `catalog`, or `reason` and whose code is not empty, allowed when `status` is absent, empty, or `not_supported`; empty means none), and `page`, bound as catalog search binds it with twenty cards per page; a `status` or `blocker` outside those rules, or either one repeated, MUST return `400` with string `errors.detail`. While rules support is unavailable, each operation MUST return `503` with string `errors.detail` and string `errors.reason` naming the read model's reason, where the reason is `manifest_missing`, `manifest_malformed`, `manifest_version_mismatch`, or `snapshot_failed`.

Every success MUST carry a `provenance` object with string `parser_version` and `grammar_digest`, taken from the manifest header; ISO 8601 date-time-string-or-null `catalog_data_as_of`; and localized-string-or-null `catalog_data_as_of_display`, which follows "Locale-Aware Additive Presentation Fields". A blocker object MUST contain string `key`, `kind` (`capability`, `keyword`, `production`, `characteristic`, `catalog`, or `reason`), `code`, and `label`, and a string array `rules` holding a capability blocker's rule numbers and empty for every other kind, and in an every-format or one-format result also integer `cards`.

- **Card support** `data` MUST contain UUID-string `oracle_card_id`; string `name`; `verified`, `covered`, or `not_supported` string `tier`; `current`, `stale`, or `not_assessed` string `assessment`; `not_commander_legal`, `not_in_seed`, or null `not_assessed_reason`; `complete`, `partial`, `failed`, or null `outcome`, null unless `current`; a `catalog_blocker` object with string `code` and `label`, or null; a `tier_reasons` array of objects with string `code` and `label` and string-or-null `detail`; a `blockers` array; a `faces` array of objects with integer `index`, string-or-null `name`, and a `reasons` array of objects with string `code` and `label`, string-or-null `capability`, `capability_label`, `detail`, and `excerpt`, and integer-or-null `start` and `end`, holding every face of a `current` card and no face otherwise; and `provenance`.
- **Format counts** MUST contain string `key` and `label` and integer `legal_cards`, `covered_cards` (covered and verified cards), `verified_cards` (a subset of `covered_cards`), `not_supported_cards`, `stale_cards`, and `not_assessed_cards`; `covered_cards`, `not_supported_cards`, `stale_cards`, and `not_assessed_cards` sum to `legal_cards`.
- **Every format** `data` MUST contain `provenance` and a `formats` array in legality-list order, each holding the format counts and `top_capability_blockers` and `top_other_blockers` arrays of at most five each, the first holding only `capability` blockers and the second every other kind.
- **One format** `data` MUST contain `provenance`, a `format` object of format counts, and ranked `capability_blockers` and `other_blockers` arrays, and no per-capability or per-keyword counts.
- **Card list** MUST return a `data` array ordered by invariant-lowercased name compared ordinally, then Oracle ID, of objects with UUID-string `oracle_card_id`, string `name`, `tier`, and `assessment`, and a `blockers` array holding the card's first three blockers in ordinal key order, plus a `meta` object with integer `page`, `page_size`, `total_entries`, and `total_pages`, boolean `has_more`, integer-or-null `next_page`, and the `provenance` object, since `data` is an array.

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

### Requirement: Collection Export Contract
The system SHALL expose `GET /api/v1/collection/export/{format}` ahead of the versioned not-found fallback, under the shared bearer policy for `cards:read`, with `{format}` matching only the export formats the `collection-portability` capability registers (`grimoire-backup` and `manabox-csv`); any other value MUST fall to the versioned not-found fallback's `404` envelope during routing, for any caller, before the bearer policy runs. It SHALL pass the authenticated internal user to that capability's export pipeline and SHALL answer `200` with that owner's collection as the named format's file, with the format's `Content-Type`, `Content-Disposition: attachment` and the format's file name, and `Cache-Control: no-store`, streamed without buffering the whole file: for `grimoire-backup`, one Grimoire collection backup, version 1, as `application/vnd.grimoire.collection-backup+json` named `grimoire-YYYY-MM-DD.grimoirebackup`; for `manabox-csv`, the ManaBox CSV export as `text/csv; charset=utf-8` named `grimoire-manabox-YYYY-MM-DD.csv`. It SHALL check the scope first and collection availability second, both before any byte of the body is sent: a missing or invalid token MUST answer the `401` `invalid_token` envelope, a token without `cards:read` the `403` `insufficient_scope` envelope naming it, and an unavailable collection `503` with string `errors.detail`. It SHALL take no query parameters and SHALL ignore any it receives. The public OpenAPI document SHALL describe the operation with the `format` path parameter as an enumeration of the registered ids, the `cards:read` scope, a `200` response of both media types, and the `401`, `403`, `404`, and `503` outcomes.

#### Scenario: Export with a bearer token
- **WHEN** a caller with `cards:read` sends `GET /api/v1/collection/export/grimoire-backup`
- **THEN** the system answers `200` with a version 1 backup holding exactly that caller's copies and the attachment headers

#### Scenario: Export ManaBox CSV with a bearer token
- **WHEN** a caller with `cards:read` sends `GET /api/v1/collection/export/manabox-csv`
- **THEN** the system answers `200` with `text/csv; charset=utf-8`, the file name `grimoire-manabox-YYYY-MM-DD.csv`, and the ManaBox CSV header as the first line

#### Scenario: Export an unknown format
- **WHEN** a caller with `cards:read`, or a caller with no token, sends `GET /api/v1/collection/export/zip`
- **THEN** the system answers the versioned `404` envelope and reads no collection data

#### Scenario: Export without the scope
- **WHEN** a caller whose token has `cards:write` but not `cards:read` sends the export
- **THEN** the system answers `403` with `errors.required_scopes` holding `cards:read`, and sends no file

#### Scenario: Export with a browser session only
- **WHEN** a browser with a valid application session cookie and no bearer token sends the export
- **THEN** the system answers the `401` `invalid_token` envelope

#### Scenario: Export while the collection is unavailable
- **WHEN** a caller with `cards:read` sends the export while the collection shape is not current
- **THEN** the system answers `503` with `errors.detail` and no file byte
