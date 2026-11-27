## TL;DR

Index the rules library's tests by Comprehensive Rules number, and check the numbers against an edition the owner keeps locally. A test-only `[Rule]` attribute declares numbers and exposes each with its ancestors as the xUnit trait `Rule`. Every test under `Engine/` declares rules or a `[LibraryContract]` marker. A default-run test fails when a present capability's taxonomy anchor has no test and reports the absent capabilities' uncovered anchors. An explicit test, like the performance budgets, checks every anchor and declared number against an owner-downloaded rules file under the ignored `.tmp/catalog-imports/`, and diffs two editions by digest. Tests only: no library, engine-version, walk, or public-surface change, and no rules text committed or printed. Estimated 3 structural points (roadmap entry 2, outside D2); it runs after entry 1 and before entry 3, and carries no checkpoint.

## Context

**Roadmap.** This is entry 2 of milestone M0 in the archived roadmap ([target architecture](../archive/2026-11-27-analyze-rules-engine-architecture/analysis/target-architecture.md), Roadmap Table, Effects Table, Entry Notes 2, area 13). Its prerequisite is entry 1, `promote-rules-coverage-tracking`, which moves the capability taxonomy (D2) to `scripts/rules-coverage/data/`. Entry 3, `compile-cards-from-oracle-text`, depends on both. The Effects Table gives entry 2 no engine, walk, AI, fingerprint, or performance effect. Decision record [0005](../../../docs/decisions/0005-rules-engine-architecture-direction.md) requires rule-indexed engine tests as part of support. Decision record [0002](../../../docs/decisions/0002-rules-provenance-without-verbatim-text.md) limits any local rules reference to numbers, structure, and digests.

**The tests at `e39c6135`.** `tests/Grimoire.GameRules.Tests` has 72 C# files and 468 `[Fact]` and `[Theory]` methods on xUnit v3 3.2.2 under the Microsoft Testing Platform. The namespace `Grimoire.GameRules.Tests.Engine` and its four child namespaces hold 275 of them: `Foundation` 42, `Mana` 85, `Resolution` 90, and `Turn` 58. Tests are named after behavior. Six files cite a rule number, all in comments (for example `StateBasedActionTests` cites 800.4a). No test carries a trait. The three performance budgets are `[Fact(Explicit = true)]` in `Performance/PerformanceBudgetTests.cs`, run by the command in `docs/development/development.md`, "Rules Library Tests". `Architecture/RepositoryPaths.cs` finds the repository root from the test binary.

**The anchors.** The archived D2 has 125 capabilities, each with a `rules` array, a `present` flag, and an `id`. At the archive it holds 176 distinct anchors. The 19 present capabilities hold 25: 106, 117, 120, 121, 202, 303.4, 305, 401, 405, 601, 601.2f, 602, 603.6a, 605, 608, 614.1c, 701, 702.3, 702.9, 702.12, 702.17, 702.20, 704, 903.8, and 903.9a. Every anchor matches the format `^[1-9][0-9]{2}(\.[1-9][0-9]*[a-z]?)?$`.

**The parser.** `RulesetStructureParser` (`src/backend/Grimoire.GameRules/Provenance/RulesetStructureParser.cs`, version `structural-v1`) is public and pure. It returns, per numbered line, the number, parent number, depth, order index, a title for all-digit numbers only, and the SHA-256 of the trimmed line. It keeps duplicates: an edition's contents list repeats the top-level numbers, and nothing dedupes them. `.tmp/` is ignored by `.gitignore`, and `.tmp/catalog-imports/` is the import directory that `pnpm rules:ingest --file` reads.

**The owner's words.** On 2026-11-27 the owner wrote: "The rules should be downloaded locally IMO so that they can be referenced with ease" (archived design, Resolved Questions). Wizards' General Terms bar agents and scripts from reading its sites, so the download is the owner's, by hand, in a browser.

## Goals / Non-Goals

**Goals:**
- Every engine behavior test declares the rules it checks, or says it checks a library contract.
- One filter command lists the tests under any rule number.
- A default-run gate keeps every present capability's anchors covered by tests, so each later capability change tags its tests as it lands.
- An explicit check proves every anchor and declared number exists in the owner's current edition, and lists the anchors an edition change touched.
- The anchor check's result on an owner-supplied edition, its file digest, and the uncovered anchor list are this change's evidence (Entry Notes 2).

**Non-Goals:**
- Rule anchors on effect handlers. Handlers arrive with entry 5, which declares them.
- Running the anchor check in CI. A committed number-only manifest of an edition needs a new decision record (area 13).
- A syntax tree of rule sentences, cross-reference edges, or any stored derivative of rules text (area 13 recommends none).
- Tagging tests outside `Engine/`. They may declare rules, and entry 3's template tests will, but none is required here.
- Correcting D2 anchors in bulk. A wrong anchor is recorded for entry 3's checkpoint, unless it blocks the gate (Decision 5).
- Any library, server, frontend, data, stack, or workflow change.

## Decisions

### Decision 1: Scope Is Tests And Two Documents

The change adds files under `tests/Grimoire.GameRules.Tests/RuleIndex/`, adds one attribute line to each test method under `tests/Grimoire.GameRules.Tests/Engine/`, adds `<Using Include="Grimoire.GameRules.Tests.RuleIndex" />` to the test project file, and edits two documents (Decision 12). It writes no rules text: rule numbers only, which decision record 0002 and the analysis's citation rule allow.

### Decision 2: The `Rule` Attribute And The `LibraryContract` Marker

- **`RuleAttribute`** (`RuleIndex/RuleAttribute.cs`): `sealed`, `[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]`, constructor `RuleAttribute(string number)`, property `Number`. It implements `Xunit.v3.ITraitAttribute`. `GetTraits()` returns one `("Rule", value)` pair for the number and each ancestor, most specific first, without duplicates: `704.5g` gives `704.5g`, `704.5`, `704`. An invalid number makes `GetTraits()` throw `ArgumentException`, and the index test (Decision 4) names it.
- **`LibraryContractAttribute`** (`RuleIndex/LibraryContractAttribute.cs`): `sealed`, method-only, not multiple, no arguments. It implements `ITraitAttribute` and returns `("Rule", "none")`, so every engine test has a `Rule` trait and `--filter-trait "Rule=none"` lists the contract tests.
- **Method-only.** A class-level attribute would hide which test checks what. Each test states its own rules.
- **Why an attribute, not `[Trait("Rule", …)]`.** The attribute validates the form in one place, emits the ancestors that make filtering hierarchical, and gives the index test a typed thing to reflect over. A plain `[Trait]` with key `Rule` is refused by the index test, so the two forms never mix.

### Decision 3: Rule Numbers

`RuleIndex/RuleNumbers.cs` is a static helper used by the attributes, the index test, and the local check:
- `IsValid(string)`: ordinal match of `^[1-9][0-9]{2}(\.[1-9][0-9]*[a-z]?)?$`. A bare section digit (1 to 9) and anything else is refused.
- `SelfAndAncestors(string)`: strip a trailing letter, then strip the last `.n` segment, the same hierarchy `RulesetStructureParser.ParentNumber` uses (100.1a to 100.1 to 100).
- `Covers(string anchor, string number)`: true when `anchor` is in `SelfAndAncestors(number)`.

### Decision 4: The Index Test

`RuleIndex/RuleIndexTests.cs` runs in the default run and the gate. It reflects over the test assembly's public methods carrying an `IFactAttribute` (facts and theories), in ordinal order of full name:
- every method declaring `RuleAttribute` has only valid numbers, and no method declares the same number twice;
- every method in or beneath namespace `Grimoire.GameRules.Tests.Engine` carries one or more `RuleAttribute`s or one `LibraryContractAttribute`, and never both;
- no method anywhere carries an xUnit `TraitAttribute` whose name is `Rule`;
- `LibraryContractAttribute` appears only on methods in or beneath `Grimoire.GameRules.Tests.Engine`;
- it writes the counts of rule-tagged and contract tests and the number of distinct declared numbers to the test output.

Each failure lists every offending method by full name, not only the first. The checks are functions over a list of methods and a scope namespace, so a probe test can prove each one fires: it passes the methods of an internal static probe class (methods with no fact attribute, so xUnit never runs them, carrying the faulty attributes) and the probe class's own namespace as the scope. The assembly-wide test passes the real test methods and `Grimoire.GameRules.Tests.Engine`.

### Decision 5: The Anchor Coverage Gate And Tagging Method

**The gate.** `RuleIndex/AnchorCoverageTests.cs`, default run:
- reads the committed taxonomy from the path entry 1's synced "Maintained Staple And Milestone Deck Coverage Tracking" requirement names, planned as `scripts/rules-coverage/data/capability-taxonomy.json`, through `RepositoryPaths.Root`. A missing or unreadable file fails the test; it never skips, because entry 1 is a prerequisite;
- parses it with `System.Text.Json` into `id`, `rules`, and `present`, refusing a capability that lacks any of them;
- collects every declared number from Decision 4's reflection;
- fails, naming each `anchor (capability id)`, when an anchor of a present capability is covered by no declared number;
- writes every uncovered anchor of an absent capability to the test output as `uncovered <anchor> <capability id> absent`, ordinal by anchor then id, and passes. An anchor shared by a present and an absent capability is gated.

**Why gate only present capabilities.** Absent capabilities have no behavior to test. Gating present ones turns the taxonomy's `present` flag into a promise: each capability change that marks a capability present, under entry 1's tracking requirement, must tag tests for its anchors in the same change. That is the saving area 13 claims.

**How numbers are chosen.** The implementer tags each engine test with the most specific rule numbers whose behavior the test asserts, as the test's name and assertions show it. A rule number already in a test's comment is kept and also declared. A test that checks the library's own contract (canonical hashing and encoding, replay mechanics, viewer projection mechanics, trusted-input validation, memoization, the seeded walker, or code-set naming) gets `[LibraryContract]`. A test that asserts a game rule as well as a contract gets the rule.

**Reading the local edition (owner confirmation at task 1.4).** The implementer and the tagging reviewer may read the owner's local rules file to choose and confirm numbers, as the owner's words above intend. Nothing from it leaves the machine except rule numbers: no rules text in the repository, commits, review notes, evidence, or messages. No agent fetches the file or any rules page. If the owner declines this at task 1.4, the implementer tags from the tests alone, the explicit check still proves every number exists, and the tagging review becomes an owner spot-check of the same sample (Decision 14).

**A present anchor no test can honestly carry.** If the tagging finds that a present capability's anchor names the wrong rule, so no test can declare it truthfully, the implementer stops and asks the owner. On approval, the correction goes through entry 1's tracking requirement in this change: the taxonomy edit, a `rank` and `deck` rerun twice with byte-identical output, and inputs, pins, and outputs committed together. That widens the write set by `scripts/rules-coverage/data/**` for that one edit. Any other wrong anchor is recorded in Implementation Evidence item 3 for entry 3's checkpoint, which folds in mapping corrections.

**A present anchor with no test.** If a present capability's behavior has no test at all, the implementer adds one behavior test for it, named after the behavior, before tagging.

### Decision 6: The Explicit Local Anchor Check

`RuleIndex/LocalRulesAnchorCheckTests.cs` holds two `[Fact(Explicit = true)]` tests. The pure logic lives in `RuleIndex/LocalRulesAnchorCheck.cs` so that default-run tests can prove it on synthetic text (Decision 8).

**Inputs, from environment variables:**
- `GRIMOIRE_RULES_FILE`: path of the current edition, relative to the repository root or absolute;
- `GRIMOIRE_RULES_EDITION`: the edition date the owner gives, `yyyy-MM-dd`;
- `GRIMOIRE_RULES_PREVIOUS_FILE` and `GRIMOIRE_RULES_PREVIOUS_EDITION`: the same for an older edition, used only by the diff.

**Path rule.** A path is resolved with `Path.GetFullPath` against the repository root and must lie strictly inside `<root>/.tmp/catalog-imports/`, be an existing regular file that is not a link, and be at most 10 MiB (the `rules-ingest` limit). Otherwise the test fails before reading the file. `.tmp/` is ignored, so the file cannot be committed by accident, and the same file can feed `pnpm rules:ingest --file`.

**Skip rule.** With `GRIMOIRE_RULES_FILE` unset or empty, each test calls `Assert.Skip` with a message naming the variable, so it reports skipped. With the file set and its edition date missing or malformed, the test fails. The diff test also skips when either previous variable is unset.

**The existence check** (`EveryAnchorAndDeclaredRuleExistsInTheLocalEdition`):
1. reads the file with `File.ReadAllText` (UTF-8, byte order mark honored) and its bytes' SHA-256;
2. parses it with `RulesetStructureParser.TryParse`, failing when it returns no entries;
3. takes the set of numbers in the edition (duplicates collapse);
4. takes every taxonomy anchor and every declared test number;
5. writes the file's SHA-256, the edition date, `RulesetStructureParser.Version`, the entry count, and the distinct-number count;
6. fails naming each missing number, ordinal, with its source (`taxonomy <capability id>` or `test <method full name>`).

**What it never does.** It never prints a `Title`, a line, or any other text from the file. It prints numbers, statuses, counts, dates, and hex digests only. It never fetches a source.

### Decision 7: The Edition Diff

`ChangedAnchorsBetweenTwoLocalEditions` reads both files under the same rules and parses both. For each number, its **line digest** is the ordinal join of its entries' digests in order index order, which handles the contents list's repeats. Its **subtree** is every entry whose number has it as an ancestor (Decision 3), excluding itself. For each taxonomy anchor and declared number it reports one status:
- `same`;
- `line-changed`: its line digest differs;
- `subtree-changed <n>`: its own line is the same and `n` entries beneath it were added, removed, or changed;
- `line-and-subtree-changed <n>`;
- `added` or `removed`: present in only one edition.

It writes both files' SHA-256 and edition dates, then the non-`same` statuses ordinal by number, then the count of `same`. It fails only when a number is `removed`, because the existence check would fail on the current edition too. Changed numbers are reported, not failed: the owner re-reads the capabilities and tests that cite them, at the checkpoint.

### Decision 8: Testing The Check Without A Rules File

`RuleIndex/LocalRulesAnchorCheckLogicTests.cs`, default run, drives `LocalRulesAnchorCheck` with synthetic rules text like `RulesetStructureParserTests`' fixture, never real rules text: missing numbers and their sources, duplicate numbers from a contents list, every diff status, path refusals (outside the directory, a link, a directory, a missing file, an oversize file), edition-date validation, and output that holds no fixture body text. `RuleNumbersTests.cs` covers the format, ancestors, and coverage relation, and the trait values of both attributes.

### Decision 9: A New Requirement, Not A Modified One

The roadmap proposed modifying "Behavioral Test Specification". This change adds "Rule-Indexed Behavior Tests And Local Rules Anchor Check" instead. Entry 3's plan, drafted in parallel, modifies "Behavioral Test Specification" for goldens and template tests. A MODIFIED block replaces the whole requirement at sync, so whichever of the two archived second would silently drop the other's text. A separate requirement leaves the existing one as it is and makes the two deltas independent. The roadmap says its requirement names are proposals, so this is within its terms.

### Decision 10: Versions And Effects

No library file changes, so the engine version, capability bundle version, hash format, `PublicSurface.txt`, the 24 walks, the AI policy version, and fingerprints stay as they are. The default run gains a reflection pass and one JSON read, well under a second. Performance budgets are unaffected; Implementation Evidence item 6 records "not run, no library change" unless the reviewer asks for a run.

### Decision 11: Sequencing, Ownership, And Write Set

- **Order.** Apply starts after entry 1 is archived and merged, so the taxonomy path and requirement exist, and finishes before entry 3 applies. Task 2.1 confirms entry 1's synced path and fields, and the plan follows them if they differ.
- **Entry 4.** The roadmap allows entry 2 beside `surface-card-interactions` with explicit file ownership. Both edit the engine behavior tests, so this plan does not run them at once. If the orchestrator later decides otherwise, entry 2 owns only the attribute lines it adds and the `RuleIndex/` folder, and whichever lands second rebases.
- **One contributor.** The work is one writer's: the tagging is the bulk and touches every engine test file. Reviews run as subagents.
- **Write set:** `tests/Grimoire.GameRules.Tests/RuleIndex/**`, `tests/Grimoire.GameRules.Tests/Engine/**` (attribute lines, and any behavior test Decision 5 adds), `tests/Grimoire.GameRules.Tests/Grimoire.GameRules.Tests.csproj`, `docs/development/development.md`, `scripts/rules-coverage/README.md`, and this change's directory. `scripts/rules-coverage/data/**` only under Decision 5's approved correction. The archive writes `openspec/specs/mtg-rules-capabilities/spec.md`.

### Decision 12: Documentation

- `docs/development/development.md`, "Rules Library Tests": one paragraph on the rule index (`[Rule]`, `[LibraryContract]`, the gate) with the filter command `dotnet test --project tests/Grimoire.GameRules.Tests -c Release --filter-trait "Rule=704"`, and the explicit anchor check command, pointing to the procedure in `scripts/rules-coverage/README.md`.
- `scripts/rules-coverage/README.md`, a new section "Local Rules Reference": the owner downloads the Comprehensive Rules text in a browser and saves it under `.tmp/catalog-imports/`; agents never fetch it; then the command `GRIMOIRE_RULES_FILE=.tmp/catalog-imports/<file> GRIMOIRE_RULES_EDITION=<yyyy-mm-dd> dotnet test --project tests/Grimoire.GameRules.Tests -c Release --explicit only --show-live-output on --output detailed --filter-namespace '*RuleIndex*'`, the previous-edition variables for the diff, what it prints, and when to run it (each checkpoint and each change that adds anchors).
- `README.md` and `docs/architecture.md` are unchanged: no API, auth, or architecture behavior changes.
- Task 5.3 confirms `--filter-trait` and `--filter-namespace` work on the pinned runner and records the exact commands; if a flag differs, the documents use the one that works.

### Decision 13: Validation

- `dotnet test --project tests/Grimoire.GameRules.Tests -c Release` passes, with the index and gate output recorded.
- The explicit check passes on the owner's current edition, and reports skipped with no file.
- The filter command selects the expected tests for one number with children (for example 704).
- `pnpm validate`, `pnpm check:naming`, `pnpm run check:docs`, `pnpm run check:openspec`, and `pnpm exec openspec validate index-rules-tests-by-number --strict` pass before archive.

### Decision 14: Reviews

- **Plan review** before apply (task 1.2), repeated after material fixes until none remain.
- **Implementation review**, three lanes, each fixed and rereviewed to closure:
  - **R1 code and tests** (task 6.2): the `RuleIndex/` code and tests against Decisions 2 to 8 and the requirement, including that each probe fires.
  - **R2 tagging accuracy** (task 6.3): every `[LibraryContract]` test, all of them, checked as truly not a game-rule test; and a sample of 30 rule-tagged tests, the 30 whose SHA-256 of full method name sorts first, each checked against the local edition for whether its numbers state the behavior it asserts. More than 3 disagreements send the tagging back for those test classes and a new sample. With the owner's decline under Decision 5, the owner reviews the same sample.
  - **R3 rules text and terms** (task 6.4): the whole diff against decision record 0002 and Decision 6, confirming no rules text, heading, or derived structure is committed or printed, and that no command fetches a source.

### Decision 15: Evidence And Checkpoint

Implementation Evidence records the eight items of area 15. This entry carries no checkpoint: entry 3 carries the first, after entries 1 and 2 (Common Rules, Checkpoints). Its item 2, actual effort, is the input that checkpoint needs for structural entries.

## Risks / Trade-offs

- **Wrong but existing numbers.** The existence check cannot see a test tagged 704.5f that checks 704.5g. Lane R2's sample and the rule that each later change tags its own tests limit it. A wrong tag misleads; it never changes support or behavior.
- **`[LibraryContract]` as an escape hatch.** R2 checks every one of them.
- **Broad anchors.** D2 anchors such as 701 and 702 are covered by any test beneath them, so the gate is only as sharp as D2's anchors. Sharpening anchors is checkpoint work, not this change's.
- **The edition file ages.** The check is only as current as the owner's file. It runs at each checkpoint and in each change that adds anchors, and records the date it ran against.
- **Model context.** Under Decision 5, rules text the implementer reads passes through the model provider's context. It is not committed, printed, or published. The owner confirms this at task 1.4.
- **Churn in shared files.** Every engine test file gains lines. Entry 4 and entry 3 must rebase on them; the lines are attribute-only, so conflicts are mechanical.

## Assumptions

- Entry 1 lands the taxonomy as JSON with `capabilities[].id`, `rules`, and `present`, as archived (`schema` `capability-taxonomy-v1`). Task 2.1 confirms it.
- The owner can supply one current edition in plain text before task 4.4. A previous edition is optional; without one, the diff is proven only on synthetic text and its evidence says so.
- xUnit v3 3.2.2 discovers custom `ITraitAttribute` implementations on methods and supports `Assert.Skip` in explicit facts. Task 2.2 confirms the trait output with `--list-tests`.

## Plan Review Evidence

No round has completed. Round 1 was started on 2026-11-27 and stopped before it reported, when the owner paused all sessions; it is rerun from scratch on resume.

## Implementation Evidence

To be filled at apply, in this order:

1. **Estimated points:** 3, structural, outside D2 (roadmap entry 2).
2. **Actual effort:** hindsight points and commit count.
3. **Capabilities added, split, merged, or found unneeded:** none expected. Any D2 anchor found wrong, with its disposition (Decision 5).
4. **Corrections to D5 or the deck map:** none expected.
5. **Staples and milestone decks unlocked, predicted against actual:** predicted 82 staples and no deck, unchanged; actual from the tracking tool's outputs, which this change does not regenerate.
6. **Performance budgets:** predicted no effect (Decision 10).
7. **Productions, templates, reviewed samples, cards moved to Covered, catalog-wide diff:** none; there is no parser yet.
8. **Walk, AI policy, and fingerprint effects:** predicted none.

Plus this entry's own evidence (Entry Notes 2): the explicit check's result on the owner's edition, with the file's SHA-256 and the edition date; the uncovered anchor list from the gate; the counts of rule-tagged and contract tests; and each review round.
