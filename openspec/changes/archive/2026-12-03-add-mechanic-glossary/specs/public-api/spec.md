## MODIFIED Requirements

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
