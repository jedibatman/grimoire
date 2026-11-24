## ADDED Requirements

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
