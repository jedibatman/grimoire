Status: drafted 12/8/2026; plan review closed after six rounds on 12/8/2026 with no further material findings (design, Review Record); owner approved the plan and all defaults as recommended on 12/8/2026 (design, Plan Approval). Waiting for change 3 to archive before claiming. The owner made the seven product decisions on 12/8/2026 (design, Owner Decisions). Builds after "Collection Lookup And Quick Add" merges (design, Decision 1).

Rules for every group:
- Every route, header, code, sentence, and string is in the design's Global Constraints. An implementer who finds the code differs from the design's Context, or needs a string the tables do not list, stops and reports it.
- Write the failing test first in every task that names one.
- Backend paths are under `src/backend/Grimoire.Server/`, backend test paths under `tests/Grimoire.Server.IntegrationTests/`, and frontend paths under `src/frontend/`, unless they start with `docs/`.
- No new dependency and no schema change. Styles use foundation tokens and the allowed literals only.
- Do not edit `Decks/Banlists/DeckCommanderBanlistReaderTests.cs` (owned by another change). Keep these shared helpers' signatures stable: `DeckTransportTestHost.Create()` and `DeckRequests.Seed` (used by `ResponseCompressionTests.cs`); `DeckRequests.RawJson`, `Json`, `ValidationAsync`, `Messages`, and `ChunkedContent` (used by `PlaytestHttpAuthorizationTests.cs`); the `Decks/Construction/DeckServicesTestHost.cs` members `CreateAsync(fixture, …)`, `NewUserAsync`, `CreateDeckAsync`, `PutEntryAsync`, `DesignateAsync`, `Services`, and `Fixture` (used by `Playtesting/Readiness/PlaytestReadinessTestHost.cs`); and the `e2e/support/decks.ts` helpers (used by `accessibility-matrix.e2e.ts`, `home.e2e.ts`, `shell.e2e.ts`, `playtest-journeys.e2e.ts`, and `support/playtest.ts`).
- Never touch the `grimoire-app` Compose project. Run one validate-profile stack command at a time.
- Before each commit, run `pnpm check:naming`. Commit the group's code, evidence, and ticked tasks together, unsigned.
- Groups 2 to 9 are built in order on `change/deck-builder-loop/a`. Each group gets an independent review at its tier before the next starts.
- Every group leaves the app valid: `pnpm run frontend:check` and the backend build pass at the end of each group.

Review tiers: group 2 T2; group 3 T2; group 4 T1; group 5 T1; group 6 T1; group 7 T2; group 8 T1; group 9 T0; group 10 (whole change) T2.

## 1. Plan Approval (Orchestrator)

- [x] 1.1 Run `pnpm exec openspec validate deck-builder-loop --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, and `git diff --check`
- [x] 1.2 Run independent plan review until no material feedback remains, recorded in the design's Review Record. The reviewer checks:
  - the design's Context against the code;
  - the MODIFIED requirements against the main spec text, and "Deck Card Undo" against change 3's delta;
  - the seams against change 3's design;
  - the write set against a fresh search for every file the tasks name.
- [x] 1.3 The Repository Owner approves the plan and confirms or changes Defaults D1–D13. Record the date and each answer in the design.
- [ ] 1.4 After change 3 archives, re-read its archived seams and "Deck Card Undo", and revise this change if either moved (design, Decision 1). Then set `write-set.json` to `building` and claim with `pnpm change:claim deck-builder-loop`.

## 2. Backend Add Copies And Version Precondition

Review tier: T2 (a new route, and concurrency). Produces the design's "Group 2 Produces".

- [ ] 2.1 Add the add-copies route, failing first:
  - **Tests:** `Decks/Construction/DeckConstructionServiceTests.cs` (service) and `Decks/Http/DeckTransportContractTests.cs` / `DeckTransportOutcomeTests.cs` (transport).
  - **Code:**
    - `Internal/Http/DeckEndpoints.cs`: the route, with antiforgery as the other unsafe routes.
    - `Internal/Http/DeckRequestBodies.cs`: the body.
    - `Internal/Construction/DeckConstructionService.cs` and `DeckConstructionServices.cs`: `AddEntryCopiesAsync`, through `RunAsync`, reusing `PutEntryAsync`'s validation and catalog locks.
    - `Internal/Construction/DeckConstructionStore.cs`: an add-or-insert write.
  - **Cases:** every "Add Copies To A Deck Entry" scenario, including the `quantity` bounds 0, 1, 100, and 101, a resulting quantity overflow, a print of another Oracle card (`400` `catalogPrintId`), and the commander card (`400`).
- [ ] 2.2 Add the concurrency case "Two adds race" to `Decks/Concurrency/DeckConstructionConcurrencyTests.cs`, against PostgreSQL.
- [ ] 2.3 Build each mutation's answer from its own content (design, Decision 4), failing first in `Decks/Concurrency/DeckConstructionConcurrencyTests.cs`:
  - **Code:** each manual body in `DeckConstructionService.cs` re-reads `(deck, content)` after its write, before commit, and returns it through `ManualAnswer`; `IDeckWorkspaceReader` and `DeckWorkspaceReader.cs` gain `BuildAsync(deck, content)` (and `InMemoryDeckServices` in `Decks/Http/DeckTransportDoubles.cs` implements it), and the interface's Answers doc comment is updated; `RunAsync` builds the answer with it, and falls back to `ReadAsync` when the answer carries no content (create, metadata update, the no-op metadata path). `GET` still uses `ReadAsync`.
  - **Cases:** "A change lands between a mutation's commit and its answer" (wrap `IDeckWorkspaceReader` in a test-owned one-shot gate decorator, opt-in through the host's `afterProduction` parameter so `DeckServicesContainerTests.cs` still sees the concrete reader, that blocks before both `ReadAsync` and `BuildAsync`, with no new production fault point; the test fails on today's code, whose post-commit read sees the second add, commit an add from a second connection, and assert the first answer's fingerprint is its own); every existing construction suite passes unchanged.
- [ ] 2.4 Add the version precondition, failing first:
  - **Code:**
    - `DeckVersionPrecondition`, parsed from `If-Match` in `DeckEndpoints.cs`, through new overloads `(…, DeckVersionPrecondition precondition, CancellationToken cancellationToken)` declared on `IDeckConstructionService` beside the five existing signatures; `DeckConstructionService` keeps the five old public methods forwarding `default`, so `Playtesting/Readiness/PlaytestDeckFreshnessPostgreSqlTests.cs` and the test host call sites compile unchanged. `Decks/Http/DeckTransportDoubles.cs` (`InMemoryDeckServices`) implements the overloads and `AddEntryCopiesAsync`.
    - One shared helper compares it right after each body's `ReadContentAsync` (so the deadlock retry repeats it); `DeckMutationRunner` is not changed.
    - `DeckConstructionOutcome.PreconditionFailed` mapped to `412` `deck-changed` in `DeckEndpoints.Answer`, with `DeckProblemTypes.Changed` and `DeckFailureText.ChangedTitle` in `DeckTransport.cs`.
    - An `ETag` on every workspace answer, import apply included.
  - **Cases:**
    - every "Deck Version Precondition" scenario, and "A conditional manual mutation waits behind another change" (in `DeckConstructionConcurrencyTests.cs`);
    - the answer order: transport-level shape `400`, deck `404`, `412`, item `404` and under-lock value `400` (an invalid `section` on `PUT` and a negative `quantity` on `PATCH` keep answering after the lock, as today);
    - `If-Match: *`; a weak tag, a list, and an unquoted value each answer `400` `ifMatch`;
    - no header behaves as before (the existing suites pass unchanged);
    - `PATCH /app-api/decks/{id}` ignores `If-Match`.
- [ ] 2.5 Diagnostics:
  - Add `1826` in `Infrastructure/Diagnostics/DiagnosticEvents.Decks.cs` (route: the `decks` constant), and `add_copies` to the `DeckEntryChanges` allowlist for `1823`. Extend `Diagnostics/DiagnosticEventRegistryTests.Decks.cs` first.
  - Assert `1826` in the transport test.
  - Add `1826` to `Decks/Http/DeckTransportRedactionTests.cs`.
- [ ] 2.6 Describe the route, the `412`, the `If-Match` parameter, and the `ETag` header in OpenAPI, and switch the two DELETE routes (remove entry, remove commander) from `ProducesUnsafeFailures(validation: false)` to describe the `ifMatch` validation `400`, and extend `OpenApi/Areas/DecksOpenApiExpectations.cs` first. Run `pnpm contract:regenerate` and confirm `grimoire-public.json` is unchanged.

## 3. Backend Deck Check

Review tier: T2 (data shape on a hot read). Produces the design's "Group 3 Produces".

- [ ] 3.1 Compute the Commander check in `DeckWorkspaceReader.BuildAsync` from the report's built cards through `Internal/Validation/DeckCatalogCardFactsMapping.cs` and the explicit-input `IDeckCommanderValidation` form, with one banlist read and one readiness read and no second catalog read (design, Decision 4). Record the query count in the Build Record.
- [ ] 3.2 Add `Decks/Validation/DeckConstructedValidatorTests.cs`, failing first, then `Internal/Validation/DeckConstructedValidator.cs`. Cases:
  - every "Constructed Deck Check" scenario;
  - each code's members and sentence from Global Constraints;
  - error order;
  - the seven-copy limit;
  - an entry with no catalog card skipped;
  - a legality-only check reporting only the three legality codes, including for commander designations through `DeckReportCalculator.LegalityStatus`;
  - five copies of a Vintage-restricted card, and four of a Timeless-restricted card, report only `restricted_over_limit`;
  - an Explorer deck runs only the size, sideboard, and copy checks, sets `cardLegalityChecked` false, and reports no legality code (D13);
  - commanders in a constructed deck ignored except in the facts;
  - Oracle-text exemptions matched without regard to case.
  Keep the format-to-kind map in the validator, and add the validator and its test file to `formatNames` in `scripts/naming/terms.json`.
- [ ] 3.3 Add the `check` member, failing first, in `Decks/Http/DeckTransportContractTests.cs` and a PostgreSQL workspace test in `Decks/Reporting/`:
  - **Code:** `Internal/Construction/DeckWorkspaceReader.cs`, `Internal/Http/DeckRepresentations.cs`, and the Commander mapping.
  - **Cases:**
    - every "Deck Check" scenario, and "See the Commander report in the workspace";
    - the check after a mutation reflects that mutation;
    - a Commander check equals the contract's default form for a fresh read;
    - `check` is null exactly when `report` is null.
- [ ] 3.4 Update the Commander Validation Contract's doc comment ("No transport exposes the report") to name the workspace check. Measure a Commander workspace read and the `entry-change` workload (`scripts/perf/decks/workloads.json`, 200 ms budget) before and after, and record both in the Build Record (design, Risks).
- [ ] 3.5 Extend `DecksOpenApiExpectations.cs` for `check`, then run `pnpm contract:regenerate`. Add `check` to the `DeckWorkspace` literals in `features/decks/testing/fixtures.ts`, `src/api/decks.test.ts`, and `src/api/problem.test.ts`, so `pnpm run frontend:check` passes at the end of the group.

## 4. Frontend Contracts

Review tier: T1.

- [ ] 4.1 In `src/api/decks.ts` and its tests, add `DeckMutationOptions`, `addDeckEntryCopies`, and `ifMatch` sent as the `If-Match` header on the manual mutation adapters, never spread into the transport options (design, Group 4 Produces). `src/api/outcome.ts` is not changed. In `src/api/problem.ts` and its tests, add `deck-changed`.

## 5. Workspace Layout, Deck Check Bar, And Steppers

Review tier: T1.

- [ ] 5.1 Add `features/decks/DeckCheckBar.vue` with tests in `features/decks/DeckWorkspaceView.test.ts`, failing first. Cases:
  - every "Deck Check Bar" scenario;
  - each headline and fact string, and the legality-only sentences;
  - the polite announcement fires on a status change only;
  - folding at or below `--breakpoint-narrow`;
  - no colour-only status;
  - `unsupported_card_capabilities` left out of the warning count and list (D11);
  - the Explorer headline and sentence (D13), and the legality-only count of banned plus not legal cards, folded at `--breakpoint-narrow`.
- [ ] 5.2 Re-lay out `DeckWorkspaceView.vue` per "Deck Builder Layout" and the design's Layout, failing first in `DeckWorkspaceView.test.ts`: the DOM order (bar, Add Cards, the canvas column with the commander slot above the canvas heading, then the three sections), the three `details` closed, "Jump To Cards" moving focus to the canvas heading, and Add Cards' bounded height with its results list scrolling. Split `DeckReportPanel.vue` so curve, colours, and legality sit in "Mana Curve And Colors".
- [ ] 5.3 Add a per-deck construction request queue in `features/decks/queries.ts` (`provideDeckWorkspace`): requests run one at a time in press order, each computed from the latest stored workspace when it starts (design, D7). The queue replaces the "Another change is still saving" refusals in `DeckCanvas.vue` and `DeckCommanderSlot.vue`; update the two non-Undo `DeckWorkspaceView.test.ts` refusal cases (they now assert both presses run in order); the Undo busy guard in `runUndo` and its two cases move with task 7.1. Route commander designation and removal (`DeckCommanderSlot.vue`) and import apply (`DeckImportPanel.vue`) through it, failing first with a case where a "−" pressed during an import apply runs after the apply's answer. Then add the "Inline Copy Steppers" in `DeckCanvas.vue` for every view mode, failing first, through that queue. "+" calls `addDeckEntryCopies` and "−" calls the existing `PATCH` or `DELETE`; each keeps its label and raises the existing copies-change or removal notice.

## 6. Add Cards Panel

Review tier: T1.

- [ ] 6.1 Rework `DeckSearchPanel.vue` into the Add Cards panel, failing first in `DeckWorkspaceView.test.ts`. Cases:
  - every "Add Cards Panel" scenario;
  - the 2-character and 250 ms rule, and at most 20 results;
  - stale answers are dropped;
  - "In deck" from the workspace, across every section;
  - presses on two results run one at a time in press order, and out-of-order server answers never show a stale deck ("Two presses run in order");
  - "Owned" from `getCollectionOwnedCounts` in one batched request per result page, and hidden when it fails;
  - the section control;
  - the menu actions;
  - focus kept on "+";
  - the catalog-unavailable state.

## 7. Undo With The Version Check

Review tier: T2 (concurrency rule on the client).

- [ ] 7.1 Move the Undo bookkeeping into `features/decks/deckUndo.ts`, shared by the canvas, Add Cards, and Add To Deck (design, Decision 7). Failing first, cases:
  - every "Deck Card Undo" scenario;
  - each reverse request sends `If-Match` with the fingerprint its change answered;
  - a `412` shows only the changed notice and refetches the workspace, or invalidates the deck's query keys on a catalog or collection page;
  - Undo of an add that created the entry (answered quantity equals requested) sends `DELETE`; otherwise `PATCH` to the answered quantity minus the added quantity;
  - the `knownFingerprint` watch still withdraws Undo on a refetch that shows another fingerprint;
  - the failure strings of the design's Notices table;
  - workspace Undo runs through the per-deck queue, replacing the busy guard in `runUndo` and the "keeps the canvas busy while Undo is saving" case, and an Undo queued behind another change whose notice is withdrawn or replaced before it starts is dropped with no request (this replaces the `DeckWorkspaceView.test.ts` case "refuses Undo while another change is saving, and keeps the Undo notice"); Add To Deck Undo skips it and invalidates the deck's queries (D7).

## 8. Add To Deck And Quick New Deck

Review tier: T1.

- [ ] 8.1 Add `features/decks/addToDeck/` (the three slot providers, `AddToDeckDialog.vue`, and `target.ts`), declared under `extensions` in `features/decks/index.ts` with order 20.
  - **Tests**, failing first, in `features/decks/addToDeck/addToDeck.test.ts`: every "Add To Deck From Catalog And Collection" scenario; the dialog strings and deck order (the deck list's order, no date); New Deck in the dialog; the remembered deck forgotten on not found, user change, and sign-out; nothing in browser storage; no render for a collection card without an Oracle card.
  - **Thin provider:** it renders nothing signed out and loads the dialog and deck API with `import()` on first press. Add the scenario "Open the catalog before any Add To Deck" to `src/app/catalog.test.ts` (no `/app-api/decks` request before the first press), and cover the signed-out render (nothing, no import) in the provider's own unit test.
  - **App-level tests:** run `src/app/catalog.test.ts`, `src/app/collection.test.ts`, `src/app/collectionLookup.test.ts`, `src/app/quickAdd.test.ts`, `e2e/catalog-journeys.e2e.ts`, `e2e/collection-journeys.e2e.ts`, `e2e/collection-lookup.e2e.ts`, and `e2e/collection-lookup-accessibility.e2e.ts`; update them and `src/app/catalogFixtures.ts` / `collectionFixtures.ts` only where the new control changes what they assert.
  - **Manifest:** extend `src/app/features.test.ts` only if its decks entry lists extensions.
- [ ] 8.2 Rework `DeckFormView.vue` for create, failing first in `DeckFormView.test.ts`. Name and format, the "Paste A Deck List Instead" disclosure, and focus in Add Cards after create. Edit Deck keeps notes.

## 9. Documents And Browser Journeys

Review tier: T0 for docs; the journeys are reviewed with group 10.

- [ ] 9.1 Update `docs/design/design-system.md`:
  - Action Notices, One action: Undo also covers deck adds, and every deck Undo checks the deck version.
  - Known Gaps: the Undo item.
  - The deck workspace layout.
- [ ] 9.2 Update the deck routes in `docs/architecture.md`: the add route, `If-Match` and `ETag`, and `check`. Update `docs/operations/operations.md` with `1826` and `add_copies`, and the Decks row of `README.md` with the deck check and Add To Deck.
- [ ] 9.3 Add browser journeys to `e2e/decks-journeys.e2e.ts`:
  - build a Modern deck to 60 cards with "+" and watch the bar turn legal;
  - add from a catalog result to a remembered deck, then Undo;
  - Undo after a second tab changed the deck answers the changed notice;
  - quick new deck.
  Extend `e2e/support/decks.ts` if needed, keeping its existing helper names (see the rule at the top of this file). In `e2e/shell.e2e.ts`, "action notices": move off the old search panel and raise its timed success another way (an add now carries Undo, which is never timed). The `412` journey uses an Add To Deck Undo from a catalog page, where no workspace watch withdraws it. Add the two-column workspace, the bar's open problems, and the Add To Deck dialog to `e2e/decks-accessibility.e2e.ts` at 390 and 1440 pixels.
- [ ] 9.4 Evidence: `pnpm run check:docs` and `pnpm check:naming` pass.

## 10. Acceptance, Review, And Integration

Review tier: T2 for the whole change.

- [ ] 10.1 Merge `main` into the build branch, then run `pnpm validate`, `pnpm check:naming`, and `pnpm check:write-set`. Record the results.
- [ ] 10.2 Run an independent whole-change review (T2, the design's Review Focus) until no material findings remain, and record it in the design's Review Record.
- [ ] 10.3 Merge the build branch into `main` with `--no-ff --no-gpg-sign`. Archive the change with its spec deltas, then run `pnpm exec openspec validate --all --strict`, `pnpm run check:openspec`, and `pnpm run check:docs`.
- [ ] 10.4 Ask the owner before any push of `main`.

## Acceptance

- `pnpm validate` passes on the build branch with `main` merged in, before the one merge to `main`.
- Three presses of a result's "+" add three copies, the result shows "In deck: 3", and focus stays on "+".
- The Deck Check bar shows the Commander report for a Commander deck and the constructed checks for a 60-card deck, and updates after each change without a reload.
- Add To Deck from catalog search, catalog detail, and collection detail adds one copy to the remembered deck, and Undo reverses it.
- An Undo after another tab changed the deck answers `412` `deck-changed`, writes nothing, and shows one notice.
- New Deck asks for a name and a format only.
- `grimoire-public.json` is unchanged, the `decks` group is within 120 KiB gzip, and browser storage gains no entry.
- The accessibility checks pass for the workspace, the bar, and the dialog at 390 and 1440 pixels in both colour schemes.
- `pnpm check:naming`, `pnpm check:write-set`, `pnpm run check:docs`, and `pnpm run check:openspec` pass.
