This design cuts the header to four primary links and one account menu, turns the primary links into a bottom bar on a phone, renames Rules Support to Engine Coverage in everything a reader sees, and makes the signed-in Home a start page built from two reads the app already makes. It needs no backend work as planned. Six product choices wait on the owner, and the plan is written with the recommended answer to each.

## Context

See `proposal.md` for the motivation. The facts that shape the approach, read at `main` commit `3666a3f5`. Paths are under `src/frontend/src/` unless they start with `docs/`, `src/`, `openspec/`, or `scripts/`.

**Shell And Manifests**

- `app/AppShell.vue` renders one `nav` named "Primary Navigation" inside the `header` element. It filters `featureNav` by each entry's visibility, then splits the result around a hard-coded `<a href="/api/docs">API Docs</a>` with `apiDocsNavOrder` (`70`) from `app/features.ts`. Beside the `nav`, `.site-account` holds `ThemeControl`, and either a "Sign Out" button or a "Sign In" link (hidden on the sign-in route).
- `shared/featureManifest.ts` defines `FeatureNavEntry` as a label, a named route, a visibility (`always`, `signedIn`, `analytics`, `administrator`), and an order. Only the home entry uses `always`.
- The entries today, by order: Home 10, Catalog 20, Rules Support 22, Glossary 25, Collection 30, Decks 40, Analytics 50, Admin 60, the shell's API Docs at 70, Settings 80. The playtest feature has none.
- `featureProblems` in `app/features.ts` checks manifests, and `app/features.test.ts` pins the collector's glob and its checks.
- The header is `position: sticky` on `--layer-header` and wraps. The shell measures its height into `--header-block-size`, which `html` reads as `scroll-padding-top` (`app/styles.css`). At `(width <= 34rem)` the header is `position: static` and the scroll padding is zero.
- `styles.css` holds two unused rules, `.site-account-link` and its current-page variant. Nothing in `src` or `e2e` uses the class.
- The session status (`AccountSessionStatus` in `api/generated/schema.ts`) carries `email`, `isAdministrator`, and `hasAnalyticsCapability`. It has no display name.
- The only menu in the app is `features/decks/DeckCardMenu.vue`, an ARIA `menu` of actions with arrow-key movement. It is internal to the decks feature, and the lint boundary rules keep the app layer from importing a feature's internals.
- `RouterLink` sets `aria-current="page"` on an exact match only. The deck list and a deck workspace are sibling route records, so a workspace marks no link. The guide lists this under Known Gaps, Navigation.
- When the path changes, `app/router.ts` moves focus to the new view's `h1[tabindex="-1"]`. `useFocusRecovery(signedIn, header, viewHeading)` in the shell moves focus to the heading when the signed-in state changes while focus is in the header.

**Notice Stack**

- `app/NoticeStack.vue` is `position: fixed` with `bottom: env(safe-area-inset-bottom)` on `--layer-notice` (`50`), across the full width with `--space-lg` padding. While notices show, it sets `scroll-padding-bottom` on the root element from script to the distance from its top edge to the bottom of the viewport, and removes the property when it is empty.
- The only positioned elements in the app are the skip link, the header, and the notice stack. No feature fixes or sticks anything to the bottom of the screen.

**Home**

- `features/home/HomeView.vue` shows the emblem, the heading "Build from the cards you own.", a lede, and buttons: "Open The Catalog" and "Open Your Collection" when signed in, "Access Your Account" when signed out, and "Explore The API Docs" always. While the session is unknown or a problem, it shows neither the signed-in nor the signed-out buttons.
- The home view is the default route's lazy entry, so `scripts/check-bundle-budgets.mjs` counts it against the 256,000 byte initial budget.
- `listDecks()` in `api/decks.ts` answers `DeckList`, whose `DeckSummary` items carry `id`, `name`, `format`, `insertedAt`, and `updatedAt`. There is no card count.
- The server returns the deck list by `updated_at` descending (`IDeckWorkspaceReader.ListAsync` and the `deck-management-and-import` spec's transport table). **`decks.updated_at` changes only when a metadata update changes the name, format, or notes** (`DeckConstructionService`, and the remark in `DeckConstructionServices.cs`). Adding, removing, or changing a card does not move it. The `commander-playtesting` spec hashes `updated_at` into the playtest deck fingerprint.
- `listCollectionCards(sort)` in `api/collection.ts` answers the whole list of groups with `meta.stats` (`CollectionStats`: `total_copies`, `unique_cards`, `total_value_usd_display`, and four more counts). `GET /app-api/collection/cards` takes only `sort`; it has no page size, so there is no cheap totals-only read.
- The collection and deck lists key their reads by owner: `['collection', owner, 'list', sort]` in `features/collection/queries.ts` and `['decks', owner, 'list']` in `features/decks/queries.ts`. Each file has its own copy of `useOwner()`.
- Lint (`src/frontend/eslint.config.js`) forbids one feature importing another. Any layer may import `src/shared` and `src/api`, and `shared/session.ts` already imports `@/api`.
- The collection page's add tiles lead to `/catalog/mtg/cards?acquisition_context=single_card`, the same with `pack`, `/cards/new?game=other&acquisition_context=manual`, and `/cards/import`. The deck list's "New deck" button leads to `/decks/new`.
- `formatLabel` and `dateLabel`, which the deck list uses for "Commander · Updated …", are in `features/decks/presentation.ts`.

**Rules Support Text**

- The reader-visible name appears in six source files: `features/catalog/index.ts` (the navigation label and two route titles) and, under `features/catalog/rules-support/`, `RulesSupportOverview.vue`, `RulesSupportFormatView.vue`, `RulesSupportRegion.vue`, `RulesSupportProblem.vue`, and `presentation.ts`. The badge labels are "Rules: Verified", "Rules: Covered", and "Rules: Not supported".
- The glossary already calls the same facts "engine status" (`features/glossary/index.ts`).
- The server's problem titles ("Rules support is unavailable.") are not shown; `RulesSupportProblem.vue` and `presentation.ts` hold the copy.

**Tests**

- The browser projects are `mobile-390` (390 by 844) and `desktop-1440` (`src/frontend/playwright.config.ts`). 390 pixels is 24.4rem, inside the narrow breakpoint.
- "Sign Out" is how tests know a user is signed in: `e2e/support/fixtures.ts` ends its sign-in helper with `expect(Sign Out).toBeVisible()`, and the unit and browser tests find the button in the header at 31 more places.

## Owner Decisions (12/6/2026)

The owner made four decisions for this change on 12/6/2026. They are final and recorded as given:

1. **Primary navigation.** Four primary links in this order: Collection, Decks, Catalog, Analytics (Analytics still only for users with the analytics capability). The brand links Home; the "Home" navigation link goes away. Glossary, Rules Support (renamed, see 3), API Docs, Admin (administrators only), Settings, and Sign Out move into one account menu. Signed-out visitors see no primary links, just the brand, the theme control, and Sign In.
2. **Signed-in Home.** Home becomes a working start page: collection totals, the most recently changed decks each linking back into its workspace, and two main actions (Add Cards, New Deck). Signed-out visitors keep the current page.
3. **Engine Coverage.** "Rules Support" is renamed "Engine Coverage" and lives in the account menu. It describes what the playtest engine supports, not the game rules.
4. **Phone layout.** The four primary links become a bottom bar; the account menu stays top right.

Standing decisions from 12/5/2026 apply (decision records `docs/decisions/0007-frontend-design-system.md` and `docs/decisions/0008-interface-copy-conventions.md`): Title Case on labels; copy written for any signed-in user; one filled action per view; no ellipses on buttons; hand-written CSS with foundation tokens only; no new dependencies.

Six choices the decisions did not settle are under Open Questions For Owner.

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
- **Signed in, at and below 34rem:** brand at the start and the "Account" button at the end, on one row. The header is not sticky, as today.
- **Signed out:** brand, the theme control, and "Sign In" (not shown on the sign-in route, as today). No `nav` element is rendered.
- The current mark on a primary link in the header is the existing 2-pixel `--accent` bottom border.

### Account Menu

- **Structure:** `<nav aria-label="Account">` holding a `button` and, while open, a panel. The button's text is "Account". It carries `aria-expanded` (`"true"` or `"false"`) and `aria-controls` naming the panel. It is `.button.button-secondary`.
- **Panel:** a line of plain text, "Signed in as {email}", when the status has an email; then a `ul` of the visible menu items, each a `RouterLink` or, for API Docs, an `a`; then the theme control; then the "Sign Out" `button`. The panel is rendered only while open (`v-if`), so a closed menu has nothing focusable.
- **Roles:** none added. The pattern is a disclosure, not an ARIA `menu`: the panel holds links, a radio group, and a button, which a `menu` may not contain, and links keep their native behaviour (open in a new tab, show their address).
- **Opening:** Enter, Space, or a press toggles it. Focus stays on the button; Tab moves into the panel.
- **Closing:** Escape with focus on the button or in the panel closes it and focuses the button with a visible ring. A `pointerdown` outside the `nav`, focus leaving the `nav`, and a route change (path or query) close it without moving focus.
- **Current page:** the item on its own route has `aria-current="page"` and the accent mark. While the current route is a menu item's route or names one as its section, the closed button carries `data-current="true"` and the same 2-pixel accent bottom border. The button gets no `aria-current`; the page heading and title already say where the reader is.
- **Sign Out:** the last item, `.button.button-secondary` at the panel's full width. While signing out it sets `aria-disabled="true"`, keeps its label, and ignores presses, as the header button does today. The panel stays open until the session changes; the `nav` then leaves, and the shell's existing focus recovery moves focus to the page heading.
- **Look:** the panel is `position: absolute` under the button, aligned to the header's end edge, on `--layer-popover`, with `--surface` background, a one-pixel `--border`, `--radius-sm`, `--elevation-popover`, and `--space-md` padding. Each item is at least `--control-height` tall. At and below 34rem the panel is no wider than the viewport less `--space-lg` on each side. It has no transition.
- **Theme control:** inside the panel when signed in; in the header when signed out. It is the same `ThemeControl` component (Open Question 3).

### Bottom Bar

- **Breakpoint:** `@media (width <= 34rem)`, the existing narrow breakpoint, where the header already stops being sticky. A phone held sideways is wider than 34rem and gets the header layout, which keeps the bar off a short screen.
- **Element:** the same `nav` named "Primary Navigation", still a child of the `header` element, restyled. There is no second copy of the links, so there is one landmark of that name at every width.
- **Placement:** `position: fixed`, at the left, right, and bottom edges of the viewport, on `--layer-header`. Menus (`--layer-popover`), notices (`--layer-notice`), and the skip link sit above it; a modal dialog is in the top layer and covers it.
- **Size:** `min-height: var(--bottom-bar-height)`. The links are a grid of equal columns (`grid-auto-flow: column; grid-auto-columns: 1fr`), so three links take a third each and four a quarter. Each link fills the bar's height and centres its label, at `--type-sm`. A label may wrap; the bar grows.
- **Safe area:** `padding-bottom: env(safe-area-inset-bottom)` on the bar.
- **Look:** `--bg` background and a one-pixel `--border` top border. The current link (either `aria-current` value) has `--text-strong` text at `--weight-strong` and a 2-pixel `--accent` top border. Words, weight, and the border carry the state, not colour alone. No icon, no motion.
- **Measured height:** the shell observes the `nav` with a `ResizeObserver`. While the `nav`'s computed `position` is `fixed`, it sets `--bottom-bar-block-size` on the root element to the `nav`'s height in pixels, rounded up; otherwise, and on unmount, it removes the property. This is the mechanism `--header-block-size` uses.
- **Page padding:** at and below 34rem, `.app-shell` takes `padding-bottom: var(--bottom-bar-block-size, 0)`, so the footer ends above the bar, and `html` takes `scroll-padding-bottom: var(--bottom-bar-block-size, 0)`, so a control focused by keyboard scrolls clear of it (WCAG 2.4.11). The fallback is the allowed literal zero, which is what a signed-out page gets.
- **Notice stack:** `NoticeStack.vue` changes `bottom` to `max(env(safe-area-inset-bottom), var(--bottom-bar-block-size, 0px))` and subtracts the same from its `max-height`. The bar's height already includes the safe-area inset. The stack's own measured scroll padding then covers the bar and the stack together, and when the stack empties the rule above applies again.
- **Virtual keyboard:** nothing is added. On iOS and on Android Chrome the keyboard covers the bottom of the layout viewport without resizing it, so a bar fixed to the bottom is behind the keyboard, not above the field (Assumptions).

### New Token

| Token | Value | Role |
| --- | --- | --- |
| `--bottom-bar-height` | `3.5rem` | Minimum height of the phone navigation bar |

It joins the Sizes table of the guide. 3.5rem is 56 pixels at the default font size, above the 44-pixel target the spec sets and `--control-height` (2.75rem). No layer token is added: the bar uses `--layer-header` and the menu panel `--layer-popover`. Every colour pair is already in `palette.test.ts` (`text`, `text-strong`, `link`, and `accent` on `bg` and on `surface`); a build that picks another pair adds it to that test.

### Signed-In Home

- **Which page:** `signedIn === true` shows the start page. `false` shows today's introduction page unchanged. Unknown and a session problem show the introduction page with only "Explore The API Docs", as today.
- **Title and heading:** the document title stays "Home · Grimoire". The start page's `h1` is "Home", with `id="home-title"` and `tabindex="-1"`, under the eyebrow "Grimoire" and above the lede "Your collection and decks at a glance."
- **Order:** header with the two actions; a status line; the Collection section; the Recent Decks section.
- **Actions:** "Add Cards" is a link with `.button` (the one filled action) to `{ name: 'catalog', query: { acquisition_context: 'single_card' } }` (Open Question 4). "New Deck" is a link with `.button.button-secondary` to `{ name: 'deck-new' }`. Both show in every state of the two sections.
- **Collection section:** `h2` "Collection". Three stat tiles with Title Case labels: Total Copies (`total_copies`), Unique Cards (`unique_cards`), and Collection Value (`total_value_usd_display`, or a dash when `null`). A `.text-link` "Open Collection" to `{ name: 'collection' }`.
- **Recent Decks section:** `h2` "Recent Decks". A list of the first `recentDeckCount` (`5`) decks of the deck list read, in the order served. Each row is the deck's name as a link to `{ name: 'deck', params: { id } }`, with "{Format} · Updated {date}" beneath, formatted as the deck list formats it. A `.text-link` "All Decks" to `{ name: 'decks' }`.
- **Loading:** one `role="status"` line under the header says "Loading your collection and decks…" while either read is pending and has no data. Each section shows nothing but its heading until its read settles. A cached answer shows at once.
- **Empty:** a collection with `total_copies` of zero shows, in place of the tiles, an `h3` "No Cards Yet" and "Your collection is empty. Add cards from the catalog, or import a ManaBox export.", with a `.text-link` "Import Cards" to `{ name: 'collection-import' }`. An owner with no decks sees an `h3` "No Decks Yet" and "Create a deck to start building from the catalog, or paste a deck list when you create it." Neither empty state repeats a button.
- **Problem:** a section whose read failed shows an `h3` ("Collection Totals Not Loaded" or "Recent Decks Not Loaded"), the sentence "This is usually temporary.", a secondary "Retry" button, and a `.text-link` to the full page ("Open Collection" or "All Decks"), where the complete problem panel lives. The status line says which section failed. A retry that brings the section back moves focus to the section's `h2` when the button held focus.
- **Reads:** `useQuery` with `collectionListQuery(owner, 'name_identity')` and `deckListQuery(owner)`, each enabled only when the owner is known, exactly as `CollectionListView.vue` and `DeckListView.vue` call them. Nothing else is fetched.
- **Focus:** Home moves focus only after a retry. A path change focuses the `h1` as on every route.
- **No product event** is sent from Home (Assumptions).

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

The reading order on a phone is brand, primary links, Account, then the page, although the bar is drawn at the bottom. A keyboard or screen reader user reaches the links first, before the content, which is the conventional place for site navigation.

### 5. The Bar's Height Is Measured, As The Header's Is

A fixed bar's height depends on the reader's font size, on label wrapping, and on the safe-area inset. The shell measures it into `--bottom-bar-block-size`, and the page padding, the scroll padding, and the notice stack read that one property. The property exists only while the bar is fixed, so a zero fallback gives every other layout its present values with no second media query.

- *A fixed height token alone* is wrong the moment a label wraps or an inset applies.
- *A class on `.app-shell` that says the bar is showing* would need script to know the breakpoint, or a `:has()` rule per consumer.

### 6. The Notice Stack Sits Above The Bar

The stack's `bottom` becomes the larger of the safe-area inset and the bar's measured height. Raising the bar's layer instead would let a notice cover the bar, and a failure notice stays until dismissed.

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

`src/frontend/src/app/shellTesting.ts`, for Vitest suites that render `AppShell`:

```ts
/** Presses Account if the menu is closed, and returns the Account navigation element. */
export function openAccountMenu(): Promise<HTMLElement>
/** Opens the menu and presses Sign Out. */
export function pressSignOut(): Promise<void>
/** Resolves once the Account button is in the document. */
export function findSignedIn(): Promise<HTMLElement>
```

`src/frontend/e2e/support/fixtures.ts` gains `primaryNavigation(page)`, `accountMenu(page)` (the navigation named Account), `openAccountMenu(page)`, `expectSignedIn(page)` (the Account button is visible), `expectSignedOut(page)` (no Account button), and `signOut(page)`.

### Group 3 Consumes And Produces

Consumes the `nav` markup of group 2. Produces `--bottom-bar-height` (foundations block), and `--bottom-bar-block-size` on the root element while the bar is fixed. `NoticeStack.vue` reads the second. Nothing else reads either.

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

`features/decks/queries.ts`, `features/collection/queries.ts`, and `features/decks/presentation.ts` import these and re-export them under their present names. The home feature gains `SignedInHome.vue` and `SignedOutHome.vue`; `HomeView.vue` chooses between them. Consumes the "Add Cards" and "New Deck" route targets, which exist.

### Tests That Change Because Controls Move

| Why | Files |
| --- | --- |
| "Sign Out" is now in the closed menu (presence becomes `expectSignedIn` or `findSignedIn`; a press becomes `signOut` or `pressSignOut`) | Browser: `e2e/support/fixtures.ts`, `accounts.e2e.ts`, `admin.e2e.ts`, `authorize-continue.e2e.ts`, `collection-journeys.e2e.ts`, `documentation-client.e2e.ts`, `external-approval.e2e.ts`, `playtest-journeys.e2e.ts`, `theme.e2e.ts`. Unit: `app/session.test.ts`, `app/identities.test.ts`, `app/antiforgeryRotation.test.ts`, `app/home.test.ts` |
| Admin, Glossary, Settings, or Rules Support was found in Primary Navigation | Browser: `admin.e2e.ts`, `admin-analytics.e2e.ts`, `glossary.e2e.ts`, `rules-support.e2e.ts`, `accessibility-matrix.e2e.ts` (line 900). Unit: `app/admin.test.ts`, `app/glossary.test.ts`, `app/rulesSupport.test.ts`, `app/settings.test.ts`, `features/admin/adminAnalytics.test.ts` |
| A signed-out page has no navigation landmark and no API Docs link in it | `e2e/shell.e2e.ts`, `app/home.test.ts`, `app/glossary.test.ts`, `app/rulesSupport.test.ts` |
| The theme control is in the menu when signed in | `e2e/theme.e2e.ts`, `app/home.test.ts` |
| The signed-in Home has a new heading and no "Open The Catalog" link | Browser: `accounts.e2e.ts`, `admin.e2e.ts`, `accessibility-matrix.e2e.ts` (the signed-in home row and the administrator denial row). Unit: `app/admin.test.ts`, `app/catalog.test.ts`, `app/home.test.ts` |
| Engine Coverage text | `e2e/rules-support.e2e.ts`, `e2e/accessibility-matrix.e2e.ts`, `app/rulesSupport.test.ts`, `features/catalog/rules-support/presentation.test.ts` |

`collection-journeys.e2e.ts` (the Collection link), `analytics-dashboard.e2e.ts`, and `app/analytics.test.ts` find primary links that stay where they are; they change only if a helper they share does. The lists come from a search of the tree at `3666a3f5`; each group repeats the search before it finishes.

## Review Focus

- **Absence is tested with the menu open.** An assertion that Admin, Engine Coverage, or any menu item is not shown opens the menu first. A closed menu hides every item, so the same assertion against a closed menu passes for the wrong reason. This applies to the administrator and analytics requirements' existing scenarios.
- **Signed-in checks do not weaken.** `expectSignedIn` replaces "Sign Out is visible". The Account button renders only from an authenticated session status, the same condition as the old button.
- **One landmark per name.** At 390 and 1440 pixels there is one navigation named "Primary Navigation" and one named "Account"; signed out there is none.
- **Nothing hides behind the bar.** At 390 pixels: the footer ends above the bar; the last focusable control of a long page, focused by keyboard, is fully visible; a notice sits above the bar and its Dismiss can be pressed; the bar's links can be pressed while a notice shows.
- **Focus never drops to the body.** After Escape, after an outside press, after a menu link is followed, after Sign Out, and after a Home retry.
- **The menu closes.** On a path change, on a query-only change, and when focus leaves by Tab or Shift+Tab.
- **Home adds no request.** Home sends exactly `GET /app-api/collection/cards` and `GET /app-api/decks`, and none when signed out or while the session is unknown. Opening Collection or Decks afterwards sends neither again while fresh.
- **One filled action on Home**, in the loaded, empty, and problem states.
- **The rename is complete and bounded.** `grep -rn "Rules Support\|Rules: " src/frontend/src src/frontend/e2e` returns only code comments, test names, and the manifest sentences. No route name, path, id, or API field changed.
- **A feature can still be added without a shell edit.** The collector tests add a manifest with a `menu` entry and a `primary` entry and see both placed.
- **The moved query keys are byte-identical.** `deckQueryKeys` and `collectionQueryKeys` produce the same arrays as before the move.

## Risks / Trade-offs

- [Recent decks are ordered by metadata changes, not card changes] → Open Question 1. The plan shows the order the deck list already uses and labels the date "Updated", as the deck list does, and the guide records the gap.
- [Home downloads the whole collection list to show three numbers] → Open Question 5. The read is the one the Collection page makes and stays cached for it; Home's sections load independently, so the actions and the decks do not wait on it. Group 5 records the response size and time against the browser tests' seeded collection.
- [A closed menu makes absence assertions pass for the wrong reason] → the helpers open the menu; Review Focus names it; group 2's evidence lists every absence assertion it touched.
- [About twenty-five test files change] → the shared helpers land first in group 2; the table above lists the files; each group runs the suites it touched.
- [The bar covers content or a control] → measured height drives the page padding, the scroll padding, and the notice stack; browser checks assert each at 390 pixels.
- [The fixed bar and a virtual keyboard] → the keyboard overlays the layout viewport on current iOS and Android browsers, so the bar stays behind it. This cannot be asserted in Playwright's emulation; group 3 records a manual check on one phone, and if the bar rides above the keyboard on a supported browser, the fallback is hiding the bar while a text entry control has focus.
- [The reading order on a phone puts the bar's links before the content although they are drawn below it] → the skip link still jumps to `main`; the order matches the wider layout, so the experience is the same at every width.
- [Theme changes take an extra press when signed in] → Open Question 3.
- [The code says "rules support" and the screen says "Engine Coverage"] → Decision 7; the requirement and one comment state the mapping.
- [The initial JavaScript grows by the menu component and Home's two sections] → no dependency is added; `pnpm run frontend:check` holds the 256,000 byte budget, and groups 2 and 5 record the figure.
- [A signed-in user sees the introduction page for a moment on a cold load of `/`, before the session status arrives] → this is today's behaviour for the buttons; the heading now changes too. The status arrives from the shell's first request. Showing an empty page instead would trade one flash for another.
- [Home's cached totals are stale after an add] → the collection's mutations already invalidate `collectionQueryKeys.all(owner)`, and deck creates, deletes, and metadata edits invalidate the deck list (`useStoreWorkspace().invalidateList`); Home uses those keys, so it refetches as the lists do.
- [Five menu items is a short list for a menu] → the owner chose one menu (Decision 1 of 12/6/2026); it also gives Sign Out and the theme control a home off the phone header.
- [`docs/architecture.md` is shared with a `building` change] → this change edits single sentences in the Browser App bullets; the branch merges `main` before each documentation commit.

## Open Questions For Owner

The plan is written with the recommended answer to each. Each question says what changes if the owner answers differently.

1. **What should "most recently changed decks" mean, given what the server records?** A deck's `updatedAt` moves only when its name, format, or notes change. Editing its cards does not move it, so the deck worked on yesterday can sit below one renamed last month.
   - (a) Show the deck list's existing order and call the section "Recent Decks", with the same "Updated {date}" the deck list shows. Frontend-only. The guide records that card edits do not reorder it, and the Deck Builder Loop change takes the backend fix. **Recommended**, because the fix changes a timestamp that the playtest deck fingerprint hashes and that two specs describe, which deserves its own review.
   - (b) Make every committed card, commander, and import change move `decks.updated_at`, in this change. This adds a backend group: `DeckConstructionService` and its store, MODIFIED requirements in `deck-management-and-import`, a check of the `commander-playtesting` fingerprint text, and integration tests. The change is no longer frontend-only.
   - (c) Leave recent decks out of Home until (b) is built elsewhere.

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

### Assumptions

- The foundations check accepts `var(--bottom-bar-block-size, 0)` in a padding value, because zero is an allowed literal. If it rejects a zero fallback, the padding rule moves under a `.has-bottom-bar` class the shell sets while the bar is fixed.
- `bottom` and `max-height` are layout properties that the foundations check does not govern, as `NoticeStack.vue`'s present values suggest.
- On current iOS Safari and Android Chrome the virtual keyboard overlays the layout viewport and does not resize it, so an element fixed to the bottom stays under the keyboard. This comes from the browsers' documented behaviour, not from a test in this repository.
- `index.html` sets no `viewport-fit=cover`, so `env(safe-area-inset-bottom)` is zero in a browser tab and the padding matters only where the page is shown edge to edge. This change does not alter the viewport meta.
- How a list view treats an `unauthenticated` answer was not traced. Home's sections treat it as any other problem; the full problem panels, with their sign-in links, are one link away. The implementer checks what `DeckProblem.vue` and `CollectionProblem.vue` do and reports a difference that matters.
- The product instrumentation requirement names the collection index's add tiles, not Home. Home's "Add Cards" link sends no `collection_add_context_selected` event, so an add started from Home is not counted as a tile choice. Sending one would need a new surface value on the server.
- The browser tests' seeded users include one with cards and decks and one with neither, or the existing helpers in `e2e/support/collection.ts` and `e2e/support/decks.ts` can make them.
- Review tiers follow the owner's working convention: T1 for copy and documentation, T2 for shell and navigation behaviour.

## Review Record

| Stage | Round | Reviewer | Material Findings | Changes |
| --- | --- | --- | --- | --- |
