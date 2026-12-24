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

#### Scenario: Offer a select option wider than the playtest action form
- **WHEN** the playtest table at 390 pixels offers a select whose longest option label is wider than its action form
- **THEN** the select narrows to the form and the document is no wider than the viewport, whatever font the browser renders it in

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

The Vue application SHALL provide a lazily loaded `collection` feature at `/cards`, `/cards/new`, `/cards/import-export`, `/cards/quick-add`, `/cards/:id`, and `/cards/:id/edit`, each carrying `requiresSession` route meta, with `/cards/import` kept only as a redirect to `/cards/import-export`, and SHALL read and write collection data only through the generated-client adapter for `/app-api/collection/cards/**`, `/app-api/collection/import/**`, `/app-api/collection/export/{format}/summary`, `/app-api/collection/owned-counts`, and `/app-api/collection/undo-add`. Each download from `/app-api/collection/export/{format}` SHALL be a plain link whose address the adapter supplies from the generated schema, so the browser's own request downloads it.

- **States:** the list MUST render loading, results, empty, value-sorted, and unexpected-error states, and the detail and form MUST render a not-found state in place for a missing or foreign card, including when a save or delete answers not found. A collection-unavailable answer MUST render an unavailable state, and a collection-conflict answer MUST keep the user's input and show a retry message. The shared Problem classifier MUST classify the collection-unavailable Problem with its collection state and the collection-conflict Problem as their own kinds.
- **Forms:** the form and the add-print dialog MUST mark invalid fields with `aria-invalid` and `aria-describedby`, MUST show a form-level error summary that lists every error, including errors with no visible field, and MUST register with the shared unsaved-work registry while they hold unsaved changes, so that a session or user change reports unsaved work. The sort and add-context controls MUST expose their current state.
- **Dialogs:** delete confirmation and the add-print dialog MUST be modal dialogs with an accessible name, close on Escape or Cancel, and return focus to the control that opened them. After a confirmed delete removes that control, focus MUST move to the next row, else the previous row, else the list heading, and the outcome MUST be announced.
- **URL state:** collection URL parameters MUST be normalized: `acquisition_context` to `single_card` or `pack` (and `manual` on `/cards/new`), `return_to` to `show` or `index`, `return_to_card_id` and `catalog_print_id` to hyphenated UUIDs, `add_print` to `true` or `1`, `game` to `pokemon`, `lorcana`, `yugioh`, or `other`, `sort` to `value_desc`, `q` on `/cards` to its trimmed non-blank text, and on `/cards/quick-add` `finish` to `foil`, `condition` to a condition other than `near_mint`, and `set` to an upper-cased code of 1 to 32 letters or digits. Any other value MUST be dropped. `catalog_print_id` MUST also name a print shown on the current catalog detail page. The catalog's canonical-URL handling and its links MUST preserve the normalized collection context parameters, links MUST NOT carry `add_print` or `catalog_print_id`, so following a link never reopens the add-print dialog, and the catalog list MUST make no search request in the pack context until an opened set is chosen.
- **Catalog composition:** the collection controls embedded in catalog pages (the add contexts, the opened-set selector, the re-identification banner, the print action with its add-print dialog, the owned counts, and Add One) MUST reach the catalog views through typed extension slots declared in shared code and filled by the application layer. The catalog feature MUST NOT import the collection feature, and the catalog views MUST render no collection control when no slot is filled. Slot components MUST load lazily: the collection feature's `index.ts`, holding only route records, loader functions, and its feature manifest, is the only collection module in the initial JavaScript. The pure collection URL-context functions the catalog needs synchronously MUST live in shared code, not in the collection feature.
- **Import:** the collection list's "Add cards" region MUST end with one Import And Export link that opens `/cards/import-export`, which "Collection Import And Export Page" governs; it MUST offer no separate Import or backup link. For the ManaBox CSV file type, that page's import MUST accept one `.csv` file chosen through a labeled file control, MUST state that nothing is saved until the owner selects Save, and MUST render uploading, file-refused (listing every file-level issue), and preview states. The preview MUST show the totals (rows read, rows to import, rows skipped, copies to add, groups), every issue with its line number, and the rows in pages of 100 with each row's resolved print, finish, condition, copies, and status. A preview with skipped rows MUST name how many rows Save will skip. A held preview MUST register with the shared unsaved-work registry. Choosing another file MUST discard the held preview. Save MUST send only the held file, the mode `add`, and the preview fingerprint; a stale answer MUST discard the preview and ask the owner to upload the file again; success MUST announce the copies added and return to `/cards`.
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

#### Scenario: Preview an import before saving

- **WHEN** a signed-in owner chooses a supported ManaBox CSV on `/cards/import-export` with ManaBox CSV selected
- **THEN** the view shows the totals, the issues, and the first page of rows, states that nothing has been saved, and saves nothing until the owner selects Save

#### Scenario: Save a stale import preview

- **WHEN** the owner selects Save and the server answers that the preview is stale
- **THEN** the view discards the preview, leaves the collection unchanged, and asks the owner to upload the file again

#### Scenario: Refused import file

- **WHEN** the owner chooses a CSV whose header is not a ManaBox export
- **THEN** the view renders the file-refused state naming the missing columns and offers to choose another file

#### Scenario: Open import and export from the list

- **WHEN** a signed-in owner selects the Import And Export tile on `/cards`
- **THEN** the application opens `/cards/import-export`

#### Scenario: Follow an old import link

- **WHEN** a signed-in owner opens `/cards/import`
- **THEN** the application replaces the address with `/cards/import-export` and shows the Import And Export page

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

### Requirement: Analytics Dashboard Experience

The Vue application SHALL provide the analytics dashboard at `/analytics` in a lazy `analytics` route group whose route carries `requiresSession` and `requiresAnalytics` route meta.

- **Denial:** an anonymous visitor MUST be sent to sign-in with the return path preserved. A signed-in user whose session status reports no analytics capability MUST be redirected to `/cards` with the announced message "Analytics is not enabled for your account yet. Ask an administrator to turn it on." without a dashboard request. A `403` from the dashboard MUST invalidate the cached session status and apply the same redirect.
- **Load failure:** a `503` or unexpected error MUST redirect to `/cards` with the announced message "Analytics could not be loaded right now. Try again from your collection page."
- **Content:** the page SHALL be titled "Analytics" and SHALL show the latest value with its pricing caption and, when prices changed after capture, the valuation-freshness line; the snapshot window; pricing coverage; today's snapshot status as this load's outcome (`Captured now`, `Refreshed now`, or `Already current`); the history table newest first, whose count of exact-identity groups is headed "Entries"; the movers and losers tables with their empty messages; the concentration table; and a link back to the collection.
- **Accessibility:** every table SHALL have a caption and header cells, a delta SHALL convey its sign in text and not by color alone, and the page SHALL pass the accessibility matrix in light, dark, and system color schemes.
- **Navigation:** the header SHALL show an "Analytics" link only while the session status reports the analytics capability.
- The page MUST NOT render a chart library or receive push updates.

#### Scenario: Open the dashboard as a premium user

- **WHEN** a premium user follows the header link
- **THEN** the dashboard loads, announces today's snapshot status, and shows the history, movement, and concentration tables

#### Scenario: Open the dashboard for the first time today

- **WHEN** a premium user whose latest snapshot is from yesterday opens the dashboard
- **THEN** today's snapshot status reads "Captured now"

#### Scenario: Open the dashboard as a free user

- **WHEN** a free-tier user navigates directly to `/analytics`
- **THEN** no dashboard request is sent, the browser is at `/cards`, and the denial message is announced

#### Scenario: Lose the capability while signed in

- **WHEN** a user's tier is changed to free and the cached session status still reports the capability
- **THEN** the dashboard's `403` invalidates the session status, the browser is at `/cards`, and the denial message is announced

#### Scenario: Show a single-snapshot dashboard

- **WHEN** a premium user with one snapshot opens the dashboard
- **THEN** the movers and losers tables show their empty messages and the page passes the accessibility matrix

### Requirement: Analytics Entry And Product Instrumentation Experience

The collection index SHALL show an "Analytics" panel: for a user whose session status reports the analytics capability, a message that analytics are available and an "Open analytics" link; otherwise a message that analytics are locked for the account and a non-interactive "Locked for this account" label. The Vue application SHALL submit product events, fire and forget, at these moments:

- entering the collection index (`value_surface_engaged`, `collection_overview`), choosing the highest-value sort (`highest_value_sort` with sort `value_desc`), and choosing an add-context tile (`collection_add_context_selected` on `collection_index`);
- entering a card's detail page (`value_surface_engaged`, `card_detail`, with the card identifier);
- a successful create from the card form (`collection_card_created` on `card_form`) or from the catalog detail add-print dialog (`collection_card_created` on `catalog_show`), and a successful edit (`repeat_maintenance_saved` on `card_form`), each with the response's group copy count as the quantity and the page's normalized acquisition context when its URL carries one;
- a successful Add One from a catalog detail page (`collection_card_created` on `catalog_show` with `saveMode` `add_one`, the page's acquisition context when its URL carries one) or from Quick Add (`collection_card_created` on `quick_add` with `saveMode` `add_one`), each with the response's group copy count as the quantity and the print's identifier, and an Undo of either that removed at least one copy (`collection_add_undone` on the same surface and with the same acquisition context as the add);
- changing the catalog add context to a known value (`collection_add_context_selected` on `catalog_index` from `catalog_index`) and selecting a pack set (`pack_set_selected` with its set code).

The device class SHALL be `mobile` below 640 CSS pixels, `tablet` below 1024, `desktop` otherwise, and `unknown` when no width is available. A failed event submission MUST NOT block, change, or announce anything on the page, and MUST NOT be retried or stored in the browser. Query-string changes on the same route, including a collection search, MUST NOT resubmit an entry event. A search and opening Quick Add submit no event.

#### Scenario: Show the panel to an entitled user

- **WHEN** a premium user opens `/cards`
- **THEN** the panel shows the available message and an "Open analytics" link

#### Scenario: Show the panel to a free user

- **WHEN** a free-tier user opens `/cards`
- **THEN** the panel shows the locked message and "Locked for this account" with no link to `/analytics`

#### Scenario: Submit events at their moments

- **WHEN** a user opens `/cards`, sorts by highest value, and creates a card from the card form on a 700-pixel-wide viewport
- **THEN** a request spy records `value_surface_engaged` three times (entering `/cards`, choosing the highest-value sort, and returning to `/cards` after the save) and `collection_card_created` once, each with device class `tablet`

#### Scenario: Submit an Add One and its Undo

- **WHEN** a user presses Add One on a catalog print row and then Undo in the notice, and the undo removes the copy
- **THEN** a request spy records `collection_card_created` on `catalog_show` with `saveMode` `add_one`, then `collection_add_undone` on `catalog_show`

#### Scenario: Survive a failed event submission

- **WHEN** the events route answers `503`
- **THEN** the page behaves and announces exactly as it does when the route answers `204`

### Requirement: Administrator Product Access And Usage Experience

The admin console SHALL add a product-access section and a usage section, each loading through its own request with its own loading and degraded states, inside the `admin` route group.

- **Product access:** the section SHALL provide an email lookup, an empty state, a subject summary showing tier, capabilities, and administrator status, and an update form with "Product tier" (Free or Premium) and "Internal admin" (Standard user or Internal admin) selects. The lookup and the update MUST send only policy-protected requests through the generated-client adapter, and the section MUST branch on the Problem Details `type` (`validation` under `email`, `productTier`, or `isAdministrator`, and `account-not-found`), never on the status alone. Validation and not-found errors SHALL appear beside their fields and be announced.
- **Self-demotion:** when an update reports that the actor removed their own administrator status, the console MUST announce "Updated product access for {email}. Your admin access was removed, so the admin console is closing.", invalidate the session status, and redirect to `/`.
- **Usage:** the section SHALL show the product-event and analytics-snapshot sources with status badges, the merged recent-activity feed, and the waiting and abandoned snapshot retries. A source reporting `error` MUST be named as degraded and MUST NOT be shown as zero activity.
- The sections MUST pass the accessibility matrix in light, dark, and system color schemes for results, empty, degraded, and validation states, and MUST NOT receive push updates.

#### Scenario: Change a tier from the console

- **WHEN** an administrator looks up a free-tier user and saves the Premium tier
- **THEN** the subject summary shows Premium with the analytics capability, and that user's next visit to `/analytics` loads the dashboard

#### Scenario: Close the console after self-demotion

- **WHEN** an administrator removes their own administrator status while another administrator exists
- **THEN** the self-demotion message is announced and the browser is at `/` without the console

#### Scenario: Show a degraded usage source

- **WHEN** the usage response reports the product-event source as `error`
- **THEN** the usage section names product events as degraded and still shows the snapshot source and retry counts

### Requirement: Commander Playtester Experience
The Vue application SHALL provide a lazy `playtest` feature at `/decks/:id/playtest`, a sibling route of the deck workspace that requires a session, titled "Playtest", and reached from a workspace link by path and by URL. The URL MUST hold only the deck identifier. The session handle MUST live only in the Session Storage entry `grimoire:playtest`, as JSON with exactly the route's `deckId` and the `sessionId`, so a reload resumes a live session; the selected opponents MUST live only in component memory. A stored handle that answers `404` `playtest-session-not-found` MUST be removed, and the page MUST show setup and announce that the playtest has ended. The entry MUST be removed on a route leave, sign-out, a principal-changed answer, an ended answer, and a stale answer. A non-Commander deck MUST show that the playtester supports Commander decks only and offer no table. Setup MUST offer a keyboard-operable picker of at most three opponent decks and a readiness panel that groups table and deck blockers with their facts, and MUST enable Start only when readiness is ready. The table MUST show the `p1` hand and zones, the opponents' public information, the stack, the phase, and priority; MUST render each legal action's published choices as native radio groups, selects, a number input limited to the published values, or, for the cards to put on the bottom after a mulligan, a native checkbox group that sends exactly the owed count; MUST announce the AI stop reason in a polite live region; MUST offer Continue only after `budget_exhausted`; and MUST show the redacted action log. Every failure branch MUST key on the Problem `type`: an ended session, stale, state conflict (showing the returned view), capacity, not ready, unavailable, a rejected action with the message for its reason, and an unexpected error. A pending command MUST disable the action controls, each command MUST send a fresh `commandId`, and leaving the route MUST end the session. A sign-out started while the page holds a live session MUST first send that session's `DELETE`, waiting at most two seconds; the shell MUST NOT let that wait block the sign-out. The feature MUST add no dependency.

#### Scenario: Open the playtester for a non-Commander deck
- **WHEN** the owner opens `/decks/:id/playtest` for a non-Commander deck
- **THEN** the page states that only Commander decks are supported and offers no opponent picker or table

#### Scenario: Start and act
- **WHEN** the owner selects three opponents, sees a ready report, starts, and takes an action with a target choice
- **THEN** the table renders the `p1` view, the choice offers only published options, and the AI stop reason is announced

#### Scenario: Reload during a game
- **WHEN** the owner reloads the page during a live game
- **THEN** the page resumes the same table, the URL holds no session identifier, and Session Storage holds only the `grimoire:playtest` entry

#### Scenario: Reload after the session ended
- **WHEN** the owner reloads the page after the session expired, was deleted, or was lost to a restart
- **THEN** the page removes the stored handle, shows setup, and announces in the polite live region that the playtest has ended

#### Scenario: Lose the session to a restart
- **WHEN** the web process restarts and the owner then acts
- **THEN** the page removes the stored handle, shows that the playtest has ended, and offers to check readiness and start again

#### Scenario: Play with the keyboard alone
- **WHEN** a keyboard-only user goes from the opponent picker to an action with a target choice
- **THEN** every control is reachable and operable, focus is visible and placed predictably after each step, and announcements use the polite live region

#### Scenario: Bottom cards after a second mulligan
- **WHEN** the owner must put two cards on the bottom and checks two hand cards
- **THEN** the page sends those two published cards as `objectIds`; with another count checked it sends nothing and announces "Choose exactly 2 cards."

#### Scenario: Sign out from the playtest page
- **WHEN** the owner signs out while the page holds a live session
- **THEN** the page sends the session's `DELETE` before the sign-out request and removes the stored handle

### Requirement: Rules Support Experience
The Vue application SHALL show rules support from catalog-management "Card Rules Support Read Model" to every signed-in user, through the generated-client adapter, inside the lazy catalog route group. Its visible name SHALL be "Engine Coverage": every heading, link, badge, title, and message the feature shows MUST use that name and MUST NOT call the feature "Rules Support". The route names, route paths, element ids, and API fields keep `rules-support`.

- **Navigation:** the account menu SHALL show an "Engine Coverage" link to the format overview whenever a user is signed in, with no administrator or product-tier condition.
- **Detail badge and region:** the Oracle detail and print detail routes SHALL show, beside the card name, a link reading "Engine: Verified", "Engine: Covered", or "Engine: Not Supported" to an "Engine Coverage" region of the same page, placed after the Legality section, or after the Release Pending section on a card that has no released gameplay print. Catalog search results SHALL NOT show the badge. The region SHALL show the tier, the assessment as a sentence, the outcome, the catalog blocker, the tier reasons, the blockers, the reasons of each face under that face's name with each excerpt quoted, and the parser version. A stale or not-assessed card SHALL show a fixed explanation and no reasons. Each reason item SHALL carry the stable element id `rules-support-face-<face>-reason-<n>`, where `<n>` is its zero-based position in that face's list. The region SHALL have its own loading, unavailable, and error-with-retry states, and an engine coverage failure MUST NOT hide the rest of the detail page.
- **Format overview:** `/catalog/mtg/rules-support` SHALL have the heading and document title "Engine Coverage" and SHALL show the provenance and, for each of the thirteen formats in legality-list order, the covered percentage as text, the legal, covered, verified, not-supported, stale, and not-assessed counts, each count except legal linking to the matching card list, and two lists of top blockers, missing capabilities and other blockers, each entry linking to the card list filtered by that blocker. A chart or bar SHALL only repeat figures that are also shown as text.
- **Format page:** `/catalog/mtg/rules-support/:format` SHALL have the heading and document title "<Format> Engine Coverage" and SHALL show that format's counts, every blocker in the same two groups, with the rule numbers of capability blockers, status links that mark the current status, a removable blocker filter, and a paged card list whose names link to each card's detail route. The `status`, `blocker`, and `page` values SHALL be router URL state in one canonical form, omitting `not_supported`, an absent blocker, and page one; a link to any status other than `not_supported` SHALL drop the blocker, and any change of status or blocker SHALL drop the page, so no in-app link leads to an invalid filter.
- **Percentages:** a percentage SHALL show one decimal place in the user's locale, "<0.1%" for a nonzero share that rounds to zero, ">99.9%" for a share short of all cards that rounds to one hundred, and a dash for a format with no legal cards.
- **States:** both routes SHALL render loading, results, catalog `absent`, `incompatible`, and `not_ready`, rules-support-unavailable with a fixed explanation for each reason and a keyboard-operable retry for `snapshot_failed`, and unexpected-error states with a keyboard-operable retry, and the format page SHALL also render empty, format-not-found, and invalid-filter states. The loading state SHALL say the counts may take a moment to prepare. The routes SHALL NOT poll or refetch on their own after a failure.
- **Layout:** the routes and the region SHALL meet "Accessible Responsive Baseline", with formats laid out without horizontal scrolling at 390 pixels and long production identifiers wrapping.

#### Scenario: Read a covered card's region
- **WHEN** a signed-in user opens the Oracle detail of a covered card
- **THEN** the page shows the "Engine: Covered" badge linking to the Engine Coverage region, which states the card is covered and lists no blockers

#### Scenario: Read a verified card's region
- **WHEN** a signed-in user opens the Oracle detail of a verified card
- **THEN** the page shows the "Engine: Verified" badge, and the region states the card is covered and also confirmed by a hand-written check

#### Scenario: Read why a card is not supported
- **WHEN** a signed-in user opens a current, not-supported card whose face reason names `cap.trample` and an unmapped span
- **THEN** the page shows the "Engine: Not Supported" badge, and the region lists the capability by its taxonomy name and the unmapped span's label with its quoted excerpt, each item carrying its stable element id

#### Scenario: Support is unavailable on a detail page
- **WHEN** the rules support read returns the rules-support-unavailable outcome while the card detail loads
- **THEN** the card detail renders in full, no badge is shown, and the region explains the reason

#### Scenario: Open a format's blocked cards
- **WHEN** a signed-in user opens the account menu, selects Engine Coverage, opens a format, selects a top blocker, and refreshes the page
- **THEN** the format page shows the not-supported cards with that blocker, and the URL reproduces the status, blocker, and page after the refresh

#### Scenario: Retry after a failed snapshot build
- **WHEN** the format overview receives rules-support-unavailable with reason `snapshot_failed`
- **THEN** the route explains that the counts could not be prepared and offers a keyboard-operable retry, and makes no further request until the user retries

#### Scenario: Change status while a blocker filter is active
- **WHEN** a signed-in user on a format page filtered by a blocker selects the Covered status link
- **THEN** the URL holds `status=covered` without the blocker or a page, and the page shows the covered cards

#### Scenario: Open an unknown format
- **WHEN** a signed-in user opens `/catalog/mtg/rules-support/unknown`
- **THEN** the route renders its format-not-found state with a link to the overview

#### Scenario: Read the region on a release-pending card
- **WHEN** a signed-in user opens the Oracle detail of a card with no released gameplay print
- **THEN** the Engine Coverage region follows the Release Pending section

#### Scenario: Show no old name
- **WHEN** a signed-in user reads the account menu, the format overview, a format page, and a card detail page with its region, in their loaded, loading, and unavailable states
- **THEN** no heading, link, badge, document title, or status line reads "Rules Support" or begins "Rules:"

#### Scenario: Check the new routes for accessibility
- **WHEN** Playwright renders the format overview, a format page, and a detail page with its region at 390 and 1440 pixels in light and dark schemes, including the unavailable state
- **THEN** nothing scrolls horizontally and axe reports no serious or critical finding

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

### Requirement: Feature-Owned Frontend Registration
Each frontend feature SHALL declare its routes and its navigation entries in its own `src/features/<name>/index.ts`, through one exported `feature` manifest, and the app layer SHALL collect every manifest by pattern with Vite's `import.meta.glob`, so that adding, removing, or changing a feature's routes or navigation entries edits no file outside that feature. Every route component in a manifest SHALL be an `import()` loader. Navigation entries SHALL carry a label, a named route, a visibility (`signedIn`, `analytics`, or `administrator`), a placement (`primary` for the primary links or `menu` for the account menu), and a numeric order within that placement; the shell SHALL render each placement's entries by order, then by route name. The shell SHALL declare its own account menu links, such as the API documentation link, as ordered items in the same list, so that no entry's position depends on a fixed order value in the shell. A route MAY name the navigation entry it belongs under as its section, by that entry's route name. A manifest MAY declare extensions: for each shared extension slot, a list of components, each an `import()` loader with a numeric order. The app layer SHALL collect every manifest's extensions per slot, ordered by order and then by feature directory, and the shell SHALL provide each slot as that list, empty when no feature fills it. The collector SHALL sort manifests by feature directory name, and the frontend unit tests SHALL fail when two features declare the same route name or route path, when a navigation entry names no declared route, when a navigation entry has no valid placement or visibility, when a route's section names no navigation entry, when an extension names an unknown slot or has no loader or numeric order, when a manifest is missing or malformed, or when a feature directory has no `index.ts`.

Each feature with its own lazy route group SHALL declare its gzip budget group in `src/features/<name>/budget.json`, which the bundle budget check SHALL read by pattern; the default route's feature (`home`), which the check counts with the initial JavaScript, has no group. The budget values themselves remain governed by "Bounded Frontend Payload And Browser Storage".

Feature code SHALL reach the server through app-owned API adapter modules under `src/api/`, imported either as `@/api` or as `@/api/<module>`, and SHALL NOT import `src/api/generated/**` or the transport client module. Every `src/features/*/index.ts`, selected by pattern rather than by a list of named files, SHALL contain only type imports, `import()` loaders, and static value imports from an allowlist, kept in the lint configuration, of modules the application already loads initially; any other static value import or re-export SHALL fail lint, and a frontend test SHALL fail when an allowlisted module is not reachable by static imports from `src/main.ts`.

#### Scenario: Add a feature without touching the app layer
- **WHEN** a change adds `src/features/imports/` with an `index.ts` exporting a `feature` manifest with one route and one navigation entry, and a `budget.json`
- **THEN** the route resolves, the entry appears in its placement for its visibility, and the budget check covers its chunks, without any edit to `router.ts`, `AppShell.vue`, `src/api/index.ts`, or the budget script

#### Scenario: Two features claim the same route
- **WHEN** two manifests declare the same route name or the same path
- **THEN** the frontend unit tests fail and name both features

#### Scenario: Keep the navigation order stable
- **WHEN** two navigation entries in one placement share an order value
- **THEN** the shell renders them by route name, and the rendered order is the same on every build

#### Scenario: Refuse an entry without a placement
- **WHEN** a manifest declares a navigation entry whose placement is missing or is neither `primary` nor `menu`
- **THEN** the frontend unit tests fail and name the feature

#### Scenario: Fill a slot from two features
- **WHEN** two manifests each declare an extension for `catalogResultExtras`, with orders 20 and 10
- **THEN** the slot's list holds the order-10 component first and the order-20 component second, without any edit to `AppShell.vue`

#### Scenario: Refuse an extension for an unknown slot
- **WHEN** a manifest declares an extension for a slot that is not one of the shared extension slots
- **THEN** the frontend unit tests fail and name the feature

#### Scenario: Refuse a section that names no entry
- **WHEN** a route names a section that is not the route name of any navigation entry
- **THEN** the frontend unit tests fail and name the feature and the route

#### Scenario: An entrypoint pulls its own feature into the initial bundle
- **WHEN** any `src/features/*/index.ts`, including one added by a new feature, statically imports or re-exports a value from its own feature or from a module outside the allowlist, such as `@/shared/cards`
- **THEN** lint fails with the entrypoint message

#### Scenario: A feature imports the generated schema
- **WHEN** a feature module imports `@/api/generated/schema` or the transport client module
- **THEN** lint fails with the API boundary message

### Requirement: Frontend Tests Load Lazy Modules Before Their Tests
A frontend component test file SHALL load, before its tests run, every lazy module its tests render: each lazy route view, through the route's own `import()` loader, and each async slot component the app shell provides, through the loader the shell passes to `defineAsyncComponent`. This applies whether a test awaits the navigation that renders the module, such as `renderApp(...)`, `await router.push(...)`, or the first render's `router.isReady()`, or does not, such as a user event or a redirect the page makes on its own. No test that renders a lazy module SHALL need the module's cold load to fit inside a Testing Library wait or inside a Vitest test or hook time budget, and no such test SHALL raise a wait's timeout, its test timeout, or a hook timeout to absorb module loading. Tests of the loading helpers themselves are exempt. Loading SHALL fail the test file when a named route does not exist or has no function component.

#### Scenario: Open a lazy route from the navigation on a loaded machine
- **WHEN** the full frontend Vitest suite runs while other processes keep every CPU busy, and the first test of a file clicks a navigation link into a lazy route
- **THEN** the routed view's heading appears within the default wait, because the file loaded the view before its tests ran

#### Scenario: Render a large view first on a loaded machine
- **WHEN** the full frontend Vitest suite runs near load 100 on the development machine, and the first test of a file renders a lazy route view whose cold load takes seconds
- **THEN** the test finishes inside Vitest's default per-test budget, because the file loaded the view before its tests ran

#### Scenario: Reach a shell slot on a catalog page
- **WHEN** a test renders a catalog page inside the app shell and waits for a control one of the shell's async slot components renders
- **THEN** the control appears within the default wait, because the file loaded the shell's slot components before its tests ran

#### Scenario: Name a route that does not exist
- **WHEN** a test file asks to load the view of a route name that no feature declares
- **THEN** the file fails while Vitest collects it, and the error names the route

### Requirement: Visible Outcome Notices
The Vue application SHALL show an action notice for each outcome or failure that the page the reader lands on does not state: a collection card saved, deleted, or imported; a deck created, updated, or deleted; a deck card or commander added, changed, or removed; a sign-out; an emailed-link sign-in that returns to a page in the application; and a redirect that refuses or fails. A progress message MUST reach the live region only, and a message the view shows MUST NOT also raise a notice.

#### Scenario: Show a delete
- **WHEN** an owner confirms deleting a group from the collection list
- **THEN** a success notice shows the same text the live region speaks, such as "Deleted 1 copy of Wastes."

#### Scenario: Show why an administrator route redirected
- **WHEN** a signed-in non-administrator opens `/admin`
- **THEN** the browser is at `/`, and a failure notice reading "You do not have access to that page." is shown there until dismissed

#### Scenario: Show an outcome after a save redirects
- **WHEN** an owner saves a collection import, creates a deck, or signs out
- **THEN** the page the application moves to shows a success notice for that outcome

#### Scenario: Show an emailed-link sign-in
- **WHEN** a reader confirms an emailed sign-in link whose return path is a page in the application
- **THEN** that page shows a success notice reading "You are signed in."

#### Scenario: Show a failure with no home on the page
- **WHEN** a deck change answers a conflict, or a sign-out does not complete
- **THEN** a failure notice states it and stays until dismissed

#### Scenario: Keep progress out of the stack
- **WHEN** the application says "Signing out…", "Checking your session…", or another progress message
- **THEN** the live region speaks it and no notice is shown

#### Scenario: Do not repeat a message the page shows
- **WHEN** a view shows its own message for an outcome, such as the deck import panel's "Import saved" notice or a playtest table message
- **THEN** no action notice is raised for it

### Requirement: Outcome Notice Links
After a print is added to the collection from a catalog page, the success notice SHALL carry a View In Collection link, and after a card is created from the manual card form it SHALL carry a View Card link. Each link MUST open `/cards/{id}` for the group the create answered. No other notice carries a link.

#### Scenario: Open the card just added from the catalog
- **WHEN** an owner saves the add-print dialog on a catalog page and follows View In Collection in the notice
- **THEN** the browser is at that group's `/cards/{id}` page, the notice is gone, and focus is on the page's heading

#### Scenario: Open the card just created by hand
- **WHEN** an owner saves a new card from the manual card form and follows View Card in the notice
- **THEN** the browser is at `/cards/{id}` for the group the create answered and the notice is gone

#### Scenario: Carry no link on other notices
- **WHEN** an owner saves an edit to a card, deletes a group, or saves an import
- **THEN** the success notice has no link

### Requirement: Deck Card Undo
Removing a card from a deck and changing a card's copies SHALL each raise a notice with Undo for that change, and only the last such change offers it. Undo MUST restore the removed entry's section, card, print, and copies, or the earlier copies, through the existing deck API, and MUST report its result in a notice. Undo MUST NOT be offered for an entry without a catalog card, after the deck canvas leaves the screen, or after the signed-in user changes. No other deck action offers Undo; outside decks, only an Add One from the catalog or from Quick Add offers it ("Add One From Catalog Detail", "Quick Add Page").

#### Scenario: Undo a removal
- **WHEN** an owner removes a card from a deck and presses Undo in the notice
- **THEN** the deck again holds that card in the same section with the same print and copies, and a success notice says it was restored

#### Scenario: Undo a copies change
- **WHEN** an owner adds one copy of a card twice and presses Undo
- **THEN** one notice with Undo was showing, and the card returns to the copies it had before the second change

#### Scenario: Offer Undo for the last change only
- **WHEN** an owner removes one card and then removes another
- **THEN** one notice with Undo shows, and it restores the second card

#### Scenario: Report an Undo that fails
- **WHEN** the reversing request answers a conflict, a validation problem, or an unexpected problem
- **THEN** one failure notice says the change could not be undone and names how to do it by hand, the deck shows its current contents after a conflict, and no second conflict notice is shown

#### Scenario: Withdraw Undo after another deck change
- **WHEN** a notice with Undo shows and the owner then adds a card from search or changes the commander
- **THEN** the notice with Undo is no longer shown

#### Scenario: Offer no Undo without a catalog card
- **WHEN** an owner removes a deck entry whose catalog card is no longer available
- **THEN** the removal notice has no Undo and leaves by itself

#### Scenario: Withdraw Undo when the user changes
- **WHEN** a notice with Undo shows and the signed-in user then changes
- **THEN** the notice with Undo is no longer shown

#### Scenario: Withdraw Undo when the deck leaves the screen
- **WHEN** an owner removes a card and then opens another page before pressing Undo
- **THEN** the notice with Undo is no longer shown

### Requirement: Application Navigation
The application header SHALL show a signed-in user at most four primary links, in this order: Collection, Decks, Catalog, and Analytics. Analytics MUST show only while the session status reports the analytics capability. The brand SHALL link to `/`, and the header MUST NOT show a separate "Home" link. Every other destination the header offers (Glossary, Engine Coverage, API Docs, Admin, Settings) and Sign Out SHALL be in the account menu ("Account Menu"). A signed-out visitor SHALL see the brand, the theme control, and a "Sign In" link, and MUST NOT see a primary link, a Primary Navigation landmark, or an Account landmark.

The primary links SHALL be one `nav` element named "Primary Navigation", inside the header element, rendered only while it holds a link. A primary link SHALL carry `aria-current="page"` on its own route and `aria-current="true"` on a route that names it as its section, and both SHALL show the same visible current mark.

Where another requirement of this capability says the header shows a link, that link is one of the primary links or an account menu item, as listed here.

#### Scenario: See the four primary links
- **WHEN** a signed-in user with the analytics capability opens any page at 1440 pixels
- **THEN** Primary Navigation holds exactly the links Collection, Decks, Catalog, and Analytics, in that order, and no "Home" link

#### Scenario: See three primary links without analytics
- **WHEN** a signed-in user without the analytics capability opens any page
- **THEN** Primary Navigation holds exactly Collection, Decks, and Catalog

#### Scenario: Go home from the brand
- **WHEN** a user on a page other than `/` selects the brand
- **THEN** the browser is at `/` and focus is on the page heading

#### Scenario: Visit signed out
- **WHEN** a signed-out visitor opens `/`
- **THEN** the header shows the brand, the theme control, and a "Sign In" link, and the page has no Primary Navigation or Account landmark and no "Account" button

#### Scenario: Mark the section of a child page
- **WHEN** a signed-in user opens a deck workspace at `/decks/:id`
- **THEN** the "Decks" primary link carries `aria-current="true"` and the visible current mark, and no other primary link is marked

### Requirement: Account Menu
The header SHALL show a signed-in user one "Account" button that opens and closes a list of items: the route links Glossary, Engine Coverage, Admin (only while the session status reports `isAdministrator`), and Settings; the API Docs link, which leaves the application for `/api/docs`; the theme control; and a "Sign Out" button as the last item. The button and its list SHALL sit in one `nav` element named "Account". The button MUST expose its state with `aria-expanded` and name the list with `aria-controls`; the list MUST be a list of links and buttons with no `menu`, `menuitem`, or `menubar` role. While the list is closed, none of its items may be focusable or exposed to assistive technology.

- **Keyboard and pointer:** the button SHALL toggle the list by Enter, Space, or a press, and opening MUST NOT move focus. Escape SHALL close the open list wherever focus is. A press outside the menu, focus moving to an element outside the menu, the browser hiding the page, a press on the item for the current address, and any route change after the navigation that first loads the page SHALL close the list; that first navigation MUST NOT close it. Closing MUST NOT move focus, except where it would leave focus nowhere, when the "Account" button SHALL take it: Escape, a followed item that changes only the query, an item that leaves the list while it holds focus, a press on the item for the current address, and a failed sign-out. The window losing focus MUST NOT close it.
- **Short viewports:** the open list MUST fit between the header and the bottom of the viewport and scroll inside itself when its items do not fit, so that every item, Sign Out included, can be brought fully into view by keyboard.
- **Current page:** an item whose route is the current route SHALL carry `aria-current="page"`. While the current route is an item's route, or names that item as its section, the closed "Account" button SHALL show an accent bottom-border current mark.
- **Sign Out:** "Sign Out" SHALL keep its label while it works and ignore further presses, and after sign-out focus MUST move to the page heading. A sign-out that fails SHALL close the list and put focus on the "Account" button.

#### Scenario: Open the menu
- **WHEN** a signed-in member presses the "Account" button
- **THEN** the button reports `aria-expanded="true"`, focus stays on it, and the list shows Glossary, Engine Coverage, API Docs, Settings, the theme control, and Sign Out, in that order, with no Admin link

#### Scenario: Show Admin to an administrator only
- **WHEN** an administrator opens the account menu
- **THEN** the list shows an "Admin" link to `/admin` between API Docs and Settings

#### Scenario: Close with Escape
- **WHEN** a keyboard user tabs into the open list and presses Escape
- **THEN** the list closes and focus is on the "Account" button, with a visible focus ring

#### Scenario: Close with Escape while focus is outside the menu
- **WHEN** the list is open, no element of the menu holds focus, and the user presses Escape
- **THEN** the list closes and focus is on the "Account" button

#### Scenario: Stay open through the first navigation
- **WHEN** a user opens the menu before the navigation that loads the page has finished
- **THEN** the list is still open once that navigation finishes

#### Scenario: Close when sign-out fails
- **WHEN** a user presses "Sign Out" and the sign-out request fails
- **THEN** the list is closed and focus is on the "Account" button

#### Scenario: Close when the browser hides the page
- **WHEN** the list is open and the browser hides the page, as it does when the user leaves for another site
- **THEN** the list is closed, so returning with Back shows a closed menu

#### Scenario: Press the item for the current address
- **WHEN** a user at `/glossary` presses "Glossary" in the open list
- **THEN** the browser stays at `/glossary`, the list closes, and focus is on the "Account" button

#### Scenario: Follow an item that changes only the query
- **WHEN** a user at `/glossary?q=flying` presses "Glossary" in the open list
- **THEN** the browser is at `/glossary`, the list is closed, and focus is on the "Account" button

#### Scenario: A focused item leaves the open list
- **WHEN** the list is open with focus on "Admin" and a session recheck finds the user is no longer an administrator
- **THEN** "Admin" is gone from the list and focus is on the "Account" button

#### Scenario: Close on navigation
- **WHEN** a user selects "Glossary" in the open list
- **THEN** the browser is at `/glossary`, the list is closed, and focus is on the page heading

#### Scenario: Close on an outside press
- **WHEN** a user presses anywhere outside the open menu
- **THEN** the list closes and focus does not move to the "Account" button

#### Scenario: Reach Sign Out on a short viewport
- **WHEN** a keyboard user opens the menu on a viewport about 640 pixels wide and 360 pixels tall and tabs to "Sign Out"
- **THEN** "Sign Out" is fully inside the viewport, with a visible focus ring

#### Scenario: Keep the menu open when the window loses focus
- **WHEN** the menu is open and the browser window loses focus and regains it
- **THEN** the menu is still open

#### Scenario: Mark the button on a menu page
- **WHEN** a signed-in user is on `/users/settings` with the menu closed
- **THEN** the "Account" button shows the current mark, and opening the menu shows "Settings" with `aria-current="page"`

#### Scenario: Sign out from the menu
- **WHEN** a signed-in user opens the menu and presses "Sign Out"
- **THEN** the session ends, the header shows "Sign In" and no "Account" button, and focus is on the page heading

### Requirement: Phone Primary Navigation Bar
At and below 34rem the primary links SHALL be shown as a bar at the bottom of the viewport, as the same `nav` element the wider layout uses and not a second copy, so the page has one "Primary Navigation" landmark at every width. The "Account" button SHALL stay in the header at the top right, and the header SHALL stay on screen while a signed-in user scrolls. The keyboard focus order SHALL be the skip link, the brand, the bar's links, the "Account" button, and then the page. No focused control may be hidden behind the bar or the header. A signed-out visitor MUST NOT see the bar. The bar's size, placement, and the space the page keeps for it are governed by frontend-design-system "Bottom Navigation Bar Layout".

#### Scenario: Show the bar on a phone
- **WHEN** a signed-in user opens `/cards` at 390 pixels
- **THEN** the primary links are at the bottom edge of the viewport, the "Account" button is in the header, and the document is no wider than the viewport

#### Scenario: Keep the last control clear of the bar
- **WHEN** a keyboard user at 390 pixels moves focus to the last focusable control of a page that is taller than the viewport
- **THEN** the control is fully visible above the bar and below the header

#### Scenario: Reach Account after scrolling
- **WHEN** a signed-in user at 390 pixels scrolls a long page to its end
- **THEN** the "Account" button is still visible at the top of the viewport

#### Scenario: Tab through the phone shell in order
- **WHEN** a keyboard user at 390 pixels tabs from the top of a signed-in page
- **THEN** focus visits the skip link, the brand, each bar link in order, and the "Account" button before any control of the page

#### Scenario: Keep one navigation landmark per name
- **WHEN** Playwright reads the landmarks of a signed-in page at 390 pixels and at 1440 pixels
- **THEN** each width has exactly one navigation landmark named "Primary Navigation" and exactly one named "Account"

### Requirement: Signed-In Home
The home route `/` SHALL show a signed-in user a start page, and a signed-out visitor the introduction page it shows today. Until the session status is known, and while it is a problem, the route SHALL show the introduction page without a sign-in action. The document title SHALL be "Home · Grimoire" in every state.

The start page SHALL have the heading "Home" and show, in this order:

- **Actions:** an "Add Cards" link, the page's one filled action, to the catalog's single-card add flow (`/catalog/mtg/cards?acquisition_context=single_card`), and a "New Deck" link to `/decks/new`.
- **Collection totals:** the owner's total copies, different cards (`different_cards`), and collection value as text, each with a Title Case label, read from the collection list's statistics, and a link to `/cards`. A collection with no priced cards SHALL show a dash for the value. An empty collection SHALL instead show a "No Cards Yet" state that says how to add cards and links to the import page.
- **Your decks:** under the heading "Your Decks", up to five of the owner's decks in the order the deck list read returns them, each a link to its workspace at `/decks/:id` with its format and update date, and a link to `/decks`. An owner with no decks SHALL instead see a "No Decks Yet" state that says to create one.

The start page MUST read through the app-owned API adapter with the same query keys the collection list and the deck list use, so that a list opened after Home, or Home opened after a list, shows the cached answer at once with no loading state and revalidates it in the background. It MUST NOT call an endpoint the collection and deck lists do not already call, and it MUST NOT refetch only because the window regained focus. Each of the two sections SHALL have its own loading, problem-with-retry, and empty states (except a problem a second read cannot mend, which links to the full page and offers no retry), a problem in one MUST NOT hide the other or the actions, and loading and problems SHALL be announced through one status line. The page SHALL meet "Accessible Responsive Baseline".

#### Scenario: Read the start page
- **WHEN** a signed-in owner with cards and seven decks opens `/`
- **THEN** the page shows the heading "Home", the "Add Cards" and "New Deck" links, the three collection totals, and the first five decks the deck list read returned, each linking to its workspace

#### Scenario: Return to a deck
- **WHEN** the owner selects a deck under Your Decks
- **THEN** the browser is at that deck's workspace

#### Scenario: Start with an empty account
- **WHEN** a signed-in owner with no cards and no decks opens `/`
- **THEN** the page shows "No Cards Yet" with a link to import cards, "No Decks Yet", and still offers "Add Cards" and "New Deck"

#### Scenario: Keep one filled action
- **WHEN** the start page renders in any state
- **THEN** "Add Cards" is the only filled button on the page

#### Scenario: Share the lists' cached reads
- **WHEN** a signed-in owner opens `/`, waits for the decks to show, and selects "Decks" in the primary links
- **THEN** the deck list shows its decks at once, with no loading status line, while it revalidates in the background

#### Scenario: One section fails
- **WHEN** the collection read answers a problem while the deck read succeeds
- **THEN** the totals section names the problem and offers a keyboard-operable retry, and the decks and both actions are still shown

#### Scenario: A problem a retry cannot mend
- **WHEN** the collection read answers that the collection is unavailable
- **THEN** the totals section names the problem and links to `/cards`, with no retry, and the decks and both actions are still shown

#### Scenario: Visit signed out
- **WHEN** a signed-out visitor opens `/`
- **THEN** the page shows the introduction heading "Build from the cards you own." with "Access Your Account" and "Explore The API Docs", and no collection or deck request is made

#### Scenario: Check the start page for accessibility
- **WHEN** Playwright renders the start page with data and with an empty account at 390 and 1440 pixels in light and dark schemes
- **THEN** nothing scrolls horizontally and axe reports no serious or critical finding

### Requirement: Application Icons
The release shell SHALL identify Grimoire with icons made from the Repository Owner's Grimoire emblem art: a 32-pixel and a 192-pixel PNG `icon`, a 180-pixel PNG `apple-touch-icon`, and a web app manifest. The manifest SHALL be served as `application/manifest+json`, SHALL name the app "Grimoire", start at `/`, and declare the `browser` display mode, and SHALL list a 192-pixel and a 512-pixel PNG icon with their sizes. Every icon and manifest URL the shell or the manifest names MUST be a content-hashed file beneath `/app-assets/assets/` that ASP.NET Core serves with immutable caching.

#### Scenario: The browser tab shows the emblem
- **WHEN** a browser loads the release shell
- **THEN** its head links a 32-pixel and a 192-pixel PNG icon, and each URL serves a PNG of that size with immutable caching

#### Scenario: A phone adds Grimoire to its home screen
- **WHEN** a client reads the shell's `apple-touch-icon` and its manifest
- **THEN** the touch icon is a 180-pixel PNG, and the manifest names "Grimoire", starts at `/`, declares the `browser` display mode, and lists 192-pixel and 512-pixel PNG icons whose URLs serve PNGs of those sizes with immutable caching

### Requirement: Collection List Search

The collection list SHALL offer a labelled search field, "Search Your Collection", with the hint "Matches card names, set codes, and notes.", that keeps its text in the URL as `q` with a history replace 300 milliseconds after the last keystroke, or at once on Enter, and sends it to the list route. The summary tiles SHALL describe the whole collection while a search is active. The status line SHALL call a group an entry and read "{n} of {total} entries match “{q}”, {order}." while groups match ("1 of 1 entry matches “{q}”, {order}." when the collection has one), "No entries match “{q}”." when none do, and "Search text can be at most 200 characters." for a longer `q`, in which case the view MUST send no list request. A collection with groups but no match SHALL show a "No Matching Cards" panel with a "Clear Search" button that removes `q` and focuses the field; an empty collection keeps its empty state. Text that matches in a group's name, set code, or notes SHALL be marked. The unsearched list MUST share its cached answer with Home.

#### Scenario: Search the collection

- **WHEN** an owner with 412 groups types `bolt` in the search field and three groups match
- **THEN** the URL becomes `/cards?q=bolt` by replace, the list shows the three groups with `bolt` marked, the status line reads "3 of 412 entries match “bolt”, by name.", and the tiles show the whole collection

#### Scenario: Open a searched address

- **WHEN** an owner opens `/cards?q=%20m10%20`
- **THEN** the field holds `m10`, the list request carries `q=m10`, and the URL is `/cards?q=m10`

#### Scenario: Clear a search with no match

- **WHEN** a search matches no group and the owner presses Clear Search
- **THEN** `q` leaves the URL, every group shows, and focus is in the search field

### Requirement: Catalog Owned Counts

For a signed-in user, each catalog list result with a display print SHALL show the owner's copies of that Oracle card, and each print row of a catalog detail page and its featured print SHALL show the owner's copies of that print. A held count SHALL read "Owned: {n}" and link to `/cards?q={name}`, with the accessible name "Owned: {n}, {name} in your collection"; a count of zero SHALL read "Not Owned" as text. The counts SHALL be read through the owned count route in requests of at most 50 Oracle cards, so that one catalog list page sends one request, and SHALL be refreshed after any collection change. While a count loads, when its read fails, and while the collection is unavailable, nothing MUST be shown in its place. The count on a print row MUST sit outside the row's link. A signed-out visitor sees no count.

#### Scenario: Show counts on catalog results

- **WHEN** a signed-in owner holding 5 copies of Lightning Bolt searches the catalog for `bolt`
- **THEN** the Lightning Bolt result shows "Owned: 5" linking to `/cards?q=Lightning+Bolt`, a result the owner does not hold shows "Not Owned", and one owned count request was sent for the page

#### Scenario: Show nothing when the count is unknown

- **WHEN** the owned count route answers the collection-unavailable outcome
- **THEN** no result and no print row shows a count or "Not Owned"

#### Scenario: Show counts per print

- **WHEN** an owner holding 4 copies of one print and 1 of another opens that card's detail page
- **THEN** those print rows show "Owned: 4" and "Owned: 1", every other print row shows "Not Owned", and following a row's link still opens that print

### Requirement: Add One From Catalog Detail

Beside each count on a catalog detail page, for a signed-in user, the application SHALL offer a secondary "Add One" button, named "Add One {SET} #{number}", that adds one copy of that print with its default finish, Near Mint, and no notes, without a dialog. On success it SHALL raise one success notice "Added 1 {name} ({SET} #{number}). You now own {n}." with Undo, where `{n}` is the answer's print copy count, replacing any earlier Add One notice. Undo SHALL send the add's copy identifiers to the undo route and report "Removed the copy of {name} ({SET} #{number})." or that the copy is no longer in the collection as a success, or that the copy was changed and kept or could not be removed as a failure. A failed add SHALL raise a failure notice naming the print. The add-print dialog SHALL remain.

#### Scenario: Add one copy and undo it

- **WHEN** an owner holding 4 copies of Lightning Bolt M10 #146 presses its Add One, then Undo
- **THEN** the notice reads "Added 1 Lightning Bolt (M10 #146). You now own 5.", the row shows "Owned: 5", and after Undo the copy is gone, the row shows "Owned: 4", and a notice reads "Removed the copy of Lightning Bolt (M10 #146)."

#### Scenario: Keep a copy changed before Undo

- **WHEN** an owner presses Add One, edits the new copy in another tab, and then presses Undo
- **THEN** the copy stays and a failure notice says it was changed after it was added, so it was kept

#### Scenario: Offer Undo for the last Add One only

- **WHEN** an owner presses Add One on two print rows in turn
- **THEN** one notice with Undo shows, and it removes the second print's copy

### Requirement: Quick Add Page

The collection SHALL offer a Quick Add page at `/cards/quick-add`, linked from the collection list's add tiles, with Finish (Print Default or Foil), Condition (default Near Mint), and Set (default Any Set) settings kept in the URL, a "Card Name" combobox, and an "Added This Visit" log. From 2 characters the combobox SHALL list up to 8 catalog cards, limited to the Set setting, each with a print, its print count, and the owner's copies of the card as "Owned: {n}" or "Not Owned". Enter or "Add One" SHALL add one copy of the active option's print with the settings, keep focus in the field with its text selected, announce the result, and put the add at the top of the log as "{name} · {SET} #{number} · {Finish} · {Condition}" with "Now {n} owned" and Undo. Right Arrow or "Other Prints" SHALL list the card's prints, limited to the Set setting, for the same choice; Shift+Enter or "Full Form" SHALL open the catalog's add-print dialog for the active print, at `/catalog/mtg/cards/{oracleCardId}?add_print=true&catalog_print_id={printId}&acquisition_context=single_card`, with the print's own defaults. A Foil setting for a print with no foil finish MUST add nothing and say "{SET} #{number} has no foil finish. Choose another print, or set Finish to Print Default." The first option SHALL become active when results for the current text arrive; Enter while those results are pending SHALL wait for them and then add the first option, and Enter MUST never add an option from earlier text. Undo on a log row SHALL behave as Undo after Add One and mark the row "Removed", "Kept: changed since it was added", or "Already removed". The page MUST raise no notice for a successful add, MUST work by keyboard alone, and MUST keep one filled action.

#### Scenario: Add cards in a keyboard loop

- **WHEN** an owner on `/cards/quick-add` types `counter` and presses Enter, then types `bolt` and presses Enter
- **THEN** one copy of each card's shown print is saved in Near Mint with its print default finish, focus is in the Card Name field after each add, and the log lists the Lightning Bolt add above the Counterspell add

#### Scenario: Keep the settings in the address

- **WHEN** an owner sets Finish to Foil, Condition to Light Played, and Set to MH2, and reloads the page
- **THEN** the URL is `/cards/quick-add?finish=foil&condition=light_played&set=MH2`, the settings are still chosen, and the combobox lists only MH2 prints

#### Scenario: Refuse a foil add for a print without foil

- **WHEN** the Finish setting is Foil and the owner presses Enter on a print with only a nonfoil finish
- **THEN** nothing is saved and the page says the print has no foil finish

#### Scenario: Undo a log row

- **WHEN** an owner presses Undo on a log row whose copy is untouched
- **THEN** the copy is removed, the row reads "Removed", and focus is in the Card Name field

#### Scenario: Press Enter before the results arrive

- **WHEN** an owner types `bolt` after `counter` and presses Enter while the results for `bolt` are still pending
- **THEN** the page waits for them and adds the first `bolt` option, and no Counterspell copy is added

#### Scenario: Open the add dialog for the chosen print

- **WHEN** an owner presses Shift+Enter on the Lightning Bolt M10 #146 option
- **THEN** the catalog page for Lightning Bolt opens with the add-print dialog for M10 #146 and the single-card context, and nothing is saved until the owner saves the dialog

#### Scenario: Pick another print

- **WHEN** an owner presses Right Arrow on an option and then Enter on the second print listed
- **THEN** one copy of that second print is saved

### Requirement: Shared Extension Slots

The application SHALL declare three array-valued extension slots in shared code: `catalogResultExtrasSlotKey` with the props `oracleCardId`, `name`, and `displayPrintId`, rendered in each catalog list result that has a display print; `catalogPrintExtrasSlotKey` with the props `printId`, `oracleCardId`, and `name`, rendered beside each catalog detail print row, outside its link, and on the featured print; and `collectionCardActionsSlotKey` with the props `groupId`, `catalogPrintId`, `oracleCardId`, and `name`, rendered in the collection detail page's action row. Each view SHALL render the slot's components in order and nothing when the list is empty. The catalog feature MUST NOT import the collection feature or any other feature that fills a slot.

#### Scenario: Render the catalog with no providers

- **WHEN** the catalog list and a catalog detail page render with every slot list empty
- **THEN** no owned count, no Add One, and no empty wrapper element appears, and the pages are the same as before this requirement

#### Scenario: Render a provider outside the print row's link

- **WHEN** a provider fills `catalogPrintExtrasSlotKey`
- **THEN** its component renders once per print row and once on the featured print, and no rendered control is inside an `a` element of the row

### Requirement: Collection Import And Export Page

The collection feature SHALL serve `/cards/import-export`, titled Import And Export, with an Import From A File section and an Export To A File section, each offering a labeled choice of file type: ManaBox CSV and Grimoire backup. The import choice SHALL default to ManaBox CSV and the export choice to Grimoire backup.

- **Import, shared:** the section MUST state that nothing changes until the owner selects Save, MUST offer one labeled file control whose accepted types follow the chosen file type, and MUST preview a chosen file at once. Changing the file type MUST discard any held preview and empty the file control. A held preview MUST register with the shared unsaved-work registry, and choosing another file MUST discard it. Save MUST send only the held file, the mode, and the preview fingerprint. The page MUST branch on the Problem `type` for the import stale and import incomplete Problems, which the shared Problem classifier MUST classify as their own kinds, and render an incomplete answer's rebuilt preview by its `format`.
- **Import, ManaBox CSV:** the section MUST offer no mode choice, send mode `add`, and behave as "Collection Experience" describes for import.
- **Import, Grimoire backup:** the section MUST offer a labeled mode choice of Merge (the default) and Replace, each with a one-line description of its effect (Merge's saying that copies deleted since the backup come back). Changing the mode while a preview is held MUST preview the same file again in the new mode. The view MUST render uploading, file-refused (naming the file-level issue and its message), preview, saving, stale, and saved states. The preview MUST show the nonzero totals, the issues with their copy index and code and the issue counts, and the change groups in pages of 100 with Previous Changes and Next Changes buttons and a line naming the shown range, with a note when either list was truncated. Save MUST appear only for a complete preview, labeled Merge Into Collection or Replace Collection. A replace whose preview deletes copies MUST first open a modal confirmation dialog with an accessible name that names the number of copies it deletes; Escape or Cancel MUST close it, return focus to Save, and send nothing. When a complete preview's document names another account (`account` `other`), the preview MUST say, before Save, that the backup came from another Grimoire account and that its copies will be added as new copies: for Merge, also that merging it again will add them again and that Replace makes the collection match an older backup of the owner's own; for Replace, also, when the preview deletes copies, that every copy now in the collection will be deleted. When that backup's `source` is `ios`, the note MUST also say that replacing the iPhone's collection with a backup exported here keeps the iPhone in step with this account. The replace dialog for such a backup MUST say that it deletes all of the collection's copies, naming the count, with a singular form for one copy. The file-refused state and an incomplete preview MUST NOT show the note. Save on such a complete preview that adds copies MUST NOT send at once: it MUST first open a modal confirmation dialog with an accessible name, which for a Replace that deletes copies is the replace dialog with that text and otherwise asks whether to add the backup's copies as new copies, naming how many; Escape or Cancel MUST close it, return focus to Save, and send nothing. While the held preview's document names no account (`account` `none`), the section MUST offer, below the mode choice, a labeled choice of "Match copies by ID" (the default) and "Add every copy as new", each with a one-line description of its effect; changing it MUST preview the same file again; choosing another file or file type MUST reset it to the default; Save MUST send it. With "Add every copy as new" chosen, a complete preview MUST say that every copy in the backup will be added as a new copy (for Merge, that merging it again will add them again; for Replace, when the preview deletes copies, that every copy now in the collection will be deleted), and the replace dialog MUST say that it deletes all of the collection's copies. A preview whose document names the owner's account or another account MUST NOT offer the choice. A stale answer MUST discard the preview and ask the owner to choose the file again; success MUST announce the counts and return to `/cards`.
- **Export:** the section MUST show, for the chosen file type, how many copies the file will hold and, when any are left out, how many and why, from the export summary, and MUST offer a download link labeled Download Backup or Download ManaBox CSV whose address is that format's browser export route, taken from the generated-client adapter, so the browser saves the file the server names without the page holding it in memory. The link MUST work while the summary loads or after it fails.
- **States:** the page MUST render the collection-unavailable state.

#### Scenario: Download a backup

- **WHEN** a signed-in owner keeps Grimoire backup selected under Export To A File and selects Download Backup
- **THEN** the browser saves a `.grimoirebackup` file holding the owner's collection

#### Scenario: See what a ManaBox CSV leaves out

- **WHEN** an owner with 12 Pokémon copies chooses ManaBox CSV under Export To A File
- **THEN** the page states how many copies go into the file and that 12 copies are left out as not Magic cards, and offers Download ManaBox CSV

#### Scenario: Preview a merge before saving

- **WHEN** a signed-in owner chooses Grimoire backup under Import From A File and a valid backup with Merge selected
- **THEN** the page shows the totals and the change groups, states that nothing has changed, and changes nothing until the owner selects Merge Into Collection

#### Scenario: Preview another account's backup

- **WHEN** a signed-in owner chooses, with Merge selected, a backup whose preview names another account
- **THEN** the page states that the backup came from another Grimoire account, that its copies will be added as new copies, and that merging it again will add them again

#### Scenario: Confirm before merging another account's backup

- **WHEN** a signed-in owner previews, with Merge selected, another account's backup that adds 3 copies, and selects Merge Into Collection
- **THEN** a dialog asks whether to add the backup's 3 copies as new copies, and nothing is sent until the owner confirms

#### Scenario: Cancel adding another account's backup

- **WHEN** a signed-in owner previews, with Merge selected, another account's backup, selects Merge Into Collection, and presses Escape in the dialog that opens
- **THEN** the dialog closes, focus returns to Merge Into Collection, and nothing is sent

#### Scenario: Add a backup naming no account as new

- **WHEN** a signed-in owner chooses, with Merge selected, a backup whose preview names no account, and selects "Add every copy as new"
- **THEN** the page previews the same file again, states that every copy in the backup will be added as a new copy and that merging it again will add them again, and Save sends that choice

#### Scenario: No choice for an account-named backup

- **WHEN** a signed-in owner chooses a backup whose preview names their own account or another account
- **THEN** the page offers no choice about matching copies by ID

#### Scenario: Replace with another account's backup

- **WHEN** a signed-in owner with one copy chooses, with Replace selected, a backup whose preview names another account, and selects Replace Collection
- **THEN** the preview states that the backup's copies will be added as new copies and that every copy now in the collection will be deleted, and the dialog says that it deletes the 1 copy in the collection and adds the backup's copies as new copies

#### Scenario: Switch to replace after a preview

- **WHEN** the owner switches the mode to Replace while a merge preview is held
- **THEN** the page previews the same file as a replace and shows the copies it would delete

#### Scenario: Cancel a destructive replace

- **WHEN** the owner selects Replace Collection on a preview that deletes 12 copies and then presses Escape in the dialog that names the 12 copies
- **THEN** the dialog closes, focus returns to Replace Collection, and nothing is sent

#### Scenario: Save a stale backup preview

- **WHEN** the owner selects Save and the server answers that the backup preview is stale
- **THEN** the page discards the preview, leaves the collection unchanged, and asks the owner to choose the file again

#### Scenario: Refuse a newer backup

- **WHEN** the owner chooses a backup whose version is 2
- **THEN** the page renders the file-refused state with the message to update Grimoire

#### Scenario: Switch the import file type

- **WHEN** the owner holds a ManaBox CSV preview and switches Import from to Grimoire backup
- **THEN** the page discards the preview, empties the file control, and selects Merge

### Requirement: Collection Export In Progress Notice

The Vue application SHALL tell the owner, in the tab that made a collection change, when the change was saved while an export of their collection was running. The generated-client adapter SHALL signal once for each `2xx` answer of the collection create, update, delete, undo, and import apply calls whose `X-Grimoire-Collection-Export-Running` header is exactly `true`, and no other answer SHALL signal. For each signal, no sooner than the next animation frame after the answer arrived and then after the current task, so that a notice the change raises in the same task is rendered first, the shell SHALL raise one warning action notice with the text "This change was saved, but it won't be in the export of your collection that is running now. Export again after that export finishes to include it.", which MUST be spoken through the shell's polite live region, MUST stay until dismissed, and MUST replace, not repeat, a showing notice of the same kind. The change itself, its own notice or message, and any navigation after it MUST be unaffected, and the notice MUST be shown on every page that can make a collection change, including the Import And Export page.

#### Scenario: Delete during an export

- **WHEN** an owner deletes a group from `/cards` and the delete's answer carries `X-Grimoire-Collection-Export-Running: true`
- **THEN** the list shows the deletion as usual, and the Notices region also shows the export notice as a warning, which is announced and stays until dismissed

#### Scenario: Save a card that redirects

- **WHEN** an owner saves the card form and the answer carries the export-running header
- **THEN** the application returns to `/cards` as usual and the export notice is still showing there

#### Scenario: Several changes during one export

- **WHEN** an owner makes three changes during one export, each answer carrying the header
- **THEN** one export notice shows, not three

#### Scenario: No export running

- **WHEN** a change's answer has no export-running header
- **THEN** no export notice appears

#### Scenario: Check the export notice for accessibility

- **WHEN** Playwright shows the export notice after a fresh user's delete on `/cards`, at 390 and 1440 pixels in each of the matrix's three color schemes
- **THEN** axe reports no serious or critical finding, the notice's stripe is the warning color, and its Dismiss button is reachable by keyboard

### Requirement: Set Symbol Rarity Tint
The set badge SHALL draw a print's set symbol in the print's rarity tint on the catalog's print rows, the catalog detail's featured print, and the collection card form's catalog print. With case ignored, an uncommon print's symbol SHALL be drawn in `--rarity-uncommon`, a rare print's in `--rarity-rare`, and a mythic print's in `--rarity-mythic`; a common, special, or bonus print's symbol, that of a print with any other rarity or none, and that of a badge given no rarity SHALL be drawn in its own colors. A set without a symbol image SHALL show its code in `--set-badge-text` whatever the rarity. The three rarity tokens and `--set-badge-bg` SHALL each have one value in every palette block, and the palette test MUST fail when a rarity token is below 3:1 against `--set-badge-bg`. The symbol SHALL load only as an image from the link the API gives, under the shell's `img-src` policy for catalog images, and the badge SHALL stay hidden from assistive technology. A browser that cannot apply the tint SHALL show the symbol untinted.

#### Scenario: Rarity on catalog print rows
- **WHEN** a signed-in user opens Lightning Bolt's catalog detail
- **THEN** the set symbol of its mythic print row is drawn in `--rarity-mythic`, its rare row's in `--rarity-rare`, its uncommon row's in `--rarity-uncommon`, and its common row's in the symbol's own colors

#### Scenario: Rarity on the featured print and the collection form
- **WHEN** a signed-in user opens a mythic print's detail page and its add-to-collection form
- **THEN** the featured print's set badge and the form's print badge are both marked mythic

#### Scenario: The tint keeps its contrast
- **WHEN** a contributor sets a rarity token to a color below 3:1 against `--set-badge-bg`, or gives a rarity token a different value in the dark blocks
- **THEN** the frontend's palette test fails and names the token

#### Scenario: How a tinted symbol loads
- **WHEN** a page shows tinted set badges
- **THEN** each symbol is requested only from its `icon_svg_uri`, as an image, and no other request is made for it

### Requirement: Collection Edit Confirmation

The collection edit form changes every copy of the entry it was opened for. While that entry holds more than one copy, the form SHALL say so above its fields: "Changes here apply to all {n} copies."

Every save of an edit MUST first read the entry's current copy count and details; when that read fails, nothing is sent and the form says so with its values kept, except that a missing entry or an unavailable collection shows its problem state in the form's place. Saving an edit whose quantity is a whole number of at least one and below that count MUST NOT send at once. It MUST first open a modal confirmation dialog with an accessible name that asks "Remove {r} of {n} copies of {name}?", says how many copies stay, says when the kept copies take details that differ from the entry's current ones and the removed ones are not kept as they were, and says that this cannot be undone. What the dialog says MUST follow the entry's current copy count and details while it is open; when a refreshed count leaves nothing to remove, the dialog closes and nothing is sent. Its confirming button MUST name the number of copies removed. Escape or Keep Editing MUST close it, return focus to the control that had it, keep every value in the form, and send nothing. Any other save MUST send with no dialog. When that read finds that the entry's printing has changed, and the owner has not chosen one in the catalog, nothing is sent: the form shows the new printing, keeps what the owner had typed where the new printing allows it, and says that nothing was saved and why. A number that changes while the dialog is open MUST be announced.

After a save, the success notice MUST state what the edit did beyond changing details: how many copies it removed, and, when the answered copy count is higher than the quantity sent, how many matching copies the owner already had and how many there are in all. An edit that did neither keeps "Card updated successfully."

#### Scenario: Say what an edit covers

- **WHEN** an owner opens the edit form for an entry with three copies, and then for one with a single copy
- **THEN** the first form says "Changes here apply to all 3 copies." and the second says nothing about copies

#### Scenario: Ask before an edit removes copies

- **WHEN** an owner with three near mint copies of Lightning Bolt sets Quantity to 1 and Condition to Damaged and saves
- **THEN** a dialog asks "Remove 2 of 3 copies of Lightning Bolt?", says that 1 copy stays with the details on the form and the other 2 are not kept as they were, and nothing is sent until the owner chooses Remove 2 Copies

#### Scenario: Keep editing

- **WHEN** the owner presses Escape in that dialog
- **THEN** the dialog closes, the form still holds Quantity 1 and Condition Damaged, focus is back on the control that had it, and nothing was sent

#### Scenario: The entry changed in another window

- **WHEN** another window sets an entry's three copies to Damaged while this form holds Near Mint, and the owner sets only Quantity to 1 here and saves
- **THEN** the dialog says that 1 copy stays with the details on the form, not that it stays as it is

#### Scenario: Retry a save whose answer was lost

- **WHEN** an owner changes the condition of two copies so that they join an entry that holds one, the server applies it, the answer is lost, and the owner saves again
- **THEN** the form reads the entry, finds three copies, and asks "Remove 1 of 3 copies of {name}?" before sending anything

#### Scenario: Save after the printing changed elsewhere

- **WHEN** an owner types notes and presses Save after another window has changed the entry's printing
- **THEN** nothing is sent, the notes are still in the form, the new printing shows, and the form says nothing was saved because the printing changed in another window

#### Scenario: Save without a question

- **WHEN** an owner raises the quantity, or changes only the condition, and saves
- **THEN** the save is sent with no dialog

#### Scenario: Say that copies were combined

- **WHEN** an owner changes the condition of two copies so that they match an entry that already holds one, and saves
- **THEN** the success notice says they were combined with 1 matching copy the owner already had, for 3 copies in all

### Requirement: Return To The Collection List

When an owner opens an entry's card page or edit form from the collection list, the application SHALL return them to the same list. Saving or cancelling an edit that returns to the list, and Back To Collection on the card page, MUST open `/cards` with the search and sort the list had. Once the list has loaded, focus MUST move to the link of the entry they left, scrolled into view, found by its identifier or, when a save combined it with another entry, by its saved details. If the list no longer shows that entry, focus stays on the page heading. If the owner has already moved focus elsewhere, or changed the search or order, it MUST NOT be moved. An edit answered after the owner has left its form MUST NOT navigate; a saved edit's notice still shows.

The place is held in memory, for the signed-in owner and that one card only. It MUST NOT appear in the address or be stored in the browser, and opening the collection any other way, browser Back and Forward included, MUST show the list its address names, treat focus and scroll as any page change does, and forget the place. The pack context's cancel, and an edit opened from the card page, which returns there, are unchanged.

#### Scenario: Save an edit from a search

- **WHEN** an owner searches the collection for `bolt`, sorted by highest value, opens Edit on the third result, changes its notes, and saves
- **THEN** the browser is at `/cards?q=bolt&sort=value_desc`, and focus is on that entry's link, in view

#### Scenario: Cancel an edit

- **WHEN** the owner cancels instead
- **THEN** the browser is at the same address with focus on the same link

#### Scenario: Return by way of the card page

- **WHEN** an owner opens a result's card page, edits it, saves, and follows Back To Collection
- **THEN** the browser is at the searched list with focus on that entry's link

#### Scenario: Return after copies were combined

- **WHEN** a saved edit makes the entry match another one, so the list shows one entry under the other's identifier
- **THEN** focus is on that one entry's link

#### Scenario: Use browser Back after a return

- **WHEN** an owner returns from an edit to the searched list, opens another entry's card page, and uses browser Back
- **THEN** the searched list opens with the browser's own scroll position, and focus is not moved to the second entry's link

#### Scenario: Open the collection afresh

- **WHEN** an owner leaves a searched list for a card page and then selects Collection in the primary links
- **THEN** the browser is at `/cards` with no search, and focus is on the page heading

### Requirement: Plain Collection Wording

On the collection, Home, catalog list, and analytics pages, visible text and accessible names SHALL call a set of matching copies, which these specifications call a group, an entry, and SHALL NOT use the words premium, snapshot-backed, server-side, persisted, API-backed, internal account, Oracle-card, catalog-backed, acquisition context, or fallback. The collection summary and Home SHALL label `different_cards` "Different cards" (Title Case on Home) and MUST NOT present `unique_cards` as a number of cards. Counts of copies, cards, entries, and rows on those pages SHALL use a thousands separator. The card page MUST NOT show record or print identifiers. An entry added by hand SHALL be marked "Manual", and an entry with a catalog print SHALL carry no such mark. The administrator console's tier names are unchanged.

#### Scenario: Read the collection summary

- **WHEN** an owner with 11,718 copies in 5,552 entries of 3,958 different cards opens `/cards`
- **THEN** the tiles read 11,718 for total copies and 3,958 for different cards, and the status line reads "Showing 5,552 entries, by name."

#### Scenario: Read a card page

- **WHEN** an owner opens the card page of an entry with a catalog print
- **THEN** the page shows no identifier and no source mark

#### Scenario: Read the export summary

- **WHEN** an owner with 11,718 copies opens the export section for a Grimoire backup
- **THEN** it reads "11,718 copies go into this file."

#### Scenario: Finish a ManaBox import

- **WHEN** an owner saves an import that adds 5 copies to 2 entries and skips 1 row
- **THEN** the notice reads "Imported 5 copies into 2 entries and skipped 1 row."
