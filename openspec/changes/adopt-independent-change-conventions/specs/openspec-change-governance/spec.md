## ADDED Requirements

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
Concurrent changes SHALL each be built on a short-lived topic branch in its own Git worktree, cut from the trunk after `pnpm change:claim` has committed the change's `building` claim. New topic branches SHALL be named `change/<name>/<part>`, where `<part>` is a slice letter or a sequence number, so that a change can have more than one kept branch (Git cannot hold `change/<name>` beside `change/<name>/<part>`); a branch started before this convention or created by a tool under another name MAY keep its name and SHALL pass `--change` to the branch check. A topic branch SHALL merge back into the trunk only after the current trunk is merged into it and `pnpm validate`, `pnpm check:naming`, and `pnpm check:write-set` pass on it, and the change's archive SHALL be committed on the trunk after that merge. Generated contracts SHALL be regenerated after any merge in which both sides changed them. Every stack command that acts on the `validate` profile, other than `status` and `logs`, SHALL hold one exclusive validate-profile lock in the repository's common Git directory, because all worktrees share the `grimoire-validate` stack. The holder SHALL pass a lock token to the processes it starts, a command carrying the current holder's token SHALL proceed under that lock, and any other command SHALL refuse while the lock is held, whichever worktree it runs in; each process working under the lock SHALL register itself in it, and the lock SHALL be reclaimed only when its holder and every registered process have ended. The repository documentation SHALL name one trunk branch. Pushing any branch to a remote, and deleting or retiring a branch, SHALL each require the Repository Owner's explicit approval for that branch.

#### Scenario: A change is ready to build
- **WHEN** an approved change's `building` claim is committed on the trunk by `pnpm change:claim`
- **THEN** its builder cuts `change/<name>/<part>` from the trunk in a new worktree and builds only there

#### Scenario: A topic branch is ready to merge
- **WHEN** the branch has merged the current trunk, `pnpm validate`, `pnpm check:naming`, and `pnpm check:write-set` pass, and its implementation review is closed
- **THEN** it merges into the trunk, the change is archived on the trunk afterwards, and the branch is kept until the owner approves retiring it

#### Scenario: Two validations start together
- **WHEN** `pnpm validate` starts in one worktree while it is running in another
- **THEN** the second run refuses before touching the `grimoire-validate` stack and names the running one

#### Scenario: A reset arrives during a validation
- **WHEN** `pnpm reset --profile validate` runs in one worktree while `pnpm validate` runs in another
- **THEN** the reset refuses and the validation continues

### Requirement: Generated Contracts Are Regenerated, Not Merged
The checked-in application OpenAPI document, public OpenAPI document, and generated browser schema SHALL be marked in `.gitattributes` with Git's built-in `binary` merge driver, so that a merge in which both sides changed one of them, and the receiving branch carries the attribute, stops as a conflict without merge markers. The repository SHALL provide one root command, `pnpm contract:regenerate`, that regenerates all three from the working tree, and a conflict in any of them SHALL be resolved by running that command on the merged source, never by editing the generated text.

#### Scenario: Both sides added operations
- **WHEN** a topic branch that carries the attribute and the trunk each added an operation, and the branch merges the trunk
- **THEN** Git reports each changed generated file as conflicted without merge markers, and running `pnpm contract:regenerate` produces documents and a schema that contain both operations and pass the drift checks

#### Scenario: Only one side changed the contract
- **WHEN** only the topic branch changed the generated files since the merge base
- **THEN** the merge takes the branch's files without a conflict
