## MODIFIED Requirements

### Requirement: Catalog Browse, Search, And Detail Experience
The Vue application SHALL provide signed-in catalog routes at `/catalog/mtg/cards`, `/catalog/mtg/cards/:id`, and `/catalog/mtg/prints/:id`, and `/catalog` SHALL redirect to the list.

- **List route:** browse and search, set, rarity, color, and type filters drawn from the offered options and removable individually or together, and pages of twenty results with previous and next controls.
- **Results:** each shows the card image or an unavailable-image state, release status, color identity, and total and standard-family print counts.
- **Oracle detail route:** the featured print with an enlargeable image, face selection, mana symbols, the printed-as name, type line, symbolized Oracle text, keywords, colors, localized prices, and release status. It shows the thirteen-format legality list when a released gameplay print exists, and otherwise a release-pending explanation. Print families nest variations beneath their base print, and special prints sit in a separate collapsed group.
- **Print detail route:** the same view with the requested print selected.
- **Back to search:** detail and print routes carry the list's search text, page, and filters, pass them along print-family links, and offer a back-to-search control that restores the list exactly.
- **States:** every route renders loading, results, empty, not-found, and unexpected-error states, plus distinct `absent`, `incompatible`, and `not_ready` catalog states. Each catalog state explains the local action required: the `absent` and `incompatible` states name `migrate`, and the `not_ready` state names `pnpm target:catalog-bootstrap`. A malformed identifier renders as not found. The search field limits input to 200 characters, and longer search text from a URL shows a validation message instead of results.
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

#### Scenario: Navigate print families
- **WHEN** a user selects a variation or special print from the Oracle detail
- **THEN** the print detail route opens with that print as the featured presentation

#### Scenario: Render a clean-database state
- **WHEN** the generated client returns the catalog-unavailable Problem Details for a `not_ready` catalog on a clean target
- **THEN** the route renders an actionable message naming `pnpm target:catalog-bootstrap` rather than an empty successful catalog

#### Scenario: Render a catalog that needs migration
- **WHEN** the generated client returns the catalog-unavailable Problem Details for an `absent` or `incompatible` catalog
- **THEN** the route renders a distinct actionable message for that state naming `migrate`, and does not suggest the bootstrap command

#### Scenario: Recover from a request failure
- **WHEN** a catalog request fails transiently
- **THEN** the route exposes a keyboard-operable retry action and replaces the error state after a successful retry

### Requirement: Bounded Frontend Payload And Browser Storage
The production frontend build SHALL keep initial JavaScript at or below 250 KiB gzip, the lazy catalog route group at or below 150 KiB gzip, the lazy accounts route group at or below 60 KiB gzip, and the lazy `admin` route group at or below 60 KiB gzip, excluding images. The browser application MUST NOT place tokens, passwords, client secrets, or session material in Local Storage, Session Storage, IndexedDB, or URLs. The only permitted persistent browser-storage entry is the Local Storage theme preference `grimoire:theme`, holding `light` or `dark`; system mode removes it.

#### Scenario: Check release bundle budgets
- **WHEN** the production bundle report is evaluated in validation
- **THEN** initial, catalog, accounts, and admin JavaScript remain within their gzip budgets

#### Scenario: Inspect browser storage
- **WHEN** any release browser test completes
- **THEN** browser storage holds at most the `grimoire:theme` entry with a permitted value, and storage and the current URL contain no identity secret or token material

## ADDED Requirements

### Requirement: Administrator Operations Console Experience
The Vue application SHALL provide a lazily loaded `admin` feature with the operations console at `/admin` and job detail at `/admin/jobs/:id`. Both routes MUST carry `requiresSession` and `requiresAdministrator` route meta. The route guard MUST read administrator status only from the session status `isAdministrator` boolean, which is always present, and MUST use it only to route the user; the server MUST still authorize every console request.

- **Denial:** an anonymous visitor MUST be sent to sign-in with the return path preserved. A signed-in non-administrator MUST be redirected to `/` with the announced message "You do not have access to that page.", and no console request is sent. A `403` from any console request MUST invalidate the cached session status, so the "Admin" link disappears, and then produce the same redirect and message, and no console data stays on screen.
- **Navigation:** the application header MUST show an "Admin" link only while the session status reports `isAdministrator` as true.
- **States:** both views MUST render loading, results, degraded-section, not-found, and unexpected-error states. Each console section MUST render its own degraded state when its source fails, while the other sections still render. An unknown or malformed job identifier, or a job the server answers as not found, renders the not-found state in place.
- **Actions:** the console's import, pricing, retry, and cancel controls MUST send only policy-protected requests through the generated-client adapter. Retry and cancel MUST each ask for confirmation before any request is sent. Every action MUST announce its outcome, show validation field errors beside the fields they name (`sourceKind`, `fromFile`, `setsFromFile`), and re-read the console (or the job detail) after the server answers. The views MUST branch on the Problem Details `type` (`job-ineligible`, `job-not-found`, `catalog-not-ready`, `validation`), never on the status alone, because `409` also answers a changed principal.
- **Updates:** the views MUST NOT receive push updates. They change only when the user loads a view, retries, or an action re-reads it.

#### Scenario: Open the console as an administrator
- **WHEN** a signed-in administrator selects the header "Admin" link
- **THEN** `/admin` loads the admin route group and renders the console sections from the console request, with a loading state until they arrive

#### Scenario: Open an administrator route as a non-administrator
- **WHEN** a signed-in user whose session status reports `isAdministrator` as false opens `/admin` or `/admin/jobs/:id`
- **THEN** the router redirects to `/`, announces "You do not have access to that page.", and sends no console or job request

#### Scenario: Open an administrator route anonymously
- **WHEN** a visitor without a session opens `/admin/jobs/42`
- **THEN** the router sends the visitor to sign-in with `/admin/jobs/42` preserved as the return path

#### Scenario: Hide the Admin link from non-administrators
- **WHEN** an anonymous visitor or a signed-in non-administrator views any application route
- **THEN** the header contains no "Admin" link

#### Scenario: Lose administrator status while the console is open
- **WHEN** an administrator's status is revoked and the next console request returns `403`
- **THEN** the cached session status is invalidated so the header shows no "Admin" link, and the view redirects to `/`, announces "You do not have access to that page.", and shows no console data

#### Scenario: Render a degraded section
- **WHEN** the console response marks one section's source as failed
- **THEN** that section renders its degraded state and the other sections render their results

#### Scenario: Open a missing job
- **WHEN** an administrator opens `/admin/jobs/:id` with an identifier that is malformed or that the server answers with `404`
- **THEN** the view renders the not-found state with a link back to the console

#### Scenario: Confirm a retry or cancel
- **WHEN** an administrator chooses retry for a failed job or cancel for a queued job
- **THEN** the view asks for confirmation, sends nothing if the administrator declines, and otherwise sends the request, announces its outcome, and re-reads the console

#### Scenario: Report an ineligible action
- **WHEN** a retry or cancel request returns `409` Problem Details of type `urn:grimoire:problem:job-ineligible` with the job's current summary
- **THEN** the view announces that the action did not apply and the job's current state, and re-reads the console

#### Scenario: Tell a changed principal apart from an ineligible job
- **WHEN** an admin request returns `409` Problem Details of type `urn:grimoire:problem:principal-changed`
- **THEN** the view follows the application's changed-principal handling and does not report the job as ineligible

#### Scenario: Show import field errors
- **WHEN** a local import request returns `400` validation Problem Details (type `urn:grimoire:problem:validation`) with field errors
- **THEN** each error appears beside the field it names and is announced, and no import is reported as queued

#### Scenario: Keep the console unchanged between reads
- **WHEN** a job changes state on the server while the console is open and the user takes no action
- **THEN** the console keeps showing its last read until the user reloads, retries, or completes an action
