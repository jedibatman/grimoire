## 1. Plan Approval

- [x] 1.1 Strictly validate the proposal, design, three deltas, and tasks: `pnpm exec openspec validate flag-stale-catalog-legality --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, and `git diff --check`. Confirm both MODIFIED requirements start from `establish-canonical-app`'s delta text (design Decision 6).

  Evidence (2026-11-24): the branch is rebased onto `main` at `4daf77b`, where `establish-canonical-app` is archived. `pnpm validate` passed on its second run; the first failed only on anchored e2e regexes (design, Verification Evidence). Implementation review closed at Round 2 with no material findings (design, Implementation Review Evidence). The change is ready for a normal archive with spec sync.
- [x] 1.2 Complete independent plan review until no material feedback remains, and record each round in the design's Plan Review Evidence. Commit the approved plan.

  Evidence (2026-11-24): strict validation, `check:openspec`, `check:docs`, and `git diff --check` pass. Both MODIFIED requirements match `establish-canonical-app`'s delta text apart from the intended edits. Plan review closed at Round 3 with no further material feedback (design, Plan Review Evidence).

## 2. Backend Catalog Data Date

- [x] 2.1 Add `catalog_data_as_of` and `catalog_data_as_of_display` to `CatalogOracleCardDetail`. Read the latest completed import's source time in `CatalogReadService.GetCardAsync` after the card is found, and present it in `CatalogPresenter.Detail` (design Decisions 1 and 2).
- [x] 2.2 Regenerate both checked-in OpenAPI documents (`dotnet build src/backend/Grimoire.Server -p:UpdateOpenApiDocument=true`) and the browser types (`pnpm --filter @grimoire/frontend run contract:generate`).
- [x] 2.3 Add `SetImportSourceUpdatedAtAsync` to the PostgreSQL fixture. Add the read tests of design Decision 5: null by default; the latest completed row's instant with `en-US` and `en-GB` display; later times on started, failed, skipped, and other-provider rows ignored; no import read for an absent card; reads only. Extend the transport tests so both transports carry the two fields as string-or-null.

  Evidence (2026-11-24): the targeted catalog read, transport, contract, and OpenAPI document classes passed, 177 tests.

## 3. Frontend Legality State

- [x] 3.1 Add `legalityState` to `prints.ts` with the `prints.test.ts` cases of design Decision 5.
- [x] 3.2 Render the Legality region per design Decision 4 in `CatalogDetailView.vue`, with `app/catalog.test.ts` cases for the notice, the as-of line, and the unknown date.
- [x] 3.3 Add the `catalog-states.e2e.ts` test and the "Legality pending refresh" accessibility-matrix row, and update the matrix comment table.
- [x] 3.4 Update `README.md`, `docs/architecture.md`, and `docs/operations/operations.md`: the detail field, what the notice means, and that `pnpm catalog:sync` clears it.

## 4. Validation, Review, And Closeout

- [x] 4.1 Run `pnpm validate` and record the result in the design's Verification Evidence.
- [x] 4.2 Complete independent implementation and evidence review until no material findings remain, and record each round in the design's Implementation Review Evidence.
- [x] 4.3 Commit the implementation with its task state and evidence. Leave the change ready to archive after `establish-canonical-app` (design Decision 6).

  Evidence (2026-11-24): the branch is rebased onto `main` at `4daf77b`, where `establish-canonical-app` is archived. `pnpm validate` passed on its second run; the first failed only on anchored e2e regexes (design, Verification Evidence). Implementation review closed at Round 2 with no material findings (design, Implementation Review Evidence). The change is ready for a normal archive with spec sync.
