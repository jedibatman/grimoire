## TL;DR

Copy the coverage tool and its nine JSON files from the archived analysis into `scripts/rules-coverage/` byte for byte, and prove the move with the archived output digests. Then make the tool maintainable: default paths, a stack-free `check` mode run by `pnpm test:scripts`, a distinct seed-mismatch exit, `deck-support` and `deck-reseed` modes that need no MTGJSON files, and a `pin` mode. Fix the stack wrapper's 64 MiB buffer by streaming the report to its file. Add the tracking requirement. Nothing about card support or rules behavior changes.

## Context

- **Source.** Roadmap entry 1 of the archived target architecture (`openspec/changes/archive/2026-11-27-analyze-rules-engine-architecture/analysis/target-architecture.md`, area 15, Roadmap Table, Effects Table, Entry Notes 1) and the archived design's Decision 17. Decision record 0005 lists this change among those that must land before the direction becomes current.
- **Base.** This branch was fast-forwarded to the integration branch `migrate/bootstrap-slice-4` at `e39c6135`, the first commit that holds the archive. `main` does not hold it yet.
- **The tool today.** `analysis/tools/staple-coverage.mjs` (997 lines, Node built-ins only) has five modes: `gate`, `extract`, `rank`, `deck-extract`, and `deck`. Every path is an argument. `rank` and `deck` check each input's SHA-256 against `analysis/inputs.json` and refuse on a mismatch, but a seed mismatch gives the same error shape as any other. A thrown error leaves the process with exit code 1 and a stack trace.
- **Measured at the base.** Run from the archive, `rank` and `deck` each take about 4 seconds on the committed seed (62 MB gzipped), and reproduce the archived outputs: `staple-coverage.json` `fe3544ccd75cea4c4e879a5d160dfe43f88beb447b6670b7e95a5072a2736780` and `deck-milestones.json` `ee5d567696895dae2b94357204a8b51165924c5a84a7fd5253c52c3065668234`. No data file holds a path that depends on its own location. `inputs.json` holds repository-relative paths for the seed and manifest, plus notes naming ignored files. Neither output holds any path, so moving the files changes no output byte.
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

All changes leave the `rank`, `deck`, `extract`, `deck-extract`, and `gate` computations as they are. Slice B's diff touches argument handling, error reporting, and output plumbing, and adds four modes.

1. **Default paths.** The tool resolves the repository root from its own location (`new URL("../..", import.meta.url)`). A `--data <dir>` argument names the data directory, defaulting to `scripts/rules-coverage/data/`. Any omitted path argument defaults as follows:
   - `--inputs`, `--support`, `--taxonomy`, `--map`, `--decks`, `--deck-support`, `--deck-map`: the files of those names under the data directory;
   - `--seed`, `--manifest`: `src/catalog-seed/mtg/default_cards_seed.json.gz` and `default_cards_seed_manifest.json`;
   - `--out`: for `rank`, `staple-coverage.json`; for `deck`, `deck-milestones.json`; for `deck-support`, `deck-support.json`; for `deck-reseed`, `milestone-decks.json`. Each is under the data directory.

   `check` compares against `staple-coverage.json` and `deck-milestones.json` in the data directory, so a test can point the whole tool at a temporary copy with one `--data`. `extract`, `deck-extract`, and `gate` still require their ignored inputs (`--coverage`, `--decklist`, `--sample`) and their explicit outputs. The archived explicit-argument invocations keep working.
2. **`check` mode.** It regenerates both outputs in memory and compares each output's bytes with the committed file.
   - Each comparison that differs prints `stale: <path> differs from its regenerated bytes`. After both comparisons, the mode exits 1 if either differed.
   - It writes no file. To make this possible, `rank` and `deck` are split into a pure part and a thin writer:
     - `rank`'s pure part returns its output string together with the state that `deck` already takes from it (`returnState` today);
     - `deck`'s pure part calls it once and returns both output strings.

     So `check` streams the seed once, about 4 seconds at the base.
   - It reads only committed files, so it needs no stack and no ignored file.
3. **Distinct seed mismatch.** `checkDigest` throws a `SeedMismatch` error for the labels `seed` and `seed manifest`. Every other digest mismatch throws a refusal.
   - A top-level handler prints only the message: `seed-mismatch: <label> digest <actual> differs from pinned <expected>; re-pin and regenerate (scripts/rules-coverage/README.md, Seed Refresh)`, or `refusing: …`.
   - Exit codes: 3 for a seed mismatch, 1 for any other refusal, stale output, or error, and 2 for a usage error (as today).
   - `check`, `rank`, `deck`, `deck-support`, and `deck-reseed` check the seed and manifest digests before any other pin. A change that replaces the seed and also edits another input therefore still gets the seed-mismatch error.
   - Messages that say `analysis/inputs.json` now say `inputs.json`.
4. **`deck-support` mode.** It takes `--inputs`, `--seed`, `--decks` (the committed milestone decks), `--coverage` (a fresh report), and `--out`.
   - It checks the seed and the milestone decks against their pins. The milestone decks must have been resolved against the pinned seed.
   - It writes `deck-support.json` with the same per-card logic, field order, and `stableStringify` as `deck-extract`.
   - `coverageSha256` is the given report's SHA-256 (as `extract` does), and `capabilityVersion` comes from the report.
   - `deck-extract` keeps its own extract for when a checkpoint swaps a deck. Both share one function for the support entries, so they cannot drift.
   - Why: without this mode, a capability change could not regenerate the deck extract without the ignored MTGJSON files.
5. **`deck-reseed` mode.** It re-resolves the committed milestone decks against the current seed, without MTGJSON. A seed refresh needs it, because `deck` and `deck-support` refuse decks whose `seedSha256` differs from the pinned seed.
   - It takes `--inputs`, `--seed`, `--decks`, and `--out`, and checks the seed against its pin.
   - For every deck, it runs `deck-extract`'s checks again through the same shared functions and `loadDeckCards`. Each Oracle ID must resolve to a deck-eligible seed card. The deck must hold 100 cards, have one commander candidate, and contain no banned card, and the four color identities must stay distinct.
   - It recomputes each deck's `identity` from its commander's seed entry and requires the four to stay distinct.
   - It rewrites `seedSha256`, `identity`, and each card's and commander's `name` from the seed. It keeps every other field, including the MTGJSON digests.
   - If any check fails, it refuses and lists each Oracle ID that no longer resolves or no longer passes, and writes nothing.
   - An Oracle ID that leaves the seed is a deck swap, which needs owner-approved MTGJSON files and `deck-extract` (archived design Decision 16). This mode never invents a replacement.
6. **`pin` mode.** It rewrites `inputs.json` in place:
   - `seed.sha256`, hashed from the gzipped seed file itself;
   - `seed.manifestSha256`, hashed from the manifest file;
   - `seed.generatedAt`, `seed.sourceUpdatedAt`, `seed.oracleCount`, and `seed.printCount`, copied from the manifest's `generated_at`, `source_updated_at`, `oracle_count`, and `print_count`;
   - `digests.*` for the six input files;
   - with `--coverage <report>`: `coverageReport.sha256` and `coverageReport.capabilityVersion` from the report.

   It edits no other field. The README tells the operator to update the descriptive record fields by hand (`coverageReport.headCommit`, `generatedAt`, image IDs, `supportedOfCommanderLegal`) in the same commit. It writes with `stableStringify`, and `inputs.json` is already in that form, so running `pin` on unchanged files is a byte-level no-op. Task 3.6 tests that.
7. **Header and usage.** The header comment now describes the maintained tool and its requirement, and usage lists all nine modes.

The tool keeps its own code style (double quotes, semicolons). It is not reformatted to match `scripts/stack/`, so the diff of slice B stays small.

### Decision 4: Wiring

- `package.json` gets three edits:
  - `"rules-coverage": "node scripts/rules-coverage/staple-coverage.mjs"`, so `pnpm rules-coverage rank` and the other modes work;
  - `"check:rules-coverage": "node scripts/rules-coverage/staple-coverage.mjs check"`;
  - `scripts/rules-coverage/staple-coverage.test.mjs` appended to `test:scripts`.
- The test file includes the committed-data check. Through `test:scripts`, it runs in `pnpm validate` (stack lane) and in CI's frontend job, with no workflow edit. It adds about 12 seconds, most of it from three passes over the real seed: the committed-data `check`, the stale-output test, and the `pin` test's `check`. The seed-mismatch tests only hash the seed (well under a second), and every other test uses the synthetic seed. Running `rank` and `deck` twice is apply evidence (task 2.4), not a CI test.
- `scripts/naming/terms.json` `rulesPaths.paths` gets `scripts/rules-coverage/**`. The naming checker skips `.json` contents but scans the tool and its README, whose prose about rules matches the banned target forms elsewhere.
- No CI workflow file changes, and `pnpm validate` gets no new step.

### Decision 5: Tests

`scripts/rules-coverage/staple-coverage.test.mjs`, using `node:test`. Each failure-path test spawns the tool as a child process with `--data` pointing at a temporary copy of the data directory, and asserts on its exit code and standard error.

| Test | Inputs | Asserts |
| --- | --- | --- |
| Committed outputs regenerate | The committed data and seed | `check` exits 0 and writes no file |
| Seed mismatch | A temporary `inputs.json` with a different `seed.sha256`, and one with a different `seed.manifestSha256` | Exit 3, `seed-mismatch:` on standard error, no output written |
| Other pin mismatch | A temporary taxonomy with one byte changed | Exit 1, `refusing:` naming the capability taxonomy, not `seed-mismatch` |
| Stale output | A temporary `staple-coverage.json` with one byte changed | `check` exits 1 and names that file |
| Rank and deck on a synthetic catalog | A gzipped synthetic seed of about 12 cards built by the test, a tiny taxonomy with one prerequisite chain, maps, and two one-card-type decks | Steps, cumulative points, unlocked counts, and deck playability equal hand-computed values. A prerequisite cycle and an unsorted `requires` are refused |
| Seed streaming | A synthetic gzipped seed whose strings hold braces, brackets, and escaped quotes, compressed so that card boundaries cross chunk boundaries | Every card parses and none is lost |
| `extract` | A synthetic seed and a synthetic catalog report | The staple list, groups, positions, support flags, sorted requirement codes, `capabilityVersion`, and `coverageSha256` (the report file's SHA-256) are the expected values. A report of another type is refused |
| `deck-support` matches `deck-extract` | A synthetic seed, report, deck index, and deck files | Both modes write byte-identical `deck-support.json` |
| `deck-reseed` | Synthetic decks resolved by `deck-extract`, then a second synthetic seed with one card renamed, and a third with one deck card removed | Against the second seed, it rewrites only `seedSha256` and that name, and `deck` then runs once the decks are re-pinned. Against the third, it refuses, names the Oracle ID, and writes nothing |
| `pin` | A temporary copy of the committed data | A no-op on unchanged files. After a taxonomy edit, it updates only `digests.capabilityTaxonomy`, and `check` then fails only as stale, not as a pin refusal |

The synthetic seed uses invented card names and text, so the fixtures hold no real Oracle text.

### Decision 6: Streaming The JSON Report

- **Today.** `oneShot` with a JSON path runs `compose(..., { captureStdout: true })`, and `writeJsonReport` receives `stdout` as a string.
- **After:**
  - A new exported helper, `runToJsonReport(command, args, jsonPath, deps)`, does the whole path:
    - it resolves the target as today (`INIT_CWD`, then the working directory) and creates the target's directory;
    - it opens the temporary file `${target}.${process.pid}.tmp`;
    - it runs the command with that file's descriptor as the child's standard output (`spawnSync` with `stdio: ['ignore', fd, 'inherit']`, the repository root as working directory, and the environment its caller passes), closes the descriptor, and calls `finishJsonReport`.

    `maxBuffer` no longer applies, because nothing is buffered.
  - If creating the directory or opening the file fails, the helper prints the same `the report could not be written to <target>: <code>` message, returns 1, and runs nothing.
  - `oneShot` calls the helper with `docker`, `[...composeBase(activeProfile), ...oneShotComposeArgs(mode, forward, { captureStdout: true })]`, and `env: { ...childEnvironment(), ...profileEnvironment(activeProfile) }`, the environment `compose()` builds. Without the profile variables, `compose.yml`'s required `GRIMOIRE_*` values are missing and Compose refuses to start. It still passes `-T`, because the container's output must not be a terminal.
  - `writeJsonReport` becomes `finishJsonReport(target, temporary, status, deps)`, with the same outcomes and messages as today:
    - a nonzero status copies the temporary file to standard output (as today's pass-through), removes it, and returns the status;
    - output that does not parse as JSON removes the file, prints `the report was not JSON; no file was written`, and returns 1;
    - otherwise it appends a final LF if one is missing and renames the file over the target;
    - any file error removes the temporary file, prints `the report could not be written to <target>: <code>`, and returns 1.
  - Success prints `report written to <target>`.
  - JSON validation reads the file once. At about 97 MB, that is well under V8's string limit. A future report near that limit would need a streaming validator, which the README notes.
- **Tests in `scripts/stack/stack.test.mjs`:**
  - the existing `writeJsonReport` tests are rewritten for `finishJsonReport` with injected file operations;
  - a new test calls `runToJsonReport` with `process.execPath` and a script that prints a valid JSON document of 80 MiB. It checks that the file is complete, parses, and has the expected SHA-256, and that no temporary file remains;
  - a new test checks that a target whose directory cannot be created exits 1 with the `could not be written` message, and runs nothing;
  - the existing source-order test on `oneShot`'s body is updated to the new calls. It asserts that `-T` is still passed and that the environment includes `profileEnvironment(activeProfile)`.

### Decision 7: Apply Evidence For The Promotion

- **The move.** `pnpm rules-coverage rank` and `pnpm rules-coverage deck`, each run twice at the new home, give `fe3544cc…` and `ee5d5676…`, and `pnpm check:rules-coverage` passes.
- **The streaming fix, live.** The fix is proved in the disposable `grimoire-validate` project only, under these guards, carried over from archived design Decision 6. The README states the same guards in full, because it is the lasting procedure for later changes.
  1. **Check the project first.** Run `pnpm status --profile validate`. If another session's containers are running, wait; do not reset or take over the project. If `migrate` refuses an existing `grimoire-validate` volume left by another branch, ask the owner before running `pnpm reset --profile validate`.
  2. **Bootstrap and report from this worktree.** Run `pnpm catalog:bootstrap --profile validate`, then `pnpm playtest:coverage --profile validate --commander-catalog --json .tmp/rules-coverage/commander-catalog-coverage.json`. Do not pass `--no-build`, so the image is rebuilt from this worktree just before the report.
  3. **Match the image IDs.** Record `docker image inspect --platform "linux/$(docker version --format '{{.Server.Arch}}')" grimoire-validate:local --format '{{.Id}}'` right after the bootstrap and again right after the report. (Corrected during apply, task 5.1: the plan first recorded the plain `{{.Id}}`, which is the manifest list's digest under the containerd image store and changes on every build.) If they differ, another session's build got in between: discard the report and rerun. After two mismatches with no other session active, record both IDs and ask the owner instead of looping. Also record the report's capability version.
  4. **Stop.** Run `pnpm stop --profile validate` to stop the containers this run started.

  The evidence records the report's exit code, size, and SHA-256. `grimoire-app` is never used.
- **Support still holds.**
  - `extract --variant V2` and `deck-support` over that fresh report write to a scratch directory, never to `data/`.
  - Each extract must equal the committed one in every field except `coverageSha256`.
  - If any support fact differs, apply stops and asks the owner. A difference would mean support moved without a change saying so.
  - The committed extracts and `inputs.json`'s report pin stay as archived, because this change changes no support.

### Decision 8: The Requirement

- The added requirement follows the archived area 15 wording and makes it testable at the maintained path. It names three triggers for regenerating:
  - a capability added, split, merged, or removed;
  - a capability landed or re-estimated;
  - a change in which cards the rules library supports.
- "A capability lands" (Decision 17) means a change implements what a taxonomy entry defines, and the requirement says that change SHALL mark the entry present. So a framework change that unlocks no card, such as `surface-card-interactions` with `cap.closed-events-with-causes`, cannot skip the regeneration by leaving the flag false. The support trigger also covers changes that add no capability, such as entry 4b.
- **`surface-card-interactions` (entry 4) is bound by this requirement.** It is active and plan-only, and its artifacts predate the requirement. When its owner rebases its version text before apply, as the roadmap's Effects Table already requires, the owner also adds tasks to that change:
  - mark `cap.closed-events-with-causes` present;
  - generate a fresh catalog report;
  - regenerate both extracts and run `pin`, `rank`, `deck`, and `check`;
  - commit inputs, pins, and outputs with the change.

  This change does not edit that change's files, which are outside its write set. Task 6.5 hands the note to the orchestrator.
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
- `docs/operations/operations.md` "Playtest Coverage" says that `--json` streams the report to the host path, and that a report too large to check as JSON (about 512 MiB) is not written.
- `scripts/rules-coverage/README.md` starts with a TL;DR, then has these sections:
  - Files;
  - Modes;
  - The Check;
  - Refreshing After A Capability Or Support Change: the four validate-stack guards of Decision 7, stated in full, then `extract`, `deck-support`, map edits, `pin --coverage`, `rank`, `deck`, and `check`. `check` regenerates both outputs a second time, which meets the requirement's "twice";
  - Seed Refresh, in this order:
    1. `pin`;
    2. `deck-reseed`;
    3. `pin` again, because `deck-reseed` changed the milestone decks;
    4. a fresh report under the same guards;
    5. `extract` and `deck-support`;
    6. the maps, against the new extracts: the staple map adds each card entering the list and drops each card leaving it; the deck map adds and maps each unsupported deck card leaving the list and drops each one entering it; then any support changes are applied as in the capability refresh;
    7. `pin --coverage`;
    8. `rank`, `deck`, and `check`.

    (Corrected during apply, task 6.1: the plan ran `deck-support` after the maps and moved only staples, so a support change or a deck card crossing the staple cut would have made `deck` refuse.)

    `deck-reseed` refusing stops the refresh until the owner decides on a deck swap. It refuses when a deck card leaves the seed or becomes banned, when a commander is no longer a commander candidate, or when two decks' identities collide;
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

- **CI time.** The tests stream the 62 MB seed three times, about 12 seconds, plus the synthetic tests. This is accepted, because a seed refresh must not land with stale tracking.
- **The pinned report no longer exists.** Re-checking the extracts needs a fresh report, and Decision 7 does that once. The pin stays a record of provenance, not a file anyone can fetch.
- **`pin` can hide a mistake.** It re-pins whatever is on disk. The guards that matter still hold:
  - `rank` refuses a map whose Oracle IDs differ from the staple list derived from the seed;
  - it refuses an extract made from another report than the one pinned;
  - `check` compares outputs.

  Pinning is bookkeeping, not validation.
- **Whole-file JSON validation** in the wrapper is bounded by V8's string limit (about 512 MiB). That is far above today's report of about 97 MB, and the README and the operations guide state it. A larger report fails closed: nothing is written, which the requirement allows.
- **A later refresh changes digests only.** When support is unchanged, a fresh report still has a new digest, so the extracts and outputs change in their digest fields only. That is the cost of pinning provenance, and it is accepted.

## Migration Plan

There is no data or runtime migration. After archive, the maintained tool is the only copy anyone runs. Roadmap entries from 2 on use it, and each follows the requirement.

## Later Changes

- Entry 4, `surface-card-interactions`, gains the tracking tasks of Decision 8 when it is rebased.
- Entry 2 adds the owner-run rules-file procedure to `scripts/rules-coverage/README.md`.
- Entry 3 adds parse outcomes, the support manifest, and the first checkpoint, which reruns `rank` and `deck` from this home.
- Entry 4a moves support counting to Covered.

## Resolved Questions

- **Location:** `scripts/rules-coverage/`, as the archived area 15 names it.
- **Regenerate extracts now?** No. Support is unchanged, so the archived extracts stay, and a fresh report only confirms them (Decision 7).
- **New CI step?** No. `test:scripts` already runs in validate and CI.
- **MTGJSON for later refreshes?** Capability and support refreshes don't need it: `deck-support` rebuilds the deck extract from the committed decks. Seed refreshes don't either: `deck-reseed` re-resolves the committed decks against the new seed (Decision 3). MTGJSON is needed again only for a deck swap, which needs the owner's approval anyway.

## Estimate And Evidence Template

- **Estimated:** 5 structural points, outside D2 (roadmap entry 1).
- **Actual, capabilities, corrections, unlocks, performance, productions, walks:** recorded at task 6.2. Predicted: no capabilities, no corrections, 82 staples unlocked and 46 supported (unchanged), no milestone deck, no performance effect (no rules library or server change; the explicit performance command is not run), and no productions, walk, AI policy, or fingerprint effect.

## Plan Review Evidence

**Round 0, 2026-11-27.** A first review was started, then stopped when the owner paused all sessions. It reported nothing, so nothing is recorded from it.

**Round 1, 2026-11-30.** One independent reviewer (general-purpose subagent, read only). It checked the plan against the archived roadmap and design, the tool, decision records 0002 and 0005, the main specs, the stack wrapper, CI, and the naming and docs checkers.

It confirmed six things by running them:
- strict validate passes;
- the archived digests reproduce;
- no support has moved since the pin;
- `inputs.json` is in stable form;
- the seed is a plain Git file;
- the MODIFIED requirement is copied word for word.

Two material and six minor findings, all accepted:

| Finding | Severity | Change Made |
| --- | --- | --- |
| A seed refresh was impossible without MTGJSON: `deck` refuses milestone decks whose `seedSha256` differs from the pin, and only `deck-extract` rewrites them | Material | Decision 3.5 adds `deck-reseed`, with its test in Decision 5. The spec's seed-refresh list re-resolves the decks. The README's Seed Refresh steps and Resolved Questions are corrected |
| The trigger "marks a capability present" let a framework change skip regeneration, and the active `surface-card-interactions` (entry 4) is bound without knowing it | Material | The spec trigger becomes "lands a capability, which SHALL mark it present", with a scenario. Decision 8, Later Changes, proposal Impact, and task 6.5 carry the note for entry 4's rebase |
| CI cost understated: `check` and the tests read the seed several times | Minor | `check` takes both outputs from one seed pass (Decision 3.2). The twice-run stays apply evidence. Cost restated in Decision 4 |
| No way to point `check` at a copied data directory | Minor | `--data <dir>` (Decision 3.1) |
| The README would carry step names, not the archived Decision 6 guards | Minor | Decision 7 states guards 1 to 4 in full, and Decision 9 puts them in the README |
| Streaming gaps: keeping `-T`, failures before the run, and a test entry point | Minor | Decision 6: the exported `runToJsonReport`, `-T` kept and asserted, directory and open failures sent to the same message, and a new test |
| Wording: the seed digest comes from the gzip file, not the manifest; `inputs.json` holds repository-relative paths; the data holds more than IDs; the size scenario was unbounded | Minor | Decision 3.6, Context, and proposal Impact corrected. The scenario is bound to the roughly 97 MB catalog report, and the 512 MiB limit is in Risks and the operations guide |
| `extract` had no synthetic test | Minor | Added to Decision 5 |

**Round 2, 2026-11-30.** The same reviewer rechecked every round-1 fix against the source. It found them correct, including `deck-reseed` against `deckExtract` and `loadDeckCards`, and the single-pass `check`. One new material finding and four minor ones, all accepted:

| Finding | Severity | Change Made |
| --- | --- | --- |
| `runToJsonReport` would have spawned with `run()`'s environment, which strips the `GRIMOIRE_*` profile variables that `compose.yml` requires, so `playtest:coverage --json` would fail before starting | Material | Decision 6 and task 4.1: `oneShot` passes `compose()`'s environment (`childEnvironment()` plus `profileEnvironment(activeProfile)`), and the source-order test asserts it |
| The README's Seed Refresh would refuse at `deck-support`, because `deck-reseed` leaves the milestone-deck pin stale | Minor | Decision 9: a `pin` right after `deck-reseed`, with the steps numbered |
| `check` entering through `deck` checks the deck pins before the seed, so a seed refresh that also edits the deck map would exit 1, not 3 | Minor | Decision 3.3: every reading mode checks the seed and manifest before any other pin |
| `deck-reseed` kept `identity` while requiring distinct identities, and the README named only one stop condition | Minor | Decision 3.5 recomputes identity from the commander's seed entry. Decision 9 lists every refusal that stops a refresh |
| CI cost still understated (the stale-output test reads the seed again) | Minor | Decision 4 and Risks: about 12 seconds |

**Round 3, 2026-11-30 (closeout).** The same reviewer rechecked the round-2 fixes against `scripts/stack/stack.mjs` and the archived tool:
- the environment `runToJsonReport` is given matches `compose()`;
- the seed is checked before any other pin, and outputs are unaffected;
- `deck-reseed` recomputes identity the way `deckExtract` does;
- walking the numbered Seed Refresh steps through every guard, each step passes.

**No material findings remain.** One optional point was accepted: the README says that `check` is the second run the requirement asks for (Decision 9).

## Implementation Evidence

Apply started 2026-11-30 from `main` at `e2bd5942`, which holds all three approved M0 plans.

### Slice A: Promote

- **Copies (task 2.1).** The tool and the nine data files are byte-identical to the archived copies. The six pinned inputs match `inputs.json` `digests`.
- **Pins (task 2.2).** `data/inputs.json` changes only `coverageReport.path`, to `.tmp/rules-coverage/commander-catalog-coverage.json (ignored, not committed)`. The file is still in `stableStringify` form.
- **Naming (task 2.3).** `scripts/rules-coverage/**` is in `rulesPaths`. `pnpm check:naming` reports no hits, and `pnpm test:naming` passes 114 of 114.
- **Outputs (task 2.4).** Run twice each from the new home with explicit arguments, into a scratch directory, `rank` gave `fe3544cc…` both times and `deck` gave `ee5d5676…` both times. Both equal the archived digests.
- **Archive (task 2.5).** `git status` shows no change under the archive.

### Slice B: Maintain The Tool

- **Tool (tasks 3.1 to 3.5).** Every path defaults from the repository root and `--data`, and explicit arguments still work. `rank` and `deck` are split into pure parts and writers, and `deck`'s pure part returns both outputs from one seed pass. `check`, `deck-support`, `deck-reseed`, and `pin` are added. A seed or manifest mismatch throws `SeedMismatch` (exit 3) before any other pin is checked. Other refusals and stale outputs exit 1, and usage errors exit 2. `deck-support` and `deck-extract` share one support-entry function and one deck-rule check.
- **Committed data unchanged.** `pin` is a no-op on the committed data, and `deck-reseed` on the committed seed reproduces `milestone-decks.json` byte for byte.
- **Tests (task 3.6).** `staple-coverage.test.mjs` holds 14 tests covering every row of Decision 5. Its synthetic world uses nine invented cards, a five-capability taxonomy with a prerequisite chain, and two 100-card decks. **Deviation:** there is no committed `fixtures/` folder (Decision 1's layout). The test helper writes the synthetic seed, report, and deck files into a temporary directory for each test, so nothing extra is committed and none of it holds real Oracle text.
- **Wiring (task 3.7).** `package.json` gains `rules-coverage` and `check:rules-coverage`, and `test:scripts` runs the new test file.
- **Docs (task 3.8).** Added `scripts/rules-coverage/README.md`, and updated the commands, tools, and seed-refresh rule in `docs/development/development.md`.
- **Results (task 3.8).**
  - `pnpm test:scripts` passes 426 of 426 in about 13 s.
  - `pnpm check:rules-coverage` passes in 3.7 s wall time.
  - `pnpm check:docs` passes, and `pnpm check:naming` reports no hits.
  - The first `test:scripts` run failed 6 contract, generator, and undefined-identifier tests, because this worktree had no frontend `node_modules`. `pnpm install --frozen-lockfile` fixed it. No source changed.
- **Implementation review (task 3.9).** One independent review pass found nothing material. It confirmed:
  - the ranking and deck logic is unchanged;
  - `rank` and `deck` still give `fe3544cc…` and `ee5d5676…`;
  - every Decision 3 item and every Decision 5 row is present.

  It raised 13 minor findings, all accepted and fixed:
  - **Tests:**
    - `pin --coverage` is now tested: it re-pins the report and refuses another report type;
    - the seed-mismatch test now proves that `rank` and `deck` write no output;
    - the streaming test now checks every one of 290 cards;
    - requirement codes are given out of order, so their sorting is tested;
    - `deck-reseed` is tested with two problems at once (a missing card and a banned card).
  - **Code:**
    - a missing commander is listed once;
    - banned cards are named with their Oracle IDs;
    - a wrong or repeated coverage report is a clean refusal;
    - `pin` refuses a manifest that lacks a field;
    - the usage line now says "data modes".
  - **README:**
    - the sorted-key claim is limited to the files the tool writes;
    - the staple-map step says how to find the cards that entered or left the list;
    - the `pin` row and the no-change note are corrected;
    - the streaming sentence is moved to slice C, which makes it true.

  No material finding means no rereview round.

### Slice C: Stream The JSON Report

- **Wrapper (task 4.1).** `scripts/stack/stack.mjs` gains the exported `runToJsonReport`. It streams the child's standard output into `${target}.${pid}.tmp` through a file descriptor. `oneShot` calls it with `docker`, `composeBase(activeProfile)`, and `oneShotComposeArgs(..., { captureStdout: true })` (which adds `-T`), plus the environment that `compose()` builds. `writeJsonReport` becomes `finishJsonReport`, with the same messages and exit codes. If the directory or the temporary file cannot be created, it prints the "could not be written" message and runs nothing. A spawn error, returned or thrown, closes and removes the temporary file and is rethrown, as `run()` did before. `run()`'s `captureStdout` option had no callers left, so it is removed.
- **Tests (task 4.2).**
  - The two `writeJsonReport` tests are rewritten for `finishJsonReport`, with injected file operations and the printed messages asserted.
  - New: a real `node` child writes a JSON document a little over 80 MiB, and the file must be complete, parse, have the expected SHA-256, and leave no temporary file. It would fail with `ENOBUFS` under the old 64 MiB buffer.
  - New: a target whose directory cannot be created exits 1 with `ENOTDIR`, and nothing runs.
  - New: a spawn error (returned or thrown) closes and removes the temporary file and is rethrown, and an open failure exits 1 and runs nothing.
  - New: a source-order test asserts the `runToJsonReport` call, `-T`, and `profileEnvironment(activeProfile)`.
- **Docs (task 4.3).** "Playtest Coverage" in `docs/operations/operations.md` now says the report streams and that one above about 512 MiB is not written. The same sentence returns to `scripts/rules-coverage/README.md` "What Stays Out".
- **Results (task 4.4).**
  - `node --test scripts/stack/stack.test.mjs` passes 190 of 190.
  - `pnpm test:scripts` passes 431 of 431 in about 13 s.
  - `pnpm check:naming` reports no hits, and `pnpm check:docs` passes.
- **Implementation review (task 4.4).** One independent review pass found nothing material. It confirmed parity with `writeJsonReport`, the profile environment, `-T`, descriptor handling, and every Decision 6 test bullet. It measured the 80 MiB test at about 190 ms and about 530 MB peak memory. It raised three minor findings and two nits:
  - **Untested failure paths:** spawn-error and open-failure tests are added.
  - **A synchronously thrown spawn left the temporary file:** it is now closed and removed.
  - **Ctrl+C leaves `<path>.<pid>.tmp` behind:** the old code buffered the report and left nothing, but the target is never corrupted. "Playtest Coverage" now says to delete the file. Signal handling is deferred as out of proportion.
  - **Nit, comment wording:** the `runToJsonReport` comment no longer says "any size".
  - **Nit, a whitespace-sensitive source-order regex:** kept, as the neighbouring tests do the same.

  No material finding means no rereview round.

### Slice D: Live Evidence

- **Project check (guard 1).** `pnpm status --profile validate` showed no `grimoire-validate` container running. Its two volumes existed from earlier work, and `migrate` accepted them. `grimoire-app` was not touched.
- **Report (task 5.1, guards 2 and 4).** `pnpm catalog:bootstrap --profile validate` loaded 120,184 prints and 39,412 Oracle cards. Then `pnpm playtest:coverage --profile validate --commander-catalog --json .tmp/rules-coverage/commander-catalog-coverage.json` ran without `--no-build`.
  - It exited 0 in 14 s and printed `report written to …`.
  - The file is 97,519,828 bytes, and its SHA-256 is `237c0a8ded483e250e91f3e8fe580fe1a85804f4c21d3c1bbe60304b5a37b1d3`.
  - Capability version `initial-capabilities-v1`, with 704 of 32,643 Commander-legal cards supported.
  - The report is byte-identical to the archived report that `inputs.json` pins.
  - Under the old wrapper the same command failed with `ENOBUFS`.
  - `pnpm stop --profile validate` then exited 0.
- **Image IDs (guard 3) and a guard correction.**
  - **The mismatch.** The first run's image IDs differed: `cbb74ae4…` after the bootstrap, `9731f4c9…` after the report. So the report was discarded and rerun. The second run differed too: `53c8b9dc…`, then `a33bc3e0…`.
  - **Not another session.** Docker's image events showed no other build tagging `grimoire-validate:local`. One more cached bootstrap gave yet another ID, `3489d63a…`. Its layers and config were identical, as were the platform manifest `345d051e…` and config `96164dc9…` in every build log.
  - **The cause.** Under Docker's containerd image store, the plain `{{.Id}}` is the manifest list's digest. Each build adds a new provenance attestation, so that digest changes on every build.
  - **The correction.** Guard 3 in this design and in the README now records the platform form of the inspect command, which answers the stable manifest digest. Under it, both runs' bootstrap and report images were `sha256:345d051e7036334aa679d4d7e283558e5ccb89eb82603498499f64107d71f940`, so the second run's report stands.
  - **No owner question.** This is a mechanical fix to the guard's command: the guard still detects another session's build, and nothing in the requirement or the tasks changes.
- **Support still holds (task 5.2).** `extract --variant V2` and `deck-support` over the fresh report, written to a scratch directory, are byte-identical to the committed `staple-support.json` and `deck-support.json`. That covers every field, `coverageSha256` included, because the report itself is unchanged. No support fact moved. `data/` and the report pin are untouched.
- **Validation (task 5.3).**
  - **`pnpm validate`, first run:** the prefix, the `dotnet` lane (7m33s), and the `frontend` lane (4m12s, e2e included) passed. The `stack` lane passed `test:scripts` and the image build. Its compose step failed in 5 s because host port `127.0.0.1:55434` was already in use when `grimoire-validate-db-1` started. The port was free again moments later, and no `grimoire-validate` container of this run was left.
  - **The `stack` lane alone:** `node scripts/stack/stack.mjs validate-lane stack` passed all three steps in 65 s, the clean-volume start, verify, restart gates, and stop included.
  - **`pnpm check:naming`:** no hits.

### Closeout

- **Whole-change review (task 6.1).** One independent review of `e2bd5942..HEAD` covered:
  - conformance with the delta;
  - the archive, which is unchanged;
  - the committed data: no Oracle text, rules text, EDHREC data, or local path;
  - the write set: the 20 files changed in that range are all inside it;
  - the evidence, which it reproduced (`fe3544cc…`, `ee5d5676…`, the report's size and digest, and the checks);
  - the guard correction, which it judged sound, mechanical, and in scope;
  - the docs and the task ticks.

  **Material finding, fixed.** The README's map steps would have led `deck` to refuse: the deck map must hold exactly the unsupported milestone-deck cards that are not staples. Refresh step 4 now removes a deck card that became supported from the deck map and adds one that stopped being supported. Seed Refresh step 6 now moves deck cards in and out of the deck map as the staple list changes. A scratch run confirmed it: a deck-map card was marked supported in `deck-support.json` and removed from the map, and after `pin`, `deck` exits 0.

  **Minor findings, fixed:**
  - the status lines in the proposal and tasks now record approval and apply;
  - the `pin` test asserts that both stale outputs are named;
  - the pin-refusal test asserts that `rank` and `deck` write no output;
  - guard 3 notes that it needs Docker 28 or later;
  - the full `pnpm validate` is rerun: it passed in 546 s, with the prefix, `dotnet` (8m10s), `frontend` (4m28s), and `stack` (2m47s) lanes all green. That run began before the last README and test edits, so `node --test scripts/rules-coverage/staple-coverage.test.mjs` (14 of 14), `pnpm check:docs`, and `pnpm check:naming` were rerun after them and passed.

  **Rereview of the fix.** One more material finding: Seed Refresh ran `deck-support` after the maps and never applied support changes, so the maps would be edited against stale support. Fixed:
  - the README and Decision 9 now run `extract` and `deck-support` before the maps;
  - the maps step moves deck cards across the staple cut and then applies support changes as in refresh step 4.

  Minor findings, also fixed:
  - a deck card leaving the staple list is added *and mapped*;
  - refresh step 4 covers a staple that stopped being supported;
  - the refusal assertions also match the message;
  - the write-set wording is corrected.

  **Second rereview: no material findings remain.** The reviewer ran Seed Refresh literally on scratch copies, against a rewritten seed and a synthetic report, in three cases: no change, deck cards crossing the staple cut, and support changes in both directions. Every step exited 0. One minor wording fix, about the step 5 note, was applied.

  Accepted as by design: `check` cannot notice a capability that was implemented but left `present: false`. That duty rests on the README procedure and on review, and task 6.5 hands it to entry 4.

### Per-Change Evidence (Task 6.2)

1. **Estimated:** 5 structural points, outside D2 (roadmap entry 1).
2. **Actual effort:** 5 points in hindsight. The tool changes, the streaming fix, and the docs matched the estimate. The guard-3 correction and two README procedure fixes added little. Commits: four slices (`07943568`, `d79cb2a2`, `e45421d1`, `285d94b4`), the closeout, and the archive.
3. **Capabilities:** none added, split, merged, or found unneeded. The taxonomy is unchanged.
4. **Corrections to D5 or the deck map:** none. The maps are byte-identical to the archive.
5. **Unlocks:** none, as predicted. 46 staples are supported and 36 more are capability-ready but unsupported (82 in all), unchanged. No milestone deck is playable: their absent closures hold 68, 67, 58, and 53 capabilities. The fresh catalog report is byte-identical to the pinned one, at 704 of 32,643 Commander-legal cards.
6. **Performance:** no effect. No rules library or server code changed, and the explicit performance command was not run.
7. **Productions and templates:** none. No card moved to Covered or Verified, and the trees and tiers are unchanged.
8. **Walk, AI policy, and fingerprint effects:** none.
