# Decision Record 0005 Draft

TL;DR: this is the draft of decision record 0005, reviewed here under design Decision 11. Only after the owner accepts it is it written to `docs/decisions/0005-rules-engine-architecture-direction.md`, with `Status: Accepted` and `Current state: Not current`. Links below resolve from this file. When the record is written, each `../../../specs/` prefix becomes `../../openspec/specs/`, and the archive commit (task 9.3) adds the archived `analysis/target-architecture.md` to `Related`.

---

# 0005. Rules Engine Architecture Direction

- Status: Accepted
- Current state: Not current
- Date: 2026-11-27
- Related: [Explicit Partial Conformance And Unsupported Behavior](../../../specs/mtg-rules-capabilities/spec.md#requirement-explicit-partial-conformance-and-unsupported-behavior), [Verified Typed Primitives And Authored Provider Coverage](../../../specs/mtg-rules-capabilities/spec.md#requirement-verified-typed-primitives-and-authored-provider-coverage), [Target Replay And Kernel Contract Versioning](../../../specs/mtg-rules-capabilities/spec.md#requirement-target-replay-and-kernel-contract-versioning), [Target Capability Layer Behavior](../../../specs/mtg-rules-capabilities/spec.md#requirement-target-capability-layer-behavior), [Regeneratable Deterministic Capability Coverage Inventory](../../../specs/mtg-rules-capabilities/spec.md#requirement-regeneratable-deterministic-capability-coverage-inventory)

## Context

Grimoire's rules engine (`src/backend/Grimoire.GameRules`) is a pure, deterministic, versioned kernel behind the Commander playtester. It supports only a small part of the card pool. Of the 300 most-played Commander staples, 46 are supported. None of four popular Commander precon decks is playable: each needs 240 to 284 points of capability work, and 70 to 80 of its cards are unsupported.

The engine was built for a narrow, safe start, and its shape now resists growth:
- A new effect kind touches 7 to 10 files whose per-kind switches must agree.
- Characteristics are flat flags.
- There is no general trigger system, layer system, or replacement pipeline.
- Objects keep their identity across zone changes.
- Turns have no real steps.
- Each supported card is an exact-name entry, so wording shared by thousands of cards has to be recognized again card by card.

The owner wants card support to grow in an order that follows how often cards are played, so that whole decks become playable well before full coverage. The owner also wants progress tracked over what may be a long effort, with what each change learns fed back into the plan. Each common trait should be implemented once, and the engine should be able to grow toward the whole catalog without per-card reimplementation. Cards should be parsed. An overlay should explain how each part of a card's Oracle text maps to effects and rules. Support should be the intersection of parser test coverage and engine test coverage of the card as played.

The `analyze-rules-engine-architecture` change compared the engine with six open-source rules engines, Cockatrice's card modeling, and public material on MTG Arena, described in its own words with no code taken. It ranked the capabilities the staples and decks need by effort and gain. Decision record 0001 (Scryfall as the catalog source) supplies the card data the ranking uses. Decision record 0002 (rules provenance without verbatim text) bounds any local rules reference to rule numbers, structure, and digests.

## Decision

Keep the kernel pure, immutable, snapshot-bound, and versioned. Grow it one framework at a time, toward this shape:

- **Events.** One closed set of caused events, which triggers listen to and replacements rewrite.
- **Effects.** One internal handler per effect kind, owning that kind's schema, execution, targeting, naming, interaction signature, capability, and rule anchors. An architecture test replaces the per-kind switches.
- **Targets and costs.** A typed target model, in which each target requirement has a kind and a count, plus modes, and a typed cost model.
- **Decisions.** Pending player decisions as first-class state, of closed kinds, in APNAP order.
- **Objects.** New-object identity on each zone change (rule 400.7), with typed, closed characteristic sets as base state.
- **Continuous effects.** A layer system (rule 613), computed as a memoized projection over base state. The state hash covers base state only.
- **Replacement.** A replacement and prevention pipeline (rules 614 to 616) over proposed events, which also carries the commander zone replacement (rule 903.9).
- **Turns.** Real turn steps (rules 500 to 514).
- **Formats.** Format-specific rules gathered behind a format boundary, with Commander the only format for now.
- **Cards.** A versioned Oracle-text parser compiles each card when a session's bundle is built, never during a game. The kernel receives only the compiled closed records. It normalizes the text, parses it into a typed ability tree, and lowers the tree to the same closed records the handlers execute. Each node keeps the span of text it came from, and the tree must render back to the card's exact text. Each trait is implemented once: its handler, the grammar that recognizes its wording, and tests on both sides.
- **Support.** A card is supported only when all of these hold:
  - its parse is complete and round-trips;
  - every template it uses has passing parser tests and passing rule-indexed engine tests;
  - its generated engine scenario passes;
  - a committed support list pins it to its exact Oracle text digest.

  Every new grammar production is reviewed against a sample of the catalog cards it matches. The cards in the playtester's seeded walks also have hand-written scenarios. Unsupported is the default. Support is never inferred from Oracle text, a parse, a family name, or registry membership alone.
- **Overlay.** The same span map, from text to effect to capability to rule numbers, is catalog data. A card's detail page shows it, marks any span the parser doesn't understand, and shows the card's support tier.
- **Tracking.** Progress is measured by the engine's own coverage report through a maintained tracking tool, never a hand-kept list. Each change records estimated against actual effort. Re-plan checkpoints feed what was learned back into the order of the changes not yet proposed.

The changes are ordered by the ranking of the most-played staples and by deck-playability milestones built from four Commander precons. The analysis measured three orders: the staple order, deck-first, and a blend of the two. The owner chose the blend. It works one milestone deck at a time, in the order of cheapest remaining deck. Inside each deck, it follows the staple ranking. It also builds, earlier than the current deck needs them, capabilities that unlock at least 2 staples per point of effort. It makes the first deck playable within 16 points of the cheapest possible order, while unlocking 38 more staples by then.

**Alternatives considered.**
- *Keep the current shape and add cards case by case.* Every new kind would widen the switches, and triggers, layers, and replacement would stay special cases.
- *A data DSL or scripts interpreted at load.* It adds a second language to keep closed and versioned, for little gain over typed records.
- *Hand-authored definitions, one per Oracle card.* They are safe against misparses, but every card costs a person's time. Wording shared by thousands of cards would be recognized again for each card, and the catalog would stay out of reach.
- *A parser whose successful parse grants support.* It scales, but a misparse plays a card wrong without warning. Requiring round-trip, parser, and engine tests keeps the scale and narrows that failure mode. The open-source survey found this backlog in phase.rs. The residual risk is two templates composing wrongly in a way no test catches, and the owner accepted it when choosing this direction.
- *The staple order alone.* It gives the best staple curve, but no deck becomes playable until every staple's capabilities exist.
- *Deck-first alone.* It reaches each deck soonest, but many staples wait, by a median of 136 points.

## Consequences

- The engine changes often. Each framework change takes a new engine contract version, relative to the version current when it is proposed. It reruns or re-pins the playtester's seeded walks, the AI policy version, the fingerprints, and the performance budgets, and states the effect.
- The first new follow-up change promotes the tracking tool and its inputs to a maintained home. It also adds an `mtg-rules-capabilities` requirement that the tool be rerun whenever a capability lands.
- The order of the changes not yet proposed is kept in the analysis change's archived roadmap until the first re-plan checkpoint, then in each checkpoint's change. A checkpoint may change efforts, mappings, the milestone decks, and the order. It may not change the support model, the invariants, or this record.
- Card coverage grows by templates. Once a trait's handler, grammar, and tests exist, every card whose wording is complete in already-tested templates can become supported without per-card work. A deck is playable when every card in it is Covered.
- The 113 hand-written cards and the pattern providers move to the parser only after it reproduces them with no differences.
- The capability bundle version becomes a digest of each bundle's compiled records and tiers. Parser and grammar provenance lives outside the bundle. So a grammar change regenerates the seeded walks only when it changes a bundled card's compiled records, and the walk cards each have a hand-written scenario.
- The main specs change: support moves from authored provider coverage to the parser-and-engine tiers, and the overlay is served on the app's session route and the versioned bearer route, each with an explicit scope policy, and shown in a catalog view.
- Any local rules reference holds rule numbers, structure, and digests under decision record 0002. Rule text, or anything derived from it, needs a new decision. The overlay shows rule numbers and the top-level headings that 0002 already persists, and never rule bodies.
- Each step stays a bounded OpenSpec change with its own plan and implementation reviews. This record holds no tasks or requirements.

## Becomes Current When

The framework changes this direction depends on have all landed:
- `surface-card-interactions` (closed caused events);
- `promote-rules-coverage-tracking`;
- `compile-cards-from-oracle-text`;
- `switch-bundles-to-compiled-cards`;
- `route-effects-through-handlers`;
- `show-card-rules-overlay`;
- `model-targets-and-modes`;
- `model-costs`;
- `add-pending-decisions`;
- `add-object-identity`;
- `model-characteristics`;
- `add-trigger-system`;
- `model-turn-structure`;
- `add-layer-system`;
- `add-replacement-pipeline`;
- `add-format-boundary`.

Each must have been archived with its main-spec sync, and the coverage report must be regenerated by the maintained tool. Other capabilities marked as frameworks in the taxonomy, such as delayed triggers and records of the mana spent, extend these frameworks without changing the shape, so they are not on this list.

If a later change renames or merges one of these changes, this list is corrected in place with a dated line, as the decision index allows for wording. The direction itself does not change that way.
