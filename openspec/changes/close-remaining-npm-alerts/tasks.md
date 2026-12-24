Rules:
- One contributor builds the change on `change/close-remaining-npm-alerts/1`, cut from `main` after the claim.
- The owner is asked before any package download, merge, or upload.
- Tests run only in disposable stacks: `grimoire-validate` through `pnpm validate`. Never `grimoire-app`.
- Before each commit: `pnpm validate` (or, for an OpenSpec-only commit, `pnpm run check:openspec` and `pnpm run check:docs`), `pnpm check:naming`, and, on the build branch, `pnpm check:write-set`. Commit unsigned.

## 1. Plan

- [x] 1.1 Run `pnpm exec openspec validate close-remaining-npm-alerts --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, and `git diff --check`
- [x] 1.2 Independent plan review until no material feedback remains, recorded in the design (three rounds, closed 2026-12-24)
- [x] 1.3 With the owner's approval of the plan and the downloads, land the plan on `main`, set `write-set.json` to `building`, and claim it with `pnpm change:claim close-remaining-npm-alerts`. Landed as `4e5c87f7`, claimed as `37002794`

## 2. Fixes (review tier T1)

- [x] 2.1 `pnpm-lock.yaml`: `pnpm update -r --lockfile-only parse5 semver` (Decision 1); `src/frontend/package.json` stays unchanged
- [x] 2.2 `pnpm-workspace.yaml`: add the `'@vue/test-utils>js-beautify': '-'` override with a comment naming its advisories and removal condition (Decision 2); `pnpm install --lockfile-only`, then `pnpm install --frozen-lockfile`
- [x] 2.3 Show `@vue/test-utils` works without `js-beautify`: in a build worktree that had no earlier `node_modules`, confirm `js-beautify` does not resolve from `@vue/test-utils`, load the package through both `require` and `import`, and in a scratch test under the repository's Vitest setup, not committed, check that `mount(...).html()` returns formatted markup. Record the result in the design's Evidence
- [x] 2.4 Check the lockfile against each alert's range, that `@fission-ai/openspec` stays 1.4.1, and that `pnpm audit` reports nothing. Record the output in the design's Evidence

## 3. Evidence And Review

- [x] 3.1 `pnpm validate`, `pnpm check:naming`, and `pnpm check:write-set` pass; record them in the design
- [x] 3.2 Independent implementation review until no material findings remain, recorded in the design
- [ ] 3.3 With the owner's approval, merge into `main` with `--no-ff` and upload `main`; Dependabot then lists none of alerts 51, 54, 62, 64, and 65 as open; record it in the design
- [ ] 3.4 Archive with spec sync on `main`
