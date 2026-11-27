## TL;DR

This change runs an architectural analysis of the rules library and stops at a decision record and a sequenced roadmap. It writes no engine code. Three tracks run in parallel: an engine assessment, an open-source comparison, and a check that the seed's `edhrec_rank` agrees with EDHREC's own staple lists. The ranking of capability work by Commander staples unlocked per unit of effort follows from the reviewed assessment and the passed check, and the target architecture follows from all three. The change is transient: its delta never syncs, and it archives with `--skip-specs`. Its enduring outputs are decision record 0005 and the archived analysis. After the owner's revision of 2026-11-27, the roadmap is also grouped into deck-playability milestones: four Commander precons, picked by how often their commanders are played, define when a full playtest table becomes playable. The roadmap also says how progress is tracked and how each follow-up's actual results feed back into the plan (Decisions 16 and 17).

## Context

**The library today.** `src/backend/Grimoire.GameRules` (about 11,800 lines) is a pure, immutable-record kernel at engine version `rules-engine-1`. A first survey on 2026-11-25, partly confirmed by plan review, found the following; the assessment verifies every number it uses (Decision 3):

- One `GameState` partial record over 21 files, one action dispatcher (`Engine/RulesEngine.cs`, 13 action strings), and a canonical SHA-256 state hash with an event hash chain.
- Card behavior as data: 27 sealed effect records and 4 ability records (`Capabilities/CapabilityEffects.cs`, `CapabilityAbilities.cs`), executed by the `ApplyStackEffect` switch in `Engine/GameState.ResolutionEffects.cs`. A new effect kind also touches the schema validator, effect naming, target-kind mapping (duplicated in `GameState.Targets.cs` and `GameState.Activation.cs`), resolution failure, and state-based-action checks.
- 113 exact-name cards in 10 exact-name provider classes plus `InitialCapabilities`, spread over three files, plus four pattern providers (`Capabilities/Providers/`), with binary support status and closed code sets enforced by `tests/Grimoire.GameRules.Tests/CodeSets/`.
- Absent: layers and timestamps (power and toughness are summed ad hoc in `Engine/GameState.Modifiers.cs`), replacement and prevention (commander zone replacement defers with `commander_replacement_required`), triggers other than a permanent's own entry, tokens, counters, multi-target, multiple blockers, first strike and trample, and the cleanup step.
- Flat boolean characteristics on `GameObject`, keyword lists repeated in four files, two card names hard-coded in engine logic (`Engine/GameState.Resolution.cs`), and an event list that grows inside state.
- Formats: `Engine/Format.cs` is a small record that only Commander uses, and Commander-specific logic is spread across many engine files.
- Three explicit performance budgets in `tests/Grimoire.GameRules.Tests/Performance/PerformanceBudgetTests.cs` (new game 25 ms p95, decision step 5 ms p95, replay of 1,000 actions 2 s).

**Staple data already in the repository.** The committed seed `src/catalog-seed/mtg/default_cards_seed.json.gz` (Scryfall `default_cards`, source updated 2026-06-01, 37,474 Oracle cards, 114,166 prints) carries `edhrec_rank` on 99,682 prints and `game_changer` on 496 prints (53 Oracle cards). 30,969 Oracle cards are Commander-legal, 30,901 of them ranked, with no disagreement between prints of one card and no tied ranks. Raw top ranks are Sol Ring, Command Tower, and Arcane Signet. Scryfall is the accepted catalog source under decision record 0001. Decompressed, the seed is about 538 million characters, past Node's maximum string length, so any Node reader must stream it (Decision 8).

**A preliminary look.** While drafting on 2026-11-25, this planning session read EDHREC's top-cards page once with an automated web tool. Nothing from it is stored, and its result does not justify any threshold here. It showed most of EDHREC's top 40 nonland cards inside the seed's top 100, with the misses mostly color-restricted mana rocks.

**Terms.** EDHREC's terms grant a personal, noncommercial license, bar automated agents and scripts that send requests to the site, and bar copying or republishing site content. The owner decided on 2026-11-25 that an agent may read a handful of EDHREC's public pages for this one validation check, since that is a lookup, not scraping; the limits are in Decision 5. Scryfall's documentation pages refused an automated fetch with HTTP 403, so the owner reads them (task 4.1) rather than an agent working around the refusal.

**Open-source engines.** Licenses read from each repository on 2026-11-25: Forge (`Card-Forge/forge`) GPL-3.0, active; XMage (`magefree/mage`) MIT, active; Magarena (`magarena/magarena`) GPL-3.0, last push April 2023; Cockatrice (`Cockatrice/Cockatrice`) GPL-2.0, active, a game client without rules enforcement; Wagic (`WagicProject/wagic`) license not detected by GitHub, to be read from its license file. MTG Arena's rules engine is closed source; only its public engineering articles may be used.

**Related work.**

- `surface-card-interactions` (active, plan only): closed event-type set, cause attribution on every event, recorded damage and life-loss origins, interaction signatures and profiles; moves the engine to `rules-engine-2`.
- `close-commander-playtest-gaps` (in progress in another session's worktree, with uncommitted engine edits): a pending commander command-zone choice after a state-based death (`CommanderState.ZoneChoices`, action `choose_commander_zone`), AI combat, and AI policy v2; also moves the engine to `rules-engine-2`.
- The playtester (archived `migrate-commander-playtesting`) runs every game through `RulesEngine`, fingerprints with `CanonicalHash`, breaks AI ties with `SeededRank`, and pins 24 seeded walks in `tests/Fixtures/playtest/walks/walks.json`.

**Constraints.** OpenSpec is the only planning authority; the retired planning corpus is not cited. Decision record 0002 forbids storing or redistributing verbatim Comprehensive Rules text. `grimoire-app` holds the owner's data and is never touched. Decision records link only main specs, archived changes, other records, and the index, never an active change, and `pnpm check:docs` accepts only `Accepted` or `Superseded` as a record's status. Every worktree shares the `grimoire-validate` Compose project and its `grimoire-validate:local` image (`scripts/stack/stack.mjs`).

## Goals / Non-Goals

**Goals:**

- A verified, file-anchored picture of the library and where it strains as coverage grows toward all cards and all formats.
- Design lessons from open-source engines, with licenses recorded and nothing borrowed.
- A staple measure the owner can trust, shown to correlate with EDHREC before use.
- A reproducible ranking of capability work by Commander staples unlocked per unit of effort.
- A target architecture sequenced into bounded follow-up changes, and a decision record the owner accepts or rejects.
- Deck-playability milestones that tell the owner when real decks become playable, long before full card coverage (Decision 16).
- A way to track progress over a long roadmap from the engine's own reports, and a loop that feeds each follow-up's actual cost and findings back into the plan (Decision 17).

**Non-Goals:**

- Any change to the library, its tests, the server, the frontend, the schema, OpenAPI, CI, or main specs.
- Prototype or spike code. The owner chose analysis, decision record, and roadmap only.
- Drafting the follow-up changes. Each is proposed after this change archives.
- A ranked list for formats other than Commander. The assessment and architecture do cover how formats are modeled (Decision 9, area 14); the ranking method notes what another format would need (a vetted play-rate source with acceptable terms) and stops there.
- A third-party library, tool, or engine as a dependency, a test oracle, or a differential-testing harness.
- Scraping, crawling, or bulk access to `edhrec.com` beyond the few page reads of Decision 5, and any storage of EDHREC data in Git.

## Decisions

### Decision 1: Deliverables Live In The Change, Rationale In A Decision Record

Analysis outputs are change-scoped evidence, so they live in this change and move to its archive, which is authentic structured history. The direction they support is a costly choice, so it also gets a decision record once the owner accepts it.

| ID | Deliverable | Path (under the change unless noted) | Owner track |
| --- | --- | --- | --- |
| D0 | Index, pinned commits, and input digests | `analysis/README.md`, `analysis/inputs.json` | Orchestrator |
| D1 | Engine assessment | `analysis/engine-assessment.md` | A |
| D2 | Capability taxonomy with efforts and prerequisites | `analysis/capability-taxonomy.json` | A drafts, D finalizes |
| D3 | Open-source comparison matrix | `analysis/open-source-comparison.md` | B |
| D4 | Staple-source validation | `analysis/staple-source-validation.md` | C |
| D5 | Staple-to-capability mapping | `analysis/staple-capability-map.json` | D |
| D6 | Analysis script | `analysis/tools/staple-coverage.mjs` | C writes the gate modes, D the extract and rank modes, F the deck-extract and deck modes |
| D7 | Support extract, ranked list, and method | `analysis/staple-support.json`, `analysis/staple-coverage.json`, `analysis/staple-coverage.md` | D |
| D8 | Target architecture and roadmap | `analysis/target-architecture.md` | E |
| D9 | Decision record | drafted as `analysis/decision-record-draft.md`; on acceptance, `docs/decisions/0005-rules-engine-architecture-direction.md` and its row in `docs/decisions/decision-index.md` | E |
| D10 | Milestone decks, deck support, deck mapping, and deck milestones | `analysis/milestone-decks.json`, `analysis/deck-support.json`, `analysis/deck-capability-map.json`, `analysis/deck-milestones.json`, `analysis/deck-milestones.md` | F |

Analysis documents cite repository files as code-formatted paths, not relative links, because relative links break when the folder moves into the archive. External `https:` links are fine.

Alternative rejected: current documents under `docs/` for the analysis itself. They would need upkeep as the engine changes and would compete with main specs as authority.

### Decision 2: One Pinned Baseline, With A Refresh Rule

The assessment pins the integration-branch commit it reads (recorded in D0; `8d3548d9` at drafting). If `close-commander-playtest-gaps` or `surface-card-interactions` merges into the integration branch before the assessment's review (task 3.6), the orchestrator merges the integration branch into `plan/analyze-rules-engine-architecture`, the sections that change touches (state-based actions, commander zone, events, choices, engine version) are re-read at the newer commit, and both commits are recorded. Merges after that review are noted in D8 as known deltas and do not reopen D1. The coverage report (task 6.1) is generated at the same pinned commit as D1's final pin.

### Decision 3: Assessment Method

D1 has one section per topic in "Repo-grounded engine assessment", including format and variant modeling. Each section states current behavior with file and line or member citations, what is absent, and the growth dimensions it strains under: card count, mechanic count, interaction count between mechanics, game length, and format count. The survey findings in Context are leads, not evidence.

D1 ends with:

- a **touch-point table**: for each kind of addition (new effect kind, new keyword, new trigger event, new target requirement, new action type, new card, new format), the files and members it must edit today;
- a **strain ranking**: each strain point with its trigger, its severity (blocks a capability, multiplies effort per card, or degrades performance), and its anchor;
- **performance baselines** from `dotnet test --project tests/Grimoire.GameRules.Tests -c Release --explicit only --parallel none --max-threads 1 --show-live-output on --output detailed --filter-namespace '*Performance*'` on an idle machine, recording machine, runtime, repetitions, and percentiles; plus a short reasoned projection of which costs grow with board size, event count, or continuous-effect count.

Comprehensive Rules are cited by rule number only (for example 613 for layers, 614 to 616 for replacement and prevention, 603 for triggers, 400.7 for new objects, 903 for Commander).

### Decision 4: Open-Source Survey Scope And Clean-Room Rules

**Projects.** Forge, XMage, Magarena, Cockatrice (card database and rules modeling only; it does not enforce rules), Wagic, MTG Arena's rules engine from its public engineering articles, and research engines found by a time-boxed search (two hours) for open-source Magic simulators or reinforcement-learning environments. A research engine is included only if its license is OSI-approved and recorded; otherwise it is listed as excluded with the reason.

**Dimensions.** One matrix row per project, one column per dimension: state model and mutability; event model; stack and priority; continuous effects and layers, including dependency handling; replacement and prevention, including ordering and self-replacement; triggers, including detection, queueing, APNAP ordering, and leaves-the-battlefield look-back; card definition approach (code per card, data DSL, or text compiler) and how many cards it covers; format and variant modeling; rules-coverage tracking and testing; determinism and replay; AI coupling; performance approach; license; activity. Each project also gets a short narrative of the ideas worth borrowing and the ones to avoid.

**Depth.** Per project: its architecture documents and wiki, the core classes or files for each dimension, and two worked card examples (one static anthem effect, one replacement effect) to see how definitions and engine meet. No exhaustive reading.

**Clean room.** Notes are written in the analysis's own words. No code, card script, grammar file, or data file is copied, translated, or vendored, even in part, and no card-script corpus (for example Forge's) is used as input to Grimoire's card definitions. Quotations stay under 15 words, attributed, and at most one per project. Links point to the projects' own repositories or pages. Nothing is added to any package manifest, lockfile, project file, or submodule.

### Decision 5: Staple-Source Gate

**Sample.** Four EDHREC pages the owner named (owner decisions, 2026-11-25 and 2026-11-27), each in its default time window, which D4 records:

| Page | URL | Sample taken |
| --- | --- | --- |
| Top cards | `https://edhrec.com/top` | the top 100 nonland cards, or every nonland card shown if fewer (at least 40); any land shown is set aside |
| Top lands | `https://edhrec.com/lands` | the top 20 nonbasic lands |
| Top mana rocks | `https://edhrec.com/mana-rocks` | the top 30 mana rocks, or every one shown if fewer |
| Top commanders | `https://edhrec.com/commanders` | the top 50 commanders |

An agent collects it at the owner's direction by reading those four pages, each once, in the in-app browser, and no other EDHREC page. No script, crawler, JSON endpoint, or bulk export is used. Requests the page itself makes during normal scrolling or clicking "load more" are fine; the agent never calls an endpoint directly, never runs `fetch` in the page, never reads network response bodies, and reads the list with page-text extraction only. It logs each page load (URL and time) in D4. If the site shows a CAPTCHA, a bot challenge, a 403, or a rate-limit page, the agent stops at once, does not retry, solve the challenge, or switch tools, and the owner collects the rest of the sample by typing or pasting it into the same file; D4 records which route was used. The agent saves the visible card names, positions, and inclusion figures into an ignored file under `.tmp/analysis/`, one section per page: a `## <URL>` header line, then one row per card as `position<TAB>name<TAB>figures`; D6's gate mode parses that layout. The file is never committed. D4 records the URLs, the access date, the window, the sample sizes, the sample file's SHA-256, the statistics, and at most 20 named cards as examples.

**Variants.** Both are computed by D6 from seed data only, over the universe of Decision 6.

- **V1, raw rank:** ascending `edhrec_rank`.
- **V2, eligibility-adjusted rank:** score = (1 / rank) / s(I), where I is the card's color identity and s(I) = Σ w(c) over ranked commanders c whose color identity contains I, divided by Σ w(c) over all ranked commanders, with w(c) = 1 / rank(c). A commander is a Commander-legal card that is a legendary creature or whose text says it can be your commander. Partner and background pairs are counted as single commanders; D4 states this bias. Order by score descending, then raw rank, then Oracle ID. This approximates EDHREC's inclusion rate (decks that play a card over decks that could) with rank-weighted commander popularity as the denominator and a Zipf proxy for deck count.

**Honest provenance of the cutoffs.** The variants, the 260-card cut, and the thresholds below were chosen after the disclosed 40-card preliminary look, but before the owner's sample exists. D4 says so.

**Measures**, for each variant, against the nonland sample:

- recall: the share of the sample within the variant's top 260 nonland cards (the nonland part of the staple list, Decision 6);
- Spearman correlation over the whole sample between EDHREC position and the variant's position, where a sampled card outside the variant's top 260 takes position 261 (ties averaged);
- two-way overlap: the share of the sample in the variant's top 100 nonland cards, and the share of the variant's top 100 in the sample, when the sample has 100 cards.

Land recall: the share of the land sample within the variant's top 40 nonbasic lands.

Two diagnostics, reported for each variant but not part of the pass rule:

- **Mana rocks:** recall of the rock sample within the variant's top 260 nonland cards, and Spearman correlation over the rock sample between EDHREC position and the variant's nonland position, with rocks outside its top 260 at 261, ties averaged. This shows directly whether the variant under-ranks color-restricted rocks, the bias the preliminary look suggested.
- **Commanders:** Spearman correlation between EDHREC's commander order and the seed's raw rank order over the sampled commanders that are ranked in the seed. This tests V2's assumption that a commander's seed rank tracks how often it is played; below 0.5, D4 says V2's weights are unreliable, and if V2 is the variant that passes, the owner decides at task 4.5 whether to accept it.

**Thresholds.** A variant passes when recall is at least 0.90, Spearman correlation is at least 0.5, and land recall is at least 0.90. V1 is preferred when both pass. All measures, including the overlaps and both diagnostics, are shown to the owner at task 4.5 whatever the result.

**Failure.** If neither variant passes, D4 offers the owner three options: use the better variant with its bias documented, refresh the seed through its own change and retest, or name another source, which then needs its own terms review. No ranked list is produced until the owner chooses (task 4.5).

### Decision 6: Staple Universe, List, And Support Today

- **Universe:** Commander-legal Oracle cards in the committed seed with an `edhrec_rank`, excluding cards whose type line contains both `Basic` and `Land`. An Oracle card's rank is the minimum over its prints.
- **Staple list:** the accepted variant's top 260 nonland cards plus its top 40 nonbasic lands: 300 cards. The size covers the shared core of most Commander decks while keeping hand mapping tractable; extending it later needs only more mapping rows. D6 computes the list; the accepted variant is a pinned input in `analysis/inputs.json`.
- **Annotations:** each staple carries its `game_changer` flag, its support status, and the coverage report's classifier requirement codes.
- **Support today:** from the read-only catalog coverage report, generated in the shared `grimoire-validate` project with these guards:
  1. `pnpm status --profile validate` first. If another session's containers are running, wait and do not reset or take over the project. If `migrate` refuses an existing `grimoire-validate` volume left by another branch, ask the owner before running `pnpm reset --profile validate`.
  2. From this worktree, at the pinned commit, run `pnpm catalog:bootstrap --profile validate`, then `pnpm playtest:coverage --profile validate --commander-catalog --json .tmp/analysis/commander-catalog-coverage.json` without `--no-build`, so the image is rebuilt from this worktree immediately before the report runs.
  3. Record `docker image inspect grimoire-validate:local --format '{{.Id}}'` right after the bootstrap and again right after the report. Both builds come from this worktree's unchanged files, so the IDs must match; a different ID means another session's build got in between, so discard the report and rerun. After two mismatches with no other session active, record both IDs and ask the owner instead of looping. The report's capability version (`initial-capabilities-v1` today) is recorded too, but it is a fixed string and cannot prove which code built the image.
  4. Stop the containers this run started with `pnpm stop --profile validate`.
  Catalog mode needs no ruleset or banlist. D6 reads the full report, records its SHA-256 in `analysis/inputs.json`, and writes the 300-row extract `analysis/staple-support.json` (Oracle ID, name, support status, requirement codes), which is committed and is the ranking's support input, so the archived analysis reruns without the stack.

### Decision 7: Capability Taxonomy

D2 is a closed list of engine capabilities. Each entry has a stable ID, a one-line definition in Grimoire's own words, its Comprehensive Rules anchors by number, its prerequisites, its effort (Decision 8), and whether it is present today. Framework capabilities (for example a general trigger system or a layer system) are entries too, so mechanics that need them list them as prerequisites. Prerequisites form an acyclic graph, which D6 checks.

The starting list, which track A refines with reasons recorded in D1: present today: mana abilities, basic casting and costs, commander tax, simple activated abilities, self-entry triggers, fixed card draw, library search to battlefield or hand, single-target destroy and exile, counterspells, sweepers, simple Auras, enters-tapped lands, the implemented combat keywords. Frameworks: closed event model with causes (from `surface-card-interactions`), general triggered abilities, delayed triggers, layer system with timestamps and dependencies, replacement and prevention pipeline, pending player decisions, full turn structure with combat damage steps, object identity across zones, characteristic model (types, subtypes, keywords as closed sets). Mechanics: tokens, counters, multi-target and divided effects, modal spells, X costs, alternative and additional costs, static anthems, ability granting, type changing, control change, copying, protection, hexproof and ward, equipment, planeswalkers, double-faced cards, sagas, graveyard recursion, playing from exile, extra turns and phases, flash and timing permissions, restrictions (cannot attack, block, or cast), advanced combat keywords (first strike, double strike, trample, deathtouch, lifelink, menace, vigilance, haste), multiple blockers, sacrifice outlets, and full commander zone replacement.

The taxonomy is distinct from the interaction categories of `surface-card-interactions`: those say what a card does to a game, these say what the engine must be able to do. D1 notes where the two would meet.

### Decision 8: Effort Scale, Mapping, Ranking, And The Script

**Effort points.** Each capability's effort assumes its prerequisites are already in place, so no framework work is counted twice. Mechanics are estimated against the current code plus their prerequisites; frameworks against a minimal design.

| Points | Anchor |
| --- | --- |
| 1 | A new parameter value or variant in an existing effect record and its dispatch |
| 2 | A new effect record in an existing family: schema, dispatch, naming, tests |
| 3 | A new family that touches targets, costs, or legal actions |
| 5 | A new subsystem slice inside existing structure (for example tokens without copying) |
| 8 | A new rules subsystem with new state (for example counters and their interactions) |
| 13 | A rules framework (for example general triggers or the layer system) |
| 21 | A framework that reshapes the state model or every transition (for example replacement and prevention) |

Per-card authoring cost is not ranked, because it is the same for every card under the current model; D8 addresses it as architecture (Decision 9, area 10).

**Mapping.** Each staple in D5 lists the capabilities it needs, or `supported` when `analysis/staple-support.json` marks it supported. The mapper reads the card's Oracle text from the seed and uses the classifier codes as a cross-check, and records a short note for any judgment call. Oracle text is not copied into D5.

**Ranking.** `Done` starts as the capabilities present today. Candidates are the prerequisite closure of each capability not done, plus the closure of each remaining staple's whole requirement set (so a staple needing several capabilities is reachable even when no single one unlocks anything). For each candidate: cost is the sum of effort over its members not yet done; gain is the number of staples newly unlocked (all their requirements done). Pick the highest gain per cost; ties go to lower cost, then to the ordinal-first sorted member ID. Add the candidate to `Done`, record the step (members, cost, cumulative cost, staples unlocked, cumulative coverage of the 300), and repeat until every staple is unlocked or no candidate has gain. Remaining capabilities with no staple gain are listed after, ordered by cost.

**Sensitivity.** Two extra runs beside the unweighted ranking: each staple weighted by 1 / log2(1 + its position within its group, nonland or land, in the staple list), and every framework's effort doubled.

**Script.** `analysis/tools/staple-coverage.mjs` uses only Node built-ins and takes every path as an argument. It reads the gzipped seed as a stream and splits the top-level JSON array into elements with a small tokenizer that tracks depth and string escapes, parsing one card at a time, because the whole seed exceeds Node's maximum string length. Its modes:

- `gate`: computes the universe, V1, V2, and s(I), parses the owner's sample file, and writes the Decision 5 statistics as JSON for D4;
- `extract`: reads the full coverage report and writes `analysis/staple-support.json` for the accepted variant's staple list;
- `rank`: reads only committed inputs (the seed, `analysis/staple-support.json`, D2, and D5, never the full coverage report), checks each one's SHA-256 against `analysis/inputs.json` and refuses on mismatch, checks that D5's Oracle IDs equal the staple list exactly and that D2's prerequisites are acyclic, runs the ranking and both sensitivity runs, and writes `analysis/staple-coverage.json`.

Pinned inputs in `analysis/inputs.json`: the seed's SHA-256 and manifest fields, the pinned commit, the accepted variant, and the SHA-256 of D2, D5, and `analysis/staple-support.json`. The full coverage report's SHA-256, capability version, and image IDs are kept there as a record of how the extract was made; `rank` does not need the report. Output is JSON with sorted keys, fixed order, LF endings, and no timestamps. Running `rank` twice must give byte-identical output. The script is evidence tooling for this change, not a repository script: it is not wired into `package.json` or CI.

### Decision 9: Target Architecture Questions

D8 answers each area with current state (from D1), options (including what the surveyed projects do, from D3), a recommendation, cost in effort points, the staples it unlocks (from D7), risks, and an invariant check against the library's rules: purity and determinism, replay bound to the bundle digest, closed typed rules outcomes, a versioned engine for every behavior change, and support never inferred from Oracle text, a family name, or registry membership alone. Areas:

1. Effect and ability execution: today's central switch with parallel per-kind switches, against one handler per effect kind that owns schema, execution, targeting, naming, and signature, against a data DSL compiled to closed records.
2. Continuous effects: a layer system per rule 613 with timestamps, dependencies, and computed characteristics, and how it is cached and hashed.
3. Replacement and prevention per rules 614 to 616, including the general case of commander zone replacement.
4. An event dispatch and trigger system per rule 603, built on the closed events and causes of `surface-card-interactions`.
5. The characteristic model: typed closed sets for types, subtypes, keywords, and colors instead of flat booleans.
6. Targeting: multiple, any-number, and divided targets, and modes.
7. Pending player decisions as first-class state, generalizing `close-commander-playtest-gaps`' `ZoneChoices`.
8. Turn structure: real steps, combat damage steps, cleanup and hand size.
9. Objects: tokens, counters, copies, double-faced cards, and new-object identity on zone change.
10. Card authoring and support at about 31,000 cards: exact-name C# records, a hand-authored data DSL, or an Oracle-text compiler whose output a person reviews and authors as a closed shape; how support stays unsupported-by-default and closed-schema; per-capability coverage tracking linked to rule numbers. After the owner's direction at task 8.4 (Resolved Questions), this area recommends an Oracle-text parser. The parser compiles each card into the closed records the engine runs. It also provides an overlay that explains how each part of a card's Oracle text maps to effects, capabilities, and rule numbers. A card's support is defined by the intersection of two kinds of test coverage: parser coverage, and engine coverage of the result when the card is played. Support is still never inferred from Oracle text alone.
11. State growth and performance: the event list inside state, full-state hashing per step, and incremental options.
12. Engine versioning under frequent capability changes, and its effect on the playtester's walks.
13. Testing at scale: per-card scenarios, rule-number-indexed behavior tests, and property tests. Differential testing against a third-party engine is out of scope (Non-Goals). This area also answers the owner's suggestion of 2026-11-27: a local rules reference, possibly parsed into a tree. It says how the existing rules ingestion (decision record 0002) already stores rule numbers and structure without verbatim text, and whether capability anchors and rule-indexed tests should check against that local copy instead of a web page.
14. Formats and variants: deck construction and zone rules, two-player and multiplayer games, starting life and hand rules, and gathering Commander-specific logic behind a format boundary so another format can be added without editing Commander paths.

15. Progress tracking and the learning loop (Decision 17).

The **roadmap** in D8 lists follow-up changes in order and groups them into the deck milestones of Decision 16. Each entry gives its proposed name, scope, prerequisites, the main-spec requirements it would add or modify, engine-version effect, effect on the 24 seeded walks and the performance budgets, staples unlocked (cumulative), milestone decks made playable (cumulative), the milestone it belongs to, effort, the evidence its change must record (Decision 17), and relation to the two active changes. Each must be small enough for one bounded change with its own plan review.

**Sequencing rule.** Structural changes that unlock no staple by themselves (for example areas 1, 5, 10, and 11) are placed by one of two routes, and D8 says which for each: either the change enters D2 as a prerequisite of the capabilities whose touch points or per-card cost it reduces, so the ranking places it, or it goes immediately before the first ranked step it makes cheaper, with the saving stated. Wherever D8's order differs from D7's ranking, D8 gives the reason. D8 presents two candidate orders: D7's staple order, and D10's deck-first order. For each, it states the trade: which staples are delayed and by how many points, and how many steps sooner each deck becomes playable. It may recommend a blend. The owner picks at task 8.4.

### Decision 10: Fit With Existing Work

- `surface-card-interactions` is treated as the likely first framework step, because triggers and replacement both need closed, caused events. D8 confirms or argues against that order and says whether its interaction signatures should share vocabulary with the taxonomy.
- `close-commander-playtest-gaps` provides the first pending-decision state and the first command-zone choice; D8 says whether area 7 generalizes it or replaces it, and what remains for area 3.
- Both active changes claim `rules-engine-2`. Their designs already handle which lands second. The roadmap names engine-version effects relative to whatever version is current when each follow-up is proposed, not absolute numbers.
- Every roadmap entry that changes rules behavior states its effect on the playtester's seeded walks, AI policy version, fingerprints, and performance budgets.

### Decision 11: Decision Record 0005

Drafted as `analysis/decision-record-draft.md` and reviewed there. Only after the owner accepts it is it written to `docs/decisions/0005-rules-engine-architecture-direction.md` with `Status: Accepted` and `Current state: Not current`, and its index row added. If the owner rejects it, the draft stays in the analysis with the reason and no record is written.

- Title: "Rules engine architecture direction".
- `## Becomes Current When` names, in plain text, the set of roadmap changes that together make the direction real (the framework changes the record's decision depends on), not merely the first one.
- `Related` lists the `mtg-rules-capabilities` requirement anchors the direction bears on (at least "Explicit Partial Conformance And Unsupported Behavior", "Verified Typed Primitives And Authored Provider Coverage", and "Target Replay And Kernel Contract Versioning"). The archive commit adds a link to this change's archived `analysis/target-architecture.md`. Decision records 0001 and 0002 are named in the body.
- It holds context, the direction chosen and its main alternatives, and consequences, with no tasks or requirements. Its headings avoid the naming checker's banned terms (`scripts/naming/terms.json`).
- If another change takes number 0005 first, it takes the next free number and every reference moves with it.

### Decision 12: Tracks, Ownership, And Concurrency

| Track | Writes | Starts after | Parallel with |
| --- | --- | --- | --- |
| A Assessment | D1, draft D2 | task 1.4 | B, C |
| B Open-source survey | D3 | task 1.4 | A, C |
| C Staple-source gate | D4, D6 gate mode, `.tmp/analysis/` | task 1.4 | A, B |
| D Ranking | D2 final, D5, D6 extract and rank modes, D7 | tasks 3.6 and 4.6 | none |
| F Deck milestones | D10, D6 `deck-extract` and `deck` modes, D2 edits and the D7 regeneration they cause, `.tmp/analysis/mtgjson/` and `.tmp/analysis/precon-sample.txt` | task 7.1 | none |
| E Architecture | D8, D9 draft, then D9 record | tasks 5.6 and 7.6 | none |
| Orchestrator | D0, `tasks.md`, this design's evidence sections, commits | none | all |

Tracks A, B, and C have disjoint write scopes and may run as concurrent contributors. D6 is one file: track C writes it and commits it at task 4.6, track D extends it only after that commit, and track F only after task 6.7, so it never has two writers. Only the orchestrator edits `tasks.md`, this design, and D0, and only the orchestrator commits. Each track's deliverable is committed with its review evidence and the checkboxes of its section in one commit, as the review task in each section names.

### Decision 13: Validation

- `pnpm exec openspec validate analyze-rules-engine-architecture --strict` and `pnpm run check:openspec` after every commit that touches the change.
- `pnpm run check:docs` and `pnpm check:naming` before every commit.
- `git diff --name-only $(git merge-base main HEAD)...HEAD` shows only the paths the spec allows.
- A search of the change's diff for absolute local paths and for long passages that read like rules text.
- D6 `rank` run twice with identical SHA-256, recorded in D0.
- D6 `deck` run twice with identical SHA-256, recorded in D10.
- `pnpm validate` is not required: no backend, frontend, or stack file changes. The checks above cover every file type the change writes.

### Decision 14: Reviews

- **Plan review** (task 1.2): independent review of the whole artifact set before apply, repeated after material fixes until none remain.
- **Implementation and evidence review**, one lane per concern, each fixed and rereviewed to closure:
  - R1 assessment accuracy (task 3.6): checks at least 25 citations in D1 against the pinned commit, the performance record, and the draft D2.
  - R2 clean room and terms: first passes on D4 and D6's gate mode (task 4.6) and on D3 (task 5.6) against Decisions 4 and 5; a final pass on the whole diff (task 9.1) against the write scope and decision record 0002.
  - R3 reproducibility (task 6.7): reruns D6 `rank`, checks digests, reviews the final D2 and its change log from the draft, and remaps a sample of 30 staples (the 30 whose SHA-256 of Oracle ID sorts first). A disagreement is a staple whose mapped capability set differs; more than 3 disagreements send D5 back for remapping and a new sample.
  - R3, deck pass (task 7.6), best effort per the owner's decision of 2026-11-27: reruns D6 `deck` twice and checks digests, diffs any regenerated D7 step list against the version closed at task 6.7, and remaps a spot-check of 20 mapped deck cards (the 20 whose SHA-256 of Oracle ID sorts first). Each difference is adjudicated and fixed; there is no remap threshold.
  - R2 also checks the precon read and download log, and the terms record, against Decision 16 at task 7.6.
  - R4 broad architecture review of D8 and the D9 draft (task 8.3) against D1, D3, D7, D10, and the library's invariants.
- Owner gates: plan approval (task 1.4), the gate result (task 4.5), approval of the 2026-11-27 revision (task 7.1), a precon shortfall or a terms bar if either arises (task 7.2), and acceptance of D8 and D9 with the choice of roadmap order (task 8.4).

### Decision 15: Transient Archive

The `rules-engine-analysis-contract` delta governs only this analysis. The whole change is declared transient: it archives with `pnpm exec openspec archive analyze-rules-engine-architecture --skip-specs`, and the archive move, the decision record's archive link, and the final evidence are one commit.

### Decision 16: Deck-Playability Milestones From Commander Precons

The owner chose (2026-11-27) Commander precons as the milestone decks.

**Playable.** A deck is playable when it would pass the playtester's readiness gate. That takes three conditions:
- every card is supported under the library's support model, meaning the capabilities are present and the card's own definition is authored;
- the deck is Commander-legal per the seed's `legalities`, so it has no banned card. The seed stands in for the ingested banlist snapshot the gate checks; the two can differ, and D10 says so;
- its commander, or commander pairing, passes current deck construction (`deck-management-and-import`, "Commander Construction, Command-Zone Separation, And Banlist Readiness").

The four-seat table needs four deck records, not four different lists. So milestone M1, the first precon playable, already allows a four-seat mirror game. M4, all four playable, is a full table of different precons. D10 counts the per-card authoring apart from capabilities.

**Selection.** Four precons:
1. Walk the 46 sampled EDHREC commanders in the ignored sample's order (Decision 5). No EDHREC page is read again.
2. Find each commander's candidate product in the seed. Of its prints in sets of `set_type` `commander` with `reprint` false, take the first by `released_at`, then by set code. A commander with no such print is skipped. This misses precons whose sets have another `set_type`, such as the `draft_innovation` and `masters` Commander products. D10 states that gap.
3. Find that product's decks in MTGJSON's deck index (`DeckList.json`, matched by set code). The deck file of that product that lists the commander in its `commander` field qualifies it. The walk order is checked by review, not by the script: `deck-extract` re-checks each pick but does not recompute the walk.
4. Skip the commander, and say why in D10, in any of these cases:
   - no deck file lists it;
   - the deck has a banned card;
   - its pairing fails current deck construction;
   - its color identity matches a deck already picked.
5. Stop at four decks.

If the walk ends with fewer than four decks, D10 records the shortfall, and the owner chooses whether to accept fewer decks or name the rest. The walk also stops where a further download would be needed without a new owner approval.

D10 names only the picked commanders and the skipped ones. It gives no EDHREC positions or counts.

**Source and terms.** MTGJSON's v5 deck files, MIT-licensed and published for programs to use. The owner approved (2026-11-27) downloading exactly the deck index and the four picked decks' files from `mtgjson.com/api/v5/` into the ignored `.tmp/analysis/mtgjson/`, all at MTGJSON version `5.3.0+20261127`. Any further download, for example after a shortfall or a deck swap, needs a new owner approval. D10 credits MTGJSON and cites its own license statement. The orchestrator pins each file's SHA-256 in `analysis/inputs.json`.

The source changed twice during apply, and D10 logs every read and download with its time:
1. **Wizards.** Before any decklist read, the terms check found that Wizards' General Terms (section 2.2(i), updated 2025-12-10) bar agents and scripts from reading its sites. The agent stopped.
2. **mtg.wtf.** The owner then directed that the lists come from a deck-sharing site, falling back to in-app browsing. Archidekt's terms bar automated requests, and its lists are community copies. The agent read the four decks' pages once each on `mtg.wtf`, a card-search site that shows MTGJSON's product data and states no terms. Those reads came before the owner confirmed the site, so they are a recorded deviation. Their transcription, kept ignored, is now only a cross-check.
3. **MTGJSON.** Asked about the source, the owner chose Moxfield. Its terms (section 4c, effective 2026-07-09) bar both automated access and copying by hand. The owner then chose MTGJSON's files.

**The `deck-extract` mode of D6.** It takes the seed, the coverage report, MTGJSON's deck index, and the picked deck files in pick order. It refuses any digest that differs from its pin.

Each card is resolved by its `identifiers.scryfallOracleId`. The Oracle ID must name a seed card that is not of layout `token`, `double_faced_token`, `art_series`, `emblem`, `planar`, `scheme`, or `vanguard`, and whose Commander legality is `legal` or `banned`. The card's name must equal the seed's name for that Oracle ID, or one of its face names. A card that fails either check is unresolved.

Only the `commander` and `mainBoard` sections count; `displayCommander`, `tokens`, `sideBoard`, `planes`, and `schemes` are ignored, and counts are summed by Oracle ID because basics appear as several entries. The mode re-checks every pick: one deck per file, 100 cards counting the commanders, no banned card, a single commander (the script refuses pairings for now; a later deck swap that needs one adds that check first), and distinct color identities. It refuses if any check fails.

It writes two files:
- `analysis/milestone-decks.json`, per picked deck: a deck ID (its pick order, 1 to 4), the product and deck name, MTGJSON's file name and its SHA-256, the commanders, the color identity, and each card's Oracle ID and count, plus every unresolved card with its reason;
- `analysis/deck-support.json`, one entry per distinct deck Oracle ID. Each entry is supported, unsupported with the report's codes, or not in the report with its seed legality. The file carries the report's SHA-256 and capability version.

A deck with an unresolved or banned card is not playable until the input changes. The committed lists hold facts about a published product, with no rules text or Oracle text.

**Mapping.** Each deck card not in D5 and not supported today is mapped in `analysis/deck-capability-map.json`. D5's rules and canonical form apply, and every judgment call gets a note. Deck mapping may add capabilities to D2, logged in D10, and may correct an existing entry. After any D2 edit:
1. the orchestrator re-pins D2;
2. `rank` runs twice;
3. `analysis/staple-coverage.json` is regenerated, with its new SHA-256 recorded;
4. `analysis/staple-coverage.md` is updated: counts, change log, and any moved step.

**The `deck` mode of D6.** It reads only committed, pinned inputs: those of `rank`, plus the milestone decks, the deck support extract, and the deck map. It refuses changed digests. It also checks coverage in a fixed order. Staples take D5, and D5's support status must match the extract. Other supported cards take the extract. The deck map must hold exactly the unsupported deck cards that are not staples. It writes `analysis/deck-milestones.json`, which holds:
- **Per deck:** cards supported today, cards capability-ready, cards blocked, and the absent capability closure with its points.
- **The staple order:**
  - D7's steps, followed by the deck-only capabilities. Those are ordered by the greedy procedure of Decision 8, with gain counted as deck cards unlocked across the four decks, and ties broken by ID.
  - For each deck: the step at which its capabilities are all present, the cumulative points at that step, and the cards still to author.
- **The deck-first order:** at each step, complete the deck with the cheapest remaining closure. Ties go to the deck that brings more staples, then to the lower deck ID. The order lists cumulative points and staples at each deck.

It runs twice with the same SHA-256.

`analysis/deck-milestones.md` explains the method and both orders. It names the first deck reached in each and compares the staple curve under both. D8 presents both orders and the trade between them, and the owner picks at task 8.4.

**Alternatives rejected:**
- The owner's own decks: the decklists would have to come from the `grimoire-app` project.
- Synthetic staple-only decks: no one plays them.
- Precon lists from EDHREC: they would put EDHREC data in Git.
- The publisher's decklist articles, Archidekt, and Moxfield: their terms bar agent reads, or Archidekt's lists are community copies.

### Decision 17: Progress Tracking And The Learning Loop

The roadmap may run for a long time, so D8 area 15 answers how progress is tracked and how lessons flow back. These parts are settled here:

- **Support truth comes from the engine.** Progress counts come only from the library's own coverage report and the committed mappings, never from a hand-kept list. The counts are staples supported, the staple-curve position, milestone decks playable, and catalog cards supported.
- **A maintained home.** The first new follow-up that this roadmap proposes, not an already active change, promotes the D6 tool and its inputs (D2, D5, the deck map, the milestone decks, and the support extracts) into a maintained location outside `openspec/changes/**`. It adds a main-spec requirement in `mtg-rules-capabilities` saying that the tool is rerun and its inputs updated whenever a capability lands. D8 names the location and that requirement. After that, no one edits this change's archived copies.
- **No hand-kept ledger.** OpenSpec governance forbids a bespoke roadmap ledger or parallel checklist. Tracking is the regenerated report plus each follow-up change's own evidence.
- **The current order.** The order of follow-ups not yet proposed lives in the archived D8 until the first checkpoint. After that, it lives in the latest checkpoint's change artifacts, and no document under `docs/` holds it.
- **Per-change evidence.** Each roadmap entry requires its change to record in its design Implementation Evidence:
  - the estimated points from D8;
  - the actual effort, as the points the change would be estimated at in hindsight, plus its commit count;
  - capabilities it added, split, merged, or found unneeded;
  - corrections it made to D5 or the deck map;
  - staples and milestone decks unlocked, predicted against actual;
  - its effect on the performance budgets.
- **Re-plan checkpoints.** At each milestone deck, and at least every three roadmap changes, a checkpoint applies what was learned. It is a task inside the next follow-up change, not a change of its own. The checkpoint:
  1. computes the ratio of actual to estimated points, separately for frameworks and mechanics;
  2. scales the efforts of capabilities not yet built by that ratio and snaps each result to the nearest value on the Decision 8 scale;
  3. folds in the mapping corrections;
  4. reruns `rank` and `deck`;
  5. reorders the follow-ups not yet proposed.

  It may change efforts, mappings, the milestone decks, and order. It may not change the support model, the invariants, or a decision record. Those need their own change.

## Risks / Trade-offs

- [EDHREC's terms bar automated agents and republishing] → The owner accepted a few agent page reads for this one check; four named pages, each read once, no script or data endpoint, the sample stays outside Git, and only statistics are committed (Decision 5).
- [Seed dated 2026-06-01 while EDHREC's window moves] → The gate leaves room for drift; a later seed refresh reruns D6 with new digests.
- [Raw rank under-ranks color-restricted staples] → V2 is registered before the sample exists; the owner decides if neither passes.
- [Cutoffs chosen after a preliminary look] → Said plainly in D4, with every measure shown to the owner.
- [The shared validate project runs another worktree's engine] → Status check, one-sitting run, version check, and stop (Decision 6).
- [GPL source read during the survey] → Clean-room rules, own-words notes, and reviewer lane R2 (Decision 4).
- [Mapping is a judgment call] → Written capability definitions, notes on judgment calls, and the R3 resample.
- [Effort estimates are guesses] → A fixed anchored scale, prerequisites never double-counted, and a sensitivity run with framework estimates doubled.
- [The engine changes while it is analyzed] → Pinned commit and the refresh rule (Decision 2).
- [Analysis grows without end] → Fixed deliverables, a two-hour cap on the research-engine search, per-project reading depth, and a 300-card list.
- [Survey counts in Context are wrong] → They are leads only; D1 verifies every number it uses.
- [Precon decks hold many non-staple cards, so deck mapping is large] → Four decks only; mapping reuses D5; best-effort review with a 20-card spot-check (Decisions 14 and 16).
- [Precon picks drift as EDHREC's order moves] → The pick is fixed by the pinned sample; a re-plan checkpoint may swap a milestone deck (Decision 17).

## Assumption Ledger

| ID | Assumption | Basis | Confidence | If wrong | Retirement trigger |
| --- | --- | --- | --- | --- | --- |
| AS-1 | A 300-card staple list (260 nonland, 40 land) is enough to rank work | Covers the shared core of Commander decks; tractable to map by hand | medium | Extend the list; the script is unchanged | Owner review at task 4.5 or 8.4 |
| AS-2 | V2's rank-weighted eligibility approximates EDHREC inclusion | Fits the shape of the preliminary misses | low | V2 fails the gate; owner chooses | Gate result, task 4.4 |
| AS-3 | Catalog-mode coverage runs on `grimoire-validate` after a seed bootstrap, with no ruleset or banlist | Documented command; plan review read `PlaytestCoverageCommand.cs` | high | Record the refusal and ask the owner | Task 6.1 |
| AS-4 | A Node script inside the change folder is acceptable evidence tooling | Naming checker excludes `openspec/changes/**`; archived `fixtures/` precedent; no CI wiring | high | Move the logic into the report as a documented procedure | Plan review |
| AS-5 | Decision record number 0005 is free | Checked on every branch at plan review | high | Take the next number | Task 8.5 |

## Resolved Questions

- Staple source (owner, 2026-11-25): the seed's `edhrec_rank`, provided it is shown to correlate with EDHREC's staple lists first (Decision 5).
- Depth (owner, 2026-11-25): analysis, decision record, and roadmap; no prototype and no drafted follow-up change.
- Formats (owner, 2026-11-25): Commander only for the first ranked list.
- EDHREC sample (owner, 2026-11-25): an agent may read EDHREC pages for this one check, with the owner collecting by hand only if the site blocks the agent (Decision 5).
- EDHREC pages (owner, 2026-11-27): exactly four, top cards, top commanders, top lands, and top mana rocks (Decision 5).
- Scryfall documentation (owner, 2026-11-27): an agent reads the card-object page once in the in-app browser instead of the owner (task 4.1). The planning-time 403 came from an automated fetch, and the browser read is not a workaround of that refusal.
- Gate outcome (owner, 2026-11-27): after the first run, the owner chose to refresh the seed first. The `refresh-catalog-seed` change landed, and the owner approved merging it into this branch and rerunning the gate on the same sample (task 4.7). The first explanation of the low commander diagnostic was wrong and was corrected in D4.

- Lane R3 standard (owner, 2026-11-27): best effort. After three rounds, the strict remap count was waived (Implementation Evidence). The deck pass uses a spot-check with no threshold (Decision 14).
- Milestone decks (owner, 2026-11-27): group the roadmap into deck-playability milestones in most-played order, track progress over the long run, and feed implementation results back into the plan. Of the owner's decks, Commander precons, or synthetic staple decks, the owner chose Commander precons. The source was settled later (the next entry) (Decisions 16 and 17).
- Precon decklist source (owner, 2026-11-27): Wizards' and Moxfield's terms bar agent reads. After an interim read of `mtg.wtf`, the owner chose MTGJSON's MIT-licensed deck files and approved their download (Decision 16).
- Earlier Wizards page reads (owner, 2026-11-27): before anyone checked Wizards' terms, agents read two MTG Arena engineering articles cited in D3 and the Comprehensive Rules page used for D1's rule-anchor check. Asked whether to keep the work and record the reads or drop the citations, the owner answered: "The rules should be downloaded locally IMO so that they can be referenced with ease... it is also worth considering something like building an AST from it". The work stays as it is, with the reads recorded; the owner's report at task 8.4 confirms this. These reads are a recorded deviation. D8 area 13 answers the suggestion (Decision 9).
- Card support model (owner, 2026-11-27, at task 8.4, before acceptance): the owner asked for the direction to be revised. Verbatim: "I think we need and even want a parser. It would be a value add to be able to provide an overlay of some kind for the oracle text of a given card that explains how it maps to certain effects and rules. The notion of support should be mapped to test coverage for a card from a parser perspective but intersected with the engine. This ensures we get a parser but also test against the result of playing the card in the engine." D8 area 10, the roadmap, and the draft were revised from task 8.1, and lane R4 reran (Decision 9, area 10).
- Direction, order, and residual risk (owner, 2026-11-27, task 8.4): the owner accepted the revised D8 and the decision record draft. The owner also accepted the residual risk of the Covered tier, and chose the blend order. The owner found the allowance question unclear, so the orchestrator explained the points scale and kept the recommended allowance of 2 staples per point. Re-plan checkpoints may tune it.

## Plan Review Evidence

Task numbers in rounds 1 to 6 follow the numbering before the owner's revision of 2026-11-27, when a new section 7 was inserted and the old sections 7 and 8 became 8 and 9.

| Round | Reviewer lane | Scope | Material findings | Disposition |
| --- | --- | --- | --- | --- |
| 1 (2026-11-25) | Independent broad plan review (subagent) | Proposal, delta, design, tasks against the library, the seed, the governance and rules specs, decision records, and both related changes | M1 seed exceeds Node's string limit; M2 staple list, variant, and coverage input not reproducible from committed files; M3 gate did not require correlation and overstated pre-registration; M4 automated EDHREC fetch conflicts with its terms, and the Scryfall docs read risked working around a 403; M5 shared `grimoire-validate` project could run another worktree's engine, and the fixture fallback was wrong; M6 efforts double-counted prerequisites; M7 final D2 unreviewed and section order let ranking start before R1; M8 all-formats scaling not assessed. Minor: Context counts, invariant list, decision-record status and links, archive-breaking relative links, V2 weighting, digest storage, undefined diff base, read-scope wording, R3 disagreement definition, owner transcription load, checkbox timing | All fixed: streaming tokenizer and `gate`/`extract`/`rank` modes (Decision 8); `inputs.json` and committed support extract (Decisions 6 and 8); Spearman floor, two-way overlap, and honest cutoff provenance (Decision 5); fetch disclosed, no agent on EDHREC, owner reads Scryfall docs (Context, Decision 5, task 4.1); validate guards and fallback removed (Decision 6); effort assumes prerequisites (Decision 8); reviews moved to the end of each section, task 6.1 waits on 3.6, R3 covers final D2 (Decisions 12 and 14, tasks); format topic and area 14 (spec, Decisions 3 and 9). Minor items all applied |
| 2 (2026-11-25) | Same reviewer, broad rereview | Whole artifact set after round-1 fixes | N1 the version guard could not detect another worktree's image (the report's capability version is a fixed string and it has no engine version), and `--no-build` left a gap; N2 D6 could have two writers between tasks 4.5 and 4.6; N3 no rule for where structural changes with no staple gain go in the roadmap. Minor: rejection path at 7.4 left work uncommitted; track tasks wrote `inputs.json`; `rank` input scope; existing validate volume; re-recording digests after a remap | All fixed: rebuild from this worktree with matching image IDs and the version claim removed (Decision 6, task 6.1); Track D starts after task 4.6 (Decision 12, tasks header and 6.1); sequencing rule and reasons for any departure from D7 (Decision 9, task 7.1); rejection path with owner choice and commit (task 7.4); orchestrator owns `inputs.json` writes; `rank` reads only committed inputs (Decision 8); ask the owner before a validate reset (Decision 6); digests rerecorded at task 6.7; re-pin by merging the integration branch (Decision 2, task 3.5) |
| 3 (2026-11-25) | Same reviewer, confirming pass | Round-2 fixes and their consistency | None. Two optional minor items: an endless rerun if an uncached rebuild changes the image ID; the goal wording on decision-record rejection | Both applied (Decision 6 guard 3; Goals). Closeout: no further material feedback |
| 4 (2026-11-25) | Same reviewer, targeted rereview | Owner's revision letting an agent collect the EDHREC sample (Context, Non-Goals, Decision 5, Risks, Decision 14, spec, proposal, task 4.3) | No fallback if EDHREC blocks the agent. Minor: scope of "each read once" on pages that load more as you scroll; no page-load log for R2 to check; owner decision missing from Resolved Questions; preliminary-look wording lost "automated" | All fixed: stop-at-once rule with owner fallback, background-request and page-text rules, and page-load log (Decision 5, tasks 4.3 and 4.6); Resolved Questions entry; wording restored |
| 5 (2026-11-25) | Same reviewer, confirming pass | Round-4 fixes | None | Closeout: no further material feedback |
| 6 (2026-11-27) | Same reviewer, targeted review | Owner naming the four EDHREC pages (Decision 5 sample table and diagnostics, Risks, Resolved Questions, tasks 4.3, 4.4, 4.6, spec, proposal) | None. Minor: mana-rock Spearman positions undefined; no rule when V2 passes with a low commander diagnostic; sample-file layout unstated; spec said "the source URL" | All applied (Decision 5, spec). Closeout: no further material feedback |
| 7 (2026-11-27) | Independent plan review (subagent) | The owner's revision: Decisions 9, 12, 13, 14, 16, and 17, the spec, the proposal, tasks section 7, and the README | M1 non-staple deck cards had no committed support status, and banned cards read as supported; M2 resolving cards by name was ambiguous and dropped basics; M3 any D2 addition changes D7, which was outside Track F's scope; M4 the step at which a deck becomes playable along D7 was undefined past D7's last step; M5 the learning loop had no editable home after archive; M6 "playable" disagreed with the readiness gate on pairings and bans. Minor: publisher terms, read-cap end, the `set_type` gap, EDHREC names in D10, effort snapping, checkpoint overhead, an unverifiable scenario, the four-seat meaning, who picks the order, owner gates, validation list, commit overlap, the final R2 pass, and two tables | All fixed: `deck-extract` mode and `deck-support.json`; scripted resolution with a layout filter, legality set, and full-name-first match; D2 edits regenerate D7; a defined deck-only tail and tie-breaks; a maintained home with a main-spec requirement, and checkpoints as tasks inside follow-ups; a three-part playable definition with skips. Minor items all applied |
| 8 (2026-11-27) | Same reviewer, whole-revision rereview | The full revision after round-7 fixes | None. Minor: checkpoint wording on deck swaps; "first roadmap entry" could land in an active change; skipped decks were not in the sample; the coverage check's precedence; no deck ID; a hard-coded step count; seed legality standing in for the banlist snapshot; the raw page file was unnamed; a stale D6 row | All applied. Closeout: no further material feedback |
| 9 (2026-11-27) | Same reviewer, targeted review | The switch of the precon source to `mtg.wtf` | M1 `mtg.wtf` is not the kind of site the owner named, and Moxfield was unassessed; M2 the first `mtg.wtf` read was unlogged; M3 earlier tracks read Wizards pages the terms now bar. Minor: "as printed" overstated; transcription rules; an unverifiable transcription; MTGJSON worth offering | Owner asked: Moxfield's terms bar access, so the owner chose MTGJSON's files; all reads and downloads logged; earlier Wizards reads recorded with the owner's answer (Decision 16, Resolved Questions) |
| 10 (2026-11-27) | Same reviewer, whole-revision rereview | The MTGJSON source and the round-9 fixes | M1 the plan recorded approval for eight downloads where the owner approved five files. Minor: counted file sections; two page-era phrases; the owner's answer paraphrased; walk order unchecked by the script; license statement and version | All fixed: exactly the five files at version `5.3.0+20261127`; sections defined; verbatim quote; walk order checked by review; license and credit in D10 |
| 11 (2026-11-27) | Same reviewer, confirming pass | Round-10 fixes and the start of `deck-extract` | None. Minor: pairing text versus code; a leftover download cap; the report-coverage assumption | All applied (Decision 16, D10). Closeout: no further material feedback |

## Implementation Evidence

- **Plan approval (task 1.4):** the Repository Owner approved the plan on 2026-11-27, in chat, at commit `23cbd8cc` after six plan review rounds.
- **Pins (tasks 2.1, 3.5, 4.7):** the engine assessment was written at `22d9675d`. The refreshed seed was merged on 2026-11-27 at `3909d30e`, with the owner's approval. The rules library and its tests are byte-identical between the two commits, so D1 stands unchanged. `analysis/inputs.json` records both seeds' digests.
- **Performance record (task 3.3):** three runs of the explicit command. Runs 1 and 2 were under load from other sessions, and run 1 failed two budgets. Run 3 is the baseline of record. It was taken at the shared machine's quietest (1-minute load average 3 to 4 on 14 logical processors) and passed all three budgets: NewGame p95 3.34 ms (7.5x), decision step p95 2.82 ms (1.8x), replay max 12.4 ms (161x). The machine is never fully idle, and this is recorded as the closest available reading of "idle".
- **Gate (tasks 4.2 to 4.5, 4.7):** both seeds give V1 fail and V2 pass. On the 2026-11-27 seed, V2 scores nonland recall 1.00, Spearman 0.956 and land recall 1.00, and the commander diagnostic is 0.334. Two runs gave byte-identical output. The owner accepted V2 on 2026-11-27, in chat (task 4.7). Lane R2's second round rechecked the rerun on both seeds.
- **Lane R1 (task 3.6):** three rounds. Round 1 found two material issues: the performance baseline was not idle, and D2 lacked capabilities that common staples need (mana outside mana abilities, sacrifice-self mana costs, unless-pays choices, flicker, edicts). It also found minor issues: file counts, the decision-step workload, the replay ratio, overlapping definitions, over-strict prerequisites, growth dimensions, areas 10 to 13, citations without a member, and off-by-one lines. Round 2 found three more material issues. The commander zone rules were misread: graveyard and exile are the 903.9a state-based choice, not the 903.9b replacement. Four rule anchors were wrong. Ward had two owners. It also found seven minor issues. All were fixed: run 3 is the baseline of record; D2 grew to 89 capabilities (19 present, 70 absent, 314 points); and commander removal is now priced as a 2-point extension of the existing zone choice. Round 3 confirmed every fix and found two wording points, both fixed (the monarch's leave-game handoff and the anchor-note count). It reported no further material findings.
- **Lane R2, first pass (tasks 4.6 and 5.6):** round 1 found one material issue: D4 explained the low commander diagnostic with post-seed commanders, but the four unmatched names were back faces of cards in the seed. It also found minor issues: the gate counted split double-faced rows twice, silently dropped unmatched lands, computed one overlap direction from the wrong side, and had stale usage text; the /lands window was missing; the Scryfall redirection was unrecorded; D3 miscounted its quotations and lacked self-replacement and look-back cells; and the Track B selection deviated from task 5.2. All were fixed. The corrected explanation went to the owner before the variant decision. Round 2 reran the gate independently on both seeds, matched every D4 number, recomputed the recency and equal-weight checks with its own script, and confirmed the D3 edits. It found one minor count error in the deviation note, now fixed, and reported no further material findings.
- **Coverage report (task 6.1):** generated on 2026-11-27 from this worktree at `7853a0b1` (the pin plus analysis documents only) in `grimoire-validate`. The validate project was idle at the status check. The catalog was bootstrapped from the refreshed seed (120,184 prints, 39,412 Oracle cards). The report lists 704 of 32,643 Commander-legal cards as supported, under capability version `initial-capabilities-v1`. Its SHA-256 is `237c0a8d…`, and `analysis/inputs.json` holds the full value. The stack was stopped afterwards. There were two deviations from Decision 6, both recorded here:
  1. `pnpm playtest:coverage --json` failed with `ENOBUFS`. The report is about 97 MB, and `scripts/stack/stack.mjs` captures a one-shot's stdout in a 64 MiB buffer. The report was therefore produced by a scratch runner kept outside the repository. It imports `stack.mjs`'s own `composeBase`, `profileEnvironment`, and `oneShotComposeArgs` for the validate profile, refuses any other project, builds the image, and streams the container's stdout to the ignored file. The buffer limit is a repository defect, to be fixed in its own change.
  2. The image guard compares the platform manifest digest (`docker image inspect --platform linux/arm64`), not the image ID. The image ID here is the manifest list digest, which includes a build-provenance attestation that changes on every build even when every layer is cached. Two identical builds gave list IDs `0c4db82e…` and `4b642d2f…` with the same platform manifest `345d051e…` and config `96164dc9…`. For the report run, the platform manifest was `345d051e…` both after the build and after the report, so the guard held.
- **Support extract (task 6.2):** `analysis/staple-support.json`, made from V2's 300-card list. 46 staples are supported today. Two `extract` runs gave byte-identical output (`ff626bcf…`). The extract reads the report's `unsupported_cards` by Oracle ID; the speculative report reader drafted before the report existed was replaced.
- **Mapping and final taxonomy (tasks 6.3 and 6.4):** three mappers each mapped 100 staples. A reconciler then applied one rule set to all 300 and changed 139 of the 254 unsupported mappings. D2 grew from 89 to 114 capabilities. All 25 additions are mechanics, and no existing entry changed. After lane R3 it holds 115 entries (see below). D7 logs each one. The current digests of D5 and D2 are in `analysis/inputs.json`.
- **Ranking (task 6.5):** the first run gave 369 points over 58 steps (`f1ced672…`). After the D5 remap, two `rank` runs on the pinned inputs gave byte-identical `analysis/staple-coverage.json`, SHA-256 `c1039a329ce57f794c3d87d1869ad761ae35aa46f16d30ffbf63f80a419af3d7`. Results: 46 staples supported, 36 capability-ready, 372 points to cover all 300 in 57 steps. The design text for the rank-weighted run was aligned with the code: position within each group.
- **Lane R3 (task 6.7), rounds 1 and 2:**
  - **Reproducibility.** Round 1 reran `rank` and `extract`, both byte-identical. It confirmed every digest and both refusal paths. An independent reimplementation of the greedy reproduced all three runs. The final D2 was valid and its change log matched.
  - **Minor findings, all fixed.** Two pairs of entries overlapped (keyword grants; revealed cards onto the battlefield). Two rule anchors were wrong, and the command-zone abilities scope was too wide. D7 had seven wording and count errors. The script did not check the manifest or the coverage-report consistency, and it did not emit the full curves.
  - **Remap samples.** Round 1's 30-staple sample, mapped without the published mapping rules, had 5 Decision 14 disagreements on the strict sample; each was adjudicated in D5's favor. Round 2 took a new sample (unsupported staples 31 to 60 by SHA-256 of Oracle ID) with the rules in hand and found 5 disagreements on absent capabilities. Two were material, and both came from a gap in D2: no capability owned the controller's own payment during resolution. The other three came from listing prerequisites inconsistently.
  - **Decision 14 applied.** D5 went back for remapping. D2 gained `cap.resolution-payments`. `copying`, `edicts`, and `restrictions` were reworded so that each owns one piece of work. A remap pass changed 9 cards. D5 was then put in the canonical form, which `rank` now enforces: absent capabilities only, with no capability another listed one already needs. A new sample follows in round 3.
- **Lane R3, round 3, and the owner's closeout (task 6.7):** round 3 took a new sample (unsupported staples 61 to 90 by SHA-256 of Oracle ID), mapped it under the published rules, and put it in canonical form. It found 7 differences. On review, D5 was right on 5, one was split (Malakir Rebirth), and one was a D5 error (Mystic Remora was missing `computed-amounts`). The reviewer's own misses explain most of the count. Both D5 entries were fixed. Three D2 definitions that allowed two readings were clarified: `library-placement` (a search of the same library), `ability-granting` (spells on the stack, and the end-of-turn carve-out), and `computed-amounts` (conditions are recorded as a known gap in D7). The ranking steps did not change; only the demand counts moved slightly. Output SHA-256 `c258ab335a94cb229b14eb4e5e71605e27482f33701bcbe129ffb1f938ed4de3`, reproduced twice.
- **Owner decision on Decision 14 (2026-11-27, in chat):** independent mappers differ on about one complex card in five. A strict count of every difference would keep remapping without changing the order. The owner judged further rounds more effort than they are worth and asked for a best-effort ranking that lets engine work start. Lane R3 closes on the adjudicated result. The rounds, every difference, and the reasons for each call are recorded above. Future follow-up changes refine D5 as they implement cards (see the learning loop in D8).
- **Owner approval of the revision (task 7.1, 2026-11-27, in chat):** after plan review rounds 7 and 8 closed with no further material feedback, the owner approved the revision adding deck-playability milestones, progress tracking, and the learning loop (Decisions 16 and 17).
- **Deck milestones (tasks 7.2 to 7.5, 2026-11-27):**
  - Wizards' and then Moxfield's terms barred agent reads. The `mtg.wtf` reads before the owner confirmed that site are a recorded deviation. The owner chose MTGJSON's MIT-licensed deck files and approved downloading exactly the index and four deck files.
  - The walk picked Y'shtola, Edgar Markov, The Ur-Dragon, and Atraxa, with no skips.
  - `deck-extract` resolved all 400 cards by Oracle ID with no unresolved or banned card.
  - Four mappers mapped the 249 unsupported deck cards that are not staples, and the orchestrator reconciled them. D2 gained 10 capabilities (28 points) and one clarified definition.
  - `rank` was rerun twice after each D2 edit. D7's steps are unchanged in all three runs. The final `staple-coverage.json` SHA-256 is `fe3544ccd75cea4c4e879a5d160dfe43f88beb447b6670b7e95a5072a2736780`, which replaces `c258ab33…`.
  - `deck` ran twice with SHA-256 `ee5d567696895dae2b94357204a8b51165924c5a84a7fd5253c52c3065668234`.
- **Lanes R3 (deck pass) and R2 on D10 (task 7.6):** one independent reviewer covered both lanes.
  - It reran every mode twice and matched every digest. It confirmed both refusal paths and the D7 step lists, and recomputed the walk order from the EDHREC sample and the seed.
  - Its 20-card spot-check found 18 exact matches. Crosis was ruled in the map's favor. Kolaghan was missing `bounce`, which is material, and was fixed.
  - Minor findings, all applied: `regeneration` now needs `remove-from-combat`; `mana-spent-records` excludes the can't-be-countered rider; the adventure rule number is corrected to 716; twelve notes that repeated seven or more words of Oracle text were reworded; the D7 digest is recorded here; the Collector's Edition and the transcription digest are noted in D10; field naming and refusal wording are fixed; D10's wording is fixed.
  - The optional `object-identity` prerequisite for adventures was not added.
  - After the fixes, the results are unchanged except Vampiric Bloodlust (276 points) and Draconic Domination (249 points), plus the deck-first costs of decks 2 and 1. No material feedback remains.
- **D8 and the decision record draft (tasks 8.1 and 8.2, 2026-11-27):** D8 (`analysis/target-architecture.md`) answers all 15 areas and the Decision 10 fit, and gives a roadmap grouped into milestones M0 to M4. That roadmap had 41 entries before the owner's parser revision and has 43 after it. It presents the staple order, the deck-first order, and a recommended blend. The blend makes Breed Lethality playable at 256 points with 227 staples, and all four decks at 348; adding the 8-point handler registry gives 264 and 356. The maintained home is `scripts/rules-coverage/`, with a new `mtg-rules-capabilities` requirement, "Maintained Staple And Milestone Deck Coverage Tracking". The draft is `analysis/decision-record-draft.md`. Its order sentence and its alternative for the orders not chosen are placeholders until the owner picks at task 8.4.
- **Lane R4 (task 8.3), three rounds:**
  - **Round 1.** One independent reviewer re-derived every figure with `node` over the committed JSON. It found 10 material problems:
    - wrong staple comparisons and game-changer count (R4-1);
    - threshold figures that dropped the hand placements (R4-2);
    - entry 3 claimed unchanged walk hashes, though the capability version feeds the bundle digest (R4-3);
    - AI policy pins missing from entries that change the policy (R4-4);
    - no stated trade for landing surface before the handler registry (R4-5);
    - trades missing for most deck-driven moves (R4-6);
    - two framework changes missing from the draft's `Becomes Current When` (R4-7);
    - the draft deciding the order ahead of the owner (R4-8);
    - finish entries hiding a card backlog of about 55 cards each (R4-9);
    - no rule for seed refreshes in the tracking requirement (R4-10).

    It also found 10 minor problems.
  - **Fixes.**
    - Every finding was fixed, and none was disputed.
    - Surface stays first. The stated trade is about 1 point of throwaway work against re-planning a reviewed change.
    - Four authoring-only entries (3a, 24a, 28a, 30a) carry the deck backlogs, and a Cards column was added (about 503 cards).
    - Entries now run one at a time.
  - **Rounds 2 and 3.** Every finding is closed. Minor findings R4-21 to R4-25 were fixed:
    - shared cards are credited to the earliest milestone deck;
    - entries are sequential;
    - entry 6 tags its own tests;
    - the draft makes no divided-targets claim;
    - a checkpoint was added before entry 24, so no more than three changes land between checkpoints.

    Roadmap points, staples, and milestone figures did not change. `check:docs` and `openspec validate --strict` pass. Closeout: no further material findings.
- **Owner's revision at task 8.4 and lane R4, rounds 4 and 5 (2026-11-27):** before accepting, the owner directed a parser, a rules overlay, and support defined as parser coverage intersected with engine coverage (Resolved Questions, "Card support model"). Tasks 8.1 to 8.3 were reopened.
  - **D8 revised.** Area 10 now recommends a parser: a versioned Oracle-text compiler that runs when a session's bundle is built, with a round trip and spans. Its three tiers:
    - Not supported;
    - Covered, which the readiness gate reads, so a deck is playable when all its cards are Covered;
    - Verified, required only for the 48 seeded-walk cards.

    Every new grammar production gets a reviewed sample. The overlay is served on a Catalog-owned session route and on the bearer route.
  - **Roadmap.** The new entries are 3 (`compile-cards-from-oracle-text`), 4a, 4b, and 5a, and cover entries 24a, 28a, and 30a. Structural points rose from 21 to 47. Capability points, staples, and milestones are unchanged.
  - **Round 4.** It found four material problems:
    - parser provenance inside the bundle would regenerate every walk on any grammar change (R4-26);
    - Verified had quietly become the bar for playable (R4-27);
    - the invariant table claimed "Holds" for a support-model change (R4-28);
    - the overlay route sat on the wrong surface and had the wrong owner (R4-29).

    It also found nine minor problems.
  - **Fixes.** All were fixed: provenance moved outside the bundle; playable means Covered; the area 10 invariant row now reads "Changed form, residual risk named", and the owner is asked to accept that residual risk at task 8.4; the route is owned by Catalog.
  - **Round 5.** It closed every finding and found four new minor problems, R4-39 to R4-42, all fixed:
    - each cover entry's own plan review decides whether it folds;
    - the provenance wording is clarified;
    - the dependency between Catalog and Playtesting is left to entry 5a's plan;
    - the draft names both routes.

    Closeout: no further material findings.
- **Owner acceptance and decision record (tasks 8.4 and 8.5, 2026-11-27):** the owner accepted D8 and the draft, accepted the residual risk, and chose the blend with an allowance of 2 (Resolved Questions). `docs/decisions/0005-rules-engine-architecture-direction.md` was written from the accepted draft with `Status: Accepted` and `Current state: Not current`, its links rewritten for its location. Its row was added to `docs/decisions/decision-index.md`.
- **Lane R2, final pass (task 9.1, 2026-11-27):** an independent reviewer checked the full diff against the merge base.
  - **Clean:**
    - Write scope: only the change directory, plus decision record 0005 and the index.
    - The approved `refresh-catalog-seed` merge: 17 files, all identical to `main`.
    - No absolute local paths and no "tranche".
    - No Comprehensive Rules text: rule numbers with our own paraphrase only.
    - No Oracle text: no notes share 7 or more words with their own card's text. Twelve 7- to 9-word matches against other cards are all generic templating.
    - No manifest, lockfile, project, or submodule changes of this change's own.
    - No tracked `.tmp`, MTGJSON, or EDHREC raw files, and no secrets.
  - **One minor finding (R2F-1), fixed:** D4's Examples table gave each card's EDHREC position, which falls outside the allowed derived statistics. The column was dropped. The table keeps each card's name and V1 positions, and notes that all twelve are in EDHREC's top 100.
- **Checks (task 9.2, 2026-11-27):** these all pass:
  - `pnpm exec openspec validate analyze-rules-engine-architecture --strict`
  - `pnpm run check:openspec`
  - `pnpm check:naming` (no hits)
  - `pnpm run check:docs`
- **Deviation, Track B selection (task 5.2):** D3 covers two research engines in the full matrix. It records the license of three more and excludes three other OSI-licensed engines (one agent built on XMage, two dormant toy engines) and forks of covered projects, each with a reason, to stay inside the two-hour time box. Task 5.2's wording would have included every OSI-licensed engine. The deviation is recorded here, not hidden.

<!-- Filled during apply: pinned commits, input digests, performance record, gate statistics, script digests, review lanes R1 to R4, owner gates. -->
