## 1. Approve the bounded child

- [x] 1.1 Strictly validate the proposal, `openspec-change-governance` delta, design, task authority, normal-sync archive mode, exact write scope, and no-runtime-impact boundary.
- [x] 1.2 Complete independent OpenSpec/executability and enforcement/security plan reviews, incorporate material findings, and rereview until no further material feedback remains; record the lanes and dispositions in `design.md`.
- [x] 1.3 Commit the apply-ready child artifacts and their completed planning task state as one coherent planning boundary.

## 2. Pin and enforce OpenSpec locally

- [ ] 2.1 Pin Corepack pnpm exactly to 10.17.1 and `@fission-ai/openspec` exactly to 1.4.1, update the frozen lockfile with the pinned toolchain, and add `test:openspec-governance` plus `check:openspec` scripts that reject package-manager drift.
- [ ] 2.2 Add the exact eight-file SHA-256 legacy manifest and an argument-safe Node checker with the same permanent compiled path/hash baseline; verify repository-local package metadata and execute its JS bin directly, enforce manifest semantic equality/deletion-only or permanent zero-exception mode, enumerate cached plus nonignored untracked Git paths using NUL delimiters, and run strict active/main validation.
- [ ] 2.3 Add isolated Node tests proving valid unchanged/deleted entries pass and pnpm drift, a matching global CLI with missing local package, missing/extra/changed manifest entries, unsafe POSIX/Win32 path grammar, additions, manifest/file/root symlinks, staged/untracked exact-content renames outside the root (including spaces), Git enumeration failure, empty-root zero mode, each surviving canonical out-of-root path, manifest-bypass attempts, and validation failures fail before later phases.
- [ ] 2.4 Run the checker tests and positive repository check, then commit the pinned toolchain, manifest, checker, tests, and completed Task 2 state together.

## 3. Make policy and CI authoritative

- [ ] 3.1 Update `AGENTS.md` with OpenSpec-only structured-work authority, legacy non-authority/freeze, bounded ownership, two review gates, disjoint concurrency, coherent task-state commits, and normal-sync versus design-declared `--skip-specs` archive semantics.
- [ ] 3.2 Remove only the vestigial `.planning/`, `.gsd`, and `.bg-shell/` ignores while retaining `.tmp/` and unrelated ignore rules.
- [ ] 3.3 Add an independent Node 24 governance job that explicitly installs and asserts pnpm 10.17.1, uses the frozen lockfile with ignored lifecycle scripts, and runs both governance scripts without claiming external merge protection.
- [ ] 3.4 Run policy/manifest/path-hygiene checks and the governance job commands locally, then commit policy, ignore, CI, and completed Task 3 state as one coherent boundary.

## 4. Verify and prepare normal sync

- [ ] 4.1 Using Corepack pnpm 10.17.1, run governance tests, the positive checker, strict active/main/change validation, `mix precommit`, `git diff --check`, and repository-relative path hygiene; record exact successful commands in the handoff/review evidence.
- [ ] 4.2 Complete independent implementation/evidence reviews for checker/manifest security and policy/CI/archive behavior, incorporate material findings, and rereview to no further material feedback.
- [ ] 4.3 Record final validation and review dispositions in `design.md`, confirm every task and enduring requirement is satisfied, and mark this child complete for normal OpenSpec archive sync.
