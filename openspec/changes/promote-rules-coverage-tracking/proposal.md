## Why

The archived `analyze-rules-engine-architecture` change ranked the capabilities the rules engine needs by how many Commander staples and milestone-deck cards each unlocks. Its coverage tool and inputs now sit in that change's archive, which no one may edit. The roadmap it produced may run for 37 changes, and each one must re-measure progress with that tool. Decision record 0005 and the archived design's Decision 17 therefore make this the first follow-up: give the tool a maintained home, and make rerunning it a main-spec rule rather than a habit.

One defect blocks that loop today. `pnpm playtest:coverage --commander-catalog --json <path>` fails with `ENOBUFS`, because the stack wrapper buffers a one-shot container's standard output at 64 MiB and the catalog report is about 97 MB. "Capability Coverage Commands" says the wrapper writes the report to the host path, so the wrapper does not conform. Without a fix, every capability change would need a scratch runner to get the report its tracking needs.

**Status: drafted 2026-11-27 on branch `claude/busy-matsumoto-41cc8d`, from the integration branch at `e39c6135`. Roadmap entry 1 of milestone M0. Plan review is recorded in the design. The owner approved it on 2026-11-30 (task 1.4), and it was applied the same day (design Implementation Evidence).**

## What Changes

- Copy the coverage tool and its pinned inputs and outputs out of the archive into `scripts/rules-coverage/`: the tool, the capability taxonomy, the staple and deck capability maps, the milestone decks, both support extracts, `inputs.json`, and the two outputs. The archived copies stay as they are and are never edited again.
- Keep the tool's ranking and deck logic unchanged, and prove it. Two runs of `rank` and `deck` at the new home must give the archived output digests (`fe3544cc…` and `ee5d5676…`).
- Make the tool maintainable:
  - every path defaults to the maintained location;
  - a `check` mode regenerates both outputs in memory and compares them byte for byte with the committed files, and needs no stack;
  - a seed or seed-manifest digest that differs from its pin fails with a distinct `seed-mismatch` error and exit code 3;
  - a `deck-support` mode rebuilds the deck support extract from the committed milestone decks and a fresh coverage report, without the ignored MTGJSON files;
  - a `deck-reseed` mode re-resolves the committed milestone decks against a refreshed catalog seed, also without MTGJSON;
  - a `pin` mode rewrites the digests in `inputs.json` from the files on disk.
- Add tests for the tool, run by `pnpm test:scripts`. That puts the byte-identical check into `pnpm validate` and CI without a new CI step.
- Add `pnpm rules-coverage` (the tool) and `pnpm check:rules-coverage` (its `check` mode).
- List `scripts/rules-coverage/**` under the naming checker's `rulesPaths`.
- Fix the 64 MiB buffer: with `--json`, the stack wrapper streams the container's standard output into the temporary report file instead of holding it in memory. Exit codes, messages, and the write-then-rename behavior stay as they are.
- Add the main-spec requirement "Maintained Staple And Milestone Deck Coverage Tracking" in `mtg-rules-capabilities`. Any change that changes capabilities or card support, or refreshes the catalog seed, updates the inputs, regenerates the extracts and outputs, and commits them together. Progress is read from those outputs, never from a hand-kept list.
- Add a scenario to "Capability Coverage Commands" so that a report larger than any capture buffer is written whole.

This change changes no card's support and no rules behavior. The committed support extracts stay the archived bytes, and a fresh catalog report confirms that their support facts still hold.

## Capabilities

### New Capabilities

<!-- None. Coverage tracking belongs to the existing rules capability. -->

### Modified Capabilities

- `mtg-rules-capabilities`: adds "Maintained Staple And Milestone Deck Coverage Tracking" and modifies "Capability Coverage Commands" (a report of any size is written to the host path whole).

## Impact

- **New files:** `scripts/rules-coverage/` with the tool, its tests and small synthetic fixtures, a README, and `data/` with the nine promoted JSON files.
- **Edited files:** `scripts/stack/stack.mjs` and `scripts/stack/stack.test.mjs` (streamed JSON report), `scripts/naming/terms.json` (`rulesPaths`), `package.json` (two scripts, plus the test in `test:scripts`), `docs/development/development.md` (commands, tools, and the seed-refresh rule), and `docs/operations/operations.md` (Playtest Coverage).
- **Unchanged:** the rules library, the server, the frontend, the database, the Compose topology, CI workflow files, the engine version, the AI policy version, walks, and fingerprints. The archived analysis is not touched.
- **Data:** the committed JSON holds Oracle IDs, card names, seed ranks, capability IDs with their own one-line definitions, rule numbers, mapping notes, and digests. It contains no Oracle text and no Comprehensive Rules text (decision record 0002), and no EDHREC data (archived design Decision 5).
- **Active change bound by the new requirement:** `surface-card-interactions` (entry 4) lands `cap.closed-events-with-causes`. When it is rebased, it gains tasks to mark that capability present and regenerate the tracking (design Decision 8). This change does not edit it.
- **Roadmap:** entry 1 of 37, estimated at 5 structural points outside D2. It carries no checkpoint. Entries 2 and 3 depend on it: entry 2 adds its owner-run rules-file procedure to this change's README, and entry 3 adds parse outcomes to the tracked measures.
