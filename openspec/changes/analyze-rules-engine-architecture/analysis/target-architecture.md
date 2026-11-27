# Target Architecture And Roadmap (D8)

TL;DR: keep the kernel pure, immutable, and versioned, and grow it one framework at a time: closed caused events, one handler per effect kind, typed targets and costs, pending decisions as state, new-object identity, typed characteristics, a general trigger system, real turn steps, a layer system computed as a projection, and a replacement pipeline. At the owner's direction, cards are compiled from Oracle text by our own versioned grammar into the same closed records, so each trait is implemented once: a handler plus the productions that recognize its wording. A card is supported (Covered, the tier the readiness gate reads) only when its parse is complete and round-trips, every template it uses has parser and engine tests, and its own generated engine scenario passes. A hand-written Verified scenario is an optional stronger tier, required only for the 48 walk-fixture cards; each new grammar production also gets a reviewed sample of the catalog cards it matches. An overlay on the card page shows how each span of Oracle text maps to effects, capabilities, and rule numbers. The first new change promotes the tracking tool and its inputs to `scripts/rules-coverage/` (Decision 17); then come a rule-indexed test check, the parser in shadow mode, `surface-card-interactions`, the switch to compiled cards, coverage of the 61 capability-ready cards (supported staples 46 to 82 with no engine work), the effect-handler registry, and the overlay. Two orders are on the table. D7's staple order makes the first precon playable only at 390 points. D10's deck-first order makes Breed Lethality (Atraxa) playable at 240 points, but with 189 staples unlocked against 259. This document recommends a blend: deck-first between milestones, staple-greedy inside each, plus capabilities outside the current deck that pay at least 2 staples per point. That makes Breed Lethality playable at 256 points with 227 staples, and all four decks at 348 (264 and 356 with the handler registry, which neither committed order schedules). The owner picks the order at task 8.4.

## Sources, Pin, And Known Deltas

- **Inputs.** D1 `analysis/engine-assessment.md`, D2 `analysis/capability-taxonomy.json` (125 capabilities, 106 absent, 418 absent points), D3 `analysis/open-source-comparison.md`, D5 `analysis/staple-capability-map.json`, D7 `analysis/staple-coverage.md` and `analysis/staple-coverage.json`, D10 `analysis/deck-milestones.md` and `analysis/deck-milestones.json` with the deck map and support extracts, all under `openspec/changes/analyze-rules-engine-architecture/`.
- **Pin.** `3909d30e` (`analysis/inputs.json`). Engine contract at the pin: `rules-engine-2`, AI policy `playtester-ai-policy-v2`, capability bundle version `initial-capabilities-v1`.
- **Known deltas.** None. On 2026-11-27, `git log 3909d30e..main` and `git log 3909d30e..HEAD` show no commit touching `src/backend/Grimoire.GameRules` or `tests/Grimoire.GameRules.Tests`. `surface-card-interactions` is still plan only.
- **Clean room.** Approaches from D3 are described in this document's own words. Nothing from a surveyed project is copied or proposed as a dependency or oracle.

## How To Read The Figures

- **Points** are D2 efforts on the Decision 8 scale (1, 2, 3, 5, 8, 13, 21). They are estimates and only as precise as that scale. A capability's points assume its prerequisites are in place, so a sum never counts work twice.
- **Structural points.** Seven entries have no D2 capability (entries 1, 2, 3, 4a, 4b, 5a, and 13, for areas 15, 13, 10, and 11). Their estimates use the same scale and are marked "outside D2". They are not in any cumulative total, so totals stay comparable with D7 and D10. Three coverage-only entries (24a, 28a, 30a) carry no points, because per-card work is not ranked (design Decision 8).
- **Staples unlocked** follows D7: a staple counts when every capability in its D5 `requires`, closed over D2 prerequisites, is present. Supported staples count from the start, so the floor is 82 (46 supported, 36 capability-ready).
- **Deck playable (capabilities)** means the deck's `absentClosure` in `deck-milestones.json` is all present. D10's full definition of playable also needs every card supported; this document counts a deck as playable when the readiness gate passes, which reads Covered (area 10). The roadmap closes that gap with the Traits Once rule in Common Rules For Every Entry.
- **Reproducing a roadmap figure.** Cumulative points are the sum of D2 `effort` over the capabilities of entries 1 to n. Staples unlocked is the count of D5 staples whose `requires` closure is a subset of those capabilities. A deck is playable at the first entry whose capabilities contain its `absentClosure`. A reviewer can check every figure below that way with `node` over the committed JSON. The figures were computed that way, and the method was first checked against D7's 57 steps and D10's deck-first totals, all of which it reproduced exactly.
- **Engine version.** "v+1" means one bump from whatever version is current when that change is proposed (design Decision 10). No absolute numbers.

## The Target Shape In Brief

The kernel stays a pure function from an immutable bundle, seats, seed, and actions to state. Around it:

- **Events.** A closed, caused event set, from `surface-card-interactions`, is the one vocabulary that triggers listen to and that replacements rewrite.
- **Effects.** One handler per effect kind. The handler owns the kind's schema check, execution, target kind, name, state-based-action needs, resolution-time choice, interaction signature, capability ID, and rule anchors.
- **Decisions.** Every choice made outside a priority action is a pending decision in state, of a closed kind, in APNAP order.
- **Objects.** An object gets a new identity on each zone change (rule 400.7). Typed characteristics are held as base state.
- **Continuous effects.** A layer system (rule 613) computes characteristics as a projection over base state, memoized per state like `StateHash`. The hash covers base state only.
- **Replacement.** A pipeline (rules 614 to 616) runs over proposed events before they happen.
- **Turns.** Real steps (rules 500 to 514).
- **Formats.** Rule modules composed by a format, with Commander the only one.
- **Cards.** Compiled from Oracle text by our own versioned grammar into the same closed records, once per trait, with every span traced to a node, capability, and rule numbers. Support is a tier earned by parser and engine test coverage plus the card's own scenario, pinned to its exact text. Unsupported is the default.

## Areas

Each area gives the current state (D1), the options and what surveyed projects do (D3), a recommendation, cost, staples, and risks. The invariant check for all 15 areas is one table at the end of this section.

### 1. Effect And Ability Execution

**Today.** 27 sealed effect records and 4 ability records run through `GameState.ApplyStackEffect`. Twelve per-kind type checks in eight files must agree, and a new effect kind touches 7 to 10 source files. The two target-kind maps already disagree on `AttachmentEffect` (D1, Capability And Support Model; Touch-Point Table; Strain Ranking 1).

**Options.**
- (a) Keep the switches.
- (b) One handler per effect kind that owns every per-kind concern. XMage's reusable effect library and the typed vocabularies of Argentum and phase.rs work this way (D3, Lessons, area 1).
- (c) A data DSL compiled to closed records. Forge's scripts are interpreted at load. Magarena's and Wagic's text-pattern tables are the shape D3 says to avoid.

**Recommendation.** (b). Build a static, immutable registry keyed by effect type. Replace the C# switches with one architecture test that every sealed effect and ability type has exactly one handler. The test also checks that every handler declares its capability ID from D2 and its interaction signature. The records stay the public card vocabulary, and the handlers stay internal.

**Cost.** `cap.effect-handler-registry`, 8 points. It changes no behavior.

**Staples.** None alone. D7 lists it among the capabilities no staple needs. It is placed by the sequencing rule's second route, immediately before the first ranked step it makes cheaper. That step is D7 step 1, `tutor-to-hand`, a new effect kind, so the registry is roadmap entry 5: after `surface-card-interactions` (entry 4) and immediately before entry 6, the first entry that adds an effect kind. Surface adds no effect kind, so the registry does not make surface cheaper except for one switch; Fit With Existing Work weighs that switch. **Saving:** every later effect kind edits one handler, its registration, and its tests, instead of 7 to 10 files. D2's mechanic efforts were estimated against today's code (Decision 8), so the saving shows up as mechanics landing under estimate. The registry breaks even if it saves about 8 points across the roughly 90 absent mechanics, under 0.1 point each. The first checkpoints measure that from the mechanics' actual-to-estimate ratio.

**Risks.** A refactor of every resolution path. The proof is that all 24 seeded walks reproduce byte-identically with no engine-version change. Losing the switch's single view of all kinds is covered by the exhaustiveness test.

### 2. Continuous Effects

**Today.** The only continuous effects are static modifiers on attachments. Power is printed plus summed deltas. There are no layers, no timestamps, no dependencies, and no durations, and `ModifiersOf` scans the battlefield for every object it is asked about (D1, Continuous Effects And Layers; Strain Ranking 3 and 12).

**Options.**
- (a) Extend the ad hoc sums.
- (b) Full recompute each time state changes, as Forge does.
- (c) A projection computed from base state in layer, sublayer, dependency, and timestamp order, with a re-sort after each application, as Argentum's projector and XMage's layered effects do.
- (d) Incremental add and remove bookkeeping, as Wagic's lords do. D3 says to avoid it because results depend on event order (D3, Table 1; Lessons, area 2).

**Recommendation.** (c). Each continuous effect carries its source, its layer, a timestamp from object identity (rule 613.7), and a duration. A pure `Characteristics(state, object)` projection is memoized once per immutable state and never hashed, and the hash stays over base state. Dependencies (613.8) are resolved by a deterministic sort with an ordinal tie-break. A dependency loop falls back to timestamp order, as 613.8b directs.

**Cost.** `cap.layer-system` 13, which needs `cap.characteristic-model` and `cap.object-identity`. Its direct dependents are `until-end-of-turn-effects` 2, `ability-granting` 3, `static-anthems` 3, `type-changing` 3, `color-changing` 2, `control-change` 5, `text-changing` 5, `life-change-locks` 2, `counters` 8, `face-down-permanents` 8, and `copying` 8.

**Staples.** 65 staples need the layer system (D7, Most-Needed). D7 step 23 brings it with counters, haste, trample, and until-end-of-turn effects: 27 points, 212 cumulative staples. Ability granting (step 24, 219) and anthems (step 25, 224) follow. The roadmap's layer entry (17) reaches 192.

**Risks.** Dependency handling is the hardest part to get right. Per-read cost grows with battlefield size times continuous effects (D1, Growth Projection), which the memo addresses. Every characteristic read in the engine and in the server AI must move to the projection.

### 3. Replacement And Prevention

**Today.** There is no pipeline. Enters-tapped and indestructible are hard-coded. The four `commander_replacement_required` deferrals are really rule 903.9a state-based choices, not replacements. Only rule 903.9b (hand or library) is a true Commander replacement, and no effect reaches it yet (D1, Replacement And Prevention).

**Options.**
- (a) Keep per-case hooks, as Wagic's flags do.
- (b) Replacements as high-priority triggers, as in Magarena. That gives no player-chosen order.
- (c) A distinct "proposed event" type and a loop. The loop rebuilds the applicable set, drops effects already applied (614.5), applies self-replacements first (614.15, 616.1a), then the 616.1 categories, then the affected player's or controller's choice. It returns a closed outcome. Argentum, XMage, Forge, and phase.rs do versions of this (D3, Table 2; Lessons, area 3).

**Recommendation.** (c), built on closed events (area 4) and pending decisions (area 7). Zone changes, damage, life changes, draws, entering the battlefield, counters, and token creation are routed through the pipeline as proposed events. Prevention is a sibling list in the same loop. Commander 903.9b then becomes one ordinary replacement. Regeneration and mana doubling join it.

**Cost.** `cap.replacement-pipeline` 21, which needs `cap.closed-events-with-causes`, `cap.object-identity`, and `cap.pending-decisions`. Its dependents are `commander-zone-replacement` 3, `protection` 5 (with `target-model`), `regeneration` 2, and `mana-replacement` 3.

**Staples.** 15 staples need it (D7, Most-Needed). In D7 it is step 43: 26 points with bounce and commander replacement, 280 cumulative. Breed Lethality needs it, so the blend pulls it forward to entry 22 (225 cumulative). Cyclonic Rift unlocks at entry 28 with `commander-zone-replacement`.

**Risks.** It reshapes every transition that moves, damages, or creates things, which is why it is the one 21-point framework. Ordering choices add pending decisions mid-event. Closed outcomes must cover "replaced", "modified", and "prevented". **What remains for area 3 after `close-commander-playtest-gaps`:** only rule 903.9b. The 903.9a deferrals are cleared earlier by `cap.commander-zone-choice-any-cause` (2 points, entry 7), which widens `ZoneChoices` to any cause and adds exile as a starting zone. D7's mapping also leaves one case unowned: a commander card discarded, milled, or exiled from a graveyard (D7, Mapping Judgment Calls). That change should say whether its scope includes the case.

### 4. Events And Triggers

**Today.** Event types are free strings with no cause. Triggers exist only for a permanent's own entry, wired by direct calls from two entry paths and missed on a third. There is no APNAP ordering, no delayed trigger, and no look-back (D1, Triggered Abilities; Strain Ranking 4 and 10).

**Options.**
- (a) More direct calls at each event site.
- (b) Broadcast every event to every ability, as Wagic does.
- (c) Typed detectors per trigger family against happened events, a queue, and APNAP order with each player ordering their own. Look-back data is captured before the object leaves. XMage, Argentum, and Forge do this, and Arena's note that saved values must be snapshots, not references to objects that may move, applies too (D3, Table 2; Lessons, area 4).

**Recommendation.** (c), over the closed caused events of `surface-card-interactions`. Listeners are indexed by event type, so matching stays near linear (D1, Growth Projection). Triggered abilities wait until a player would receive priority (rule 603.3). Simultaneous triggers are ordered APNAP, and each controller's order is a pending decision. Leaves-the-battlefield triggers read last-known values recorded in the zone-change event. Intervening-if conditions are checked twice (603.4). Delayed triggers (603.7) and phase and step triggers follow as mechanics.

**Cost.** `cap.closed-events-with-causes` 8 (`surface-card-interactions`). `cap.trigger-system` 13, which needs closed events and pending decisions. Then `leaves-battlefield-triggers` 3, `phase-and-step-triggers` 2, `delayed-triggers` 5, `trigger-doubling` 3, and `triggered-mana-abilities` 3.

**Staples.** Closed events are needed by 111 staples and triggers by 100 (D7, Most-Needed). D7 step 11 brings triggers in a 47-point cluster that unlocks 29 staples (161 cumulative). Roadmap entry 14 unlocks 22 at once (168 cumulative), the largest single gain.

**Risks.** Performance (more events per action), ordering choices that the AI must answer, and look-back correctness. The 37 existing event types and 47 call sites are the starting inventory (D1, Leads).

### 5. Characteristic Model

**Today.** `ObjectCharacteristics` mixes booleans with free string lists. The modeled keyword set is listed in three library files and checked by literal in two more places, including the server AI. The full `CardCapability` is embedded in every object and hashed with it (D1, State Model; Strain Ranking 14).

**Options.**
- (a) More booleans.
- (b) Closed typed sets for card types, supertypes, subtypes, keywords, and colors, held in base state and projected through layers. D3 found this in every engine that scales, and warns against integer keyword counts that ignore timestamps (D3, Lessons, area 5).

**Recommendation.** (b). One closed keyword enumeration, used by the schema, the engine, and the server AI. Stop embedding the full capability record in hashed object state; area 11 does that.

**Cost.** `cap.characteristic-model` 8. It is in D2 as a prerequisite of `tokens`, `layer-system`, `general-cost-reduction`, `double-faced-cards`, and `split-and-adventure-cards`, so the ranking places it (route 1). The roadmap puts it at entry 11, before tokens and before most keyword mechanics. **Saving:** a new keyword edits one set, its use site, and the AI, instead of five places (D1, Touch-Point Table). That is D1's open question for D8, answered: the model goes before the keywords, but is not made a formal prerequisite of each one.

**Staples.** 99 staples need it (D7, Most-Needed). Entry 11, which pairs it with `deathtouch`, unlocks 2 (136 cumulative).

**Risks.** Normalized snapshots change shape, which is a public surface change (`tests/Grimoire.GameRules.Tests/PublicSurface.txt`).

### 6. Targeting

**Today.** One target per stack item. Target kinds are a fixed enumeration, and the two target-kind maps diverge. Any failed target voids the whole item, and rule 608.2b's partial resolution is absent (D1, Stack And Priority; Strain Ranking 7).

**Options.** D3 did not study targeting in depth. XMage and Argentum treat targets as typed requirements on abilities, with counts and division as part of the requirement (D3, Lessons, area 6).

**Recommendation.** Do what XMage and Argentum do. `cap.target-model` owns one target requirement per effect: its kind, its legality filter, and its recheck on resolution, in one place. It also removes the duplicate target-kind maps. `cap.multi-target` owns counts, "any number", distinctness, and resolving against the targets still legal. Modes (`cap.modal-spells`) are inputs chosen at cast time.

**Cost.** `target-model` 8, then `modal-spells` 3, `multi-target` 3, `divided-effects` 2, and `change-targets` 3.

**Staples.** 64 staples need the target model (D7, Most-Needed). D7 step 4 brings it with the any-cause commander choice and "can't be countered": 12 points, 102 cumulative. Roadmap entry 7 reaches 107.

**Risks.** Every targeted effect's legality code moves. The "single-target-only" boundary in "Explicit Partial Conformance And Unsupported Behavior" can only be removed once `multi-target` lands.

### 7. Pending Player Decisions

**Today.** `CommanderState.ZoneChoices` is the one true pending decision, queued in APNAP order and gated in the dispatcher and in legal actions. Other choices are bound at cast time or ride on the priority pass (D1, Player Choices And Pending Decisions; Strain Ranking 9).

**Options.**
- (a) Keep adding `PassChoice` cases.
- (b) Resumable decision state: continuation frames (Argentum) or a "waiting for" variant (phase.rs) that survives save and restore. D3 warns against Argentum's long list of card-specific resumers (D3, Lessons, area 7).

**Recommendation.** (b), as a generalization of `ZoneChoices`, not a replacement. Move the queue from `CommanderState` to `GameState` as a closed set of decision kinds, each with its own deciding player, options bound by the engine, and closed error codes. The commander zone choice becomes the first kind. Answer every kind with one general action type, which the AI already supports: "Deterministic Playtest Fingerprints, AI Tie-Breaks, And Replay" allows a score per kind of decision within a type. The cost is migrating `choose_commander_zone`, its error codes, and the AI reason into that type. That change's plan review should confirm the migration or keep the old action type as a recorded exception. Resolution-time choices then move off the priority pass.

**Cost.** `cap.pending-decisions` 8. Its dependents include `library-placement` 3, `library-manipulation` 3, `discard-effects` 2, `edicts` 2, `put-onto-battlefield` 3, `resolution-payments` 3, `unless-pays-choices` 3, and `opening-hand-actions` 3.

**Staples.** It is the most needed capability: 134 staples (D7, Most-Needed). D7 step 9 pairs it with `library-placement` (11 points, 130 cumulative). Roadmap entry 9 reaches 132.

**Risks.** Hidden information. Choices over a player's own library widen the legal-action allowlist of "Target Viewer Redaction Proof", which today covers only search options and scry payloads. Each new path must be added to that allowlist and its proof.

### 8. Turn Structure

**Today.** Six of twelve steps are visited. Untap happens with no step, there is no priority in combat, no end of combat, no cleanup, and marked damage clears at the next turn. `NoMaximumHandSizeEffect` is inert (D1, Turn Structure; Strain Ranking 8).

**Options.** Every full engine models real steps, combat damage steps, and cleanup. There is nothing to borrow beyond the rule numbers (D3, Lessons, area 8).

**Recommendation.** Visit every step of rules 500 to 514. Give priority in the combat steps, add a first-strike damage step when needed (510.4), and run cleanup with hand-size discard, damage removal, and end-of-turn expiry (514). `cap.layer-system` then owns durations.

**Cost.** `cap.turn-structure` 8, then `phase-and-step-triggers` 2, `first-and-double-strike` 3, `extra-turns-and-phases` 5, `phasing` 5, and `until-end-of-turn-effects` 2 (with layers).

**Staples.** 39 staples need it (D7, Most-Needed). D7 step 21: 12 points, 192 cumulative. Roadmap entry 16 reaches 183.

**Risks.** The largest walk churn of any entry. Every game passes more priority windows, the AI meets new decision points, and walks need more actions to reach combat. The 300-action limit set by `close-commander-playtest-gaps` may need to rise again, as it did then.

### 9. Objects

**Today.** An object's identifier is its seat position and survives zone moves. Tapped, damage, and sickness state leak across zones unless a caller resets them. There are no tokens, counters, copies, double-faced cards, or face-down objects (D1, Zones; Strain Ranking 6).

**Options.** Give each zone change a new identity or generation, kept separate from effect timestamps (Argentum). Link tokens and faces as typed relations (Cockatrice's data). Keep last-known information as a copy (Forge) or a short-lived map (XMage) (D3, Lessons, area 9).

**Recommendation.** A new object, with a fresh identifier from a monotonic counter in state, on every zone change except where rule 400.7 says otherwise. The counter also supplies the timestamps the layer system needs. Moving to a new zone resets the zone-local state in one place, `MoveToZone`. Stack item identifiers switch to the same counter, so they stop embedding `Events.Count` (area 12). Tokens cease to exist off the battlefield. Counters are state on the object, applied in layer 7. Copies (707) come after layers and tokens.

**Cost.** `cap.object-identity` 8, then `tokens` 5, `counters` 8, `copying` 8, `double-faced-cards` 8, `flicker` 3, `face-down-permanents` 8, `face-down-exile` 2, `exile-until-source-leaves` 3, and `split-and-adventure-cards` 5.

**Staples.** Object identity 113, tokens 33, counters 25 (D7, Most-Needed). D7 step to roadmap entry: object identity 11 to 10, tokens 11 to 12, counters 23 to 18, copying 46 to 23, double-faced cards 33 to 34, and face-down permanents 56 to 23.

**Risks.** New identifiers must keep "Target Viewer Redaction Proof" true: an identifier must not reveal a hidden card, and the hidden-card permutation must still give byte-identical projections. The pinned walks' hashes all change.

### 10. Card Support At About 31,000 Cards

**Today.** 113 exact-name entries keyed by exact name and exact printed shape, including the whole Oracle text, spread over provider classes, plus four pattern providers. Support is binary. Nothing links a supported card to the capabilities it uses (D1, Capability And Support Model; Strain Ranking 2). The pattern providers are a small precedent for recognizing templates: closed-structure predicates over normalized text (D1, Capability And Support Model). The classifier detects requirement codes in text but never grants support (`CapabilityClassifier`). The capability bundle version is the fixed string `initial-capabilities-v1`, which "Playtest Readiness Inputs And Snapshot Adapter" also names.

**The owner's direction (task 8.4, design Resolved Questions, "Card support model").** "I think we need and even want a parser. It would be a value add to be able to provide an overlay of some kind for the oracle text of a given card that explains how it maps to certain effects and rules. The notion of support should be mapped to test coverage for a card from a parser perspective but intersected with the engine. This ensures we get a parser but also test against the result of playing the card in the engine." The owner's earlier concern was that hand-authoring each card reimplements common traits. The goal is an engine that can grow to the whole catalog, with each trait implemented once.

**Options, re-weighed.**
- (a) Exact-name C# records, today's model. XMage's one class per card over a shared effect library covers about 32,000 cards that way. Every card is still written by hand, so a trait is restated in every card that has it.
- (b) Hand-authored, closed, typed definitions, one per Oracle card (Argentum), this document's earlier recommendation. Compile-checked and cheaper per card than (a), but about 500 definitions for the four milestones and one per card for the catalog. The engine implements a trait once; the cards still restate it.
- (c) An Oracle-text compiler. Each trait is implemented once: a handler plus the grammar productions that recognize its wording. Arena reports that about 80 percent of new cards work through its parser with no new code (D3, Table 1). The risk is phase.rs's: "parsed" reported as coverage, and a misparse backlog that implicates thousands of cards (D3, phase.rs, To avoid; Five Lessons, 4).

**Recommendation.** (c), with support defined as parser coverage intersected with engine coverage. D3's lesson stands in a stronger form: parse success alone never counts as support; a parse counts only with tests on both sides and the card's own generated engine scenario. Our own grammar, written clean-room; surveyed parsers are described only as D3 does.

**The pipeline.** It runs when a session's capability bundle is built (before the game starts) and in CI over the whole committed catalog seed. Parsing never happens during a game, so the kernel stays pure and still receives only closed records.
1. **Normalize** each Oracle ID per face: replace references to the card's own name with a self token, strip reminder text, normalize whitespace, and tokenize symbols with the catalog's existing symbology.
2. **Parse** with a versioned grammar into a typed ability tree: keyword, spell effect (with modes and targets), triggered, activated, static, and replacement nodes. Every token must be consumed; a word no production accepts leaves its span unmapped. Every node keeps the span of Oracle text it came from.
3. **Lower** each node to the closed effect and ability records the handlers execute, through today's schema validation.
4. **Round trip.** Render the tree back through the grammar's templates and compare it with the normalized text. A tree that does not reproduce its card's text exactly is not complete. This is the main guard against misparse: a production that silently drops "unless", "each opponent", or a condition fails it.

A production may recognize a template before its handler exists. Such a node is "recognized, not lowerable" and names the D2 capability it waits for, which is how the auditor learns a card's blocker without hand mapping.

**Parse outcomes per card.** *Complete*: every span is in a node that round-trips and lowers to a current handler. *Partial*: some spans are unmapped or not lowerable, and each is named. *Failed*: no tree.

**Support tiers.**
- **Not supported.** Failed, partial, or complete without the coverage below.
- **Covered** (supported for playtesting). All of:
  - the parse is complete, round trip included;
  - every template the card uses (node kind and shape) has passing parser goldens (text to tree) and passing rule-indexed engine template tests that play that template in the engine;
  - the card's generated smoke scenario passes: a synthetic state built from its tree, the card cast or activated, its declared interaction signature and caused events asserted, no unsupported outcome, and the same result twice;
  - the committed support manifest lists the card's exact Oracle text digest at the current parser version and grammar digest.
- **Verified** (optional, stronger). Covered, plus a hand-written scenario for that card that asserts its behavior independently of its tree, pinned to its Oracle text digest.

The generated scenario is derived from the tree, so it proves the engine runs what was parsed, not that the parse is right. The defenses for the parse itself are listed under the misparse backlog below.

**What "supported" and "playable" mean (orchestrator decision from the owner's words).** Playable is the readiness gate, and the gate reads Covered: parser test coverage intersected with engine coverage of the card as played, which is the owner's definition. Verified is not required for staples or milestone-deck cards. It is required only for:
- the 48 distinct cards in `tests/Fixtures/playtest/walks/cards.json`, so the 24 walks stay stable (area 12);
- nothing else per card. Instead, each change that lands a new grammar production has a person review a sample of the catalog cards it matches, with their round trips and trees, and records that review in its evidence.

Staple, deck, and milestone metrics count Covered, with Verified reported alongside.

**Support manifest.** Tiers depend on test results, which a running server does not have. CI therefore regenerates a committed manifest from the committed catalog seed: Oracle ID, face, Oracle text digest, outcome, tier, parser version, and grammar digest. The manifest reaches the pure library as an input: the server reads it and passes it to the bundle builder as an argument, as it passes card snapshots today, and the library does no I/O. When a session's bundle is built, a card is Covered only when the manifest lists its current text digest at the current parser version and grammar digest and the live parse agrees. Errata, new wording, or a catalog sync newer than the manifest drops the card out of support until the manifest is regenerated with its tests passing. That is D1's exact-text guard, kept at manifest level. A check confirms the manifest regenerates byte-identically. Its location is the parser change's plan decision; beside the seed in `src/catalog-seed/mtg` is the natural candidate, and the seed-refresh rule of area 15 then covers it.

**Grammar changes and the misparse backlog.** The defenses against phase.rs's failure are five:
- the round trip, which rejects a tree that does not reproduce its card's text;
- parser goldens for every template;
- a whole-catalog diff of trees and tiers on every grammar change (cards gained, lost, and changed), reported by CI when it regenerates the manifest;
- the reviewed sample for each new production;
- Verified for the walk-fixture cards: a change that alters one of their trees or records fails unless it updates that card's scenario.

The residual risk is a reading none of these sees: two tested templates composing wrongly in a way the generated scenario's signature check cannot detect, or a production that round-trips text while meaning something else. It is carried openly on every Covered card, and the overlay shows the owner what the parser read. The owner directed this support model on 2026-11-27 and is asked to accept the residual risk explicitly at task 8.4.

**Bundle version and provenance.** The version is a digest of the bundle's own lowered records and tiers. Parser version and grammar digest live in the support manifest and in session metadata, never in `CapabilityBundle`: its canonical form writes every field (`version`, `cardsByOracleId`, `unsupportedCardIds`, `builtAt`; `Capabilities/CapabilityBundle.cs`), `SnapshotBundle` writes `Capabilities` into its digest, and the state hash writes `snapshotDigest` (`Engine/GameState.cs`), so any provenance field on the bundle would change every bundle digest, and all 24 walks, on every grammar change. Replay stays bound without it, because execution depends only on the compiled records and tiers that are in the bundle, and the bundle digest already covers them. A grammar change that alters a bundled card's records or tier still changes that bundle's version and digest. **This differs from the proposal** to feed the grammar digest into the version, for the same reason.

**Fixed copies of the version.** Today `initial-capabilities-v1` is hard-coded in `PlaytestAdapterContracts.cs` (`Capabilities`), in `DeckCommanderValidator.cs` (`CapabilityBundleVersion`), in the diagnostics allow-list in `DiagnosticEvents.Playtesting.cs` (`PlaytestCapabilityVersions`), in the frontend test fixture `src/frontend/src/features/playtest/testing/fixtures.ts`, in server integration tests, and in "Playtest Readiness Inputs And Snapshot Adapter". Entry 4a replaces each of them: a fixed allow-list becomes a check of the digest's form.

**Migration.** The 113 exact entries and four pattern providers become productions, parser goldens, and engine tests. Entry 3 lands the parser in shadow mode: bundles still come from the providers, and CI compares the parser's records with every provider's across the whole catalog. Entry 4a switches bundles to the parser only when that diff is empty for every card supported today (704 Commander-legal cards at the pin), then retires the providers.

**Capability links.** Each production names its node kind. From entry 5 each handler declares its D2 capability ID and rule anchors, so every span maps to a node, an effect, a capability, and rule numbers. The same map feeds the auditor, per-capability counts, and the overlay.

**Auditor.** Parse outcomes rank unsupported cards by blocking template and capability. Once productions recognize the staples' and deck cards' wording, even where not yet lowerable, that replaces D5-style hand mapping as the input to `rank` and `deck`. Until then, and for any unrecognized text, D5 and the deck map stay as this change's baseline and as test oracles: where the parser's derived requirements for a card differ from D5's, the difference is reviewed and one of them corrected.

**The overlay.** A card's span-to-node-to-capability-to-rule map becomes catalog data shown on the Oracle detail page (entry 5a):
- each Oracle text span highlighted with its effect, capability, rule numbers, and the heading of each rule's top-level section from the latest completed ruleset;
- unmapped spans marked "not understood";
- the card's tier, outcome, and parser version.

Constraints:
- **Rules text.** Rule numbers and stored headings only, never rule bodies. `RulesetStructureParser` keeps a title only for all-digit rule numbers (such as 702), so the overlay can show "702.19" under its section heading but no subrule wording. Showing top-level headings falls within decision record 0002 (orchestrator decision): 0002 already persists them and forbids displaying full rules text, not headings, so no new record is needed. If the owner disagrees, the overlay shows rule numbers only. Playtesting already reads Catalog, so getting headings from Catalog through a Playtesting contract would make the two features depend on each other. Decision record 0004 allows explicit cross-feature contracts, but entry 5a's plan decides whether to accept that or move the headings read into a projection owned by Catalog or the rules library.
- **Oracle text.** The overlay returns offsets into the Oracle text lines that "MTG Catalog Detail and Print Contracts" already returns, not new text. Decision record 0001 governs the source (Scryfall), not display; display is already in the catalog detail requirements, so the overlay adds no new text exposure.
- **Routes (orchestrator decision).** The overlay is a Catalog read. The Oracle detail page reads `/app-api/catalog/mtg/...` under the authenticated-session policy, so the overlay is `GET /app-api/catalog/mtg/cards/{id}/rules-overlay` (proposed) in the `Catalog` feature. Playtesting owns no catalog route. The Catalog read service calls a contract exposed by the rules library, passing the card facts, the support manifest, and the top-level rule headings, which it obtains through a published Playtesting ruleset-structure contract rather than reading Playtesting's tables. The overlay is computed on request (deterministic, cacheable by text digest and parser version), so it needs no new table.
- **The bearer route stays.** "Catalog Read Feature" serves every catalog read through one read service on two transports with identical representations, so a matching `GET /api/v1/catalog/mtg/cards/{id}/rules-overlay` under `catalog:read` keeps that rule instead of making the overlay the one catalog read bearer clients cannot see, and lets scripts audit the parser's reading. It costs one literal route mapping and its contract tests.

**Main-spec requirements this changes.**
- `mtg-rules-capabilities`:
  - modifies "Explicit Partial Conformance And Unsupported Behavior": support means the Covered tier; the safeguard becomes "never from Oracle text, a classification, a family name, or registry membership alone, nor from a parse alone, but only from a complete parse that round-trips, with parser and engine template coverage and the card's own generated engine scenario"; classification stays diagnostic;
  - modifies "Verified Typed Primitives And Authored Provider Coverage": authored coverage becomes grammar templates lowered to the closed shapes, and exact-name providers are retired;
  - modifies "Validated Composable Capability Providers": the compiler replaces the provider families;
  - modifies "Regeneratable Deterministic Capability Coverage Inventory": adds outcomes, tiers, blocking templates, and the manifest;
  - modifies "Target Replay And Kernel Contract Versioning": the capability bundle version as a digest of lowered records and tiers, with parser and grammar provenance kept outside the bundle;
  - modifies "Behavioral Test Specification": template goldens, rule-indexed template tests, and generated scenarios as support evidence, Verified scenarios for walk cards, and the per-production sample review;
  - adds "Oracle Text Compilation To Closed Capabilities" (pipeline, spans, round trip, versioning, catalog-wide diff), "Card Support Tiers From Parser And Engine Coverage" (tiers and manifest), and "Card Rules Overlay Data" (the span map).
- `commander-playtesting`: modifies "Playtest Readiness Inputs And Snapshot Adapter" (no fixed capability version; readiness reads Covered).
- `catalog-management`: modifies "Oracle And Print Detail With Variation Families" (the detail gains its rules overlay).
- `modern-dotnet-platform`: modifies "Catalog Read Feature" (the overlay on both transports, through the rules-library contract).
- `public-api`: adds "MTG Card Rules Overlay Contract"; modifies "Bounded Public REST Surface" (the bearer route) and "Bearer Actor and Scope Enforcement" (the route under `catalog:read`).
- `vue-frontend-application`: modifies "Catalog Browse, Search, And Detail Experience" (overlay on the Oracle detail route, keyboard and screen-reader accessible).

**Cost.** Four entries outside D2:
- entry 3, `compile-cards-from-oracle-text`: normalizer, grammar framework, tree with spans, lowering, round trip, goldens harness, generated scenarios, manifest, catalog-wide diff, shadow mode: estimated 13;
- entry 4a, `switch-bundles-to-compiled-cards`: productions reproducing today's providers with an empty diff, the version digest, the fixed copies, and Verified scenarios for the 48 walk-fixture cards, reusing existing card tests where they exist: estimated 8;
- entry 4b, `cover-capability-ready-cards`: productions and template tests until the 61 capability-ready cards are Covered: estimated 5;
- entry 5a, `show-card-rules-overlay`: estimated 8.

All four are placed by route 2, before the first ranked step that adds card behavior (D7 step 1, entry 6), and 5a immediately after the registry that supplies its capability IDs. Entry 3 lands in shadow mode before `surface-card-interactions` because it changes no support. The switch (4a) comes after surface, so surface lands on the provider-built bundles its reviewed plan tests, and 4a carries surface's per-provider-family card tests over to templates (Fit With Existing Work). **Saving:** per-card authoring of about 503 cards disappears; each trait is implemented once, and nothing remains per card except the generated scenario the pipeline writes. Support also scales past the milestones: every catalog card whose templates are covered becomes supported with no new code. D2's capability efforts were estimated for engine work only, so each capability entry's productions and parser template tests are extra work the checkpoints will measure.

**Staples.** None unlocked. After entry 4b, Covered staples rise from 46 to 82, and each deck's supported cards rise to 31, 21, 22, and 24 (decks 1 to 4). Staples-unlocked counts do not change: unlocking is capability-based, the 46 supported today stay supported through entry 4a's empty-diff gate, and entry 4b covers the 36 capability-ready staples before any capability entry, so no ready card waits.

**Risks.** Misparse (answered above). Grammar growth that outpaces review, answered by the catalog-wide diff. Manifest size, one row per Oracle face (over 32,000). CI time for one generated scenario per complete card, to be measured at entry 3. The overlay shares the parser's reading, so it can show a confident wrong mapping on a Covered card; it shows the tier for that reason.

### 11. State Growth And Performance

**Today.** Every budget passes, but the decision step's margin is thin: p95 2.82 ms against 5 ms, a 1.8x margin (D1, Performance, run 3). Each decision enumerates legal actions twice and hashes the full state, with every object's embedded capability. Modifier lookups are quadratic in battlefield size. The event list grows inside state, but only its count and chain are hashed (D1, Growth Projection; Strain Ranking 11 and 12).

**Options.**
- (a) Wait for a budget to fail.
- (b) Targeted fixes: enumerate once per decision, hash card identity instead of the embedded record, memoize the layer projection, and index trigger listeners.
- (c) Persistent structures with free forks and sparse replay checkpoints (phase.rs, Argentum). D3 says to avoid deep copies (XMage, Forge) (D3, Lessons, area 11).

**Recommendation.** (b). Grimoire's immutable records already give structural sharing for search. Replay has a 161x margin, so sparse checkpoints are not needed yet. One small change, `trim-decision-step-cost`, removes the double enumeration in `RulesEngine.BindLegalAction` and stops hashing the full `CardCapability` per object, hashing its card identity under the bundle digest instead. It is placed by route 2, immediately before the trigger system (entry 14). **Saving:** the budget keeps its room as surface's extra events, trigger matching, and layered reads arrive, rather than all three fighting inside one framework change. The layer memo and the listener index belong to their own frameworks.

**Cost.** Outside D2, an estimated 5.

**Staples.** None.

**Risks.** Changing what is hashed is a state-model change, so v+1 and regenerated walks. The machine is shared and never fully idle (D1, What This Assessment Could Not Do), so every performance record states its load.

### 12. Engine Versioning Under Frequent Capability Changes

**Today.** One engine version, bound into the bundle digest. Any bump makes old replays return `snapshot_digest_mismatch`, and the 24 walks are regenerated. Stack identifiers embed the event count, so any event-model change ripples through identifiers and hashes (D1, Replay And Engine Versioning).

**Options.**
- (a) One whole-engine bump per behavior change, as today.
- (b) Finer, per-subsystem versions. No surveyed project does this (D3, Lessons, area 12).
- (c) Replay migration. phase.rs refuses to rebind ambiguous saved decisions, which supports failing closed.

**Recommendation.** (a), with three changes:
- every roadmap change bumps the engine version once (v+1), even when it has several slices, as `surface-card-interactions` Decision 8 already does;
- stack identifiers leave the event count (area 9), which cuts churn for event-only changes;
- the capability bundle version becomes a digest of the bundle's own lowered records and tiers (area 10), so a grammar change regenerates only bundles whose cards it alters.

Walk regeneration is reviewed the way `close-commander-playtest-gaps` did it (its design D-5): compare the old and new traces' reason sets, and confirm each walk replays.

**Keeping the 24 walks stable under the parser.** All 48 distinct walk-fixture cards are Verified from entry 4a. No parser or grammar provenance is in `CapabilityBundle` (area 10), so a grammar change touches the walks only when it changes a walk card's records or tier, and that same change must update the card's Verified scenario, so every walk regeneration from the parser is a reviewed event, never a side effect. Engine-version bumps still regenerate the walks as before.

**Cost.** No D2 entry. The work is folded into entries 4a and 10.

**Staples.** None.

**Risks.** Walk churn on almost every entry is a fixed cost, about the same per change. The checkpoint's actual-effort record will show whether it needs tooling.

### 13. Testing At Scale And A Local Rules Reference

**Today.** Behavior tests are named after rules and built through the typed state model. Determinism is proven as properties over at least 32 seeds. A few pinned vectors fix canonical bytes ("Behavioral Test Specification"). Tests are not indexed by rule number. D1 checked D2's anchors against the Comprehensive Rules web page, which an agent read before anyone checked Wizards' terms, a recorded deviation (design, Resolved Questions).

**Options.** Per-card scenario tests (XMage, Argentum, phase.rs). Text-script games run without a client (Wagic, Arena). Dedicated layer and dependency tests (XMage). Rule-number annotations that let tests be indexed by rule (phase.rs) (D3, Lessons, area 13). Differential testing against another engine stays out of scope (design Non-Goals).

**Recommendation.** Four parts.
- **Template tests are support evidence.** Under area 10 a card is Covered only when every template it uses has parser goldens (text to tree) and rule-indexed engine template tests, and Verified (walk cards only) with its own scenario. Tests are no longer just regression protection: the manifest reads their results, so a missing or failing template test removes support from every card that uses the template.
- **Index tests by rule.** Behavior tests carry a rule-number trait. Each handler declares the rule anchors of its D2 capability. A test lists which D2 rule anchors no behavior test covers.
- **Check anchors against a local copy.** An explicit test, `[Fact(Explicit = true)]` like the performance tests, takes the path of an owner-supplied, Git-ignored Comprehensive Rules text file. It parses the file with the library's own `RulesetStructureParser`. It checks that every D2 `rules` anchor and every test's rule number exists in that edition, and records the file's SHA-256 and the edition date the owner gives. With no file it reports itself skipped, never passed.
- **Diff editions by digest.** Given two local editions, the same check compares the per-entry digests of every anchored rule number. It lists the anchors whose line changed, so the capability or test that cites them gets re-read. Only numbers and digests are compared and printed.

**Cost.** Outside D2, an estimated 3 (entry 2). It is placed by route 2 before the first capability entry (entry 6). **Saving:** each of the 31 capability entries from entry 6 on, entry 6 included, tags its own tests with rule numbers as it writes them and checks its new anchors once, instead of a later pass re-reading and tagging every behavior test those entries wrote and finding anchor errors after the code that cites them has landed.

**Staples.** None.

**The owner's suggestion (2026-11-27).** The owner wrote: "The rules should be downloaded locally IMO so that they can be referenced with ease... it is also worth considering something like building an AST from it".

- **What already exists.** Decision record 0002 and "Versioned Rules And Banlist Provenance Without Verbatim Redistribution" already store the rules' structure, minus the text. `RulesetStructureParser` (`src/backend/Grimoire.GameRules/Provenance/RulesetStructureParser.cs`, version `structural-v1`) turns a rules file into entries. Each entry has the rule number, parent number, depth, order, a heading title for top-level rules only, and a SHA-256 of the trimmed line. `rules-ingest` stores those rows in `mtg_rule_entries` with the source digest and parser version, from `--file` under the ignored `.tmp/catalog-imports/` import directory or from `--url`. No rule body is stored.
- **What a local check needs.** No new storage. It needs the explicit test above, plus a short procedure in the maintained tool's README: the owner downloads the rules text in a browser and saves it under `.tmp/catalog-imports/`, then runs the check (and, if wanted, `pnpm rules:ingest --file` for the database copy).
- **What 0002 allows.** It allows exactly this: ingestion from a local file that Git ignores, persisted numbers, headings, digests, and conformance coverage, and tests that "deliberately exercise a local ignored input file". A local, ignored, never-redistributed copy kept for reference is not a commit.
- **What would need a new decision.** Committing any rules text, including headings, to the repository. Displaying it. Top-level headings in the overlay (area 10) fall within 0002, which persists them and forbids displaying full text, not headings. Storing it in a durable shared environment, which 0002 sends to legal and commercial review. 0002 is also silent on committing a number-only manifest, which a CI version of the anchor check would need. Treat that as a new decision too, not an inference from 0002.
- **Who downloads.** Wizards' General Terms (section 2.2(i)) bar agents and scripts from reading its sites, which is why D10 records that the agent stopped. So the download is something the owner does, by hand, in a browser. No agent fetches it, and the anchor check reads only the local file. The same reasoning says `rules-ingest --url` should not be pointed at a Wizards page by an agent or by CI. `--file` is the route.
- **Does a parsed tree add value?** The structural tree is already what is stored: numbers with parents and depth. A deeper parse of the rule sentences into conditions and actions would be built from the body text. Stored, it would be a derivative of that text, which 0002 does not cover, so it would need a new decision record. It would also add little for this engine. For rule prose, D3's lesson holds: a parse of the rules' sentences would be useful at most as an auditor, because rule prose does not turn into engine code mechanically. Card text is different and now has a parser (area 10), because Oracle text is templated and each template lowers to a closed record that tests on both sides can check. One modest extension would stay within numbers: cross-reference edges (rule A cites rule B), computed in memory and kept as number pairs, to find tests affected by a changed rule. **Recommendation:** no syntax tree now. Revisit cross-reference edges if the edition diff shows that changed anchors are hard to trace.

**Risks.** The check is only as current as the owner's local file. It cannot run in CI without the decision above, so it runs at each checkpoint and in any change that adds anchors.

### 14. Formats And Variants

**Today.** `Format` is a small record that only Commander resolves. `PlayerCount` and `DeckSize` are unused. Commander logic sits in at least eleven engine files, and deck legality lives in the server (D1, Format And Variant Modeling; Strain Ranking 13).

**Options.** A format as a composition of rule modules plus a deck-legality definition: Wagic's rule files, XMage's per-variant game classes and validator plugins, Forge's game-type enumeration, and Cockatrice's legality data. Keep player count a parameter from the start, since Magarena is stuck at two players (D3, Lessons, area 14; Five Lessons, 5).

**Recommendation.** A `Format` names its rule modules (seat count, starting life, opening hand and mulligans, command zone and tax, commander damage, the 903.9 choices, identity mana) and its deck rules. General transitions call module hooks instead of testing for Commander. The owner chose Commander only, so `cap.format-boundary` stays where D7 ranks it, last, with `companion`. Until then, every Commander-specific capability change keeps its logic in Commander-named partials, following `GameState.CommanderZone.cs`, so the boundary later moves fewer branches. The two-player and other-format work in D7 ("What A Non-Commander Format Would Need") stays out of the roadmap.

**Cost.** `cap.format-boundary` 8 and `cap.companion` 5.

**Staples.** D7 step 57: 13 points, 1 staple (Jegantha), 300 cumulative. Roadmap entry 37.

**Risks.** The longer it waits, the more Commander branches it moves. The partials rule limits that.

### 15. Progress Tracking And The Learning Loop

This area follows design Decision 17.

**Support truth comes from the engine.** Progress is counted only from the library's coverage report, the support manifest (area 10), and the committed mappings, never from a hand-kept list. The measures:
- staples supported (46 of 300 supported today; from entry 4a counted as Covered, with Verified beside it);
- the staple-curve position (82 unlocked today);
- milestone decks playable: the readiness gate passes with every card Covered (none today);
- catalog cards supported (704 of 32,643 Commander-legal supported today; from entry 4a counted as Covered, with Verified beside it);
- parse coverage across the catalog: cards Complete, Partial, and Failed, and the templates and capabilities that block the most cards (from entry 3).

**Maintained home: `scripts/rules-coverage/`.**
- `scripts/rules-coverage/staple-coverage.mjs`: the D6 tool, with every mode.
- `scripts/rules-coverage/staple-coverage.test.mjs`: tests for the tool.
- `scripts/rules-coverage/README.md`: the method, the validate-stack steps of design Decision 6 guards 1 to 4, and the owner-run rules-file procedure from area 13.
- `scripts/rules-coverage/data/`: the inputs and outputs listed under What Moves.

**Why there.**
- AGENTS.md keeps .NET source under `src/backend`, .NET tests under `tests/`, and the catalog seed under `src/catalog-seed/mtg`. Repository tooling lives in `scripts/`, one folder per tool (`scripts/stack/`, `scripts/perf/`, `scripts/operations-evidence/`), the last two with their own README.
- The tool is a Node script that uses only built-ins, like those. Its JSON inputs are tool data, not .NET fixtures or catalog seed, so keeping them beside the tool gives each follow-up change one folder to edit.
- `scripts/naming/terms.json` must list `scripts/rules-coverage/**` under `rulesPaths`. The naming checker treats `.json` files as data and does not scan their contents, but it scans the tool's source and README, whose prose about the rules (for example "target" followed by "token" or "identity") matches its banned target forms outside `rulesPaths`.

**New `mtg-rules-capabilities` requirement: "Maintained Staple And Milestone Deck Coverage Tracking".** Intent: the repository keeps one committed tool and its pinned inputs: the capability taxonomy, the staple and deck capability maps, the milestone decks, the staple and deck support extracts, and their digests. They produce the staple ranking and the deck milestones from committed files alone. Any change that adds, splits, merges, or removes a capability, or changes a staple's or milestone-deck card's support, must do four things in the same change: update the taxonomy and maps, regenerate the support extracts from a fresh catalog coverage report, rerun `rank` and `deck` twice with byte-identical output, and commit inputs, pins, and outputs together. A check must confirm that the committed outputs regenerate byte-identically from the committed inputs and the committed catalog seed, and it must need no stack. Because `rank` pins the seed's digest and requires D5 to match the staple list derived from the seed, a change that refreshes `src/catalog-seed/mtg` must, in the same change, re-pin the seed and manifest digests, re-derive the staple list, map each staple that enters it and drop each that leaves, update milestone-deck Oracle IDs that changed, regenerate the support extracts, and regenerate the outputs; when the derived list and support are unchanged, re-pinning and regenerating suffices. The check must fail with a distinct seed-mismatch error, so a seed refresh cannot land with stale tracking. Progress is read from those outputs and the coverage report, never from a hand-kept list. The tool's outputs are diagnostic and must never change a card's support.

**What moves there.**
- The tool (D6).
- D2.
- D5.
- The deck map (`deck-capability-map.json`).
- The milestone decks (`milestone-decks.json`).
- Both support extracts (`staple-support.json`, `deck-support.json`).
- The pins (an `inputs.json` holding the seed, coverage-report, and MTGJSON digests).
- The two outputs (`staple-coverage.json`, `deck-milestones.json`).

**What stays out.**
- **EDHREC data.** The sample never goes into Git (design Decision 5). The `gate` mode moves with the tool, but it runs only on an owner-collected, ignored sample, and the requirement does not call for it.
- **MTGJSON raw files.** They stay ignored. Only their digests and the derived `milestone-decks.json` are committed.
- **The coverage report.** About 97 MB, it stays ignored. Only its digest and the extracts are committed.
- **Narratives.** The archived `staple-coverage.md` and `deck-milestones.md` stay in the archive. After the move, no one edits the archived copies.

**A defect the move must fix.** `pnpm playtest:coverage --json` fails with `ENOBUFS` on the catalog report, because `scripts/stack/stack.mjs` buffers a one-shot's stdout at 64 MiB (`maxBuffer`) (design, Implementation Evidence, task 6.1). This change has the operator wrapper stream the report to its host path, which restores conformance with "Capability Coverage Commands". Otherwise every capability change would need the scratch runner.

**Per-change evidence.** Every roadmap change records these in its design's Implementation Evidence:
1. the estimated points from this document;
2. the actual effort, as the points the change would be estimated at in hindsight, plus its commit count;
3. capabilities it added, split, merged, or found unneeded;
4. corrections it made to D5 or the deck map;
5. staples and milestone decks unlocked, predicted against actual (the roadmap table's figures are the prediction);
6. its effect on the performance budgets: the explicit performance command's p95 values, with machine load.

This document adds two items:
7. the productions and templates it added, the reviewed sample for each new production, the cards it moved to Covered (and any to Verified), and the catalog-wide diff of trees and tiers;
8. its walk, AI policy, and fingerprint effects as they actually landed.

**Checkpoint procedure.** It runs at each milestone deck, and at least after every third roadmap change. It is the first task of the next follow-up change, not a change of its own. It does five things:
1. compute the ratio of actual to estimated points, separately for frameworks and mechanics;
2. scale the efforts of capabilities not yet built by that ratio, and snap each to the nearest Decision 8 value;
3. fold in the mapping corrections;
4. rerun `rank` and `deck`;
5. reorder the follow-ups not yet proposed.

Two additions for review:
- a tie between two scale values snaps to the higher one;
- a kind's ratio is applied only once at least two capabilities of that kind have landed.

A checkpoint may change efforts, mappings, the milestone decks, and the order. It may not change the support model, the invariants, or a decision record.

**Where the order lives.** In this archived document until the first checkpoint. After that, in a "Re-Plan Checkpoint" section of the design of the latest change that carried a checkpoint, next to the regenerated tool outputs. No document under `docs/` holds the order, and nothing under `docs/` is a ledger.

### Invariant Check

The five invariants: purity and determinism; replay bound to the bundle digest; closed typed rules outcomes; a versioned engine for every behavior change; support never inferred from Oracle text, a family name, or registry membership alone. "Holds" means the recommendation adds no clock, randomness, I/O, unversioned change, untyped failure, or text-based support.

| Area | Purity And Determinism | Replay Bound To Digest | Closed Typed Outcomes | Versioned Engine | Support Not Inferred |
| --- | --- | --- | --- | --- | --- |
| 1 Handlers | Holds: a static, ordered registry, with no runtime reflection order | Holds | Holds: handler failures use the existing closed codes | No bump, because there is no behavior change. Byte-identical walks prove it | Holds: a handler for a kind does not make any card supported |
| 2 Layers | Holds if dependency sorting tie-breaks ordinally and the memo equals a fresh computation | Holds: only base state is hashed | Holds: new codes join the published sets | v+1 | Holds |
| 3 Replacement | Holds: ordering choices are pending decisions, not heuristics | Holds | Needs care: "replaced", "modified", and "prevented" outcomes form a closed set | v+1 | Holds |
| 4 Triggers | Holds if listener and APNAP order are ordinal | Holds | Holds | v+1, once per change, as in surface's Decision 8 | Holds: listening comes from closed lowered records; text is never read during a game |
| 5 Characteristics | Holds | Holds | Holds | v+1 | Holds |
| 6 Targeting | Holds | Holds | Holds: partial fizzle is a rule, not an approximation | v+1 | Holds |
| 7 Decisions | Holds: options are bound by the engine and ordered APNAP | Holds: decisions are actions in the trace | Holds: each decision kind has closed error codes | v+1 | Holds |
| 8 Turns | Holds | Holds | Holds | v+1 | Holds |
| 9 Objects | Holds: identifiers come from a counter in state, not from time or randomness | Holds | Holds | v+1 | Holds |
| 10 Card support | Holds: the parser runs when a session's bundle is built and in CI, never in a game; the manifest is passed in, not read by the library; the kernel still receives only closed records | Holds: lowered records and tiers are in the bundle and its digest; parser and grammar provenance stay outside `CapabilityBundle` | Holds: parse outcomes and schema rejections are closed sets | The capability bundle version changes when a bundled card's records or tier change. The engine version does not, unless behavior changes | **Changed form, residual risk named.** "Never from Oracle text alone" now means Covered rests on a complete parse that round-trips plus parser template tests, engine template tests, and the card's generated engine scenario. Residual risk: two templates composing wrongly, or a reading the round trip cannot detect. The owner directed this model on 2026-11-27 and is asked to accept the residual risk explicitly at task 8.4 |
| 11 Performance | Holds: memos equal fresh computations | Holds | Holds | v+1 when what is hashed changes | Holds |
| 12 Versioning | Holds | Strengthened | Holds | It is the rule itself | Holds |
| 13 Testing | Holds: the explicit check never runs in the kernel | Holds | Holds | None (tests only) | Holds: anchors are provenance, not support |
| 14 Formats | Holds | Holds: the format is part of the bundle digest | Holds | v+1 | Holds |
| 15 Tracking | Holds: the tool's outputs and the manifest are byte-identical across runs | Not affected | Not affected | Not affected | **Needs care:** the tool reports tiers only from the engine's coverage report and the manifest, and never sets them |

One recommendation asks the owner to accept a residual risk: area 10's support model, which the owner directed, rests on parser and engine coverage rather than hand-authored cards, and is accepted or rejected explicitly at task 8.4. No other recommendation weakens an invariant.

## Fit With Existing Work (Design Decision 10)

**`surface-card-interactions` is the first framework step.** This document confirms the order. In the roadmap it is the first D2 framework (entry 4).
- Triggers and the replacement pipeline both need closed, caused events.
- More decisive: its own design (Decision 9) says the change that lands second must redo every new `AppendEvent` call site's cause and every new effect's signature. 32 capability changes follow (31 without the registry), and each adds events and effect kinds. Landing it first means each of those adds its own causes and signature as it goes, instead of surface redoing them all at the end.
- Its plan has already been through review rounds.
- **Surface before the registry, not after.** D1 (Where The Taxonomy Meets Interaction Categories) notes that `InteractionSignatures.Of` becomes a thirteenth per-kind switch unless the registry lands first. Two ways to avoid that were weighed:
  - *Registry first (entry 4), surface second.* Surface declares each signature on its handler and never writes the switch. The cost: re-planning surface's signature slice and its "Declared Interaction Signatures" requirement, another plan review, and 8 points of delay for the framework that triggers and replacement need. Its owner approval (task 1.5) is still open, so re-planning is possible but not free.
  - *Surface first (entry 4), registry second (entry 5).* Surface lands as reviewed. The registry, which is already folding twelve per-kind switches into handlers, folds the thirteenth too: about 31 more cases in a change whose proof is byte-identical walks. The cost is that one switch is written and then moved, an estimated 1 point inside entry 5, with no extra review.
  - **Recommendation:** surface first. Moving one switch inside a mechanical refactor costs less than re-planning a reviewed change. The trade is about 1 point of throwaway work, against keeping surface's plan and its 8 points at the front. Route 2 is still honored, because surface adds no effect kind, so the registry's first saving lands at entry 6.
- **The trade:** `closed-events-with-causes` moves from D7 step 11 to the front, so the 50 staples of D7's opening steps 1 to 10 (57 points) each arrive 8 points later.
- **One correction it needs.** It claims `rules-engine-2`, but `close-commander-playtest-gaps` already published that version (D1, Leads). When it applies, its version effect is v+1 from the version then current, and its Decision 8, Decision 9, and versioning scenario text should be rebased. D1 confirmed its inventory of 37 event types at the pin, including `commander_zone_chosen`.

**The parser and `surface-card-interactions`.** Surface's declared interaction signatures become support evidence: each card's generated smoke scenario asserts the signature and caused events its tree's handlers declare, and the overlay can show the card's interaction profile beside its spans. Ordering: the parser lands in shadow mode before surface (entry 3) and switches bundles after it (entry 4a), so surface lands as reviewed on provider-built bundles, and entry 4a carries surface's curated per-provider-family card tests over to templates. Switching first would force a re-plan of those tests in a reviewed change, the same trade weighed for the registry.

**Interaction signatures and the taxonomy keep separate vocabularies.** They answer different questions: what a card does to a game, against what the engine must be able to do. A category usually spans several capabilities (D1, Where The Taxonomy Meets Interaction Categories). They should not share names. With the handler registry (entry 5), each handler declares both its D2 capability ID and its interaction signature. The mapping between the two vocabularies then lives on the handlers, with no separate table. Surface's rule that a category joins only when something produces it fits the roadmap: each capability change adds the categories its effects produce, such as token creation and recursion.

**Area 7 generalizes `close-commander-playtest-gaps`' `ZoneChoices`.** It does not replace it. The queue moves to `GameState` as closed decision kinds, and the commander choice becomes the first kind (area 7). After that change and `cap.commander-zone-choice-any-cause` (entry 7), area 3 keeps only rule 903.9b, hand or library, at entry 28.

**Engine versions are relative.** Every entry that changes rules behavior or the state model states v+1 and its effect on the 24 walks, the AI policy version, fingerprints, and the performance budgets (Effects table below).

## The Two Orders And The Recommendation

### Staple Order (D7 With D10's Tail)

- **How it runs.** D7's 57 greedy steps unlock all 300 staples at 372 points. D10's 11 deck-only steps (58 to 68) follow, ending at 405.
- **When decks become playable.** Draconic Domination at step 63 (390 points), Breed Lethality at 66 (397), Scions & Spellcraft at 67 (400), and Vampiric Bloodlust at 68 (405). No deck is playable before every staple is unlocked.
- **What it delays.** The decks. Every one of them waits for capabilities no staple needs.
- **What it gains.** The steepest staple curve: 132 staples at 57 points, 161 at 104, and 255 at 231.

### Deck-First Order (D10)

- **How it runs.** Each step completes the deck with the cheapest remaining closure.
- **When decks become playable.** Breed Lethality at 240 points (189 staples), Draconic Domination at 299 (253), Vampiric Bloodlust at 323 (257), and Scions & Spellcraft at 346 (269). All 300 staples are unlocked at 405.
- **How much sooner than the staple order.** Breed Lethality 157 points sooner, Draconic Domination 91, Vampiric Bloodlust 82, and Scions & Spellcraft 54. The first playable deck comes about 150 points sooner (240 against 390).
- **What it delays.** Measured at deck completion, because D10 defines no order inside a deck, 204 staples arrive later than in the staple order, by a median of 136 points. Timeless Lotus waits longest (320 points later). Brainstorm and four game-changer tutors (Vampiric, Enlightened, Mystical, and Worldly) wait 292 points. At 240 points it has 189 staples against the staple order's 259. All 300 staples come 33 points later (405 against 372).

### Recommended Blend

**The rule.**
- Milestones go deck-first, in D10's order.
- Inside each milestone, capabilities follow D7's greedy procedure, restricted to that deck's closure.
- A capability outside the current deck joins when, where it is placed, it unlocks at least 2 staples per point.
- Three placements are made by hand:
  - `library-placement` goes with pending decisions. It brings 5 staples for 3 points, four of them game-changer tutors.
  - `enters-tapped-permanents` and `extra-land-drops` go with the first small effects. Neither has a prerequisite, and together they bring 2 staples for 3 points.
- Capabilities are then grouped into bounded changes by subsystem.

**Results, without the handler registry, for comparison with the committed orders.** Every comparison below uses one basis: the roadmap table's entries with the registry's 8 points removed, against D7's steps and D10's deck-first steps. A staple's arrival is the cumulative points at which its closure is complete. The 82 staples ready at 0 arrive at 0 in every order and count as "same".
- Breed Lethality: 256 points, 227 staples.
- Draconic Domination: 305 points, 264 staples.
- Vampiric Bloodlust: 328 points, 267 staples.
- Scions & Spellcraft: 348 points, 272 staples.
- All 300 staples: 405 points.
- Add 8 points to each figure for the registry (264, 313, 336, 356, 413).

**What it costs, against deck-first.** Each deck becomes playable 16, 6, 5, and 2 points later.

**What it gains, against deck-first.**
- 38 more staples at the first milestone (227 against 189).
- 203 staples arrive earlier, by a median of 114 points; 14 arrive later, by a median of 5; 83 are the same.
- The four game-changer tutors arrive at 66 points instead of 346, and Demonic Tutor at 17.

**Against the staple order.**
- Decks become playable 141, 85, 77, and 52 points sooner.
- 160 staples arrive later, by a median of 15 points. The largest delays:
  - Propaganda and Ghostly Prison, 308 points later. They wait for `attack-taxes` in the fourth deck.
  - Orcish Bowmasters and Faerie Mastermind, 162 points later. They wait for `flash-and-timing-permissions`.
  - Seven trigger-doubling and triggered-mana staples, such as Isshin and Yarok, about 162 points later. They wait for after the fourth milestone.
- 57 staples arrive earlier, by a median of 22 points. Muldrotha and Faithless Looting come 182 points earlier, because Breed Lethality needs graveyard casting.
- 83 arrive at the same point, including the 82 ready at 0.

**The knob.** The 2-staples-per-point allowance is a dial the owner can turn. Each figure below is the same greedy (deck-first between milestones, D7's greedy inside, the allowance for outside capabilities) with the three hand placements kept and only the threshold changed. At 2 it gives the roadmap's 256 points with 227 staples.
- at 3, Breed Lethality lands at 251 points with 216 staples;
- at 1.5, at 266 points with 242 staples;
- at 1, at 280 points with 259 staples, which equals the staple order's count at 240 points.

Without the hand placements the same runs give 245/208 at 3, 250/218 at 2, 265/241 at 1.5, and 280/259 at 1.

| Order | Breed Lethality | Draconic Domination | Vampiric Bloodlust | Scions & Spellcraft | All 300 Staples |
| --- | --- | --- | --- | --- | --- |
| Staple order (D7 + D10 tail) | 397 (step 66) | 390 (step 63) | 405 (step 68) | 400 (step 67) | 372 |
| Deck-first (D10) | 240, 189 staples | 299, 253 | 323, 257 | 346, 269 | 405 |
| Blend, without the registry | 256, 227 | 305, 264 | 328, 267 | 348, 272 | 405 |
| Staple order's staples at the blend's cost | 268 at 256 | 284 at 305 | 294 at 328 | 297 at 348 | — |

**Recommendation.** The blend. It reaches the four-seat mirror game (M1) within 16 points of the cheapest possible, and a full table (M4) within 2. It also keeps the staple curve close to D7's over the first 100 points (119 against 122 at 50 points, 146 against 132 at 100) and brings 10 of the 16 game-changer staples in before M1. Rhystic Study, Smothering Tithe, Jeska's Will, Cyclonic Rift, Teferi's Protection, and Orcish Bowmasters come after it. The owner picks the staple order, deck-first, or the blend, and the allowance, at task 8.4.

**The owner's pick (task 8.4, 2026-11-27).** The blend. The allowance stays at the recommended 2 staples per point, which the orchestrator kept after the owner said the knob was unclear. Re-plan checkpoints may tune it from measured results.

### Where The Roadmap Differs From D7

1. **Entries 1, 2, 3, 4a, 4b, 5a, and 13** are structural changes with no D2 entry, placed by route 2 (areas 15, 13, 10, and 11 above). Cover entries 24a, 28a, and 30a split later decks' coverage out of the finish entries (Roadmap Table notes). Entry 1 is first because Decision 17 requires it.
2. **`closed-events-with-causes`** moves from step 11 to entry 4, to avoid rework (Fit With Existing Work).
3. **`effect-handler-registry`** is not in D7's ranking at all (no gain). It is placed by route 2 after `surface-card-interactions` and immediately before step 1's work (area 1; Fit With Existing Work).
4. **Deck-first.** Every capability in a milestone deck's closure moves ahead of D7's later staple-only steps. The table lists the moves of several D7 steps or more that a deck explains; moves of a step or two from grouping (item 7) are not listed. "D7 rate" is the staples per point of the D7 step that holds it, and "Needed by" counts the staples whose closure contains it. **The trade is the same for every row:** its points are spent before staple-only capabilities that pay more, and every staple deferred past that milestone waits that many points longer. Rhystic Study and Smothering Tithe, for example, wait for M2 because `unless-pays-choices` and `hexproof-and-ward` pay more than one staple per point but sit outside Breed Lethality.

   | Capability | D7 Step To Entry | Points | D7 Rate | Needed By | Deck |
   | --- | --- | --- | --- | --- | --- |
   | `replacement-pipeline` | 43 to 22 | 21 | 10 for 26 (with bounce and commander replacement) | 15 staples; 4 unlock at entry 22 | All four |
   | `copying` | 46 to 23 | 8 | 4 for 11 (with change-targets) | 4 | All four |
   | `face-down-permanents` | 56 to 23 | 8 | 1 for 8 | 1 | 4 |
   | `control-change` | 51 to 21 | 5 | 1 for 5 | 1 | 1, 2, 4 |
   | `type-changing` | 53 to 21 | 3 | 1 for 6 (with station) | 2 | 1, 2, 4 |
   | `play-from-graveyard` | 42 to 10 | 5 | 2 for 5 | 2 | 1, 4 |
   | `first-and-double-strike` | 39 to 19 | 3 | 5 for 11 (with planeswalkers) | 3 | All four |
   | `menace`, `multiple-blockers` | 41 to 19 | 5 | 2 for 5 | 2 each | 1, 2, 4 |
   | `restrictions` | 44 to 19 | 3 | 2 for 3 | 2 | 1, 4 |
   | `equipment` | 38 to 21 | 5 | 4 for 8 (with hexproof-and-ward) | 3 | All four |
   | `bounce` | 43 to 24 | 2 | 10 for 26 (with the pipeline and commander replacement) | 6 | All four |
   | `mana-cost-symbols` | 33 to 24 | 3 | 7 for 11 (with double-faced cards) | 6 | 1, 2, 4 |
   | `play-from-exile` | 40 to 26 | 5 | 2 for 5 | 3 | 1, 2, 3 |
   | `delayed-triggers` | 34 to 27 | 5 | 4 for 7 (with enter-attacking) | 4 | 1, 2, 3 |
   | `attack-requirements` | 47 to 27 | 3 | 1 for 3 | 1 | 1, 2, 3 |
   | `extra-turns-and-phases` | 52 to 27 | 5 | 1 for 5 | 1 | 3 |
   | `protection` | 45 to 29 | 5 | 2 for 5 | 3 | 2 |
   | `phasing`, `life-change-locks` | 55 to 30 | 7 | 1 for 7 | 1 each | 2 |
   | `sagas` | 50 to 31 | 5 | 2 for 8 (with flicker) | 2 | 1 |
   | `color-changing` | 54 to 31 | 2 | 1 for 5 | 1 | 1 |
   | Deck-only, never ranked by D7: `block-multiple-attackers` (entry 19), `mana-payment-substitutes` and `mana-spent-records` (24), `player-auras` and `mana-retention` (28), `remove-from-combat` and `regeneration` (29), `face-down-exile` and `text-changing` (30), `split-and-adventure-cards` (31), `exile-until-source-leaves` (32) | D10 steps 58 to 68 | 33 in all | 0 | 0 | As in D10 |

   In total the deck-driven rows cost 141 points that D7 spends later or never; 33 of them unlock no staple at all. M1 carries 80 of them: the M1 rows from `replacement-pipeline` to `mana-cost-symbols` (71) and three deck-only capabilities (9).
5. **Capabilities outside each deck are deferred.** These include `attack-taxes` (step 7), `unless-pays-choices` (19), `mana-from-effects` (18), `flash-and-timing-permissions` (27), and `trigger-doubling` and `triggered-mana-abilities` (29 and 32). The allowance pulls five of them forward before M1: `cant-be-countered`, `sacrifice-self-mana-cost`, `haste`, `edicts`, and `static-anthems`.
6. **Three hand placements:** `library-placement`, `enters-tapped-permanents`, and `extra-land-drops` (the rule above).
7. **Grouping.** Capabilities are grouped by subsystem, not one greedy step per change. For example, `turn-structure` lands before the layer system so that `until-end-of-turn-effects` can come with layers. The greedy order inside a milestone moves by at most a few points as a result.

## Roadmap

### Common Rules For Every Entry

- **Traits once.** Each capability entry implements its trait once: the handler, the grammar productions that recognize its wording, and template tests on both sides (parser goldens and rule-indexed engine tests), with a reviewed sample for each new production. Every catalog card whose templates are then all covered becomes Covered with no card-specific work. The entry brings to Covered every staple it unlocks and every card it unlocks in the milestone deck in progress, adding productions for any wording of theirs not yet recognized. A card in more than one milestone deck belongs to the earliest milestone deck that contains it (Breed Lethality, then Draconic Domination, Vampiric Bloodlust, and Scions & Spellcraft). Cards of a later deck that earlier entries unlocked go to that deck's cover entry (24a, 28a, 30a). With this rule, a deck is playable once its finish and cover entries land and the readiness gate passes.
- **Version pins.** Every entry whose AI column says "+1" also modifies commander-playtesting "Playtest Readiness Inputs And Snapshot Adapter", which names the AI policy version, and updates the diagnostics allow-list `PlaytestAiPolicyVersions` in `DiagnosticEvents.Playtesting.cs` and the tests that pin the version, as `close-commander-playtest-gaps` did (its design D-5). Entry 4a removes the fixed capability version from the same requirement and allow-list file (area 10).
- **Evidence.** Each change records the eight items of area 15.
- **Checkpoints.** A checkpoint task leads the entries marked "Yes" in the Checkpoint column, under the area 15 cadence. Every roadmap change counts toward "at least after every third roadmap change", structural and coverage-only entries included, so no more than three changes land between checkpoints. The change after each milestone entry carries that milestone's checkpoint. Carriers: 3 (after 1 and 2, because entry 4 cannot carry one), 4a, 5a, 8, 11, 14, 17, 20, 23, 24a (M1), 27, 28a (M2), 30a (M3), 33 (M4), and 36. None falls on entry 4, the existing reviewed change.
- **Relation to the two existing changes.** Every entry builds on `close-commander-playtest-gaps` (archived) and assumes `surface-card-interactions` has landed. The Relation column names only a direct dependency or edit.
- **Sequential.** Entries run one at a time, in table order. Every entry that changes support, capability or coverage alike, must regenerate the support manifest, the shared support extracts, pins, and tool outputs under the tracking requirement, and adds productions and tests to the same sets, so no two of them have disjoint write scopes. The only allowed overlaps are entries 2 and 3, which change no support (3 runs in shadow mode): either may run beside entry 4 with explicit file ownership (AGENTS.md).
- **Common requirements.** Every capability entry modifies "Verified Typed Primitives And Authored Provider Coverage" (the covered template list), "Safe Current-Legal-Action Application And Deterministic Gameplay Foundation" (the modeled foundation list), and "Target Closed Unsupported Outcome Catalog" (codes added or retired). The Effects table names only the requirements beyond these.

### Roadmap Table

"Structural est." is outside D2. Points, staples, and decks are cumulative. Decks are numbered as in D10: 1 Scions & Spellcraft, 2 Vampiric Bloodlust, 3 Draconic Domination, 4 Breed Lethality.

| # | Proposed Change | Milestone | Scope (D2 capabilities, effort) | Prerequisites | Points (Cum.) | Staples | Decks | Cards To Cover | Checkpoint |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | `promote-rules-coverage-tracking` | M0 | None. Structural est. 5 | None | 0 (0) | 82 | — | 0 | — |
| 2 | `index-rules-tests-by-number` | M0 | None. Structural est. 3 | 1 | 0 (0) | 82 | — | 0 | — |
| 3 | `compile-cards-from-oracle-text` | M0 | None. Structural est. 13 | 1, 2 | 0 (0) | 82 | — | 0 | Yes |
| 4 | `surface-card-interactions` (existing) | M0 | `closed-events-with-causes` 8 | None | 8 (8) | 82 | — | 0 | — |
| 4a | `switch-bundles-to-compiled-cards` | M0 | None. Structural est. 8 | 3, 4 | 0 (8) | 82 | — | 113 migrated; 48 walk cards Verified | Yes |
| 4b | `cover-capability-ready-cards` | M0 | None. Structural est. 5 | 4a | 0 (8) | 82 (82 Covered) | — | 61 | — |
| 5 | `route-effects-through-handlers` | M0 | `effect-handler-registry` 8 | 4, 4a | 8 (16) | 82 | — | 0 | — |
| 5a | `show-card-rules-overlay` | M0 | None. Structural est. 8 | 2, 4a, 5 | 0 (16) | 82 | — | 0 | Yes |
| 6 | `add-tutors-and-life-effects` | M1 | `tutor-to-hand` 2, `life-gain-and-loss-effects` 2, `cant-be-countered` 2, `enters-tapped-permanents` 1, `extra-land-drops` 2 | 4a, 5 | 9 (25) | 91 | — | 10 | — |
| 7 | `model-targets-and-modes` | M1 | `target-model` 8, `commander-zone-choice-any-cause` 2, `modal-spells` 3, `general-sweepers` 2 | 2, 5 | 15 (40) | 107 | — | 18 | — |
| 8 | `model-costs` | M1 | `cost-model` 8, `alternative-and-additional-costs` 5, `sacrifice-outlets` 2 | 5 | 15 (55) | 119 | — | 12 | Yes |
| 9 | `add-pending-decisions` | M1 | `pending-decisions` 8, `library-placement` 3, `library-manipulation` 3, `discard-effects` 2, `graveyard-recursion` 3 | 5 | 19 (74) | 132 | — | 14 | — |
| 10 | `add-object-identity` | M1 | `object-identity` 8, `play-from-graveyard` 5 | 5 | 13 (87) | 134 | — | 2 | — |
| 11 | `model-characteristics` | M1 | `characteristic-model` 8, `deathtouch` 2 | 5 | 10 (97) | 136 | — | 2 | Yes |
| 12 | `add-tokens` | M1 | `tokens` 5, `sacrifice-self-mana-cost` 2, `player-group-scopes` 1, `x-costs` 2 | 10, 11 | 10 (107) | 146 | — | 10 | — |
| 13 | `trim-decision-step-cost` | M1 | None. Structural est. 5 | 11 | 0 (107) | 146 | — | 0 | — |
| 14 | `add-trigger-system` | M1 | `trigger-system` 13, `leaves-battlefield-triggers` 3 | 4, 9, 10, 13 | 16 (123) | 168 | — | 23 | Yes |
| 15 | `add-general-abilities` | M1 | `general-activated-abilities` 3, `computed-amounts` 3, `general-cost-reduction` 3, `tap-untap-effects` 2 | 7, 11 | 11 (134) | 179 | — | 14 | — |
| 16 | `model-turn-structure` | M1 | `turn-structure` 8, `phase-and-step-triggers` 2 | 14 | 10 (144) | 183 | — | 4 | — |
| 17 | `add-layer-system` | M1 | `layer-system` 13, `until-end-of-turn-effects` 2, `ability-granting` 3 | 10, 11, 16 | 18 (162) | 192 | — | 10 | Yes |
| 18 | `add-counters-and-keywords` | M1 | `counters` 8, `trample` 3, `haste` 1, `lifelink` 2 | 17 | 14 (176) | 203 | — | 33 | — |
| 19 | `add-combat-blocks` | M1 | `multiple-blockers` 3, `menace` 2, `first-and-double-strike` 3, `block-multiple-attackers` 3, `restrictions` 3 | 16 | 14 (190) | 205 | — | 7 | — |
| 20 | `add-board-effects` | M1 | `multi-target` 3, `edicts` 2, `as-enters-choices` 2, `reveal-from-library` 3, `static-anthems` 3 | 7, 9, 17 | 13 (203) | 219 | — | 21 | Yes |
| 21 | `add-control-and-equipment` | M1 | `control-change` 5, `equipment` 5, `type-changing` 3 | 17 | 13 (216) | 221 | — | 3 | — |
| 22 | `add-replacement-pipeline` | M1 | `replacement-pipeline` 21 | 4, 9, 10 | 21 (237) | 225 | — | 7 | — |
| 23 | `add-copies-and-face-down` | M1 | `copying` 8, `face-down-permanents` 8 | 12, 17 | 16 (253) | 227 | — | 3 | Yes |
| 24 | `finish-breed-lethality` | **M1** | `bounce` 2, `mana-cost-symbols` 3, `mana-payment-substitutes` 3, `mana-spent-records` 3 | 8 | 11 (264) | 227 | 4 | 7 | — |
| 24a | `cover-draconic-domination-cards` | M2 | None. Coverage, not ranked | 24 | 0 (264) | 227 | 4 | 42 | Yes |
| 25 | `add-payment-choices` | M2 | `unless-pays-choices` 3, `hexproof-and-ward` 3, `resolution-payments` 3, `mana-from-effects` 2 | 7, 8, 9, 14 | 11 (275) | 239 | 4 | 17 | — |
| 26 | `add-casting-from-other-zones` | M2 | `cast-during-resolution` 5, `play-from-exile` 5, `put-onto-battlefield` 3 | 8, 9, 10, 16 | 13 (288) | 253 | 4 | 15 | — |
| 27 | `add-delayed-triggers-and-extra-turns` | M2 | `delayed-triggers` 5, `extra-turns-and-phases` 5, `attack-requirements` 3 | 14, 16 | 13 (301) | 257 | 4 | 8 | Yes |
| 28 | `finish-draconic-domination` | **M2** | `commander-zone-replacement` 3, `command-zone-abilities` 2, `creature-sourced-damage` 2, `player-auras` 3, `mana-retention` 2 | 22 | 12 (313) | 264 | 3, 4 | 14 | — |
| 28a | `cover-vampiric-bloodlust-cards` | M3 | None. Coverage, not ranked | 28 | 0 (313) | 264 | 3, 4 | 54 | Yes |
| 29 | `add-protection-and-regeneration` | M3 | `protection` 5, `remove-from-combat` 2, `regeneration` 2 | 7, 22 | 9 (322) | 266 | 3, 4 | 5 | — |
| 30 | `finish-vampiric-bloodlust` | **M3** | `phasing` 5, `life-change-locks` 2, `face-down-exile` 2, `text-changing` 5 | 10, 16, 17 | 14 (336) | 267 | 2, 3, 4 | 3 | — |
| 30a | `cover-scions-and-spellcraft-cards` | M4 | None. Coverage, not ranked | 30 | 0 (336) | 267 | 2, 3, 4 | 42 | Yes |
| 31 | `add-sagas-and-adventures` | M4 | `sagas` 5, `split-and-adventure-cards` 5, `color-changing` 2 | 11, 14, 17, 18 | 12 (348) | 267 | 2, 3, 4 | 5 | — |
| 32 | `finish-scions-and-spellcraft` | **M4** | `flash-and-timing-permissions` 2, `attack-taxes` 3, `exile-until-source-leaves` 3 | 8, 10 | 8 (356) | 272 | 1, 2, 3, 4 | 9 | — |
| 33 | `add-mana-and-trigger-doubling` | After M4 | `triggered-mana-abilities` 3, `trigger-doubling` 3, `enter-attacking` 2 | 14 | 8 (364) | 279 | all | 7 | Yes |
| 34 | `add-double-faced-cards-and-flicker` | After M4 | `double-faced-cards` 8, `flicker` 3 | 10, 11 | 11 (375) | 288 | all | 9 | — |
| 35 | `add-planeswalkers-and-emblems` | After M4 | `planeswalkers` 8, `emblems` 3 | 16, 18 | 11 (386) | 293 | all | 5 | — |
| 36 | `add-game-designations` | After M4 | `monarch` 3, `game-win-and-loss-effects` 2, `change-targets` 3, `opening-hand-actions` 3, `station` 3 | 7, 8, 9, 16, 18, 21 | 14 (400) | 299 | all | 6 | Yes |
| 37 | `add-format-boundary` | After M4 | `format-boundary` 8, `companion` 5 | None | 13 (413) | 300 | all | 1 | — |

- **Unscheduled.** `divided-effects` 2 and `mana-replacement` 3. No staple or milestone-deck card needs them. They are proposed when a card does, which brings the total to 418.
- **Structural total.** 47 points outside D2: entries 1 (5), 2 (3), 3 (13), 4a (8), 4b (5), 5a (8), and 13 (5). Against the hand-authoring plan (21 points) the parser costs 26 more structural points and removes the authoring of about 503 cards.
- **Cards To Cover.** The cards the entry must bring to Covered under the Traits Once rule: staples it unlocks plus cards of the deck in progress that it unlocks. Most become Covered through the entry's own productions; the count is the number the entry must confirm, not cards implemented by hand. Entry 4a also writes Verified scenarios for the 48 walk-fixture cards. About 503 in all, from `staple-capability-map.json`, `deck-capability-map.json`, `milestone-decks.json`, and `deck-support.json`: each unsupported card goes to the first entry whose capabilities complete its closure, or to its deck's cover entry when that is before the deck's milestone opens.
- **Cover entries (24a, 28a, 30a).** Per-card work is not ranked (design Decision 8) and these add no capability, so they carry no points. Each brings to Covered the cards of the next deck that earlier entries unlocked (42, 54, and 42), adding productions and template tests for any wording of theirs not yet recognized, with a reviewed sample per new production. Without them the finish entries 28, 30, and 32 would carry 56, 57, and 51 cards on top of their capabilities. Each runs in sequence, as the first change of its milestone. If the entry's own plan review finds every card of its deck already Covered, that entry folds into the next change and the checkpoint it carried moves with it, which keeps no more than three changes between checkpoints and one after each milestone. A deck is playable when its finish entry and its cover entry have both landed and the readiness gate passes.
- **Largest remaining entry.** Entry 18 must cover 33 cards (22 of them Breed Lethality cards that wait on counters) with 14 points. It stays one change because its cards prove its capabilities; its plan review may split the Breed cards out the same way.
- **Milestones.** M1 (entry 24) allows a four-seat mirror game of Breed Lethality. M4 (entry 32) is a full table of four different precons.
- **Post-M4 order.** Entries 33 to 37 follow D7's greedy among themselves. Taken in sequence, the ratios at each pick are 0.875 (entry 33), 0.82 (34), 0.45 (35), 0.43 (36), and 0.08 (37) staples per point. Planeswalkers come before game designations on ratio (5 staples for 11 points against 6 for 14).

### Effects Table

**Columns.**
- **Walks:** "regen" means all 24 walks in `tests/Fixtures/playtest/walks/walks.json` get new hashes, with reason sets compared.
- **AI:** "+1" means the AI policy version changes because the AI must score new decision kinds or apply new combat rules.
- **Fingerprints:** session fingerprints change whenever the bundle digest changes, through the engine or capability version. Deck fingerprints never change, because they hash deck contents only.
- **Performance:** every entry runs the explicit performance command. "Watch" marks entries likely to spend budget margin.

| # | Requirements Added Or Modified (Beyond The Common Three) | Engine | Walks | AI | Fingerprints | Performance | Relation To Existing Changes |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | Adds "Maintained Staple And Milestone Deck Coverage Tracking". Restores conformance with "Capability Coverage Commands" | Same | Same | Same | Same | None | Freezes this change's archived copies |
| 2 | Modifies "Behavioral Test Specification" (rule-number index, explicit local anchor check) | Same | Same | Same | Same | None | None |
| 3 | Adds "Oracle Text Compilation To Closed Capabilities" and "Card Support Tiers From Parser And Engine Coverage" (shadow mode: tiers reported, support unchanged). Modifies "Regeneratable Deterministic Capability Coverage Inventory" (outcomes, tiers, manifest) and "Behavioral Test Specification" (goldens, template tests, generated scenarios) | Same | Same | Same | Same | Watch: CI time for catalog-wide scenarios | None |
| 4 | Its own five added requirements | v+1 (not the `rules-engine-2` it names) | regen | Same | Change | Watch: more events per action | It is the existing change. Rebase its version text |
| 4a | Modifies "Explicit Partial Conformance And Unsupported Behavior" (support means Covered; never from a parse alone), "Verified Typed Primitives And Authored Provider Coverage" and "Validated Composable Capability Providers" (providers retired for templates), "Target Replay And Kernel Contract Versioning" (version is a digest of lowered records and tiers), and commander-playtesting "Playtest Readiness Inputs And Snapshot Adapter" (no fixed `initial-capabilities-v1`; the gate reads Covered) | Same | regen: the state hash covers `snapshotDigest`, the bundle digest covers `Capabilities`, and the version string changes once; the 48 walk cards become Verified; records are byte-identical, so actions and reason sets stay the same | Same | Change | None | Carries surface's per-provider-family card tests over to templates |
| 4b | Common only (covered template list) | Same | Same, unless a walk deck card is among the 61 | Same | Change only for bundles holding a newly covered card | None | None |
| 5 | Adds "One Handler Per Effect Kind". Modifies "Declared Interaction Signatures" (declared on handlers) | Same | Byte-identical (the proof) | Same | Same | Watch: dispatch cost | Moves surface's signature switch into handlers |
| 5a | Adds `mtg-rules-capabilities` "Card Rules Overlay Data" and public-api "MTG Card Rules Overlay Contract". Modifies public-api "Bounded Public REST Surface" and "Bearer Actor and Scope Enforcement" (`catalog:read`), catalog-management "Oracle And Print Detail With Variation Families", and vue-frontend-application "Catalog Browse, Search, And Detail Experience". Modifies modern-dotnet-platform "Catalog Read Feature" (the app-api route through the rules-library contract). Headings fall within decision record 0002 | Same | Same | Same | Same | Watch: overlay request latency | None |
| 6 | Common only | v+1 | regen | Same | Change | Run | None |
| 7 | Adds "Typed Target Requirements And Modes". Modifies "Explicit Partial Conformance And Unsupported Behavior" (drops the destroy, sweep, exile, and counter commander boundary) and "Commander Command-Zone Choice After A State-Based Death" (any cause, exile as a starting zone) | v+1 | regen | +1 (targets and modes as inputs) | Change | Watch: target enumeration | Widens `close-commander-playtest-gaps`' choice |
| 8 | Adds "Cost Model With Additional And Alternative Costs" | v+1 | regen | +1 | Change | Run | None |
| 9 | Adds "Pending Player Decisions". Modifies "Commander Command-Zone Choice After A State-Based Death" (a decision kind), "Target Viewer Redaction Proof" (allowlist for choices over one's own library), and commander-playtesting "Deterministic Playtest Fingerprints, AI Tie-Breaks, And Replay" and "Deterministic AI Combat And Commander Choices" | v+1 | regen | +1 | Change | Run | Generalizes `ZoneChoices` |
| 10 | Adds "Object Identity Across Zone Changes". Modifies "Target Viewer Redaction Proof" (new identifiers reveal nothing) | v+1 | regen | Same | Change | Run | None |
| 11 | Adds "Typed Characteristics" | v+1 | regen | +1 (keywords read from one set) | Change | Run | None |
| 12 | Common only | v+1 | regen | +1 (tokens as attackers and blockers) | Change | Run | None |
| 13 | None. Records against "Target Rules Kernel Performance Budget" | v+1 (hashed shape changes) | regen | Same | Change | Improves | None |
| 14 | Adds "General Triggered Abilities" | v+1 | regen | +1 (ordering decisions) | Change | Watch: listener matching | Listens to surface's events |
| 15 | Common only | v+1 | regen | +1 | Change | Run | None |
| 16 | Adds "Full Turn Structure With Combat Steps And Cleanup". Modifies "Explicit Partial Conformance And Unsupported Behavior" (hand size enforced) and commander-playtesting "Deterministic AI Combat And Commander Choices" | v+1 | regen, and the action limit may need to rise | +1 | Change | Watch: decisions per turn | None |
| 17 | Adds "Continuous Effects In Layer Order" | v+1 | regen | +1 (reads projected characteristics) | Change | Watch: projection memo | None |
| 18 | Common only | v+1 | regen | +1 | Change | Run | None |
| 19 | Modifies "Explicit Partial Conformance And Unsupported Behavior" (drops the multiple-blockers boundary) and commander-playtesting "Deterministic AI Combat And Commander Choices" (more than one blocker per attacker) | v+1 | regen | +1 | Change | Run | None |
| 20 | Modifies "Explicit Partial Conformance And Unsupported Behavior" (drops single-target-only) | v+1 | regen | +1 | Change | Run | None |
| 21 | Common only | v+1 | regen | +1 | Change | Run | None |
| 22 | Adds "Replacement And Prevention Effects" | v+1 | regen | +1 (replacement ordering) | Change | Watch: every zone change | Builds on surface's events |
| 23 | Common only | v+1 | regen | Same | Change | Run | None |
| 24 | Common only | v+1 | regen | Same | Change | Run | None |
| 24a, 28a, 30a | Common only (productions and template tests for uncovered wordings) | Same | Same, unless a walk deck card's records change | Same | Change only for bundles whose cards' records or tiers change | None | None |
| 25 | Common only | v+1 | regen | +1 (pay or decline) | Change | Run | None |
| 26 | Common only | v+1 | regen | +1 | Change | Run | None |
| 27 | Common only | v+1 | regen | +1 | Change | Run | None |
| 28 | Modifies "Target Closed Unsupported Outcome Catalog" and "Explicit Partial Conformance And Unsupported Behavior" (retire `commander_replacement_required`) | v+1 | regen | Same | Change | Run | Completes area 3 for Commander |
| 29 | Common only | v+1 | regen | +1 | Change | Run | None |
| 30 | Common only | v+1 | regen | Same | Change | Run | None |
| 31 | Common only | v+1 | regen | Same | Change | Run | None |
| 32 | Common only | v+1 | regen | +1 (attack taxes) | Change | Run | None |
| 33 | Common only | v+1 | regen | Same | Change | Run | None |
| 34 | Common only | v+1 | regen | Same | Change | Run | None |
| 35 | Common only | v+1 | regen | +1 (attacking planeswalkers) | Change | Run | None |
| 36 | Common only | v+1 | regen | Same | Change | Run | None |
| 37 | Adds "Format Rule Modules". Modifies "Safe Current-Legal-Action Application And Deterministic Gameplay Foundation" (four seats become the Commander module) | v+1 | regen | Same | Change | Run | None |

The AI column is a forecast. Each change's own plan decides whether its decisions change the policy, and records it.

### Entry Notes

1. **`promote-rules-coverage-tracking`.** It moves the tool and data to `scripts/rules-coverage/`, adds the requirement, and fixes the 64 MiB buffer. It also adds the path to `rulesPaths`, a `pnpm` script, the tool's tests in `test:scripts`, and a check that committed outputs regenerate byte-identically. Its own evidence is that two runs at the new home give the archived digests (`fe3544cc…`, `ee5d5676…`).
2. **`index-rules-tests-by-number`.** Area 13. It writes no rules text. Its evidence is the anchor check's result on an owner-supplied local edition, with that file's digest, plus the list of anchors no test covers.
3. **`compile-cards-from-oracle-text`.** Area 10. The parser framework in shadow mode: bundles still come from the providers, tiers and the manifest are reported but grant nothing, and CI diffs the parser's records against every provider's across the whole catalog. Its evidence is that diff, the catalog-wide parse outcomes, and the CI time of the generated scenarios. It carries the first checkpoint, which has little effort data yet and mostly folds in mapping corrections.
4. **`surface-card-interactions`.** Applied as planned, on provider-built bundles, with its version text rebased. Its reruns of walks, redaction, and resources are already in its tasks.
4a. **`switch-bundles-to-compiled-cards`.** Area 10. Bundles come from the parser once the shadow diff is empty for every card supported today (704 Commander-legal cards at the pin). It retires the 113 exact entries and four pattern providers, makes the capability version a digest, replaces its fixed copies, and gives each of the 48 walk-fixture cards a Verified scenario, reusing existing card tests where they exist. Its evidence is the empty diff, byte-identical records, and the walk regeneration with unchanged actions and reason sets.
4b. **`cover-capability-ready-cards`.** Productions and template tests until the 61 cards that need no new capability are Covered. Its evidence is support counts from a fresh coverage report: 82 Covered staples, and deck supported counts of 31, 21, 22, and 24. It is the first measurement of how many new productions a batch of cards needs.
5. **`route-effects-through-handlers`.** Area 1. Handlers also declare their productions' node kinds, capability IDs, and rule anchors, which completes the span map.
5a. **`show-card-rules-overlay`.** Area 10, The Overlay. The app-api and bearer routes in the `Catalog` feature, the rules-library overlay contract, the OpenAPI contract, the Oracle detail highlight, and accessibility tests. Placed right after the registry, because the overlay is also the owner's tool for reviewing what the parser read, and every later entry's catalog-wide diff is easier to judge card by card.
6. **Tutors and life effects.** The first staple gains: Demonic Tutor, Cultivate, and Kodama's Reach among the 9.
7. **Targets and modes.** It clears the four `commander_replacement_required` deferrals with the 903.9a choice. 16 staples, including Terminate, Putrefy, and Dovin's Veto.
8. **Costs.** Fierce Guardianship and Crop Rotation among 12.
9. **Pending decisions.** Four game-changer tutors. It needs the redaction allowlist work noted in area 7.
10. **Object identity.** It also moves stack identifiers off the event count (area 12).
11. **Characteristic model.** One keyword set, shared with the server AI.
12. **Tokens.** Treasure needs both `tokens` and `sacrifice-self-mana-cost` (D1, Notes for track D).
13. **Trim decision-step cost.** Area 11. Its evidence is a before-and-after performance record.
14. **Trigger system.** The largest gain: 22 staples. Triggered abilities on other objects' events, APNAP ordering, and look-back.
15. to 21. **Mechanics on the new frameworks.** Grouped by subsystem.
22. **Replacement pipeline.** The one 21-point framework, alone in its change.
23. and 24. **Finish M1.** Breed Lethality becomes playable when entry 24 lands with its remaining cards Covered and the readiness gate passes. Entry 24a carries the milestone checkpoint.
24a, 28a, and 30a. **Deck coverage.** Each opens its milestone by bringing to Covered the next deck's cards that earlier entries already unlocked (42, 54, and 42 cards), adding productions for any wording not yet recognized, as the milestone's first change.
25. to 28. **M2.** Rhystic Study and Smothering Tithe at entry 25. Commander 903.9b and Cyclonic Rift at entry 28.
29. and 30. **M3.**
31. and 32. **M4.** Scions & Spellcraft is the last deck. Split and adventure cards are a capability no staple needs; sagas serve 2 staples.
33. to 37. **The remaining staples,** in D7's order among themselves. The format boundary is last, as D7 ranks it.

## What This Document Does Not Decide

- **The order.** Decided at task 8.4: the blend, with the allowance at 2. Checkpoints may tune the allowance.
- **The follow-up changes' designs.** Each is proposed, planned, and reviewed on its own after this change archives. Names, groupings, and requirement names here are proposals.
- **Exact efforts.** All points are Decision 8 estimates. The structural estimates are not on D2 at all. Checkpoints replace them with measured ratios.
- **Per-card coverage cost.** Not ranked (design Decision 8). The roadmap counts the cards, and entry 4b and the checkpoints will measure how many productions each batch needs.
- **The parser's design.** Grammar formalism, the tree's exact node set, the manifest's location and format, and the overlay's wire shape are entry 3's and 5a's plan decisions. This document fixes only the outcomes, tiers, guards, and versioning.
- **Heading display.** Top-level headings fall within decision record 0002 (area 10). If the owner disagrees, the overlay shows rule numbers only.
- **Committing any rules structure for CI.** That needs a new decision (area 13).
- **Whether `choose_commander_zone` migrates** into the general decision action type. That is entry 9's plan decision (area 7).
- **What could not be determined.**
  - Whether the handler registry's saving exceeds its 8 points. Only the checkpoints can measure that.
  - Whether the turn-structure change needs a higher walk action limit.
  - The AI policy effect of each entry. The Effects table's AI column is a forecast.
  - How many productions the catalog needs, and so what share of the catalog Covered reaches at each milestone. Arena's figure (about 80 percent of new cards with no new code) is a different engine's; entry 3's catalog-wide outcomes give the first real number.
  - How much each capability entry runs over its D2 estimate for productions and parser tests, which D2 never counted.
  - CI time for one generated scenario per complete catalog card, and the support manifest's size.
  - How many of the 48 walk-fixture cards already have per-card tests that can serve as Verified scenarios.
  - How large a reviewed sample per production is enough; entry 3's plan sets it.
