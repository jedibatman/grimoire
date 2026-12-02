## MODIFIED Requirements

### Requirement: Catalog Browse, Search, And Detail Experience
The Vue application SHALL provide signed-in catalog routes at `/catalog/mtg/cards`, `/catalog/mtg/cards/:id`, and `/catalog/mtg/prints/:id`, and `/catalog` SHALL redirect to the list.

- **List route:** browse and search, set, rarity, color, and type filters drawn from the offered options, keyword filters taken only from the URL `keywords[]` values and shown as "Keyword" chips, every filter removable individually or together, and pages of twenty results with previous and next controls.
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

#### Scenario: Open the catalog from a glossary link
- **WHEN** a user follows a glossary link to `/catalog/mtg/cards` carrying two `keywords[]` values
- **THEN** the list shows one removable "Keyword" chip per value and only matching results, the back-to-search control from a result restores both keywords, and clearing filters removes them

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

### Requirement: Bounded Frontend Payload And Browser Storage
The production frontend build SHALL keep initial JavaScript at or below 250 KiB gzip, the lazy catalog route group at or below 150 KiB gzip, the lazy accounts route group at or below 60 KiB gzip, the lazy `admin` route group at or below 60 KiB gzip, the lazy `collection` route group at or below 60 KiB gzip, the lazy `decks` route group at or below 120 KiB gzip, the lazy `analytics` route group at or below 60 KiB gzip, the lazy `playtest` route group at or below 80 KiB gzip, and the lazy `glossary` route group at or below 40 KiB gzip, excluding images. The browser application MUST NOT place tokens, passwords, client secrets, or session material in Local Storage, Session Storage, IndexedDB, or URLs, and MUST NOT place a playtest session handle in Local Storage, IndexedDB, or URLs. The only permitted persistent browser-storage entry is the Local Storage theme preference `grimoire:theme`, holding `light` or `dark`; system mode removes it. The only permitted Session Storage entry is `grimoire:playtest`, holding JSON with exactly a deck identifier and a playtest session handle; the handle is an owner-bound lookup key, not a credential or session material.

#### Scenario: Check release bundle budgets
- **WHEN** the production bundle report is evaluated in validation
- **THEN** initial, catalog, accounts, admin, collection, decks, analytics, playtest, and glossary JavaScript remain within their gzip budgets, and every emitted deck, analytics, playtest, and glossary chunk belongs to a budgeted group

#### Scenario: Inspect browser storage
- **WHEN** any release browser test completes
- **THEN** Local Storage holds at most the `grimoire:theme` entry with a permitted value, Session Storage holds at most the `grimoire:playtest` entry with exactly a deck identifier and a session handle, IndexedDB is empty, storage and the current URL contain no identity secret or token material, and the URL contains no playtest session handle

## ADDED Requirements

### Requirement: Mechanic Glossary Experience
The Vue application SHALL provide a lazy `glossary` feature with signed-in routes `/glossary` and `/glossary/:id`, and the application header SHALL show a "Glossary" link to `/glossary` for every signed-in user. The feature MUST read only through the app-owned API adapter and the generated application contract, and MUST add no dependency.

- **List route:** a labelled search field limited to 100 characters, a kind choice (all, keyword abilities, keyword actions) as a native radio group, and an engine status select. The search text, kind, and status MUST live in the URL as `q`, `kind`, and `status`, so refresh and shared links restore them; the adapter MUST send the URL's `status` as the API's `engine_status` with the same value; typing MUST update the URL at most once per 300 milliseconds and replace, not push, history entries. Results MUST be a list whose items each show the name as a link to the detail route, the kind, the rule number, the engine status as text, the coverage as "covered of total cards" or "Coverage unknown", and, during a search, what matched. The result count MUST be announced in a polite live region.
- **Detail route:** the name as the page's only level-one heading; kind, rule number, and the edition the text comes from; the engine status with a one-sentence explanation of what it means, `no_capability_needed` labelled "No engine support needed" and a statement that it does not mark any card as supported; the parser recognition; the capabilities with their presence; the coverage; a "Rules" section listing each rule's number and text in order, keeping the line breaks between a rule's text and its continuation lines, with each example set apart and labelled "Example" once, the stored text's leading `Example:` removed for display; and up to 12 example cards, each a link to its catalog Oracle detail with its thumbnail or an unavailable-image state and the card name as text. A link "Browse all N cards in the catalog", where N is the keyword-filtered catalog browse total of the example cards (not the Commander coverage total), MUST open `/catalog/mtg/cards` with one `keywords[]` value per catalog keyword name of the mechanic.
- **States:** both routes render loading, unexpected-error with a keyboard-operable retry, and empty-search states; the list route renders a validation message and sends no request while `q` is longer than 100 characters; the detail route renders a not-found state for an unknown identifier. Each rules state other than `available` replaces the results with its own message, keeping the page's heading and controls: `no_ruleset` and `no_text` explain that the owner loads the rules text with `pnpm rules:ingest --file <name>` from a hand-downloaded file, and `unavailable` explains that `migrate` must run. The detail route shows the same message for a `404` that carries such a state, and its not-found state otherwise. An unavailable catalog shows the catalog state in place of the example cards. While a read waits for the coverage counts, the loading state says so; unavailable coverage shows "Coverage unknown".
- **Text safety:** rule text, examples, and names MUST render as text, never as HTML.
- **Layout:** at 390 pixels every route is a single column with no horizontal scrolling, long rule numbers and words wrap, and the search field, kind choice, and status select stay visible above the results.

#### Scenario: Open the glossary from the header
- **WHEN** a signed-in user selects "Glossary" in the header
- **THEN** `/glossary` lists every mechanic of the loaded edition with its kind, rule number, engine status, and coverage

#### Scenario: Search and share
- **WHEN** a user types a query, chooses keyword actions, refreshes, and opens the shared URL in a new tab
- **THEN** both tabs show the same query, kind, and results, and the result count is announced

#### Scenario: Study a mechanic
- **WHEN** a user opens a mechanic after a synthetic edition was ingested
- **THEN** the detail shows the synthetic rule texts in order with labelled examples, the engine status and its explanation, the coverage, and example cards that link to catalog detail

#### Scenario: Browse the catalog by mechanic
- **WHEN** a user follows "Browse all N cards in the catalog" from a mechanic with two catalog keyword names
- **THEN** the catalog list opens with both "Keyword" chips and the same total the link named

#### Scenario: Glossary before any rules ingest
- **WHEN** a user opens the glossary, or a saved mechanic link, while no completed ruleset exists
- **THEN** both routes keep their heading, show no results or rule text, and explain how the owner loads the rules text

#### Scenario: Use the glossary with a keyboard at phone width
- **WHEN** a keyboard-only user at a 390-pixel viewport searches, changes the kind, opens a mechanic, and follows an example card
- **THEN** focus stays visible and in a logical order, there is no horizontal scrolling, and axe reports no serious or critical finding in any of the accessibility matrix's three color schemes: light, dark, and a stored choice that contradicts the operating system setting

#### Scenario: Render markup-like rule text
- **WHEN** a synthetic rule text contains angle brackets and an ampersand
- **THEN** the detail shows those characters literally and adds no element
