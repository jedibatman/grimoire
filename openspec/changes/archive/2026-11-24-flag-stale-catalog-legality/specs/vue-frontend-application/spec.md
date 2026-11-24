## MODIFIED Requirements

### Requirement: Catalog Browse, Search, And Detail Experience
The Vue application SHALL provide signed-in catalog routes at `/catalog/mtg/cards`, `/catalog/mtg/cards/:id`, and `/catalog/mtg/prints/:id`, and `/catalog` SHALL redirect to the list.

- **List route:** browse and search, set, rarity, color, and type filters drawn from the offered options and removable individually or together, and pages of twenty results with previous and next controls.
- **Results:** each shows the card image or an unavailable-image state, release status, color identity, and total and standard-family print counts.
- **Oracle detail route:** the featured print with an enlargeable image, face selection, mana symbols, the printed-as name, type line, symbolized Oracle text, keywords, colors, localized prices, and release status. Print families nest variations beneath their base print, and special prints sit in a separate collapsed group. With no released gameplay (non-special) print it shows a release-pending explanation. Otherwise it shows a Legality region, and what that region holds depends on the Oracle detail's catalog data date (catalog-management "Catalog Data Date") and the earliest release date among the released gameplay prints that carry a release date:
  - when the catalog data date is known and its UTC date is on or before that release date, the region shows, in place of the legality list, a notice naming the catalog data date and that release date, saying the data may predate the card's release and a catalog refresh will update it;
  - otherwise, including when no released gameplay print carries a release date, the region shows the thirteen-format legality list, and states the catalog data date when it is known.
- **Print detail route:** the same view with the requested print selected.
- **Back to search:** detail and print routes carry the list's search text, page, and filters, pass them along print-family links, and offer a back-to-search control that restores the list exactly.
- **States:** every route renders loading, results, empty, not-found, and unexpected-error states, plus distinct `absent`, `incompatible`, and `not_ready` catalog states. Each catalog state explains the local action required: the `absent` and `incompatible` states name `migrate`, and the `not_ready` state names `pnpm catalog:bootstrap`. A malformed identifier renders as not found. The search field limits input to 200 characters, and longer search text from a URL shows a validation message instead of results.
- **Navigation and wording:** results navigate by stable identifiers, direct refresh works on every route, and no route presents the catalog as a bootstrap probe.

#### Scenario: Render available catalog results
- **WHEN** the generated client returns a page of catalog summaries
- **THEN** the route renders identifiable card results, the current query and filter state, and pagination controls

#### Scenario: Filter by an offered type
- **WHEN** a user selects a type option and a color option
- **THEN** the URL, the visible filter chips, and the results all reflect both filters, and clearing filters restores browse results

#### Scenario: Refresh an available catalog detail
- **WHEN** a user opens a result by its stable identifier and directly refreshes the detail URL
- **THEN** the same detail loads through the generated client without returning the application shell for an API failure

#### Scenario: Flag legality the catalog has not caught up with
- **WHEN** a user opens a card whose earliest released gameplay print was released on 2026-10-02 while the catalog data date is 2026-06-14, or is 2026-10-02 itself
- **THEN** the Legality region shows the notice naming both dates and no legality list

#### Scenario: Date the legality list
- **WHEN** a user opens a card whose earliest released gameplay print predates a known catalog data date
- **THEN** the Legality region shows the thirteen-format legality list and the catalog data date

#### Scenario: Legality with an unknown catalog data date
- **WHEN** a user opens a card with a released gameplay print while the catalog data date is unknown
- **THEN** the Legality region shows the thirteen-format legality list with no date and no notice

#### Scenario: Navigate print families
- **WHEN** a user selects a variation or special print from the Oracle detail
- **THEN** the print detail route opens with that print as the featured presentation

#### Scenario: Render a clean-database state
- **WHEN** the generated client returns the catalog-unavailable Problem Details for a `not_ready` catalog on a clean database
- **THEN** the route renders an actionable message naming `pnpm catalog:bootstrap` rather than an empty successful catalog

#### Scenario: Render a catalog that needs migration
- **WHEN** the generated client returns the catalog-unavailable Problem Details for an `absent` or `incompatible` catalog
- **THEN** the route renders a distinct actionable message for that state naming `migrate`, and does not suggest the bootstrap command

#### Scenario: Recover from a request failure
- **WHEN** a catalog request fails transiently
- **THEN** the route exposes a keyboard-operable retry action and replaces the error state after a successful retry
