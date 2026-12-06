## ADDED Requirements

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
At and below 34rem the primary links SHALL be shown as a bar at the bottom of the viewport, as the same `nav` element the wider layout uses and not a second copy, so the page has one "Primary Navigation" landmark at every width. The "Account" button SHALL stay in the header at the top right, and the header SHALL stay on screen while a signed-in user scrolls, except on a viewport no taller than 30rem, where it scrolls away with the page and the bar stays. The keyboard focus order SHALL be the skip link, the brand, the bar's links, the "Account" button, and then the page. No focused control may be hidden behind the bar or the header. A signed-out visitor MUST NOT see the bar. The bar's size, placement, and the space the page keeps for it are governed by frontend-design-system "Bottom Navigation Bar Layout".

#### Scenario: Show the bar on a phone
- **WHEN** a signed-in user opens `/cards` at 390 pixels
- **THEN** the primary links are at the bottom edge of the viewport, the "Account" button is in the header, and the document is no wider than the viewport

#### Scenario: Keep the last control clear of the bar
- **WHEN** a keyboard user at 390 pixels moves focus to the last focusable control of a page that is taller than the viewport
- **THEN** the control is fully visible above the bar and below the header

#### Scenario: Reach Account after scrolling
- **WHEN** a signed-in user at 390 pixels scrolls a long page to its end
- **THEN** the "Account" button is still visible at the top of the viewport

#### Scenario: Let the header scroll away on a short viewport
- **WHEN** a signed-in user at 320 by 256 pixels scrolls a long page to its end
- **THEN** the header has scrolled out of view, the bar is still at the bottom edge of the viewport, and before scrolling the open account panel ends inside the viewport with "Sign Out" reachable in it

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
- **Collection totals:** the owner's total copies, unique cards, and collection value as text, each with a Title Case label, read from the collection list's statistics, and a link to `/cards`. A collection with no priced cards SHALL show a dash for the value. An empty collection SHALL instead show a "No Cards Yet" state that says how to add cards and links to the import page.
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

## MODIFIED Requirements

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

### Requirement: Feature-Owned Frontend Registration
Each frontend feature SHALL declare its routes and its navigation entries in its own `src/features/<name>/index.ts`, through one exported `feature` manifest, and the app layer SHALL collect every manifest by pattern with Vite's `import.meta.glob`, so that adding, removing, or changing a feature's routes or navigation entries edits no file outside that feature. Every route component in a manifest SHALL be an `import()` loader. Navigation entries SHALL carry a label, a named route, a visibility (`signedIn`, `analytics`, or `administrator`), a placement (`primary` for the primary links or `menu` for the account menu), and a numeric order within that placement; the shell SHALL render each placement's entries by order, then by route name. The shell SHALL declare its own account menu links, such as the API documentation link, as ordered items in the same list, so that no entry's position depends on a fixed order value in the shell. A route MAY name the navigation entry it belongs under as its section, by that entry's route name. The collector SHALL sort manifests by feature directory name, and the frontend unit tests SHALL fail when two features declare the same route name or route path, when a navigation entry names no declared route, when a navigation entry has no valid placement or visibility, when a route's section names no navigation entry, when a manifest is missing or malformed, or when a feature directory has no `index.ts`.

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

#### Scenario: Refuse a section that names no entry
- **WHEN** a route names a section that is not the route name of any navigation entry
- **THEN** the frontend unit tests fail and name the feature and the route

#### Scenario: An entrypoint pulls its own feature into the initial bundle
- **WHEN** any `src/features/*/index.ts`, including one added by a new feature, statically imports or re-exports a value from its own feature or from a module outside the allowlist, such as `@/shared/cards`
- **THEN** lint fails with the entrypoint message

#### Scenario: A feature imports the generated schema
- **WHEN** a feature module imports `@/api/generated/schema` or the transport client module
- **THEN** lint fails with the API boundary message
