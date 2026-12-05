Status: built, reviewed, merged to `main`, and archived on 2026-12-05. Uploading `main` and retiring the branches wait on the owner.

Rules for every group:
- The exact tokens, governed properties, snap table, and defect fixes are in the design's Global Constraints. An implementer who meets a value the snap table does not cover, or a snap over two pixels, stops and reports it.
- Edits to `.vue` files stay inside `<style>` blocks. No template, script, copy, route, or dependency changes.
- Never touch the `grimoire-app` Compose project. One validate-profile stack command at a time.
- Before each commit, run `pnpm check:naming`. Commit the group's code, evidence, and ticked tasks together, unsigned.
- Every part branch is cut from and merges into the build branch `change/formalize-ui-design/a`; only the build branch merges to `main` (design Decision 6).
- Each group has an independent review before the next starts (groups 3 to 5 are reviewed as they finish).

Review tier for every group: T1.

## 1. Plan Approval (Orchestrator)

- [x] 1.1 Run `pnpm exec openspec validate formalize-ui-design --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, and `git diff --check`
- [x] 1.2 Complete independent plan review until no material feedback remains, recorded in the design's Plan Review Evidence
- [x] 1.3 The Repository Owner approves the plan; record the date and any choice the owner made. Approved 2026-12-05 (owner's words: "I approve"), accepting all four recommendations: base line height and 44 pixel controls deferred to Shared Components; the three Listed Larger Moves; one filled action per view as a convention in record 0008; invalid controls keep their border on hover
- [x] 1.4 Land the proposal on `main`, set `write-set.json` to `building`, and claim the files with `pnpm change:claim formalize-ui-design`. Claimed on `main` after the proposal merge

## 2. Tokens, Checks, And The Global Styles

Built on the build branch `change/formalize-ui-design/a`. Produces the interfaces in the design under "Group 2 Produces".

- [x] 2.1 Add `src/frontend/src/app/styleSources.ts` and `styleSources.test.ts`: the tokenizer cases cover comments, nested functions, `@media` blocks, multi-value shorthands, and a file with two `<style>` blocks; an input it cannot parse throws
- [x] 2.2 Add `src/frontend/src/app/foundations.test.ts`, failing first: governed-property literals, width breakpoints, and font family tokens against `systemFonts` and the styles' `@font-face` rules, with a rejected example of each case the design's Review Focus lists; the allowed lists exported from `styleSources.ts`; the temporary `pending` list holds the nine feature directories, and `FOUNDATIONS_SCOPE` checks exactly the directories it names
- [x] 2.3 Add the `/* foundations */` block to `src/frontend/src/app/styles.css` with every token in the design's table; move the three layout tokens into it and rename `--radius` to `--radius-lg` everywhere it is read
- [x] 2.4 Convert `styles.css`, `src/frontend/src/app/*.vue`, and `src/frontend/src/shared/**` to tokens and range-syntax breakpoints per the snap table
- [x] 2.5 Apply the defect fixes in `styles.css`: the widened entry-control rule with the hover rule that excludes invalid controls, the choice-control tint, and `--font-sans` without `Inter`
- [x] 2.6 Update `src/frontend/src/app/palette.test.ts`: derive the allowed tokens (design Decision 2) and delete `layoutTokens`; widen both token regexes to `[a-z0-9-]`; pin the `ThemeControl.vue` focus ring by its tokens; add the contrast pairs
- [x] 2.7 Evidence: `pnpm --filter @grimoire/frontend exec vitest run src/app` passes; `pnpm run frontend:check` passes; record both in the design

## 3. Convert Catalog And Glossary

Branch `change/formalize-ui-design/b`, cut from the build branch after group 2. Files: `src/frontend/src/features/catalog/**` and `src/frontend/src/features/glossary/**`.

- [x] 3.1 Convert every style block to tokens and range-syntax breakpoints per the snap table; apply the three Listed Larger Moves
- [x] 3.2 Evidence: the scoped run (design, "Groups 3 To 5 Consume") passes for these two directories; `pnpm run frontend:check` passes; list every reported snap

## 4. Convert Collection And Decks

Branch `change/formalize-ui-design/c`, cut from the build branch after group 2. Files: `src/frontend/src/features/collection/**` and `src/frontend/src/features/decks/**`.

- [x] 4.1 Convert every style block per the snap table; remove the local entry-control copies, with their hover and invalid rules, in `CollectionCardForm.vue`, `DeckFormView.vue`, `DeckSearchPanel.vue`, and `DeckImportPanel.vue`, keeping `font-family: var(--font-mono)` on the deck list box and all width, resize, and layout declarations
- [x] 4.2 Evidence: as 3.2, for these two directories

## 5. Convert Accounts, Admin, Analytics, Home, And Playtest

Branch `change/formalize-ui-design/d`, cut from the build branch after group 2. Files: those five directories under `src/frontend/src/features/`.

- [x] 5.1 Convert every style block per the snap table; remove the local entry-control copies, with their hover and invalid rules, in `AdminConsoleView.vue` and `PlaytestActions.vue`
- [x] 5.2 Evidence: as 3.2, for these five directories

## 6. Close The Conversion

Built on the build branch after groups 3 to 5 and 7 merge into it.

- [x] 6.1 Delete the `pending` list and every trace of `FOUNDATIONS_SCOPE` from `foundations.test.ts`; the test passes over the whole frontend
- [x] 6.2 Add `expectControlBaseline(page)` to `src/frontend/e2e/support/fixtures.ts` and call it from `expectAxeClean`, so no test file changes: every visible text entry control and select has a computed font size of at least 16 pixels; every visible checkbox and radio has a computed `accent-color` other than `auto`; after the accessibility analysis, every visible entry control marked invalid that is the top element at its centre point has, while hovered, a border colour equal to the resolved `--danger`. Record which existing accessibility-checked states show an invalid control and a choice control; if none shows an invalid control, stop and report
- [x] 6.3 Evidence: `pnpm run frontend:check` passes; the Playwright suite passes in the disposable stack

## 7. Guide, Decision Record, And Indexes

Branch `change/formalize-ui-design/e`, cut from the build branch after group 2; may run beside groups 3 to 5.

- [x] 7.1 Write `docs/design/design-system.md` with the sections the spec names (principles, visual direction, foundations, layout, component conventions, interaction rules, voice and copy, Known Gaps), the token tables in the form the design's "Group 7 Produces" gives, the allowed literals and system fonts as `styleSources.ts` exports them. Each convention it says the app follows is true in the code (the reviewer checks each); Known Gaps state present-tense absences and name no later change. Paths in the guide are repository-relative and exist
- [x] 7.2 Add `src/frontend/src/app/designSystemGuide.test.ts`: token parity both ways, and the guide's Allowed Literals and System Fonts tables against `allowedLiterals` and `systemFonts`; read the guide with `node:fs`
- [x] 7.3 Add `docs/decisions/0007-frontend-design-system.md` and `docs/decisions/0008-interface-copy-conventions.md` (design Decision 9; 0007 links record 0003) and their rows in `docs/decisions/decision-index.md`
- [x] 7.4 List the guide in `docs/README.md` (updating its count of guides) and the README's documentation authority map; add the design rule to `AGENTS.md` (follow the guide; governed values come from tokens; a new token is added to the foundations block and the guide together)
- [x] 7.5 Evidence: `pnpm run check:docs`, `pnpm run check:openspec`, and the guide test pass

## 8. Evidence, Review, And Integration

- [x] 8.1 Capture the 23 audited screens at 390 and 1440 pixels in both colour schemes from the build branch in the disposable stack, as the baseline was (design Decision 5), and compare each pair by eye with a pixel difference as an aid; record in the design every screen with a difference that the snap table, Listed Larger Moves, and defect fixes do not explain. The capture script is temporary and is never committed
- [x] 8.2 Merge `main` into the build branch, then run `pnpm validate`, `pnpm check:naming`, and `pnpm check:write-set`; record the results
- [x] 8.3 Independent whole-change review (tier T1, one fresh reviewer, the design's Review Focus) until no material findings remain; record it under Implementation Review
- [x] 8.4 Merge the build branch into `main` with `--no-ff`. Archive the change on `main` with its spec; write the main spec's Purpose and add the `Related` spec link to records 0007 and 0008; then run `pnpm exec openspec validate --all --strict`, `pnpm run check:openspec`, and `pnpm run check:docs`; link the main spec from the guide's opening
- [x] 8.5 Ask the owner before any upload of `main` to GitHub or any retirement of the change's branches

## Acceptance

- `pnpm validate` passes on the build branch with `main` merged in, before the one merge to `main`.
- `foundations.test.ts` has no pending list and passes; `designSystemGuide.test.ts` and `palette.test.ts` pass.
- The screenshot comparison shows no difference the snap table, Listed Larger Moves, and defect fixes do not explain.
- `pnpm check:naming`, `pnpm check:write-set`, `pnpm run check:docs`, and `pnpm run check:openspec` pass.
