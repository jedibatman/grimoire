Status: drafted 2026-12-01; plan review closed after two rounds with no further material findings (recorded in the design). The Repository Owner approved the plan on 2026-12-01 with the default choices for design Decisions 5 (condition mapping by scale), 7 (skip and confirm), and 15 (this change first). Sequenced by design Decision 15: by default it is applied and archived before `switch-bundles-to-compiled-cards` slice A starts. One contributor writes at a time and the orchestrator commits (design Decision 14). Write set: `src/backend/Grimoire.Server/Features/Catalog/Contracts/ICatalogPrintLookup.cs` and its implementation under `Features/Catalog/Internal/**` (slice A); `tests/Grimoire.Server.IntegrationTests/Diagnostics/DiagnosticEventRegistryTests.cs` (slice C); `src/backend/Grimoire.Server/Features/Collection/**`, `src/backend/Grimoire.Server/Infrastructure/Diagnostics/DiagnosticEvents.Collection.cs`, `src/backend/Grimoire.Server/openapi/**`, `scripts/stack/stack.mjs`, `scripts/stack/stack.test.mjs`, `tests/Grimoire.Server.Tests/**`, `tests/Grimoire.Server.IntegrationTests/**`, and `tests/Fixtures/collection/manabox/**` (slices A to C); `src/frontend/**` (slice D); `README.md`, `docs/architecture.md`, and `docs/development/development.md` (slice E); plus this change's directory. Before each slice commit, run `pnpm validate` and `pnpm check:naming`, and commit the slice with its evidence and ticked tasks.

## 1. Plan Approval (Orchestrator)

- [x] 1.1 Run `pnpm exec openspec validate add-collection-import --strict` and `pnpm run check:openspec`, and inspect the `--deltas-only` output
- [x] 1.2 Run independent plan review of the proposal, the deltas, the design, and this ledger against the collection, catalog, deck-import, platform, and frontend main specs and code; fix and rereview material findings until none remain; record each round in design Plan Review Evidence
- [x] 1.3 Record the Repository Owner's choices for design Decision 5 (condition mapping), Decision 7 (bad rows), and Decision 15 (order against the rules-engine changes), and update the deltas, design, and ledger if any differs from the default; once the order is approved, add a one-line pointer to this change in `report-engine-coverage` and `add-mechanic-glossary`
- [x] 1.4 Get the Repository Owner's approval of the plan and commit it

## 2. Slice A: Set-Based Catalog Print Contract

- [ ] 2.1 Verify assumption A1 (every `catalog_prints.id` equals the seed's Scryfall `id`) against the committed seed and record the result in design Implementation Evidence
- [ ] 2.2 Add `CatalogImportPrintKey` and `ResolveForImportAsync` to `ICatalogPrintLookup`, with one query for identifiers and one for keys, filtered to `mtg`/`scryfall`, and reuse the deck resolver's name normalization (design Decision 9, assumption A3)
- [ ] 2.3 Add integration tests: identifiers found and missing, non-`mtg` prints excluded, keys with zero, one, and several prints, name and face-name matches with `/` and `//` separators, `LockReferencesAsync` with an empty Oracle set holding prints and reporting a removed one, and a query count independent of 10,000 inputs; run the deck resolver's tests unchanged
- [ ] 2.4 Independent implementation review of slice A, recorded in design Implementation Evidence; fix and rereview until no material findings remain; commit

## 3. Slice B: Reader, Mapping, Resolution, And Preview Model

- [ ] 3.1 Add `CollectionCsvReader` (design Decision 2) with unit tests for quoting, doubled quotes, quoted newlines, the three record ends, BOM, blank records, unterminated quotes, field-count mismatch, and a 2 MiB adversarial input
- [ ] 3.2 Add ManaBox header recognition and field mapping (design Decisions 1 and 5) with unit tests for both ManaBox headers, a binder export, missing and duplicate columns, a Dragon Shield header, and every finish, condition, quantity, language, and flag value
- [ ] 3.3 Add `CollectionImportResolver` over the slice A contract (design Decision 4) with the spec's error codes, order, and warnings
- [ ] 3.4 Add the preview builder, totals, import groups, completeness, and fingerprint canonical text (design Decision 6) with unit tests for fingerprint stability and sensitivity to each canonical field
- [ ] 3.5 Add ManaBox fixtures under `tests/Fixtures/collection/manabox/` built from catalog-fixture prints, including the foreign-row cases of assumption A2
- [ ] 3.6 Independent implementation review of slice B, recorded in design Implementation Evidence; fix and rereview until no material findings remain; commit

## 4. Slice C: Services, Routes, And Diagnostics

- [ ] 4.1 Generalize the private mutation runner to `RunAsync<TResult>` with per-kind commit handling and foreign-key mapping (design Decision 6); run the existing collection failure-injection, serialization, and diagnostics suites unchanged
- [ ] 4.2 Add `CollectionImportService` preview (read-only `REPEATABLE READ`, general catalog readiness) and apply through the generalized runner in the design Decision 6 order, and `CollectionImportWriter` with batched inserts
- [ ] 4.3 Map `POST /app-api/collection/import/preview` (multipart, one `file` part) and `POST /app-api/collection/import/apply` (JSON) on a new `/app-api/collection/import` group with the authenticated-user policy, request protection, camelCase members, the body limits of design Decision 3, and the Problem mapping of the "Collection Import Browser Transport" requirement; regenerate the browser OpenAPI document and confirm the `/api/v1` document is unchanged
- [ ] 4.4 Add events 1730 to 1732 and the sub-block constants (design Decision 12), update `DiagnosticEventRegistryTests`, and add the post-commit observer notification
- [ ] 4.5 Add the two routes to the anonymous refusal checks in `scripts/stack/stack.mjs` and its test
- [ ] 4.6 Add the integration tests of design Decision 13
- [ ] 4.7 Measure preview and apply time for a 10,000-row, 25,000-copy file on the validation stack and record them in design Implementation Evidence; stop for the owner if apply exceeds 10 seconds
- [ ] 4.8 Independent implementation review of slice C, recorded in design Implementation Evidence; fix and rereview until no material findings remain; commit

## 5. Slice D: Vue Import View

- [ ] 5.1 Regenerate `src/frontend/src/api/generated/schema.ts` and add the preview and apply adapter functions to `src/frontend/src/api/collection.ts` with tests
- [ ] 5.2 Add the `/cards/import` route, the Import action on the collection list, and `CollectionImportView.vue` with the states, paging, unsaved-work registration, stale handling, and announcements of design Decision 11
- [ ] 5.3 Add Vitest coverage for the view's states, the Playwright upload-preview-save journey, and an accessibility matrix entry for the preview state
- [ ] 5.4 Run the bundle budget check and record the collection group's gzip size in design Implementation Evidence
- [ ] 5.5 Independent implementation review of slice D, recorded in design Implementation Evidence; fix and rereview until no material findings remain; commit

## 6. Slice E: Documentation And Closeout

- [ ] 6.1 Update `README.md` (collection import and its limits), `docs/architecture.md` (the import routes, their pipeline and auth boundary, and the catalog contract), and `docs/development/development.md` (fixtures and how to try an import on the validation stack)
- [ ] 6.2 Run `pnpm validate`, `pnpm check:naming`, and `pnpm exec openspec validate add-collection-import --strict`
- [ ] 6.3 Independent implementation and evidence review of the whole change; fix and rereview until no material findings remain; commit
- [ ] 6.4 Archive with normal spec sync after the Repository Owner's acceptance
