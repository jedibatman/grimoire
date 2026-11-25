Status: drafted 2026-11-24 on branch `plan/surface-card-interactions`; plan review rounds are recorded in design Plan Review Evidence. Apply waits on task 1.5. One contributor works at a time and the orchestrator commits (design Decision 10). The write set is `src/backend/Grimoire.GameRules/**`, `tests/Grimoire.GameRules.Tests/**`, `docs/architecture.md`, and this change's directory; the archive also writes `openspec/specs/mtg-rules-capabilities/spec.md`. Nothing else is edited.

## 1. Plan Approval (Orchestrator)

- [ ] 1.1 Run `pnpm exec openspec validate surface-card-interactions --strict` and `pnpm run check:openspec`, and inspect the `--deltas-only` output for the five added requirements
- [ ] 1.2 Confirm `scripts/naming/terms.json` `rulesPaths` still covers `src/backend/Grimoire.GameRules*/**` and `tests/Grimoire.GameRules*/**`, and run `pnpm check:naming`; if a path is missing, stop and route the `terms.json` edit through its owning change
- [ ] 1.3 Run independent plan review of the proposal, the delta, the design, and this ledger against the rules library source, its tests, and the `mtg-rules-capabilities` and `openspec-change-governance` main specs; fix and rereview material findings until none remain; record each round, including the no-further-material-feedback closeout, in design Plan Review Evidence
- 1.4 Ask the owner of `modernize-grimoire-platform` to record this standalone change in that change's cross-change notes. **Retired (2026-11-25):** the umbrella and `migrate-commander-playtesting` archived before this change was applied, so there is no cross-change list to join, and the playtesting change landed first. Task 6.4 carries the rerun, and design Decision 9 records the overlap with `close-commander-playtest-gaps`.
- [ ] 1.5 Get the Repository Owner's approval of the plan and commit it

## 2. Slice A: Closed Event Type Catalog (No Behavior Change)

- [ ] 2.1 Rewrite `Canonical/SeededRankAndChainTests.ChainsThreeEventsOverRawDigests` to pin `CanonicalHash.ExtendChain` over three fixed raw digests, with no `GameEvent` and no `AppendEvent` involved (design Decision 8)
- [ ] 2.2 Inventory every event type the library emits, from every `AppendEvent` call site and every constant that reaches one, and confirm the count is 37 (33 literals and 4 private constants; loss types are details values, not event types). Add `Engine/GameEventTypes.cs` with one constant per type and an `All` sorted set
- [ ] 2.3 Replace every event-type literal and private constant at the call sites with a `GameEventTypes` constant, changing no emitted value
- [ ] 2.4 Search the library for string literals equal to any `GameEventTypes` value, including `object_zone_changed` and `damage_dealt` ahead of slice C. Replace a literal that means the event type with the constant; list an accidental match in `CoincidentLiterals` with its file
- [ ] 2.5 Add `GameEventTypes` to `CodeSetCatalog` as the sixth set and to the hand-written set list in `Engine/Foundation/FoundationRecordTests`; add `AppendEvent` to `CodeSinks` (the matcher skips the method's own declaration) with a probe showing the sink check fires on a literal; convert the tests' event-type literals to `GameEventTypes` constants; and add a behavior assertion for each of the seven types no test names today (design Decision 1)
- [ ] 2.6 Add a test that `GameEventTypes.All` equals the inventoried 37 values, and the walk property that every event's type is in `GameEventTypes.All`
- [ ] 2.7 Update `PublicSurface.txt` and run the library test project
- [ ] 2.8 Independent implementation review of slice A. The reviewer runs the determinism walks' seeds at the parent commit and on the slice's working tree and records in design Implementation Evidence that every seed's final `EventChain` is equal. Fix and rereview until no material findings remain; commit

## 3. Slice B: Event Cause Attribution

- [ ] 3.1 Add the `EventCauseKind` enum (eight members) with its `CanonicalNames.Of` mapping and its entry in the enum list of `FoundationRecordTests`, and `Engine/EventCause.cs` with its canonical encoding and the internal factory helpers of design Decision 3
- [ ] 3.2 Add `GameEvent.Cause` to the record and its canonical encoding after `details`; add the required `cause` parameter to `AppendEvent`
- [ ] 3.3 Thread a cause or effect name through `Applied`, `Deferred`, `DrawForEffect`, `GainLife`, `MoveFromBattlefield`, `DamageObject`, and the three player-damage paths, and pass the correct cause at every `AppendEvent` call site per the kind table in design Decision 3, including the cost, land-entry payment, mana-ability, static-untap, trigger-queuing, and commander-damage cases; `AttachObject`, `DetachObject`, and `IncrementCommanderTax` take the cause from their caller
- [ ] 3.4 Add `GameObject.DamageCause` and `PlayerState.LifeLossCause` to the records and their canonical encodings; set and clear them as design Decision 4 states (`DamageObject`, `ClearMarkedDamage`, `MoveToZone`, every life-lowering path including the three payments); pass them as the origin of lethal-damage deaths and zero-life losses, pass a combat cause naming the commander for a commander-damage loss, and pass no origin for zero toughness, invalid attachment, and empty library
- [ ] 3.5 Set `RulesContract.EngineVersion` to `rules-engine-2`; update the version assertions in `Snapshots/SnapshotContractTests` and `Engine/Foundation/FoundationRecordTests`, and change the version swap in `SnapshotContractTests` to a value that differs from the new version
- [ ] 3.6 Add one behavior test per scenario of "Event Cause Attribution", except the sacrifice-cost scenario, whose payment emits no event until slice C, asserting on the events that exist in this slice (the summary, `life_paid`, `permanents_untapped`, `state_based_action_applied`, and trigger events, and the recorded causes in state); the walk property of that requirement's walk scenario; and the reachability test, which runs its own scripted scenarios plus the walks and requires every `EventCauseKind` member
- [ ] 3.7 Update the behavior tests whose asserted events, indices, stack item identifiers, hashes, or encodings changed, each with the rule it describes; confirm no pinned format vector changed
- [ ] 3.8 Run the redaction properties over the new fields and the determinism properties; update `PublicSurface.txt`; run the library test project
- [ ] 3.9 Independent implementation review of slice B, recorded in design Implementation Evidence; fix and rereview until no material findings remain; commit

## 4. Slice C: Complete Zone-Change, Damage, And Life Events

- [ ] 4.1 Add the `ZoneChangeReason` enum (12 members) with its `CanonicalNames.Of` mapping and its entry in the enum list of `FoundationRecordTests`, and add `object_zone_changed` and `damage_dealt` to `GameEventTypes`
- [ ] 4.2 Add `RecordZoneChange` and call it from every site in the reason table of design Decision 5, emitting per-object events before the effect's summary event, with the three stated exemptions and none for stack items that are not cards
- [ ] 4.3 Emit `damage_dealt` from `DamageObject` and the three player-damage paths (effect damage, combat damage, mana-ability damage), one event per damaged object or player, and none for a zero amount
- [ ] 4.4 Add `ChangeLife` and route every life loss and gain through it; add `PayLife` for the three payments, keeping `life_paid`
- [ ] 4.5 Add the state-difference test helper with net-difference semantics and exactly the three exemptions of the spec; run it after every step of every seeded walk
- [ ] 4.6 Add one behavior test per scenario of "Complete Zone-Change, Damage, And Life Events" and one per reason in the Decision 5 table, each ending with the state-difference helper; add the sacrifice-cost cause scenario and the same assertion for a discard cost, on their `object_zone_changed` events; extend the slice B cause tests to the new events (the mana-ability, spell-damage death, combat-damage death, unblocked-attacker, and enters-trigger scenarios assert the cause on `damage_dealt`, `life_lost`, and `object_zone_changed`); add the reachability test, which runs its own scripted scenarios and requires every `ZoneChangeReason` member
- [ ] 4.7 Update the behavior tests whose asserted events changed; update `PublicSurface.txt`; run the library test project
- [ ] 4.8 Independent implementation review of slice C, recorded in design Implementation Evidence; fix and rereview until no material findings remain; commit

## 5. Slice D: Interaction Signatures And Profiles

- [ ] 5.1 Add the `InteractionCategory` (17 members) and `InteractionSubject` (5 members) enums with their `CanonicalNames.Of` mappings and their entries in the enum list of `FoundationRecordTests`
- [ ] 5.2 Add `Capabilities/InteractionSignatures.cs` with the `InteractionSignature` and `InteractionEntry` records and the two exhaustive `Of` functions, implementing the table in design Decision 6. Where the engine's apply path contradicts an emits cell, correct the table in the design in the same commit
- [ ] 5.3 Add `Capabilities/CardInteractionProfile.cs` and `InteractionProfiles.Build`, with the `Ramp` rule of design Decision 7 and the empty profile for an unsupported card
- [ ] 5.4 Add the reflection totality test over every sealed subtype of `CapabilityEffect` and `CapabilityAbility`; table tests for every row of the Decision 6 table, including the value-dependent `DrawCardsEffect`, `DamageEffect`, `ExileEffect`, `DestroyAllCreaturesEffect`, and `KeywordAbility` rows; the walk property that every event whose cause names an effect kind has a type in that kind's emits or is one of the four bookkeeping types; and the per-row emits reachability test that applies each kind and requires every listed type to be observed
- [ ] 5.5 Add curated-card profile tests covering every provider family, a basic land, a fetch land, a card with unknown card types, and an unsupported card; the determinism test (equal results and order on a second build; unchanged bundle digest); the test that building profiles leaves a game's legal actions and state hash unchanged; and the reachability test that every category and subject member is produced
- [ ] 5.6 Update `PublicSurface.txt`; run the library test project
- [ ] 5.7 Independent implementation review of slice D, recorded in design Implementation Evidence; fix and rereview until no material findings remain; commit

## 6. Slice E: Evidence And Documentation (Orchestrator)

- [ ] 6.1 Run the performance workload in Release; record the results and the events per action before and after in design Implementation Evidence; stop for the Repository Owner on any budget miss
- [ ] 6.2 Rebase, then update the rules-library paragraph of `docs/architecture.md` (the closed event catalog, causes, and interaction profiles) and run `pnpm run check:docs`
- [ ] 6.3 Map every added requirement and scenario to a passing test in design Implementation Evidence, following Decision 11
- [ ] 6.4 Rerun the playtester's seeded walks, its redaction and wire-redaction checks, and its resource suite against `rules-engine-2`; the playtester (archived `migrate-commander-playtesting`) landed first (design Decision 9)
- [ ] 6.5 Run `pnpm validate` and `pnpm check:naming`
- [ ] 6.6 Independent implementation and evidence review across all slices, recorded in design Implementation Evidence; fix and rereview until no material findings remain; commit

## 7. Archive

- [ ] 7.1 Rebase on the current main specs; if `mtg-rules-capabilities` changed since this plan was approved, reconcile the delta and rerun strict validation and `pnpm run check:openspec`
- [ ] 7.2 Rehearse the archive in a throwaway worktree
- [ ] 7.3 Archive with normal spec sync and commit the archive move with the main-spec change
