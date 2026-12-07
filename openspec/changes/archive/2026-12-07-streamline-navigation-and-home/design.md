This design cuts the header to four primary links and one account menu, turns the primary links into a bottom bar on a phone, renames Rules Support to Engine Coverage in everything a reader sees, and makes the signed-in Home a start page built from two reads the app already makes. It needs no backend work as planned. The owner answered its six product choices and confirmed its six smaller defaults on 12/6/2026, taking the recommended answer to each.

## Context

See `proposal.md` for the motivation. The facts that shape the approach, read at `main` commit `3666a3f5`. Paths are under `src/frontend/src/` unless they start with `docs/`, `src/`, `openspec/`, or `scripts/`.

**Shell And Manifests**

- `app/AppShell.vue` renders one `nav` named "Primary Navigation" inside the `header` element. It filters `featureNav` by each entry's visibility, then splits the result around a hard-coded `<a href="/api/docs">API Docs</a>` with `apiDocsNavOrder` (`70`) from `app/features.ts`. Beside the `nav`, `.site-account` holds `ThemeControl`, and either a "Sign Out" button or a "Sign In" link (hidden on the sign-in route).
- `shared/featureManifest.ts` defines `FeatureNavEntry` as a label, a named route, a visibility (`always`, `signedIn`, `analytics`, `administrator`), and an order. Only the home entry uses `always`.
- The entries today, by order: Home 10, Catalog 20, Rules Support 22, Glossary 25, Collection 30, Decks 40, Analytics 50, Admin 60, the shell's API Docs at 70, Settings 80. The playtest feature has none.
- `featureProblems` in `app/features.ts` checks manifests, and `app/features.test.ts` pins the collector's glob and its checks.
- The header is `position: sticky` on `--layer-header` and wraps. The shell measures its height into `--header-block-size`, which `html` reads as `scroll-padding-top` (`app/styles.css`). At `(width <= 34rem)` the header is `position: static` and the scroll padding is zero.
- `styles.css` holds two unused rules, `.site-account-link` and its current-page variant. Nothing in `src` or `e2e` uses the class.
- `app/foundations.test.ts` governs padding and scroll padding among other properties (`app/styleSources.ts`). In a governed value, the fallback of a `var()` must itself be a `var()` reference, a custom property that is not a palette or foundation token is rejected unless it has such a fallback, and `env()` is rejected. `styles.css` already passes with `var(--header-block-size, var(--header-height))`. Sizes and offsets (`min-height`, `max-height`, `bottom`, `inset`) are free properties.
- The session status (`AccountSessionStatus` in `api/generated/schema.ts`) carries `email`, `isAdministrator`, and `hasAnalyticsCapability`. It has no display name.
- The only menu in the app is `features/decks/DeckCardMenu.vue`, an ARIA `menu` of actions with arrow-key movement. It is internal to the decks feature, and the lint boundary rules keep the app layer from importing a feature's internals.
- `RouterLink` sets `aria-current="page"` on an exact match only. The deck list and a deck workspace are sibling route records, so a workspace marks no link. The guide lists this under Known Gaps, Navigation.
- When the path changes, `app/router.ts` moves focus to the new view's `h1[tabindex="-1"]`. `useFocusRecovery(signedIn, header, viewHeading)` in the shell moves focus to the heading when the signed-in state changes while focus is in the header.

**Notice Stack**

- `app/NoticeStack.vue` is `position: fixed` with `bottom: env(safe-area-inset-bottom)` on `--layer-notice` (`50`), across the full width with `--space-lg` padding. While notices show, it sets `scroll-padding-bottom` on the root element from script to the distance from its top edge to the bottom of the viewport, and removes the property when it is empty.
- The only positioned elements in the app are the skip link, the header, and the notice stack. No feature fixes or sticks anything to the bottom of the screen.

**Home**

- `features/home/HomeView.vue` shows the emblem, the heading "Build from the cards you own.", a lede, and buttons: "Open The Catalog" and "Open Your Collection" when signed in, "Access Your Account" when signed out, and "Explore The API Docs" always. While the session is unknown or a problem, it shows neither the signed-in nor the signed-out buttons.
- The home view is the default route's lazy entry, so `src/frontend/scripts/check-bundle-budgets.mjs` counts it against the 256,000 byte initial budget.
- `listDecks()` in `api/decks.ts` answers `DeckList`, whose `DeckSummary` items carry `id`, `name`, `format`, `insertedAt`, and `updatedAt`. There is no card count.
- The server returns the deck list by `updated_at` descending (`IDeckWorkspaceReader.ListAsync` and the `deck-management-and-import` spec's transport table). **`decks.updated_at` changes only when a metadata update changes the name, format, or notes** (`DeckConstructionService`, and the remark in `DeckConstructionServices.cs`). Adding, removing, or changing a card does not move it. The `commander-playtesting` spec hashes `updated_at` into the playtest deck fingerprint.
- `listCollectionCards(sort)` in `api/collection.ts` answers the whole list of groups with `meta.stats` (`CollectionStats`: `total_copies`, `unique_cards`, `total_value_usd_display`, and four more counts). `GET /app-api/collection/cards` takes only `sort`; it has no page size, so there is no cheap totals-only read.
- `CollectionStats` has seven members: `total_value_usd`, `total_value_usd_display`, `total_copies`, `unique_cards`, `priced_groups`, `missing_finish_groups`, and `missing_price_groups`. The collection page shows the value, the copies, and the unique cards as tiles.
- The collection and deck lists key their reads by owner: `['collection', owner, 'list', sort]` in `features/collection/queries.ts` and `['decks', owner, 'list']` in `features/decks/queries.ts`. Each file has its own copy of `useOwner()`, and `features/playtest/queries.ts` has a third.
- `main.ts` builds the `QueryClient` with `retry: false` and no `staleTime`, and neither list view sets one. A cached answer is therefore stale at once: a view that mounts with it shows it without a loading state and refetches in the background. The collection reads also refetch when the window regains focus.
- Lint (`src/frontend/eslint.config.js`) forbids one feature importing another. Any layer may import `src/shared` and `src/api`, and `shared/session.ts` already imports `@/api`.
- The collection page's add tiles lead to `/catalog/mtg/cards?acquisition_context=single_card`, the same with `pack`, `/cards/new?game=other&acquisition_context=manual`, and `/cards/import`. The deck list's "New deck" button leads to `/decks/new`.
- `formatLabel` and `dateLabel`, which the deck list uses for "Commander · Updated …", are in `features/decks/presentation.ts`.

**Rules Support Text**

- The reader-visible name appears in six source files: `features/catalog/index.ts` (the navigation label and two route titles) and, under `features/catalog/rules-support/`, `RulesSupportOverview.vue`, `RulesSupportFormatView.vue`, `RulesSupportRegion.vue`, `RulesSupportProblem.vue`, and `presentation.ts`. The badge labels are "Rules: Verified", "Rules: Covered", and "Rules: Not supported".
- The glossary already calls the same facts "engine status" (`features/glossary/index.ts`).
- The server's problem titles ("Rules support is unavailable.") are not shown; `RulesSupportProblem.vue` and `presentation.ts` hold the copy.

**Tests**

- The browser projects are `mobile-390` (390 by 844) and `desktop-1440` (`src/frontend/playwright.config.ts`). 390 pixels is 24.4rem, inside the narrow breakpoint.
- "Sign Out" is how tests know a user is signed in: `e2e/support/fixtures.ts` ends its sign-in helper with `expect(Sign Out).toBeVisible()`, and the tests name the button 33 times in 14 files: that helper and 32 more places. `e2e/catalog-journeys.e2e.ts` also lists `button:Sign Out` and `a:API Docs` in its keyboard-order check, and measures each stop against the sticky header.

## Owner Decisions (12/6/2026)

The owner made four decisions for this change on 12/6/2026. They are final and recorded as given:

1. **Primary navigation.** Four primary links in this order: Collection, Decks, Catalog, Analytics (Analytics still only for users with the analytics capability). The brand links Home; the "Home" navigation link goes away. Glossary, Rules Support (renamed, see 3), API Docs, Admin (administrators only), Settings, and Sign Out move into one account menu. Signed-out visitors see no primary links, just the brand, the theme control, and Sign In.
2. **Signed-in Home.** Home becomes a working start page: collection totals, the most recently changed decks each linking back into its workspace, and two main actions (Add Cards, New Deck). Signed-out visitors keep the current page.
3. **Engine Coverage.** "Rules Support" is renamed "Engine Coverage" and lives in the account menu. It describes what the playtest engine supports, not the game rules.
4. **Phone layout.** The four primary links become a bottom bar; the account menu stays top right.

Standing decisions from 12/5/2026 apply (decision records `docs/decisions/0007-frontend-design-system.md` and `docs/decisions/0008-interface-copy-conventions.md`): Title Case on labels; copy written for any signed-in user; one filled action per view; no ellipses on buttons; hand-written CSS with foundation tokens only; no new dependencies.

Six choices the decisions did not settle are under Open Questions For Owner, and six smaller defaults are under Defaults For Owner To Confirm. The owner answered both sets on 12/6/2026.

## Goals / Non-Goals

**Goals:**

- A signed-in reader finds the four places they work in at a glance, at every width, and everything else in one predictable place.
- A phone gets a header of one row and primary links within thumb reach.
- Home answers "what do I have, and where was I" without a click.
- The engine coverage pages say what they are about.
- Adding a feature still edits no shell file.

**Non-Goals:**

- Icons in the bottom bar or the header. The app ships no icon set, and text labels fit at 390 pixels.
- A search box, breadcrumbs, or a secondary navigation level.
- Card counts or art on Home's deck list. `DeckSummary` has neither.
- Changing the collection, deck, catalog, analytics, glossary, admin, or settings pages, beyond the engine coverage text.
- Renaming route names, paths, files, element ids, API fields, problem types, or spec capability and requirement names for rules support (Decision 7).
- A leave-page guard, and a notice after a provider sign-in. The previous change's design guessed these might belong here. The owner's four decisions do not include them, and the guide keeps both as gaps.
- Bringing the existing sentence-case labels on the collection and deck pages ("Total copies", "New deck") into Title Case. New labels in this change follow record 0008; the old ones stay a listed gap.

## Global Constraints

Every value here is exact.

### Navigation Entries

| Declared By | Label | Route Name | Visibility | Placement | Order |
| --- | --- | --- | --- | --- | --- |
| `features/collection` | Collection | `collection` | `signedIn` | `primary` | 10 |
| `features/decks` | Decks | `decks` | `signedIn` | `primary` | 20 |
| `features/catalog` | Catalog | `catalog` | `signedIn` | `primary` | 30 |
| `features/analytics` | Analytics | `analytics` | `analytics` | `primary` | 40 |
| `features/glossary` | Glossary | `glossary` | `signedIn` | `menu` | 10 |
| `features/catalog` | Engine Coverage | `rules-support` | `signedIn` | `menu` | 20 |
| The shell | API Docs | none (`href="/api/docs"`) | `signedIn` | `menu` | 30 |
| `features/admin` | Admin | `admin` | `administrator` | `menu` | 40 |
| `features/accounts` | Settings | `settings` | `signedIn` | `menu` | 50 |

- The home and playtest features declare no entry.
- Order is compared within a placement. Ties sort by route name, and a shell link sorts by its label.
- The `always` visibility is removed. No entry is shown to a signed-out visitor, so the type no longer allows one.

### Sections

A route may carry `meta.navSection`, the route name of the navigation entry it belongs under:

| Section | Routes That Name It |
| --- | --- |
| `collection` | `collection-new`, `collection-import`, `collection-card`, `collection-edit` |
| `decks` | `deck-new`, `deck`, `deck-edit`, `playtest` |
| `catalog` | `catalog-card`, `catalog-print` |
| `rules-support` | `rules-support-format` |
| `glossary` | `glossary-mechanic` |
| `admin` | `admin-job` |
| `settings` | `email-change-confirm` |

- A link on its own route carries `aria-current="page"` (from `RouterLink`). A link whose route is the current route's section carries `aria-current="true"`. Both get the same visible mark.
- A catalog card opened from a deck or from the collection is still under Catalog. The mark follows the address, not the path the reader took.

### Header

- **Signed in, wider than 34rem:** brand, Primary Navigation, then the Account navigation at the end of the row. The header stays sticky and may wrap, as today.
- **Signed in, at and below 34rem:** brand at the start and the "Account" button at the end, on one row. The header is sticky here too, so the Account button stays in reach (Defaults For Owner To Confirm, 4). The narrow rule that makes the header static and zeroes `scroll-padding-top` is scoped to the signed-out shell. It is sticky on a short viewport too. The build first made it static on a viewport no taller than 30rem, because a desktop window zoomed to 400% is 320 by 256 CSS pixels and the header and the bar together take about half of it; the owner reversed that build decision on 12/6/2026 and Default 4 stands as confirmed. A browser check at 320 by 256 sees the header and the bar both stay, and the open account panel fit under the header with Sign Out reachable.
- **Signed out:** brand, the theme control, and "Sign In" (not shown on the sign-in route, as today). No `nav` element is rendered. At and below 34rem the header wraps onto two rows and is not sticky, as today.
- The current mark on a primary link in the header is the existing 2-pixel `--accent` bottom border.
- **Shell state:** `.app-shell` carries the class `has-primary-nav` while Primary Navigation is rendered, which is while a signed-in user has at least one primary link. The phone rules below hang off that class, so they exist only while the bar shows.

### Account Menu

- **Structure:** `<nav aria-label="Account">` holding a `button` and, while open, a panel. The button's text is "Account". It carries `aria-expanded` (`"true"` or `"false"`) and `aria-controls` naming the panel. It is `.button.button-secondary`.
- **Panel:** a line of plain text, "Signed in as {email}", when the status has an email (Defaults For Owner To Confirm, 3); then a `ul` of the visible menu items, each a `RouterLink` or, for API Docs, an `a`; then the theme control; then the "Sign Out" `button`. The panel is rendered only while open (`v-if`), so a closed menu has nothing focusable.
- **Roles:** none added. The pattern is a disclosure, not an ARIA `menu`: the panel holds links, a radio group, and a button, which a `menu` may not contain, and links keep their native behaviour (open in a new tab, show their address).
- **Opening:** Enter, Space, or a press toggles it. Focus stays on the button; Tab moves into the panel.
- **Closing:** Escape closes it wherever focus is and focuses the button with a visible ring; the listener is on the document, because a press on the button does not focus it in every browser. A `pointerdown` outside the `nav`, the window's `pagehide`, and a route change (path or query) close it without moving focus. The router's initial navigation is not a route change for this purpose: a menu opened while the page is still loading stays open. A `focusout` closes it only when its `relatedTarget` is an element outside the `nav`; a `focusout` with no `relatedTarget` (the window lost focus, or a press landed on something that takes no focus) does not, and the outside `pointerdown` covers the press. Where closing would leave focus nowhere, the Account button takes it: a followed item that changes only the query (the router moves focus on a path change only), and an item that leaves the open panel while it holds focus. Pressing an item that is exactly the current address, which changes no route, closes the menu and returns focus to the Account button (build decision of 12/6/2026, confirmed by the owner on 12/6/2026).
- **Current page:** the item on its own route has `aria-current="page"` and the accent mark. While the current route is a menu item's route or names one as its section, the closed button carries `data-current="true"`, an accent bottom border `--space-xxs` thick (the button's own border is a one-pixel hairline, so a 2-pixel one did not read as a mark), and `--text-strong` text. The button gets no `aria-current`; the page heading and title already say where the reader is.
- **Sign Out:** the last item, `.button.button-secondary` at the panel's full width. While signing out it sets `aria-disabled="true"`, keeps its label, and ignores presses, as the header button does today. The panel stays open until the session changes; the `nav` then leaves, and the shell's existing focus recovery moves focus to the page heading. If sign-out fails, the menu closes and the Account button takes focus.
- **Look:** the panel is `position: absolute` under the button, aligned to the header's end edge, on `--layer-popover`, with `--surface` background, a one-pixel `--border`, `--radius-sm`, `--elevation-popover`, and `--space-md` padding. Each item is at least `--control-height` tall. At and below 34rem the panel is no wider than the viewport less `--space-lg` on each side. It has no transition.
- **Height:** the panel takes `max-height: calc(100dvh - var(--header-block-size, var(--header-height)))` and `overflow-y: auto`, so on a short viewport (a phone held sideways, or a page zoomed to 200%) it scrolls inside itself and Sign Out can always be brought into view. Focusing an item scrolls it into view inside the panel.
- **Theme control:** inside the panel when signed in; in the header when signed out. It is the same `ThemeControl` component (Open Question 3).

### Bottom Bar

- **Breakpoint:** `@media (width <= 34rem)`, the existing narrow breakpoint. A phone held sideways is wider than 34rem and gets the header layout, which keeps the bar off a short screen.
- **Element:** the same `nav` named "Primary Navigation", still a child of the `header` element, restyled. There is no second copy of the links, so there is one landmark of that name at every width.
- **Placement:** `position: fixed`, at the left, right, and bottom edges of the viewport, on `--layer-header`. Menus (`--layer-popover`), notices (`--layer-notice`), and the skip link sit above it; a modal dialog is in the top layer and covers it.
- **Size:** the links are a grid of equal columns (`grid-auto-flow: column; grid-auto-columns: 1fr`), aligned to the top of the bar, so three links take a third each and four a quarter. Each link is at least `--bottom-bar-height` tall and centres its label, at `--type-sm`. Each link has `min-width: 0` and `overflow-wrap: anywhere`, so a one-word label breaks inside its column instead of widening the bar; the bar grows taller.
- **Safe area:** the bar takes `min-height: calc(var(--bottom-bar-height) + env(safe-area-inset-bottom))`. `min-height` is a free property, so `env()` is allowed there. The links sit at the top of the bar, clear of the inset; the bar's background fills it. The bar has no padding of its own.
- **Look:** `--bg` background and a one-pixel `--border` top border. The current link (either `aria-current` value) has `--text-strong` text at `--weight-strong` and a 2-pixel `--accent` line across its top. The line is the top border of an absolutely placed `::before`, so it takes no room: a label does not shift when its link becomes current, and no other link carries a border, which forced colours would show on every link (build decisions of 12/6/2026). A focused bar link draws its ring inside itself, `outline-offset: calc(var(--focus-width) * -1)`, because the links reach the edges of the viewport. Words, weight, and the border carry the state, not colour alone. Text labels only, and no transition.
- **Measured height:** `app/bottomBar.ts` holds `bottomBarBlockSize`, a ref that is `null` while no bar is fixed. The shell watches the `nav` element's template ref, because the `nav` renders only once the session says a user is signed in, which is after the shell mounts. When the `nav` appears it observes it with a `ResizeObserver`; while the `nav`'s computed `position` is `fixed` it sets the ref to the `nav`'s height in pixels, rounded up, and otherwise to `null`. When the `nav` leaves (sign-out) or the shell unmounts, it disconnects and sets `null`. The module mirrors the ref to `--bottom-bar-block-size` on the root element, removing the property for `null`. This is the mechanism `--header-block-size` uses, with a watch in place of `onMounted`.
- **Page padding:** inside the narrow media block, `.app-shell.has-primary-nav` takes `padding-bottom: var(--bottom-bar-block-size, var(--bottom-bar-height))`, so the footer ends above the bar, and `html:has(.app-shell.has-primary-nav)` takes `scroll-padding-bottom` of the same value, so a control focused by keyboard scrolls clear of it (WCAG 2.4.11). The fallback is a foundation token, the form the foundations check accepts for `--header-block-size`. A signed-out page and every wider layout match neither rule and keep their present values. `html` keeps `scroll-padding-top` from the header's measured height, because the signed-in phone header is sticky.
- **Notice stack:** `NoticeStack.vue` keeps its present `bottom` and `max-height` by default. Inside the narrow media block, under `.app-shell.has-primary-nav` (the shell is the stack's ancestor), `bottom` is `var(--bottom-bar-block-size, var(--bottom-bar-height))` and `max-height` subtracts the same from `100dvh`: the pattern the page padding uses, with a token fallback (build decision of 12/6/2026, Build Record, Group 3). The bar's height already includes the safe-area inset. The stack also watches `bottomBarBlockSize` and recomputes its measured scroll padding when it changes, because a change of the bar's height moves the stack without resizing it, so the stack's own `ResizeObserver` would not fire. When the stack empties it removes its inline scroll padding and the rule above applies again.
- **Virtual keyboard:** nothing is added. On iOS and on Android Chrome the keyboard covers the bottom of the layout viewport without resizing it, so a bar fixed to the bottom is behind the keyboard, not above the field (Assumptions).
- **Focus order:** on a phone the tab order is the skip link, the brand, the bar's links, the Account button, then the page, although the bar is drawn at the bottom (Decision 4).

### New Token

| Token | Value | Role |
| --- | --- | --- |
| `--bottom-bar-height` | `3.5rem` | Minimum height of the phone navigation bar |

It joins the Sizes table of the guide. 3.5rem is 56 pixels at the default font size, above the 44-pixel target the spec sets and `--control-height` (2.75rem). No layer token is added: the bar uses `--layer-header` and the menu panel `--layer-popover`. Every colour pair is already in `palette.test.ts` (`text`, `text-strong`, `link`, and `accent` on `bg` and on `surface`); a build that picks another pair adds it to that test.

### Signed-In Home

- **Which page:** `signedIn === true` shows the start page. `false` shows today's introduction page unchanged. Unknown and a session problem show the introduction page with only "Explore The API Docs", as today.
- **Title and heading:** the document title stays "Home · Grimoire". The start page's `h1` is "Home", with `id="home-title"` and `tabindex="-1"`, under the eyebrow "Grimoire" and above the lede "Your collection and decks at a glance."
- **Order:** header with the two actions; a status line; the Collection section; the Your Decks section.
- **Actions:** "Add Cards" is a link with `.button` (the one filled action) to `{ name: 'catalog', query: { acquisition_context: 'single_card' } }` (Open Question 4). "New Deck" is a link with `.button.button-secondary` to `{ name: 'deck-new' }`. Both show in every state of the two sections.
- **Collection section:** `h2` "Collection". Three stat tiles with Title Case labels: Total Copies (`total_copies`), Unique Cards (`unique_cards`), and Collection Value (`total_value_usd_display`, or a dash when `priced_groups` is zero or the value is `null`), the three the collection page shows (Defaults For Owner To Confirm, 1). The dash for a collection with no priced cards, where the server's display string is "$0.00", is a build decision of 12/6/2026, confirmed by the owner on 12/6/2026; it narrows Default 1. A `.text-link` "Open Collection" to `{ name: 'collection' }`.
- **Your Decks section:** `h2` "Your Decks", the heading the deck list uses. A list of the first `homeDeckCount` (`5`) decks of the deck list read, in the order served (Defaults For Owner To Confirm, 2). Each row is the deck's name as a link to `{ name: 'deck', params: { id } }`, with "{Format} · Updated {date}" beneath, formatted as the deck list formats it. A `.text-link` "All Decks" to `{ name: 'decks' }`. The heading does not say "Recent", because card edits do not reorder the list (Open Question 1).
- **Loading:** one `role="status"` line under the header says "Loading your collection and decks…" while either read is pending and has no data. Each section shows nothing but its heading until its read settles. A cached answer shows at once.
- **Empty:** a collection with `total_copies` of zero shows, in place of the tiles, an `h3` "No Cards Yet" and "Your collection is empty. Add cards from the catalog, or import a ManaBox export.", with a `.text-link` "Import Cards" to `{ name: 'collection-import' }`. An owner with no decks sees an `h3` "No Decks Yet" and "Create a deck to start building from the catalog, or paste a deck list when you create it." Neither empty state repeats a button.
- **Problem:** a section whose read failed shows an `h3` ("Collection Totals Not Loaded" or "Decks Not Loaded"), the sentence "This is usually temporary.", a secondary "Retry" button, and a `.text-link` to the full page ("Open Collection" or "All Decks"), where the complete problem panel lives. For a problem a second read cannot mend (`unauthenticated`, `collection-unavailable`, `decks-unavailable`) the sentence and Retry are left out and the panel holds the heading, one sentence ("The collection page says what to do next." or "The deck list says what to do next."), and that link. Every other kind keeps Retry, `identity-unavailable` included. Retry sets `aria-disabled="true"` while its read is in flight, never `disabled`, and ignores further presses. The status line says which section failed. A retry that brings the section back, or that answers a problem Retry cannot mend so the button gives way to the link, moves focus to the section's `h2` when the button held focus.
- **Status line text** (a build decision of 12/6/2026: copy the plan left unstated, not an owner decision). The wording follows the list views' own lines ("The decks could not be shown.", "Checking the decks again…"), in sentence case under decision 0008:

  | State | Status line |
  | --- | --- |
  | Either read is pending and has no data | "Loading your collection and decks…" (this line wins over every other) |
  | The collection read failed | "Your collection totals could not be shown." |
  | The deck read failed | "Your decks could not be shown." |
  | Both reads failed | "Your collection totals and decks could not be shown." |
  | A failed collection read is being retried | "Checking your collection totals again…" |
  | A failed deck read is being retried | "Checking your decks again…" |
  | Both reads settled without a problem | Empty |
- **Reads:** `useQuery` with `collectionListQuery(owner, 'name_identity')` and `deckListQuery(owner)`, each enabled only when the owner is known, as `CollectionListView.vue` and `DeckListView.vue` call them, with one difference: Home's two observers set `refetchOnWindowFocus: false`, so returning to the tab does not download the whole collection again for three numbers. Nothing else is fetched. No `staleTime` is added anywhere: Home and the lists show a cached answer at once and revalidate it in the background, as the lists do today.
- **Focus:** Home moves focus only after a retry. A path change focuses the `h1` as on every route.
- **No product event** is sent from Home: not `value_surface_engaged` for showing the collection value, and not `collection_add_context_selected` for Add Cards (Defaults For Owner To Confirm, 5 and 6).

### Engine Coverage Text

| Where | Today | After |
| --- | --- | --- |
| Menu label, overview `h1`, both route titles | Rules Support | Engine Coverage |
| Format page `h1` and document title | {Format} Rules Support | {Format} Engine Coverage |
| Format page `h1` before the format loads | Format Rules Support | Format Engine Coverage |
| Detail region heading and accessible name | Rules Support | Engine Coverage |
| Badges | Rules: Verified, Rules: Covered, Rules: Not supported | Engine: Verified, Engine: Covered, Engine: Not Supported |
| Problem headings | Rules Support Not Loaded, Rules Support Request Failed, Rules Support Out Of Date, Rules Support Not Found, Rules Support Not Readable | Engine Coverage Not Loaded, Engine Coverage Request Failed, Engine Coverage Out Of Date, Engine Coverage Not Found, Engine Coverage Not Readable |
| Status lines | Loading rules support…, Checking rules support again…, Rules support could not be shown., Showing rules support for {n} formats. | Loading engine coverage…, Checking engine coverage again…, Engine coverage could not be shown., Showing engine coverage for {n} formats. |
| Body sentences that name the feature | "Rules support for this card could not be loaded…", "Rules support has no format with this name…", "Rules support could not be loaded…", "…could not prepare the rules support counts…", "…rules support assesses only Commander-legal cards." | The same sentences with "engine coverage" (sentence-initial "Engine coverage") |
| Body sentences that name the manifest | "…the rules support manifest…" (five sentences in `presentation.ts`) | Unchanged |

The manifest sentences keep their wording because "rules support manifest" is the name of an artifact: the file `rules_support_manifest.jsonl`, the operations guide's Rules Support Manifest section, and log events 1500 and 1501 all use it. Those sentences are operator wording, which the guide already lists as a copy gap.

## Decisions

### 1. Placement Is A Field Of The Navigation Entry

`FeatureNavEntry` gains `placement: 'primary' | 'menu'`, and `order` is compared within a placement. A feature still declares everything about its link in its own `index.ts`.

- *Two arrays on the manifest (`primaryNav`, `menuNav`)* would change the manifest's shape and every check that walks `nav`; a field changes one type.
- *The shell choosing placement by route name* would put feature knowledge in the shell, which the registration requirement forbids.

### 2. The Shell's Links Are Ordered Items Of The Same List

`app/features.ts` exports `shellMenuLinks` (today one item: API Docs, order 30) and merges it with the features' `menu` entries into one sorted `menuNav`. The template renders one list. `apiDocsNavOrder`, `navBeforeApiDocs`, and `navAfterApiDocs` go.

- *Keeping the order-70 split* leaves a constant that every feature author must know to place an entry.
- *An API Docs entry in a feature manifest* is not possible: a manifest entry names a route, and `/api/docs` is a server page outside the router.

### 3. The Account Menu Is A Disclosure In Its Own Component

`app/AccountMenu.vue` owns the button, the panel, and the closing rules. `AppShell.vue` passes it the visible items, the email, and the signing-out state, and handles its `sign-out` event with the existing `onSignOut`.

- *An ARIA `menu`* (the `DeckCardMenu` pattern) suits a list of actions. This panel holds links, a radio group, and a button; `menu` allows none of those as children, and it would replace Tab with arrow keys for links.
- *A native `details` element* gives the toggle for free but not the closing rules (outside press, focus leaving, route change), and its open state would need script anyway.
- *A `dialog`* would trap focus and dim the page for a five-item list.
- *Reusing `DeckCardMenu.vue`* is ruled out twice: wrong pattern, and the app layer cannot import a feature's internal component.

### 4. One `nav`, Restyled, Still Inside The Header

The primary links stay one `nav` inside the `header` element at every width. On a phone, CSS fixes that `nav` to the bottom of the viewport.

- *A second `nav` rendered only on a phone* doubles the landmark or needs script to pick one, and every test that finds "Primary Navigation" would have to say which.
- *Moving the `nav` out of the header* makes the four requirements that say "the header shows" a link untrue, and gains nothing a reader can perceive.

**Focus order on a phone.** The tab order follows the document: skip link, brand, the bar's links, Account, then the page, although the bar is drawn at the bottom. This is deliberate. It is the order of the wider layout, so a keyboard or screen reader user meets the same sequence at every width, and site navigation comes before content, which is the conventional place. The alternative, moving the `nav` after `main` on a phone so focus order matches the drawing, needs a second copy or script, and puts the links after every control of the page. The browser traversal test asserts the order at 390 pixels.

### 5. The Bar's Height Is Measured, And Its Padding Is Scoped To A Shell Class

A fixed bar's height depends on the reader's font size, on a label breaking onto a second line, and on the safe-area inset. The shell measures it into `--bottom-bar-block-size`, as it measures the header into `--header-block-size`.

The foundations check shapes how the styles read it. Padding and scroll padding are governed: a `var()` fallback there must be another `var()`, and `env()` is not allowed. So:

- The page padding and scroll padding read `var(--bottom-bar-block-size, var(--bottom-bar-height))`. A token fallback is always a real height, so those rules must apply only while the bar shows. They hang off `.app-shell.has-primary-nav` inside the narrow media block: the class says a signed-in user has primary links, and the media block says the width is a phone's.
- The safe-area inset goes into the bar's `min-height`, a free property, with the links aligned to the top. The bar keeps no governed padding.
- The notice stack's `bottom` and `max-height` read the measured property with the same token fallback, in a rule scoped the same way: the narrow media block and `.app-shell.has-primary-nav`. The plan first gave them a `0px` fallback, on the grounds that both are free properties. The foundations check allows that, but `palette.test.ts` rejects a literal fallback in any property of any style source, so the build scoped the rule instead (build decision of 12/6/2026).

Alternatives:

- *A zero fallback in the padding rules* would need no class, but the check rejects a literal fallback, as its own cases show (`var(--header-block-size, 5rem)` fails).
- *A fixed height token alone* is wrong the moment a label breaks or an inset applies.
- *`padding-bottom: env(safe-area-inset-bottom)` on the bar* is the usual way and fails the check.
- *Measuring in `onMounted`*, as the header is measured, misses the bar: the `nav` renders after the session arrives. The shell watches the element instead.

### 6. The Notice Stack Sits Above The Bar

While the bar shows, the stack's `bottom` is the bar's measured height, which already holds the safe-area inset; otherwise it stays the inset. Raising the bar's layer instead would let a notice cover the bar, and a failure notice stays until dismissed.

### 7. The Rename Covers What A Reader Sees, And Nothing Else

"Engine Coverage" replaces "Rules Support" in every label, heading, title, badge, status line, and sentence that names the feature, in the six source files, and in the documents where they name the page or its labels. These keep `rules-support` or `RulesSupport`:

- **Route names and paths** (`rules-support`, `rules-support-format`, `/catalog/mtg/rules-support`). Links, bookmarks, the URL-state tests, and `docs/architecture.md` use them, and a path is not copy. No redirect is needed because no path changes.
- **Element ids and the anchor** (`#rules-support`, `rules-support-face-<face>-reason-<n>`). The spec calls the ids stable.
- **File and directory names, component names, query keys, and test file names.** Renaming them is churn with no reader-visible effect, and it would touch `e2e/rules-support.e2e.ts`'s name in CI history.
- **API routes, fields, problem types, diagnostic events, the manifest file, and backend code.** They are public contract or operator vocabulary.
- **Spec capability and requirement names** ("Rules Support Experience", catalog-management "Card Rules Support Read Model"). Other requirements and archives cite them by name.
- **Documentation headings about the backend capability** ("Rules Support Manifest", "Rules Support Snapshot", "Rules Support In Development").

The cost is that the code says "rules support" where the screen says "Engine Coverage". The requirement's first paragraph states the mapping, and `presentation.ts` gets one comment that does the same.

### 8. Home Reuses The Lists' Reads Through `src/shared`

Home needs the deck list and the collection list's statistics. Both exist. The query keys and options move, unchanged, from the two features' `queries.ts` to `shared/ownerQueries.ts` (`useOwner`, `deckQueryKeys`, `deckListQuery`, `collectionQueryKeys`, `collectionListQuery`), and each `queries.ts` re-exports them, so no other feature file changes. `formatLabel` and `dateLabel` move the same way to `shared/deckLabels.ts`. Home imports from `shared` and `@/api` only, which the lint rules allow.

- *Home defining the same key arrays itself* shares the cache only until one side changes its key, and nothing would fail when they drift.
- *Home importing `features/decks/queries.ts`* fails lint.
- *Passing loaders through the app layer, as the catalog slots do,* suits components a feature renders inside another. Home needs two query option objects.
- *A new totals endpoint* is Open Question 5.

The two features' `useOwner` copies become one.

### 9. Four Requirements Stay As Written

"Administrator Operations Console Experience", "Deck Workspace Experience", "Analytics Dashboard Experience", and "Mechanic Glossary Experience" each say the header shows a link. All four links are still in the header element: two as primary links, two in the account menu. The new "Application Navigation" requirement says so in one sentence. Rewriting four long requirements to move a word would risk their other text and would collide with any change that touches them.

Their scenarios that say a link is absent ("the header contains no Admin link") are true while the menu is closed whether or not the link exists, so the tests for them open the menu first (Review Focus).

### 10. One Build Branch, Groups In Sequence

Groups 2 to 6 are built in order on `change/streamline-navigation-and-home/a`. Groups 2, 4, and 5 all edit `AppShell.vue`, `styles.css`, the feature entrypoints, or the shared test helpers, so parallel parts would conflict more than they would save.

## Interfaces

### Group 2 Produces

`src/frontend/src/shared/featureManifest.ts`:

```ts
export type FeatureNavVisibility = 'signedIn' | 'analytics' | 'administrator'
export const featureNavVisibilities: readonly FeatureNavVisibility[]
export type FeatureNavPlacement = 'primary' | 'menu'
export const featureNavPlacements: readonly FeatureNavPlacement[]
export interface FeatureNavEntry {
  readonly label: string
  readonly to: { readonly name: string }
  readonly visibility: FeatureNavVisibility
  readonly placement: FeatureNavPlacement
  /** Position within the placement. */
  readonly order: number
}
```

`src/frontend/src/app/features.ts`:

```ts
export interface ShellMenuLink {
  readonly label: string
  readonly href: string
  readonly visibility: FeatureNavVisibility
  readonly order: number
}
export type MenuItem =
  | { readonly kind: 'route'; readonly entry: FeatureNavEntry }
  | { readonly kind: 'href'; readonly link: ShellMenuLink }
export const shellMenuLinks: readonly ShellMenuLink[]
/** Entries placed `primary`, by order then route name. */
export const primaryNav: readonly FeatureNavEntry[]
/** Entries placed `menu` and the shell's links, by order, then route name or label. */
export const menuNav: readonly MenuItem[]
/** The section a route names, or `null`. */
export function navSection(route: { meta: Record<string, unknown> }): string | null
```

- `featureNav` and `apiDocsNavOrder` are removed. `sortNav` stays.
- `featureProblems` also reports: an entry whose `placement` is not in `featureNavPlacements` (as malformed); and a route whose `meta.navSection` is not the route name of a navigation entry, as "`<feature>`: route `<name>` names a section with no navigation entry (`<section>`)".

`src/frontend/src/app/AccountMenu.vue`:

```ts
defineProps<{
  items: readonly MenuItem[]      // already filtered to what this user sees
  email: string | null
  signingOut: boolean
  currentInMenu: boolean          // the current route is an item's route or section
}>()
defineEmits<{ signOut: [] }>()
```

It carries `data-testid="account-menu"` on the `nav`.

`src/frontend/src/app/bottomBar.ts`:

```ts
/** The fixed bar's height in whole pixels, or `null` while no bar is fixed. Mirrored to `--bottom-bar-block-size`. */
export const bottomBarBlockSize: Readonly<Ref<number | null>>
export function setBottomBarBlockSize(pixels: number | null): void
```

`AppShell.vue` writes it and `NoticeStack.vue` watches it.

`src/frontend/src/app/shellTesting.ts`, for Vitest suites that render `AppShell`:

```ts
/** Presses Account if the menu is closed, and returns the Account navigation element. */
export function openAccountMenu(): Promise<HTMLElement>
/** Opens the menu and presses Sign Out. */
export function pressSignOut(): Promise<void>
/** Resolves once the Account button is in the document. */
export function findSignedIn(): Promise<HTMLElement>
/** MSW handlers answering Home's two reads with an empty collection and no decks. */
export function homeReadHandlers(): RequestHandler[]
```

`src/frontend/e2e/support/fixtures.ts` gains `primaryNavigation(page)`, `accountMenu(page)` (the navigation named Account), `openAccountMenu(page)`, `expectSignedIn(page)` (the Account button is visible), `expectSignedOut(page)` (no Account button, and a visible "Sign In" link except on the sign-in route, where the header shows none), and `signOut(page)`.

`src/frontend/src/app/AppShell.vue`: `.app-shell` carries the class `has-primary-nav` exactly while Primary Navigation is rendered. Task 2.5 tests it; group 3's phone rules hang off it.

### Group 3 Consumes And Produces

Consumes the `nav` markup of group 2. Consumes also the `has-primary-nav` class of group 2. Produces `--bottom-bar-height` (foundations block), `app/bottomBar.ts`, and `--bottom-bar-block-size` on the root element while the bar is fixed. `NoticeStack.vue` reads the property in its styles and watches the ref. Nothing else reads them.

### Group 4 Consumes

The menu label's place in `features/catalog/index.ts` and the Engine Coverage Text table. It edits no shell file.

### Group 5 Produces And Consumes

`src/frontend/src/shared/ownerQueries.ts`:

```ts
export function useOwner(): ComputedRef<string>
export const deckQueryKeys: { all; list; workspace }            // moved unchanged
export function deckListQuery(owner: string)                    // moved unchanged
export const collectionQueryKeys: { all; list; item }           // moved unchanged
export function collectionListQuery(owner: string, sort: CollectionSortOrder)  // moved unchanged
```

`src/frontend/src/shared/deckLabels.ts`: `formatLabel(format: string): string` and `dateLabel(iso: string): string`, moved unchanged.

`features/decks/queries.ts`, `features/collection/queries.ts`, `features/playtest/queries.ts` (its `useOwner` copy), and `features/decks/presentation.ts` import these and re-export them under their present names. `shared/ownerQueries.ts` imports `listDecks` and `listCollectionCards` from `@/api`, and Home is counted with the initial JavaScript, so `api/decks.ts` and `api/collection.ts` join the initial closure; group 5 records what that adds against the 256,000 byte budget. `SignedInHome.vue` exports `homeDeckCount` (`5`). The home feature gains `SignedInHome.vue` and `SignedOutHome.vue`; `HomeView.vue` chooses between them. Consumes the "Add Cards" and "New Deck" route targets, which exist.

### Tests That Change Because Controls Move

| Why | Files |
| --- | --- |
| "Sign Out" is now in the closed menu: 33 uses in 14 files (presence becomes `expectSignedIn` or `findSignedIn`; a press becomes `signOut` or `pressSignOut`) | Browser, 18 uses in 10 files: `e2e/support/fixtures.ts` (1), `accounts.e2e.ts` (7), `admin.e2e.ts` (1), `authorize-continue.e2e.ts` (1), `catalog-journeys.e2e.ts` (1), `collection-journeys.e2e.ts` (1), `documentation-client.e2e.ts` (1), `external-approval.e2e.ts` (1), `playtest-journeys.e2e.ts` (2), `theme.e2e.ts` (2). Unit, 15 uses in 4 files: `app/session.test.ts` (10), `app/antiforgeryRotation.test.ts` (2), `app/home.test.ts` (2), `app/identities.test.ts` (1) |
| Admin, Glossary, Settings, or Rules Support was found in Primary Navigation | Browser: `admin.e2e.ts`, `admin-analytics.e2e.ts`, `glossary.e2e.ts`, `rules-support.e2e.ts`, `accessibility-matrix.e2e.ts` (line 900). Unit: `app/admin.test.ts`, `app/glossary.test.ts`, `app/rulesSupport.test.ts`, `app/settings.test.ts`, `features/admin/adminAnalytics.test.ts` |
| A signed-out page has no navigation landmark and no API Docs link in it | `e2e/shell.e2e.ts`, `app/home.test.ts`, `app/glossary.test.ts`, `app/rulesSupport.test.ts` |
| The theme control is in the menu when signed in | `e2e/theme.e2e.ts`, `app/home.test.ts` |
| The signed-in Home has a new heading and no "Open The Catalog" link | Browser: `accounts.e2e.ts`, `admin.e2e.ts`, `accessibility-matrix.e2e.ts` (the signed-in home row and the administrator denial row). Unit: `app/admin.test.ts`, `app/catalog.test.ts`, `app/home.test.ts` |
| The keyboard-order journey lists `a:Catalog`, `a:API Docs`, and `button:Sign Out` in the header, and checks each stop against the sticky header only | `e2e/catalog-journeys.e2e.ts` (near lines 120 to 135, and the second traversal near line 194) |
| A signed-in `/` now makes Home's two reads, and these suites fail on an unhandled request (`onUnhandledRequest: 'error'`) | `app/session.test.ts`, `app/settings.test.ts`, `app/glossary.test.ts`, `app/rulesSupport.test.ts`, `app/admin.test.ts`, `app/catalog.test.ts`, `app/home.test.ts`, `features/admin/adminAnalytics.test.ts`: each adds `homeReadHandlers()` to its server |
| Engine Coverage text | `e2e/rules-support.e2e.ts`, `e2e/accessibility-matrix.e2e.ts`, `app/rulesSupport.test.ts`, `features/catalog/rules-support/presentation.test.ts` |

`collection-journeys.e2e.ts` (the Collection link), `analytics-dashboard.e2e.ts`, and `app/analytics.test.ts` find primary links that stay where they are; they change only if a helper they share does. The lists come from a search of the tree at `3666a3f5`; each group repeats the search before it finishes.

## Review Focus

- **Absence is tested with the menu open.** An assertion that Admin, Engine Coverage, or any menu item is not shown opens the menu first. A closed menu hides every item, so the same assertion against a closed menu passes for the wrong reason. This applies to the administrator and analytics requirements' existing scenarios.
- **Signed-in checks do not weaken.** `expectSignedIn` replaces "Sign Out is visible". The Account button renders only from an authenticated session status, the same condition as the old button.
- **One landmark per name.** At 390 and 1440 pixels there is one navigation named "Primary Navigation" and one named "Account"; signed out there is none.
- **Nothing hides behind the bar.** At 390 pixels: the footer ends above the bar; the last focusable control of a long page, focused by keyboard, is fully visible; a notice sits above the bar and its Dismiss can be pressed; the bar's links can be pressed while a notice shows.
- **Focus never drops to the body.** After Escape, after an outside press, after a menu link is followed, after Sign Out, and after a Home retry.
- **The menu closes, and only when it should.** On a path change, on a query-only change, on an outside press, and when focus moves by Tab or Shift+Tab to an element outside it. It stays open when the window loses focus.
- **Sign Out is always reachable.** On a viewport about 640 by 360 pixels, with the menu open, Sign Out focused by keyboard is fully inside the viewport.
- **Phone focus order.** At 390 pixels the tab order is skip link, brand, bar links, Account, page.
- **The bar's styles pass the foundations check as written.** No governed property reads `env()`, a bare measured property, or a literal fallback.
- **The measurement follows sign-in and sign-out.** The property appears when a user signs in after the shell mounted and goes when they sign out, and the notice stack's scroll padding follows it.
- **Home adds no endpoint and shares the cache.** Home sends exactly `GET /app-api/collection/cards` and `GET /app-api/decks`, and none when signed out or while the session is unknown. Opening Collection or Decks afterwards shows the list at once from the cached answer, with no loading state, and revalidates it in the background; the lists' queries gain no `staleTime`. Home does not refetch when the window regains focus.
- **One filled action on Home**, in the loaded, empty, and problem states.
- **The rename is complete and bounded.** `grep -rn "Rules Support\|Rules: " src/frontend/src src/frontend/e2e` returns only code comments, test names, and the manifest sentences. No route name, path, id, or API field changed.
- **A feature can still be added without a shell edit.** The collector tests add a manifest with a `menu` entry and a `primary` entry and see both placed.
- **The moved query keys are byte-identical.** `deckQueryKeys` and `collectionQueryKeys` produce the same arrays as before the move.

## Risks / Trade-offs

- [The decks on Home are ordered by metadata changes, not card changes] → Open Question 1. The plan shows the order the deck list already uses under the deck list's own heading, "Your Decks", labels the date "Updated" as the deck list does, and the guide records the gap.
- [Home downloads the whole collection list to show three numbers] → Open Question 5. The read is the one the Collection page makes; Home's sections load independently, so the actions and the decks do not wait on it; Home does not repeat it on window focus. Group 5 measures it against a seeded collection of 3,000 groups in the disposable `grimoire-validate` stack, never against the owner's data.
- [A closed menu makes absence assertions pass for the wrong reason] → the helpers open the menu; Review Focus names it; group 2's evidence lists every absence assertion it touched.
- [About twenty-five test files change] → the shared helpers land first in group 2; the table above lists the files; each group runs the suites it touched.
- [The bar covers content or a control] → measured height drives the page padding, the scroll padding, and the notice stack; browser checks assert each at 390 pixels.
- [The fixed bar and a virtual keyboard] → the keyboard overlays the layout viewport on current iOS and Android browsers, so the bar stays behind it. This cannot be asserted in Playwright's emulation; group 3 records a manual check on one phone, and if the bar rides above the keyboard on a supported browser, the fallback is hiding the bar while a text entry control has focus.
- [The tab order on a phone puts the bar's links before the content although they are drawn below it] → Decision 4; the skip link still jumps to `main`, and a browser test asserts the order.
- [A sticky header and a fixed bar together take about 128 pixels of a phone screen] → Defaults For Owner To Confirm, 4. The header is one row; the scroll padding keeps focused controls clear of both; a phone held sideways gets no bar.
- [On a short narrow viewport, such as a desktop window at 400% zoom (320 by 256 pixels), the sticky header and the bar leave about half the screen] → accepted: the header stays sticky there, as at every other size, and a browser check at 320 by 256 asserts it and that the account panel still fits. The build first made the header static on a viewport no taller than 30rem; the owner reversed that on 12/6/2026.
- [The account panel is taller than a short viewport] → it scrolls inside itself under a `max-height`, and a browser check at 640 by 360 focuses Sign Out.
- [Theme changes take an extra press when signed in] → Open Question 3.
- [The code says "rules support" and the screen says "Engine Coverage"] → Decision 7; the requirement and one comment state the mapping.
- [The initial JavaScript grows by the menu component and Home's two sections] → no dependency is added; `pnpm run frontend:check` holds the 256,000 byte budget, and groups 2 and 5 record the figure.
- [A signed-in user sees the introduction page for a moment on a cold load of `/`, before the session status arrives] → this is today's behaviour for the buttons; the heading now changes too. The status arrives from the shell's first request. Showing an empty page instead would trade one flash for another.
- [Home's cached totals are stale after an add] → the collection's mutations already invalidate `collectionQueryKeys.all(owner)`, and deck creates, deletes, and metadata edits invalidate the deck list (`useStoreWorkspace().invalidateList`); Home uses those keys, so it refetches as the lists do.
- [Five menu items is a short list for a menu] → the owner chose one menu (Decision 1 of 12/6/2026); it also gives Sign Out and the theme control a home off the phone header.
- [`docs/architecture.md` is shared with a `building` change] → this change edits single sentences in the Browser App bullets; the branch merges `main` before each documentation commit.

## Open Questions For Owner

The plan is written with the recommended answer to each. Each question says what changes if the owner answers differently.

**Answered 12/6/2026:** the owner chose the recommended option for all six and approved the plan: the deck list shows in its existing order under the heading Your Decks, with the timestamp fixed in a later deck change; card badges read Engine: …; the theme control sits inside the account menu when signed in; Add Cards opens the catalog single-card add flow; Home reuses the collection list read; a primary link is marked on its child pages.

1. **What should "most recently changed decks" mean, given what the server records?** A deck's `updatedAt` moves only when its name, format, or notes change. Editing its cards does not move it, so the deck worked on yesterday can sit below one renamed last month.
   - (a) Show the first five decks in the deck list's existing order, under the heading "Your Decks", with the same "Updated {date}" the deck list shows. Frontend-only. The plain consequence: adding, removing, or changing cards never moves a deck up this list; only creating it or editing its name, format, or notes does. That is why the proposed heading is "Your Decks" and not "Recent Decks". The guide records the gap, and the Deck Builder Loop change takes the backend fix, after which the heading can become "Recent Decks". **Recommended**, because the fix changes a timestamp that the playtest deck fingerprint hashes and that two specs describe, which deserves its own review.
   - (b) Make every committed card, commander, and import change move `decks.updated_at`, in this change, and call the section "Recent Decks". This adds a backend group: `DeckConstructionService` and its store, MODIFIED requirements in `deck-management-and-import`, a check of the `commander-playtesting` fingerprint text, and integration tests. The change is no longer frontend-only.
   - (c) Leave decks out of Home until (b) is built elsewhere.

2. **Should the card badges change with the name?** They read "Rules: Verified", "Rules: Covered", and "Rules: Not supported", and link to the region being renamed.
   - (a) "Engine: Verified", "Engine: Covered", "Engine: Not Supported". **Recommended**: the badge is where "Rules" misleads most, since it reads as a statement about the card's legality.
   - (b) Keep the badges. The Engine Coverage Text table, the requirement's badge sentence and three scenarios, and task 4.1 drop the badge rows.

3. **Where is the theme control for a signed-in user?**
   - (a) Inside the account menu, above Sign Out. **Recommended**: the phone header becomes one row, and theme is set rarely.
   - (b) In the header at every width, as today. The phone header is then two rows, and the Account Menu requirement, task 2.4, and the theme tests change back.

4. **Where does "Add Cards" lead?**
   - (a) The catalog's single-card add flow (`/catalog/mtg/cards?acquisition_context=single_card`), the collection page's first tile. **Recommended**: one press to searching, and the empty state also links to Import.
   - (b) The collection page, which offers all four ways to add. One more press, and the page would need an anchor and a focus rule for its Add Cards section.
   - (c) The import page.

5. **May Home read the whole collection list to show its totals?** The list endpoint has no page size, and the statistics come only with the list.
   - (a) Yes, reuse it. **Recommended**: no backend work, and the Collection page reuses the answer. If the owner's collection makes Home slow, a totals endpoint follows.
   - (b) Add `GET /app-api/collection/stats` answering `CollectionListMeta` alone. This adds a backend group: one route with its scope policy, an OpenAPI change and regenerated contracts, a `collection-management` delta, and README and architecture updates.

6. **Should a primary link be marked on the pages under it?** The guide lists the missing mark as a gap, and a bottom bar with no marked link inside a deck looks broken.
   - (a) Yes, with the Sections table. **Recommended.**
   - (b) No, keep exact-match marking. `meta.navSection`, its collector check, the section scenarios, and task 2.3 are removed, and the gap stays in the guide.

## Defaults For Owner To Confirm

These are smaller product choices the plan makes. Each has a default the plan is written with and the alternative. They need a yes or a change, not a discussion.

**Confirmed 12/6/2026:** the owner kept every default: Total Copies, Unique Cards, and Collection Value; five decks; the signed-in email line shown; the signed-in phone header stays on screen; no product event for value on Home; no product event for Add Cards from Home.

1. **Which collection statistics Home shows.** The read offers seven: `total_value_usd`, `total_value_usd_display`, `total_copies`, `unique_cards`, `priced_groups`, `missing_finish_groups`, and `missing_price_groups`. **Default:** the three the collection page shows as tiles: Total Copies, Unique Cards, and Collection Value (the display string). **Alternative:** copies and unique cards only, with no value on Home; or add the missing-price count as a prompt to fix prices. **Narrowed while building:** a collection with no priced cards shows a dash, not the display string "$0.00"; the owner confirmed this narrowing on 12/6/2026.
2. **How many decks Home lists.** **Default:** five. **Alternative:** three, for a shorter page on a phone, or all of them, which makes Home a second deck list.
3. **A "Signed in as {email}" line at the top of the account menu.** **Default:** shown, so an account switch in another tab is visible and a shared machine shows whose session it is. **Alternative:** no line; the email then appears only on the settings page.
4. **Whether the phone header stays on screen.** Today it scrolls away below 34rem, because it wrapped onto several rows. With this change a signed-in phone header is one row, and it holds the Account button: Settings, Glossary, and Sign Out. **Default:** sticky for a signed-in user at every width; a signed-out phone header, which is two rows, still scrolls away. The consequence is that the top scroll padding from the header's measured height now applies on a signed-in phone too (the narrow rule that zeroes it is scoped to the signed-out shell), the header and the bar together take about 128 pixels of the screen, and the account panel's height limit is measured from the header. **Alternative:** keep it scrolling away; the reader scrolls to the top to reach Account, and the two narrow rules stay as they are. **Stands as confirmed:** the build narrowed this to a static header on a viewport no taller than 30rem, and the owner reversed that build decision on 12/6/2026; the signed-in header is sticky at every size.
5. **Home shows the collection value but sends no `value_surface_engaged` event.** The instrumentation requirement lists the surfaces that send it (the collection index and a card's detail page), and Home is not one. **Default:** no event, so analytics counts value views as it does today. **Alternative:** a new surface value for Home, which needs a server change to accept it and a delta to the instrumentation requirement.
6. **Home's Add Cards sends no `collection_add_context_selected` event.** That event is sent by the collection page's add tiles with the surface `collection_index`. **Default:** no event, so an add started from Home is not counted as a tile choice. **Alternative:** as in 5, a new surface value and a server change.

### Assumptions

- `bottom`, `min-height`, and `max-height` are free properties: the foundations check's own passing cases list `min-height`, `inset`, and `top`, and `NoticeStack.vue` already uses `env()` in `bottom` and `max-height`. Free covers `env()` and lengths, not a `var()` fallback: `palette.test.ts` requires every `var()` fallback, in any property, to be another `var()` (found in the build, 12/6/2026).
- On current iOS Safari and Android Chrome the virtual keyboard overlays the layout viewport and does not resize it, so an element fixed to the bottom stays under the keyboard. This comes from the browsers' documented behaviour, not from a test in this repository.
- `index.html` sets no `viewport-fit=cover`, so `env(safe-area-inset-bottom)` is always zero and the bar's and the notice stack's safe-area terms do nothing until the page opts in (Known Gaps After Whole-Branch Review). This change does not alter the viewport meta.
- How a list view treats an `unauthenticated` answer was not traced when the plan was written. As built, Home's sections leave Retry out for it and link to the full page, whose problem panel tells the reader to sign in again; it has no sign-in link (Signed-In Home, Problem).
- The browser tests' seeded users include one with cards and decks and one with neither, or the existing helpers in `e2e/support/collection.ts` and `e2e/support/decks.ts` can make them. `scripts/perf/collection/fixture.sql` gives a synthetic owner 1,000 groups, a third catalog-backed, in the `grimoire-validate` database; scaling to 3,000 groups means copying the whole client directory to a scratch location outside the repository and changing the counts in both `fixture.sql` and `workloads.json`, because `perf.mjs` reads the fixture from its own directory and checks the seeded counts against `workloads.json`; if that proves awkward, the measurement is recorded at the stock 1,000 groups and says so.
- Review tiers follow the owner's working convention: T1 for copy and documentation, T2 for shell and navigation behaviour.

## Review Record

| Stage | Round | Reviewer | Material Findings | Changes |
| --- | --- | --- | --- | --- |
| Plan | 1 (12/6/2026) | Independent plan reviewer | Four. (1) The bottom bar's styles as written fail the foundations check: a zero fallback, a bare measured property, and `env()` in governed padding. (2) "No second request while fresh" was false: the query client sets no `staleTime`, so a cached list always revalidates. (3) The account panel could be cut off on a short viewport, leaving Sign Out out of reach. (4) Six product choices were made without the owner: the three statistics, five decks, the email line, the phone header scrolling away, and two missing product events; and "no icon" was written as a requirement | (1) Padding reads the measured height with a token fallback under `.app-shell.has-primary-nav`; the safe-area inset moves to the bar's `min-height`; Decision 5 rewritten; the zero-fallback assumption removed; the spec says the links stay clear of the inset. (2) The requirement, scenario, Review Focus, and task 5.4 say the list opens from the cached answer with no loading state and revalidates; no `staleTime` is added; Home does not refetch on window focus. (3) The panel has a `max-height` and scrolls, with a scenario and a browser check at 640 by 360. (4) A Defaults For Owner To Confirm list holds the six; the phone header is planned sticky when signed in; "no icon" is a non-goal only. Minors taken: the Sign Out count is 33 in 14 files and `catalog-journeys.e2e.ts` joins the list; `focusout` closes the menu only for an element outside it; the bar is measured from a watched element, so sign-in after mount and sign-out are covered, and the notice stack follows it; bar links break long words; the phone focus order is a decision and an assertion; the two bar requirements no longer overlap; the playtest `useOwner` copy is folded in; the budget script's path; the collection read is measured against 3,000 seeded groups in the disposable stack; the Home deck heading is "Your Decks" under Open Question 1 (a). One finding was applied with a correction: `expectSignedOut` asserts the Sign In link except on the sign-in route, where the header shows none |
| Plan | 2 (12/6/2026) | Independent plan reviewer | One. The 200% text-size scenario and its browser check could not pass, because `html` and `body` keep `min-width: 20rem` (640 pixels at that font size). | The scenario and task 3.5 assert the bar's own scroll width against its client width; the `min-width` rule is untouched. Minor: bottom scroll padding is "at least" the bar's height; task 2.7 covers the wrapped-header journey at 640 pixels and its second traversal; the window-blur browser step is dropped in favour of the 2.4 unit case; task 5.7 reuses the `scripts/perf/collection/` fixture; `has-primary-nav` moved to Group 2 Produces. Owner questions and defaults stay open. |
| Plan | 3 (12/6/2026) | Independent plan reviewer | None. "No further material findings." | Minor: scaling the perf fixture needs the whole client directory copied and the counts changed in both `fixture.sql` and `workloads.json`; the assumption and task 5.7 say so. |
| Implementation, group 2 | 1 (12/6/2026) | Independent group reviewer | Two: the Account button's current mark did not read as a mark; signed-out absence assertions could pass before the session status arrived. Seven minor. | All taken (Build Record, group 2, Review Round 1 Fixes). No separate confirmation round is recorded; the whole-branch review read the result. |
| Implementation, group 3 | 1 and a confirmation round (12/6/2026) | Independent group reviewer | Round 1: two, with six minor. Confirmation: two further points (the short-viewport exception in the requirement and task 6.1; the scroll-padding check's target). | All taken (Build Record, group 3). Closed by the confirmation round. The manual virtual-keyboard check of task 3.8 is left for the owner. |
| Implementation, group 4 | 1 (12/6/2026) | Independent group reviewer | Two, both in tests: no-badge assertions that could not fail, and the old-name pattern. Three minor. | All taken (Build Record, group 4, Review Round 1 Fixes). No separate confirmation round is recorded; the whole-branch review read the result. |
| Implementation, group 5 | 1 (12/6/2026) | Independent group reviewer | Two: Retry lost focus while its read was in flight; an unpriced collection showed "$0.00". Five minor. | All taken (Build Record, group 5, Review Round 1 Fixes). No separate confirmation round is recorded; the whole-branch review read the result. |
| Implementation, group 6 | None of its own | Covered by the whole-branch review | See the next row | See the next row |
| Whole branch | 1 (12/6/2026) | Four independent reviewers: code and documentation, spec fidelity, behaviour and accessibility, tests and gate | Eight: two, three, one, and two, in that order of reviewer | Fixes made (Build Record, Whole-Branch Review Fixes). |
| Whole branch | Confirmation 1 (12/6/2026) | One independent confirmation reviewer | One: four ways the account menu closes had no scenario (the browser hiding the page; a press on the item for the current address; a followed item that changes only the query; a focused item leaving the list). | Scenarios added and mapped to their unit cases in this round (Build Record, Whole-Branch Review Fixes, Confirmation Round 1). |
| Whole branch | Confirmation 2 (12/6/2026) | The same confirmation reviewer | None material. Minor: a cold-load item press left focus on the page body; the status line and this table's reviewer name were behind. | The Account button now takes focus in that case; records corrected. No further material findings. |

## Build Record

### Group 2: Manifest, Primary Links, And Account Menu (12/6/2026)

**Checks**

| Check | Result |
| --- | --- |
| `pnpm --filter @grimoire/frontend exec vitest run src/app src/shared src/features/admin` | 32 files, 1,370 tests passed |
| `pnpm run frontend:check` | Passed: contract, lint, boundaries, typecheck, 68 test files with 2,074 tests, dev proxy, build, and budgets |
| Initial JavaScript | 70,915 of 256,000 bytes gzip |
| Browser suite, release mode, in its own disposable `grimoire-e2e-*` stack, both projects | 921 passed, 0 failed, 1 skipped (the PKCE journey of `e2e/api-docs.e2e.ts` at 390 pixels, which skips itself in that project) |
| `pnpm check:naming`, `pnpm check:write-set` | Passed |

**Absence Assertions This Group Changed**

Each one now reads the open menu, or a page that has no menu to open.

| File | Assertion | How It Reads Now |
| --- | --- | --- |
| `src/app/admin.test.ts` | A member sees no Admin link (in "shows the Admin link only to administrators", the focus recheck that finds a demoted user, and the 403 case) | `expectNoAdminLink` opens the menu, sees Settings in it, then finds no Admin |
| `src/app/admin.test.ts` | An anonymous visitor sees no Admin link | No Account button, and no Admin link anywhere on the page |
| `src/features/admin/adminAnalytics.test.ts` | Admin goes after a self-demotion | The open menu holds Settings and no Admin |
| `src/app/glossary.test.ts`, `src/app/rulesSupport.test.ts` | An anonymous visitor sees no Glossary or Rules Support link | No navigation landmark, no Account button, and no such link anywhere on the page |
| `src/app/home.test.ts` | An anonymous visitor's header | No Primary Navigation or Account landmark, no Account button, and the header's links are exactly the brand and Sign In |
| `src/app/session.test.ts`, `src/app/home.test.ts` | Sign Out is gone after sign-out (three places) | The Account button is gone; it renders only from an authenticated session status |
| `src/app/navigation.test.ts` (new) | A member's open menu has no Admin link | The open menu's links are exactly Glossary, Rules Support, API Docs, Settings |
| `e2e/admin.e2e.ts`, `e2e/admin-analytics.e2e.ts` | No Admin link for a demoted administrator, a member, and a new account (four places) | `expectAdminLink(page, false)` opens the menu, sees Settings, finds no Admin, and closes the menu |
| `e2e/admin.e2e.ts` | No Admin link for an anonymous visitor on the sign-in route | `expectSignedOut`, then no Admin link anywhere on the page |
| `e2e/accessibility-matrix.e2e.ts` | The administrator denial row | Opens the menu, sees Settings, finds no Admin |
| `e2e/playtest-journeys.e2e.ts`, `e2e/theme.e2e.ts` | Sign Out is gone after sign-out | `expectSignedOut` |
| `e2e/shell.e2e.ts` | The anonymous home | `expectSignedOut`, and no navigation landmark of any name |

Two absence assertions stay as they were, because Primary Navigation is never closed: the Analytics link in `e2e/analytics-dashboard.e2e.ts` and in `src/app/analytics.test.ts`.

**Decisions Made While Building**

- **`placeNav` is exported from `app/features.ts`** beside the planned exports. It takes collected features and shell links and returns both lists, so the collector test can place a made-up manifest; `primaryNav` and `menuNav` are its result for the real ones.
- **The section problem reads** "`<feature>`: route `<name>` names a section with no navigation entry (`<section>`)" without the backticks, as the collector's other messages are written. A route with no name is named by its path.
- **A menu item is marked on a page of its section** with `aria-current="true"`, as a primary link is (the Sections constraint says "a link"). On a glossary mechanic page the open menu marks Glossary.
- **A route change that leaves focus nowhere focuses the Account button.** A path change moves focus to the page heading, as on every route. A followed item that changes only the query (Glossary pressed on `/glossary?q=…`) removes the focused link with the panel and the router moves nothing, so the menu focuses its button instead of leaving focus on the page body. An item that leaves the open panel while it holds focus (Admin, when a recheck finds the administrator demoted) hands focus to the button the same way. An item pressed on its own exact address is no route change: by a build decision of 12/6/2026, confirmed by the owner on 12/6/2026, the menu closes and focus returns to the Account button.
- **The header's link rules moved from `.site-header nav` to a `.primary-nav` class**, because the header now holds two `nav` elements and the account menu styles its own links. The account `nav` takes `margin-inline-start: auto`, so it sits at the end of its row when the header wraps.
- **The mark on the closed Account button is a `--space-xxs` accent bottom border and `--text-strong` text.** The button is `.button-secondary`, which already has a one-pixel accent border on every side, so the planned 2-pixel bottom border added one pixel and did not read as a mark; the group's review changed it. The browser journey compares the marked border and colour with the unmarked ones.
- **`closeAccountMenu(page)` joins the browser helpers.** A test that opens the menu only to read it closes it again, so the open panel does not sit over a control the test presses next.
- **The wrapped-header journey forces the wrap.** A member's header is one row at every width from 545 to 700 pixels (brand 120, links 214, Account 106 pixels wide), so no width above 34rem wraps it. The test narrows the header's content box with inline padding at 640 by 600, as task 2.7 allows, and now also waits for the measured `--header-block-size`.
- **The matrix's theme-ring check opens the menu.** The catalog focus walk asserted that a radio was among its stops, to cover the checked theme option's ring. Signed in, that option is in the closed menu and the catalog's own add-context radios would have satisfied the assertion, so the check now opens the menu and tabs to the checked option in every scheme.
- **The account menu journeys set a 1440 by 900 viewport in both projects**, as task 2.8 words them. At 390 pixels this group leaves the header as it was (static, wrapping); the bar and the sticky phone header are group 3's.
- **Task 2.3's test cases were written before the code but first run with it**, in one pass with 2.1 and 2.2, whose cases were seen failing.

**Review Round 1 Fixes (12/6/2026)**

The group's review found two material points and seven minor ones; all were taken, none rejected.

- **Material:** the Account button's current mark (above); and signed-out absence assertions that could pass before the session status arrived, because the header's Sign In link shows while the status is unknown. The unit cases in `navigation.test.ts`, `admin.test.ts`, `glossary.test.ts`, and `rulesSupport.test.ts`, and the anonymous home in `e2e/shell.e2e.ts`, now wait for the page's "Access Your Account" link, which shows only once the status says no one is signed in, before they assert absence.
- **Minor:** focus goes to the button when a focused item leaves the open panel; a shell case holds the sign-out request open and sees Sign Out `aria-disabled` and a second press send nothing; the brand case presses the brand and checks the path and the heading's focus; `expectSignedOut` retries for ten seconds; unit cases for the removed `pointerdown` listener and for Escape while closed; the two Account Menu constraint sentences above; and the build decision of 12/6/2026, confirmed by the owner on 12/6/2026, on an item pressed on its own address.

| Check | Result |
| --- | --- |
| `pnpm --filter @grimoire/frontend exec vitest run src/app src/shared src/features/admin` | 32 files, 1,376 tests passed |
| `pnpm run frontend:check` | Passed, with 68 test files and 2,080 tests |
| Initial JavaScript | 70,981 of 256,000 bytes gzip |
| Browser suite, both projects | 921 passed, 0 failed, 1 skipped (the same self-skipping journey) |

### Group 3: Phone Bottom Bar (12/6/2026)

**Checks**

| Check | Result |
| --- | --- |
| `pnpm --filter @grimoire/frontend exec vitest run src/app` | 24 files, 1,304 tests passed |
| `pnpm run frontend:check` | Passed, with 69 test files and 2,095 tests |
| Initial JavaScript | 71,128 of 256,000 bytes gzip (70,981 after group 2) |
| Browser suite, both projects | 946 passed, 0 failed, 12 skipped: the self-skipping journey of group 2, and the eleven phone-only checks below at `desktop-1440` |
| Bar with a virtual keyboard open on a phone browser | Not performed in the build; left for the owner. Task 3.8 stays unticked until it is done |
| Scrolling of the fixed bar inside the sticky header on iOS Safari (WebKit) | Unverified: the browser suite runs Chromium only. Left for the owner with the virtual-keyboard check |

**Tests Seen Failing First**

The unit cases were written before their code and seen to fail: the three `bottomBar.test.ts` cases; five of the six measurement cases in `navigation.test.ts`; and in `NoticeStack.test.ts` the style-source case (in its first form and again in its final form) and the case that measures the padding again when the bar changes height. Two cases assert an absence and so passed before any code: a shell that stays signed out never sets the property, and a bar change with no notice showing leaves the scroll padding alone. The browser checks of 3.5 and 3.6 were written after the styles of 3.3 and were not seen failing; each phone check has a `desktop-1440` branch or sibling that asserts the opposite value through the same measure.

**Phone-Only Browser Checks**

Eleven checks in `e2e/shell.e2e.ts` skip themselves at `desktop-1440`: the Tab order; the last control of a long page; text at 200%; signed out; a failure notice above the bar; and the six of Review Round 1 below. The bar's placement check runs at both projects and asserts the header row at 1440 pixels.

**Tests Changed Because Of The Bar (Task 3.7)**

No press in the existing suite was intercepted by the bar or by the sticky phone header, so no test gained a scroll into view. Two existing tests changed for other reasons the bar brings:

| Test | Change |
| --- | --- |
| `shell.e2e.ts`, "the stack sits at the bottom: across a phone, in the corner of a desktop" | The distance from the notice to the bottom edge now allows for the bar's height at 390 pixels, and the bar must be at least 44 pixels there |
| `shell.e2e.ts`, "closes on a press outside, without moving focus to Account" | Now runs at each project's own width. At 390 pixels the open panel lies over the top of the main landmark, so the press lands below the panel |

**Decisions Made While Building**

- **The notice stack reads the bar's height in a scoped rule (12/6/2026).** The plan gave the stack `var(--bottom-bar-block-size, 0px)`. `palette.test.ts` rejects a literal fallback in any property, so the stack keeps its present `bottom` and `max-height` and, inside the narrow media block under `.app-shell.has-primary-nav`, reads `var(--bottom-bar-block-size, var(--bottom-bar-height))`. The scoped style needs no `:global`: Vue scopes the last compound of a selector, and the shell is the stack's ancestor. Decision 5, Decision 6, the Bottom Bar constraints, the Assumptions, and task 3.4 say so now.
- **The current bar link's line is a `::before`, and no other link has a border (12/6/2026).** The build first gave every link a 2-pixel top border in `--bg` (the foundations check rejects `transparent`), which forced colours would draw on every link. Review round 1 replaced it with a line drawn over the current link only.
- **Bar links take `--space-xs` block and `--space-xxs` inline padding.** The design sets no link padding; the bar itself has none.
- **The account menu journeys run at each project's own width.** Group 2 pinned three of them to 1440 pixels in both projects. With the phone layout built, the keyboard journey, the press outside, and the Settings and Sign Out journey run at 390 pixels in `mobile-390`. The short-viewport journey keeps its 640 by 360 viewport, which is its subject.
- **At 200% text the bar spans the widened layout viewport.** `html` and `body` keep `min-width: 20rem`, 640 pixels at that size, and a phone browser lays the page out that wide. The check asserts what task 3.5 lists (the bar does not scroll sideways, and the shell's bottom padding equals the bar's measured height) and not the document's width.
- **`expectPrimaryLinks` in `e2e/support/fixtures.ts`** is the one helper the matrix rows share: it sees the marked link and, at and below 544 pixels, the bar fixed to the bottom edge.

**Review Round 1 Fixes (12/6/2026)**

The group's review found two material points and six minor ones; all were taken, none rejected.

| Finding | Fix | Seen failing with the rule removed |
| --- | --- | --- |
| Nothing failed without the label-breaking rules | A browser check gives the middle link a 30-letter word and sees it break onto more lines inside its link, with the three links still a third each; a unit case pins `min-width: 0` and `overflow-wrap: anywhere` on the bar's links | Yes: the browser check without `overflow-wrap`, the unit case without either. `min-width: 0` alone has no effect a browser can see while `overflow-wrap: anywhere` is there, so only the unit case holds it |
| The last-control check passed without scroll padding | A browser check parks a mid-page link 30 pixels above the bottom edge, behind the bar, focuses it by Tab, and sees its bottom at or above the bar; a unit case pins the scroll-padding rule | Yes, both, with `scroll-padding-bottom` removed; the bar's placement check failed with them |
| Short viewports | The static header under `(height <= 30rem)`, with a browser check at 320 by 256. The owner reversed this on 12/6/2026 (Owner Answers To The Build Decisions) | Yes: failed before the rule was written |
| Forced colours | The current link's line is a `::before`; no other link has a border; a browser check reads both and sees the labels level | Yes: failed before the change |
| Focus ring clipped at the viewport's edges | A negative outline offset on a focused bar link; a browser check sees the ring's outer edge inside the viewport | Yes: failed before the change |
| Four links | A browser check as an analytics user: four equal links and no sideways scroll at 390 and at 320 pixels | Not applicable: it passed as written |
| Footer measure | Wrapped in `expect.poll` | Not applicable |
| WebKit | Noted in the checks table above, with the virtual-keyboard check | Not applicable |

The confirmation review added two points, both taken: the Phone Primary Navigation Bar requirement and task 6.1 carried the short-viewport exception, with a scenario at 320 by 256, until the owner reversed it on 12/6/2026; and the scroll-padding browser check parks its target by its bottom edge, whole inside the strip the bar covers, and asserts the target is shorter than the bar. It was seen failing again with `scroll-padding-bottom` removed.

### Group 4: Engine Coverage Rename (12/6/2026)

**Checks**

| Check | Result |
| --- | --- |
| `pnpm --filter @grimoire/frontend exec vitest run src/app src/features/catalog` | 29 files, 1,365 tests passed |
| `pnpm run frontend:check` | Passed, with 69 test files and 2,098 tests |
| Initial JavaScript | 71,133 of 256,000 bytes gzip |
| Browser suite, both projects | 946 passed, 0 failed, 12 skipped (the same twelve as group 3) |
| `pnpm exec openspec validate streamline-navigation-and-home --strict`, from the worktree root with the pinned CLI (1.4.1) | Valid, exit 0 |

**Tests Seen Failing First**

The expectations changed before the strings: 33 cases failed across `rulesSupport.test.ts`, `presentation.test.ts`, `features.test.ts`, `navigation.test.ts`, and `glossary.test.ts`, and passed once the six source files changed. The three old-name cases of task 4.2 were written before the strings but first run after them; they were then seen failing with the menu label put back to "Rules Support", and pass with it restored.

**What Still Says Rules Support**

`grep -rnE "Rules Support|Rules support|rules support|Rules: " src/frontend/src src/frontend/e2e` leaves 61 lines, none of them text a reader sees except the manifest sentences:

| Kind | Where |
| --- | --- |
| The five manifest sentences, unchanged, and the two tests that read them | `presentation.ts` (five lines); `rulesSupport.test.ts` line 313; `e2e/rules-support.e2e.ts` line 96 |
| Code comments | `catalog/index.ts`, `CatalogDetailView.vue`, `RulesSupportProblem.vue`, `queries.ts`, `presentation.ts` (the new naming comment, and one above `unavailableCopy`), `rulesSupportFixtures.ts`, and comments in `catalog.test.ts`, `collection.test.ts`, `productEvents.test.ts`, `rulesSupport.test.ts`, `e2e/accessibility-matrix.e2e.ts` (one), and `e2e/rules-support.e2e.ts` |
| Test and describe names | `rulesSupport.test.ts`, `glossary.test.ts`, `features.test.ts`, `urlState.test.ts`, `presentation.test.ts`, `e2e/rules-support.e2e.ts` |
| The old-name pattern itself | `rulesSupport.test.ts`, the `oldName` expression of task 4.2 |
| Fixtures: the server's problem title | `e2e/accessibility-matrix.e2e.ts` and `e2e/rules-support.e2e.ts` ("Rules support is unavailable.") |
| The adapter and problem classification, untouched | `src/api/catalog.ts`, `src/api/catalog.test.ts`, `src/api/problem.ts`, `src/api/problem.test.ts`, and four lines of `src/api/generated/schema.ts` |

**What Did Not Change**

`git diff --stat` for the group lists 14 files under `src/frontend`: the six source files, five unit test files, and three browser test files. No file was added, renamed, or removed; no file under `src/api` is in it; and no line of the diff touches a route name or path, an element id, or the `#rules-support` anchor (the badge test still reads `href="#rules-support"`, and the routes keep `name: 'rules-support'` and `navSection: 'rules-support'`).

**Decisions Made While Building**

- **"Not supported" without the prefix keeps its case.** The status labels of the format page and the region ("Not supported", "Not supported (42)") are not badges, and the Engine Coverage Text table lists only the badge, so they are unchanged.
- **The matrix rows are renamed too** ("engine coverage overview", and so on), as task 4.3 calls them. Other test and describe names keep "rules support", which task 4.4 allows.

**Review Round 1 Fixes (12/6/2026)**

The group's review found two material test points and three minor ones; all were taken.

- **Material:** the two no-badge assertions still read `/^Rules:/` and so could not fail; they read `/^Engine:/` now, and both cases were seen failing with the badge forced to render. The old-name pattern is `/rules support|^Rules:/iu`, so it also catches a sentence-initial "Rules support" in a status line; it passes unscoped, because the manifest sentences are body text, not headings, links, or status lines. Positive assertions now read "Engine coverage could not be shown." (overview and format page), "Checking engine coverage again…" (both pages, with the retry held open), "Engine coverage has no format with this name…", "Engine coverage could not be loaded. This is usually temporary.", "Engine coverage for this card could not be loaded…", and the whole not-Commander-legal sentence in `presentation.test.ts`.
- **Minor:** the five rows of the matrix's header comment are renamed; task 4.3 lists `e2e/shell.e2e.ts`; task 6.2 lists the "Not supported" and "Not Supported" case difference as a Copy gap.

### Group 5: Signed-In Home (12/6/2026)

**Checks**

| Check | Result |
| --- | --- |
| `pnpm --filter @grimoire/frontend exec vitest run src/app src/shared src/features/decks src/features/collection src/features/playtest` | 43 files, 1,641 tests passed |
| `pnpm run frontend:check` | Passed, with 71 test files and 2,124 tests |
| Initial JavaScript | 76,351 of 256,000 bytes gzip (70,981 after group 2; 71,133 after group 4) |
| Browser suite, both projects | 962 passed, 0 failed, 12 skipped (the same twelve as group 3) |
| `pnpm exec openspec validate streamline-navigation-and-home --strict`, from the worktree root with the pinned CLI (1.4.1) | Valid, exit 0 |

**What The Initial JavaScript Gained**

The initial closure grew by 5,218 bytes gzip over group 4's build:

| Chunk | Bytes gzip | Note |
| --- | --- | --- |
| `HomeView` | 2,199 (was 748) | The chooser and both pages |
| `useQuery` and `useQueryClient` | 2,927 and 261 | New to the initial closure: Home is the first initial view that calls `useQuery` |
| `ownerQueries` | 312 | New shared chunk |
| `deckLabels` | 215 | New shared chunk |
| `index` | 70,136 (was 70,084) | Grew by 52 |

`api/decks.ts` and `api/collection.ts` add no chunk of their own. The two readers Home calls, `listDecks` and `listCollectionCards`, are imports of the `index` chunk in the built `ownerQueries` chunk, and `index` grew by 52 bytes, so the two modules cost the initial closure at most 52 bytes. Whether they were already in `index` before this group (through the `@/api` barrel) was not checked against the earlier build; the 52 bytes is the measured upper bound either way.

**Tests Seen Failing First**

`src/app/home.test.ts` was rewritten before either page existed: the twelve signed-in, state, and shared-cache cases and the two theme cases failed (no "Home" heading, no problem headings), and the four signed-out cases passed against the unchanged introduction markup. All 18 pass with the pages in place. Two cases that could have passed for the wrong reason were then checked by mutation: with `refetchOnWindowFocus: false` removed, "does not read again when the window regains focus" fails; with `homeDeckCount` set to 7, the first-five-decks case fails. Both pass with the file restored.

With the pages in place and before the handlers and moved expectations of task 5.5, the whole unit suite failed in exactly four cases: the two denial redirects of `admin.test.ts` (heading), the brand case of `navigation.test.ts` (heading), and the storage case of `catalog.test.ts` ("Open The Catalog"). `navigation.test.ts` is not in task 5.5's list; it is in the write set, and only its expected heading changed. No suite outside the write set failed. The other listed suites did not fail on the two reads (an unhandled read rejects inside the query and shows Home's problem state, which those suites do not look at); `homeReadHandlers()` is in their servers all the same, as the task lists them.

**Owner-Scale Measurement**

Measured once, on 12/6/2026, in the disposable `grimoire-validate` stack (started with `stack.mjs start --profile validate`, seeded with `catalog-bootstrap --profile validate`, stopped afterwards; no `pnpm validate` was running, and the `grimoire-app` project was not touched). A scratch script outside the repository signed in a fresh user with the perf client's own `signIn`, loaded a copy of `fixture.sql` with the counts changed to 3,000 groups, and deleted that user's cards at the end (zero rows left).

| Figure | Value |
| --- | --- |
| Groups | 3,000 (15,000 copies; 1,000 groups catalog-backed) |
| `GET /app-api/collection/cards`, response body | 1,234,692 bytes, from the script's own request, which named the default sort (`?sort=name_identity`); the app sends no query. Chromium reported 1,236,484 to 1,236,505 bytes transferred for the app's own request, headers included |
| The same with `Accept-Encoding: gzip`, `br`, or a browser's list | 1,234,692 bytes: the server answers with no `Content-Encoding`, so nothing is compressed on the wire |
| The read, in Chromium, to the end of the response | 30 to 60 ms over seven loads |
| Opening `/` to the totals showing, in Chromium at 1440 pixels | First load 204 ms; median 127 ms; 74 to 204 ms over seven loads, each in a new context |
| Totals shown | 15000, 3000, $59,362.62 |

The times are over loopback on the build machine, so they do not include a real network's transfer of 1.2 MB. The container CPU and memory limits the perf client insists on were not checked for this run. What the response would weigh compressed was not measured, because the server does not compress it.

**Decisions Made While Building**

- **Status line text** is the table under Signed-In Home, a build decision of 12/6/2026. The first draft said "could not be loaded"; it became "could not be shown" to match the list views ("The decks could not be shown.", "The collection could not be shown.").
- **A collection with no priced cards shows a dash** for its value: a build decision of 12/6/2026, confirmed by the owner on 12/6/2026. It narrows Default 1, which names the server's display string; that string is "$0.00" when nothing is priced.
- **No Retry for a problem a second read cannot mend.** The kinds are named, not inferred: `unauthenticated`, `collection-unavailable`, and `decks-unavailable`. Their panel holds the heading, one sentence pointing at the full page, and the link. Every other kind, `identity-unavailable` included, keeps "This is usually temporary." and Retry.
- **Tiles are a description list.** The three totals are a `dl` of `dt` and `dd` pairs, not headings, so the page's headings stay `h1`, `h2`, and the `h3` of an empty or problem state.
- **The section link stays in every settled state.** "Open Collection" and "All Decks" show with the tiles and rows, in the empty states, and in the problem states; they do not show while the section is loading, when the section is its heading alone.
- **Retry while its read is in flight:** see Review Round 1 Fixes; the first build used `disabled`, which the design guide rules out.
- **The page is full width**, like the deck and collection lists, not the form-width panel of the introduction page, so the three tiles sit in one row at 1440 pixels.
- **The header wrapper is a `div`**, not a `header`: Testing Library counts a `header` inside a `section` as a second banner, which the theme cases look up by role.
- **The value of an unpriced collection:** see Review Round 1 Fixes; the first build showed the server's "$0.00".
- **Matrix rows.** "Home empty" is the stored member on the `available` server, who never writes a card or a deck (it replaces the old signed-in home row). "Home with data" signs in a fresh user on the `accounts` server and makes one manual card and one deck. "Home with the collection section failed" answers the collection read with a real problem body at status 500.

**Review Round 1 Fixes (12/6/2026)**

The group's review found two material points and five minor ones; all were taken.

- **Material, Retry keeps focus.** Both Retry buttons set `aria-disabled="true"` while their read is in flight and their handlers ignore a press then, as `DeckProblem.vue` and `CollectionProblem.vue` do and the design guide requires. The two hand-written focus flags and watchers are gone: `useFocusRecovery` fits as it is, one call per section, with the section as the container and its `h2` as the target. A new case presses Retry with focus, holds a second failing read, and finds the button focused, not `disabled`, `aria-disabled` during the read, and deaf to a second press; it was seen failing against `disabled`.
- **Material, the dash.** The approved requirement is that a collection with no value shows a dash. The server always formats a total, "$0.00" when nothing is priced, so the first build showed "$0.00". The tile now shows a dash when `priced_groups` is zero, and still when the value is `null`. The owner's Default 1 names the display string, so this is a build decision of 12/6/2026, confirmed by the owner on 12/6/2026; it narrows Default 1. The spec sentence reads "A collection with no priced cards SHALL show a dash for the value". Three unit cases cover it (no priced group, a priced group, a `null` value; the first was seen failing), and the browser journey expects the dash. The dash is plain text, as the collection list's tile and the collection detail page show theirs: the repository has no hidden-text pattern for a dash, so none was added.
- **Minor, "This is usually temporary."** Home sees the problem kind through the shared reads. For `unauthenticated`, `collection-unavailable`, and `decks-unavailable` the section shows the heading and the link to the full page, inside the panel, with no sentence and no Retry. Four cases cover the two kinds in each section; they were seen failing.
- **Minor, the reverse cache case.** Open `/decks`, follow Collection, hold both reads, return by the brand: the tiles and the five rows show, and Home's status line is empty, while both reads are pending. It passed when first run correctly, because it checks behaviour the first build already had.
- **Minor, the cache cases** assert the lists' own status lines ("Showing 7 decks, most recently updated first.", "Showing 1 group, by name."), follow the primary link instead of pushing a route, and sort both sides of the request comparison.
- **Minor, the measurement row** says whose request the size came from.
- **For task 6.2:** the uncompressed collection answer, read on every visit to Home, is a known gap.

After these fixes: `src/app/home.test.ts` has 26 cases, all passing; `pnpm run frontend:check` passes with 71 test files and 2,132 tests; the initial JavaScript is 76,503 of 256,000 bytes gzip; `e2e/home.e2e.ts` and the Home rows of the matrix pass in both projects (28 runs).

### Group 6: Documentation And Design Guide (12/6/2026)

**Checks**

| Check | Result |
| --- | --- |
| `pnpm --filter @grimoire/frontend exec vitest run src/app/designSystemGuide.test.ts` | 77 tests passed |
| `pnpm run check:docs` | Passed |
| `pnpm check:naming` | No hits |
| `pnpm run frontend:check` | Passed, with 71 test files and 2,132 tests; initial JavaScript 76,503 of 256,000 bytes gzip |
| `pnpm exec openspec validate streamline-navigation-and-home --strict`, from the worktree root with the pinned CLI (1.4.1) | Valid, exit 0 |

**What Still Says Rules Support**

`grep -rn "Rules Support" README.md docs scripts/rules-coverage/README.md` leaves 16 mentions on 14 lines, none in `README.md` or `scripts/rules-coverage/README.md`:

| Kind | Mentions | Where |
| --- | --- | --- |
| The operations guide's Rules Support Manifest heading, and links to it | 6 | `docs/operations/operations.md` lines 227 (heading), 175, 210, 353; `docs/development/development.md` line 137; `docs/architecture.md` line 166 |
| The operations guide's Rules Support Snapshot heading, and links to it | 6 | `docs/operations/operations.md` lines 249 (heading), 210, 354; `docs/development/development.md` line 137; `docs/architecture.md` lines 167 and 482 |
| The development guide's heading "Rules Support In Development", about the capability, and the link to it | 2 | `docs/development/development.md` lines 130 and 421 |
| The backend routes | 2 | `docs/architecture.md` lines 87 ("the Rules Support routes") and 298 ("the Rules Support format routes") |
| One mention of the pages, corrected after the group was built | 0 | `docs/architecture.md`, the `Dockerfile` bullet, now reads "on the Engine Coverage pages" |

The last row was the one mention that named the pages and not the capability, its manifest, or its snapshot. It is outside the sentences task 6.3 plans for `docs/architecture.md`, which is shared with other active changes, so the build reported it and it was corrected in a commit of its own.

**Decisions Made While Building**

- **No merge was needed before the documentation commit.** The local `main` has no commit this branch lacks (`git log HEAD..main` is empty), so there was nothing to merge.
- **One sentence beyond task 6.3's list.** `docs/operations/operations.md`, in the Rules Support Manifest section, said "the Rules Support page and the card detail region"; it names the page, so it now says "the Engine Coverage page". That file is not shared with another change.
- **"The two current marks"** are written as the two `aria-current` values, `page` and `true`, which the styles draw alike.
- **The uncompressed collection answer** is listed under Known Gaps, Navigation, with the other Home items, as group 5's review asked.
- **The README's row label "Rules support"** and the development guide's "show rules support as unavailable" stay: the first names the capability, and task 6.3 lists neither.

### Whole-Branch Review Fixes (12/6/2026)

Four reviewers read the whole branch after group 6. Their findings and what changed:

- **Home, Retry.** The kinds Retry cannot mend are named (`unauthenticated`, `collection-unavailable`, `decks-unavailable`); `identity-unavailable` keeps Retry. Focus recovery also watches whether the section can retry, so a pressed Retry that gives way to the link hands focus to the section's `h2`. The no-Retry panel has one sentence before its link. Five unit cases cover it.
- **Account menu.** The router's initial navigation no longer closes an open menu. Escape closes it wherever focus is. `pagehide` closes it. A failed sign-out closes it and focuses the Account button. The menu works out its own current item from its items and the route, and shares `sectionMark` with the shell. Unit cases cover each.
- **Four links at 320 pixels.** A browser check as an analytics user, with Collection current, sees four links of one height with one-line labels and no axe violation. It passed as written, so the current link's weight is unchanged.
- **Tests.** The shell's unit cases answer every page read by name and fail on a request no handler expects. The browser menu journeys wait for the routed view before they open the menu, and the matrix checks the menu is still open after each row that needs it. The catalog tab-order journey lists the menu's items and forces the header to wrap with a larger root font size. Assertions that read source text for behaviour a rendered case already covers are gone.
- **Comments.** The safe-area comments say the inset is zero until the page opts in. Comments that told the code's history are gone. The Account button's thicker current mark is deliberate, and a comment says why.
- **Spec.** The Account Menu requirement states when closing moves focus, that Escape works wherever focus is, and that the first navigation does not close the menu; its current mark is "an accent bottom-border current mark". The Signed-In Home requirement carries the no-Retry exception. Four scenarios were added.
- **Left as they are.** The deck format label on Home ("Pauper commander") is the deck list's own label, from the same function, so the two already agree. The primary links' current marks all use the same 2-pixel width.

| Check | Result |
| --- | --- |
| `pnpm run frontend:check` | Passed, with 71 test files and 2,144 tests; initial JavaScript 76,592 of 256,000 bytes gzip. One of those tests, an assertion on the guide's Navigation section in `src/app/designSystemGuide.test.ts`, was then taken back out, because that file is outside the change's write set; the file ran again alone, 77 tests passed |
| Browser specs touched, both projects | `e2e/shell.e2e.ts`: 46 passed, 12 skipped. The matrix, catalog journeys, admin, admin analytics, engine coverage, accounts, glossary, theme, collection journeys, playtest journeys, and home: 628 passed. The whole suite and `pnpm validate` were not run in this batch, by instruction, because the build machine was under heavy load |
| `pnpm run check:docs`, `pnpm check:naming`, `pnpm check:write-set`, `pnpm run check:openspec` | All passed |
| `pnpm exec openspec validate streamline-navigation-and-home --strict`, from the worktree root with the pinned CLI (1.4.1) | Valid, exit 0 |

**Confirmation Round 1 (12/6/2026)**

The confirmation review found one material gap in the records and six small points.

The Account Menu requirement gained four scenarios. Each is held by a case in `src/app/AccountMenu.test.ts`:

| Scenario | Unit Case |
| --- | --- |
| Close when the browser hides the page | "closes when the page is hidden, so Back does not restore an open panel" |
| Press the item for the current address | "closes and focuses the button when the pressed item is exactly the current address" |
| Follow an item that changes only the query | "moves focus to the button when a followed item changes only the query" |
| A focused item leaves the open list | "moves focus to the button when the focused item leaves the open panel" |

- **An item followed before the first navigation settles closes the menu.** Its navigation starts where the first one does, so the route watch let it pass and the menu stayed open. The item's press now closes the menu while the router has not navigated yet. One unit case, seen failing.
- **The router hook is removed on unmount.** A unit case sees the remover the router hands back called once. It passed as written.
- The assumption about an `unauthenticated` answer says what the full page's panel does; the guide lists the current-address press among what closes the menu; a doubled blank line is gone from `features.test.ts`.

| Check | Result |
| --- | --- |
| `pnpm run frontend:check` | Passed, with 71 test files and 2,145 tests; initial JavaScript 76,625 of 256,000 bytes gzip |
| `pnpm run check:docs`, `pnpm check:naming`, `pnpm check:write-set`, `pnpm run check:openspec` | All passed |
| `pnpm exec openspec validate streamline-navigation-and-home --strict`, from the worktree root with the pinned CLI (1.4.1) | Valid, exit 0 |

### Known Gaps After Whole-Branch Review

These were found by the whole-branch review and are not fixed in this change.

- **The safe-area inset is always zero.** `index.html` sets no `viewport-fit=cover`, so `env(safe-area-inset-bottom)` is zero and the bar's and the notice stack's safe-area terms do nothing. The terms stay so that opting in later needs no style change; this change does not alter the viewport meta.
- **Cold load shifts the signed-in layout.** While the session status is unknown the shell shows the signed-out header and no bar. When the status arrives, the primary links, the Account button, and on a phone the bar appear, and the page moves.
- **Sign-out from a protected page moves focus twice:** once when the Account navigation leaves, and again when the route changes.
- **The header and the bar sit under page popovers at phone width.**
- **Escape on a notice does two things while the menu is open.** Escape dismisses the notice that holds focus, and the menu's document listener closes the menu on the same press.

### Owner Answers To The Build Decisions (12/6/2026)

The owner answered the three build decisions on 12/6/2026.

| Build Decision | Answer | What Changed |
| --- | --- | --- |
| The signed-in narrow header is static on a viewport no taller than 30rem | Reversed: always sticky. Phones that small are probably very old | The `(height <= 30rem)` rule and its zeroed `scroll-padding-top` are gone from `src/app/styles.css`. The browser check at 320 by 256 now sees the header and the bar both stay, and the open account panel fit with Sign Out pressable; it was seen failing before the rule was removed. The requirement's exception and its scenario are gone, and the guide no longer names a height condition. Default 4 stands as confirmed |
| Pressing the account menu's item for the current address closes the menu | Confirmed | Wording only |
| A collection with no priced cards shows a dash for its value | Confirmed; the owner confirmed the narrowing of Default 1 | Wording only |

| Check | Result |
| --- | --- |
| `pnpm run frontend:check` | Passed, with 71 test files and 2,145 tests; initial JavaScript 76,621 of 256,000 bytes gzip |
| `e2e/shell.e2e.ts`, both projects | 46 passed, 12 skipped |
| `pnpm run check:docs`, `pnpm check:naming`, `pnpm check:write-set`, `pnpm run check:openspec` | All passed |
| `pnpm exec openspec validate streamline-navigation-and-home --strict`, from the worktree root with the pinned CLI (1.4.1) | Valid, exit 0 |

### Follow-Ups

- **Response compression.** The owner asked on 12/6/2026 to queue response compression as its own small backend change. It would address the uncompressed collection answer Home reads on every visit.

### Acceptance Gate

Run on 12/6/2026 at the head of the build branch, with `main` unchanged since the branch was cut (nothing to merge in).

| Check | Result |
| --- | --- |
| `pnpm validate` | Passed in 9m50s: all three lanes (dotnet, frontend, stack) |
| Backend tests | 1,710 game-rules, 5,049 integration, and 445 server tests passed; 0 failed |
| Browser suite | 965 passed, 13 skipped, 0 failed |
| `pnpm run frontend:check` | Passed |
| `pnpm check:naming` | No hits |
| `pnpm check:write-set` | 75 changed paths inside the declared set |
| Re-run after the owner's answers (12/6/2026) | Frontend and stack lanes passed; browser suite 965 passed, 13 skipped, 0 failed. The dotnet lane had one failure in 7,204 tests: `JobRecoveryPostgreSqlTests.Case19AttemptOnAnotherCheckedInInstanceIsNotRescued` timed out waiting for a worker to check in while another job loaded the machine. Its class passed 19 of 19 when re-run alone, and the change touches no backend code. |

### After The Push (12/7/2026)

The first CI run on `main` failed one browser check: at 320 pixels on the Linux runner, the bold "Collection" label broke onto a second line when it was current, so the current link grew taller than the others. The macOS run had passed, because the system interface font there is narrower. The bar's current link now keeps its regular weight; the accent line and the stronger text colour still mark it. The spec asks for a visible mark that is not colour alone, which the line gives, so no spec text changes.
