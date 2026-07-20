## Context

The modernization umbrella is the first authentic OpenSpec change, but the repository still has eight explicitly dispositioned legacy planning/evidence files, vestigial ignores for absent planning tools, no repository-pinned OpenSpec dependency, and no CI check for active changes or main specs. A global CLI currently works locally, but it is not a reproducible project boundary.

This child is governance-only. It changes tooling, policy, and CI; it does not edit frozen legacy contents or touch application code, databases, Docker, routes, credentials, or product behavior. The repository is a local-only hobby project, so push/PR CI plus local commands are the enforcement surface; external branch-protection administration is not claimed.

## Goals / Non-Goals

**Goals:**

- Resolve exactly OpenSpec 1.4.1 from the repository's pinned pnpm toolchain.
- Strictly validate all active changes and all main specs locally and in CI.
- Freeze the known non-authoritative legacy corpus by exact path/hash while allowing deletion only.
- Make removing the temporary manifest enable permanent zero-exception enforcement rather than disable checking.
- State one OpenSpec authority, bounded ownership, review, concurrency, commit, sync, and archive policy in `AGENTS.md`.
- Provide deterministic positive and negative tests for the checker.

**Non-Goals:**

- Curating, rewriting, deleting, or retroactively archiving the legacy corpus.
- Implementing any .NET/Vue, Phoenix, data, identity, Docker, or local recovery change.
- Creating a hosted service, deployment pipeline, merge rule, or branch-protection setting.
- Treating CI as proof that external repository settings block merges.

## Decisions

### 1. Pin OpenSpec in the existing pnpm toolchain

`package.json` adds exact dev dependency `@fission-ai/openspec: 1.4.1` without a range and retains `packageManager: pnpm@10.17.1`. The lockfile is updated and governance commands run through Corepack-provided pnpm 10.17.1. The checker rejects a mismatched pnpm user agent/version when run as a package script.

The checker does not trust `pnpm exec openspec`, because it can fall through to a matching global binary when the project dependency is absent. It reads the repository-local `node_modules/@fission-ai/openspec/package.json`, requires version `1.4.1`, resolves the declared `openspec` JavaScript bin within that package, and executes it with `process.execPath`. A global executable on `PATH` can never satisfy this check.

This avoids a second package manager or a bespoke installer. A globally installed CLI remains convenient for bootstrapping this child but is not accepted as post-child evidence. The current workstation demonstrates both failure modes: plain pnpm is 11.9.0 while Corepack selects 10.17.1, and a global OpenSpec 1.4.1 is visible before the project dependency exists.

### 2. One checker orchestrates version, freeze, and strict validation

`scripts/check_openspec_governance.mjs` runs from the repository root and exits nonzero on any violation. In order it:

1. verifies Corepack/pnpm provenance plus repository-local OpenSpec package metadata and bin provenance;
2. validates the legacy freeze or permanent zero-exception state;
3. runs strict, non-interactive validation for every active change;
4. runs strict, non-interactive validation for every main spec.

`package.json` exposes commands invoked as `corepack pnpm run ...`:

- `test:openspec-governance`: Node's built-in test runner over the checker tests;
- `check:openspec`: the positive repository check.

The implementation uses argument-safe child-process APIs, invokes the local OpenSpec JS bin with the current Node executable, and emits repository-relative diagnostics. Tests exercise isolated temporary Git repositories or exported pure functions; they never mutate the real legacy files.

### 3. The legacy manifest is exact, temporary, and deletion-only

`openspec/legacy-planning-manifest.sha256` contains SHA-256 plus repository-relative path for exactly these eight tracked inputs:

- `.artifacts/browser/2026-04-02T14-27-26-618Z-session/t03-browser-timeline.json`
- `docs/catalog-source-roadmap.md`
- `docs/planning/commander-capability-coverage/owner-plan.md`
- `docs/planning/commander-capability-coverage/selected-deck-baseline-2026-06-03.md`
- `docs/planning/deck-import-bulk-edit/owner-plan.md`
- `docs/planning/deck-playtester/owner-plan.md`
- `docs/planning/full-scryfall-catalog/owner-plan.md`
- `docs/planning/mtg-rules-engine/owner-plan.md`

The checker permanently exports the same canonical eight path/hash pairs as an immutable constant. An existing manifest must be a regular file, never a symlink, and must be semantically identical to that compiled baseline: missing, extra, replaced-path, or changed-hash entries fail even if the referenced files were changed at the same time. After manifest deletion, the compiled baseline remains the durable zero-exception denylist for all eight paths and hashes.

Manifest grammar is platform-independent: exactly 64 lowercase hexadecimal characters, two ASCII spaces, and a canonical POSIX repository-relative path. Parsing rejects POSIX, drive-letter, and UNC absolute paths; backslashes; empty, `.`, or `..` segments; NULs; duplicates; and any path outside the compiled set. Order is normalized for semantic comparison rather than trusted as authority.

When the manifest exists:

- an existing listed path must be a regular file with the recorded hash;
- a missing listed path passes because deletion is the only permitted mutation;
- a new file or symlink under `docs/planning/**` fails;
- an exact-hash copy/rename of a listed file to another cached or nonignored untracked path fails;
- malformed, duplicate, absolute, or traversal paths fail.

When the documentation-curation child deletes the manifest, the checker enters permanent zero-exception mode. Every canonical legacy path and the `docs/planning` root itself must then be absent; an empty directory or root symlink fails. Any canonical hash found among cached or nonignored untracked Git candidates also fails. Ignored untracked files are outside the repository contract unless force-added, at which point they become cached and fail. Removing the manifest cannot bypass enforcement.

For rename/reintroduction detection, the checker asks Git for NUL-delimited cached plus nonignored untracked paths across the repository, fails if enumeration fails, rejects symlink candidates where prohibited, and hashes each noncanonical regular-file candidate capable of matching a legacy hash. This catches staged and untracked exact-content moves outside `docs/planning`, including paths with spaces. The checker cannot infer semantic plagiarism from arbitrarily modified content moved elsewhere; OpenSpec review policy covers that residual limit.

### 4. OpenSpec is the sole structured-work authority

`AGENTS.md` declares:

- `openspec/changes/**` owns active scope, design, requirements, tasks, and task status;
- after normal sync, `openspec/specs/**` owns normative current capabilities;
- legacy planning files are non-authoritative evidence claims, frozen and deletion-only until curation;
- Git is raw implementation history, while authentic OpenSpec archives are structured change history.

No new bespoke owner plan, roadmap ledger, parallel task checklist, or fabricated retroactive archive may become active authority.

### 5. Review, concurrency, and commits are executable policy

Every nontrivial change receives independent plan review before apply and independent implementation/evidence review before archive. A change is nontrivial when it affects behavior, a public contract, schema/data, security/identity, architecture/dependencies, CI/governance, or a multi-file migration. Typo-only, formatting-only, link-only, or mechanical current-state corrections with no requirement/task effect are trivial. One independent reviewer per gate is sufficient unless the approved design requires targeted lanes; material findings are fixed and rereviewed until no material feedback remains. Concurrent contributors receive explicit disjoint file/feature/aggregate ownership and must not revert each other.

Each independently valid slice commits implementation, required evidence, and task checkbox state together. The orchestrator alone updates shared task ledgers and performs commits when multiple contributors are active.

### 6. Archive semantics distinguish enduring and transient changes

Enduring capability changes archive normally so their delta syncs into main specs. `--skip-specs` is permitted only when an approved design explicitly declares the entire change transient or disposable and assigns no enduring capability delta. In either mode, the archive move and any generated main-spec mutation are committed together after validation and review.

This governance child is enduring and therefore archives normally to create `openspec/specs/openspec-change-governance/spec.md`.

### 7. CI is a dedicated parallel validation job

The existing GitHub Actions workflow gains a governance job using Node 24, explicitly installs pnpm 10.17.1, asserts `pnpm --version`, installs with the frozen lockfile and ignored lifecycle scripts, runs the checker unit tests, then runs `check:openspec`. Local evidence uses `corepack pnpm` and asserts the same version. The job is independent of Phoenix compilation/database jobs and performs no deployment.

## Write Scope And Ownership

| Ownership lane | Exact files | Boundary |
| --- | --- | --- |
| Orchestrator/OpenSpec | `openspec/changes/establish-openspec-governance/**`; the Task 2.2 wording only in `openspec/changes/modernize-grimoire-platform/tasks.md` | owns shared design/task state, review evidence, parent checkpoint wording, staging, and commits |
| Enforcement/toolchain | `package.json`, `pnpm-lock.yaml`, `scripts/check_openspec_governance.mjs`, `scripts/check_openspec_governance.test.mjs`, `openspec/legacy-planning-manifest.sha256` | owns local package provenance, canonical baseline, checker, and fixture tests; does not edit frozen legacy files |
| Policy/CI | `AGENTS.md`, `.gitignore`, `.github/workflows/ci.yml` | owns authority prose, three ignore removals, and the independent governance job |

The two implementation lanes are disjoint and may run concurrently after plan approval. Contributors do not update OpenSpec checkboxes or commit; the orchestrator integrates, validates, updates task/review state, and commits coherent boundaries.

## Risks / Trade-offs

- **A deleted legacy file appears to weaken the manifest** → deletion is explicitly allowed, while the compiled path/hash baseline blocks additions, coordinated manifest edits, and exact-content moves; zero-exception mode becomes stricter after curation.
- **Manifest deletion disables the checker** → absence selects the compiled permanent zero-exception baseline and fails while any canonical path or planning root remains, or matching content appears among cached/nonignored untracked Git candidates.
- **A global CLI masks a missing project dependency** → the checker resolves package metadata and the JS bin under repository-local `node_modules` and invokes it directly with Node.
- **A different pnpm ignores the package-manager declaration** → local commands use Corepack, CI explicitly installs 10.17.1, and the check rejects observed package-manager drift.
- **CI success is mistaken for merge protection** → policy calls CI the repository validation surface and makes no claim about external branch settings.
- **The checker becomes a bespoke planning system** → it enforces authority and integrity only; all active requirements/design/tasks stay in OpenSpec.
- **Node/platform path behavior differs** → parsing rejects absolute/traversal paths, normalizes repository-relative paths, uses argument-safe processes, and has fixture-based tests.

## Migration Plan

1. Land the pinned dependency, checker, tests, exact manifest, policy, ignore cleanup, and CI job as one reviewed child.
2. Run positive repository checks plus negative fixture tests, strict OpenSpec validation, path hygiene, and `mix precommit`.
3. Complete independent implementation/evidence review and fix/rereview to closure.
4. Archive normally, validate all active/main specs, and commit the archive move plus synced main spec atomically.
5. Later, `curate-current-state-documentation` deletes the frozen corpus and manifest in the same validated change, activating permanent zero-exception mode.

Rollback before archive reverts this child as one tooling/policy unit. After archive, any governance change requires a new OpenSpec modification; legacy files do not regain authority.

## Open Questions

None. OpenSpec 1.4.1, pnpm 10.17.1, Node 24 CI, the eight-file manifest, normal archive sync, and local/push/PR enforcement are approved by the umbrella contract.

## Review Evidence

| Gate | Reviewer lane | Findings and disposition | Status |
| --- | --- | --- | --- |
| Plan | OpenSpec semantics and executable governance | corrected parent CI enforcement claim, permanent normative baseline, and exact write ownership | no further P0/P1/P2 feedback after rereview |
| Plan | Enforcement/security and CI failure modes | required direct local-package bin execution, compiled path/hash baseline, Git candidate universe, safe manifest grammar/symlink handling, and exact Corepack/pnpm proof | no further P0/P1/P2 feedback after rereview |
| Plan | Solo-maintainer proportionality and integration | defined nontrivial threshold and one-reviewer minimum; confirmed disjoint lanes and no runtime/deployment scope | no further P0/P1/P2 feedback after rereview |
| Implementation | Checker/tests/manifest security | closed cached-blob/worktree masking, invalid UTF-8 path, symlink-ancestor, and exact pnpm-token bypasses; added regressions for each | no further P0/P1/P2 feedback after rereview |
| Implementation | Policy/CI/archive behavior | confirmed exact ignore cleanup, local/push/PR enforcement boundary, independent CI job, and normal-sync archive requirement | no further P0/P1/P2 feedback after rereview |

## Verification Evidence

| Check | Result |
| --- | --- |
| `corepack pnpm --version` | `10.17.1` |
| `corepack pnpm install --frozen-lockfile --ignore-scripts` | lockfile current; lifecycle scripts ignored |
| `corepack pnpm run test:openspec-governance` | 76 tests passed |
| `corepack pnpm run check:openspec` | two active changes passed strict validation; the pre-archive main-spec set was valid and empty |
| `corepack pnpm exec openspec validate establish-openspec-governance --type change --strict --no-interactive` | child valid |
| `corepack pnpm exec openspec validate --changes --strict --no-interactive` | two active changes passed |
| `corepack pnpm exec openspec validate --specs --strict --no-interactive` | no pre-archive main specs; command passed |
| `mix precommit` | Credo found no issues; 777 tests passed |
| `git diff --check` and repository-relative path scan | passed; no machine-local absolute path was introduced |
| Workflow YAML parse and policy/ignore inspection | passed |

OpenSpec verification found all 14 tasks complete, all six requirements and 19 scenarios covered, and no remaining correctness or design-coherence issue. This enduring child is ready for normal archive sync; `--skip-specs` is not permitted.
