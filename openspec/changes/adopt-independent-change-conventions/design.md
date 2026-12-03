TL;DR: Replace the app-wide lists every feature edits with one file per feature plus a small collector (the pattern `DiagnosticEvents.<Feature>.cs` and `IFeatureModule` already use). Declare each change's write set in `write-set.json`, claim it on the trunk with `pnpm change:claim`, and let the governance check refuse two overlapping builds, including two builds rewriting the same spec requirement. Mark the generated contracts with Git's `binary` merge driver so they are always regenerated, never hand-merged. Build each change on a `change/<name>/<part>` branch in its own worktree, and let only one `pnpm validate` run at a time. Two owner steps are recommended but not taken: name the one trunk, and push it to `origin`.

## Context

- **The problem in one picture.** Two changes are like two cooks sharing one recipe card for the whole menu: even when one makes soup and the other dessert, both have to write on the same card. The 2026-12-01 split between `add-collection-import` and `switch-bundles-to-compiled-cards` (`add-collection-import` design, Decision 15) had to list, by hand, every file both would touch and promise to "add only their own lines".
- **Where the shared cards are.** Counting files changed by commits on the trunk since 2026-11-01 (excluding `openspec/`), the most edited are the shared docs (`docs/architecture.md` 44, `README.md` 28), then `tests/Grimoire.Server.Tests/ArchitectureBoundaryTests.cs` 22, `schema.ts` 20, the e2e support files 17–18, `Program.cs` 18, the stack script 17, `package.json` 17, `src/api/index.ts` 15, `CatalogModule.cs` 13, `AppShell.vue` 12, `src/api/problem.ts` 12, the diagnostics events and OpenAPI tests 10–12, and `router.ts` 10. The lists a new feature or API area must edit today:

  | File | What every feature adds today |
  | --- | --- |
  | `src/frontend/src/app/router.ts` | one import and one spread of `<feature>Routes` |
  | `src/frontend/src/app/AppShell.vue` | one `RouterLink` in the primary navigation |
  | `src/frontend/src/api/index.ts` | one `export { … } from './<module>'` block |
  | `src/frontend/scripts/check-bundle-budgets.mjs` | one `budgets` entry and one `lazyGroups` entry |
  | `src/frontend/eslint.config.js` and `src/frontend/scripts/check-boundaries.mjs` | its entrypoint in a named file list |
  | `tests/Grimoire.Server.IntegrationTests/OpenApi/AppOpenApiDocumentTests.cs` | its paths in `ExpectedPaths`, its problem types in one dictionary, and a branch in the `EveryOperationCarriesItsAreaTag` if/else chain |
  | `tests/Grimoire.Server.IntegrationTests/Diagnostics/DiagnosticEventRegistryTests.cs` | four or so tests per feature block, in one class |
  | `scripts/stack/stack.mjs` | its anonymous and tokenless probes and shape gates inside `verify()` |

- **Patterns already in the repo.** `DiagnosticEvents` is a partial class with one file per feature. `FeatureModuleComposition` discovers every `IFeatureModule` by reflection in ordinal order. Each frontend feature already exports its own route list from `src/features/<name>/index.ts`. The router relies on Vue Router's path ranking, not list order, for matching.
- **Constraints found while surveying.**
  - Lint holds four entrypoints (collection, decks, analytics, playtest) to type imports and `import()` loaders. Two others would break that rule: `accounts/index.ts` imports values from `@/api` and `@/shared/linkTokenHolder` for a synchronous redirect, and `home/index.ts` re-exports `HomeView.vue`, which `router.ts` loads lazily with `import('@/features/home')`. The budget script treats `src/features/home/` as the default route's lazy entry.
  - `ArchitectureBoundaryTests.EachFeatureComposesThroughOneInternalModule` requires exactly one `IFeatureModule` per feature. `CatalogInternalsFollowTheDesignLayout` allows only a named list of Catalog internal areas, and allows a type directly in `Catalog.Internal` only if it is the feature module.
  - OpenSpec 1.4.1 accepts an extra `write-set.json` in a change directory under `validate --strict` (checked by the plan reviewer on a scratch copy). It parses `.openspec.yaml` with a non-strict Zod object, so unknown keys are dropped when the CLI rewrites it, and the root package has no YAML parser.
  - The application OpenAPI document's 51 paths are already in ordinal order.
  - `test:scripts` lists 14 test files by hand; `scripts/*/**/*.test.mjs` selects exactly those 14 and nothing directly under `scripts/`.
  - The validate profile is one Compose project on fixed ports (`grimoire-validate`, 4110 and 55434), so two worktrees running `pnpm validate` at once collide.
  - A merge reads `.gitattributes` from the receiving branch's tree.
  - CI runs on pushes to `main` and on pull requests. The trunk in use is `migrate/bootstrap-slice-4`, checked out in the main checkout and one commit ahead of `main` (`main` is its ancestor); both are about 500 commits ahead of `origin/main` and have never been pushed.
  - `add-mechanic-glossary` modifies "Bounded Frontend Payload And Browser Storage" and adds a new `features/glossary` and a new OpenAPI area, so it is the next change to hit these lists.

## Goals / Non-Goals

**Goals:**
- A change that adds a feature, route, navigation entry, budget group, API module, OpenAPI area, event block, or stack probe edits only files it owns.
- Two changes whose real work overlaps, in files, event ids, or spec requirements, learn so when the second one claims its write set, before either branch is cut.
- A merge of two branches that both changed the API contract cannot be finished by hand-editing generated text.
- One documented branch flow every session follows, with one validation run at a time.

**Non-Goals:**
- Splitting the shared docs (`README.md`, `docs/architecture.md`, `docs/development/development.md`). They stay shared; each change edits its own sections and the second merge resolves prose conflicts by hand.
- Restating the per-group budget values out of "Bounded Frontend Payload And Browser Storage". A new lazy group still modifies that requirement, and the requirement-overlap check makes two such changes take turns. `add-mechanic-glossary` modifies it now, so this change leaves it alone.
- Splitting every hotspot now. The remaining ones are listed under Decision 9 and split when a change first has to share them.
- Pushing, changing remotes, or retiring a branch. Those are owner steps (Decision 8).
- Changing any product behavior, route, schema, data, identity, or dependency.

## Decisions

### Decision 1: Frontend Features Register Through A Globbed Manifest

**Options.**
- **A. `import.meta.glob` over feature manifests (recommended).** Each `src/features/<name>/index.ts` exports `feature: FeatureManifest = { routes, nav }`, where `routes` references the feature's existing named `<feature>Routes` export, which stays because feature test harnesses import it (`decks/testing/harness.ts`, `playtest/testing/harness.ts`, `accounts/accounts.test.ts`, `analytics/AnalyticsDashboardView.test.ts`). A new `src/app/features.ts` collects `import.meta.glob<{ feature: FeatureManifest }>('../features/*/index.ts', { eager: true })`, sorts by directory name, and hands routes to `router.ts` and navigation entries to `AppShell.vue`.
- B. A generated registry file written by a pre-build script. Same effect, but adds a build step that Vite, Vitest, ESLint, and `vue-tsc` all need first, and a generated file that itself conflicts.
- C. Keep the lists, one entry per line, sorted. Git still conflicts when two branches insert adjacent lines, the common case.

**Recommendation: A.** It is built into Vite and Vitest and needs no new dependency.

**Bundle.** An eager glob of the entrypoints is the same static import `router.ts` makes today for six of the eight features. For the other two:
- `home/index.ts` becomes a manifest whose route component is `() => import('./HomeView.vue')`, so `HomeView.vue` stays a lazy entry where the budget script expects it.
- `accounts/index.ts` keeps its value imports from `@/api` and `@/shared/linkTokenHolder`, which are already initial through the router and session modules.

Every manifest route component is an `import()` loader. Slice C records the budget report before and after and requires the same initial size within a few hundred bytes (the manifest objects themselves).

**Shape.**
- `FeatureManifest` and `FeatureNavEntry` are types in `src/shared/featureManifest.ts`, imported with `import type`.
- `FeatureNavEntry = { label, to: { name }, visibility: 'always' | 'signedIn' | 'analytics' | 'administrator', order }`. Today's navigation maps to orders spaced by ten: Home 10 (`home`), Catalog 20, Collection 30, Decks 40, Analytics 50, Admin 60, the shell-owned API Docs link 70, Settings 80 (`accounts`). Ties render by route name.
- Catalog's `requiresSession: true`, which `router.ts` adds today, moves into catalog's own route meta. `router.ts` keeps the not-found route, guards, and focus handling; `AppShell.vue` keeps the brand, account controls, and the API Docs link.
- `src/app/features.test.ts` asserts that every directory under `src/features/` has an `index.ts` with a `feature` export (read with Node's `fs` in Vitest), that route names and paths are unique, that navigation entries name declared routes, and that the glob literal is unchanged.

**Budgets.** `check-bundle-budgets.mjs` keeps the initial budget and the rule that counts the default route (`src/features/home/`) with initial JavaScript, and reads each lazy group from `src/features/<name>/budget.json` (`{ "group": "collection", "gzipBytes": 61440 }`), found by pattern. Today's seven lazy groups move into seven files with unchanged values; home has none. The values stay governed by the main budget requirement.

**Lint.** The entrypoint rule applies to `src/features/*/index.ts` by pattern and allows only type imports, `import()` loaders, and static value imports from an allowlist of modules the router already loads initially: `@/api` and `@/shared/linkTokenHolder` today. Anything else, including a module from the feature itself or a lazy-only shared module such as `@/shared/cards`, fails. The list lives only in `eslint.config.js`, and a test fails when a listed module is not statically reachable from `src/main.ts`, so widening it is a deliberate, reviewed edit that cannot quietly grow the initial bundle. The main collection requirement describes the collection entrypoint as "holding only route records and loader functions"; with the manifest it also holds navigation data. `add-collection-import` modifies that requirement now, so slice C adds the one-phrase correction as a MODIFIED delta in this change only after the import has archived, claiming the requirement through `change:claim`. `scripts/check-boundaries.mjs` gains fixtures proving that the current accounts entrypoint passes, that a new feature's entrypoint is covered, and that an own-feature or `@/shared/cards` value import fails. ESLint's boundary plugin cannot see edges made by `import.meta.glob`, but the glob is a literal that reaches only feature entrypoints, the edge the boundary rule allows, and the collector test pins it.

### Decision 2: Feature Code May Import One API Adapter Module Directly

**Options.**
- **A. Allow `@/api/<module>` beside `@/api` (recommended).** Lint lets feature and app code import any adapter module under `src/api/*.ts` except `generated/**`, `client.ts`, and test files. A new adapter then needs no line in `index.ts`. The barrel stays, frozen; a later change may codemod its 91 importers when no frontend change is building.
- B. Shrink the barrel to `export * from './<module>'` lines. Still one shared line per module.
- C. Keep the barrel as is.

**Recommendation: A.** The spec's boundary is "an app-owned adapter", not "one file"; the generated schema and the transport client stay private. Slice C flips the `check-boundaries.mjs` fixture that today treats `@/api/admin` as a bypass, and rewords the `openapi-fetch` lint message, which names `src/api/index.ts`.

### Decision 3: Backend Test Expectations Live In One File Per Area

**Options for the OpenAPI contract tests.**
- **A. One expectations type per area, discovered by reflection (recommended).** `tests/Grimoire.Server.IntegrationTests/OpenApi/Areas/<Area>OpenApiExpectations.cs` implements `IAppOpenApiAreaExpectations` with `Area`, `PathPrefixes`, `Tag`, `Paths`, `ProblemTypes`, and `CheckOperation(path, method, operation)` for the area's own rules (today's if/else branches: no `security` on session-only areas, a `503` on collection, and so on). Areas follow today's groups: account, admin, analytics, catalog, collection, decks, playtests, sign-in, health. The admin operation table moves to the admin area.
- B. A partial class whose per-area files declare static fields found by naming convention. A misspelled field silently drops out.
- C. JSON expectation files. Loses compile-time checking.

**Recommendation: A.** The generic tests union the paths in ordinal order and compare with the document, require each path to match exactly one area's prefixes, compare tags with that area's tag, call its rule, compare problem types per key, fail on duplicates, and require at least nine areas so a broken discovery cannot pass empty.

**Diagnostics registry tests.** `DiagnosticEventRegistryTests` becomes `partial`: the main file keeps `Events` and the uniqueness test. `DiagnosticEventRegistryTests.Catalog.cs` takes the catalog operations sub-block tests, including the administrator-action and ingestion tests and the catalog shape refusal; `.Collection.cs`, `.Analytics.cs`, `.Decks.cs`, and `.Playtesting.cs` take theirs, unchanged. xUnit treats a partial class as one class, so test names and counts stay the same.

### Decision 4: Stack Verification Loads Feature Check Modules

**Options.**
- **A. `scripts/stack/checks/<feature>.mjs` modules (recommended).** Each exports `checks(context)` returning `[{ name, run }]`. `context` passes what the probes use now: the active profile, the HTTP helpers, `expect`, and `psql`. `verify()` loads every non-test module in the directory in ordinal file-name order at the place the feature probes sit today: after the shell and response-header checks (including the account headers and the `/catalog` refresh check, which stay platform checks) and before `GET /api/health`. Module order (analytics, catalog, collection) changes the printed order of those checks, not their outcomes. The probe tables and gate parsers (`COLLECTION_BROWSER_PROBES`, `checkCollectionGateShapes`, and the rest) move with their tests into `scripts/stack/checks/<feature>.test.mjs`.
- B. Split `stack.mjs` wholesale into modules. Much larger for little extra independence: lifecycle and reset code is rarely edited by features.
- C. Keep one file with per-feature sections.

**Recommendation: A**, for catalog, collection, and analytics, which have probes today. `test:scripts` becomes `node --test "scripts/*/**/*.test.mjs"`.

### Decision 5: Write Sets Are A JSON File Beside Each Change

**Where.**
- **A. `openspec/changes/<name>/write-set.json` (recommended).** JSON needs no dependency, OpenSpec ignores the file, and the archive moves it with the change.
- B. Extra keys in `.openspec.yaml`. Dropped when OpenSpec rewrites the file; needs a YAML parser.
- C. A fenced block in `tasks.md`. Fragile to parse, and `tasks.md` is the most edited file during a build.

The JSON is authoritative once present; a change's prose write set points to it rather than repeating it.

**Shape.**

```json
{
  "phase": "building",
  "owned": [
    "src/backend/Grimoire.Server/Features/Collection/**",
    "src/backend/Grimoire.Server/Features/Catalog/Contracts/ICatalogPrintLookup.cs",
    "src/frontend/src/api/collection*.ts"
  ],
  "shared": ["README.md", "tests/Grimoire.Server.IntegrationTests/OpenApi/AppOpenApiDocumentTests.cs"],
  "exclude": [],
  "eventIds": ["1730-1739"]
}
```

**Declared set.** `(owned − exclude) ∪ shared`. `exclude` subtracts only from `owned`, so a broad owner can yield a list file and still edit it by also sharing it. That is how Decision 15 is written down: 4a owns `tests/Grimoire.Server.IntegrationTests/**`, excludes and shares `AppOpenApiDocumentTests.cs` and `DiagnosticEventRegistryTests.cs`, and excludes the Catalog files the import owns.

**Pattern grammar and overlap.** Three forms: an exact path; `dir/**`; a path whose last segment contains `*`. Overlap is decided conservatively: a subtree overlaps anything beneath it; an exact path overlaps a pattern matching it; two last-segment globs in the same directory overlap unless their literal text before the first `*`, or after the last `*`, proves they cannot meet. The check may report an overlap that cannot happen; it never misses one.

**Waivers.** An `exclude` waives an owned/owned or owned/shared overlap, never a shared/shared one (which needs no waiver).

**Containment for `exclude`.** Proved only when: the exclude is the same exact path; or it is `d/**` and the other pattern lies beneath `d`; or it is a last-segment glob and the other pattern is an exact path it matches; or both are the identical string. Anything else does not waive the overlap. Unit cases include `collection*.ts` against `col*.ts` and `**`.

**Spec requirements.** The check also reads each `building` change's `specs/*/spec.md` and fails when two of them add, modify, remove, or rename a requirement of the same name in the same capability, because a MODIFIED block replaces the whole requirement at archive and the second archive would silently drop the first change's text.

**Phases.** `planned` is checked for form only. `building` claims owned paths, event ids, and requirements. Overlap fails only between two `building` changes, so sequenced changes (4a and `report-engine-coverage`) can both sit on the trunk. Once a change first enters `building` it stays there until it archives, so its event ids and requirement claims stay held; a change built in slices narrows `owned` to the current slice, and to nothing between slices. Only active changes are checked; archived write sets are ignored.

**Code.** A new `scripts/openspec_write_sets.mjs` holds parsing, overlap, the requirement check, the claim command, and the branch diff check, with unit tests in `scripts/openspec_write_sets.test.mjs`. `runGovernanceCheck` calls it after strict validation; `scripts/check_openspec_governance.test.mjs` adds integration cases. `test:openspec-governance` runs both files.

### Decision 6: Claims Go Through The Trunk Checkout

**Options.**
- **A. `pnpm change:claim <name>` (recommended).** It commits every write-set update on the trunk: entering `building`, and narrowing or widening a claim. It runs in the checkout that has the trunk checked out, takes an exclusive claim lock in the repository's common Git directory (separate from the validate-profile lock, so a claim never waits for a validation), refuses any uncommitted change other than that change's `write-set.json`, refuses to move a change whose trunk copy is `building` back to `planned`, runs the write-set checks on the working-tree copies, commits the file on the trunk only on success, and releases the lock. Git lets only one worktree check out a branch, and the lock covers check and commit together, so two claims cannot both pass against the same trunk state.
- B. A pre-commit hook. Hooks are per clone, easily skipped, and would run on every commit.
- C. Rely on running `pnpm check:openspec` by hand. Nothing stops a claim from a stale trunk.

**Recommendation: A.** The guide makes `change:claim` the only way to start or widen a build.

### Decision 7: The Branch Diff Check Reads The Trunk's Write Set

`pnpm check:write-set [--change <name>] [--base <ref>]` finds the merge base with the base (default: the trunk constant in the script), lists changed paths with `git diff --name-status -z --no-renames <merge-base> HEAD` (so a rename is checked under both names), and fails on any path outside the change's declared set. It reads that set from `write-set.json` at the tip of the base, never from the branch, so a branch cannot widen its own claim; a branch edit to its own `write-set.json` fails unless it matches the trunk's copy. The same hole exists for spec requirements, because the change's own directory is always allowed: so the command also runs the same-requirement check with the branch's own deltas against every other change `building` at the trunk tip. Always allowed: the change's own directory (except `write-set.json`) and the three generated contracts. `openspec/specs/**` and the archive directory are not allowed, because archiving happens on the trunk.

It is not part of `pnpm check:openspec` or `pnpm validate`, which also run on the trunk, where no single change applies. Every topic branch is named `change/<name>/<part>` (a slice letter or a sequence number), because branches are kept until the owner retires them and Git cannot hold `change/<name>` beside `change/<name>/<part>`; the command maps the branch to `<name>`. Branches started before this convention (`feat/collection-import`, `claude/switch-bundles-to-compiled-cards-build-9c8a57`) and app-created `claude/*` session branches pass `--change`. CI runs it on pull requests from `change/*` branches as `pnpm check:write-set --change <name> --base origin/<base_ref>` after a full-history checkout. That step only matters once the owner approves pushing; until then the local run is the evidence.

### Decision 8: Generated Contracts Use Git's Built-In `binary` Merge Driver

**Options.**
- **A. `merge=binary` in `.gitattributes` (recommended),** for `src/backend/Grimoire.Server/openapi/grimoire.json`, `src/backend/Grimoire.Server/openapi/grimoire-public.json`, and `src/frontend/src/api/generated/schema.ts`. When both sides changed a file, Git keeps the current side's copy, writes no conflict markers, and leaves the path conflicted. When one side changed it, Git takes that side. The built-in driver needs no `.git/config`, so every worktree and clone gets it.
- B. A custom merge driver that regenerates. Needs per-clone `git config`, and cannot safely run a .NET build mid-merge.
- C. `merge=ours`. Silently keeps one side until the drift check notices.

**Recommendation: A**, plus `linguist-generated=true`, and one root script, `pnpm contract:regenerate`, chaining today's three commands. If someone marks a conflicted file resolved without regenerating, the build drift check and `contract:check` fail, so the mistake cannot reach the trunk through `pnpm validate`. A merge reads the attributes from the receiving branch, so the guide tells branches in flight to merge the trunk as soon as slice A lands. `scripts/contracts/contract-merge.test.mjs` proves the two-sided conflict and the one-sided fast path in a scratch repository.

### Decision 9: Branch Flow, One Validation At A Time, And One Trunk

The guide `docs/development/parallel-changes.md` (new, so the shared development guide is not another hotspot) documents:
1. **Propose on the trunk.** The proposal lands on the trunk with `write-set.json` in `planned`.
2. **Claim.** After owner approval, edit the write set to `building` in the trunk checkout and run `pnpm change:claim <name>`.
3. **Build.** `git worktree add .claude/worktrees/<name>-<part> -b change/<name>/<part> <trunk>`, where `<part>` is the slice letter or `1`, `2`, … for an unsliced change's successive branches. Merge the trunk into the branch often (merge, not rebase, because sibling worktrees may hold its commits).
4. **Merge back.** With the trunk merged in, run `pnpm validate`, `pnpm check:naming`, and `pnpm check:write-set`; regenerate contracts if they conflicted; then `git merge --no-ff change/<name>/<part>` on the trunk with the message "Merge the built `<name>` change", matching the existing history.
5. **Archive** on the trunk. Keep the branch and worktree until the owner approves retiring them, after proving the branch is merged.

**One validate-profile command at a time.** Every stack command that acts on the `validate` profile except `status` and `logs` (so `validate`, `validate-lane`, `restart-gates`, `start`, `stop`, `reset`, `verify`, `catalog-bootstrap`, and the one-shot commands with `--profile validate`) takes one exclusive lock: a directory under the repository's common Git directory (shared by all worktrees) holding the holder's process id, worktree, and a random token. The holder passes the token to its children through `childEnvironment()`, so `validate`'s spawned `validate-lane` children proceed under its lock. Any command without the token refuses with the holder's worktree and process, even in the same worktree. Each process working under the lock registers its process id in the lock directory, and the lock is reclaimed only when the holder and every registered process are gone, so an orphaned `validate-lane` child keeps it held; `runLane` also stops its children when the parent exits. This is a small wrapper in `main()` of `scripts/stack/stack.mjs`, added in slice A as a shared edit, so slice A runs the full `pnpm validate` and records a refused second run.

**Trunk.** `main` is the only trunk (the Repository Owner's decision, 2026-12-01): fast-forward `main` to `migrate/bootstrap-slice-4` (a strict fast-forward today), switch the main checkout to `main` (because `change:claim` runs where the trunk is checked out), and stop committing to `migrate/bootstrap-slice-4`. CI already triggers on `main`. Slice A cannot start until `main` has been fast-forwarded and the main checkout switched (task 1.3), because the trunk is the default base of the diff check and the branch `change:claim` requires.

**Remote.** Recommend pushing the trunk to `origin` so GitHub CI checks every merge, after a scan of the history for local paths and secrets. That is an owner step (task 8.1); this change does not push.

**Hotspots left for later (split on second touch).** When a change has to share one of these with a `building` change, its first slice splits the file the same way instead of writing a prose split: `ArchitectureBoundaryTests.cs` (per-feature area lists, into a partial class), `src/frontend/e2e/accessibility-matrix.e2e.ts` and `src/frontend/e2e/support/*.ts` (per-feature rows), `src/frontend/src/app/<feature>.test.ts` and their fixtures (already per feature, but kept under `src/app/`), `src/frontend/src/api/problem.ts` (per-feature state types), `tests/Grimoire.Server.IntegrationTests/Persistence/PostgreSqlFixture.cs`, `Program.cs`, `Grimoire.Server.csproj`, and `scripts/naming/terms.json`.

### Decision 10: Catalog Contracts Stay As They Are; New Consumers Get Their Own

**What the code shows.** Catalog's contracts are already mostly per consumer: decks use `DeckCatalogCards` and `DeckCatalogImportResolver`, playtesting uses `PlaytestCatalogCards` and `PlaytestCatalogOracleNames`, and `ICatalogPrintLookup` has one consumer, Collection. Decision 15's collision came from 4a owning `Features/Catalog/**` wholesale and from `CatalogModule.cs` and `CatalogPrintLookup.cs`, not from a broad contract.

**Options.**
- A. Split `ICatalogPrintLookup` and the other shared contracts now. Real cost (Collection, Analytics, and Catalog edits while 4a builds), no gain today.
- **B. Rule for new consumers plus a registration hook (recommended).** A new consumer gets a consumer-named contract file and a `Features/Catalog/Internal/<Consumer>Support/**` area that registers itself through `ICatalogSupportRegistration`, declared in a new `Features/Catalog/Internal/Composition/` area and discovered by `CatalogModule` by reflection in ordinal order. Catalog keeps one `IFeatureModule`. `CatalogInternalAreas` gains `Composition`, and the layout test accepts any area ending in `Support`. Existing registrations stay in `CatalogModule` until a change touches them.
- C. Let each support area implement `IFeatureModule`. Breaks the one-module-per-feature architecture rule.

**Recommendation: B.** The write-set `exclude` already covers the narrower problem of a broad directory claim. Slice E adds the `Composition` area and the `<Consumer>Support` rule to the Catalog internal-areas line of `docs/architecture.md`.

### Decision 11: This Change Follows Its Own Rules

Slice A is built on `change/adopt-independent-change-conventions/a`, cut from the trunk once the owner approves the plan, without a claim, because the claim command does not exist yet. It owns only new files, but it makes own-line edits in files 4a's or the import's prose write sets also list: `docs/development/development.md` (both), and `.github/workflows/ci.yml`, `scripts/stack/stack.mjs`, and `scripts/stack/stack.test.mjs` (4a). That is the same kind of additive sharing Decision 15 used, and it needs the owner's explicit exception at task 1.3. After slice A merges, this change's write set is committed through `pnpm change:claim` as `building` with `owned` empty, and the owners of the two building changes get drafted write sets to commit through it themselves. From slice B on, each slice widens `owned` to its own files, builds on `change/adopt-independent-change-conventions/<slice>`, and narrows `owned` back to empty after merging; the change stays `building` until it archives. The schedule against the changes on the trunk today:

| Slice | Files (owned unless marked shared) | Must wait for |
| --- | --- | --- |
| A. Write sets, claims, merge attributes, regenerate command, validate lock, guide | `scripts/openspec_write_sets*.mjs`, `scripts/check_openspec_governance*.mjs`, `scripts/contracts/**`, `.gitattributes`, `docs/development/parallel-changes.md`, `docs/README.md`, `AGENTS.md`; shared: root `package.json`, `.github/workflows/ci.yml` (the write-set step only), `scripts/stack/stack.mjs` (the lock wrapper only), `scripts/stack/stack.test.mjs` (lock tests only), the Contract Regeneration section of `docs/development/development.md` | the owner's trunk decision and sharing exception |
| B. Backend test expectations | `tests/Grimoire.Server.IntegrationTests/OpenApi/**`, `tests/Grimoire.Server.IntegrationTests/Diagnostics/DiagnosticEventRegistryTests*.cs` | 4a (owns `tests/Grimoire.Server.IntegrationTests/**`) and `add-collection-import` slice C |
| C. Frontend registration | `src/frontend/src/app/router.ts`, `src/frontend/src/app/AppShell.vue`, `src/frontend/src/app/features.ts`, `src/frontend/src/app/features.test.ts`, `src/frontend/src/app/session.test.ts` and `src/frontend/src/app/home.test.ts` as their route setup needs, `src/frontend/src/features/*/index.ts`, `src/frontend/src/features/*/budget.json`, `src/frontend/src/shared/featureManifest.ts`, `src/frontend/eslint.config.js`, `src/frontend/scripts/check-boundaries.mjs`, `src/frontend/scripts/check-bundle-budgets.mjs`; shared: the frontend composition text of `docs/architecture.md` | `add-collection-import` slice D |
| D. Stack check modules | `scripts/stack/checks/**`, `scripts/stack/stack.test.mjs`; shared: `scripts/stack/stack.mjs`, root `package.json` (`test:scripts`), the `test:scripts` row of `docs/development/development.md` | `add-collection-import` |
| E. Catalog registration hook | `Features/Catalog/Internal/CatalogModule.cs`, `Features/Catalog/Internal/Composition/**`, `tests/Grimoire.Server.Tests/ArchitectureBoundaryTests.cs`; shared: the Catalog internal-areas line of `docs/architecture.md` | 4a (owns `Features/Catalog/**` and `tests/Grimoire.Server.Tests/**`) |

**The window.** After 4a and `add-collection-import` merge, `report-engine-coverage` is next, and as drafted it owns `src/frontend/**` and both server test projects, then `add-mechanic-glossary` follows. So:
- **Default:** run slices B to E in the window after 4a and `add-collection-import` merge and before `report-engine-coverage` claims. Each is a mechanical move small enough for one sitting, and the glossary then lands on the new structure.
- **Alternative,** if the owner wants `report-engine-coverage` to start first: it claims narrow paths (its own files owned, the list files shared) when it writes its `write-set.json`, and slices B to E proceed beside it. Folding the moves into that change instead is a third option, only with its owner's agreement.

**Sibling plans.** `report-engine-coverage` (navigation link in `AppShell.vue`, list edits in `AppOpenApiDocumentTests.cs` and `stack.mjs`) and `add-mechanic-glossary` (a `RouterLink` in `AppShell.vue`, boundaries and budget script edits, a new OpenAPI area) both have closed plan review and would contradict the new main specs once slices B to D land. AGENTS.md keeps each change's artifacts with its owner, so this change does not edit them. After each of slices B to D merges, the orchestrator hands each affected sibling's owner a pointer naming the tasks to revise, and that change revises and rereviews its own plan before it claims. Right after slice A merges, `add-collection-import` and 4a each get a pointer: merge the trunk soon (for `.gitattributes`), pass `--change` to the diff check, commit the drafted write set through `change:claim`, and, for the import, merge into the trunk first and archive on the trunk afterwards. For the planned changes the pointer carries the narrow-claim guidance.

## Risks / Trade-offs

- [Write sets go stale while a build discovers new files] → `pnpm check:write-set` fails on the branch; the fix is a `change:claim` on the trunk, which the overlap check judges against other builds.
- [Conservative overlap reports a false conflict] → narrow the pattern or add an `exclude`; the grammar is small enough to reason about by eye.
- [`import.meta.glob` hides edges from the ESLint boundary plugin] → the glob is a fixed literal reaching only feature entrypoints, and the collector test pins it.
- [Reflection discovery silently finds nothing] → tests assert a minimum count of areas and check modules.
- [`merge=binary` also applies to rebase and cherry-pick, and only when the receiving branch has the attribute] → the guide says so and tells in-flight branches to merge the trunk after slice A; the drift checks catch an unregenerated file.
- [Moves in slices B to E conflict with branches in flight] → the schedule in Decision 11, enforced by `change:claim` after slice A.
- [The barrel and direct adapter imports coexist for a while] → lint allows both; a later quiet-period codemod can remove the barrel.
- [A requirement-name check misses a semantic clash between differently named requirements] → plan review still reads the other building changes, as AGENTS.md requires today.
- [A crashed validation leaves the lock] → the lock records its process id and is reclaimed when that process is gone.
- [The CI write-set step is unproven while nothing is pushed] → acceptance is a local run with `--change` and `--base`.

## Migration Plan

1. The owner decides the trunk and the slice A sharing exception (task 1.3). Slice A lands on the trunk; then this change's write set, and the two building changes' drafted write sets through their owners, are committed with `change:claim`.
2. Slices B to E land in the window of Decision 11, each claimed with `change:claim`.
3. Rollback is per slice: revert its merge commit. No data or runtime state changes.

## Open Questions

- **Trunk: decided.** The Repository Owner chose `main` on 2026-12-01; `main` was fast-forwarded to `migrate/bootstrap-slice-4` (98ea457c) and the main checkout switched to it the same day.
- Pushing to `origin` remains the owner's (Decision 9, task 8.1).

## Plan Review Evidence

**Round 1 (2026-12-01, independent general-purpose reviewer, read-only, with scratch experiments on Git `merge=binary`, OpenSpec `--strict` with an extra file, and the test-file glob).** 13 material and 11 minor findings. All accepted and incorporated:
- Entrypoint lint would break accounts and home, and home is lazy today → own-feature rule, lazy home manifest, `import()` route components, fixtures (Decision 1).
- Budget script and OpenAPI tag chain are further shared lists → per-feature `budget.json`; tag and area rules move into the area expectations (Decisions 1 and 3; vue and platform deltas).
- `exclude` also subtracted from `shared` → declared set is `(owned − exclude) ∪ shared`, containment defined and conservative (Decision 5; governance delta).
- One phase per change could not claim slice by slice → per-slice claims (Decision 11; tasks 3.1, 4.1, 5.1, 6.1).
- Schedule omitted 4a and the `report-engine-coverage` queue → corrected table and a named window with an alternative (Decision 11).
- Default trunk `main` was wrong today → trunk decision gates slice A (task 1.3).
- Claims were neither enforced nor atomic, and a branch could widen its own claim → `pnpm change:claim` through the trunk checkout; diff check reads the trunk's write set (Decisions 6 and 7; new "Serialized Change Claims").
- Stack loader would load its own tests → non-test modules only (delivery delta).
- New root test escaped the `test:scripts` pattern → moved to `scripts/contracts/`.
- Composition interface placement broke the Catalog layout test → `Internal/Composition/` area (Decision 10); proposal Impact corrected.
- Write sets ignored spec-requirement collisions and allowed `openspec/specs/**` on branches → same-requirement check; specs and archive removed from always-allowed paths.
- Parallel `pnpm validate` runs collide on `grimoire-validate` → validate lock (Decision 9; task 2.7).
- Branch deletion lacked an owner gate → retirement needs owner approval (Decision 9; task 8.2).
- Minor: status lines, CI step arguments, attributes on the receiving branch, archived write sets, verifier placement, one-time-move text moved to tasks, exact slice C files, docs per slice, JSON authority, branch naming for existing branches, placement of administrator and ingestion diagnostics tests. All incorporated.

**Round 2 (2026-12-01, same reviewer, rereview of the revision).** All round-1 findings confirmed addressed; 4 material and 10 minor new or remaining findings. All accepted and incorporated:
- Slice A's claim and proof tasks could not run before slice A's code was on the trunk → slice A builds without a claim on `change/<name>/a`; claims and proofs moved after its merge (Decision 11; tasks 2.10 to 2.12).
- Kept per-slice branches collided on `change/<name>` → `change/<name>/<slice>` for every slice of a sliced change, mapped back by the diff check (Decision 7; governance delta).
- A branch could still add requirement claims → the diff check runs the same-requirement check with the branch's deltas against the trunk's other building changes (Decision 7; governance delta).
- Sibling plans would contradict the new specs → pointers to their owners after slices B to D, and to the import now (Decision 11; tasks 2.13, 3.7, 4.11, 5.7).
- Minor: named `<feature>Routes` exports stay; entrypoint allowlist instead of any `@/shared/**`; `stack.test.mjs` in slice A; home has no budget group; the lock covers every validate-profile command; the claim holds a lock across check and commit; waiver wording covers owned/shared; slice E docs line; trunk operations in task 1.3; the import merges before archiving.

**Round 3 (2026-12-01, same reviewer).** All round-2 findings confirmed resolved; 1 material and 6 minor findings. All accepted and incorporated:
- The validate-profile lock could not let `validate`'s spawned `validate-lane` children through, let two sessions in one worktree run together, and missed `validate-lane`, `catalog-bootstrap`, and the one-shot commands → token-based re-entrancy through `childEnvironment()`, coverage of every validate-profile command except `status` and `logs`, refusal regardless of worktree, and a full `pnpm validate` with a recorded refused second run for slice A (Decision 9; governance delta; tasks 2.7 and 2.10).
- Minor: slice A's sharing with 4a's and the import's listed files stated honestly and made an owner exception (task 1.3); drafted write sets handed to their owners instead of written into their directories; 4a added to the pointers; worktree paths `<name>-<part>`; every topic branch `change/<name>/<part>`; the allowlist kept in lint with a reachability test, and the collection entrypoint wording corrected after the import archives (task 4.12); `change:claim` handles every write-set update with its own lock; CI wording and the Migration Plan updated.

**Round 4 (2026-12-01, same reviewer).** All round-3 findings confirmed resolved; 1 material and 3 minor findings. All accepted and incorporated:
- A sliced change returning to `planned` between slices dropped its requirement and event id claims (task 4.12 made it concrete) → once `building`, a change stays `building` until it archives, with `owned` narrowed to nothing between slices (governance delta; Decisions 5, 6, 11; tasks 2.2, 2.11, and each slice's first and review tasks).
- Minor: the old `change/<name>` form removed from the proposal, the TL;DR, and the merge command; the proposal names task 4.12's later MODIFIED requirement; processes under the validate-profile lock register themselves, and the lock is reclaimed only when all are gone (governance delta; Decision 9; task 2.7).

**Round 5 (2026-12-01, same reviewer, closing).** All round-4 findings confirmed resolved, with `planned` and `building` wording consistent across the artifacts. Two minor findings, both incorporated: `change:claim` refuses a `building` to `planned` rewrite (governance delta; Decision 6; task 2.4), and task 4.12 no longer asks for a separate claim. **No further material feedback; plan review is closed.**

**Owner approval (2026-12-01).** The Repository Owner approved the plan and the slice A sharing exception of Decision 11, and chose `main` as the trunk.

## Implementation Evidence

**Slice A (2026-12-01, branch `change/adopt-independent-change-conventions/a`).**

- Tests: `pnpm test:openspec-governance` 119 pass (write sets, claims, branch check, governance integration); `scripts/contracts/contract-merge.test.mjs` 3 pass (two-sided conflict without markers, one-sided fast path, attributes present); `scripts/stack/stack.test.mjs` 199 pass, including the validate-profile lock cases of task 2.7, and passing while a real validation holds the lock.
- `pnpm validate`: passed (exit 0, 10m30s wall clock: dotnet 9m38s, frontend 5m08s, stack 3m52s including the clean-volume Compose start, verify, restart gates, and stop). After the review fixes, a second full run passed too (exit 0, 8m41s), and the lock directory was gone after each run.
- Refused second run: while that validation ran, `node scripts/stack/stack.mjs validate` in a second worktree of the same clone exited 1 with "Refusing: the grimoire-validate stack is in use by `validate` (process 67117) in worktree …/trusting-neumann-b7e20d; wait for it to finish (lock: …/.git/grimoire-validate-profile.lock)", and `reset --profile validate` there refused the same way while `status --profile validate` ran; the validation continued and passed.
- `pnpm check:openspec`, `pnpm check:docs`, and `pnpm check:naming` pass.

**Implementation review (independent general-purpose reviewer, read-only, with scratch-repository experiments).** Round 1: 2 material and 5 minor findings.

- Material: the CI `fetch-depth` expression `&& 0 || 1` always gave 1, so `origin/<base>` was missing on `change/*` pull requests → string operands `'0'`/`'1'`.
- Material: the existing `stop --profile validate` tests spawned `stack.mjs` against the real lock, failing while any validation ran and briefly blocking real runs → `GRIMOIRE_VALIDATE_LOCK_DIR` override set to a scratch directory by those tests, documented in the guide as test-only.
- Minor, fixed: the requirement parser was stricter than OpenSpec's (case, spacing, bullet REMOVED, dashless FROM/TO); the claim lock was not atomic (now built aside and renamed in, reclaimed through a checked tombstone, unreadable holder refused); a missing base was reported as a missing write set, and the success line implied uncommitted edits were checked; test gaps for `declaresPath`, exclude plus shared on a branch, renames onto undeclared paths, and a missing base.
- Minor, accepted: a three-way race when reclaiming a stale validate lock (three commands at once on a stale lock); the displaced holder's lanes fail to re-enter rather than share the stack silently.

Round 2 confirmed every fix and raised two minor points (the override's visibility; a case-sensitive requirement header), both fixed. **No material findings remain; the slice A implementation review is closed.**

**After the merge (2026-12-01, tasks 2.11 to 2.13).**

- Claims on `main`, each through `pnpm change:claim`, unsigned, holding only its `write-set.json`: this change `building` with `owned` empty (ef758a3e); `switch-bundles-to-compiled-cards` (56aa0e36, claimed by its orchestrator from the drafted set plus its amendment 16ad8c41's `tests/Fixtures/playtest/e2e-seed/**` and shared `src/frontend/e2e/support/stack.ts`; widened through the claim command at 77cc164a with shared `Grimoire.Server.csproj`); `add-collection-import` (273deb28, from the draft with `stack.ts` excluded and shared, plus the two sibling `proposal.md` pointer notes as shared, which its owner approved in its task 1.3). `pnpm run check:openspec` passes on `main`.
- `pnpm check:write-set --base main` on each branch: `add-collection-import` on `feat/collection-import`, 67 committed changed paths inside the declared set; `switch-bundles-to-compiled-cards` on `claude/switch-bundles-to-compiled-cards-build-9c8a57`, 92. Before the import's claim, the previewed check had failed that branch on the two sibling proposal edits, which its claim now declares.
- Pointers handed over: the drafts and Decision 11 pointers went to the 4a build session and its orchestrator, and to the session that proposed the import, and live in the orchestrating session's notes as `write-set-drafts-and-pointers.md`; the narrow-claim pointer for `report-engine-coverage` and `add-mechanic-glossary` is in the same note for their owner.

**Slice D (2026-12-02, branch `change/adopt-independent-change-conventions/d`).**

- Claim: `owned` widened to `scripts/stack/checks/**` and `scripts/stack/stack.test.mjs`, with `scripts/stack/stack.mjs`, `package.json`, and `docs/development/development.md` shared, through `pnpm change:claim` on `main` (2483198a, unsigned). No other `building` change held these paths.
- Baseline (task 5.2): `pnpm reset --profile validate` then `pnpm verify --profile validate` on `main`: 29 of 29 checks passed.
- Move (task 5.3): the catalog, collection, and analytics probes, tables, and shape parsers moved into `scripts/stack/checks/{catalog,collection,analytics}.mjs`, each exporting `checks({ baseUrl, fetch, expect, psql })`. `verify()` loads the modules before its first check, right after the account response-header checks, in ordinal file-name order, skipping `*.test.mjs`; a module without a `checks` function, a malformed list or entry, or a repeated name across modules fails, naming the module or modules. `verify()`'s own `check` helper also fails a name an earlier check already took, so a feature check cannot reuse a platform check's name. `checkShapeRows` is exported for the modules. The context is what the probes use (`baseUrl`, `fetch`, `expect`, `psql`) rather than the whole active profile. The moved tests live in `scripts/stack/checks/<feature>.test.mjs`; their source-text assertions became behavioral runs of `checks(context)` against a fake `fetch` and `psql`, with one failing response per `expect`. The `/api/openapi` collection-path assertion stays with the platform checks in `stack.test.mjs`, which also gains the loader tests.
- Glob (task 5.4): `node --test "scripts/*/**/*.test.mjs"` selects exactly the 15 files the explicit list held at slice D's start (the 14 counted while surveying plus `scripts/contracts/contract-merge.test.mjs`, which slice A added) and the three new `scripts/stack/checks/*.test.mjs`, and nothing directly under `scripts/`. `GRIMOIRE_SKIP_DOCKER_TESTS=1 pnpm test:scripts`: 465 tests, 462 pass, 0 fail, 3 skipped.
- After (task 5.5): reset then verify on the branch: 29 of 29 passed with the same 29 check names. The one order change is the designed one: the two analytics checks now run before the catalog and collection checks, at the same place.
- `pnpm validate` on the branch after the review fixes: the dotnet lane (22m00s) and the stack lane (3m53s, with `test:scripts`, the image build, and the clean-volume start, verify, restart gates, and stop) passed. The frontend lane failed one Playwright case, `catalog-journeys.e2e.ts` "the filters dialog applies filters…" on desktop-1440 only, which waits for the first list response carrying `types[]` and can capture the Instant-only request sent before Red applies (it returned Brazen Borrower, whose card-level type line is its creature face); slice D touches nothing under `src/frontend` or `src/backend`. The same run's mobile-390 case passed, and `node scripts/stack/stack.mjs validate-lane frontend` rerun passed (841 passed, 1 skipped). An earlier attempt failed once in `src/app/rulesSupport.test.ts` under load and passed 3 of 3 runs alone. The e2e race is handed to its own session as a follow-up.
- Final gate after merging `main` with the built `add-mechanic-glossary` change (e6532291) into the branch: `pnpm validate` passed the frontend lane (e2e 5m34s) and the stack lane (`test:scripts`, the image build, and the clean-volume start, verify, restart gates, and stop). The dotnet lane failed one integration test in each of two runs while the machine's load average stood at 11 to 15 on 14 cores: `APricingRefreshAtOrBeforeTheCaptureIsNotReported(-3)`, then `ReadinessCapsACatalogProbeThatNeverAnswers` (6.3 s against a 4 s cap). Each class passed alone, and a third `validate-lane dotnet` run passed (7,142 total, 7,130 passed, 0 failed, 12 skipped). `check:naming`, `check:openspec`, and `check:write-set --base main` (12 committed changed paths inside the declared set) pass.
- `pnpm check:naming`, `pnpm check:docs`, and `pnpm check:openspec` pass.

**Slice D implementation review (independent code reviewer, read-only, with scratch-copy mutation runs).** Round 1: 2 material and 3 minor findings.

- Material: a `stack.test.mjs` assertion still pinned `restart-gates.test.mjs` in the old explicit `test:scripts` list, so `pnpm test:scripts` (and CI and the `validate` stack lane) failed → it now asserts the glob and that the glob selects the file.
- Material: six `expect` lines lost coverage when the source-text asserts became behavioral tests (deleting any left every test green) → each check test now has a table with one failing response per `expect`.
- Minor, fixed: a feature check reusing a platform check's name was not caught → the `check` helper's repeat guard.
- Minor, recorded: the context is narrower than "the active profile"; the glob evidence above, with the 15-file count.

Round 2 removed each of the 21 `expect` lines across the seven feature checks in a scratch copy, and every removal failed its module's test; removing the repeat guard failed its test. **No material findings remain; the slice D implementation review is closed.**

**After the slice D merge (2026-12-03, task 5.6).** With `main` merged in again after the glossary archive (135a1542) and the analytics fixture fix (69686d2a), neither touching slice D's paths, `test:scripts` (465 tests, 0 fail), `check:write-set --base main`, `check:naming`, and `check:openspec` passed; the branch merged into `main` as cf9f1710, and `pnpm change:claim` narrowed `owned` and `shared` back to empty at e7dcf184, both unsigned.

**Slice B (2026-12-03, branch `change/adopt-independent-change-conventions/b`).**

- Claim: `owned` widened to `tests/Grimoire.Server.IntegrationTests/OpenApi/**` and `tests/Grimoire.Server.IntegrationTests/Diagnostics/DiagnosticEventRegistryTests*.cs` through `pnpm change:claim` on `main` (7d4872cb, unsigned). No `building` change held these paths; 4a, the import, and the glossary had archived.
- Areas (task 3.2): `IAppOpenApiAreaExpectations` and ten area files under `OpenApi/Areas/`: the nine of Decision 3 plus `rules`, the `/app-api/rules` mechanic glossary area that `add-mechanic-glossary` added after this plan, which keeps its Playtests tag. The files were generated from the old test's data, and a mechanical comparison found the same 59 paths, the same 290 problem-type keys with the same types in the same order, the same rules support constant, and the same six admin operation rows. Each area's `CheckOperation` reproduces its branch of the old if/else chain; the old catch-all `else` (any other path is Health) became the `health` area owning `/health`, so an unowned path now fails instead of passing as Health, and prefixes match only at a `/` boundary.
- Contract (task 3.3): `AppOpenApiAreaContract` discovers the area classes in the `Areas` namespace by reflection, in ordinal type order, and its checks answer one message per failure, naming the area types involved. The three generic tests (`DocumentCovers…`, `EveryOperationCarriesItsAreaTag`, `AppApiProblemResponsesNameTheirProblemTypes`) keep their names and assert no failures. The stated minimum is ten areas, not the nine the task text names, because of the `rules` area. Instead of temporary edits, `AppOpenApiAreaContractTests` keeps 17 permanent tests that feed synthetic areas and documents to each check and assert the exact message: too few areas, a document path no area declares, a declared path the document lacks, a repeated or out-of-order document path, a path matching no area or two, overlapping prefixes, a path declared twice or outside its prefixes, a wrong tag, a broken area rule, a problem key declared twice or for another area's path, and problem types that differ. A temporary edit of the real collection area (a wrong tag, a dropped path, a dropped problem key) failed with those messages and was reverted.
- Diagnostics (task 3.4): `DiagnosticEventRegistryTests` is a `partial` class; the main file keeps `Events` and the uniqueness test, and `.Catalog.cs`, `.Collection.cs`, `.Analytics.cs`, `.Decks.cs`, and `.Playtesting.cs` hold their blocks. Their bodies, joined, equal the old body line for line apart from blank lines (967 non-blank lines).
- Names and count (task 3.5): against `main`'s build, the `OpenApi` namespace went from 25 tests to 42, all 17 additions in `AppOpenApiAreaContractTests`, with no test removed or renamed; the `Diagnostics` namespace stayed at 62 with the same names, the registry class at 26. The two namespaces pass (104 tests).
- `pnpm validate` on the branch: passed (exit 0, 10m26s: dotnet 9m35s, frontend e2e 5m17s, stack 3m14s with `test:scripts`, the image build, and the clean-volume start, verify, restart gates, and stop). The review fixes were rebuilt during that run, so after committing them `validate-lane dotnet` ran again on the committed code: 7,159 tests (`main`'s 7,142 plus the 17 new), 7,147 passed, 0 failed, 12 skipped. `dotnet format --verify-no-changes`, `check:naming`, and `check:write-set --base main` (23 committed changed paths inside the declared set) pass.

**Slice B implementation review (independent code reviewer, read-only, with mechanical comparisons against `main`).** Round 1: no blocking defect, one spec-compliance finding, and three minor ones.

- Fixed: the discovery test pinned the full list of areas, so adding an area would have meant editing a second contract test file, against the "Add a new area" scenario → it now asserts ordinal order, at least the minimum, and today's ten as a subset.
- Minor, fixed: a document that repeated a path passed silently (the one way the new path check was weaker than the old list equality) → a fallback message names the repeated path, with a test; a redundant ordering; the `DeclaresAll` comment now says the statuses must appear in order.
- Recorded: ten areas rather than nine, permanent synthetic tests instead of temporary edits, and the +17 test count, above.

Round 2 confirmed each fix and left one wording nit in a failure message. **No material findings remain; the slice B implementation review is closed.**

**After the slice B merge (2026-12-03, task 3.6).** With `main` merged in again (3b004320; what had landed since the claim, the catalog filters e2e fix and two plans with their claims, touches no backend, test, or OpenAPI file), `check:write-set --base main` and `check:openspec` passed; the branch merged into `main` as 923f034d, and `pnpm change:claim` narrowed `owned` back to empty at 999f7952, both unsigned.

**Slice C (2026-12-03, branch `change/adopt-independent-change-conventions/c`).**

- Claim (task 4.1): `owned` widened to slice C's files, with each `src/frontend/src/features/<name>/index.ts` and `budget.json` listed by name (the write-set grammar allows `*` only in the last segment), and `docs/architecture.md` shared, through `pnpm change:claim` on `main` (17b271ff). Two later widenings went through the same command: `src/frontend/src/features/collection/productEvents.test.ts` (aa0361e3), whose `eslint-disable` for `@/api/productEvents` Decision 2 made unused, and `src/frontend/src/app/admin.test.ts` (2276d12e) for the review fix below. All unsigned; no `building` change held these paths.
- Baseline (task 4.2), from a release build of `main` at the claim: initial 62,931 bytes gzip; catalog 29,247, accounts 16,321, admin 21,020, collection 28,681, decks 26,990, analytics 6,772, playtest 15,826, glossary 11,585. Rendered primary navigation for an administrator without analytics: Home, Catalog, Rules Support, Glossary, Collection, Decks, Admin, API Docs, Settings (pinned then by `src/frontend/src/app/admin.test.ts`); Analytics sits after Decks for a user with the capability.
- Manifests (tasks 4.3 to 4.5): nine features, not the eight this plan counted, because `add-mechanic-glossary` added `glossary`. Two navigation entries postdate Decision 1's table, so their orders fill the gaps without moving any other: Rules Support 22 (catalog) and Glossary 25. `playtest` declares no entry. Every route component is an `import()` loader; home's view is a lazy `import('./HomeView.vue')`, and catalog carries `requiresSession` on all six records, the `/catalog` redirect included, as the router's map did. `src/frontend/src/app/features.ts` exports `featureProblems`, which `features.test.ts` runs on the real glob and on synthetic sets for each failure the requirement names (a duplicate route name or path naming both features, an entry naming no route, a missing or malformed manifest, a static component), plus a repeated entry for one route and a trailing-slash path; production tree-shakes it.
- Budgets (task 4.6): eight `budget.json` files, not seven, with unchanged values (glossary's 40,960 included); the script finds them by pattern, refuses a malformed or repeated group and one in `home`, and keeps the initial budget and the default-route rule. A reviewer's scratch experiment added `src/features/imports/` with an `index.ts`, a view, and a `budget.json`, touching no app file: lint, build, and the budget check passed and reported an `imports` group, and the entry rendered.
- Lint (task 4.7): the entrypoint rule selects `src/features/*/index.ts`; its allowlist `entrypointValueImports` (`@/api`, `@/shared/linkTokenHolder`) lives only in `src/frontend/eslint.config.js`. The boundary policy refuses `src/api/client.ts` and adapter tests from outside `src/api` and allows any other adapter module. `check-boundaries.mjs` now rejects 14 path bypasses, 13 entrypoint imports, and 4 dynamic sources, and allows 15 seams: the accounts and home entrypoints pass, a new feature's entrypoint is covered both ways, own-feature and `@/shared/cards` value imports and an allowlisted re-export fail, `@/api/admin` and `@/api/productEvents` are allowed, and `@/api/client` and an adapter test are refused.
- Reachability and docs (task 4.9): `features.test.ts` fails when an allowlisted module is not reachable by static imports from `src/main.ts`, walking past no feature entrypoint; adding `@/shared/cards/presentation` to the allowlist failed it. `docs/architecture.md` describes the composition, and its validation row gained the glossary's 40 KiB budget, which it had missed.
- Delta (task 4.12): the MODIFIED "Collection Experience" differs from the main requirement by one phrase ("route records, loader functions, and its feature manifest"); `pnpm check:openspec` (the repository's pinned OpenSpec, strict) passes, with no requirement clash against the other `building` changes.
- Task 4.11 is not applicable: `report-engine-coverage` and `add-mechanic-glossary` both archived before this slice, so there is no plan left to revise.
- Checks (task 4.8): `pnpm validate` on the branch passed (exit 0, 10m39s: dotnet 9m35s with 7,159 tests and 0 failed, frontend e2e 5m17s, stack 3m24s). After the review fixes, `validate-lane frontend` on ee99de64 passed (873 Playwright tests, 1 skipped), and `pnpm frontend:check` passed apart from one `rulesSupport.test.ts` heading timeout at load average 18 to 22. That file is intermittent on `main` under load too: it then passed 3 of 3 alone, and the full unit suite passed 1,419 of 1,419. The release budget report after the change: initial 63,578 bytes gzip (+647: the nine manifests, their glob keys, and the collector; no module namespace objects, and `featureProblems` is tree-shaken); every lazy group within 30 bytes of the baseline. The pinned navigation test passed unchanged on f0dbeb22, so the rendered order matches task 4.2. The review fix then replaced that pin with a list derived from the manifests plus relative-order checks.

**Slice C implementation review (independent code reviewer, read-only, with lint probes and a scratch new-feature experiment).** Round 1: 2 material and 4 minor findings.

- Material: `admin.test.ts` pinned the full navigation list, so the new-feature experiment failed it, against "adding … navigation entries edits no file outside that feature" → it derives the list from `featureNav` and keeps relative-order checks (Home first, Admin before API Docs before Settings), with `owned` widened for it.
- Material: task 4.2's baseline and the 4.1 and 4.12 evidence were ticked but not recorded → this block.
- Minor, fixed: a stale order comment in `featureManifest.ts`; two navigation entries for one route were accepted (duplicate `:key`) → refused; `/x` and `/x/` were not caught as one path, and an empty child path is now inherited rather than claimed; the reachability walker's single-quote limit is documented (it can only fail falsely).

Round 2 confirmed each fix, and the new-feature experiment then passed lint, build, the budget check, and the navigation tests with no app-file edit. **No material findings remain; the slice C implementation review is closed.**

**After the slice C merge (2026-12-03, task 4.10).** With `main` merged in again (666414a0; what had landed since the claim, `track-and-shorten-validation` and `speed-up-mechanic-glossary` slice A with their claims, touches no slice C path), lint, typecheck, `check-boundaries.mjs`, `check:write-set --base main` (31 committed changed paths inside the declared set), and `check:openspec` passed; the branch merged into `main` as 39b4dad1, and `pnpm change:claim` narrowed `owned` and `shared` back to empty at fa0845f1, both unsigned.

**Slice E (2026-12-03, branch `change/adopt-independent-change-conventions/e`).**

- Claim (task 6.1): `owned` widened to `CatalogModule.cs`, `Features/Catalog/Internal/Composition/**`, `tests/Grimoire.Server.Tests/ArchitectureBoundaryTests.cs`, and `tests/Grimoire.Server.IntegrationTests/Catalog/Composition/**`, with `docs/architecture.md` shared, through `pnpm change:claim` on `main` (7df3af29, unsigned). No `building` change held these paths; 4a had archived. The integration test path is beyond the slice table in Decision 11: `Grimoire.Server.Tests` cannot see server internals (only the integration tests are in `InternalsVisibleTo`), so a probe that implements the internal interface lives there.
- Hook (task 6.2): `Internal/Composition/ICatalogSupportRegistration.cs` declares the internal interface, and `CatalogSupportRegistrations` creates each concrete, closed implementation in an assembly (non-public constructors included) in ordinal full-name order and applies it. `CatalogModule` makes one call, last, over the server assembly; no existing registration moved, and the server declares no registration yet.
- Architecture (task 6.3): `CatalogInternalAreas` gains `Composition`, and the layout check also admits an area whose name ends in `Support` with a non-empty consumer name. New probes: `Composition`, `ImportsSupport`, and `ImportsSupport.Reading` are admitted; `Support`, `SupportImports`, `ImportsSupporting`, and `InternalSupport` are refused; the existing probes for an unlisted area (`Search`, `RulesExtra`) and a loose `Catalog.Internal` type still hold. `CatalogSupportRegistrationsLiveInSupportAreas` requires every registration type in the server to sit in a `<Consumer>Support` area. `CatalogSupportRegistrationTests` (integration project) proves that two probe registrations, declared out of order with private constructors, are applied in ordinal order, that abstract and open generic types are skipped, and that composing `CatalogModule` applies every server registration last, in full, and without registering a service type the module itself registers.
- Docs (task 6.4): the Catalog line of `docs/architecture.md` names the `Composition` area and the `<Consumer>Support` rule.
- Checks: `pnpm validate` on the branch passed (exit 0, 13m37s: dotnet 12m06s with 7,163 tests and 0 failed, frontend e2e 6m10s, stack 4m16s). The review's shadowing guard, a test-only change, was then built, formatted, and run on its own (3 of 3); a scratch `ScratchSupport` registration that re-registered `ICatalogPrintLookup` failed it, and was removed. `dotnet format --verify-no-changes`, `check:naming`, `check:openspec`, and `check:write-set --base main` pass.

**Slice E implementation review (independent code reviewer, read-only, with scratch experiments).** Round 1: no material findings, two minor ones, and four nits. A scratch `Internal/ImportsSupport` area with its own contract and registration, editing neither `CatalogModule.cs` nor the architecture tests, passed every architecture and registration test and resolved through `CatalogModule` composition; the same registration in `Reading`, `Composition`, or an unlisted `Imports` area failed; and dropping the ordering, either `Support` clause, the open-generic filter, or (with the scratch area present) the hook call each failed a test.

- Minor, fixed: nothing stopped a support area from replacing or hiding a registration `CatalogModule` already makes (the hook runs last, so the last `AddSingleton` would win and a `TryAdd` would be skipped) → `CatalogModuleAppliesTheServerRegistrationsLastWithoutShadowingItsOwn`, which replaced the weaker composition test.
- Minor, recorded: with no server registration yet, no test fails if `CatalogModule` stops calling the hook; the composition test above fails as soon as the first registration exists, and the first consumer's own resolve test would too.
- Nits, recorded: a `struct` implementation would be skipped silently (registrations are classes by convention); "ordinal type-name order" sorts by full name, namespace included, as the design says; a registration whose only constructor takes parameters throws at startup, loudly.

**No material findings remain; the slice E implementation review is closed.**

**After the slice E merge (2026-12-03, task 6.5).** With `main` merged in again (147dfd74; what had landed since the claim, `speed-up-mechanic-glossary` slice C, edits `Internal/RulesSupport`, not a slice E path), the build, the architecture and registration tests, `check:write-set --base main` (9 committed changed paths inside the declared set), and `check:openspec` passed; the branch merged into `main` as fc17b502, and `pnpm change:claim` narrowed `owned` and `shared` back to empty at 56dfc7c7, both unsigned.

**Closeout review (2026-12-03, task 7.2: two independent reviewers on the trunk at e2ab11f9, one for the governance and stack tooling, one for the code slices and their delta specs).** Round 1: no material findings from either lane.

- Governance lane: `pnpm test:openspec-governance` 119 of 119, `test:scripts` 537 (534 passed, 3 Docker-only skipped), `check:openspec`, `check:docs`, and `check:naming` passed; every requirement and scenario of the `openspec-change-governance` and `delivery-and-operability` deltas has an implementation and a test, the named claim commits each change one `write-set.json`, none of the change's commits is signed, and the ADDED names collide with no main requirement.
- Code lane: the backend build, 71 OpenAPI, diagnostic, and Catalog composition tests, 77 architecture tests, frontend lint, typecheck, `check-boundaries.mjs`, the manifest and navigation tests, and the release budget check passed; no main requirement contradicts the shipped code (the API boundary already says "an app-owned API adapter", and the payload requirement's eight groups match the `budget.json` files), and the MODIFIED "Collection Experience" differs from the main requirement by the one phrase.
- Minor, fixed on `change/adopt-independent-change-conventions/closeout` (claim 3252f8cb): the frontend delta's closing "Vue Router SHALL still own navigation…" sentence, change narrative that repeats an existing requirement, is dropped; four `docs/architecture.md` lines that still said the decks, analytics, playtest, and glossary entrypoints hold only route records now name the manifest; `featureManifest.ts` no longer lists today's orders, which a new entry would make stale; the `parallel-changes.md` TL;DR says the lock covers stack commands and that the performance clients other than the glossary's do not take it; and `development.md` lists `change:claim` and `check:write-set`.
- Open before archive: tasks 8.1 and 8.2, the owner decisions, which the archive needs settled. The owner answered both on 2026-12-03 (push `main` after the archive; retire the merged slice branches and worktrees), recorded in tasks.md.
- Minor, recorded: the "Both sides added operations" scenario's regeneration half (`pnpm contract:regenerate` producing both operations) is proven by the generator plus `validate`'s contract drift checks rather than by a merge test; "The support registration is discovered" stays vacuous until the first registration (slice E review); `RulesSupport`, a read-model area, also matches the `Support` suffix, which the spec allows; `change:claim` checks the checked-out branch before taking its lock, harmless because only one checkout can hold `main`; the verify list in `development.md` still names today's feature probes, and the long OpenAPI test name lists the areas before `rules`, both kept for name stability.

Round 2 (code-lane reviewer) confirmed the fixes and found the first TL;DR wording wrong: `scripts/perf/glossary/perf.mjs` does take the lock, because it restarts `web` → the TL;DR and this record now name the glossary's client as the exception. **No material findings remain; the closeout review is closed.**

**Trunk gate (2026-12-03, task 7.1).** On `main` at e2ab11f9, every slice merged, `pnpm validate` ran at load average 47.6: the frontend lane (e2e) and the stack lane (`test:scripts`, the image build, and the clean-volume start, verify, restart gates, and stop) passed, and the dotnet lane failed 75 tests, every one in the analytics PostgreSQL collection, all with one fixture error: `PostgreSqlFixture` could not start because the port it chose answered with HTTP (`Received unknown response H for SSLRequest`), another process's server on that port. `validate-lane dotnet` on the same commit then passed: 7,177 tests, 7,165 passed, 0 failed, 12 skipped, and the four pending-model checks. `pnpm check:naming` and `pnpm run check:openspec` passed. The closeout branch adds only documentation, a code comment, and one spec sentence after that commit.
