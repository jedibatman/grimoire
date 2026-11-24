## MODIFIED Requirements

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
