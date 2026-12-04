Status: claimed 2026-12-04 and built on `change/prepare-public-repository/1`. Merged into `main` and archived with spec sync 2026-12-04.

Rules:
- One contributor builds the change on `change/prepare-public-repository/1`, cut from `main` after `write-set.json` is claimed.
- Documentation and configuration only: no stack, no `grimoire-app`. Nothing is pushed, and no GitHub setting changes.
- Before the commit: `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, `pnpm check:write-set`, and `git diff --check`. Commit unsigned.

## 1. Plan

- [x] 1.1 Run `pnpm exec openspec validate prepare-public-repository --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, and `git diff --check`
- [x] 1.2 Independent plan review until no material feedback remains, recorded in the design (two rounds, closed 2026-12-04)
- [x] 1.3 Land the plan on `main`, set `write-set.json` to `building`, and claim it with `pnpm change:claim prepare-public-repository`. Landed as `ef5f7b71`, claimed as `3fe44408`

## 2. Notices And Configuration (review tier T1)

- [x] 2.1 `README.md`: add `## Data And Trademarks` before `## Known Gaps`, with the four statements of design Decision 1 (every Scryfall data location it lists) and the verbatim Fan Content Policy notice; add the two authority-map rows of design Decision 4
- [x] 2.2 `docs/decisions/0006-local-rule-text-in-the-app.md`: the Context wording, the dated `Reassessed` line, the Consequences bullet, and the narrowed Reassessment Trigger of design Decision 2; the Decision section is unchanged
- [x] 2.3 `SECURITY.md`: the root security policy of design Decision 3; `git add` it before running `check:docs`, whose path check counts only tracked files
- [x] 2.4 `.gitignore`: ignore `/.claude/worktrees/` with a one-line comment (design Decision 5)

## 3. Evidence And Review

- [x] 3.1 `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, `pnpm check:write-set`, and `git diff --check` pass; `git check-ignore -v .claude/worktrees/x` reports the new rule; `git grep -nE '@|/U[s]ers/|/h[o]me/' SECURITY.md` finds nothing; record them in the design
- [x] 3.2 Independent implementation review until no material findings remain, recorded in the design
- [x] 3.3 Merge into `main` with `git merge --no-ff`, then archive with spec sync
