## TL;DR

Copy the coverage tool and its nine JSON files from the archived analysis into `scripts/rules-coverage/` byte for byte, and prove the move with the archived output digests. Then make the tool maintainable: default paths, a stack-free `check` mode run by `pnpm test:scripts`, a distinct seed-mismatch exit, a `deck-support` mode that needs no MTGJSON files, and a `pin` mode. Fix the stack wrapper's 64 MiB buffer by streaming the report to its file. Add the tracking requirement. Nothing about card support or rules behavior changes.

## Context

- **Source.** Roadmap entry 1 of the archived target architecture (`openspec/changes/archive/2026-11-27-analyze-rules-engine-architecture/analysis/target-architecture.md`, area 15, Roadmap Table, Effects Table, Entry Notes 1) and the archived design's Decision 17. Decision record 0005 lists this change among those that must land before the direction becomes current.
- **Base.** This branch was fast-forwarded to the integration branch `migrate/bootstrap-slice-4` at `e39c6135`, the first commit that holds the archive. `main` does not hold it yet.
- **The tool today.** `analysis/tools/staple-coverage.mjs` (997 lines, Node built-ins only) has five modes: `gate`, `extract`, `rank`, `deck-extract`, and `deck`. Every path is an argument. `rank` and `deck` check each input's SHA-256 against `analysis/inputs.json` and refuse on a mismatch, but a seed mismatch gives the same error shape as any other. A thrown error leaves the process with exit code 1 and a stack trace.
- **Measured at the base.** Run from the archive, `rank` and `deck` each take about 4 seconds on the committed seed (62 MB gzipped), and reproduce the archived outputs: `staple-coverage.json` `fe3544ccd75cea4c4e879a5d160dfe43f88beb447b6670b7e95a5072a2736780` and `deck-milestones.json` `ee5d567696895dae2b94357204a8b51165924c5a84a7fd5253c52c3065668234`. None of the nine data files contains a path, so moving them changes no byte.
- **No support has moved since the pin.** `git log 3909d30e..e39c6135` touches nothing under `src/backend/Grimoire.GameRules`, `tests/Grimoire.GameRules.Tests`, `src/catalog-seed`, or the Playtesting feature.
- **The coverage report is gone.** The 97 MB report the extracts were made from (`237c0a8d…`) was ignored and is not on this machine. `deck-extract` also needs the four ignored MTGJSON deck files, and downloading them again needs owner approval (archived design Decision 16).
- **The buffer defect.** `run()` in `scripts/stack/stack.mjs` calls `spawnSync` with `maxBuffer: 64 * 1024 * 1024`. With `--json`, `oneShot` captures the container's standard output in that buffer, and `writeJsonReport` writes it to the host path. A report over 64 MiB fails with `ENOBUFS` (archived design, Implementation Evidence, task 6.1).
- **Where tooling lives.** Each tool has its own folder under `scripts/` (`scripts/stack/`, `scripts/perf/`, `scripts/operations-evidence/`), and the last two have READMEs listed in `docs/development/development.md`. `pnpm test:scripts` runs in `pnpm validate`'s stack lane and in CI's frontend job.

## Goals / Non-Goals

**Goals:**
- one maintained copy of the tool and its inputs, reproducing the archived outputs exactly;
- a byte-identical regeneration check that needs no stack and runs in `pnpm validate` and CI;
- a distinct failure when the seed changes under the tracking;
- a refresh loop that a later change can run from committed files plus its own coverage report;
- a conforming `playtest-coverage --json` for a report of any size;
- the main-spec requirement that keeps all of this true.

**Non-Goals:**
- No change to ranking, deck, staple-list, or mapping logic, and no new capability, mapping correction, or effort.
- No change to card support, the rules library, the server, the engine version, the AI policy, walks, or fingerprints.
- No regenerated support extracts. This change changes no support, so the archived extracts and their pinned report stay. The fresh report is evidence only (Decision 7).
- No EDHREC data in Git. `gate` moves with the tool but runs only on an owner-collected, ignored sample, and the requirement does not call for it.
- No MTGJSON files in Git. Only their digests and the derived `milestone-decks.json` are committed.
- No narratives. `staple-coverage.md` and `deck-milestones.md` stay in the archive.
- No rules-file anchor procedure. Entry 2, `index-rules-tests-by-number`, adds that section to this change's README when its check exists.
- No checkpoint. Entry 3 carries the first one.

## Decisions

### Decision 1: Layout Of The Maintained Home

```text
scripts/rules-coverage/
  README.md
  staple-coverage.mjs
  staple-coverage.test.mjs
  fixtures/               synthetic test inputs, written by the tests' own helper
  data/
    capability-taxonomy.json      D2
    staple-capability-map.json    D5
    deck-capability-map.json
    milestone-decks.json
    staple-support.json
    deck-support.json
    inputs.json                   pins
    staple-coverage.json          output of rank
    deck-milestones.json          output of deck
```

- The eight data files other than `inputs.json` are copied byte for byte. Task 2.1 checks each copy's SHA-256 against the archived file and against `inputs.json`.
- `inputs.json` is copied with one edit. `coverageReport.path` becomes `.tmp/rules-coverage/commander-catalog-coverage.json (ignored, not committed)`, the maintained tool's working location. Every other field, including the historical `precons.*.path` notes and `pinnedCommit`, stays as the record of how the inputs were made.
- The tool file keeps its name. Moving it unchanged first (slice A) makes the edits in slice B readable as a diff.
- Why here: the archived area 15 places it here. Repository tooling lives in `scripts/`, one folder per tool. The JSON is tool data, not .NET fixtures or catalog seed.
- Test fixtures are synthetic: a handful of made-up cards with invented names, written as a gzipped seed by a helper inside the test file. There is no real Oracle text, and nothing is copied from the seed.

### Decision 2: The Archive Is Frozen

- After slice A, no file under `openspec/changes/archive/2026-11-27-analyze-rules-engine-architecture/` is edited.
- The maintained tool never reads the archive. The archive's README and narratives cite their own copies, which stay correct as history.
- This change adds no link from the archive to the new home, because adding one would edit the archive. The new README names its origin instead.

### Decision 3: Tool Changes

All changes leave the `rank`, `deck`, `extract`, `deck-extract`, and `gate` computations as they are. Slice B's diff touches argument handling, error reporting, and output plumbing, and adds three modes.

1. **Default paths.** The tool resolves the repository root from its own location (`new URL("../..", import.meta.url)`). Any omitted path argument defaults as follows:
   - `--inputs`, `--support`, `--taxonomy`, `--map`, `--decks`, `--deck-support`, `--deck-map`: the files under `scripts/rules-coverage/data/`;
   - `--seed`, `--manifest`: `src/catalog-seed/mtg/default_cards_seed.json.gz` and `default_cards_seed_manifest.json`;
   - `--out`: for `rank`, `data/staple-coverage.json`; for `deck`, `data/deck-milestones.json`; for `deck-support`, `data/deck-support.json`.

   `extract`, `deck-extract`, and `gate` still require their ignored inputs (`--coverage`, `--decklist`, `--sample`) and their explicit outputs. The archived explicit-argument invocations keep working.
2. **`check` mode.** It runs `rank` and then `deck` in memory, with the default inputs or any given, and compares each result's bytes with the committed output file.
   - Each comparison that differs prints `stale: <path> differs from its regenerated bytes`. After both comparisons, the mode exits 1 if either differed.
   - It writes no file. To make this possible, `rank` and `deck` are split into a pure part that returns the output string and a thin writer. `deck` already calls `rank` internally, and that call takes the pure part.
   - It reads only committed files, so it needs no stack and no ignored file.
3. **Distinct seed mismatch.** `checkDigest` throws a `SeedMismatch` error for the labels `seed` and `seed manifest`. Every other digest mismatch throws a refusal.
   - A top-level handler prints only the message: `seed-mismatch: <label> digest <actual> differs from pinned <expected>; re-pin and regenerate (scripts/rules-coverage/README.md, Seed Refresh)`, or `refusing: …`.
   - Exit codes: 3 for a seed mismatch, 1 for any other refusal, stale output, or error, and 2 for a usage error (as today).
   - Messages that say `analysis/inputs.json` now say `inputs.json`.
4. **`deck-support` mode.** It takes `--inputs`, `--seed`, `--decks` (the committed milestone decks), `--coverage` (a fresh report), and `--out`.
   - It checks the seed and the milestone decks against their pins. The milestone decks must have been resolved against the pinned seed.
   - It writes `deck-support.json` with the same per-card logic, field order, and `stableStringify` as `deck-extract`.
   - `coverageSha256` is the given report's SHA-256 (as `extract` does), and `capabilityVersion` comes from the report.
   - `deck-extract` keeps its own extract for when a checkpoint swaps a deck. Both share one function for the support entries, so they cannot drift.
   - Why: without this mode, a capability change could not regenerate the deck extract without the ignored MTGJSON files.
5. **`pin` mode.** It rewrites `inputs.json` in place:
   - from the seed manifest's bytes and fields: `seed.sha256`, `seed.manifestSha256`, `seed.generatedAt`, `seed.sourceUpdatedAt`, `seed.oracleCount`, and `seed.printCount`;
   - `digests.*` for the six input files;
   - with `--coverage <report>`: `coverageReport.sha256` and `coverageReport.capabilityVersion` from the report.

   It edits no other field. The README tells the operator to update the descriptive record fields by hand (`coverageReport.headCommit`, `generatedAt`, image IDs, `supportedOfCommanderLegal`) in the same commit. It writes with `stableStringify`, and `inputs.json` is already in that form, so running `pin` on unchanged files is a byte-level no-op. Task 3.6 tests that.
6. **Header and usage.** The header comment now describes the maintained tool and its requirement, and usage lists all eight modes.

The tool keeps its own code style (double quotes, semicolons). It is not reformatted to match `scripts/stack/`, so the diff of slice B stays small.

### Decision 4: Wiring

- `package.json` gets three edits:
  - `"rules-coverage": "node scripts/rules-coverage/staple-coverage.mjs"`, so `pnpm rules-coverage rank` and the other modes work;
  - `"check:rules-coverage": "node scripts/rules-coverage/staple-coverage.mjs check"`;
  - `scripts/rules-coverage/staple-coverage.test.mjs` appended to `test:scripts`.
- The test file includes the committed-data check. Through `test:scripts`, it runs in `pnpm validate` (stack lane) and in CI's frontend job, with no workflow edit. It adds about 10 seconds.
- `scripts/naming/terms.json` `rulesPaths.paths` gets `scripts/rules-coverage/**`. The naming checker skips `.json` contents but scans the tool and its README, whose prose about rules matches the banned target forms elsewhere.
- No CI workflow file changes, and `pnpm validate` gets no new step.

### Decision 5: Tests

`scripts/rules-coverage/staple-coverage.test.mjs`, using `node:test`. Each failure-path test spawns the tool as a child process over a temporary copy of the data directory, and asserts on its exit code and standard error.

| Test | Inputs | Asserts |
| --- | --- | --- |
| Committed outputs regenerate | The committed data and seed | `check` exits 0. `rank` and `deck` into a temporary directory, run twice, give the committed bytes |
| Seed mismatch | A temporary `inputs.json` with a different `seed.sha256`, and one with a different `seed.manifestSha256` | Exit 3, `seed-mismatch:` on standard error, no output written |
| Other pin mismatch | A temporary taxonomy with one byte changed | Exit 1, `refusing:` naming the capability taxonomy, not `seed-mismatch` |
| Stale output | A temporary `staple-coverage.json` with one byte changed | `check` exits 1 and names that file |
| Rank and deck on a synthetic catalog | A gzipped synthetic seed of about 12 cards built by the test, a tiny taxonomy with one prerequisite chain, maps, and two one-card-type decks | Steps, cumulative points, unlocked counts, and deck playability equal hand-computed values. A prerequisite cycle and an unsorted `requires` are refused |
| Seed streaming | A synthetic gzipped seed whose strings hold braces, brackets, and escaped quotes, compressed so that card boundaries cross chunk boundaries | Every card parses and none is lost |
| `deck-support` matches `deck-extract` | A synthetic seed, report, deck index, and deck files | Both modes write byte-identical `deck-support.json` |
| `pin` | A temporary copy of the committed data | A no-op on unchanged files. After a taxonomy edit, it updates only `digests.capabilityTaxonomy`, and `rank` then runs |

The synthetic seed uses invented card names and text, so the fixtures hold no real Oracle text.

### Decision 6: Streaming The JSON Report

- **Today.** `oneShot` with a JSON path runs `compose(..., { captureStdout: true })`, and `writeJsonReport` receives `stdout` as a string.
- **After:**
  - `oneShot` resolves the target as today (`INIT_CWD`, then the working directory) and creates its directory. It opens the temporary file `${target}.${process.pid}.tmp` and runs Compose with that file's descriptor as the child's standard output (`stdio: ['ignore', fd, 'inherit']`), then closes it. `run()` gains a `stdoutFd` option for this. `maxBuffer` no longer applies, because nothing is buffered.
  - `writeJsonReport` becomes `finishJsonReport(target, temporary, status, deps)`, with the same outcomes and messages as today:
    - a nonzero status copies the temporary file to standard output (as today's pass-through), removes it, and returns the status;
    - output that does not parse as JSON removes the file, prints `the report was not JSON; no file was written`, and returns 1;
    - otherwise it appends a final LF if one is missing and renames the file over the target;
    - any file error removes the temporary file, prints `the report could not be written to <target>: <code>`, and returns 1.
  - Success prints `report written to <target>`.
  - JSON validation reads the file once. At about 97 MB, that is well under V8's string limit. A future report near that limit would need a streaming validator, which the README notes.
- **Tests in `scripts/stack/stack.test.mjs`:**
  - the existing `writeJsonReport` tests are rewritten for `finishJsonReport` with injected file operations;
  - a new test runs a real Node child that prints a valid JSON document of 80 MiB, through the same descriptor path that `oneShot` uses, and checks that the file is complete, parses, and has the child's SHA-256;
  - the existing source-order test on `oneShot`'s body is updated to the new calls.

### Decision 7: Apply Evidence For The Promotion

- **The move.** `pnpm rules-coverage rank` and `pnpm rules-coverage deck`, each run twice at the new home, give `fe3544cc…` and `ee5d5676…`, and `pnpm check:rules-coverage` passes.
- **The streaming fix, live.** The fix is proved in the disposable `grimoire-validate` project, under the guards of archived design Decision 6:
  1. `pnpm status --profile validate`;
  2. `pnpm catalog:bootstrap --profile validate`;
  3. `pnpm playtest:coverage --profile validate --commander-catalog --json .tmp/rules-coverage/commander-catalog-coverage.json`, without `--no-build`;
  4. the image ID recorded before and after the report;
  5. `pnpm stop --profile validate`.

  The evidence records the report's size and SHA-256 and its exit code. `grimoire-app` is never used.
- **Support still holds.**
  - `extract --variant V2` and `deck-support` over that fresh report write to a scratch directory, never to `data/`.
  - Each extract must equal the committed one in every field except `coverageSha256`.
  - If any support fact differs, apply stops and asks the owner. A difference would mean support moved without a change saying so.
  - The committed extracts and `inputs.json`'s report pin stay as archived, because this change changes no support.

### Decision 8: The Requirement

- The added requirement follows the archived area 15 wording and makes it testable at the maintained path. It names three triggers for regenerating: a capability added, split, merged, or removed; a capability marked present or re-estimated; and a change in which cards the rules library supports.
- "A capability lands" in Decision 17 means marking it present, which the second trigger covers. The support trigger also covers changes, such as entry 4b, that add no capability.
- The seed-refresh duty is a separate paragraph, because a seed refresh changes no rules code.
- Later roadmap changes modify this requirement when support becomes tiered:
  - entry 3 adds parse outcomes to the measures;
  - entry 4a counts Covered, with Verified beside it.

  This change does not anticipate those changes.
- "Capability Coverage Commands" gains one sentence and one scenario. Its other text is unchanged.

### Decision 9: Documentation

- `docs/development/development.md` gets four edits:
  - the command table gains `pnpm rules-coverage` and `pnpm check:rules-coverage`;
  - "Performance And Evidence Tools" becomes "Performance, Evidence, And Coverage Tools", and lists `scripts/rules-coverage/README.md`;
  - the opening sentence of that section stops claiming that every tool there needs a started stack;
  - the seed-refresh bullet that begins "Write to a scratch directory" says that replacing the committed bundle also re-pins and regenerates rules coverage tracking.
- `docs/operations/operations.md` "Playtest Coverage" says that `--json` streams the report to the host path, whatever its size.
- `scripts/rules-coverage/README.md` starts with a TL;DR, then has these sections:
  - Files;
  - Modes;
  - The Check;
  - Refreshing After A Capability Or Support Change, with the five validate-stack steps of Decision 7, then `extract`, `deck-support`, map edits, `pin --coverage`, `rank`, `deck`, and `check`;
  - Seed Refresh;
  - What Stays Out, covering EDHREC, MTGJSON, the report, and the narratives;
  - Per-Change Evidence, with the eight items of area 15 and a pointer to the archived roadmap for the order until the first checkpoint.

  The README holds no roadmap order and no progress figures. Those are in the outputs and in each change's design.
- No README.md, `docs/architecture.md`, or decision-record edit. No API, auth, route, or architecture changes.

### Decision 10: Slices, Ownership, And Write Set

One contributor at a time, and the orchestrator of this change commits. The write set is:
- `scripts/rules-coverage/**`;
- `scripts/stack/stack.mjs` and `scripts/stack/stack.test.mjs`;
- `scripts/naming/terms.json` and `package.json`;
- `docs/development/development.md` and `docs/operations/operations.md`;
- this change's directory.

The archive step also writes `openspec/specs/mtg-rules-capabilities/spec.md`. Nothing else is edited, and the archived analysis is read only.

| Slice | Content | Commit Is Valid Because |
| --- | --- | --- |
| A. Promote | Byte copies of the tool and data, the `inputs.json` path note, `rulesPaths` | Digests match, `pnpm check:naming` passes, and nothing calls the tool yet |
| B. Maintain | Tool changes (Decision 3), tests, README, `package.json`, development guide | `pnpm test:scripts`, `pnpm check:rules-coverage`, `pnpm check:docs`, and `pnpm check:naming` pass |
| C. Stream | Wrapper fix and tests, operations guide | `pnpm test:scripts` passes |
| D. Evidence | Decision 7's live runs and the per-change evidence | `pnpm validate` passes, and implementation review closes |

Each slice is committed with its task checkboxes. Siblings: entries 2 and 3 run later, in roadmap order, and also write `scripts/rules-coverage/README.md` (entry 2) and the tracked data (entry 3). They start only after this change archives, so no write sets overlap.

### Decision 11: Validation

- **Plan.** `pnpm exec openspec validate promote-rules-coverage-tracking --strict`, `pnpm run check:openspec`, `pnpm check:naming`, and `pnpm run check:docs`.
- **Each slice.** The checks in Decision 10's table.
- **Before review closeout.** `pnpm validate`, plus `pnpm check:naming`, which `validate` skips.
- **Archive.** Normal spec sync, because the requirement is enduring. No `--skip-specs`.

## Risks / Trade-offs

- **CI time.** The check streams a 62 MB seed twice, about 8 seconds, plus the synthetic tests. This is accepted, because a seed refresh must not land with stale tracking.
- **The pinned report no longer exists.** Re-checking the extracts needs a fresh report, and Decision 7 does that once. The pin stays a record of provenance, not a file anyone can fetch.
- **`pin` can hide a mistake.** It re-pins whatever is on disk. The guards that matter still hold:
  - `rank` refuses a map whose Oracle IDs differ from the staple list derived from the seed;
  - it refuses an extract made from another report than the one pinned;
  - `check` compares outputs.

  Pinning is bookkeeping, not validation.
- **Whole-file JSON validation** in the wrapper is bounded by V8's string limit (about 512 MiB). That is far above today's report, and the README states it.
- **A later refresh changes digests only.** When support is unchanged, a fresh report still has a new digest, so the extracts and outputs change in their digest fields only. That is the cost of pinning provenance, and it is accepted.

## Migration Plan

There is no data or runtime migration. After archive, the maintained tool is the only copy anyone runs. Roadmap entries from 2 on use it, and each follows the requirement.

## Later Changes

- Entry 2 adds the owner-run rules-file procedure to `scripts/rules-coverage/README.md`.
- Entry 3 adds parse outcomes, the support manifest, and the first checkpoint, which reruns `rank` and `deck` from this home.
- Entry 4a moves support counting to Covered.

## Resolved Questions

- **Location:** `scripts/rules-coverage/`, as the archived area 15 names it.
- **Regenerate extracts now?** No. Support is unchanged, so the archived extracts stay, and a fresh report only confirms them (Decision 7).
- **New CI step?** No. `test:scripts` already runs in validate and CI.
- **MTGJSON for later refreshes?** Not needed. `deck-support` rebuilds the deck extract from committed decks (Decision 3).

## Estimate And Evidence Template

- **Estimated:** 5 structural points, outside D2 (roadmap entry 1).
- **Actual, capabilities, corrections, unlocks, performance, productions, walks:** recorded at task 6.2. Predicted: no capabilities, no corrections, 82 staples unlocked and 46 supported (unchanged), no milestone deck, no performance effect (no rules library or server change; the explicit performance command is not run), and no productions, walk, AI policy, or fingerprint effect.

## Plan Review Evidence

To be filled by task 1.3.

## Implementation Evidence

To be filled by tasks 2.4, 3.8, 4.4, and 5.x.
