## MODIFIED Requirements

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
