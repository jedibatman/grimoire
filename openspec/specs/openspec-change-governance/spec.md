# OpenSpec Change Governance

## Purpose

Define the repository's current OpenSpec authority, pinned validation toolchain, retired planning freeze, review and concurrency gates, and archive semantics.
## Requirements
### Requirement: Repository-pinned OpenSpec CLI
The repository SHALL pin pnpm exactly to 10.17.1 through Corepack-compatible package metadata and SHALL pin `@fission-ai/openspec` exactly to 1.4.1 in the frozen lockfile. Governance validation SHALL read the repository-local OpenSpec package metadata, execute that package's declared JavaScript bin with the current Node executable, and fail before artifact validation when the package/bin is missing, either version drifts, or execution would rely on a global binary.

#### Scenario: A fresh checkout installs governance tooling
- **WHEN** Corepack-provided pnpm 10.17.1 installs dependencies from the frozen lockfile
- **THEN** governance resolves and executes OpenSpec 1.4.1 from the repository-local package without relying on global `PATH`

#### Scenario: The resolved CLI version drifts
- **WHEN** the governance checker observes a missing CLI or any version other than 1.4.1
- **THEN** it exits nonzero before validating changes or specs

#### Scenario: A matching global CLI masks a missing local dependency
- **WHEN** a global OpenSpec 1.4.1 is on `PATH` but the repository-local package or declared bin is absent
- **THEN** governance fails before validation and never executes the global binary

#### Scenario: The package manager drifts
- **WHEN** the governance command observes a pnpm version or package-script user agent other than 10.17.1
- **THEN** it fails with instructions to use the pinned Corepack toolchain

### Requirement: Strict validation of every OpenSpec authority
The repository SHALL expose one deterministic governance command that validates every active change and every main spec strictly and non-interactively, and CI SHALL run that command independently of application jobs.

#### Scenario: An active change or main spec is invalid
- **WHEN** strict validation reports any invalid active change or main capability
- **THEN** the local governance command and CI governance job fail

#### Scenario: No main specs exist before first archive
- **WHEN** strict main-spec validation reports no items to validate and exits successfully
- **THEN** the governance command continues successfully rather than fabricating a main capability

### Requirement: OpenSpec-only structured-work authority
The repository SHALL use bounded OpenSpec changes as the only authority for active scope, requirements, design, tasks, and task status; after normal sync, main OpenSpec specs SHALL be normative current capability authority. The retired planning files SHALL stay deleted and SHALL NOT be recreated, copied, or cited as authority.

#### Scenario: New structured work is proposed
- **WHEN** work needs active requirements, design, tasks, or status tracking
- **THEN** it is created in a bounded `openspec/changes/**` change rather than a bespoke owner plan or roadmap ledger

#### Scenario: Current implementation evidence conflicts with a synced capability
- **WHEN** code, tests, generated contracts, or runtime evidence disagrees with a main spec
- **THEN** the mismatch is treated as a defect, incomplete change, or explicit new OpenSpec proposal rather than settled by editing a current document or reviving retired planning prose

### Requirement: Reviewable bounded execution
An OpenSpec change SHALL be nontrivial when it affects behavior, a public contract, schema/data, security/identity, architecture/dependencies, CI/governance, or a multi-file migration; typo-only, formatting-only, link-only, and mechanical current-state corrections with no requirement/task effect SHALL be trivial. Every nontrivial change SHALL receive at least one independent plan reviewer before apply and at least one independent implementation/evidence reviewer before archive, SHALL add targeted lanes when its approved design requires them, SHALL fix and rereview material findings to closure, SHALL assign explicit disjoint ownership to concurrent contributors, and SHALL commit independently valid slices with their task status and required evidence together.

#### Scenario: A nontrivial change becomes apply-ready
- **WHEN** its artifacts are complete
- **THEN** independent plan review has no remaining material feedback before implementation begins

#### Scenario: Concurrent work is assigned
- **WHEN** multiple contributors work on one change
- **THEN** each has named disjoint file, feature, or aggregate ownership and the orchestrator alone updates shared task ledgers and commits

#### Scenario: A coherent slice passes its gates
- **WHEN** its implementation, tests, and required review evidence are complete while later tasks remain
- **THEN** the slice and its checkbox state are committed without waiting for an oversized changeset

### Requirement: Explicit archive semantics
An enduring capability change SHALL archive with normal spec sync; `--skip-specs` SHALL be used only when an approved design explicitly declares the entire change transient or disposable with no enduring capability delta. The archive move and any generated main-spec mutation SHALL be committed atomically after completion, strict validation, and implementation/evidence review.

#### Scenario: An enduring change completes
- **WHEN** its tasks, validation, and reviews are complete
- **THEN** normal archive syncs its delta into main specs and the archive/spec mutations are committed together

#### Scenario: A design-declared transient change completes
- **WHEN** its approved design assigns no enduring capability and explicitly requires `--skip-specs`
- **THEN** it archives without main-spec pollution and the archive move is committed as one reviewed mutation

### Requirement: Exact deletion-only retired planning freeze
The governance checker SHALL permanently encode the following canonical retired planning path/hash pairs, SHALL require any temporary manifest to be semantically identical to this set, and SHALL use the same set after manifest deletion:

| SHA-256 | Repository-relative path |
| --- | --- |
| `7d41d111da35bffe1e9486def7f6841c907e04e837576b14ecb7dafeb92f5df9` | `.artifacts/browser/2026-04-02T14-27-26-618Z-session/t03-browser-timeline.json` |
| `18db5e1368a0fbc83269c381f8c3880fd408e3703617e942438416abc6cb9308` | `docs/catalog-source-roadmap.md` |
| `9e0a2958fdaa28da23915425d3bac5cd0a8ea5b8f21ff5cf0aea1545da41c570` | `docs/planning/commander-capability-coverage/owner-plan.md` |
| `c17eb99d775d894d32614bd621cbd55cff8515b1ef9db199f95cc3d2cb996dc0` | `docs/planning/commander-capability-coverage/selected-deck-baseline-2026-06-03.md` |
| `683888132db426d175722393e7bb05c151d6bea2fc9004b3a176b87c3cf5f50f` | `docs/planning/deck-import-bulk-edit/owner-plan.md` |
| `dd75a230d3e7938ae8618031c5a85bdf3e979a7140714cb4cdbb3c30411904f5` | `docs/planning/deck-playtester/owner-plan.md` |
| `1d64bd01b52d7c62c8a29b06b948ec7158cee21105be62f670805ceee5847104` | `docs/planning/full-scryfall-catalog/owner-plan.md` |
| `37e80774fc3c3b5e1a2184051a3bb5bd077e27fc82617926106c93cd5c0976e2` | `docs/planning/mtg-rules-engine/owner-plan.md` |

While the temporary retired planning manifest exists, it SHALL be a regular file checked without following symlinks, and the repository SHALL allow a canonical retired planning file to remain only at its canonical path with its canonical SHA-256 hash or to be deleted. Missing, extra, replaced, or changed manifest entries; additions; modifications; symlinks; noncanonical paths; and exact-content renames or copies among cached or nonignored untracked repository files SHALL fail. After the manifest is removed, every canonical path and the `docs/planning` root itself SHALL remain absent permanently, and matching retired planning content among cached or nonignored untracked Git candidates SHALL fail.

#### Scenario: A listed retired planning file is unchanged
- **WHEN** its path is present as a regular file and its SHA-256 matches the manifest
- **THEN** the freeze check passes that entry

#### Scenario: A listed retired planning file is deleted
- **WHEN** its manifest entry remains but the file no longer exists
- **THEN** the freeze check passes because deletion is permitted

#### Scenario: The manifest tries to redefine the baseline
- **WHEN** the manifest omits, adds, renames, or changes the hash of any canonical entry
- **THEN** the freeze check fails even if repository files were changed in the same commit

#### Scenario: Frozen retired planning content changes or moves
- **WHEN** a listed file changes, a new file or symlink appears under the frozen planning root, or an exact-hash copy appears at another cached or nonignored untracked path
- **THEN** the freeze check fails with repository-relative diagnostics

#### Scenario: Manifest path grammar is unsafe
- **WHEN** an entry uses an absolute, drive-letter, UNC, backslash, empty-segment, dot-segment, traversal, NUL, duplicate, or noncanonical path
- **THEN** parsing fails consistently on every supported platform

#### Scenario: Documentation curation removes the manifest
- **WHEN** the manifest is absent
- **THEN** governance uses the permanent compiled baseline and fails if any canonical path remains, matching content appears among cached or nonignored untracked Git candidates, or the planning root exists even as an empty directory or symlink

### Requirement: Declared Change Write Sets
An active change MAY carry `write-set.json` in its change directory, and a change SHALL carry one before it enters the `building` phase; when it does, that file SHALL be the authoritative statement of the change's write set, and prose write sets in its other artifacts SHALL defer to it. The file SHALL be a JSON object with exactly these members: `phase` (`planned` or `building`, required), `owned` (required array of path patterns, which MAY be empty), `shared` (array of path patterns, default empty), `exclude` (array of path patterns, default empty), and `eventIds` (array of `"<first>-<last>"` inclusive diagnostic event id ranges, default empty). A path pattern SHALL be a repository-relative POSIX path with no empty, `.`, or `..` segment, no backslash, no NUL, no leading `/`, and no drive letter, and SHALL take one of three forms: an exact file path; a directory followed by `/**`, meaning every file beneath it; or a path whose last segment alone contains one or more `*`, each matching any run of characters other than `/`. A change's declared set SHALL be its `owned` patterns minus its `exclude` patterns, together with its `shared` patterns; `exclude` SHALL subtract only from `owned`.

The governance command SHALL validate the `write-set.json` of every active change (never of an archived one) and SHALL fail with repository-relative diagnostics when a file is malformed, or, between two changes in the `building` phase, when both claim a path through `owned`, when one owns a path the other lists as `shared`, when their event id ranges intersect, or when both delta specs add, modify, remove, or rename a requirement with the same name in the same capability. Pattern overlap SHALL be decided conservatively, so two patterns that might match a common path are treated as overlapping. An owned/owned or owned/shared overlap SHALL be waived only when the other change's pattern is provably contained in one of the owning change's `exclude` patterns, and containment that cannot be proved SHALL NOT waive it. Two changes MAY both list a path as `shared`. A change in the `planned` phase SHALL be validated for form only. Once a change has first entered `building`, it SHALL stay `building` until it archives, so that its event ids and requirement claims stay held; a change built in slices MAY narrow `owned` to its current slice, or to nothing between slices.

#### Scenario: Two building changes own the same file
- **WHEN** change A in the `building` phase owns `src/backend/Grimoire.Server/Features/Catalog/**` and change B in the `building` phase owns `src/backend/Grimoire.Server/Features/Catalog/Contracts/ICatalogPrintLookup.cs`
- **THEN** the governance command fails and names both changes and both patterns

#### Scenario: An exclusion yields a file to another change
- **WHEN** change A owns `src/backend/Grimoire.Server/Features/Catalog/**` and excludes `src/backend/Grimoire.Server/Features/Catalog/Contracts/ICatalogPrintLookup.cs`, and change B owns that file, both `building`
- **THEN** the governance command passes

#### Scenario: An exclusion cannot be proved
- **WHEN** change A owns `src/frontend/src/api/**` and excludes `src/frontend/src/api/col*.ts`, and change B owns `src/frontend/src/api/collection*.ts`, both `building`
- **THEN** the governance command fails, because containment of one last-segment pattern in a different one is not proved

#### Scenario: A broad owner yields a list file it must still edit
- **WHEN** change A owns `tests/Grimoire.Server.IntegrationTests/**`, excludes and shares `tests/Grimoire.Server.IntegrationTests/OpenApi/AppOpenApiDocumentTests.cs`, and change B shares that file, both `building`
- **THEN** the governance command passes, and the file is in both changes' declared sets

#### Scenario: Two building changes share a list file
- **WHEN** two `building` changes both list `README.md` as `shared` and neither owns it
- **THEN** the governance command passes

#### Scenario: A planned change overlaps a building change
- **WHEN** a `planned` change owns a path that a `building` change also owns
- **THEN** the governance command passes, and the overlap fails only once both are `building`

#### Scenario: Two building changes take the same event ids
- **WHEN** two `building` changes declare `1730-1739` and `1735-1744`
- **THEN** the governance command fails and names both changes and both ranges

#### Scenario: Two building changes modify the same requirement
- **WHEN** two `building` changes each carry a delta that modifies `vue-frontend-application` "Bounded Frontend Payload And Browser Storage"
- **THEN** the governance command fails and names both changes, the capability, and the requirement

#### Scenario: A write set is malformed
- **WHEN** a `write-set.json` has an unknown member, an unknown phase, an unsafe or noncanonical path, a `**` anywhere but as the whole last segment, a `*` outside the last segment, or an event id range whose first id exceeds its last
- **THEN** the governance command fails and names the file and the offending value

### Requirement: Serialized Change Claims
The repository SHALL provide `pnpm change:claim <name>`, the only supported way to commit a change's `write-set.json` on the trunk, whether it moves the change into `building` or narrows or widens a `building` claim. The command SHALL run in the checkout that has the trunk branch checked out, SHALL hold an exclusive claim lock in the repository's common Git directory, separate from the validate-profile lock, from its first check to its commit, SHALL refuse when that checkout has any change other than the named change's `write-set.json`, SHALL refuse to move a change whose trunk copy is `building` back to `planned`, SHALL run the write-set checks of the governance command on the working-tree copies, and SHALL commit that one file on the trunk only when they pass. Because Git lets only one worktree check out a branch and the lock covers check and commit together, two claims cannot both pass against the same trunk state.

#### Scenario: Claim a free write set
- **WHEN** the owner-approved change's `write-set.json` is edited to `building` in the trunk checkout and overlaps no other `building` change
- **THEN** `pnpm change:claim <name>` commits it on the trunk

#### Scenario: Claim an overlapping write set
- **WHEN** the edited claim overlaps a `building` change
- **THEN** the command commits nothing and names the conflicting change and paths

#### Scenario: Claim from the wrong place
- **WHEN** the command runs in a checkout that is not on the trunk, or with other uncommitted changes
- **THEN** it commits nothing and says why

### Requirement: Branch Write-Set Check
The repository SHALL provide `pnpm check:write-set`, which compares the current branch with its merge base on a base reference (the trunk by default, or `--base <ref>`) and fails when a changed path lies outside the declared set of the branch's change. The branch's change SHALL be the one named by `--change <name>`, or else the change named by a branch called `change/<name>/<part>`; the command SHALL fail when it cannot determine exactly one change or when that change has no `write-set.json` on the base reference. The declared set SHALL be read from the change's `write-set.json` at the tip of the base reference, never from the branch. The command SHALL also run the same-requirement check with the branch's own delta specs against every other change that is `building` at the tip of the base reference, and SHALL fail when the branch's deltas add, modify, remove, or rename a requirement that such a change also touches. The set of always-allowed paths SHALL be the change's own directory except its `write-set.json`, plus the generated contracts (`src/backend/Grimoire.Server/openapi/grimoire.json`, `src/backend/Grimoire.Server/openapi/grimoire-public.json`, and `src/frontend/src/api/generated/schema.ts`). A branch change to its own `write-set.json` SHALL count as outside the set unless the file equals the base reference's copy. Deleted and renamed paths SHALL be checked under both their old and new names. The governance command SHALL NOT run this check on the trunk. When pull requests from `change/<name>/<part>` branches run in CI, CI SHALL run the command with the change name and the pull request's base branch.

#### Scenario: A branch stays inside its write set
- **WHEN** `change/add-collection-import/1` changes only paths its trunk write set declares, its change directory other than `write-set.json`, and `schema.ts`
- **THEN** `pnpm check:write-set` passes

#### Scenario: A branch edits a file it did not declare
- **WHEN** the branch changes `src/frontend/src/app/router.ts` and its trunk write set does not declare that path
- **THEN** the command fails and lists that path and the change name

#### Scenario: A branch widens its own claim
- **WHEN** the branch adds a path to its own `write-set.json` without a trunk claim
- **THEN** the command fails on `write-set.json` and on the newly covered path

#### Scenario: A branch takes a requirement another build holds
- **WHEN** the branch adds a delta that modifies a requirement which another change, `building` on the trunk, also modifies
- **THEN** the command fails and names both changes and the requirement

#### Scenario: The change cannot be determined
- **WHEN** the branch is not named `change/<name>/<part>` and no `--change` is given
- **THEN** the command fails and says how to name the change

### Requirement: Topic Branch Integration Flow
Concurrent changes SHALL each be built on a short-lived topic branch in its own Git worktree, cut from the trunk after `pnpm change:claim` has committed the change's `building` claim. New topic branches SHALL be named `change/<name>/<part>`, where `<part>` is a slice letter or a sequence number, so that a change can have more than one kept branch (Git cannot hold `change/<name>` beside `change/<name>/<part>`); a branch started before this convention or created by a tool under another name MAY keep its name and SHALL pass `--change` to the branch check. A topic branch SHALL merge back into the trunk only after the current trunk is merged into it and `pnpm validate`, `pnpm check:naming`, and `pnpm check:write-set` pass on it, and, when the branch changes any path under `src/ios/` or `scripts/ios/`, `pnpm ios:test` also passes on it on a Mac, and the change's archive SHALL be committed on the trunk after that merge. Generated contracts SHALL be regenerated after any merge in which both sides changed them. Every stack command that acts on the `validate` profile, other than `status` and `logs`, SHALL hold one exclusive validate-profile lock in the repository's common Git directory, because all worktrees share the `grimoire-validate` stack. The holder SHALL pass a lock token to the processes it starts, a command carrying the current holder's token SHALL proceed under that lock, and any other command SHALL refuse while the lock is held, whichever worktree it runs in; each process working under the lock SHALL register itself in it, and the lock SHALL be reclaimed only when its holder and every registered process have ended. The repository documentation SHALL name one trunk branch. Pushing any branch to a remote, and deleting or retiring a branch, SHALL each require the Repository Owner's explicit approval for that branch.

#### Scenario: A change is ready to build
- **WHEN** an approved change's `building` claim is committed on the trunk by `pnpm change:claim`
- **THEN** its builder cuts `change/<name>/<part>` from the trunk in a new worktree and builds only there

#### Scenario: A topic branch is ready to merge
- **WHEN** the branch has merged the current trunk; `pnpm validate`, `pnpm check:naming`, `pnpm check:write-set`, and, for a branch that changes `src/ios/` or `scripts/ios/`, `pnpm ios:test` pass; and its implementation review is closed
- **THEN** it merges into the trunk, the change is archived on the trunk afterwards, and the branch is kept until the owner approves retiring it

#### Scenario: Two validations start together
- **WHEN** `pnpm validate` starts in one worktree while it is running in another
- **THEN** the second run refuses before touching the `grimoire-validate` stack and names the running one

#### Scenario: A reset arrives during a validation
- **WHEN** `pnpm reset --profile validate` runs in one worktree while `pnpm validate` runs in another
- **THEN** the reset refuses and the validation continues

#### Scenario: A branch changes the iPhone app
- **WHEN** a topic branch changes a file under `src/ios/` or `scripts/ios/` and is ready to merge
- **THEN** `pnpm ios:test` has passed on the branch on a Mac with the current trunk merged in, as well as the other merge-back checks

### Requirement: Generated Contracts Are Regenerated, Not Merged
The checked-in application OpenAPI document, public OpenAPI document, and generated browser schema SHALL be marked in `.gitattributes` with Git's built-in `binary` merge driver, so that a merge in which both sides changed one of them, and the receiving branch carries the attribute, stops as a conflict without merge markers. The repository SHALL provide one root command, `pnpm contract:regenerate`, that regenerates all three from the working tree, and a conflict in any of them SHALL be resolved by running that command on the merged source, never by editing the generated text.

#### Scenario: Both sides added operations
- **WHEN** a topic branch that carries the attribute and the trunk each added an operation, and the branch merges the trunk
- **THEN** Git reports each changed generated file as conflicted without merge markers, and running `pnpm contract:regenerate` produces documents and a schema that contain both operations and pass the drift checks

#### Scenario: Only one side changed the contract
- **WHEN** only the topic branch changed the generated files since the merge base
- **THEN** the merge takes the branch's files without a conflict
