**Status 2026-11-30: plan reviewed and approved by the owner (task 1.4). Ready to apply.**
- The work paused on 2026-11-27 and resumed today.
- Plan review ran three rounds (design Plan Review Evidence): two material and six minor findings in round 1, one material and four minor in round 2, and a round-3 closeout with no material findings. Every finding was accepted and fixed.
- Tasks 1.1 to 1.3 are done.
- **Apply:** started 2026-11-30. Done: slices A to D, the closeout review, and the archive with spec sync. The note for `surface-card-interactions` was handed to the orchestrator (task 6.5).

Status: drafted 2026-11-27 on branch `claude/busy-matsumoto-41cc8d`. Plan review is recorded in design Plan Review Evidence. The owner approved it on 2026-11-30, and apply ran the same day. One contributor works at a time, and the orchestrator commits (design Decision 10).

The write set is:
- `scripts/rules-coverage/**`;
- `scripts/stack/stack.mjs` and `scripts/stack/stack.test.mjs`;
- `scripts/naming/terms.json` and `package.json`;
- `docs/development/development.md` and `docs/operations/operations.md`;
- this change's directory.

The archive also writes `openspec/specs/mtg-rules-capabilities/spec.md`. The archived `analyze-rules-engine-architecture` change is read only.

## 1. Plan Approval (Orchestrator)

- [x] 1.1 Run `pnpm exec openspec validate promote-rules-coverage-tracking --strict`, `pnpm run check:openspec`, `pnpm check:naming`, and `pnpm run check:docs`
- [x] 1.2 Confirm that the base holds the archived analysis at `openspec/changes/archive/2026-11-27-analyze-rules-engine-architecture/`, and that `git log 3909d30e..HEAD` touches nothing under `src/backend/Grimoire.GameRules`, `tests/Grimoire.GameRules.Tests`, `src/catalog-seed`, or the Playtesting feature. If something does, record it in design Context and re-check design Decision 7
- [x] 1.3 Run independent plan review of the proposal, delta, design, and this ledger against the archived roadmap (area 15, Entry Notes 1, Effects Table), archived design Decision 17, decision record 0005, the tool, `scripts/stack/stack.mjs`, and the `mtg-rules-capabilities` and `openspec-change-governance` main specs. Fix and rereview material findings until none remain, and record each round, including the closeout, in design Plan Review Evidence
- [x] 1.4 Get the Repository Owner's approval of the plan, and commit it signed

## 2. Slice A: Promote The Tool And Data Unchanged

- [x] 2.1 Copy `analysis/tools/staple-coverage.mjs` to `scripts/rules-coverage/staple-coverage.mjs`, and the eight data files plus `inputs.json` to `scripts/rules-coverage/data/` (design Decision 1). Check each copy's SHA-256 against the archived file, and the six pinned inputs against `inputs.json` `digests`
- [x] 2.2 Edit `data/inputs.json` `coverageReport.path` to the `.tmp/rules-coverage/` note, and confirm the file is still in `stableStringify` form
- [x] 2.3 Add `scripts/rules-coverage/**` to `scripts/naming/terms.json` `rulesPaths.paths`, and run `pnpm check:naming`
- [x] 2.4 Run `rank` and `deck` from the new home with explicit arguments, twice each, into a scratch directory. Record in design Implementation Evidence that the outputs are `fe3544cc…` and `ee5d5676…` both times
- [x] 2.5 Confirm `git status` shows no change under the archive, then commit slice A

## 3. Slice B: Maintain The Tool

- [x] 3.1 Add default paths resolved from the repository root and the `--data` directory (design Decision 3.1), keeping explicit arguments working
- [x] 3.2 Split `rank` and `deck` into pure parts and writers, so that `deck`'s pure part returns both outputs from one seed pass. Add the `check` mode (Decision 3.2)
- [x] 3.3 Add the `SeedMismatch` error, the top-level handler, and exit codes 3, 1, and 2. Reword the `analysis/inputs.json` messages (Decision 3.3)
- [x] 3.4 Add the `deck-support` mode, with one support-entry function shared with `deck-extract` (Decision 3.4)
- [x] 3.5 Add the `deck-reseed` mode (Decision 3.5) and the `pin` mode (Decision 3.6). Update the header comment and usage (Decision 3.7)
- [x] 3.6 Write `scripts/rules-coverage/staple-coverage.test.mjs` with every test in design Decision 5, including the synthetic-seed helper
- [x] 3.7 Add `rules-coverage` and `check:rules-coverage` to `package.json`, and append the test file to `test:scripts` (Decision 4)
- [x] 3.8 Write `scripts/rules-coverage/README.md` (Decision 9). Update `docs/development/development.md` (Decision 9). Run `pnpm test:scripts`, `pnpm check:rules-coverage`, `pnpm check:docs`, and `pnpm check:naming`, and record the results and the check's run time in design Implementation Evidence
- [x] 3.9 Independent implementation review of slice B. The reviewer diffs the tool against the archived copy and confirms that only argument handling, errors, output plumbing, and the three new modes changed (Decision 3). Fix and rereview until no material findings remain, then commit

## 4. Slice C: Stream The JSON Report

- [x] 4.1 Add the exported `runToJsonReport` helper, and make `oneShot` call it with the same Compose arguments, including `-T`. Replace `writeJsonReport` with `finishJsonReport`, keeping the messages and exit codes. Route directory and open failures to the same message. Pass the profile environment that `compose()` builds (design Decision 6)
- [x] 4.2 Rewrite the `writeJsonReport` tests for `finishJsonReport`. Add the 80 MiB real-child test and the unwritable-target test, and update the `oneShot` source-order test, including its `-T` assertion
- [x] 4.3 Update `docs/operations/operations.md` "Playtest Coverage" (Decision 9)
- [x] 4.4 Run `pnpm test:scripts` and record the result, then do an independent implementation review of slice C. Fix and rereview until no material findings remain, then commit

## 5. Slice D: Live Evidence

- [x] 5.1 In the disposable `grimoire-validate` project only, under the guards in design Decision 7, generate `.tmp/rules-coverage/commander-catalog-coverage.json` with `pnpm playtest:coverage --profile validate --commander-catalog --json`. Record the exit code, size, SHA-256, both image IDs, and the stop. Never use `grimoire-app`
- [x] 5.2 Run `extract --variant V2` and `deck-support` over that report into a scratch directory. Record that each extract equals the committed one in every field except `coverageSha256`. If any support fact differs, stop and ask the owner
- [x] 5.3 Run `pnpm validate`, then `pnpm check:naming`, and record both results

## 6. Closeout

- [x] 6.1 Independent implementation and evidence review of the whole change against the delta, including that the archive is unchanged and that the committed data holds no Oracle text, rules text, EDHREC data, or local path. Fix and rereview until no material findings remain
- [x] 6.2 Record the per-change evidence of the archived roadmap's area 15 in design Implementation Evidence:
  - the estimated points (5);
  - the actual effort, in points in hindsight, and the commit count;
  - capabilities added, split, merged, or found unneeded;
  - corrections to D5 or the deck map;
  - staples and milestone decks unlocked, predicted against actual;
  - the performance effect;
  - productions and templates;
  - walk, AI policy, and fingerprint effects
- [x] 6.3 Archive with normal spec sync (`pnpm exec openspec archive promote-rules-coverage-tracking`). Run `pnpm run check:openspec` and confirm that the synced main spec holds the added requirement and the modified "Capability Coverage Commands"
- [x] 6.4 Commit the archive move and the main-spec mutation together, signed
- [x] 6.5 Hand the orchestrator the note for `surface-card-interactions` (design Decision 8): its rebase adds the tracking tasks, and this change edits none of its files
