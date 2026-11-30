## TL;DR

Index the rules library's tests by Comprehensive Rules number, and check the numbers against an edition the owner keeps locally. A test-only `[Rule]` attribute declares numbers and exposes each with its ancestors as the xUnit trait `Rule`. Every test under `Engine/` declares rules or a `[LibraryContract]` marker. A default-run test fails when a present capability's taxonomy anchor has no test and reports the absent capabilities' uncovered anchors. An explicit test, like the performance budgets, checks every anchor and declared number against an owner-downloaded rules file under the ignored `.tmp/catalog-imports/`, and diffs two editions by digest. Tests only: no library, engine-version, walk, or public-surface change, and no rules text committed or printed. Estimated 3 structural points (roadmap entry 2, outside D2); it runs after entry 1 and before entry 3, and carries no checkpoint.

## Context

**Roadmap.** This is entry 2 of milestone M0 in the archived roadmap ([target architecture](../2026-11-27-analyze-rules-engine-architecture/analysis/target-architecture.md), Roadmap Table, Effects Table, Entry Notes 2, area 13). Its prerequisite is entry 1, `promote-rules-coverage-tracking`, which moves the capability taxonomy (D2) to `scripts/rules-coverage/data/`. Entry 3, `compile-cards-from-oracle-text`, depends on both. The Effects Table gives entry 2 no engine, walk, AI, fingerprint, or performance effect. Decision record [0005](../../../../docs/decisions/0005-rules-engine-architecture-direction.md) requires rule-indexed engine tests as part of support. Decision record [0002](../../../../docs/decisions/0002-rules-provenance-without-verbatim-text.md) limits any local rules reference to numbers, structure, and digests.

**The tests at `e39c6135`.** `tests/Grimoire.GameRules.Tests` has 72 C# files and 468 `[Fact]` and `[Theory]` methods on xUnit v3 3.2.2 under the Microsoft Testing Platform. The namespace `Grimoire.GameRules.Tests.Engine` and its four child namespaces hold 275 of them: `Foundation` 42, `Mana` 85, `Resolution` 90, and `Turn` 58. Tests are named after behavior. Six files cite a rule number, in comments or assertion messages (for example `StateBasedActionTests` cites 800.4a in a comment, and `Properties/Redaction/RevealAllowlist.cs` cites 701.19 and 701.18 in strings). No test carries a trait. The three performance budgets are `[Fact(Explicit = true)]` in `Performance/PerformanceBudgetTests.cs`, run by the command in `docs/development/development.md`, "Rules Library Tests". `Architecture/RepositoryPaths.cs` finds the repository root from the test binary.

**The anchors.** The archived D2 has 125 capabilities, each with a `rules` array, a `present` flag, and an `id`. At the archive it holds 176 distinct anchors. The 19 present capabilities hold 25: 106, 117, 120, 121, 202, 303.4, 305, 401, 405, 601, 601.2f, 602, 603.6a, 605, 608, 614.1c, 701, 702.3, 702.9, 702.12, 702.17, 702.20, 704, 903.8, and 903.9a. Every anchor matches the format `^[1-9][0-9]{2}(\.[1-9][0-9]*[a-z]?)?$`.

**The parser.** `RulesetStructureParser` (`src/backend/Grimoire.GameRules/Provenance/RulesetStructureParser.cs`, version `structural-v1`) is public and pure. It returns, per numbered line, the number, parent number, depth, order index, a title for all-digit numbers only, and the SHA-256 of the trimmed line. It keeps duplicates: an edition's contents list repeats the top-level numbers. `rules-ingest` keeps the first entry of each number (`RulesIngestCommand.FirstOfEachNumber`), but the parser itself returns every one. `.tmp/` is ignored by `.gitignore`, and `.tmp/catalog-imports/` is the import directory that `pnpm rules:ingest --file` reads.

**The owner's words.** On 2026-11-27 the owner wrote: "The rules should be downloaded locally IMO so that they can be referenced with ease" (target architecture, area 13, "The owner's suggestion (2026-11-27)"). Wizards' General Terms bar agents and scripts from reading its sites, so the download is the owner's, by hand, in a browser.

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

The change adds files under `tests/Grimoire.GameRules.Tests/RuleIndex/`, adds one attribute line per declared rule, or one marker line, to each test method under `tests/Grimoire.GameRules.Tests/Engine/`, adds `<Using Include="Grimoire.GameRules.Tests.RuleIndex" />` to the test project file, and edits two documents (Decision 12). It writes no rules text: rule numbers only, which decision record 0002 and the analysis's citation rule allow.

### Decision 2: The `Rule` Attribute And The `LibraryContract` Marker

- **`RuleAttribute`** (`RuleIndex/RuleAttribute.cs`): `sealed`, `[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]`, constructor `RuleAttribute(string number)`, property `Number`. It implements `Xunit.v3.ITraitAttribute`. `GetTraits()` returns one `("Rule", value)` pair for the number and each ancestor, most specific first, without duplicates: `704.5g` gives `704.5g`, `704.5`, `704`. `GetTraits()` never throws, because xUnit calls it during discovery: an invalid number is emitted as its raw value with no ancestors, and the index test (Decision 4) fails it and names the method and value.
- **`LibraryContractAttribute`** (`RuleIndex/LibraryContractAttribute.cs`): `sealed`, method-only, not multiple, no arguments. It implements `ITraitAttribute` and returns `("Rule", "none")`, so every engine test has a `Rule` trait and `--filter-trait "Rule=none"` lists the contract tests.
- **Method-only.** A class-level attribute would hide which test checks what. Each test states its own rules.
- **Why an attribute, not `[Trait("Rule", …)]`.** The attribute validates the form in one place, emits the ancestors that make filtering hierarchical, and gives the index test a typed thing to reflect over. A plain `[Trait]` with key `Rule` is refused by the index test, so the two forms never mix.

### Decision 3: Rule Numbers

`RuleIndex/RuleNumbers.cs` is a static helper used by the attributes, the index test, and the local check:
- `IsValid(string)`: ordinal match of `^[1-9][0-9]{2}(\.[1-9][0-9]*[a-z]?)?$`. A bare section digit (1 to 9) and anything else is refused.
- `SelfAndAncestors(string)`: strip a trailing letter, then strip the last `.n` segment, the same hierarchy `RulesetStructureParser.ParentNumber` uses (100.1a to 100.1 to 100).
- `Covers(string anchor, string number)`: true when `anchor` is in `SelfAndAncestors(number)`.

`SelfAndAncestors` and `Covers` take valid numbers only. The edition diff (Decision 7) does not use them on parsed entries, which can include numbers outside this format such as section digits; it follows each entry's own `ParentNumber` chain instead.

### Decision 4: The Index Test

`RuleIndex/RuleIndexTests.cs` runs in the default run, so `pnpm validate` and CI run it. It reflects over the test assembly's methods of any visibility carrying an `IFactAttribute` (facts and theories), in ordinal order of full name:
- every method declaring `RuleAttribute` has only valid numbers, and no method declares the same number twice;
- every method in or beneath namespace `Grimoire.GameRules.Tests.Engine` carries one or more `RuleAttribute`s or one `LibraryContractAttribute`, and never both;
- no method, class, or the assembly carries an xUnit `TraitAttribute` whose name is `Rule`; this check is a function over the attributes it is given, so its probe passes a synthetic attribute list instead of decorating the assembly;
- `LibraryContractAttribute` appears only on methods in or beneath `Grimoire.GameRules.Tests.Engine`;
- it writes the counts of rule-tagged and contract tests and the number of distinct declared numbers to the test output.

Each failure lists every offending method by full name, not only the first. The checks are functions over a list of methods and a scope namespace, so a probe test can prove each one fires: it passes the methods of an internal static probe class (methods with no fact attribute, so xUnit never runs them, carrying the faulty attributes) and the probe class's own namespace as the scope. The assembly-wide test passes the real test methods and `Grimoire.GameRules.Tests.Engine`.

### Decision 5: The Anchor Coverage Gate And Tagging Method

**The anchor coverage test.** `RuleIndex/AnchorCoverageTests.cs`, default run; in this design "the gate" means this test:
- reads the committed taxonomy at the path entry 1 commits (its design's layout of `scripts/rules-coverage/`, which places it at `scripts/rules-coverage/data/capability-taxonomy.json`), through `RepositoryPaths.Root`. A missing or unreadable file fails the test; it never skips, because entry 1 is a prerequisite;
- parses it with `System.Text.Json` into `id`, `rules`, and `present`, refusing a capability that lacks any of them or an anchor that fails `RuleNumbers.IsValid`;
- collects every declared number from Decision 4's reflection;
- fails, naming each `anchor (capability id)`, when an anchor of a present capability is covered by no declared number;
- writes every uncovered anchor of an absent capability to the test output as `uncovered <anchor> <capability id> absent`, ordinal by anchor then id, and passes. An anchor shared by a present and an absent capability is gated.

**Why gate only present capabilities.** Absent capabilities have no behavior to test. Gating present ones turns the taxonomy's `present` flag into a promise: each capability change that marks a capability present, under entry 1's tracking requirement, must tag tests for its anchors in the same change. That is the saving area 13 claims.

**How numbers are chosen.** The implementer tags each engine test with the most specific rule numbers whose behavior the test asserts, as the test's name and assertions show it. A rule number already in a test's comment is kept and also declared. A test that checks the library's own contract (canonical hashing and encoding, replay mechanics, viewer projection mechanics, trusted-input validation, memoization, the seeded walker, or code-set naming) gets `[LibraryContract]`. A test that asserts a game rule as well as a contract gets the rule.

**Reading the local edition (owner confirmation at task 1.4).** The implementer and the tagging reviewer may read the owner's local rules file to choose and confirm numbers, as the owner's words above intend. What that means, stated plainly for the owner's consent:
- any rules text an agent reads is sent to the model provider as part of the agent's context, and stays in the local session transcripts and tool-result files on this machine;
- agents read only the lines they need, found by searching for a rule number, never the whole file;
- only rule numbers reach the repository, commits, review notes, evidence, or messages to other sessions; no rules text is quoted there, including text copied from a transcript;
- no agent fetches the file or any rules page.

Decision record 0005 says rule text, or anything derived from it, needs a new decision. Reading the owner's ignored local copy does not fall under that clause: Grimoire keeps nothing from it, and area 13 treats a local, never-redistributed copy as allowed under 0002. Task 1.4 names this so the owner sees it.

The owner supplies the file at task 2.3, before tagging starts. If the owner declines reading at task 1.4, the file is first used by the explicit check at task 4.5, the implementer tags from the tests alone, the check still proves every number exists, and lane R2's sample becomes an owner spot-check (Decision 14).

**A present anchor no test can honestly carry.** If the tagging finds that a present capability's anchor names the wrong rule, so no test can declare it truthfully, the implementer stops and asks the owner. On approval, the correction goes through entry 1's tracking requirement in this change, in this order: edit the taxonomy; run the tool's `pin` mode, because the tool refuses inputs whose digests differ from their pins; rerun `rank` and `deck` twice with byte-identical output; run `pnpm check:rules-coverage`; and commit inputs, pins, and outputs together. The support extracts are not regenerated, because an anchor change is not one of entry 1's regeneration triggers. Task 2.1 confirms these mode and script names against entry 1 as landed. That widens the write set by `scripts/rules-coverage/data/**` for that one edit. Any other wrong anchor is recorded in Implementation Evidence item 3 for entry 3's checkpoint, which folds in mapping corrections.

**A present anchor with no test.** If a present capability's behavior has no test at all, the implementer adds one behavior test for it, named after the behavior, before tagging. If that new test fails, the library does not do what the taxonomy says is present: the implementer stops and asks the owner, because the fix is a library change outside this change's scope. No such gap is known: the one suspected at plan review, vigilance (702.20), has an engine test in `Engine/Resolution/CombatTests.cs`.

### Decision 6: The Explicit Local Anchor Check

`RuleIndex/LocalRulesAnchorCheckTests.cs` holds two `[Fact(Explicit = true)]` tests. The pure logic lives in `RuleIndex/LocalRulesAnchorCheck.cs` so that default-run tests can prove it on synthetic text (Decision 8).

**Inputs, from environment variables:**
- `GRIMOIRE_RULES_FILE`: path of the current edition, relative to the repository root or absolute;
- `GRIMOIRE_RULES_EDITION`: the edition date the owner gives, `yyyy-MM-dd`;
- `GRIMOIRE_RULES_PREVIOUS_FILE` and `GRIMOIRE_RULES_PREVIOUS_EDITION`: the same for an older edition, used only by the diff.

**Path rule.** `LocalRulesAnchorCheck` takes the repository root as a parameter, so its default-run tests use a temporary directory and never write to the real `.tmp/catalog-imports/`; the explicit tests pass `RepositoryPaths.Root`. A path is resolved with `Path.GetFullPath` against the root and must lie strictly inside `<root>/.tmp/catalog-imports/`. No component from the import directory down to the file may be a link (each is checked with `FileSystemInfo.LinkTarget`), and the file must be an existing regular file of at most 10 MiB (the `rules-ingest` limit). Otherwise the test fails before reading the file, with a fixed message that does not echo the path given. Each checkout has its own ignored `.tmp/`, so the owner saves the file, or copies it (never links it), into the `.tmp/catalog-imports/` of the checkout that runs the check, including a worktree. `.tmp/` is ignored, so the file cannot be committed by accident, and the same file can feed `pnpm rules:ingest --file`.

**Skip rule.** With `GRIMOIRE_RULES_FILE` unset or empty, each test calls `Assert.Skip` with a message naming the variable, so it reports skipped. With the file set and its edition date missing or malformed, the test fails. The diff test also skips when `GRIMOIRE_RULES_PREVIOUS_FILE` is unset or empty; with it set, a missing or malformed `GRIMOIRE_RULES_PREVIOUS_EDITION` fails, the same rule as the current edition.

**The existence check** (`EveryAnchorAndDeclaredRuleExistsInTheLocalEdition`):
1. reads the file with `File.ReadAllText` (UTF-8, byte order mark honored) and its bytes' SHA-256;
2. parses it with `RulesetStructureParser.TryParse`, failing when it returns no entries;
3. takes the set of numbers in the edition (duplicates collapse);
4. takes every taxonomy anchor and every declared test number;
5. writes the file's SHA-256, the edition date, `RulesetStructureParser.Version`, the entry count, and the distinct-number count;
6. fails naming each missing number, ordinal, with its source (`taxonomy <capability id>` or `test <method full name>`).

**What it never does.** It never prints a `Title`, a line, or any other text taken from the file except rule numbers. Its output is limited to rule numbers, statuses, counts, hex digests, dates, the parser version, capability ids, test method names, and the names of its environment variables. It never fetches a source.

### Decision 7: The Edition Diff

`ChangedAnchorsBetweenTwoLocalEditions` reads both files under the same rules and parses both. For each number, its **line digest** is the ordinal join of its entries' digests in order index order, which handles the contents list's repeats. Its **subtree** is every entry whose `ParentNumber` chain, as the parser returns it, reaches that number, excluding the number itself; Decision 3's helper is not used on parsed entries. For each taxonomy anchor and declared number it reports one status (a number in neither edition gets none here, because the existence check already fails it):
- `same`;
- `line-changed`: its line digest differs;
- `subtree-changed <n>`: its own line is the same and `n` distinct numbers beneath it had a line added, removed, or changed;
- `line-and-subtree-changed <n>`;
- `added` or `removed`: present in only one edition.

It writes both files' SHA-256 and edition dates, then the non-`same` statuses ordinal by number, then the count of `same`. It fails only when a number is `removed`, because the existence check would fail on the current edition too. Changed numbers are reported, not failed: the owner re-reads the capabilities and tests that cite them, at the checkpoint.

### Decision 8: Testing The Check Without A Rules File

`RuleIndex/LocalRulesAnchorCheckLogicTests.cs`, default run, drives `LocalRulesAnchorCheck` with synthetic rules text like `RulesetStructureParserTests`' fixture, never real rules text: missing numbers and their sources, duplicate numbers from a contents list, every diff status, path refusals (outside the directory, a linked file, a linked directory between the import directory and the file, a directory, a missing file, an oversize file), edition-date validation, and output that holds no fixture body text. `RuleNumbersTests.cs` covers the format, ancestors, and coverage relation, and the trait values of both attributes.

### Decision 9: A New Requirement, Not A Modified One

The roadmap proposed modifying "Behavioral Test Specification". This change adds "Rule-Indexed Behavior Tests And Local Rules Anchor Check" instead. Entry 3's plan, drafted in parallel, modifies "Behavioral Test Specification" for goldens and template tests. A MODIFIED block replaces the whole requirement at sync, so whichever of the two archived second would silently drop the other's text. A separate requirement leaves the existing one as it is and makes the two deltas independent. The roadmap says its requirement names are proposals, so this is within its terms.

### Decision 10: Versions And Effects

No library file changes, so the engine version, capability bundle version, hash format, `PublicSurface.txt`, the 24 walks, the AI policy version, and fingerprints stay as they are. The default run gains a reflection pass and one JSON read, well under a second. Performance budgets are not expected to move, but the roadmap's Effects Table says every entry runs the explicit performance command, so task 6.1 runs it once and Implementation Evidence item 6 records its p95 values with machine load.

### Decision 11: Sequencing, Ownership, And Write Set

- **Order.** Apply starts after entry 1 is archived and merged, so the taxonomy path and requirement exist, and finishes before entry 3 applies. Task 2.1 confirms entry 1's synced path and fields, and the plan follows them if they differ.
- **Entry 4.** The roadmap allows entry 2 beside `surface-card-interactions` with explicit file ownership. Both edit the engine behavior tests, so this plan does not run them at once. If the orchestrator later decides otherwise, entry 2 owns only the attribute lines it adds and the `RuleIndex/` folder, and whichever lands second rebases.
- **A new obligation on later test writers.** Once this change lands, every new test method under `Engine/` must carry `[Rule]` or `[LibraryContract]`, or the index test fails. That binds `surface-card-interactions` (entry 4), whose reviewed plan adds engine tests. If entry 4 applies after entry 2, its implementer tags its new tests; task 6.5 leaves a note for the orchestrator to pass to entry 4. If entry 4 lands first, entry 2 tags entry 4's tests too and updates its counts.
- **One contributor.** The work is one writer's: the tagging is the bulk and touches every engine test file. Reviews run as subagents.
- **Write set:** `tests/Grimoire.GameRules.Tests/RuleIndex/**`, `tests/Grimoire.GameRules.Tests/Engine/**` (attribute lines, and any behavior test Decision 5 adds), `tests/Grimoire.GameRules.Tests/Grimoire.GameRules.Tests.csproj`, `docs/development/development.md`, `scripts/rules-coverage/README.md`, and this change's directory. `scripts/rules-coverage/data/**` only under Decision 5's approved correction. The archive writes `openspec/specs/mtg-rules-capabilities/spec.md`.

### Decision 12: Documentation

- `docs/development/development.md`, "Rules Library Tests": one paragraph on the rule index (`[Rule]`, `[LibraryContract]`, the index test, and the anchor coverage test) with the filter command `dotnet test --project tests/Grimoire.GameRules.Tests -c Release --filter-trait "Rule=704"`, and the explicit anchor check command, pointing to the procedure in `scripts/rules-coverage/README.md`.
- `scripts/rules-coverage/README.md`, a new section "Local Rules Reference": the owner downloads the Comprehensive Rules text in a browser and saves it under `.tmp/catalog-imports/`; agents never fetch it; then the command `GRIMOIRE_RULES_FILE=.tmp/catalog-imports/<file> GRIMOIRE_RULES_EDITION=<yyyy-mm-dd> dotnet test --project tests/Grimoire.GameRules.Tests -c Release --explicit only --show-live-output on --output detailed --filter-namespace '*RuleIndex*'`, the previous-edition variables for the diff, what it prints, and when to run it (each checkpoint and each change that adds anchors).
- `README.md` and `docs/architecture.md` are unchanged: no API, auth, or architecture behavior changes.
- Task 5.3 confirms `--filter-trait` and `--filter-namespace` work on the pinned runner and records the exact commands; if a flag differs, the documents use the one that works.

### Decision 13: Validation

- `dotnet test --project tests/Grimoire.GameRules.Tests -c Release` passes. The index test's and the anchor coverage test's output is recorded from `dotnet test --project tests/Grimoire.GameRules.Tests -c Release --filter-namespace '*RuleIndex*' --show-live-output on --output detailed`, because a normal run hides a passing test's output.
- The explicit check passes on the owner's current edition, and reports skipped with no file.
- The filter command selects the expected tests for one number with children (for example 704).
- `pnpm validate`, `pnpm check:naming`, `pnpm run check:docs`, `pnpm run check:openspec`, and `pnpm exec openspec validate index-rules-tests-by-number --strict` pass before archive.

### Decision 14: Reviews

- **Plan review** before apply (task 1.2), repeated after material fixes until none remain.
- **Implementation review**, three lanes, each fixed and rereviewed to closure:
  - **R1 code and tests** (task 6.2): the `RuleIndex/` code and tests against Decisions 2 to 8 and the requirement, including that each probe fires.
  - **R2 tagging accuracy** (task 6.3): every `[LibraryContract]` test, all of them, checked as truly not a game-rule test; and a sample of 30 rule-tagged tests, the 30 whose SHA-256 of full method name sorts first, each checked against the local edition for whether its numbers state the behavior it asserts. More than 3 disagreements send every test class holding a disagreement back for retagging; the new sample is every test in those classes plus the next 30 rule-tagged tests by the same digest order, and the same threshold applies. With the owner's decline under Decision 5, the owner reviews the same sample.
  - **R3 rules text and terms** (task 6.4): the whole diff against decision record 0002 and Decision 6, confirming no rules text, heading, or derived structure is committed, printed, or quoted into evidence or review notes (including text copied from a session transcript), and that no command fetches a source.

### Decision 15: Evidence And Checkpoint

Implementation Evidence records the eight items of area 15. This entry carries no checkpoint: entry 3 carries the first, after entries 1 and 2 (Common Rules, Checkpoints). Its item 2, actual effort, is the input that checkpoint needs for structural entries.

## Risks / Trade-offs

- **Wrong but existing numbers.** The existence check cannot see a test tagged 704.5f that checks 704.5g. Lane R2's sample and the rule that each later change tags its own tests limit it. A wrong tag misleads; it never changes support or behavior.
- **`[LibraryContract]` as an escape hatch.** R2 checks every one of them.
- **Broad anchors.** D2 anchors such as 701 and 702 are covered by any test beneath them, so the gate is only as sharp as D2's anchors. Sharpening anchors is checkpoint work, not this change's.
- **The edition file ages.** The check is only as current as the owner's file. It runs at each checkpoint and in each change that adds anchors, and records the date it ran against.
- **Model context.** Under Decision 5, rules text an agent reads passes through the model provider and stays in local session transcripts. It is not committed, printed, quoted, or published, and agents read only the lines they need. The owner confirms this at task 1.4.
- **Churn in shared files.** Every engine test file gains lines. Entry 4 and entry 3 must rebase on them; the lines are attribute-only, so textual conflicts are mechanical, but new engine tests must also be tagged (Decision 11).

## Assumptions

- Entry 1 lands the taxonomy as JSON with `capabilities[].id`, `rules`, and `present`, as archived (`schema` `capability-taxonomy-v1`). Task 2.1 confirms it.
- The owner can supply one current edition in plain text at task 2.3. A previous edition is optional; without one, the diff is proven only on synthetic text and its evidence says so.
- xUnit v3 3.2.2 discovers custom `ITraitAttribute` implementations on methods and supports `Assert.Skip` in explicit facts. Task 2.2 confirms the trait output with `--list-tests`.

## Plan Review Evidence

A first attempt on 2026-11-27 was stopped before it reported, when the owner paused all sessions, and was discarded.

**Round 1 (2026-11-30), independent general-purpose subagent, whole artifact set against the roadmap, the taxonomy, decision records 0002 and 0005, `AGENTS.md`, the main spec, the tests, the parser, and the xUnit v3 3.2.2 package docs.** It confirmed the test counts, the anchor counts, the four corrected anchors, the roadmap figures, the xUnit APIs and runner flags, and Decision 9's reason. Findings: 3 material and 12 minor, some minor ones bundling several points, listed below as they were fixed.
- *Material 1, consent wording.* Decision 5 said nothing but numbers leaves the machine, while rules text an agent reads goes to the model provider and stays in session transcripts. Fixed: Decision 5, task 1.4, and Risks now state that plainly; agents read only the lines they need; lane R3 also checks that no transcript text is quoted into evidence.
- *Material 2, the requirement's output rule contradicted itself.* It said "only numbers, statuses, counts, and digests" but required dates and the parser version. Fixed: the invariant is now "no text taken from the rules file other than rule numbers", with the allowed output listed, in the delta and Decision 6.
- *Material 3, the owner's download came after tagging.* Fixed: new task 2.3 supplies the file before tagging; task 4.4 is retired; Decision 5 says what happens if the owner declines reading.
- *Minor, fixed:* performance command now run once for evidence item 6 (Decision 10, task 6.1); `GetTraits()` never throws, with a malformed-number trial in task 2.2; four named commit slices in task 6.6; the new tagging obligation on entry 4 stated (Decision 11, task 6.5); the delta's first sentence scoped to engine behavior tests and "the gate" replaced by "the repository validation run" and "the anchor coverage test"; citations described as in comments or assertion messages; the check's root is a parameter and any link component is refused (Decisions 6 and 8); a previous file without a date fails; a number in neither edition is left to the existence check; subtrees follow the parser's `ParentNumber` chain; the index test refuses `Rule` traits on classes and the assembly and reflects methods of any visibility; a failing new behavior test stops for the owner; R2's resample is defined; task 2.1 edits get a review round; the gate validates taxonomy anchor format; the Context now says `rules-ingest` keeps the first of a repeated number; the proposal's line count is corrected.
- *Minor, rejected with evidence:* the reviewer expected no engine test for vigilance (702.20); `Engine/Resolution/CombatTests.cs` has one ("seed-vigilance"). The route the finding asked for, a failing new test stops for the owner, was still added.

**Round 2 (2026-11-30), a fresh independent general-purpose subagent, checking round 1's fixes against `git diff` and the whole artifact set afresh against the same sources.** It confirmed every round 1 fix landed consistently, rechecked the counts and code facts, and spot-checked engine tests for present anchors (defender, reach, vigilance, indestructible, enters-tapped lands, commander tax). Findings: no material, 9 minor, all fixed:
- the status note at the top of `tasks.md` was stale; rewritten;
- the delta's allowed-output list lacked environment variable names and fixed status messages; added, and Decision 6's refusal messages no longer echo the path;
- the owner's quote was cited to the wrong document; now cites area 13; the proposal says "comments or strings";
- entry 1's requirement names only `scripts/rules-coverage/`; Decision 5 and task 2.1 now take the file path from entry 1's design layout;
- Decision 5's anchor route now runs entry 1's `pin` mode before `rank` and `deck`, then `pnpm check:rules-coverage`, without regenerating support extracts, and task 2.1 confirms those names;
- worktrees each have their own `.tmp/`; Decision 6 and task 2.3 say the file is saved or copied, never linked, into the running checkout's import directory;
- the assembly-level trait check is a function over given attributes, so its probe can use a synthetic list;
- task 6.6 commits each slice as its section completes, with review fixes as later commits; task 6.5's entry 4 note goes into evidence and the handoff message, not a file outside the write set;
- Decision 1's line count aligned with the proposal; round 1's tally clarified; Decision 13 and task 3.7 name the command that shows a passing test's output; Decision 5 and task 1.4 explain why reading the ignored local copy does not trigger decision record 0005's new-decision clause.

**Closeout.** Round 2 returned "no material findings". Its minor fixes are wording and procedure clarifications that change no design decision, so no further round was run. No further material feedback remains before the owner's approval at task 1.4.

**Owner approval (2026-11-30, task 1.4).** The owner answered "Approve as written": the plan is approved, including Decision 5's permission for the implementer and the tagging reviewer to read lines of the owner's local rules file, on the terms Decision 5 states.

## Implementation Evidence

The eight items of area 15, filled at apply (2026-11-30):

1. **Estimated points:** 3, structural, outside D2 (roadmap entry 2).
2. **Actual effort:** 3 points in hindsight: the tagging and its recheck against the edition were the bulk, as planned, and the keyword-action shift cost one full retag pass. Ten commits after `23fbdd7f`: slices A to D, a review-fix commit, an evidence commit, the retag, the R2 and R3 closeout, the archive, and this commit-count correction.
3. **Capabilities added, split, merged, or found unneeded:** none. No present anchor was wrong: the taxonomy already uses the 2026-11-06 keyword-action numbers, and 614.1c is honestly covered by the "as it enters" land tests. For entry 3's checkpoint: `Properties/Redaction/RevealAllowlist.cs` cites two keyword-action numbers in strings that predate the shift; lane R2's resample also asked whether the engine's removal of a losing player's objects is faithful to 800.4a for a permanent whose control was given to that player (`StateBasedActionTests.ALosingPlayerLeavesWithTheirObjectsStackItemsAndCombatAssignments`), a behavior question outside this change.
4. **Corrections to D5 or the deck map:** none.
5. **Staples and milestone decks unlocked, predicted against actual:** predicted 82 staples and no deck, unchanged; actual unchanged, since no support or capability changed and the tracking outputs were not regenerated (`pnpm check:rules-coverage` passes inside `pnpm validate`).
6. **Performance budgets:** predicted no effect; one explicit run (task 6.1) gave p95 0.948 ms for a new game, 2.799 ms for a decision step, and a 14.060 ms maximum for replay, all within budget, at a one-minute load average of 4 to 5 on a shared machine.
7. **Productions, templates, reviewed samples, cards moved to Covered, catalog-wide diff:** none; there is no parser yet.
8. **Walk, AI policy, and fingerprint effects:** none. No library file changed.

This entry's own evidence (Entry Notes 2) is in the Apply Log below: the explicit check's result on the owner's 2026-11-06 edition with the file's SHA-256 (task 4.5), the uncovered anchor list (after the retag), the counts of rule-tagged and contract tests, and each review round.

**For the orchestrator and entry 4 (`surface-card-interactions`).** Once this change lands, every new test method in or beneath `Grimoire.GameRules.Tests.Engine` must carry `[Rule("<number>")]`, one per rule it checks, or `[LibraryContract]`, or `RuleIndexTests` fails. Numbers follow the owner's current edition, whose keyword actions sit one slot later from 701.4 than some older citations assume; run the explicit check in `scripts/rules-coverage/README.md`, "Local Rules Reference", when adding numbers.

### Apply Log

**Task 2.1 (2026-11-30).** `main` at `23fbdd7f` holds entry 1, archived as `2026-11-30-promote-rules-coverage-tracking`. The synced requirement "Maintained Staple And Milestone Deck Coverage Tracking" names `scripts/rules-coverage/`, and the taxonomy sits at `scripts/rules-coverage/data/capability-taxonomy.json`, schema `capability-taxonomy-v1`, 125 capabilities, each with `id`, `rules`, and `present` (plus `definition`, `effort`, `kind`, `name`, and `prerequisites`). It holds 176 distinct anchors; the 19 present capabilities hold the same 25 anchors as Context lists. The tool (`pnpm rules-coverage <mode>`) has the `pin`, `rank`, and `deck` modes, and `pnpm check:rules-coverage` runs its `check` mode. Everything matches Decision 5, so the design and the delta are unchanged and no review round was needed. The synced requirement binds a change that lands a capability; this change lands none and marks nothing present.

**Task 2.2 (2026-11-30).** Added `RuleNumbers`, `RuleAttribute`, `LibraryContractAttribute`, the project's global `using`, and `RuleNumbersTests`. `RuleNumbers.IsValid` anchors the pattern with `\A` and `\z` rather than `^` and `$`, so a trailing line feed is refused. Trial: `StateBasedActionTests.StateBasedActionsMarkZeroLifePlayersAsLost` tagged `[Rule("704.5a")]`, and, temporarily, `StateBasedActionsRepeatUntilNoneApplies` tagged with the malformed `704.3X`. On the pinned runner, `--list-tests` must come last, because it takes an optional format value:

```
dotnet test --project tests/Grimoire.GameRules.Tests -c Release --no-build --filter-trait "Rule=<value>" --list-tests
```

| Filter | Discovered |
| --- | --- |
| `Rule=704` | 1, `StateBasedActionsMarkZeroLifePlayersAsLost` |
| `Rule=704.5` | 1, the same test |
| `Rule=704.5a` | 1, the same test |
| `Rule=704.3X` | 1, `StateBasedActionsRepeatUntilNoneApplies`: discovery succeeded and the raw value is the trait |
| `Rule=704.3` | 0: the malformed value has no ancestors |

The malformed trial line was then removed. `dotnet test --project tests/Grimoire.GameRules.Tests -c Release`: 853 total, 850 passed, 3 skipped (the explicit performance budgets), 0 failed.


**Tasks 3.1 to 3.7 (2026-11-30).** Added `RuleIndexTests` (with `RuleIndexProbes.cs` holding the probe classes) and `AnchorCoverageTests`; before tagging, both failed as expected, naming every engine test and all 25 present anchors. Tagging: four general-purpose subagents each drafted numbers for one namespace from the tests' names, summaries, and assertions, and the implementer applied them by script, which adds only attribute lines. The owner's rules file had not arrived yet (task 2.3), so each number's line is confirmed at task 4.5 (existence) and lane R2 (meaning); a correction found there lands as a further commit. Per namespace: Foundation 42 (32 contract), Mana 85 (1 contract), Resolution 90 (6 contract), Turn 58 (7 contract); 275 in all, 229 rule-tagged and 46 contract, 129 distinct declared numbers. Every rule number already cited in an engine test's comment is also declared (800.4a, 704.3, 701.19b, 509.1h, 510.1c, 510.2, 903.9a).

Anchor coverage: after the drafts, only present anchor 202 (`cap.basic-casting-and-costs`) was uncovered. `ManaPaymentTests.ManaCostPaymentSpendsColoredAndGenericManaDeterministically` asserts paying a cost's colored and generic parts, so it also declares 202.1. No present anchor was found wrong and no behavior test was added. The library test project: 893 total, 888 passed, 5 skipped (three performance budgets and the two explicit anchor-check facts), 0 failed. The Decision 13 `RuleIndex` run reports 110 uncovered anchor rows of absent capabilities (105 distinct anchors), ordinal by anchor then capability: 100.2 (cap.format-boundary), 101.2 (cap.cant-be-countered), 102.3 (cap.player-group-scopes), 103.6 (cap.opening-hand-actions), 104.2b (cap.game-win-and-loss-effects), 104.3e (cap.game-win-and-loss-effects), 105 (cap.characteristic-model), 106.3 (cap.mana-from-effects), 109.3 (cap.characteristic-model), 110.2a (cap.put-onto-battlefield), 111 (cap.tokens), 114 (cap.emblems), 115.7 (cap.change-targets), 118 (cap.cost-model), 118.12 (cap.unless-pays-choices), 118.9 (cap.alternative-and-additional-costs), 119.7 (cap.life-change-locks), 119.8 (cap.life-change-locks), 122 (cap.counters), 301.5 (cap.equipment), 306 (cap.planeswalkers), 401.4 (cap.library-placement), 404 (cap.graveyard-recursion), 406 (cap.play-from-exile), 406.3 (cap.face-down-exile), 408 (cap.command-zone-abilities), 500.7 (cap.extra-turns-and-phases), 500.8 (cap.extra-turns-and-phases), 503.1 (cap.phase-and-step-triggers), 508.1c (cap.restrictions), 508.1d (cap.attack-requirements), 508.1h (cap.attack-taxes), 508.1i (cap.attack-taxes), 508.1j (cap.attack-taxes), 508.4 (cap.enter-attacking), 509.1b (cap.restrictions), 510.4 (cap.first-and-double-strike), 511 (cap.turn-structure), 513.1 (cap.phase-and-step-triggers), 601.2d (cap.divided-effects), 603.10 (cap.leaves-battlefield-triggers), 603.2 (cap.closed-events-with-causes), 603.2d (cap.trigger-doubling), 603.6c (cap.leaves-battlefield-triggers), 603.7 (cap.delayed-triggers), 605.1a (cap.sacrifice-self-mana-cost), 605.1b (cap.triggered-mana-abilities), 605.4a (cap.triggered-mana-abilities), 606 (cap.planeswalkers), 607 (cap.face-down-exile), 608.2d (cap.graveyard-recursion), 608.2d (cap.pending-decisions), 608.2d (cap.resolution-payments), 608.2d (cap.unless-pays-choices), 609 (cap.effect-handler-registry), 610.3 (cap.exile-until-source-leaves), 611 (cap.layer-system), 611.2a (cap.until-end-of-turn-effects), 612 (cap.text-changing), 613.1b (cap.control-change), 613.1c (cap.text-changing), 613.1d (cap.type-changing), 613.1e (cap.color-changing), 613.7 (cap.object-identity), 614.12 (cap.as-enters-choices), 614.1a (cap.mana-replacement), 614.8 (cap.regeneration), 615 (cap.replacement-pipeline), 616 (cap.replacement-pipeline), 700.1 (cap.closed-events-with-causes), 700.2 (cap.modal-spells), 701.14 (cap.creature-sourced-damage), 701.20 (cap.reveal-from-library), 701.21 (cap.edicts), 701.21 (cap.sacrifice-outlets), 701.21 (cap.sacrifice-self-mana-cost), 701.26 (cap.tap-untap-effects), 701.40 (cap.face-down-permanents), 701.57 (cap.cast-during-resolution), 702.10 (cap.haste), 702.11 (cap.hexproof-and-ward), 702.111 (cap.menace), 702.139 (cap.companion), 702.14 (cap.restrictions), 702.15 (cap.lifelink), 702.16 (cap.protection), 702.18 (cap.hexproof-and-ward), 702.184 (cap.station), 702.19 (cap.trample), 702.2 (cap.deathtouch), 702.21 (cap.hexproof-and-ward), 702.26 (cap.phasing), 702.34 (cap.play-from-graveyard), 702.4 (cap.first-and-double-strike), 702.5 (cap.player-auras), 702.51 (cap.mana-payment-substitutes), 702.6 (cap.equipment), 702.66 (cap.mana-payment-substitutes), 702.7 (cap.first-and-double-strike), 702.8 (cap.flash-and-timing-permissions), 702.85 (cap.cast-during-resolution), 707 (cap.copying), 708 (cap.face-down-permanents), 709 (cap.split-and-adventure-cards), 712 (cap.double-faced-cards), 715 (cap.sagas), 716 (cap.split-and-adventure-cards), 722 (cap.station), 726 (cap.monarch), 903.9b (cap.commander-zone-replacement).

**Tasks 4.1 to 4.3 (2026-11-30).** Added `LocalRulesAnchorCheck`, its synthetic-text logic tests, and the two explicit facts. With no environment variables, `--explicit only --filter-namespace '*RuleIndex*'` reports both explicit facts skipped, naming `GRIMOIRE_RULES_FILE`; the default run reports them as not run (skipped), like the performance budgets. With `GRIMOIRE_RULES_FILE` naming a missing file and a valid date, the existence check fails with "the rules file does not exist", without the path, and the diff skips, naming `GRIMOIRE_RULES_PREVIOUS_FILE`. Two details beyond Decision 6: a zero-length file is refused as "must be a non-empty regular file", because on Unix a named pipe or socket also exists as a file with length 0 and reading it could block; and an I/O or access error is refused with a fixed message, because the system's message would echo the path. Decision 7's `n` counts distinct numbers beneath the anchor whose line changed; only top-level numbers repeat in an edition, and they are never beneath another number, so this equals the entry count.

**Lane R1, round 1 (2026-11-30), independent general-purpose subagent, the `RuleIndex/` code before tagging, against Decisions 2 to 8 and 13, the delta, and the parser.** It confirmed the regex, ancestors, and coverage relation; that `GetTraits()` never throws; that each check is a function and each probe would fail if its check broke; the gate's semantics; every diff status, by hand; the skip rules; that no output path prints parsed text; and every Decision 8 case. Findings: 1 material, 6 minor, all fixed before commit:
- *Material:* a named pipe inside the import directory passed the path rule, and the read would block, breaking "accept only a regular file". Fixed: a zero-length file is refused; a Unix-only test makes a pipe with `mkfifo` and proves the refusal, and an empty file is refused too.
- *Minor:* an unreadable file's system message would echo the path; caught and replaced by a fixed message, with a test. The existence check's assertion now names each missing number, not only a count. The plain-trait check compares the name case-insensitively, and a probe proves the collector reads the assembly, a class, and its methods. A test proves the diff's parent rule equals the parser's `ParentNumber` on every fixture entry. Decision 7's `n` is documented as distinct numbers. New probes cover a sibling namespace sharing the scope's prefix, and a top-level number gaining its first child.

**Tasks 5.1 to 5.3 (2026-11-30).** Added the rule-index paragraphs and the filter command to "Rules Library Tests" in `docs/development/development.md`, and the "Local Rules Reference" section to `scripts/rules-coverage/README.md`. On the pinned runner, `--filter-trait "Rule=704" --list-tests` lists 45 distinct test methods, exactly the methods that declare 704 or a number beneath it; `--filter-trait "Rule=none"` lists the 46 contract methods (49 rows, as theory rows list separately). The documented explicit command with `--explicit only --filter-namespace '*RuleIndex*'` runs only the two explicit facts; every other `RuleIndex` test reports skipped. No flag differed from Decision 12, so the documents use its commands.

**Lane R1, round 2 (2026-11-30), a fresh independent general-purpose subagent, read-only, the `RuleIndex/` folder at the slice D commit.** It confirmed every round 1 fix and rechecked the folder afresh against Decisions 2 to 8 and 13, the delta, and the parser, tracing the parent rule through section digits, lettered numbers, and multi-segment numbers, and recomputing every diff status. Findings: no material, 2 minor. Fixed: Decision 7 still said "`n` entries"; it now says distinct numbers. Accepted: a file swapped for a named pipe between the path check and the read would block the explicit test; .NET has no non-blocking open, and the folder is the owner's own ignored directory. **R1 closeout:** no material findings remain.

**Lane R3, round 1 (2026-11-30), independent general-purpose subagent, read-only, the whole diff from `23fbdd7f` and its commit messages, against decision records 0002 and 0005 and Decisions 5, 6, and 8.** It confirmed every engine-file line added is a `[Rule]` or `[LibraryContract]` line; the fixture text is invented; every output and refusal is a number, status, count, digest, date, parser version, capability id, test name, variable name, or fixed message; nothing fetches a rules source; no local machine path is committed; and the evidence quotes no transcript text. Findings: no material, 2 minor, both fixed: the outside-path probe no longer names a real system file, and a malformed path (one `Path.GetFullPath` rejects) is refused with a fixed message, with a test. **R3 closeout:** no material findings remain; R3 reruns on the final diff after lane R2's retagging, if any.

**Task 6.1, first run (2026-11-30).** `pnpm validate` at the slice D commit failed in one test outside this change: `Grimoire.Server.IntegrationTests.Operations.JobLifecyclePostgreSqlTests.Case17RetryReplacesThePendingBackoffTriggerAndRunsOnce` saw a job `executing` where it expected `available`, a timing race. This change edits no server code or test. Run alone three times, it passed each time. Every other lane passed: format, Release build, frontend checks and end-to-end tests, script tests, the image build, and the compose stack gates in `grimoire-validate`.

**Task 6.1 (2026-11-30), at the review-fix commit.** `pnpm validate` passed in every lane: the format check, the Release build, the frontend checks, the solution's tests, the four pending-model checks, the frontend end-to-end tests, the script tests, the image build, and the compose stack gates in `grimoire-validate`, in 8 min 42 s of wall-clock time. The job-lifecycle test that failed in the first run passed here. `pnpm check:naming`, `pnpm run check:docs`, `pnpm run check:openspec` (13 of 13), and `pnpm exec openspec validate index-rules-tests-by-number --strict` passed. The explicit performance command from `docs/development/development.md` ran once; the one-minute load average was 5.15 at the start and 4.03 at the end, on a shared machine with other sessions running:

| Budget | p95 | Budget limit | Headroom |
| --- | --- | --- | --- |
| New game, four 100-card seats | 0.948 ms | 25 ms | 26.4x |
| Decision step | 2.799 ms | 5 ms | 1.8x |
| Replay of 1,000 actions (budget on the max) | max 14.060 ms | 2,000 ms | 142.3x |

**Task 2.3 and task 4.5 (2026-11-30).** The owner saved the current edition as `.tmp/catalog-imports/mtg_rules_20261106.txt` in this worktree and gave its edition date, 2026-11-06. No older edition was supplied, so the diff is proven only on synthetic text (Decision 8). The explicit check, run with the command in `scripts/rules-coverage/README.md`, "Local Rules Reference", passed:

| Item | Value |
| --- | --- |
| File SHA-256 | `d7cdcc11f2b7ab88b1164791dd0cafb6bf0c4e1f0863e0ee6abca2d3a7fb7674` |
| Edition date | 2026-11-06 |
| Parser version | `structural-v1` |
| Entries | 3,556 |
| Distinct numbers | 3,339 |
| Numbers checked (taxonomy anchors and declared test numbers) | 263 |
| Missing | 0 |

The diff fact reported skipped, naming `GRIMOIRE_RULES_PREVIOUS_FILE`.

**Lane R2, round 1 (2026-11-30), two independent general-purpose subagents reading lines of the owner's edition, numbers only.** *Contract tests:* all 46 reviewed; 2 disagreed (`SetupTests.SetupRejectsDuplicatePlayersAndKeepsByLostPlayers` and `BoundaryTests.ApplyLegalActionAcceptsOnlyTheSeatViewersCurrentActionIds` each assert a game rule), and 3 were borderline but acceptable. *Sample:* the 30 rule-tagged tests whose SHA-256 of full name sorts first; 8 disagreed, more than the threshold of 3. Six came from one cause: this edition inserts a new keyword action at 701.4, so the drafts' numbers for destroy, exile, counter, scry, search, and the actions after them were one too low. One came from tests asserting plain enters-tapped that declared 614.1c rather than 614.1d; one was a missing combat-damage subrule. The disagreements were in seven classes: `SpellEffectTests`, `LandPlayTests`, `ActivationTests`, `GameCreationTests`, `TargetTests`, `CastTargetTests`, and `CombatTests`.

**Retag (2026-11-30).** Because those classes span most of the suite, every rule-tagged test was rechecked rather than only those classes: four general-purpose subagents, one per namespace, checked each declared number against lines of the edition and returned corrected tags, which the implementer applied by script. Changed: Foundation 6, Mana 36, Resolution 30, Turn 19 tests, including the two contract disagreements. Tests asserting an as-it-enters choice (the reveal-land, shock-land, and multi-condition entry tests) keep 614.1c; tests asserting plain enters-tapped now declare 614.1d. One existing comment in `SearchResolutionTests` cited the pre-shift search number; it now cites this edition's 701.23b and says what the test asserts, the only non-attribute line this change edits under `Engine/`. Outside the write set, `Properties/Redaction/RevealAllowlist.cs` cites the pre-shift keyword-action numbers in two strings; that is recorded for entry 3's checkpoint (Implementation Evidence item 3), not changed here. After the retag: 231 rule-tagged and 44 contract tests, 141 distinct declared numbers; both default-run gates pass; the explicit check on the 2026-11-06 edition passes with 284 numbers checked and none missing. The taxonomy already uses this edition's keyword-action numbers, so no anchor was wrong. The uncovered absent anchors are now 105 rows: 100.2 (cap.format-boundary), 101.2 (cap.cant-be-countered), 102.3 (cap.player-group-scopes), 103.6 (cap.opening-hand-actions), 104.2b (cap.game-win-and-loss-effects), 104.3e (cap.game-win-and-loss-effects), 105 (cap.characteristic-model), 106.3 (cap.mana-from-effects), 109.3 (cap.characteristic-model), 110.2a (cap.put-onto-battlefield), 111 (cap.tokens), 114 (cap.emblems), 115.7 (cap.change-targets), 118 (cap.cost-model), 118.12 (cap.unless-pays-choices), 118.9 (cap.alternative-and-additional-costs), 119.7 (cap.life-change-locks), 119.8 (cap.life-change-locks), 122 (cap.counters), 301.5 (cap.equipment), 306 (cap.planeswalkers), 401.4 (cap.library-placement), 404 (cap.graveyard-recursion), 406 (cap.play-from-exile), 406.3 (cap.face-down-exile), 408 (cap.command-zone-abilities), 500.4 (cap.mana-retention), 500.7 (cap.extra-turns-and-phases), 500.8 (cap.extra-turns-and-phases), 508.1c (cap.restrictions), 508.1d (cap.attack-requirements), 508.1h (cap.attack-taxes), 508.1i (cap.attack-taxes), 508.1j (cap.attack-taxes), 508.4 (cap.enter-attacking), 509.1b (cap.restrictions), 510.4 (cap.first-and-double-strike), 511 (cap.turn-structure), 513.1 (cap.phase-and-step-triggers), 601.2d (cap.divided-effects), 603.10 (cap.leaves-battlefield-triggers), 603.2 (cap.closed-events-with-causes), 603.2d (cap.trigger-doubling), 603.6c (cap.leaves-battlefield-triggers), 603.7 (cap.delayed-triggers), 605.1a (cap.sacrifice-self-mana-cost), 605.1b (cap.triggered-mana-abilities), 605.4a (cap.triggered-mana-abilities), 606 (cap.planeswalkers), 607 (cap.face-down-exile), 608.2d (cap.graveyard-recursion), 608.2d (cap.pending-decisions), 608.2d (cap.resolution-payments), 608.2d (cap.unless-pays-choices), 609 (cap.effect-handler-registry), 610.3 (cap.exile-until-source-leaves), 611 (cap.layer-system), 611.2a (cap.until-end-of-turn-effects), 612 (cap.text-changing), 613.1b (cap.control-change), 613.1c (cap.text-changing), 613.1d (cap.type-changing), 613.1e (cap.color-changing), 613.7 (cap.object-identity), 614.1a (cap.mana-replacement), 614.8 (cap.regeneration), 615 (cap.replacement-pipeline), 616 (cap.replacement-pipeline), 700.1 (cap.closed-events-with-causes), 700.2 (cap.modal-spells), 701.14 (cap.creature-sourced-damage), 701.19 (cap.regeneration), 701.40 (cap.face-down-permanents), 701.57 (cap.cast-during-resolution), 702.10 (cap.haste), 702.11 (cap.hexproof-and-ward), 702.111 (cap.menace), 702.139 (cap.companion), 702.14 (cap.restrictions), 702.15 (cap.lifelink), 702.16 (cap.protection), 702.18 (cap.hexproof-and-ward), 702.184 (cap.station), 702.19 (cap.trample), 702.2 (cap.deathtouch), 702.21 (cap.hexproof-and-ward), 702.26 (cap.phasing), 702.34 (cap.play-from-graveyard), 702.4 (cap.first-and-double-strike), 702.5 (cap.player-auras), 702.51 (cap.mana-payment-substitutes), 702.6 (cap.equipment), 702.66 (cap.mana-payment-substitutes), 702.7 (cap.first-and-double-strike), 702.8 (cap.flash-and-timing-permissions), 702.85 (cap.cast-during-resolution), 707 (cap.copying), 708 (cap.face-down-permanents), 709 (cap.split-and-adventure-cards), 712 (cap.double-faced-cards), 715 (cap.sagas), 716 (cap.split-and-adventure-cards), 722 (cap.station), 726 (cap.monarch), 903.9b (cap.commander-zone-replacement).

**Lane R2, round 2 (2026-11-30), three fresh independent general-purpose subagents reading lines of the owner's edition, numbers only.** The resample was every rule-tagged test in the seven classes holding a round 1 disagreement (109 tests) plus the next 30 rule-tagged tests by the same digest order (139 in all). Disagreements: 0 of 139, under the threshold of 3. The reviewers listed optional nits (peripheral numbers that could be added, or a parent where a letter would also fit); none names a wrong number or a missing central rule, so none was applied. **R2 closeout:** no material findings remain. The tagging agents' and reviewers' scratch files stayed outside the repository; a lookup helper that printed rules lines was deleted.

**Lane R3, round 2 (2026-11-30), a fresh independent general-purpose subagent, read-only, the whole diff from `23fbdd7f` and its commit messages after the retag.** It confirmed every changed engine line is an attribute line except the one comment; the fixture text is still invented; nothing fetches a source; no local path is committed; and the new evidence gives numbers, counts, the digest, the date, test names, capability ids, and plain game terms without quoting or paraphrasing rules text. Findings: no material, 2 minor, both fixed: the corrected comment now says what the test asserts rather than wording close to the rule's, and two evidence sentences about 614.1c and 614.1d are worded around what the tests assert. **R3 closeout:** no material findings remain.

**Final validation (2026-11-30), at `1337ebf6`.** `pnpm validate` passed in every lane in 9 min 44 s of wall-clock time; `pnpm check:naming`, `pnpm run check:docs`, `pnpm run check:openspec`, and `pnpm exec openspec validate index-rules-tests-by-number --strict` passed. The delta adds one requirement and modifies none, so the sync appends "Rule-Indexed Behavior Tests And Local Rules Anchor Check" to the `mtg-rules-capabilities` main spec and leaves the requirements entry 1 synced, and "Behavioral Test Specification" that entry 3 modifies, as they are.
