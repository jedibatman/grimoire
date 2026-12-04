Rules:
- One contributor builds the change on `change/fix-npm-dependency-alerts/1`, cut from `main` after the claim. Nothing is pushed.
- Tests run only in disposable stacks: `grimoire-validate` through `pnpm validate`. Never `grimoire-app`.
- Before each commit: `pnpm validate` (or, for an openspec-only commit, `pnpm run check:openspec` and `pnpm run check:docs`), `pnpm check:naming`, and `pnpm check:write-set`. Commit unsigned.

## 1. Plan

- [x] 1.1 Run `pnpm exec openspec validate fix-npm-dependency-alerts --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, and `git diff --check`
- [x] 1.2 Independent plan review until no material feedback remains, recorded in the design (two rounds, closed 2026-12-04)
- [x] 1.3 Land the plan on `main`, set `write-set.json` to `building`, and claim it with `pnpm change:claim fix-npm-dependency-alerts`. Landed as `275691d4`, claimed as `46a66c0e`

## 2. Upgrades (review tier T1)

- [x] 2.1 `src/frontend/package.json`: raise the exact pins of `vue`, `vite`, `vitest`, `eslint`, `eslint-plugin-boundaries`, and `typescript-eslint` to the design's versions (Decision 1); `pnpm install --lockfile-only`
- [x] 2.2 `pnpm-workspace.yaml`: add the `@fission-ai/openspec>cross-spawn` override with a comment naming GHSA-ghv9-86vm-4v8m and GHSA-m6qr-m48x-3xhh and its removal condition (Decisions 3 and 4)
- [x] 2.3 `pnpm-lock.yaml`: `pnpm update -r --lockfile-only @vue/test-utils undici postcss postcss-selector-parser nanoid source-map-js cross-spawn brace-expansion handlebars glob @vitest/mocker zod` (Decision 2); then `pnpm install --frozen-lockfile`
- [x] 2.4 Check the lockfile: every package in the design's inventory resolves at or above its fixed version except the Decision 5 chain; `@fission-ai/openspec` stays 1.4.1; `pnpm audit` names only the Decision 5 chain. Record the output in the design's Evidence

## 3. Evidence And Review

- [ ] 3.1 `pnpm validate`, `pnpm check:naming`, and `pnpm check:write-set` pass; record them in the design
- [x] 3.2 Independent implementation review until no material findings remain, recorded in the design. Commit, and hand the branch to the orchestrator to merge
- [ ] 3.3 After the merge and the owner-approved upload, Dependabot's open list on `main` shows only the Decision 5 alerts: 51 and 54 (`minimatch`) and a new `glob` alert for GHSA-qxr8-q827-836c, which replaces 52 and is expected, not a regression; then archive with spec sync
