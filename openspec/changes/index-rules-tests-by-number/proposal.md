## Why

The rules library's behavior tests are named after rules, but nothing links a test to a Comprehensive Rules number. At `e39c6135`, 6 of the 72 test files cite a rule number at all, and only in comments or strings. The capability taxonomy gives every capability its rule anchors, yet no check says which anchors any test exercises, and no check confirms that an anchor or a test's rule number exists in the current edition of the rules. The analysis that chose the engine's direction corrected four anchors only by reading the rules web page, a read that Wizards' terms bar agents from repeating.

The archived roadmap of `analyze-rules-engine-architecture` (target architecture, area 13, entry 2) places this change before the first capability entry. From entry 6 on, 31 capability changes each tag their own tests as they write them and check their new anchors once, instead of a later pass re-reading every behavior test. Entry 3 (`compile-cards-from-oracle-text`) also needs rule-indexed engine template tests, which this change makes possible.

**Status: planned 2026-11-27 on branch `claude/nifty-easley-6eb741`; plan review rounds are recorded in design Plan Review Evidence. Apply waits on the owner's approval (task 1.4) and on entry 1, `promote-rules-coverage-tracking`, being archived.**

## What Changes

- **Rule attribute.** A test-only `[Rule("704.5g")]` attribute declares the rules a test checks, by number only. It exposes the number and each ancestor (704.5g, 704.5, 704) as the xUnit trait `Rule`, so one filter selects every test under a rule. A `[LibraryContract]` marker classifies a test that checks a library contract (hashing, replay, views, trusted input, test support) rather than a game rule.
- **Every engine behavior test is classified.** Each of the 275 test methods in namespace `Grimoire.GameRules.Tests.Engine` at `e39c6135` carries either one or more rule numbers or the library-contract marker, never both. A default-run test fails on an unclassified or doubly classified test, or a malformed number.
- **Anchor coverage gate.** A default-run test reads every capability's `rules` anchors and `present` flag from the committed capability taxonomy that entry 1 maintains. It fails when an anchor of a present capability has no test declaring it or a rule beneath it, and reports the uncovered anchors of absent capabilities.
- **Explicit local anchor check.** An explicit test, skipped by the default run, `pnpm validate`, and CI, like the performance budgets, reads an owner-supplied Comprehensive Rules text file under the ignored `.tmp/catalog-imports/` directory. It parses the file with `RulesetStructureParser`, fails on any taxonomy anchor or test rule number the edition lacks, and reports the file's SHA-256 and the owner-given edition date. With no file it reports itself skipped. The owner supplies the file before tagging starts, and, if the owner approves, agents may read lines of it to choose numbers (design Decision 5).
- **Edition diff.** Given a second local edition, the same check reports each anchored number whose own line, or any line beneath it, changed, and any number added or removed, by comparing per-entry digests.
- **No rules text anywhere.** The check prints numbers, statuses, counts, and digests only. No rules text, heading, or derived structure is committed, and no agent or test fetches a rules source.

Left to later changes: rule anchors declared on effect handlers (entry 5, `route-effects-through-handlers`), a CI run of the anchor check (needs a new decision record), and any syntax tree of the rules' sentences (area 13 recommends none).

## Capabilities

### New Capabilities

<!-- None. Rule-indexed tests are part of the existing rules capability. -->

### Modified Capabilities

- `mtg-rules-capabilities`: adds "Rule-Indexed Behavior Tests And Local Rules Anchor Check". "Behavioral Test Specification" is not modified (design Decision 9).

## Impact

- **Tests:** `tests/Grimoire.GameRules.Tests` only. A new `RuleIndex/` folder holds the two attributes, the rule-number helper, the default-run index and coverage tests, the explicit local check, and the check's synthetic-fixture tests. Every test method under `Engine/` gains one attribute line per declared rule, or one marker line. The project file gains one global `using`.
- **Library, server, frontend, data, stack, OpenAPI, CI workflow:** unchanged. The engine version, the 24 walks, the AI policy version, fingerprints, and the public surface stay as they are.
- **Tracking data:** read only, from the taxonomy entry 1 commits under `scripts/rules-coverage/data/`. It is edited only if a present capability's anchor proves wrong (design Decision 5), and then under entry 1's tracking requirement.
- **Documentation:** the "Rules Library Tests" section of `docs/development/development.md` and a rules-file procedure section in `scripts/rules-coverage/README.md`.
- **Other changes:** entry 1 must be archived first. Entry 3 may use the `[Rule]` attribute. `surface-card-interactions` (entry 4) edits the same test files, so the two apply one at a time (design Decision 11).
