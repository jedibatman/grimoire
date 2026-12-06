## Why

The header gives a signed-in administrator ten links in one flat row: Home, Catalog, Rules Support, Glossary, Collection, Decks, Analytics, Admin, API Docs, and Settings, with the theme control and Sign Out beside them. The links come from the feature manifests in `src/frontend/src/features/*/index.ts`, and `src/frontend/src/app/AppShell.vue` renders them in one `nav`. At 390 pixels the row wraps onto several lines, which the design system guide lists as a gap ("There is no phone menu").

Home tells a signed-in user nothing. `src/frontend/src/features/home/HomeView.vue` is a tagline with two buttons, and the guide lists that too ("The signed-in home is the same page as the signed-out one; only its buttons differ").

"Rules Support" is a misleading name. The pages report what the playtest engine can play, not what the game's rules say, and a "Rules: Not supported" badge on a card reads as a statement about the card.

This is the second of the six product changes the owner approved on 12/5/2026. The owner made four decisions for it on 12/6/2026 (design, Owner Decisions).

**Status: drafted 12/6/2026 and revised after plan review round 1 the same day. Owner approval is pending. Six questions and six smaller defaults wait on the owner (design, Open Questions For Owner and Defaults For Owner To Confirm).**

## What Changes

- **Four primary links.** A signed-in user sees Collection, Decks, Catalog, and Analytics, in that order, with Analytics only for a user with the analytics capability. The brand links home and the "Home" link goes away. A signed-out visitor sees the brand, the theme control, and Sign In, and no links.
- **One account menu.** An "Account" button in the header opens a list holding Glossary, Engine Coverage, API Docs, Admin (administrators only), Settings, the theme control, and Sign Out. It is a button that shows and hides a list of links, closed by Escape, an outside press, focus leaving it, or a route change.
- **A bottom bar on a phone.** At and below 34rem the same primary links are laid out as a bar fixed to the bottom of the screen. The account menu stays at the top right, in a one-row header that now stays on screen for a signed-in user. The page, a focused control, and the notice stack all stay clear of the bar.
- **A current mark on child pages.** A primary link is marked on the pages under it (a deck workspace under Decks), which the guide lists as a gap today.
- **A working signed-in Home.** Home shows the collection's totals, up to five of the owner's decks that each link to their workspace, and two actions: Add Cards and New Deck. A signed-out visitor keeps today's page.
- **"Rules Support" becomes "Engine Coverage"** in every label, heading, title, badge, and message. Route names, paths, element ids, file names, API fields, and spec capability names keep `rules-support` (design, Decision 7).
- **Feature manifests declare placement.** A navigation entry says `primary` or `menu`. The shell's API Docs link becomes an ordered item of the menu list, which replaces the fixed order-70 split in `src/frontend/src/app/features.ts`.
- **One new foundation token**, `--bottom-bar-height`, in `src/frontend/src/app/styles.css` and the guide.
- **The guide gains a Navigation section**, and the current-state documents that name the header's links or the Rules Support pages are corrected.

No API, schema, or dependency changes. No route path changes. The change is frontend-only as planned; Open Questions 1 and 5 say what backend work a different answer would add.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `vue-frontend-application`: gains the navigation, account menu, phone bar, and signed-in Home requirements; "Rules Support Experience" takes the visible name Engine Coverage and moves its link to the account menu; "Feature-Owned Frontend Registration" gains placement and section and drops the `always` visibility and the fixed API documentation position.
- `frontend-design-system`: gains the bottom bar's layout rules; "Action Notice Placement And Look" says the stack sits above the bar.

Four other requirements of `vue-frontend-application` say the header shows a link (Admin, Decks, Analytics, Glossary). They stay true and are not modified: the new navigation requirement says each such link is a primary link or an account menu item (design, Decision 9).

## Impact

- **Files:** the shell (`AppShell.vue`, a new `AccountMenu.vue`, `styles.css`, `NoticeStack.vue`), the manifest type and collector, the feature entrypoints, the home feature, two small shared modules that let Home reuse the lists' query keys and labels, a small module for the bar's measured height, six engine coverage source files, the unit and browser tests that reach pages through the header, and six documents (`write-set.json`).
- **Tests:** every test that finds Sign Out, Settings, Admin, Glossary, or Rules Support in the header changes, because those controls move into a closed menu. The design lists them file by file.
- **Visible changes:** the header, the phone layout, the signed-in Home, and the Engine Coverage name. No page other than Home and the engine coverage pages changes its content.
- **Coordination:** `docs/architecture.md` is also shared by the `building` change `track-and-shorten-validation`, and `docs/development/development.md` by the `planned` change `clone-migrated-test-databases`. This change edits a few sentences in each and owns neither. It touches no backend, CI, or integration test file.
- **Not in scope:** icons in the bar, a search box in the header, a leave-page guard, a notice after a provider sign-in, deck card counts on Home, and any change to what the collection, deck, catalog, or analytics pages show (design, Non-Goals).
