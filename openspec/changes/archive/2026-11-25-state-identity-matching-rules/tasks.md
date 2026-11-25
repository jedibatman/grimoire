## 1. Plan Approval

- [x] 1.1 Strictly validate the change: `pnpm exec openspec validate state-identity-matching-rules --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, and `git diff --check`. Confirm each MODIFIED requirement differs from the main spec only by the intended additions.
- [x] 1.2 Complete independent plan review until no material feedback remains, record each round in the design's Plan Review Evidence, and commit the approved plan.

  Evidence (2026-11-25): strict validation, `check:openspec`, `check:docs`, and `git diff --check` pass. Plan review closed at Round 2 with no material findings (design, Plan Review Evidence).

## 2. Test And Docs

- [x] 2.1 Add `RenamingAProviderSlugStrandsItsLinksUntilUnlinked` per design Decision 3, and run it with the existing slug-mismatch and bcrypt cost tests.
- [x] 2.2 Add the renamed-slug consequence to `docs/architecture.md` (External identities), and the slug match and renamed-slug consequence to `docs/development/development.md` (Configuring A Local Provider).

## 3. Validation, Review, And Closeout

- [x] 3.1 Run `pnpm validate` and `pnpm check:naming`, and record the results in the design's Verification Evidence.
- [x] 3.2 Complete independent implementation review until no material findings remain, and record each round in the design's Implementation Review Evidence.

  Evidence (2026-11-25): `pnpm validate` passed (design, Verification Evidence). Implementation review closed at Round 1 with no material findings (design, Implementation Review Evidence).
- [x] 3.3 Commit the test, docs, task state, and evidence, then archive with normal spec sync.
