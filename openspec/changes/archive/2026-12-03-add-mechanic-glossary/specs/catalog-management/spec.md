## MODIFIED Requirements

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
