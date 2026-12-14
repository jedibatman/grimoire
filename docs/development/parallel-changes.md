# Parallel Changes

TL;DR: several OpenSpec changes can be built at once, each on its own `change/<name>/<part>` branch in its own worktree. A change declares the files it will touch in `write-set.json`, claims them on the trunk with `pnpm change:claim`, and stays inside them, which `pnpm check:write-set` proves. `main` is the one trunk. Only one stack command at a time may act on the `grimoire-validate` stack, whichever worktree it runs in; the performance clients other than the glossary's do not take that lock, so do not run them beside a validate run.

The rules are requirements of the [`openspec-change-governance`](../../openspec/specs/openspec-change-governance/spec.md) capability; this guide is how to follow them.

## The Flow

1. **Propose on the trunk.** The proposal lands on `main` with `write-set.json` in the `planned` phase.
2. **Claim.** After the owner approves the plan, edit the write set to `building` in the checkout that has `main` checked out, and run `pnpm change:claim <name>`. It commits that one file on `main`, or names what it overlaps and commits nothing.
3. **Build.** Cut a branch and a worktree from `main`:

   ```bash
   git worktree add .claude/worktrees/<name>-<part> -b change/<name>/<part> main
   ```

   `<part>` is a slice letter (`a`, `b`, …) or a sequence number (`1`, `2`, …) for an unsliced change's successive branches. Merge `main` into the branch often; merge, never rebase, because sibling worktrees may hold its commits.
4. **Merge back.** With the current `main` merged in, run `pnpm validate`, `pnpm check:naming`, and `pnpm check:write-set` on the branch, and regenerate the contracts if they conflicted. A branch that changes any path under `src/ios/` or `scripts/ios/` also passes `pnpm ios:test` on a Mac ([iOS Development](ios.md#tests)), because `pnpm validate` does not run Xcode. Then, on `main`:

   ```bash
   git merge --no-ff change/<name>/<part> -m "Merge the built <name> change"
   ```

5. **Archive** the change on `main` after the merge. Keep the branch and its worktree until the owner approves retiring them, after proving the branch is merged.

Pushing any branch to a remote, and deleting or retiring a branch, each need the owner's explicit approval for that branch.

## Write Sets

`openspec/changes/<name>/write-set.json` is the authoritative statement of what a change will touch:

```json
{
  "phase": "building",
  "owned": ["src/backend/Grimoire.Server/Features/Collection/**", "src/frontend/src/api/collection*.ts"],
  "shared": ["README.md"],
  "exclude": [],
  "eventIds": ["1730-1739"]
}
```

| Member | Meaning |
| --- | --- |
| `phase` | `planned` (checked for form only) or `building` (claims its paths, event ids, and requirements) |
| `owned` | Paths only this change may edit while it builds; may be empty between slices |
| `shared` | Paths this change edits beside other changes, such as a list file |
| `exclude` | Paths subtracted from `owned`, so a broad owner can yield a file to another change |
| `eventIds` | Inclusive diagnostic event id ranges, as `"<first>-<last>"` |

A pattern is a repository-relative path, a directory followed by `/**`, or a path whose last segment holds `*`. The declared set is `owned` minus `exclude`, plus `shared`; to yield a file and still edit it, list it in both `exclude` and `shared`.

`pnpm check:openspec` fails when two `building` changes own the same path, when one owns what the other shares and has not excluded it, when their event ids intersect, or when their delta specs touch a requirement with the same name in the same capability. It decides overlap conservatively, so it may name an overlap that cannot happen but never misses one. An `exclude` waives an overlap only when it provably contains the other pattern: the same exact path, a `dir/**` above it, a last-segment glob that matches an exact path, or the identical pattern.

Once a change enters `building` it stays there until it archives, so its event ids and requirements stay held. A change built in slices narrows `owned` to its current slice, or to nothing between slices. Every change to a `building` write set, narrowing or widening, goes through `pnpm change:claim`.

## Claims

`pnpm change:claim <name>` runs only where `main` is checked out, and only when that checkout's one change is the named `write-set.json`. It holds a claim lock in the repository's common Git directory from its check to its commit, so two claims cannot both pass against the same trunk. It refuses to move a `building` change back to `planned`. It never signs its commit.

## The Branch Check

`pnpm check:write-set` compares the branch with its merge base on `main` and fails on any changed path outside the change's declared set. It reads the write set from `main`, never from the branch, so a branch cannot widen its own claim: a branch edit to `write-set.json` fails unless it matches the trunk's copy. It also fails when the branch's delta specs touch a requirement that another change `building` on `main` touches.

Always allowed: the change's own directory except `write-set.json`, and the three generated contracts. The change is taken from a `change/<name>/<part>` branch name; a branch named otherwise, such as one started before this convention, passes `--change <name>`. `--base <ref>` picks another base. CI runs the check on pull requests from `change/*` branches against the pull request's base branch.

## One Validation At A Time

Every worktree shares the `grimoire-validate` stack, so every stack command that acts on the `validate` profile, other than `status` and `logs`, holds one validate-profile lock in the repository's common Git directory. A second such command refuses and names the running one, its process, and its worktree, even in the same worktree. `pnpm validate` hands its token to its lanes, which run under its lock. The lock is reclaimed once its holder and every process registered under it have ended, so a crashed run frees it and an orphaned lane keeps it held. The `app` profile never takes it. The script tests point it at a scratch directory through `GRIMOIRE_VALIDATE_LOCK_DIR`; never set that variable in a shell, or that shell's commands stop sharing the real lock.

## Generated Contracts

`.gitattributes` marks `src/backend/Grimoire.Server/openapi/grimoire.json`, `src/backend/Grimoire.Server/openapi/grimoire-public.json`, and `src/frontend/src/api/generated/schema.ts` with Git's `binary` merge driver. When both sides of a merge changed one, Git stops with a conflict and no merge markers. Never edit the generated text: finish merging the source, then run

```bash
pnpm contract:regenerate
```

and stage the regenerated files. A merge reads the attributes from the receiving branch, so a branch cut before the attributes landed must merge `main` before it relies on them; every branch in flight when this flow arrived merges `main` right away.

## Split On Second Touch

These files still hold per-feature lists. When a change must share one with a `building` change, its first slice splits the file per feature instead of writing a prose split:

- `tests/Grimoire.Server.Tests/ArchitectureBoundaryTests.cs`, into a partial class of per-feature area lists
- `src/frontend/e2e/accessibility-matrix.e2e.ts` and `src/frontend/e2e/support/*.ts`, into per-feature rows
- `src/frontend/src/app/<feature>.test.ts` and their fixtures
- `src/frontend/src/api/problem.ts`, into per-feature state types
- `tests/Grimoire.Server.IntegrationTests/Persistence/PostgreSqlFixture.cs`
- `src/backend/Grimoire.Server/Program.cs` and `src/backend/Grimoire.Server/Grimoire.Server.csproj`
