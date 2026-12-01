## Why

The owner wants to use the rules library as a measurement instrument: have the engine itself surface the interactions cards produce (removal, protection, disruption, card draw, ramp, and so on), so that later work can compute per-card interaction vectors and "card A in the presence of card B" densities from the cards' own behavior instead of from other parties' popularity data. The library is close to that shape (closed effect records, immutable hashed state, seeded replay) but cannot serve it yet:

- Event types are free strings passed to `AppendEvent`: 37 of them, with no published set.
- Several state changes emit no event of their own. Destroy, exile, counter, sacrifice, discard, casting, resolution, and state-based deaths move objects without a zone-change event. Effect damage, combat damage, and mana-ability damage to a player lower a life total without a life event. Effect damage to creatures is visible only inside a summary event.
- Cause is recorded unevenly. A creature that dies to state-based actions has no link to the spell or combat that dealt the damage.
- Nothing declares which interaction category an ability or effect kind belongs to, or what it emits.

This change is the foundation only: a closed, complete, cause-carrying event model, and declared interaction signatures that give every card in a bundle a static interaction profile. It adds no card support and does not change what any card does.

**Status: drafted 2026-11-24; refreshed 2026-11-30 for the archived roadmap entries `promote-rules-coverage-tracking`, `index-rules-tests-by-number`, and `compile-cards-from-oracle-text` and for the archived `close-commander-playtest-gaps`; plan review is recorded in the design.** This change is entry 4 of the rules-engine roadmap from the archived `analyze-rules-engine-architecture` analysis, and it lands the taxonomy capability `cap.closed-events-with-causes`. It touches the rules library and its tests, the playtester's pinned walk fixture, the rules coverage tracking data, and one documentation paragraph.

## What Changes

- Publish every event type the library emits as one closed string set, `GameEventTypes`, held to the same closure and reachability checks as the existing code sets. `GameEvent.Type` stays a string.
- Add two event types and complete two existing ones:
  - `object_zone_changed` for every move of a card object into or out of a public zone, including a dead commander's return to the command zone, with its from-zone, to-zone, card, owner, controller, and a reason from a closed set;
  - `damage_dealt` for every instance of damage to a creature or player, combat and noncombat;
  - `life_lost` and `life_gained` for every change to a life total, including damage; a life payment keeps its `life_paid` event.
- Add a first-class `GameEvent.Cause`: a typed record on every event that names what produced it (setup, a player action, a cost, a mana ability, a resolving stack item with its source object, card, effect kind, and ability index, combat, a turn rule, or a state-based action) and who controlled it. A lethal-damage death or zero-life loss carries the recorded origin of the damage or life loss behind it.
- Record that origin in state: a battlefield object keeps the cause of its most recent damage, and a player keeps the cause of their most recent life loss. **BREAKING** for stored replays: the state model and event sequence change, so the engine version becomes `rules-engine-3` and replays recorded under `rules-engine-2` return the snapshot-mismatch outcome, as the versioning requirement already specifies. Nothing stores replays today.
- Add interaction signatures: a pure, total function from every executable ability and effect to its interaction entries (a category and a subject) and the event types it emits, over closed published vocabularies.
- Add card interaction profiles: a deterministic per-card aggregate of those signatures for every card in a capability bundle. Profiles are diagnostic only and never change support or execution.

- Mark `cap.closed-events-with-causes` present in the committed capability taxonomy and refresh the coverage tracking from a fresh catalog coverage report, as the coverage tracking requirement demands of a change that lands a capability.

Left to later changes: a general trigger system and what abilities listen for, pairwise links between cards, new mechanics, interaction-signature and caused-event assertions in the Oracle compiler's generated scenarios, and the measurement harness that turns caused events into interaction weights.

## Capabilities

### New Capabilities

<!-- None. The event model and the interaction signatures are behavior of the existing rules capability. -->

### Modified Capabilities

- `mtg-rules-capabilities`: adds the closed event-type catalog; complete zone-change, damage, and life events; cause attribution on every event with recorded origins; interaction signatures over closed category and subject vocabularies; and diagnostic card interaction profiles.

## Impact

- **Backend:** `src/backend/Grimoire.GameRules` only. `Engine/` gains the event-type set, the cause-kind and zone-change-reason enums, the `EventCause` record, and the two recorded-origin fields; every `AppendEvent` call site passes a cause. `Capabilities/` gains the interaction category and subject enums, the signature function, and the profile records. `RulesContract.EngineVersion` becomes `rules-engine-3`.
- **Public surface:** additive: new types, plus one new property each on `GameEvent`, `GameObject`, and `PlayerState`. `tests/Grimoire.GameRules.Tests/PublicSurface.txt` is updated in the same commits.
- **Tests:** `tests/Grimoire.GameRules.Tests`, plus the playtester's pinned walk fixture, `tests/Fixtures/playtest/walks/walks.json`, whose action counts and final state hashes are regenerated because they pin engine behavior. Every new test method under the engine test namespace declares its Comprehensive Rules number or a library contract, as the rule-index requirement demands. Behavior tests that assert event sequences, counts, or stack item identifiers are updated with the rules they describe. One pinned vector, the event-chain vector, depends on the event record's shape today; the first slice rewrites it to pin chain extension over raw digests, and no pinned vector changes after that.
- **Coverage tracking:** `scripts/rules-coverage/data/` gains the taxonomy flag, a deck-map correction, fresh support extracts and pins, and regenerated outputs. The committed rules support manifest does not change: it records no engine version, and this change alters no card's support or compilation.
- **Server, frontend, data, stack, OpenAPI:** unchanged. No feature references the new types. `tests/Grimoire.Server.Tests/GameRulesReferenceBoundaryTests.cs` is not edited: the measurement harness that will read these events is a later change and will propose its own consumer boundary.
- **Other changes:** none is active. The playtester (archived `migrate-commander-playtesting` and `close-commander-playtest-gaps`) builds on the library's public surface and binds the engine version through the bundle digest, so this change regenerates its walk pins and reruns its walks, redaction checks, and resource suite against `rules-engine-3`. Design Decision 9 records what the three archived roadmap entries changed in this plan.
- **Documentation:** the rules-library paragraph of `docs/architecture.md`.
