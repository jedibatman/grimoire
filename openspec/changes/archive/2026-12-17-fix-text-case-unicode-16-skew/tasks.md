Status: drafted 12/17/2026; the Repository Owner asked for this fix on 12/17/2026. Plan review closed after two rounds and implementation review after one; `pnpm validate` passed. The owner approved merging, archiving, and uploading `main` on 12/17/2026; merged into `main` as f79e7af9 and archived with spec sync. CI's `Validate` result on `main` is recorded in the design's Evidence once the upload's run finishes.

Rules:
- One contributor builds the change on `change/fix-text-case-unicode-16-skew/a`, cut from `main` after the claim.
- Tests run only in disposable databases. Never `grimoire-app`.
- Before each commit: `pnpm validate` (or, for an openspec-only commit, `pnpm run check:openspec` and `pnpm run check:docs`), `pnpm check:naming`, and `pnpm check:write-set` on the branch. Commit unsigned.

## 1. Plan

- [x] 1.1 Run `pnpm exec openspec validate fix-text-case-unicode-16-skew --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, and `git diff --check`
- [x] 1.2 Independent plan review until no material feedback remains, recorded in the design (two rounds, closed 12/17/2026)
- [x] 1.3 Set `write-set.json` to `building` and claim it on `main` with `pnpm change:claim fix-text-case-unicode-16-skew`

## 2. Fix (review tier T1)

- [x] 2.1 `tests/Grimoire.Server.Tests/Contracts/TextCaseContractTests.cs`: a test per design Decision 2; it fails before the fix with `upper U+019B: only the file maps it`
- [x] 2.2 Same file: `Check` tolerates U+019B's file-only upper entry per Decision 1, with the reverse test failing as Decision 2 says; the class summary names it, and the U+A7CB case's comment no longer says the table lacks U+A7CB; the class passes
- [x] 2.3 `docs/development/ios.md`: the host-skew bullet names U+019B's upper case beside U+017F's

## 3. Evidence And Review

- [x] 3.1 `pnpm validate`, `pnpm check:naming`, and `pnpm check:write-set` pass on the branch; record them in the design
- [x] 3.2 Independent implementation review until no material findings remain, recorded in the design
- [ ] 3.3 Merge into `main`, archive with spec sync, and after the owner's go-ahead to upload `main`, record CI's `Validate` result on `main` (the Backend step "Check for pending EF model changes" has not run on `main` since 12/14/2026, so a failure there is reported as separate)
