## Why

Every outcome message in the browser application goes to one visually hidden live region. `announce()` in `src/frontend/src/shared/announcer.ts` feeds a `visually-hidden` element in `src/frontend/src/app/AppShell.vue`, so a screen reader hears "Deleted 1 copy of Wastes." and a sighted reader sees nothing. A product review on 2026-12-05 found the same gap on every flow that ends in a redirect: saving a card, saving an import, creating a deck, signing out, and being turned away from `/admin` or `/analytics` all move the page without a visible word about why.

A read of the code at `main` commit `dfc76114` found 75 `announce(` call sites outside tests. Thirty-three of them carry an outcome or a failure that has no visible home. The design system guide lists this under Known Gaps, Feedback And Safety.

This is the first of six product changes the owner approved on 2026-12-05 (design, Later Changes).

**Status: drafted 2026-12-05; plan review closed after three rounds and the owner approved the plan on 2026-12-05; built, merged to `main`, and archived on 2026-12-06.**

## What Changes

- **A visible notice stack in the shell.** A new `notify()` in `src/frontend/src/shared/notices.ts` shows a notice in a stack the shell renders outside the routed view, so a notice raised before a redirect is still on screen after it. Each notice is also spoken once, through the existing live region.
- **Outcomes and failures become visible; progress stays spoken only.** The 33 call sites the design classifies as an outcome or a failure with no on-page home move from `announce()` to `notify()`. The 13 progress messages and the 29 messages that already have a visible home on the page keep `announce()` and gain no notice (design, Call Site Classification).
- **Notice behaviour.** Two tones (success and failure). Bottom-right on a wide screen and bottom-centre below 48rem. A success dismisses itself after five seconds and waits while the pointer or keyboard focus is on the stack; a failure, and a notice with Undo, stays until dismissed. At most three timed notices show at once, and the cap never removes one that stays. Every notice has a Dismiss button.
- **Two link actions.** Adding a print from the catalog offers View In Collection, and creating a card by hand offers View Card. Both open that card's collection page.
- **Undo for two deck actions.** Removing a card from a deck and changing a card's copies each offer Undo for the last change, using API calls the app already has. No other action gains Undo (design, Undo).
- **One new message.** Signing in from an emailed link says "You are signed in.", which nothing says today. It shows when the sign-in returns to a page inside the app.
- **One new foundation token**, `--layer-notice`, in `src/frontend/src/app/styles.css` and the guide.
- **The guide is updated**: a new Action Notices component section, the announcements rule, the layers table, the motion count, and the Feedback And Safety gap.

No API, route, schema, or dependency changes. Existing message text is kept, apart from a full stop added to two collection messages.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `frontend-design-system`: gains the action notice component rules (placement, tones, timing, dismissal, and how a notice reaches assistive technology).
- `vue-frontend-application`: gains the rule that outcomes and failures are visible, the two link actions, and Undo for the two deck actions.

No existing requirement is modified. The requirements that say an outcome "MUST be announced" stay true, because `notify()` still speaks each message through the live region.

## Impact

- **Files:** two new modules and their tests (`src/frontend/src/shared/notices.ts`, `src/frontend/src/app/NoticeStack.vue`); `AppShell.vue`, `styles.css`, `src/frontend/src/shared/session.ts`; a Vitest setup file and its line in `src/frontend/vite.config.ts`; 13 feature components and `src/frontend/src/features/decks/queries.ts`; the unit and browser tests that assert these messages; `docs/design/design-system.md` (`write-set.json`).
- **Visible changes:** notices appear where the app was silent. Nothing else on a page moves.
- **Coordination:** no path overlaps the `building` change `track-and-shorten-validation` (CI workflow, `scripts/ci/**`, `docs/architecture.md`, `package.json`) or the `planned` change `clone-migrated-test-databases` (integration test files and `docs/development/development.md`). This change edits none of those.
- **Not in scope:** Undo for deleting a collection entry or a deck, for commander changes, and for an import; removing any confirmation dialog; a leave-page guard; rewording existing messages; merging the inline `.notice` patterns (design, Non-Goals and Later Changes).
- **Open questions:** five questions wait on the owner, among them how Undo stays reachable without a pointer, whether two tones are enough, and whether three notices keep their operator wording (design, Open Questions For The Owner). The plan is written with the recommended answer to each and says what changes if the owner answers differently.
