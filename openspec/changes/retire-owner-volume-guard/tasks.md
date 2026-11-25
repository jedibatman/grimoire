## 1. Plan Approval

- [x] 1.1 Strictly validate the change: `pnpm exec openspec validate retire-owner-volume-guard --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, and `git diff --check`. Confirm each MODIFIED requirement differs from the main spec only by the intended edits.
- [x] 1.2 Complete independent plan review until no material feedback remains, record each round in the design's Plan Review Evidence, and commit the approved plan.

  Evidence (2026-11-25): strict validation, `check:openspec`, `check:docs`, and `git diff --check` pass. Plan review closed at Round 1 with no material findings; its minor findings are incorporated (design, Plan Review Evidence).

## 2. Retire The Guard

- [x] 2.1 `scripts/stack/stack.mjs` and `scripts/stack/stack.test.mjs` per design Decision 3.
- [x] 2.2 `scripts/perf/lib/docker.mjs`, the three `lib/plan.mjs` modules, their `perf.mjs` header comments, and their tests per design Decision 3.
- [x] 2.3 `scripts/operations-evidence/lib/containers.mjs` and its test per design Decision 3.
- [x] 2.4 Update `scripts/perf/README.md`, `scripts/operations-evidence/README.md`, `docs/development/development.md`, `docs/architecture.md`, and `docs/operations/operations.md`. Confirm no current file outside `openspec/changes/archive/` matches `grimoire_postgres-data|grimoire-db-1|PROTECTED_|protected project|protected volume|owner volume|owner's .*grimoire`.

## 3. Validation, Review, And Closeout

- [x] 3.1 Run `pnpm validate` and `pnpm check:naming`, and record the results in the design's Verification Evidence.
- [x] 3.2 Complete independent implementation review until no material findings remain, and record each round in the design's Implementation Review Evidence.

  Evidence (2026-11-25): `pnpm validate` passed (design, Verification Evidence). Implementation review closed at Round 1 with no material findings (design, Implementation Review Evidence).
- [x] 3.3 Commit the implementation with its task state and evidence. Then archive with normal spec sync, committing the archive move and the main-spec mutation together.
