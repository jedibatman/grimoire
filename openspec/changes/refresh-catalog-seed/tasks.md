## 1. Plan Approval

- [x] 1.1 Strictly validate the change: `pnpm exec openspec validate refresh-catalog-seed --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, and `git diff --check`. Confirm the MODIFIED requirement differs from the main spec only by the intended edits.
- [x] 1.2 Complete independent plan review until no material feedback remains, record each round in the design's Plan Review Evidence, and commit the approved plan.

  Evidence (2026-11-27): strict validation, `check:openspec`, `check:docs`, and `git diff --check` pass. Plan review closed at Round 2 with no material findings (design, Plan Review Evidence).

## 2. Refresh The Bundle

- [ ] 2.1 Generate the bundle per design Decision 1 and copy the four files over `src/catalog-seed/mtg`, with the refreshed `symbology.v1.json`. Record the new card-file SHA-256 and manifest in the design.
- [ ] 2.2 Update the literal pins in `CatalogSourcePreparerTests` and `CatalogSetResolverTests` per design Decision 3.
- [ ] 2.3 Correct the regeneration command in `docs/development/development.md` (Decision 2), the card count in `scripts/perf/README.md` (Decision 4), and the two fixture headers (Decision 3). Confirm no current file outside `openspec/changes/` still states the old bundle's digest, counts, or source as the committed seed's.

## 3. Validation, Review, And Closeout

- [ ] 3.1 Run the catalog ingestion tests, `pnpm validate` (on the disposable `grimoire-validate` project only), and `pnpm check:naming`, and record the results in the design's Verification Evidence.
- [ ] 3.2 Complete independent implementation review until no material findings remain, and record each round in the design's Implementation Review Evidence.
- [ ] 3.3 Commit the implementation with its task state and evidence. Then archive with normal spec sync (Decision 5), committing the archive move and the main-spec mutation together.
