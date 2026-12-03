Status: drafted 2026-12-01; plan review closed after five rounds with no further material feedback (design, Plan Review Evidence); approved by the Repository Owner on 2026-12-01, with the slice A sharing exception; `main` is the trunk (task 1.3). Ready for slice A. Nontrivial (CI/governance, architecture, multi-file migration). One contributor writes per slice and the orchestrator commits. The write set of each slice is in design Decision 11; slice A is built without a claim on `change/adopt-independent-change-conventions/a`; once it lands, this change's `write-set.json` is authoritative and each later slice widens `owned` to its own files with `pnpm change:claim`, builds on `change/adopt-independent-change-conventions/<slice>` in worktree `.claude/worktrees/adopt-independent-change-conventions-<slice>`, and narrows `owned` back to empty after it merges; the change stays `building` until it archives. Slices B to E run in the window of design Decision 11.

Before each slice commit run `pnpm validate` and, for slice A, also `pnpm run check:openspec`, `pnpm run check:docs`, and `pnpm run test:openspec-governance`; always `pnpm check:naming`, and for slices B to E `pnpm check:write-set --change adopt-independent-change-conventions`; commit each slice with its evidence and ticked tasks.

## 1. Plan Approval (Orchestrator)

- [x] 1.1 Run `pnpm exec openspec validate adopt-independent-change-conventions --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, and `pnpm run check:naming`
- [x] 1.2 Run independent plan review of the proposal, deltas, design, and this ledger against the governance, frontend, platform, and delivery main specs, the active changes, and the surveyed code; fix and rereview material findings until none remain; record each round in design Plan Review Evidence
- [x] 1.3 Get the Repository Owner's approval of the plan, of slice A's own-line sharing of files the building changes list (design Decision 11), and carry out the trunk decision (the owner chose `main` on 2026-12-01): fast-forward `main` to `migrate/bootstrap-slice-4`, switch the main checkout to `main`, and stop committing to `migrate/bootstrap-slice-4`; the trunk constant and the guide use `main`; commit the approved plan on the trunk; read back the branch state

## 2. Slice A: Write Sets, Claims, Contract Merging, Validate Lock, And The Guide

Built on `change/adopt-independent-change-conventions/a` in its own worktree, without a claim (design Decision 11).

- [x] 2.1 Add `scripts/openspec_write_sets.mjs`: parse and validate `write-set.json` of active changes only (members, phases, path grammar and safety, event id ranges); decide pattern overlap and provable `exclude` containment under design Decision 5; compute the declared set as `(owned − exclude) ∪ shared`; report owned/owned, owned/shared, event id, and same-requirement conflicts between `building` changes with repository-relative diagnostics
- [x] 2.2 Add `pnpm change:claim <name>` (design Decision 6) for every write-set update (enter `building`, narrow, widen): trunk checkout only, a claim lock separate from the validate-profile lock held across check and commit, refuse any other uncommitted change, check the working-tree copies, commit only the one file on success
- [x] 2.3 Add `pnpm check:write-set` (design Decision 7): change from `--change` or `change/<name>/<part>`; base from `--base` or the trunk constant; declared set read from the base tip; `--no-renames` diff; the change's directory except `write-set.json` and the three generated contracts always allowed; a branch edit to `write-set.json` fails unless it equals the base copy; the branch's own deltas checked against the other changes `building` at the base tip
- [x] 2.4 Add `scripts/openspec_write_sets.test.mjs`: every malformed form; each overlap rule; the Decision 15 split written with `exclude` plus `shared`; waivers of owned/owned and owned/shared; unprovable containment (`collection*.ts` against `col*.ts`); shared/shared and planned/building passing; event id intersection; same-requirement conflicts across ADDED, MODIFIED, REMOVED, and RENAMED; archived write sets ignored; the claim command's refusals (wrong checkout, other changes, held lock, overlap, `building` back to `planned`) and success in a scratch repository with a worktree; and the diff check in a scratch repository (inside, outside, rename, delete, self-widening by path and by requirement, the branch name form, undeterminable change, missing write set)
- [x] 2.5 Call the write-set checks from `runGovernanceCheck` after strict validation; add integration cases to `scripts/check_openspec_governance.test.mjs` (no write sets passes; an overlap fails the command); make `test:openspec-governance` run both test files
- [x] 2.6 Add `.gitattributes` marking the two OpenAPI documents and `schema.ts` `merge=binary linguist-generated=true`; add `contract:regenerate` to the root `package.json`; add `scripts/contracts/contract-merge.test.mjs` proving the two-sided conflict without markers and the one-sided fast path in a scratch repository, and add it to `test:scripts`
- [x] 2.7 Add the validate-profile lock wrapper to `main()` in `scripts/stack/stack.mjs` (design Decision 9) with the token passed through `childEnvironment()`, and tests in `scripts/stack/stack.test.mjs` for a held lock, a stale lock, release on failure, a token-carrying `validate-lane` child proceeding, an orphaned registered child keeping the lock held, a same-worktree second command refused, every covered command taking the lock, `status` and `logs` not taking it, and the `app` profile not taking it
- [x] 2.8 Add the CI step of design Decision 7 for pull requests from `change/*` branches
- [x] 2.9 Write `docs/development/parallel-changes.md` (design Decision 9's flow, claims, branch names, the validate-profile lock, the trunk, branch retirement by owner approval, the "split on second touch" list, how to resolve a generated-contract conflict, and that branches in flight merge the trunk right after this slice lands); list it in `docs/README.md`; point the Contract Regeneration section of `docs/development/development.md` at `pnpm contract:regenerate`; update AGENTS.md's concurrency rule to name write sets, claims, and the topic branch flow
- [x] 2.10 Run `pnpm validate`, start a second `pnpm validate` from another worktree while it runs, and record the refusal; independent implementation review of slice A, recorded in design Implementation Evidence; fix and rereview until no material findings remain; commit, merge into the trunk, and read back the trunk state
- [x] 2.11 In the trunk checkout, commit this change's `write-set.json` as `building` with `owned` empty through `pnpm change:claim`; draft `write-set.json` for `add-collection-import` and `switch-bundles-to-compiled-cards` as `building` from their written write sets (4a excluding and sharing what `add-collection-import` Decision 15 gives the import) and hand each draft to that change's owner to commit through `pnpm change:claim`; confirm `pnpm run check:openspec` passes and read back the commits
- [x] 2.12 Prove `pnpm check:write-set` with `--change` and `--base` on the two building branches and record the output
- [x] 2.13 Hand the pointers of design Decision 11 to the owners of `add-collection-import` and `switch-bundles-to-compiled-cards` (merge the trunk soon, pass `--change`, commit the drafted write set; for the import, merge first and archive on the trunk) and of `report-engine-coverage` and `add-mechanic-glossary` (narrow claims), and record that they were handed over

## 3. Slice B: Backend Test Expectations

- [x] 3.1 Widen `owned` to slice B's files with `pnpm change:claim`; stop if another `building` change owns them
- [x] 3.2 Add `IAppOpenApiAreaExpectations` and the nine area files under `tests/Grimoire.Server.IntegrationTests/OpenApi/Areas/`, moving today's paths, problem types, tag rules from `EveryOperationCarriesItsAreaTag`, and the admin operation table without changing a value
- [x] 3.3 Rewrite `AppOpenApiDocumentTests` to discover the areas and fail on a path union mismatch, a path matching no or two areas, a wrong tag or broken area rule, duplicate keys, and fewer than nine areas; prove each failure message with a temporary edit, then remove it
- [x] 3.4 Split `DiagnosticEventRegistryTests` into a partial class: uniqueness in the main file; the catalog operations tests (sub-blocks, administrator actions, ingestion, shape refusal, tokens) in `.Catalog.cs`; the collection, analytics, decks, and playtesting tests in their own files, unchanged
- [x] 3.5 Run the integration tests and record that the test names and count are unchanged except for the new failure-mode tests
- [x] 3.6 Independent implementation review of slice B; fix and rereview until no material findings remain; commit, merge, and narrow `owned` back to empty through `pnpm change:claim`
- [x] 3.7 Hand the owners of `report-engine-coverage` and `add-mechanic-glossary` a pointer naming their tasks that edit `AppOpenApiDocumentTests.cs` or `DiagnosticEventRegistryTests.cs`, to revise against the area files (not applicable: both changes archived before slice B started, so no owner holds tasks that edit these files)

## 4. Slice C: Frontend Registration

- [x] 4.1 Widen `owned` to slice C's files with `pnpm change:claim`; stop if another `building` change owns them
- [x] 4.2 Record the budget report and the rendered primary navigation before the change
- [x] 4.3 Add `src/shared/featureManifest.ts` and a `feature` export to every `src/features/*/index.ts` with `import()` route components, referencing each feature's existing named `<feature>Routes` export, which stays: home becomes a manifest with a lazy `HomeView.vue`, catalog carries its own `requiresSession`, and navigation orders follow design Decision 1
- [x] 4.4 Add `src/app/features.ts` (eager glob sorted by directory) and `src/app/features.test.ts` (manifest per directory; unique route names and paths; navigation entries name declared routes; the glob literal)
- [x] 4.5 Make `router.ts` and `AppShell.vue` read the collected routes and navigation; keep the not-found route, guards, focus handling, brand, account controls, and API Docs link; adjust the app tests that build the router or shell
- [x] 4.6 Add `budget.json` for the seven lazy groups with today's values (none for home) and make `check-bundle-budgets.mjs` read them by pattern, keeping the initial budget and the home default-route rule
- [x] 4.7 Change the entrypoint lint rule to `src/features/*/index.ts` with the allowlist rule of design Decision 1; allow `@/api/<module>` except `generated/**`, `client.ts`, and tests; reword the `openapi-fetch` message; update `scripts/check-boundaries.mjs` fixtures (the accounts entrypoint passes, a new feature's entrypoint is covered, an own-feature or `@/shared/cards` value import fails, `@/api/admin` is allowed, generated and client imports are refused)
- [x] 4.8 Run `pnpm frontend:check` and the release Playwright suite; record that the budget report and the rendered navigation match task 4.2
- [x] 4.9 Update the frontend composition text in `docs/architecture.md`; add the test that every entrypoint-allowlisted module is statically reachable from `src/main.ts`
- [x] 4.10 Independent implementation review of slice C; fix and rereview until no material findings remain; commit, merge, and narrow `owned` back to empty through `pnpm change:claim`
- [x] 4.11 Hand the owners of `report-engine-coverage` and `add-mechanic-glossary` a pointer naming their tasks that edit `router.ts`, `AppShell.vue`, the boundaries script, or the budget script, to revise against the manifest, `budget.json`, and the allowlist (not applicable: both changes archived before slice C started, so no owner holds tasks that edit these files)
- [x] 4.12 After `add-collection-import` has archived, add a MODIFIED delta for `vue-frontend-application` "Collection Experience" saying the collection entrypoint also holds its feature manifest; rerun strict validation and confirm the requirement checks pass

## 5. Slice D: Stack Check Modules

- [x] 5.1 Widen `owned` to slice D's files with `pnpm change:claim`; stop if another `building` change owns them
- [x] 5.2 Record the check names and pass count of `pnpm verify --profile validate` on a clean `grimoire-validate` stack
- [x] 5.3 Add the check-module loader to `verify()` at the place of design Decision 4 (non-test modules, ordinal order, malformed-module and duplicate-name failures) and move the catalog, collection, and analytics probes, tables, and parsers into `scripts/stack/checks/<feature>.mjs` with tests in `scripts/stack/checks/<feature>.test.mjs`
- [x] 5.4 Change `test:scripts` to `node --test "scripts/*/**/*.test.mjs"` and record that it selects exactly the previous list plus the new files; update the `test:scripts` row in `docs/development/development.md`
- [x] 5.5 Rerun the clean-stack verification and record the same check names and pass count as task 5.2
- [x] 5.6 Independent implementation review of slice D; fix and rereview until no material findings remain; commit, merge, and narrow `owned` back to empty through `pnpm change:claim`
- [x] 5.7 Hand the owner of `report-engine-coverage` a pointer naming its tasks that add probes to `stack.mjs`, to revise against `scripts/stack/checks/catalog.mjs` (not applicable: `report-engine-coverage` archived before slice D started, so no owner holds tasks that add probes to `stack.mjs`)

## 6. Slice E: Catalog Support Registration

- [x] 6.1 Widen `owned` to slice E's files with `pnpm change:claim`; stop if another `building` change owns them
- [x] 6.2 Add `Features/Catalog/Internal/Composition/ICatalogSupportRegistration.cs`, discovered by `CatalogModule` in ordinal type-name order; move no existing registration
- [x] 6.3 Add `Composition` to `CatalogInternalAreas` and let the layout test accept any area ending in `Support`; add architecture probes proving a `<Consumer>Support` registration is discovered, an unlisted area that does not end in `Support` is still refused, and a loose type in `Catalog.Internal` is still refused
- [x] 6.4 Add the `Composition` area and the `<Consumer>Support` rule to the Catalog internal-areas line of `docs/architecture.md`
- [x] 6.5 Independent implementation review of slice E; fix and rereview until no material findings remain; commit, merge, and narrow `owned` back to empty through `pnpm change:claim`

## 7. Closeout

- [x] 7.1 Run `pnpm validate`, `pnpm check:naming`, and `pnpm run check:openspec` on the trunk with every slice merged
- [x] 7.2 Independent implementation and evidence review of the whole change; fix and rereview until no material findings remain
- [ ] 7.3 Archive with normal spec sync and commit the archive and spec mutations together

## 8. Owner Decisions (Not Taken By This Change)

- [x] 8.1 Ask the Repository Owner whether to push the trunk to `origin`; if approved, first scan the history for local machine paths and secrets, push only the approved branch, and read back the remote state (asked 2026-12-03: the owner approved pushing `main` to `origin` after the archive commit; the scan, push, and read-back follow it)
- [x] 8.2 Ask the Repository Owner before retiring any topic branch or worktree, after proving it is merged into the trunk (asked 2026-12-03: the owner approved retiring the merged `change/adopt-independent-change-conventions/b`, `c`, `d`, `e`, and `closeout` branches and their worktrees once each is proven merged into `main`; `a` stays while its session's worktree uses it)
