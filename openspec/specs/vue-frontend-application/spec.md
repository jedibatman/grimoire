# vue-frontend-application Specification

## Purpose
TBD - created by archiving change bootstrap-dotnet-platform. Update Purpose after archive.
## Requirements
### Requirement: Vue 3 Strict-TypeScript Application
The browser application SHALL use Vue 3 single-file components, Composition API, Vite, and strict TypeScript. Vue Router SHALL own navigation and shareable URL state, TanStack Query SHALL own server state, and transient presentation state SHALL remain component-local unless a later change establishes a cross-route need. The application SHALL NOT introduce a general global store.

#### Scenario: Reject an unsafe frontend build
- **WHEN** the frontend contains a TypeScript error, lint violation, or unsupported cross-feature import
- **THEN** the frontend validation command fails before producing a release bundle

#### Scenario: Preserve catalog URL state
- **WHEN** a user changes catalog search text, set, rarity, color, or type filters, or the page, and then refreshes or shares the URL
- **THEN** the router reconstructs the same query and filter state and TanStack Query loads the corresponding server result

#### Scenario: Preserve filtered print context on detail
- **WHEN** a user opens a result while set or rarity filters are active and then refreshes the detail URL
- **THEN** the detail route still presents the print that satisfied those filters when it remains available

#### Scenario: Return to the same search results
- **WHEN** a user opens a result from a filtered, paged search, refreshes the detail URL, follows a print-family link, and then uses the back-to-search control
- **THEN** the list route shows the same search text, filters, and page

### Requirement: Generated Browser API Boundary
Browser transport types SHALL be generated from the application OpenAPI document and consumed through an app-owned API adapter. Feature components MUST NOT handwrite server DTOs, construct API URLs directly, or import generated schema outside the frontend API boundary.

#### Scenario: Detect backend contract drift
- **WHEN** a server response schema changes without regenerating the browser contract
- **THEN** the contract-drift check fails

#### Scenario: Call through the adapter
- **WHEN** the catalog route requests data
- **THEN** it uses the app-owned generated-client adapter and exposes a typed success or Problem Details outcome to the component

### Requirement: Same-Origin Release and Fast Development Loop
The release Vue build SHALL emit fingerprinted assets beneath `/app-assets/` and be served by ASP.NET Core on the application origin. API, documentation, and health routes MUST take precedence over the SPA fallback. The development server SHALL proxy `/app-api`, `/api`, health, protocol, and preview routes to ASP.NET Core and keep direct route refresh working. Fingerprinted assets MUST use immutable caching, while the HTML shell MUST permit revalidation.

#### Scenario: Refresh a client route in release mode
- **WHEN** a browser directly requests or refreshes a catalog list, Oracle detail, or print detail route on the ASP.NET Core origin
- **THEN** the server returns the Vue shell and the route renders without a 404

#### Scenario: Request an unknown API route
- **WHEN** a browser requests an unknown path beneath `/app-api/` or `/api/`
- **THEN** ASP.NET Core returns an API 404 and does not return the Vue shell

#### Scenario: Load a fingerprinted release asset
- **WHEN** the release shell references a generated JavaScript or CSS asset
- **THEN** its URL is beneath `/app-assets/` and ASP.NET Core serves it with immutable caching

#### Scenario: Open the documentation page through the development server
- **WHEN** a developer opens `/api/docs` on the Vite development server
- **THEN** the request is proxied to ASP.NET Core and the documentation page loads instead of the Vue shell, while authorizing from it requires the application origin

### Requirement: Accessible Responsive Baseline
Every application route, meaning every Vue Router route including the shell, home, catalog, and account routes, MUST be usable at 390-pixel and 1440-pixel viewports in both light and dark color schemes. Each route MUST have semantic landmarks, a logical heading hierarchy, keyboard operation, visible focus, labelled controls, and announced loading or error status. Automated browser checks MUST report no serious or critical axe findings on any tested state of any application route. The theme control MUST be keyboard operable, expose its current choice, and apply a stored light or dark choice before the first application render.

#### Scenario: Navigate with a keyboard
- **WHEN** a user traverses the shell, theme control, search control, filters, result links, pagination, print families, image dialog, and retry action using only the keyboard
- **THEN** focus remains visible and follows a logical order with no keyboard trap, and a closed dialog returns focus to its opener

#### Scenario: Validate responsive states
- **WHEN** Playwright renders each application route's available and unavailable states at 390 pixels and 1440 pixels in light and dark schemes
- **THEN** primary content and actions remain visible without unintended horizontal scrolling and axe reports no serious or critical finding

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

### Requirement: Bounded Frontend Payload And Browser Storage
The production frontend build SHALL keep initial JavaScript at or below 250 KiB gzip, the lazy catalog route group at or below 150 KiB gzip, the lazy accounts route group at or below 60 KiB gzip, the lazy `admin` route group at or below 60 KiB gzip, the lazy `collection` route group at or below 60 KiB gzip, and the lazy `decks` route group at or below 120 KiB gzip, excluding images. The browser application MUST NOT place tokens, passwords, client secrets, or session material in Local Storage, Session Storage, IndexedDB, or URLs. The only permitted persistent browser-storage entry is the Local Storage theme preference `grimoire:theme`, holding `light` or `dark`; system mode removes it.

#### Scenario: Check release bundle budgets
- **WHEN** the production bundle report is evaluated in validation
- **THEN** initial, catalog, accounts, admin, collection, and decks JavaScript remain within their gzip budgets, and every emitted deck chunk belongs to a budgeted group

#### Scenario: Inspect browser storage
- **WHEN** any release browser test completes
- **THEN** browser storage holds at most the `grimoire:theme` entry with a permitted value, and storage and the current URL contain no identity secret or token material

### Requirement: Administrator Operations Console Experience
The Vue application SHALL provide a lazily loaded `admin` feature with the operations console at `/admin` and job detail at `/admin/jobs/:id`. Both routes MUST carry `requiresSession` and `requiresAdministrator` route meta. The route guard MUST read administrator status only from the session status `isAdministrator` boolean, which is always present, and MUST use it only to route the user; the server MUST still authorize every console request.

- **Denial:** an anonymous visitor MUST be sent to sign-in with the return path kept. A signed-in non-administrator MUST be redirected to `/` with the announced message "You do not have access to that page.", and no console request is sent. A `403` from any console request MUST invalidate the cached session status, so the "Admin" link disappears, and then produce the same redirect and message, and no console data stays on screen.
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
- **THEN** the router sends the visitor to sign-in with `/admin/jobs/42` kept as the return path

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

### Requirement: Collection Experience

The Vue application SHALL provide a lazily loaded `collection` feature at `/cards`, `/cards/new`, `/cards/:id`, and `/cards/:id/edit`, each carrying `requiresSession` route meta, and SHALL read and write collection data only through the generated-client adapter for `/app-api/collection/cards/**`.

- **States:** the list MUST render loading, results, empty, value-sorted, and unexpected-error states, and the detail and form MUST render a not-found state in place for a missing or foreign card, including when a save or delete answers not found. A collection-unavailable answer MUST render an unavailable state, and a collection-conflict answer MUST keep the user's input and show a retry message. The shared Problem classifier MUST classify the collection-unavailable Problem with its collection state and the collection-conflict Problem as their own kinds.
- **Forms:** the form and the add-print dialog MUST mark invalid fields with `aria-invalid` and `aria-describedby`, MUST show a form-level error summary that lists every error, including errors with no visible field, and MUST register with the shared unsaved-work registry while they hold unsaved changes, so that a session or user change reports unsaved work. The sort and add-context controls MUST expose their current state.
- **Dialogs:** delete confirmation and the add-print dialog MUST be modal dialogs with an accessible name, close on Escape or Cancel, and return focus to the control that opened them. After a confirmed delete removes that control, focus MUST move to the next row, else the previous row, else the list heading, and the outcome MUST be announced.
- **URL state:** collection URL parameters MUST be normalized: `acquisition_context` to `single_card` or `pack` (and `manual` on `/cards/new`), `return_to` to `show` or `index`, `return_to_card_id` and `catalog_print_id` to hyphenated UUIDs, `add_print` to `true` or `1`, `game` to `pokemon`, `lorcana`, `yugioh`, or `other`, and `sort` to `value_desc`. Any other value MUST be dropped. `catalog_print_id` MUST also name a print shown on the current catalog detail page. The catalog's canonical-URL handling and its links MUST preserve the normalized collection context parameters, links MUST NOT carry `add_print` or `catalog_print_id`, so following a link never reopens the add-print dialog, and the catalog list MUST make no search request in the pack context until an opened set is chosen.
- **Catalog composition:** the collection controls embedded in catalog pages (the add contexts, the opened-set selector, the re-identification banner, and the print action with its add-print dialog) MUST reach the catalog views through typed extension slots declared in shared code and filled by the application layer. The catalog feature MUST NOT import the collection feature, and the catalog views MUST render no collection control when no slot is filled. Slot components MUST load lazily: the collection feature's `index.ts`, holding only route records and loader functions, is the only collection module in the initial JavaScript. The pure collection URL-context functions the catalog needs synchronously MUST live in shared code, not in the collection feature.
- **Updates:** the views MUST NOT receive push updates. They refetch after the user's own mutations and when the window regains focus.

#### Scenario: Open the collection signed out

- **WHEN** an anonymous visitor opens `/cards`
- **THEN** the application sends the visitor to sign-in with the return path kept

#### Scenario: Open an empty collection

- **WHEN** a signed-in owner with no collection groups opens `/cards`
- **THEN** the list renders an empty state offering the add actions

#### Scenario: Open another owner's card

- **WHEN** a signed-in owner opens `/cards/:id` for a card they do not own
- **THEN** the view renders the not-found state in place

#### Scenario: Unsupported collection URL value

- **WHEN** a catalog list URL carries `acquisition_context=PACK`
- **THEN** the application drops the parameter and shows the single-card context

#### Scenario: Keep the re-identification context on the catalog

- **WHEN** an owner arrives at the catalog list with `return_to_card_id`, `acquisition_context=pack`, and an opened set, and then opens a card's detail page
- **THEN** the list shows the re-identification banner, the detail page's URL keeps both parameters, and its print action returns to the edit form for that group

#### Scenario: Confirm a delete

- **WHEN** an owner confirms deleting a group from the collection list
- **THEN** the dialog closes before the list refreshes, focus moves to the next row, or else the previous row, or else the list heading, and the deletion is announced

#### Scenario: Close the add-print dialog

- **WHEN** an owner presses Escape in the add-print dialog
- **THEN** the dialog closes, the `add_print` and `catalog_print_id` parameters leave the URL, and focus returns to the print action

### Requirement: Deck Workspace Experience
The Vue application SHALL provide a lazily loaded `decks` feature at `/decks`, `/decks/new`, `/decks/:id`, and `/decks/:id/edit`, each with `requiresSession` route meta, reached from a "Decks" link in the application header. The feature MUST use only the app-owned API adapter and shared modules; card presentation it shares with the catalog or collection features, such as mana symbols and set badges, MUST come from `src/shared/cards/`.

- **List:** the owner's decks with name, format, and last update, an empty state, a "New deck" action, and deletion behind a confirmation dialog.
- **Forms:** name, format with Commander preselected, and notes, with field errors from the server; the new-deck form also offers optional create-time import text and renders an incomplete create-time preview in place without creating the deck.
- **Workspace:** the separate commander slot, the mainboard, sideboard, and maybeboard, and a canvas with `stacks`, `grid`, and `list` view modes and `role`, `type`, `mana_value`, `color_identity`, and `section` grouping, with lands after the other named role groups. The view mode and grouping MUST live in the URL query, defaulting to `stacks` and `role`. Each card offers keyboard-operable quantity, remove, and set-as-commander actions, and each commander a remove action. A Commander deck's workspace shows a "Playtest" `RouterLink` to the path string `/decks/{id}/playtest`, which the playtest feature owns; the link is a path, not an import of that feature, it renders only when that path resolves to a registered route other than the not-found route, and a non-Commander deck shows no link.
- **Catalog search:** a search that adds a chosen card to a chosen section with a quantity, through the catalog search operation, and renders the catalog-unavailable state when the catalog is not available.
- **Import:** a panel that previews pasted text or one uploaded file in a chosen mode and shows matched rows, issues, warnings, and the mutation summary while stating that nothing has been saved. Save Changes appears only for a complete preview. A stale apply MUST discard the preview, keep the current construction on screen, and tell the owner to import the deck list again. A pending preview MUST register unsaved work with the shared guard. Changing the mode, text, or file after a preview MUST discard the held preview; a mode change tells the owner to import the selected save mode again.
- **Report:** the ownership and value totals, mana curve, color distribution, and format legality, plus per-card legality badges and price anchors. When ownership is unknown, the report MUST say so instead of showing zero owned copies.
- **States:** every route MUST render loading, results, empty, not-found, deck-unavailable, and unexpected-error states, branching on Problem `type` rather than status alone. The app-owned Problem classifier MUST distinguish deck-unavailable with its state, deck import stale, deck conflict, deck import incomplete with its preview, deck item not found, and payload too large, so none of them renders as an unexpected error. A missing, foreign, or malformed deck identifier renders not-found in place.

#### Scenario: Create a deck with create-time import
- **WHEN** the owner submits the new-deck form with a name, a format, and complete import text
- **THEN** the deck is created with the imported construction and the browser opens its workspace

#### Scenario: Correct incomplete create-time import text
- **WHEN** the owner submits the new-deck form with import text that previews incomplete
- **THEN** the form shows the preview issues in place, keeps the entered values, and no deck appears in the list

#### Scenario: Preview and save an import
- **WHEN** the owner previews supported pasted text or an accepted file and selects Save Changes
- **THEN** the browser applies the client-held preview, announces the outcome, and renders the refreshed workspace

#### Scenario: Save a stale preview
- **WHEN** the construction changes after preview and the owner selects Save Changes
- **THEN** the browser discards the preview, keeps the current construction, and announces that the deck list must be imported again

#### Scenario: Share a workspace view
- **WHEN** the owner selects the grid view grouped by mana value and then refreshes or shares the URL
- **THEN** the workspace reopens in the grid view grouped by mana value

#### Scenario: Operate the workspace with a keyboard
- **WHEN** a user traverses the canvas, a card's action menu, the search, the import panel, and the delete confirmation using only the keyboard
- **THEN** every action is reachable, focus stays visible with no trap, a menu or dialog closed by Cancel or Escape returns focus to its opener, and after a confirmed deletion or removal focus moves to the next row or card, else the previous one, else the list or section heading, and the outcome is announced

#### Scenario: Follow the Playtest link
- **WHEN** the owner opens a Commander deck's workspace and activates the "Playtest" link
- **THEN** the router navigates to `/decks/{id}/playtest` by path, and the `decks` feature imports nothing from the playtest feature

#### Scenario: Show unknown ownership
- **WHEN** the workspace report arrives with unknown ownership
- **THEN** the report states that ownership is unknown and still shows value, curve, color, and legality
