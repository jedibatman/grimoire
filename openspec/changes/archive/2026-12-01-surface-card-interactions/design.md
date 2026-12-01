## Context

`src/backend/Grimoire.GameRules` is a pure, deterministic Commander rules library (archived change `port-mtg-rules-kernel`; engine version `rules-engine-2` since the archived `close-commander-playtest-gaps` added the command-zone choice). It has about 113 hand-authored cards plus four narrow pattern families, 27 sealed effect records, four sealed ability records, immutable hashed state, seeded shuffles, and replay. `Decks` uses it for Commander validation. The playtester (archived `migrate-commander-playtesting` and `close-commander-playtest-gaps`) runs sessions on its public surface and pins 24 seeded walks by action count and final state hash. The archived `compile-cards-from-oracle-text` added an Oracle-text compiler (`Compilation/`) in shadow mode; it lowers to the existing effect and ability records and adds no record, emitter, or engine path.

The owner wants the engine to surface the interactions cards produce, as the basis for a later model of per-card interaction vectors and pairwise interaction densities. Read against that goal, the library today has these gaps (file references are to `Engine/` unless noted):

- **Event types are free strings.** `GameState.AppendEvent(string type, ...)` is called from 47 sites in 16 files, with 33 distinct literals and 4 private constants: 37 event types and no published set (recounted 2026-11-30). Loss types such as `player_lost` are not event types; `LosePlayer` writes them into the details of a `state_based_action_applied` event.
- **Some state changes emit no event.** `MoveFromBattlefield` (destroy, exile), `ApplyDestroyAllCreatures`, `ApplyCounterSpell`, the sacrifice and discard costs, the land play, casting, resolution, and a dead commander's return to the command zone (`ChooseCommanderZone` in `GameState.CommanderZone.cs`) all move objects without a zone-change event. Three paths lower a life total with no life event: `ApplyDamage` against a player, `DamagePlayer` in combat, and the mana-ability damage in `GameState.Mana.cs`. `ApplyDynamicDamage` records only a count.
- **Cause is uneven.** `Applied` and `Deferred` (`GameState.Resolution.cs`) record the stack item and source object. State-based deaths record the action but not what dealt the damage.
- **Nothing declares interaction meaning.** `CapabilityClassifier` has category strings, but it is keyword matching on Oracle text, and the spec makes it diagnostic and unrelated to execution.

Constraints that shape the design:

- The library has two kinds of closed vocabulary. Codes that travel as strings (`RulesErrorCodes`, `DeferredEffectReasons`, and five more, two of them the compiler's `CompilationReasons` and `SupportTierReasons`) are static classes of constants with an `All` set, checked by `tests/Grimoire.GameRules.Tests/CodeSets/**`. One of those checks, `TheLibrarySpellsEachCodeOnlyInItsOwnSetFile`, fails on any library string literal equal to any catalog code unless it is listed in `CoincidentLiterals`. State vocabularies (`Zone`, `GameStatus`, `StackItemType`, and others in `StateEnums.cs`) are C# enums written to the canonical form through `CanonicalNames.Of`.
- `PublicSurface.txt` pins every public member. Purity rules ban clocks, randomness, I/O, hash-ordered collections, and unstable sorts.
- The spec requires an engine version change for any rules-behavior or state-model change, including an added record field, and forbids pinned vectors that depend on rules behavior. One pinned vector does today: `Canonical/SeededRankAndChainTests.ChainsThreeEventsOverRawDigests` builds three events through `AppendEvent` and pins their hashes.
- Stack item identifiers embed the event count at creation, and the search shuffle scope embeds the stack item identifier, so adding events changes both.
- Non-omniscient projections carry an event count but no events.
- Every test method in or beneath the `Grimoire.GameRules.Tests.Engine` namespace declares `[Rule("<n>")]` or `[LibraryContract]`, never both, and `[LibraryContract]` is refused outside that namespace (`RuleIndex/RuleIndexTests`). Rule numbers come from the 2026-11-06 Comprehensive Rules edition, in which keyword actions sit one slot after their older numbers (destroy 701.8a, exile 701.13a, sacrifice 701.21a).
- The coverage tracking requirement binds a change that lands a taxonomy capability: it marks the capability present and refreshes the tracking from its own catalog coverage report. The anchor coverage test then fails unless some test declares each of the capability's anchors or a rule beneath it; `cap.closed-events-with-causes` has the anchors 120, 603.2, and 700.1.
- The playtester's `tests/Fixtures/playtest/walks/walks.json` pins each walk's action count and final state hash, so any hash change in the engine fails `PlaytestWalkTests` until the pins are regenerated.

## Goals / Non-Goals

**Goals:**

- Every event type comes from one closed, tested set.
- Every card-object move into or out of a public zone, every instance of damage, and every life change has its own event.
- Every event names its cause, and state-based deaths and losses name the origin of the condition they apply.
- Every executable ability and effect has a declared interaction signature, and every card in a bundle has a deterministic interaction profile.
- The work is additive for callers: no existing public member changes type or is removed.
- `cap.closed-events-with-causes` is marked present, its anchors are covered by tagged tests, and the coverage tracking is refreshed in the same change.

**Non-Goals:**

- New card support, new effect kinds, new keywords, or any change to what a card does. The capability schema version and every provider stay as they are.
- A general trigger system, layers, replacement effects, tokens, counters, recursion, or protection keywords. Those are later changes; this one makes them measurable when they arrive.
- What an ability listens for, and pairwise edges between cards. Today only a card's own enters trigger responds to an event; cost reduction and static untap are continuous effects, not listeners. A listens-for declaration designed on that would link unrelated cards. Both belong with the trigger system.
- Interaction weights, densities, simulation, a decision policy, or any consumer of the events. The measurement harness is a later change and will propose its own boundary for referencing the library.
- A version for signatures or profiles. Nothing stores them.
- A format other than Commander, and any server, frontend, persistence, OpenAPI, or stack change. The playtester's walk pins are regenerated test data, not a playtester change.
- Interaction-signature or caused-event assertions in the Oracle compiler's generated scenarios, and any change to the compiler, its grammar, the support tiers, or the committed support manifest. The support-tier requirement says that in its release `covered` does not require them; adding them is a later change.

## Decisions

### Decision 1: Event Types Are A Closed String Code Set

Add `Engine/GameEventTypes.cs`: a public static class of `const string` members with an `All` sorted set, in the shape of `DeferredEffectReasons`, holding the 37 existing types plus `object_zone_changed` and `damage_dealt`. `GameEvent.Type` stays `string`. `GameEventTypes` joins `CodeSetCatalog` as the eighth set, after the compiler's two, and `AppendEvent` becomes a sink in `CodeSinks`, so the existing "code sinks never take a string literal" test covers every call site. Because the spec also rejects a type that is not a constant of the set, the `AppendEvent` sink is stricter than the others: a new closure test requires its type argument to be exactly one `GameEventTypes.<Constant>` member access, or a bare constant name under `using static`, and names each call site that passes anything else (a literal, a private alias, a ternary, or a parameter). Task 2.3 removes the four private constants, and slice C writes `ChangeLife` with one call per event type, so every site can meet it. The sink matcher skips the method's own declaration, and the probe shows the check firing on both a literal and a non-constant argument.

Two existing closure tests shape slice A. `EveryCodeIsAssertedByATest` requires every constant of a set to be named by its constant in a test file, and string literals do not count. Tests name event types only as literals today, and seven types appear in no test at all (`mana_ability_activated`, `mulligan_declared`, `opening_hand_bottomed`, `combat_begun`, `attackers_declared`, `blockers_declared`, `combat_damage_assigned`). Slice A therefore converts the tests' event-type literals to constants, including those in the compiler's test helpers (`Compilation/GeneratedScenario.cs`, `Compilation/EngineTemplateCases.cs`), and adds a behavior assertion for each of the seven (recounted 2026-11-30: the same seven). `Engine/Foundation/FoundationRecordTests` lists the code sets and the canonical enums by hand; each slice that adds a set or an enum extends those lists.

Because of the literal check described in Context, the inventory in slice A also searches the library for string literals equal to any of the 39 values. A literal that means the event type becomes the constant. A literal that coincides by accident is added to `CoincidentLiterals` with its file; the one known case is the details key `"life_gained"` in `GameState.ResolutionEffects.cs`. No event type is renamed.

*Alternative: a C# enum for event types.* Rejected. It would change the type of a pinned public member that the playtester builds on, and events already carry the snake_case string.

### Decision 2: Other New Vocabularies Are Enums

Cause kinds, zone-change reasons, interaction categories, and interaction subjects are public C# enums with `CanonicalNames.Of` mappings, like `Zone`. Several of their natural names (`setup`, `cost`, `combat`, `cast`, `self`, `controller`, `untap`, `removal`) already appear as string literals in about 49 places in the library, so string code sets with those values would fail the literal check; enums have no literals to collide.

Reachability for an enum is tested directly: for each enum, one test runs a fixed list of scripted scenarios plus the seeded walks, collects the members it saw, and fails if any member is missing. A test cannot collect events from other tests, so each reachability test owns its scenarios. Cause kinds and reasons are collected from events; categories and subjects from the signatures of every schema-accepted record shape and from curated profiles.

### Decision 3: `EventCause` Is A First-Class Field On `GameEvent`

Add `Engine/EventCause.cs`:

```
public sealed record EventCause : ICanonicalRecord
    EventCauseKind Kind
    string? ControllerId       // who controlled whatever produced the event
    string? StackItemId
    string? SourceObjectId
    string? SourceCardId
    string? Effect             // the effect kind name from GameState.EffectName
    long? AbilityIndex
    EventCause? Origin         // lethal-damage deaths, zero-life losses, and commander-damage losses only
```

`GameEvent` gains `public EventCause Cause { get; internal init; }`, written into the canonical encoding after `details`. `AppendEvent` gains a required `EventCause cause` parameter as its last parameter, so a call site cannot forget it and the event type stays argument 0 for the sink checks. Helpers that gain a cause, such as `Deferred`, also take it last.

`EventCauseKind` has eight members:

| Kind | Used For | Carries |
| --- | --- | --- |
| `Setup` | game creation, mulligans, keeping and bottoming hands | controller when a player acts |
| `PlayerAction` | the direct result of an applied legal action: playing a land, casting, activating, declaring attackers or blockers, passing priority, choosing a dead commander's zone | controller; source object and card when the action has one (for the command-zone choice, the commander's object and card) |
| `Cost` | paying for a spell, ability, or land entry: mana ability life cost, life, sacrifice, discard, the reveal or life a land pays as it enters | controller; the object and card being cast, activated, or played; for a land-entry payment, the kind of the land's effect that asks for it |
| `ManaAbility` | the production and effects of a mana ability, which never uses the stack | controller; source object, card, ability index, effect kind |
| `StackItem` | the resolution of a spell or ability and everything its effects do | controller; stack item, source object and card, effect kind, ability index |
| `Combat` | the combat damage step | on damage and life events, the damaging object, its card, and its controller; nothing on `combat_damage_assigned` and the other step-level events |
| `TurnRule` | step advances, the draw step, untapping, priority rounds | source object, card, controller, and effect kind when a static effect produced the event (the static untap) |
| `StateBasedAction` | state-based checks and what they apply | origin, per Decision 4 |

Cases the table needs spelled out:

- **Costs are paid before the stack item exists** (`GameState.Casting.cs`, `GameState.Activation.cs`), so a cost cause is built from the card object, not a stack item, and has no stack item identifier.
- **`triggered_ability_put_on_stack`** is appended from a land play and from resolution. It carries the cause of the transition that made the permanent enter: the same cause as that permanent's `object_zone_changed` event.
- **The static untap** names the first permanent, in the controller's battlefield order, that has the effect. `ControlsStaticArtifactUntap` only asks whether any does, so when two qualify the second is not credited; that is a known limit.
- **Three event types are emitted only by internal methods that no engine action calls today:** `object_attached` and `object_detached` (`AttachObject`, `DetachObject`) and `commander_tax_increased` (`IncrementCommanderTax`). Each method gains a required cause parameter and passes it through, so the caller that eventually uses it decides the kind. Their tests pass a player-action cause for the attachment methods and a cost cause for the tax.
- **The commander-damage loss** is applied from the combat damage step (`GameState.Combat.cs`), not from the state-based check, but it emits `state_based_action_applied` like the other losses. Its cause has the `StateBasedAction` kind with a combat origin naming the commander. The site has only the designation, so it looks the commander up on the battlefield by designation; the attacker is still there, because the loss is applied before the state-based check.
- **Sacrifice and discard costs emit no event today** (`PayActivationSourceCost`). Their cost cause first appears on the `object_zone_changed` events of slice C, so that scenario is tested there.
- **The command-zone choice** (`ChooseCommanderZone`, added by `close-commander-playtest-gaps`) is a player action of the commander's owner naming the commander's object and card, on both `commander_zone_chosen` and, for the return, its `object_zone_changed` event. The death that queued the choice keeps its state-based cause; the choice does not repeat it.
- **Choices that tests would accept either way, fixed here because they are hashed:** `commander_cast_recorded` is a player action naming the commander; `combat_begun` is a turn rule, whether an action or a step advance reached it; the draw step's draw (`card_drawn` and `empty_library_draw` from the draw action) is a turn rule, whether the draw action or a step advance reached it; and both `combat_damage_dealt` summaries, blocked pair and unblocked, are a combat cause naming the attacker. In general, a row other than `PlayerAction` that names an event's source takes precedence over `PlayerAction`.
- **Two effect records share an effect kind name.** `EffectName` returns `continuous_modifier` for both modifier effects. Neither emits an event, so the cause's effect kind stays unambiguous for every event that carries one.

Internal factory helpers keep call sites to one line: `EventCause.Setup(playerId?)`, `PlayerAction(playerId, GameObject? source)`, `Cost(GameObject source, string? effect)`, `ForManaAbility(GameObject source, long abilityIndex, string? effect)`, `ForStackItem(StackItem item, string? effect)`, `Combat(GameObject? source)`, `TurnRule(GameObject? source, string? effect)`, and `StateBased(EventCause? origin)`, which drops the origin's own origin.

The cause has to reach the helpers that change state. `Applied`, `Deferred`, `DrawForEffect`, `GainLife`, `MoveFromBattlefield`, `DamageObject`, and the player-damage paths each gain a cause or effect-name parameter, which touches about 25 call sites beyond the 47 `AppendEvent` sites.

*Alternative: put the cause in the free-form `Details` map.* Rejected. It is untyped, so "every event has a cause" could only be checked by key convention.

*Alternative: a causal graph by event index.* Rejected for now. The engine applies several changes in one transition and appends events afterwards, so indices are not available where state changes are made.

### Decision 4: Origins Are Recorded In State

Add `GameObject.DamageCause` (`EventCause?`) and `PlayerState.LifeLossCause` (`EventCause?`), both in the canonical encoding.

- `DamageObject` takes a cause and sets `DamageCause` when the amount is greater than zero. `ClearMarkedDamage` in `BeginNextTurn` (`GameState.Priority.cs`), which resets `Damage`, also clears it. `MoveToZone` clears it, which also covers the command-zone return that resets `Damage`; `DestroyLethalCreatures` reads it before the move.
- Every path that lowers a life total sets `LifeLossCause`: `ApplyLoseLife`, `ApplyDamage` against a player, `DamagePlayer`, the mana-ability damage, and the three life payments (`GameState.Mana.cs`, `GameState.Activation.cs`, `GameState.Lands.cs`), which use the `Cost` kind.
- `DestroyLethalCreatures` passes `DamageCause` as the origin of a lethal-damage death. `LosePlayer` for a zero life total passes `LifeLossCause`. The commander-damage loss passes a combat cause naming the commander and keeps the designation in its details, as today. Zero toughness, invalid attachments, and empty-library losses pass no origin.
- Every event a state-based check records for one death or loss carries the same cause: the existing `state_based_action_applied` event and, from slice C, the `object_zone_changed` event.

"Most recent" is the last instance the engine applied, in its deterministic order. The known limits, which the spec states or implies:

- A player hit by several unblocked attackers in one damage step records the last attacker in attack order. Creatures do not have this problem in combat: an attacker has at most one blocker, and a blocker blocks one attacker.
- A creature damaged by one source that later dies because something lowered its toughness is a lethal-damage death credited to the damage source.
- `LifeLossCause` is never cleared, so two states that differ only in what last cost a player life now hash differently. That is a real difference in what a later loss would report.

*Alternative: search the event list backwards for the last damage event.* Rejected. It makes a transition's cost grow with game length and makes a state's meaning depend on its history.

Both fields name objects that were public when the cause was recorded (a spell or ability on the stack, a permanent, an attacker, or a card revealed by being cast or played). That holds for the current effect set, in which nothing returns a public object to a hidden zone; it is not a property of the design. Only `DamageCause` reaches a projection today, through the card inside `PermanentView`; `PlayerStateView` has its own fields and does not carry `LifeLossCause`. The redaction properties run unchanged over the projected objects and are the proof, and the change that first adds bounce or shuffle-in effects must rerun them.

### Decision 5: Zone-Change, Damage, And Life Events Come From Three Helpers

**Zone changes.** A private `RecordZoneChange(GameObject before, Zone to, ZoneChangeReason reason, EventCause cause)` appends `object_zone_changed` with the object, its owner as the event's player, the destination zone, and details `from_zone`, `to_zone`, `card_id`, `owner_id`, `controller_id` (before the move), and `reason`. `ZoneChangeReason` has 13 members:

| Reason | Move | Site |
| --- | --- | --- |
| `Played` | hand to battlefield | land play (`GameState.Lands.cs`) |
| `Cast` | hand or command zone to stack | casting (`GameState.Casting.cs`) |
| `Resolved` | stack to battlefield, or stack to graveyard | resolution (`GameState.Resolution.cs`) |
| `Countered` | stack to graveyard | `ApplyCounterSpell` |
| `Destroyed` | battlefield to graveyard | `ApplyDestroy`, `ApplyDestroyAllCreatures` |
| `Exiled` | battlefield or graveyard to exile | `ApplyExile`, the graveyard exile |
| `Sacrificed` | battlefield to graveyard | sacrifice cost (`GameState.Activation.cs`) |
| `Discarded` | hand to graveyard | discard cost (`GameState.Activation.cs`) |
| `Searched` | library to battlefield | `ApplySearchLibrary` |
| `LethalDamage` | battlefield to graveyard | `DestroyLethalCreatures` |
| `ZeroToughness` | battlefield to graveyard | `DestroyLethalCreatures` |
| `InvalidAttachment` | battlefield to graveyard | `DetachInvalidAttachments` |
| `ReturnedToCommandZone` | graveyard to command zone | `ChooseCommanderZone` with the `command` destination (`GameState.CommanderZone.cs`); the `graveyard` destination moves nothing and emits no zone change |

The commander's death itself is the `LethalDamage` or `ZeroToughness` move to the graveyard, as for any creature; since `close-commander-playtest-gaps`, a commander no longer leaves the battlefield any other way in a state-based check. The return's `object_zone_changed` precedes the existing `commander_zone_chosen` event, which plays the summary role.

A consumer reads "dies" as battlefield to graveyard; there is no separate event for it. Three things emit no `object_zone_changed`, as the spec states: library-and-hand moves, placement at game creation (`GameState.Create.cs`), and objects leaving the game because their owner lost. The third covers `LosePlayer` removing a loser's objects and a spell that leaves the stack with no owner to receive it (`GameState.Resolution.cs`); neither has a destination zone. Stack items that are not cards (triggers, whose `Card` is the battlefield source, and activated abilities) are not card objects.

**Damage.** `DamageObject` and the three player-damage paths append `damage_dealt` when the amount is greater than zero, with the damaged object or player and details `amount`, `target_type`, `combat`, and for an object its `card_id` and `controller_id`. `ApplyDynamicDamage` therefore emits one per creature. An object's `damage_dealt` names its controller as the event's player and the battlefield as its zone; a player's names that player and no zone. `life_lost` and `life_gained` name the player and no zone, as today.

**Life.** One private `ChangeLife(string playerId, long delta, EventCause cause)` replaces the scattered life writes for losses and gains, emits `life_lost` or `life_gained` when the delta is not zero, and sets `LifeLossCause` when the delta is negative. One private `PayLife` replaces the three payment writes and keeps `life_paid`.

**Order.** Within one effect: per-object events first, consecutively, in the order the engine already moves or damages the objects (which is deterministic), then the effect's existing `capability_effect_applied` summary. At every other site that moves a card object, its `object_zone_changed` events come before the other events of that move and before the site builds any stack item identifier: the land play (before `card_revealed`, `life_paid`, `land_played`, and triggers), casting (before `commander_cast_recorded`, `spell_cast`, and the new stack item's identifier), the sacrifice and discard costs (before `life_paid`, `activated_ability_activated`, and the ability's identifier, so the activation pays life after the sacrifice or discard is recorded), resolution (after the item's own effect events and any attachment deferral, then before the Aura's `capability_effect_applied` and `stack_item_resolved`), state-based deaths (before their `state_based_action_applied` events), and the command-zone return (before `commander_zone_chosen`). Combat damage goes pair by pair in the engine's existing order: for a blocked pair, the `damage_dealt` marked on the attacker (dealt by the blocker), then the one marked on the blocker, then that pair's `combat_damage_dealt`; for an unblocked attacker, `damage_dealt` and `life_lost`, then its `combat_damage_dealt`. A mana ability records `life_paid`, then `mana_ability_activated`, then its effect's `damage_dealt` and `life_lost`, then `mana_ability_effect_applied`. Effect damage to a player records `damage_dealt`, then `life_lost`, then the summary. Existing summary events and their details are unchanged.

**Completeness is proven by state difference, not by scanning source.** A test helper compares two consecutive states and requires events that cover the net difference: every card object whose public zone changed, every increase in marked damage, and every life change. It checks net effect, because one transition can move an object twice (stack to battlefield to graveyard). The helper runs after every step of every seeded walk and inside the behavior test of every reason in the table above, since the walks' coverage test asserts action types only and may not reach every destroy, counter, sweeper, or sacrifice path. The helper's exemptions are exactly the three in the spec.

*Alternative: source scans for life assignments and zone collections.* Rejected. The token lexer cannot resolve types, so a `Life =` scan also matches views and cost checks, and a file-level zone-collection scan matches nearly every engine file.

*Alternative: retire `combat_damage_dealt` in favor of `damage_dealt`.* Rejected here. It pairs attacker and blocker in one record, and removing an event type is churn this change does not need.

### Decision 6: Signatures Are Declared In One Place

Add `Capabilities/InteractionSignatures.cs` with `Of(CapabilityEffect)` and `Of(CapabilityAbility)`, each one exhaustive `switch` over the sealed hierarchy, plus the records `InteractionSignature` (`Entries`, `Emits`) and `InteractionEntry` (`Category`, `Subject`). Providers and the capability schema are untouched.

`InteractionSubject` has five members: `Self` (the source object), `Controller` (the source's controller or that player's objects), `AttachedObject`, `Chosen` (a target or chosen player), and `All`.

`InteractionCategory` has 17 members: `ManaProduction`, `LandSearch`, `Ramp`, `CostReduction`, `CardAdvantage`, `CardSelection`, `Removal`, `Disruption`, `GraveyardHate`, `Protection`, `StatModification`, `KeywordGrant`, `Evasion`, `Blocking`, `LifeGain`, `LifeLoss`, and `Untap`. `Ramp` is produced only by the profile rule in Decision 7.

The complete mapping. "Emits" lists the direct event types beyond the summary event; the allowed field values are those `CapabilitySchema` accepts today.

| Kind | Entries (Category, Subject) | Emits |
| --- | --- | --- |
| `CreatureCharacteristicsEffect` | none | none |
| `EntersTappedEffect` and the four land-count and subtype-control variants | none | none |
| `EntersTappedUnlessPaysLifeEffect` | none | `life_paid` (cost cause naming this effect kind) |
| `EntersTappedUnlessRevealsLandSubtypeEffect` | none | `card_revealed` (cost cause naming this effect kind) |
| `NoMaximumHandSizeEffect` | none | none |
| `AttachmentEffect` | none | none |
| `IndestructibleEffect` | Protection, Self | none |
| `CostReductionEffect` | CostReduction, Controller | none |
| `SearchLibraryToBattlefieldEffect` | LandSearch, Controller | `object_zone_changed` |
| `StaticUntapEffect` | Untap, Controller | `permanents_untapped` |
| `PowerToughnessModifierEffect` | StatModification, AttachedObject | none |
| `KeywordModifierEffect` | KeywordGrant, AttachedObject | none |
| `DrawCardsEffect` | CardAdvantage, Controller when the recipient is the controller, else Chosen | `card_drawn`, `draw_effect_failed` |
| `ScryEffect` | CardSelection, Controller | none |
| `ExileGraveyardEffect` | GraveyardHate, Chosen | `object_zone_changed` |
| `LoseLifeEffect` | LifeLoss, Controller | `life_lost` |
| `DamageEffect` with a target | Removal, Chosen and LifeLoss, Chosen | `damage_dealt`, `life_lost` |
| `DamageEffect` with a controller recipient | LifeLoss, Controller | `damage_dealt`, `life_lost` |
| `UntapEffect` | Untap, Chosen | none |
| `DynamicDamageEffect` | Removal, All | `damage_dealt` |
| `DestroyEffect` | Removal, Chosen | `object_zone_changed` |
| `ExileEffect` | Removal, Chosen; plus LifeGain, Chosen when it has a life-gain basis | `object_zone_changed`, `life_gained` |
| `DestroyAllCreaturesEffect` | Removal, All; plus LifeGain, Controller when it gains life per creature | `object_zone_changed`, `life_gained` |
| `CounterSpellEffect` | Disruption, Chosen | `object_zone_changed` |
| `ManaAbility` | ManaProduction, Controller, plus its effects' entries | `mana_ability_activated`, plus its effects' emits |
| `ActivatedAbility` | the union of its effects' entries | the union of its effects' emits |
| `TriggeredAbility` | its effect's entries | its effect's emits |
| `KeywordAbility` flying | Evasion, Self | none |
| `KeywordAbility` defender, reach, vigilance | Blocking, Self | none |

That is all 27 effect records and all 4 ability records. `Emits` means "can emit": it is fixed per kind, so `ExileEffect` lists `life_gained` whether or not a given record gains life; entries are what vary with field values. Four bookkeeping types are never listed and are always allowed: `capability_effect_applied`, `capability_effect_deferred`, `mana_ability_effect_applied`, and `triggered_ability_put_on_stack`.

The emits column is checked in both directions, not trusted. Upper bound: the walk property requires every event whose cause names an effect kind to have a type in that kind's `Emits` or be a bookkeeping type. Reachability: a per-row test applies each kind and fails if a listed type is never observed. Task 5.2 corrects any cell the engine contradicts. Events of a state-based check name the effect only in their origin and are outside the walk property.

The category set holds only categories something produces today, because the library's rule is that every member of a closed vocabulary is produced and tested. Token creation, recursion, tutoring, and the rest join the enum in the change that adds the effect that produces them. That is the intended loop: a new effect record does not compile into a passing build until it has a signature, so coverage and the interaction model grow together.

*Alternative: reuse the classifier's categories.* Rejected. They describe Oracle text, and the spec forbids inferring anything executable from them.

*Alternative: a signature authored on each provider's output.* Rejected. It would let two cards with the same executable effect disagree, would need a capability schema version change, and would put judgment in about 113 places instead of one.

*Alternative: a `MassRemoval` category.* Rejected. It is `Removal` with the `All` subject.

### Decision 7: Profiles Are A Pure Projection Of A Bundle

Add `Capabilities/CardInteractionProfile.cs` and `InteractionProfiles.Build(CapabilityBundle)`, returning profiles in ordinal card-identifier order. A profile holds `OracleCardId`, `SupportStatus`, `Entries` (category, subject, count; ordered by canonical category name, then canonical subject name), and `Emits`. Counts come from the signatures of the card's abilities and of its top-level effects; an effect inside an ability is counted once, through the ability. It is a plain record with value equality; it has no canonical encoding or hash, because nothing consumes one yet.

The one profile-level rule is `Ramp`: a supported card whose `CardTypes` is not empty and does not contain `Land`, and that has a `ManaAbility` or a `SearchLibraryToBattlefieldEffect`, gets one `Ramp`, `Controller` entry. A fetch land therefore has `LandSearch` and no `Ramp`, and a card with unknown types gets no `Ramp`. An unsupported card gets a profile with no entries.

Profiles are not stored in the bundle and do not enter its digest.

### Decision 8: Versioning

`RulesContract.EngineVersion` becomes `rules-engine-3`, once, in the first commit that changes a hash (slice B). `rules-engine-2` was published by the archived `close-commander-playtest-gaps`. Slice C changes events again under the same value, so slices B and C reach `main` together: the branch merges only after the archive commit. The versioning requirement is about what a published engine version means, and `rules-engine-3` is first published when this change merges; no replay is stored anywhere (playtest sessions live in memory and end on restart). `HashFormat`, `ShuffleAlgorithm`, and `CapabilitySchemaVersion` do not change.

Replays recorded under `rules-engine-2` return the snapshot-mismatch outcome, as the existing "A replay was recorded under another engine version" scenario requires. Stack item identifiers and search shuffle scopes shift because they embed the event count; that is part of the same behavior change and needs no separate handling.

Signatures and profiles have no version. They are computed from the bundle on demand, nothing stores them, and binding them to the engine version would invalidate replays whenever a category is renamed. The harness change decides how to version anything it stores.

**The pinned event-chain vector.** `ChainsThreeEventsOverRawDigests` pins three event hashes built through `AppendEvent`, so it depends on the event record's shape, which the spec forbids a pinned value to do. Slice A rewrites it to pin what its name says: `CanonicalHash.ExtendChain` over three fixed raw digests, with no `GameEvent` involved. After that, no pinned vector changes in this change, and one that does signals a mistake in the canonical encoding rules. `Snapshots/SnapshotContractTests` and `Engine/Foundation/FoundationRecordTests` assert the engine version string and are updated in slice B. `SnapshotContractTests` also proves the digest depends on the version by swapping `rules-engine-2` for `rules-engine-3`, which the bump would turn into a no-op; slice B swaps `rules-engine-3` for `rules-engine-4` instead. The test's assertions on the canonical bundle form (`"engineVersion":"rules-engine-2"`) move to `rules-engine-3` with it.

**What else the bump touches.** Three committed artifacts were checked on 2026-11-30:

- *The rules support manifest* (`src/catalog-seed/mtg/rules_support_manifest.jsonl`) records the parser version, grammar digest, and seed digests, but no engine version and no bundle digest, and its rows hold compilation digests and tiers. A tier depends on a generated scenario reaching no rules error and no deferral and hashing equally across its own two runs, which this change does not alter. So the manifest does not change, and `SupportManifestTests`, which regenerates it in the default library run, proves that after every hash-changing slice. If it fails, a slice changed what a card does, which Non-Goals forbid: stop and fix the slice rather than regenerate the manifest.
- *The playtester's walk pins* (`tests/Fixtures/playtest/walks/walks.json`) record action counts and final state hashes, and both change: hashes because the state and event encodings change, counts possibly, because the AI breaks ties by a seeded rank of action identifiers, and stack item identifiers, which embed the event count, can appear in them. Slices B and C each regenerate the pins (task 3.8 and task 4.7), so every commit passes `pnpm validate`. Slice A must leave them unchanged, which is a second proof that it is behavior-neutral. The regeneration changes no seed and no walk name, and `TheWalksTogetherReachAiAttacksBlocksAndACommanderReturn` must still pass; if it fails, stop and report, because changing seeds would change the fixture's design.
- *The coverage tracking pins* (`scripts/rules-coverage/data/inputs.json`) hold a hand-kept `rulesContract` block describing the catalog report's engine. Slice E's fresh report runs under `rules-engine-3`, so that block's `engineVersion` moves with the report's other descriptive fields.

### Decision 9: Sequencing With Other Changes

*Refreshed 2026-11-30.* Every change this plan once sequenced against is archived, and none is active. This change is entry 4 of the rules-engine roadmap in the archived `analyze-rules-engine-architecture`, and it rebases onto `main` after entries 1 to 3. The bullets keep the original reasoning, with the outcome added.

- **`migrate-decks-and-import`, `migrate-analytics`:** the first references the library for Commander validation only and runs no game; the second does not reference it. Unaffected.
- **`migrate-commander-playtesting`** (archived 2026-11-25): its design routes library changes to "a later change that bumps `EngineVersion`". It derives fingerprints from the bundle digest, so it picks up `rules-engine-3` without edits, and it maps its wire types explicitly from the `p1` projection rather than serializing library records. **Outcome:** it landed first, so this change owns the reruns (task 6.4) and regenerates the walk pins (Decision 8).
- **`close-commander-playtest-gaps`** (archived 2026-11-25): it landed first. It published `rules-engine-2`, added the `commander_zone_chosen` event type and the command-zone return (graveyard to command zone), moved a commander's state-based death to the graveyard, and regenerated the walk pins at 300 actions. **Outcome:** this change did the recount the second to land owes. The inventory is still 37 types and 47 call sites, now in 16 files. The return gets the `ReturnedToCommandZone` reason and a player-action cause (Decisions 3 and 5). No new effect or ability record was added, and the AI policy lives in the server, which this change does not edit.
- **`modernize-grimoire-platform`:** archived before this change was applied; task 1.4 is retired.
- **`promote-rules-coverage-tracking`** (roadmap entry 1, archived 2026-11-30): its synced requirement makes this change, which lands `cap.closed-events-with-causes`, mark the capability present, drop it from the one deck-map entry that lists it (Steel Hellkite; the staple map has none), regenerate both support extracts from a catalog coverage report this change generates in `grimoire-validate`, re-pin, regenerate the ranking and the deck milestones, and commit them together (Decision 12).
- **`index-rules-tests-by-number`** (entry 2, archived 2026-11-30): every new test method in or beneath the engine test namespace declares `[Rule]` or `[LibraryContract]`, and the capability's anchors need tagged tests once it is present (Decision 12). The explicit local anchor check runs on the owner's 2026-11-06 edition, copied into this worktree's ignored `.tmp/catalog-imports/`, and its result is recorded as numbers and digests only.
- **`compile-cards-from-oracle-text`** (entry 3, archived 2026-11-30): it added `Compilation/`, which lowers to the existing records, plus the two compiler code sets, engine template cases, and generated scenarios in the tests. It added no effect kind, ability kind, `AppendEvent` site, or engine path, so the signature table, the closure, and the reachability work are unchanged. Its test helpers name event types as literals, which slice A converts. Its committed support manifest does not change (Decision 8). Its spec text keeps `covered` free of signature and caused-event assertions "in this release"; this change leaves that alone, and adding them is a later change. The three files it shared with this plan, `CodeSetCatalog.cs`, `FoundationRecordTests.cs`, and the rules-library paragraph of `docs/architecture.md`, are now on `main`, and this plan's edits apply to their current text.
- **Shared files:** none with an active change. `scripts/naming/terms.json` already lists `src/backend/Grimoire.GameRules*/**` and `tests/Grimoire.GameRules*/**` under `rulesPaths`.
- **A known gap outside this change's write set:** the Seed Refresh steps in `scripts/rules-coverage/README.md` do not mention regenerating the rules support manifest (`docs/development/development.md` does). It is recorded as a follow-up, not fixed here.

The plan was drafted on branch `plan/surface-card-interactions` in its own worktree and merged to `main` on 2026-11-25, and refreshed on its build branch on 2026-11-30.

### Decision 10: Slices

One contributor works at a time and the orchestrator commits. Slices write under `src/backend/Grimoire.GameRules/**` and `tests/Grimoire.GameRules.Tests/**`. Slices B and C also write `tests/Fixtures/playtest/walks/walks.json`, the walk pins (Decision 8). Slice E also writes `docs/architecture.md` and `scripts/rules-coverage/data/**` (Decision 12). The archive writes `openspec/specs/mtg-rules-capabilities/spec.md` by normal sync. Each slice compiles, passes `pnpm validate` and `pnpm check:naming`, and gets an independent implementation review before its signed commit, which carries the slice's ticked tasks and evidence.

| Slice | Content | Hashes |
| --- | --- | --- |
| A | Rewrite the event-chain vector over raw digests. `GameEventTypes` with the 37 existing types, call sites use constants, eighth code set, `AppendEvent` sink. | unchanged |
| B | `EventCauseKind`, `EventCause`, the `AppendEvent` cause parameter, recorded origins, `rules-engine-3`, regenerated walk pins. | change |
| C | `ZoneChangeReason`, `RecordZoneChange`, `damage_dealt`, `ChangeLife`, `PayLife`, the state-difference helper, regenerated walk pins. | change |
| D | `InteractionCategory`, `InteractionSubject`, signatures, profiles, totality and emits properties. | unchanged |
| E | Performance run, documentation, the capability marked present and the coverage tracking refreshed, the local anchor check, the per-change evidence, the requirement-to-test mapping, broad review. | unchanged |

Slice A is proven behavior-neutral by review evidence, not by a test: the reviewer runs the determinism walks' seeds at the parent commit and on the slice's working tree and records in Implementation Evidence that every seed's final `EventChain` is equal. A test cannot read the parent commit, and a stored chain would be a pinned rules-dependent value. The playtester's walk pins, which slice A must leave untouched and passing, are a second proof.

### Decision 11: Validation

| Requirement | Proof |
| --- | --- |
| Closed Game Event Type Catalog | closure and reachability tests over the eighth code set; the `AppendEvent` sink test with a probe; a walk property that every event type is in `All` |
| Complete Zone-Change, Damage, And Life Events | one behavior test per scenario and per reason in Decision 5, each ending with the state-difference helper; the helper after every walk step; enum reachability for `ZoneChangeReason` |
| Event Cause Attribution | one behavior test per scenario; the walk property (published kind; the fields each kind must carry; no nested origin); enum reachability for `EventCauseKind` |
| Declared Interaction Signatures | a reflection test over every sealed subtype of `CapabilityEffect` and `CapabilityAbility`; table tests for every row of Decision 6; the emits walk property and the per-row emits reachability test; enum reachability for categories and subjects |
| Diagnostic Card Interaction Profiles | curated-card tests per provider family, a basic land, a fetch land, and an unsupported card; equality and order on a second build with an unchanged digest; unchanged legal actions and state hash |
| Maintained Staple And Milestone Deck Coverage Tracking | the capability marked present; inputs, pins, and outputs regenerated from this change's own catalog report; `pnpm check:rules-coverage` passing |
| Rule-Indexed Behavior Tests And Local Rules Anchor Check | `RuleIndexTests` passing with every new engine test classified; the anchor coverage test passing with the capability present; the explicit local check on the 2026-11-06 edition, recorded as numbers and digests |
| Card Support Tiers From Parser And Engine Coverage | `SupportManifestTests` passing unchanged after slices B and C, so no tier moved |
| Existing requirements | the full library suite; the redaction properties over the new fields; pinned vectors unchanged after slice A; the playtester suites with regenerated walk pins; the performance run within budget |

Each new source check (the `AppendEvent` sink) gets a probe in the style of `TheSourceChecksSeeConstantsAliasesStaticImportsLiteralsAndSinks`, so the check is shown to fire.

### Decision 12: Roadmap Duties: Coverage Tracking And Rule Tags

**Rule tags.** Every new test method in or beneath `Grimoire.GameRules.Tests.Engine` declares the rules it checks, from the 2026-11-06 edition, or `[LibraryContract]` when it checks a library property rather than a game rule (closure, reachability, and encoding tests). Tests outside that namespace, such as the signature and profile tests under `Capabilities/` and the code-set tests under `CodeSets/`, may declare rule numbers and must not declare `[LibraryContract]`. The default numbers, which a slice may refine when a test checks something narrower:

| Test Subject | Rule Numbers |
| --- | --- |
| The event catalog and cause walk properties, and the state-difference helper's walk run | 700.1 |
| The enters trigger's cause | 603.2, 603.6a |
| Reasons: played, cast, resolved, countered | 305.1; 601.2a; 608.3; 701.6a |
| Reasons: destroyed, exiled, sacrificed, discarded, searched | 701.8a; 701.13a; 701.21a; 701.9a; 701.23a |
| Reasons: lethal damage, zero toughness, invalid attachment, returned to the command zone | 704.5g; 704.5f; 704.5m; 903.9a |
| Damage to a player, to a creature, in combat, from a mana ability | 120.3a; 120.3e; 510.2; 605.1a |
| Life lost and gained; life payments; a zero-life loss; a commander-damage loss | 119.3; 119.4; 704.5a; 704.6c |
| Damage wearing off; the static untap | 514.2; 502.3 |

**Anchors.** `cap.closed-events-with-causes` has the anchors 120, 603.2, and 700.1. Existing tests already declare rules beneath 120 (120.3a, 120.3e, 120.6). Slice A's catalog walk property declares 700.1, and slice B's enters-trigger cause test declares 603.2. While the capability is absent, the anchor coverage test only reports; slice E marks it present, and the test then requires all three.

**Coverage tracking.** Slice E follows "Refreshing After A Capability Or Support Change" in `scripts/rules-coverage/README.md`:

1. set `present: true` for `cap.closed-events-with-causes` in `capability-taxonomy.json`, and remove it from Steel Hellkite's `requires` in `deck-capability-map.json`, updating that entry's note to match, because a map may list only absent capabilities (no staple-map entry lists it, and its two dependents, `cap.trigger-system` and `cap.replacement-pipeline`, keep it as a prerequisite);
2. generate a fresh catalog coverage report in `grimoire-validate` under the README's guards, from the slice E tree;
3. regenerate `staple-support.json` with `extract --variant V2` and `deck-support.json` with `deck-support`;
4. update the maps only where support moved, which this change does not expect;
5. run `pin --coverage`, then update `inputs.json`'s descriptive report fields by hand, `rulesContract.engineVersion` included; `coverageReport.headCommit` names the slice D commit, because the report is built from the uncommitted slice E tree, whose library code equals slice D's;
6. run `rank`, `deck`, and `pnpm check:rules-coverage`, and commit inputs, pins, and outputs together.

The ranking and the deck milestones change because a present capability costs no effort. The roadmap's per-change evidence items (the README's "Per-Change Evidence") are recorded in Implementation Evidence: estimated points 8 (the taxonomy's effort), actual effort and commit count, capabilities added or split, map corrections, staples and decks unlocked (predicted 0, because the capability is a framework prerequisite and no staple or deck card lists it as its only blocker), the performance p95 values with machine load, compiler effects (none), and walk and fingerprint effects (regenerated pins; fingerprints change with the bundle digest).

**Local anchor check.** Slice E runs the explicit check on `.tmp/catalog-imports/mtg_rules_20261106.txt` (edition 2026-11-06) and records the file's SHA-256 and the result. Rules text is never committed or quoted (decision record 0002).

## Risks / Trade-offs

- **[A move, damage, or life change is missed at a call site]** → the state-difference helper runs after every walk step and in every per-reason behavior test, independent of knowing where the sites are.
- **[More events slow the decision step]** → roughly one to three more events per cast, resolution, combat pair, or death, all appended and none searched; one nullable field per object. The performance run is a gate in slice E, and a miss stops the change for the owner.
- **[The performance workload shifts]** → walks reach 2,000 events in fewer actions. The run records events per action before and after.
- **[Recorded causes leak hidden information later]** → safe for today's effect set (Decision 4); the redaction properties are the standing guard.
- **[Behavior tests churn]** → about 45 assertions in 15 files assert event counts or indices; they change with the rule they describe. Slice A is behavior-neutral to keep that churn out of the mechanical step.
- **[The taxonomy is a judgment call]** → it lives in one switch, nothing stores it, and it has no version. It is expected to change as effects are added.
- **[Attribution has known blind spots]** → last-source crediting, toughness-reduction deaths credited to the damage source, zero-toughness deaths with no origin, and one credited permanent when two have the static untap (Decisions 3 and 4). A per-object damage ledger can come with the harness if it proves necessary.
- **[A cause names an effect kind, not an effect index]** → two effects of the same kind on one ability are indistinguishable in a cause. No authored card has that shape today; the change that adds one adds the index.
- **[Signatures describe capability, not Oracle text]** → a profile reflects only the authored executable shape and carries the support status.
- **[Regenerated walks stop reaching an AI attack, block, or commander return]** → `TheWalksTogetherReachAiAttacksBlocksAndACommanderReturn` fails; the slice stops and reports instead of changing seeds or the walk count.
- **[A hash-changing slice moves a support tier]** → `SupportManifestTests` fails in the default run; the slice is fixed, and the manifest is not regenerated.

## Migration Plan

No data or deployment step: nothing persists games, and no server feature reads events. Rollback is reverting the slice commits; slice A can stay because it changes no behavior.

## Later Changes

Recorded so the boundary of this change is clear; none is a requirement here.

1. A general trigger system (abilities that listen for other objects' events), with listens-for declarations and pairwise candidate edges.
2. Coverage by leverage: mechanics chosen from the coverage grouping by how many Commander-legal cards they unlock, each new effect arriving with its signature.
3. A measurement harness: with-and-without scenarios over seeded games that turn caused events into interaction densities and weights, with its own consumer boundary, decision policy, and versioning of what it stores.
4. Owner's graveyard: sacrifices, state-based deaths, and Aura burials put the card in its controller's graveyard, while `object_zone_changed` names the owner. The two agree until a control-changing effect exists, and that change must route these moves to the owner's graveyard.

## Resolved Questions

- **Wait for the playtesting walks?** No. Decision 9. Playtesting landed first, so task 6.4 reruns them.
- **Do life payments set the recorded life-loss cause?** Yes, with the `Cost` kind, so a player who pays their last life has an origin. The spec says so.

## Plan Review Evidence

**Round 1, 2026-11-24.** Two independent reviewers, one checking the plan against the library source and its tests, one checking specification quality, governance, scope, and fit. Twelve material findings, all accepted:

| Finding | Change Made |
| --- | --- |
| The pinned event-chain vector depends on the event shape and would change | Decision 8: slice A rewrites it over raw digests; the "no pinned vector changes" claim now holds from slice A on |
| New string code sets would collide with existing literals under the closure test | Decision 2: cause kinds, reasons, categories, and subjects are enums; Decision 1 states the rule for event-type coincidences |
| Loss types are not event types | Decision 1 and Context: 37 types, no loss types |
| Zone-change choke points missed sites and left "public zone" ambiguous | Decision 5: site table, third player-damage path, three stated exemptions, card objects only, net-difference semantics |
| The cause-kind table did not cover mana abilities, trigger queuing, or land-entry payments, and `Cost(StackItem)` was infeasible | Decision 3: `ManaAbility` kind, cost built from the card object, trigger rule, threading stated |
| Binding signatures to the engine version contradicted keeping profiles out of the digest; slice C added event types without a bump | Decision 8: signatures are unversioned; one bump for the change, with the reason |
| The signature mapping gave categories only | Decision 6: full table with subject and emits for all 31 kinds; subjects defined in the spec; emits checked by a walk property |
| Listens-for was guesswork | Removed; Non-Goals |
| Reasons, cause kinds for edge cases, event order, and both open questions were left to implementation | Decisions 3, 5, and Resolved Questions |
| Slice write sets contradicted the tasks | Decision 10: one write set for all slices |
| The slice A equality test could not be written as a pure test | Decision 10: review evidence instead |
| The harness could not tell own from opposing targets | Decision 3 adds the cause's controller; Decision 5 adds owner, controller, and card to zone and damage events |

Minor findings accepted: 27 effect records, not 26; damage is reset in `ClearMarkedDamage`; zero amounts emit nothing; the source scans for life and zone collections are dropped in favor of the state-difference helper; `MassRemoval` folds into `Removal` with `All`; `combat_defense`, `enhancement`, and `disruption` are split or renamed; "scope" becomes "subject"; the profile hash is dropped; the spec states origins as SHALL, adds reachability for the new vocabularies, and drops an untestable sentence; the umbrella gets a cross-change note; review tasks say "independent".

**Round 2, 2026-11-24.** Two fresh independent reviewers in the same two lanes. They confirmed the event inventory (37 types, 47 call sites, 15 files), the record counts, the schema values in the signature table, the life and damage paths, the reason table, the chain-vector rewrite, and the claims about the other active changes. Seven material findings, all accepted:

| Finding | Change Made |
| --- | --- |
| Slice B's scenario tests asserted on events that slice C adds | Scenarios reworded to "every event the check records"; task 3.6 asserts on existing events and task 4.6 extends the named scenarios; Decision 4 states which events carry the origin |
| Cause fields for cost, turn-rule, combat, and payment origins had no scenario or test | Six scenarios added; the walk property now checks the fields each kind must carry |
| The emits contract was ambiguous and one-directional | Four bookkeeping types named in the spec; emits worded as "can emit"; per-row emits reachability test added |
| The emits table contradicted the engine | `AttachmentEffect` emits nothing; `empty_library_draw` and `mana_ability_effect_applied` removed; land-entry cost causes name the effect kind so those two cells are checkable |
| The sixth code set would fail `EveryCodeIsAssertedByATest` | Decision 1 and task 2.5: tests name constants; seven untested types get assertions |
| Three internally emitted event types had no cause, and the tax site could not build one | Decision 3: those methods take the cause from their caller |
| A fourth no-event zone case contradicted "exactly three" exemptions | Folded into the owner-lost exemption in the spec and Decision 5 |

Minor findings accepted: the commander-damage loss now carries a combat origin; `Combat` and the static-untap source are defined for the no-source and two-source cases; `FoundationRecordTests` and the version-swap assertion are in the tasks; reachability tests own their scenarios; `LifeLossCause` is not projected; profile counts, the keyword dependency, and mana-ability union are stated in the spec; reachability and unknown-card-type scenarios added; slices B and C merge together; `migrate-analytics` and `docs/architecture.md` are covered in Decision 9; implementation reviews are recorded under Implementation Evidence. Considered and deferred: an effect index on the cause (Risks).

**Round 3, 2026-11-24.** One fresh independent reviewer across both lanes, checking the round-2 revisions against the source. Confirmed clean: slice A closure, slice B ordering for every other scenario, cause content at the land-entry, mana, and static-untap sites, every emits row against the apply paths and the schema, all counts, task references, and governance. One material finding, accepted:

| Finding | Change Made |
| --- | --- |
| The sacrifice-cost scenario had no slice that could test it, because the payment emits no event before slice C | The scenario asserts on the `object_zone_changed` event; task 3.6 excludes it and task 4.6 adds it, with the discard cost |

Minor findings accepted: the commander is looked up by designation at the loss site; the searched-land trigger remark is removed (search does not queue triggers, and must not start to); three hashed cause choices are fixed in Decision 3; the proposal states that life payments keep `life_paid`.

**Closeout (2026-11-25).** The round-3 reviewer stated that it had no further material feedback once the one finding was fixed. The fix is the edits listed above; the author checked them and reran strict validation and the governance, naming, and documentation checks.

**Refresh, 2026-11-30.** The plan was refreshed on its build branch for the archived `close-commander-playtest-gaps`, `promote-rules-coverage-tracking`, `index-rules-tests-by-number`, and `compile-cards-from-oracle-text` (task 1.6): `rules-engine-3`, the command-zone return as a 13th reason, the walk pins, the unchanged support manifest, the coverage tracking and rule-tag duties (Decision 12), Decision 9, and two delta scenarios. The revisions are material, so the plan was reviewed again.

**Round 4, 2026-11-30.** One fresh independent reviewer across both lanes, checking the refreshed plan against the source, the tests, the coverage tooling, the rules index, the walk fixture, the support manifest, and the current main specs. It confirmed every engine-version pin, the inventories (37 types, 47 sites, 16 files, the seven untested types, 27 effect and 4 ability records, 13 reasons), that the compiler added no emitter or effect kind, the unchanged manifest, the coverage steps and the "0 unlocked" prediction, the rule tags and anchors against the 2026-11-06 edition, the walk-pin handling, and that no main-spec requirement needs a MODIFIED block. One material finding, accepted:

| Finding | Change Made |
| --- | --- |
| The closure scenario rejects any type that is not a constant of the set, but the planned sink check rejected only literals, so a private alias would pass | Decision 1 and task 2.5: a stricter `AppendEvent` check requires exactly one `GameEventTypes` constant, with probes for a literal and a non-constant argument; task 4.4 writes `ChangeLife` with one call per type |

Minor findings accepted: `ChangeLife` sets `LifeLossCause` only on a loss; task 4.1 updates the inventory test to 39 values; the order of `object_zone_changed` at every non-effect site is fixed (Decision 5); the draw step's draw and both `combat_damage_dealt` summaries get fixed cause kinds, and non-player-action rows take precedence (Decision 3); the stale `state_based_action_deferred` match is deleted (task 2.5); Steel Hellkite's note is updated and the report's head commit is the slice D commit (Decision 12, task 6.5); task 1.6 is ticked and `CodeSetCatalog`'s summary is updated.

**Round 5, 2026-11-30.** One fresh independent reviewer checked the round-4 fixes and the plan as a whole against the source. It confirmed that the stricter sink check can be built on the existing token checker, that no call site passes the type indirectly, and that the cause precedence, the coverage steps, and the rule numbers hold. No material findings. Minor findings accepted: the resolution-site order follows the item's own effect events (Decision 5); combat, mana-ability, and player-damage event order is fixed (Decision 5); `GameEvent.Create` is held to the strict check too (task 2.5); `damage_dealt` and life events have fixed player and zone fields, and `cause` is the last parameter (Decisions 3 and 5); the `Origin` comment names commander-damage losses; the `CodeSetClosureTests` summary, the two test helpers that call `AppendEvent` directly, and the faked cast in `ResolutionTestGames` are named in tasks 2.5 and 3.7.

**Closeout (2026-11-30).** The round-5 reviewer stated that it had no further material feedback. Its minor findings are the edits listed above, which the author checked against the source before rerunning strict validation and the governance, naming, and documentation checks.

## Implementation Evidence

Each slice's independent review, the slice A chain-equality check, the performance results, and the requirement-to-test map are recorded here.

### Slice A: Closed Event Type Catalog

**Chain equality (task 2.8).** The independent reviewer ran all 32 `DeterminismWalks` seeds (400 steps each) at the parent commit `6612655f` and on the slice's working tree. For each seed it wrote the final event count, `EventChain`, `StateHash`, log length, and the event types seen. The two outputs are byte-identical, with SHA-256 `f6d5c35759d25fc98fdba57618b3798b2a5d9f7383c5332b8e623ffa26f19ab5` for each. As a source check, swapping every `GameEventTypes` constant back to its value, and the four removed private constants back to theirs, makes the 16 changed engine files byte-identical to the parent. The playtester's 28 walk tests pass with `tests/Fixtures/playtest/walks/walks.json` untouched. The library test project passes 1077 tests, with 5 skipped.

**Deviation from task 2.5.** Eight event types got new behavior assertions, not seven. `land_played` had been named only by the old event-chain vector, which this slice rewrote, so `Engine/Mana/LandPlayTests` now asserts its `land_played` event. The reviewer confirmed that the eight types are exactly the ones no test named at the parent outside that vector.

**Review.** One independent reviewer read the diff and reran the chains.
- **Material finding (fixed).** The `AppendEvent` sink matcher treated any identifier before the name as a declaration, and the tokenizer reads keywords as identifiers. So `return AppendEvent(` at `Engine/GameState.Stack.cs` escaped the strict check: a mutation there to a ternary with a made-up literal passed every closure test. The matcher now skips only a real declaration, whose parentheses open with a parameter type and name. The probe gained a `return AppendEvent("made_up_event", ...)` line.
- **Minor findings, recorded as hardening and not changed.**
  - The bare-name branch of `IsOneConstantOf` accepts any identifier equal to a constant name in a file with `using static` of the set. No library file has one.
  - The `GameEvent.Create` guard checks only which file calls it. The task allows that form.
- **Rereview.** The same reviewer, on a fresh copy of the fixed tree, repeated the `GameState.Stack.cs` mutation. Two tests now fail on it, `EventTypesReachEventsOnlyAsOneConstantOfTheirSet` and `CodeSinksNeverTakeAStringLiteral`. The matcher finds all 47 library `AppendEvent` call sites and skips only the declaration in `Engine/GameState.cs`. One edge case remains: a call whose first argument opens with two identifiers in a row, such as `await X()`, would still be skipped. No such call exists, so it is not material. The reviewer stated no material findings.
- **Validation.** `pnpm validate` passed on the reviewed tree before the matcher fix. On the final tree it passed every lane but one test, `JobRecoveryPostgreSqlTests.Case19AttemptOnAnotherCheckedInInstanceIsNotRescued(claim: "ordinary")`. That test timed out waiting for a worker to check in, under load from the parallel lanes. It is server job recovery, outside this change, and its class passes 19 of 19 on rerun. `pnpm check:naming` passed.

### Slice B: Event Cause Attribution

**What changed.** `EventCause` and `EventCauseKind` (eight members) are new. Every event carries its cause, and `AppendEvent`, `GameEvent.Create`, `LosePlayer`, `AttachObject`, `DetachObject`, `IncrementCommanderTax`, and `PutEntersBattlefieldTriggersOnStack` take it as their last parameter. `GameObject.DamageCause` and `PlayerState.LifeLossCause` record origins:
- `DamageCause` is set by `DamageObject` and cleared by `ClearMarkedDamage` and `MoveToZone`.
- `LifeLossCause` is set by a private `LowerLife` helper, which every life-lowering path uses except the land-entry payment. That payment writes both fields in the same record update in `GameState.Lands.cs`, so all three payments set it.

Lethal-damage deaths, zero-life losses, and commander-damage losses carry their origins. Zero-toughness deaths, invalid attachments, and empty-library losses carry none. `RulesContract.EngineVersion` is `rules-engine-3`, and the version swap now replaces `rules-engine-3` with `rules-engine-4`.

**Deviation.** `Deferred` builds its cause from the item and effect name it already takes, rather than taking a cause parameter. Every deferral names its own item and effect, so a separate parameter could only disagree with them.

**Tests.** New cause behavior tests, each declaring rules per Decision 12:
- `TargetTests`: a spell's effect, a creature killed by a spell, a burn loss, and damage wearing off.
- `CombatTests`: combat deaths, and unblocked commander damage through to the commander-damage loss.
- `StateBasedActionTests`: zero toughness.
- `TriggerTests`: the enters trigger (603.2 and 603.6a).
- `ManaAbilityTests`: the pain land.
- `LandPlayTests`: the shock land's payment, and a loss from paying the last life.
- `TurnTests`: the static untap.

Also new: the cause walk property in `Properties/Determinism/EventPropertyTests` (700.1), and `Engine/Foundation/EventCauseReachabilityTests` ([LibraryContract]). The sacrifice-cost scenario waits for slice C, as the tasks say.

**Results.**
- **Library tests:** 1126 tests, 0 failed. No pinned format vector changed. The determinism and redaction properties pass over the new fields, and `SupportManifestTests` passes with `src/catalog-seed/mtg/rules_support_manifest.jsonl` unchanged.
- **Playtester tests:** all 618 pass, including `TheWalksTogetherReachAiAttacksBlocksAndACommanderReturn`.

**Review.** One independent reviewer checked all 47 call sites against Decision 3, the origins against Decision 4, the encoding, the tests, the walk pins, and the public surface. It ran mutations in a scratch copy.
- **Material finding (fixed).** `AZeroToughnessDeathCarriesNoOrigin` could not fail. Its zero-toughness creature had no recorded damage cause, so dropping the toughness guard in `DestroyLethalCreatures` still passed every test. Now both dying creatures carry a recorded cause: the test requires no origin for the zero-toughness death, and the recorded cause for the lethal-damage death.
- **Minor findings (fixed).**
  - `EntryLifeCost`'s doc comment had moved onto the new helper.
  - Neither the activated-ability nor the mana-ability life payment had a cause assertion. The two existing zero-life-after-payment tests in `StateBasedActionTests` now assert the cost cause on `life_paid` and as the loss's origin.
  - The evidence said every life path uses `LowerLife`; it now names the land-entry exception.
  - The walk property now also checks that each origin is well formed.
- **Carried to slice C.** The walk property's combat clause adds `damage_dealt` once that type is in the catalog.
- **Rereview.** The same reviewer repeated the three mutations in a fresh copy: the dropped toughness guard, and the activation and mana-ability payment causes changed to a player action. Each now fails a test, and the unmutated suite passes 1126 of 1126. The reviewer stated no material findings.

**Walk pins.** The causes are hashed into events and state, so every walk's final state hash changed. No action count changed, and no seed, name, or walk count changed.

| Walk | Actions | Old Final State Hash | New Final State Hash |
| --- | --- | --- | --- |
| walk-01 | 303 | `91709692271338a168b64566abd9628aca9f369948189c800d202f4fe68f626f` | `8c1543f141ebf94f9b430e769842091ea6b98a00ea8f18061ed5c41b7a49b09a` |
| walk-02 | 302 | `a74d15765e4d98c9a4e514b83a4aa4d96f17e5f9c40d279f9345512dcc2eac35` | `74f67c3d2bd7bcb69597f8217c4d4f35836524650f040a9e3ca83e68d8c1cbcc` |
| walk-03 | 300 | `f8b7bd78e6f15eb9a2bbfae616247abecf1f33d8a759dda3cf7b463e5a9beed9` | `0a6e49628a2fbc6808b76babdb9f6ff6ec7db545c28e45287b96e5c712cebf24` |
| walk-04 | 303 | `0e9c9602c951726f2a392812728dda06174bb494e3b27c6e93959dfa022a9976` | `067a107a5c6bae3f833521e69aa6179f201f647304dd81e6a710df4c44066a35` |
| walk-05 | 300 | `bf446a4db1beeccb154ca5f13c0352d20f2d87f6fbf41f802ae745fd1c3e3fd0` | `f39a32d7ffe6323aacbb16a4c3567d9e3a250d3b5c6a391bfeceaacbf7a4c35d` |
| walk-06 | 303 | `ca570a08baa85487d44be0c3ad496d7fdb8308eecc93d4d45b038069350d0efd` | `d65a9fefce4ed509d93126b395306df928e761d4be2cceaea18991341e9cca3b` |
| walk-07 | 302 | `f07ddca031aa02fed300471f018a4ae146c899dc42af760da64632f0a7355ef2` | `dfecd6052660d9870d6924922076a37696a8596a21701b0d8d331d0c827a7533` |
| walk-08 | 300 | `997787842623f916c38445959a8a57d1871e7df593916b43efb98e45dc2667a5` | `67ab5ef2ee4d4eacbcca38b49f66b9a42c93dcd84a36698a0b462fe554f59b81` |
| walk-09 | 303 | `764ca65f24877f7eb2671ad8d4e2a306b0c37db572004e8836c9cacbf47142a6` | `92d5d74ab85134a2d3e0c6d6384d99853be5db25c0616ebf8fc593a3f9f8c51c` |
| walk-10 | 303 | `9d2c108d3efc8603ad7c2cff2324ef55f13ec437b33ba0a0b756df20eaf2cf66` | `5a9d7d1fcd60ff646f505de3a65725480c29cdf5feadf3c24ae7a63bc7d10262` |
| walk-11 | 301 | `ace28130d90c6eaa8f984d0bd14a53fb723e9a6d08b7d468a1ef3914d0826824` | `750195c9dceb034510b5b79b3fe835f37ee5819febf47fdd1b57524b6a958912` |
| walk-12 | 305 | `942970fc01f8eae7aa91009b597609f5e7b5d97b232e135356df651fde71e73c` | `6c5750204d119e168361dad3ca5863cedabeafa2979c05a17aafd6a1a48dbbc6` |
| walk-13 | 301 | `3ce39227f5906f1c27f115f5986ebec7032430fa14e6489abe052c193e56334f` | `3d5d83bee3847281aff3ed69236667662d518f5babe1b4ba6bd05d1424b40963` |
| walk-14 | 301 | `4b718554a9e04ba98e96b5c53597c2e24563f03532657e7a1598d1ea804a3edd` | `1feeb4f0f9bdd723f7c8db782a3b195b847cf409954ac16f810acc7186564f6f` |
| walk-15 | 301 | `ad5227d05d77e55b3ca8561bb6c3fc5678e0565b4d0c517c93884a78f005b376` | `64da838f2d19089e847564dd82e5fe5882bdb59a982006dee167938157f7bb2b` |
| walk-16 | 301 | `3de88f8d7f026d5843f61a6d6fc34c5a7ca90a58a33ae9a8a2d96e17e46a76d8` | `6426479a3d60dcd39f6bdeb381446489f0453141c89f608b6dafdb37ed15b746` |
| walk-17 | 300 | `da9e5bd5540a97a21ce4de0c8361d33c085ee792900aca91dc062a5be41c4232` | `de6f8ea5c0db35677b455fe9e70a003abcba2244fa6405c8136156e1e919a355` |
| walk-18 | 303 | `bb323d8ab3ed306cf0c0f09dff7e646e0e234afeb754e77c311ded4de7dabfc5` | `b2dbbac03a4bc2f0e20ca6683538497c0fe3ea14921fa9e3657594923660d8ec` |
| walk-19 | 300 | `9eee7ace87ea1b4b5819fd67473dd1bdd1a183d9fd0cd0c184f1420f43405e5b` | `ac52d7a14fe9075d177f3c4df663c12f33b6f455e83aceb72a3c0c76a7d65e1d` |
| walk-20 | 301 | `d21a23b24b082a43d6897feb8c941f61381a2588897fff59bd637ba35a270b4d` | `4ebee234b8f6e5dce8364619a3b20b0f2a5379667950202de2a24fe1efe5826d` |
| walk-21 | 300 | `fd656527ec8930ee0d0e632e7c47e7176851a1c51e77449f3a022c3f3002f642` | `3e6a1c8051c1fbe80149d6a4ca07c2c8b6dab593222b135b6501b0bf900af71f` |
| walk-22 | 301 | `40164f6bbbeb1db2befaa6605c51b9a0fb7a9c2f97fdd2948bff27bd62f376c5` | `56860a60f729c2912bccc406239efc55778724b0ac9205f12c5aa40e9970dccc` |
| walk-23 | 302 | `5d94133d6813241936693554df819d245956ba8d983be0757edc67b13a282270` | `993130c32dd9bef6a9b39793166ba67beba09a377a72796075f3cb2e1eff0c92` |
| walk-24 | 303 | `ccd711494f313d91b6ea73cc8adbeb94e54c024090ba86514f522ecd4d5988cb` | `dfc852b4cc03b75ca7d06ae1cf30ab35840c54d0d4a80d7325a51b94ffc267bc` |

### Slice C: Complete Zone-Change, Damage, And Life Events

**What changed.** `ZoneChangeReason` (13 members) is new, and `object_zone_changed` and `damage_dealt` join the event catalog, which now holds 39 types. A new partial file, `GameState.Records.cs`, holds the helpers every zone change, damage, and life change goes through:
- `RecordZoneChange` appends `object_zone_changed` with the owner as the event's player, the destination as its zone, and the object's controller before the move.
- `DamageObject` and `DealDamageToPlayer` append `damage_dealt` for a positive amount. The `combat` detail is true exactly when a combat cause deals the damage, so the flag cannot disagree with the cause.
- `ChangeLife` replaces `LowerLife` and `GainLife` and emits `life_lost` or `life_gained`. It sets `LifeLossCause` only on a loss, and does nothing for a zero delta or a player who is missing or has lost.
- `PayLife` replaces the three payment writes and keeps `life_paid`.

Every site in Decision 5's table records its move in the order Decision 5 gives. The activation now pays its sacrifice or discard cost before its life cost, so the zone change precedes `life_paid`. No legal action, cost check, or action count changed.

**Deviation.** `ChangeLife` also skips a player who has lost. Before this slice, damage to such a player lowered a life total no one reads. No path reaches it: target checks exclude lost players, a loser's attackers leave combat, and a mana ability damages its own controller. The walk-step helper would report any life change without an event.

**Tests.** Each new test ends with the state-difference helper and declares its rules per Decision 12:
- **Reasons:** `LandPlayTests` (played, with the payment order), `CastingTests` (cast and resolved; a commander cast from the command zone), `TargetTests` (destroyed; countered), `SpellEffectTests` (the sweeper; battlefield exile), `TriggerTests` (graveyard exile), `ActivationTests` (sacrificed with the cost cause before `life_paid`; discarded; searched), `StateBasedActionTests` (lethal damage and zero toughness), `AttachmentTests` (invalid attachment), and `CommanderZoneChoiceTests` (returned to the command zone with its player-action cause).
- **Other scenarios:** effect damage to a player, a spell-damage death, the mass damage effect, a drawn card, an unblocked attacker, an attacker with no power, combat deaths, a player who loses with permanents, and a commander left in the graveyard.
- **Slice B tests extended:** the pain land asserts its order and the causes on `damage_dealt` and `life_lost`; the enters trigger asserts the resolution's zone change carries the resolution cause.
- **Properties:** `Support/StateDifference.cs` runs after every step of all 32 determinism walks (700.1), and the walk property's combat clause now covers `damage_dealt`. `Engine/Foundation/ZoneChangeReasonReachabilityTests` runs its own scripted scenarios plus the walks and requires all 13 reasons.
- **Updated assertions:** four event-order assertions in `CommanderZoneChoiceTests` and `StateBasedActionTests` now include the zone changes.

A mutation that drops the resolution's `RecordZoneChange` makes the walk-step property fail ("p1:library:13 moved stack to battlefield with no object_zone_changed").

**Results.**
- **Library tests:** 1182 tests: 1177 passed, 0 failed, and 5 skipped by their own explicit filters. No pinned format vector changed. The walk-step state-difference property passes on every step of all 32 walks, and `SupportManifestTests` passes with `src/catalog-seed/mtg/rules_support_manifest.jsonl` unchanged.
- **Playtester tests:** all 618 pass, including `TheWalksTogetherReachAiAttacksBlocksAndACommanderReturn`.
- **`pnpm validate`:** every lane passed except one frontend end-to-end test, the mobile keyboard-only deck journey, which hit its 90-second timeout under full-validate load. This slice changes no frontend code; the test file rerun alone passed 44 of 44.

**Review.** One independent reviewer checked every zone-collection write and `MoveToZone` call against Decision 5, the event order at every site, the damage and life helpers, the tests, the walk pins, and the public surface. In a scratch copy it ran five mutations (dropping the cast, the battlefield-move, and the state-based-death zone changes, the object `damage_dealt`, and the `life_lost` append), and each failed both the walk-step property and a behavior test (the object `damage_dealt` drop failed only 2 of 32 seeds, the net-comparison blind spot the helper's remarks name). It found no material defects.
- **Minor findings (fixed).**
  - The state-difference helper now also requires an object's zone-change events to chain and, when the object's net zone is unchanged or private, to start and end where it did. Its doc comment names the blind spots net comparison leaves to the behavior tests: an extra event that records a real move correctly, an extra event for an object that left the game with its owner, the recorded reason, damage on a creature that leaves in the same transition, and player `damage_dealt` beyond the life change.
  - The commander-cast test now asserts the whole zone-change event and its player-action cause.
  - The `GameState.Records.cs` summary no longer says "three helpers".
  - Decision 5 now says which damage event of a blocked pair comes first.
- **Recorded, not fixed.** Sacrifices, state-based deaths, and Aura burials put the card in its controller's graveyard while the event names the owner. This predates the slice and diverges only once a control-changing effect exists; it is listed under Later Changes.
- **Rereview.** The same reviewer reran the unmutated suite in a refreshed copy: 1177 of 1182 passed, 5 skipped by explicit filter, 0 failed. A duplicated cast event failed all 32 walk seeds through the chain check, and a wrong cast `from_zone` failed all 32 through the start and end check. An extra zone change for a losing player's permanents passed the walks and failed `StateBasedActionTests`; the helper's remarks now name that blind spot. Its two wording minors are applied, and it stated no material findings.

**Walk pins.** The new events change every walk's event chain, so every final state hash changed. No action count changed, and no seed, name, or walk count changed.

| Walk | Actions | Old Final State Hash | New Final State Hash |
| --- | --- | --- | --- |
| walk-01 | 303 | `8c1543f141ebf94f9b430e769842091ea6b98a00ea8f18061ed5c41b7a49b09a` | `eb49cd6bf607209e71288334a79c171df50c57a3d30065cf1868d84bc8473ef5` |
| walk-02 | 302 | `74f67c3d2bd7bcb69597f8217c4d4f35836524650f040a9e3ca83e68d8c1cbcc` | `fba59191a44daf0dcbe1140d10947c6abf29ca0013047d77e4c9310e4257f021` |
| walk-03 | 300 | `0a6e49628a2fbc6808b76babdb9f6ff6ec7db545c28e45287b96e5c712cebf24` | `764270853b49f7a57a50c13b7dd02f2736aa45834fa8199548127f5cf283edf7` |
| walk-04 | 303 | `067a107a5c6bae3f833521e69aa6179f201f647304dd81e6a710df4c44066a35` | `e1f21c140b9935aa9232d1db33d6327a3219cada6137641d67ad9d5caa96c54c` |
| walk-05 | 300 | `f39a32d7ffe6323aacbb16a4c3567d9e3a250d3b5c6a391bfeceaacbf7a4c35d` | `e278ff4c455d63015ac9088c9e10066ec6661dd40772a433932541d45b6eb6a2` |
| walk-06 | 303 | `d65a9fefce4ed509d93126b395306df928e761d4be2cceaea18991341e9cca3b` | `96ac0ffe705e93eaa8832445b78bab73f070d058318cd3f41368b26d4d8d62bf` |
| walk-07 | 302 | `dfecd6052660d9870d6924922076a37696a8596a21701b0d8d331d0c827a7533` | `c76469c0b77404a379782dbc6d186c2615d5749ecf0a31605957b6c349ded1c5` |
| walk-08 | 300 | `67ab5ef2ee4d4eacbcca38b49f66b9a42c93dcd84a36698a0b462fe554f59b81` | `cbc37da134803750a25599d80b1474b85d3cfa8f97470ff7a134fcfbb6c2225d` |
| walk-09 | 303 | `92d5d74ab85134a2d3e0c6d6384d99853be5db25c0616ebf8fc593a3f9f8c51c` | `83adb54957baa35a7d6cf2173fd493e8c903933577777f39fad856c17fed11c6` |
| walk-10 | 303 | `5a9d7d1fcd60ff646f505de3a65725480c29cdf5feadf3c24ae7a63bc7d10262` | `b374667af5a26dbda20d5c1b571404a2b2909f48cdb2fa35461c0fb406b43b38` |
| walk-11 | 301 | `750195c9dceb034510b5b79b3fe835f37ee5819febf47fdd1b57524b6a958912` | `e6794d3bed2fa56741edc2578569d23330c2ad8e230f1953d50d4f2d106b12bb` |
| walk-12 | 305 | `6c5750204d119e168361dad3ca5863cedabeafa2979c05a17aafd6a1a48dbbc6` | `178a4c00a0a9865a3aa779327ce758d3564c2fac8a8f2949a9ed2ff487152d1b` |
| walk-13 | 301 | `3d5d83bee3847281aff3ed69236667662d518f5babe1b4ba6bd05d1424b40963` | `90bff2807fa68d92747cdde1d35e89011c49375ce5958f075fce39b4811c351a` |
| walk-14 | 301 | `1feeb4f0f9bdd723f7c8db782a3b195b847cf409954ac16f810acc7186564f6f` | `68f673fc1386f584cc3f1703b1948ebcf313d8f9710115ba15504a75b2d5ca67` |
| walk-15 | 301 | `64da838f2d19089e847564dd82e5fe5882bdb59a982006dee167938157f7bb2b` | `7af3ee0af6661c06c739390402ddfff15e48ffb38a84a151504949deaaf8353a` |
| walk-16 | 301 | `6426479a3d60dcd39f6bdeb381446489f0453141c89f608b6dafdb37ed15b746` | `4cd9987139560ea2ec875f7f84331fef013220516eb31d34851f6f5d2af93900` |
| walk-17 | 300 | `de6f8ea5c0db35677b455fe9e70a003abcba2244fa6405c8136156e1e919a355` | `1dec7844d49388d27befdd29ab5d8e7f95be99219d98c2da02f7a51e4f754f1a` |
| walk-18 | 303 | `b2dbbac03a4bc2f0e20ca6683538497c0fe3ea14921fa9e3657594923660d8ec` | `67e64b7153f81c6f4383cf791840b2fde59ab8266017fb58bce767c814a8970b` |
| walk-19 | 300 | `ac52d7a14fe9075d177f3c4df663c12f33b6f455e83aceb72a3c0c76a7d65e1d` | `6592ebd38b64bfb5ab6f137540180dcb5f1ff11f182eb08e5fde641b3a1b8245` |
| walk-20 | 301 | `4ebee234b8f6e5dce8364619a3b20b0f2a5379667950202de2a24fe1efe5826d` | `580d47a62905b87f564b866240ee1c187d0a786427f4fa51e2bbfd4282cbeff0` |
| walk-21 | 300 | `3e6a1c8051c1fbe80149d6a4ca07c2c8b6dab593222b135b6501b0bf900af71f` | `bf6716597666a465bbcc565a67ea171f26c11429844fbc3e5d079eb833a2d16c` |
| walk-22 | 301 | `56860a60f729c2912bccc406239efc55778724b0ac9205f12c5aa40e9970dccc` | `f00788b3e7f8b468d76b4b10d4eea4f0e054ac0c79faa8c7420461ad7cb7d7e9` |
| walk-23 | 302 | `993130c32dd9bef6a9b39793166ba67beba09a377a72796075f3cb2e1eff0c92` | `7731531c1f41d4cb6316a18efcb6e8d512962418950e8eaf9f7c4206566d74c4` |
| walk-24 | 303 | `dfc852b4cc03b75ca7d06ae1cf30ab35840c54d0d4a80d7325a51b94ffc267bc` | `157813b0591bcc4a124ff9d203bc57463f25651a47c4b966584908d2535c9885` |

### Slice D: Interaction Signatures And Profiles

**What changed.** New public types: the `InteractionCategory` enum (17 members), the `InteractionSubject` enum (5 members), `InteractionEntry`, `InteractionSignature`, `InteractionSignatures`, `InteractionCount`, `CardInteractionProfile`, and `InteractionProfiles`. `CanonicalNames` maps both enums to snake_case names, and the profile entries are ordered by those names.
- `InteractionSignatures.Of` has one exhaustive switch over each sealed hierarchy and implements the Decision 6 table as written. The reviewer traced every event the engine appends under an effect cause and found no cell to correct, so task 5.2 changed nothing in the table.
- `InteractionProfiles.Build` applies the Ramp rule of Decision 7. A mana ability, a top-level library search, or a search inside an ability qualifies a nonland card with known types.

No engine file changed, and no hash, event, or walk pin moved.

**Deviation.** Three statements the first draft used are outside the library's purity allowlist. `PurityRuleTests` caught them and they were replaced:
- a string hash in `CardInteractionProfile.GetHashCode`, now the entry count;
- a `List<T>` while building entries, now `Append`;
- a reflected type name in the "no declared signature" exception.

**Tests.**
- **`Capabilities/InteractionSignatureTests`:**
  - totality by reflection over all 27 effect kinds and all 4 ability kinds;
  - one row test for each table row and value variant: 32 effect rows and 10 ability rows, including draw, damage, exile, sweeper, keyword, and an unmodeled keyword;
  - a check that the four bookkeeping types are catalog members that no signature lists;
  - the emits walk property on all 32 determinism seeds (700.1), plus scripted scenarios for the paths the walks miss: shock-land life payment, revealing a land, a pain land, the static untap, an empty-library draw, and seven removal and damage spells;
  - emits reachability over those scenarios and the walks;
  - a test that rows sharing an effect name emit the same types.
- **`Capabilities/CardInteractionProfileTests`:**
  - curated profiles from all 15 default providers: a basic land, a fetch land, a card with unknown types, and an unsupported card, among others;
  - an unsupported card that keeps executable records and still gets no entries;
  - order and equality on a second build, with an unchanged bundle digest;
  - entry ordering;
  - an effect inside an ability counted once;
  - one Ramp entry for two mana abilities;
  - an unchanged game in progress;
  - reachability of every category and subject.

`FoundationRecordTests` checks the two new canonical name sets.

**Results.** The library test project has 1292 tests: 1287 pass, 0 fail, and 5 are skipped by their own explicit filters. `pnpm validate` passed every lane, and `pnpm check:naming` passed.

**Review.** One independent reviewer checked `Of` against every row of Decision 6 and against the engine's apply paths, the profile rules against Decision 7, the tests against tasks 5.4 and 5.5, and the repository conventions. In a scratch copy, its full library run had no failures. Its mutations covered each Ramp condition and the ordering, and each failed a test. It found no material defects.
- **Minor findings (fixed).**
  - A cause names an effect by name, so the walk property and the reachability test pool the two damage rows and the two continuous modifiers. Dropping `life_lost` from the targeted-damage row in both `Of` and its expected row passed the whole signature class. The new same-name test fails on that mutation and keeps the emits fixed per kind.
  - No test had a nonland card with two mana abilities. One now asserts a single Ramp entry.
- **Recorded, not changed.**
  - Reachability is checked per effect name across all scripted scenarios and walks, not by applying each row on its own. That meets the per-kind wording of the requirement.
  - The "no declared signature" exception no longer names the kind, because the purity rules exclude reflection. The totality test and the row theories still name it.
- **Rereview.** The same reviewer worked in a fresh copy. The unmutated suite passed 1287 of 1292 tests, with 5 skipped by explicit filter and 0 failed.
  - Dropping `life_lost` from the targeted-damage arm failed the new same-name test, its row test, and the curated Lightning Bolt profile.
  - Adding one Ramp entry per mana ability failed the new single-Ramp test.

  The reviewer stated no material findings.

### Slice E: Evidence, Tracking, And Documentation

**Performance (task 6.1).** The explicit performance command ran in Release, single-threaded, on the same machine: once at the base commit `3208dabf` from a throwaway worktree, and once on the slice D commit `5f8d630d`, whose library code the slice E tree carries unchanged. The machine was macOS 27.2.1 Arm64 with 14 logical processors, running .NET 11.0.0 with workstation GC. Load averages were 5.35, 22.25, and 25.09 (1, 5, and 15 minutes) before the base run, and 3.13, 17.58, and 23.05 before the slice run. The longer averages are still settling from the earlier `pnpm validate`. Every workload stayed within its budget, and no budget was missed.

| Workload | Budget | Before p95 | After p95 | After Headroom |
| --- | --- | --- | --- | --- |
| New game, four 100-card seats (n=200) | 25 ms | 1.003 ms | 1.783 ms | 14.0x |
| Decision step in games with up to 2,000 events | 5 ms | 4.070 ms (n=12,450) | 4.138 ms (n=11,808) | 1.2x |
| Replay of 1,000 actions (budget on the max, n=10) | 2,000 ms | max 10.644 ms | max 11.849 ms | 168.8x |

The three kept walks each ran 2,500 actions.

| Walk | Events Before | Events After | Events Per Action Before | Events Per Action After |
| --- | --- | --- | --- | --- |
| perf-1 | 3,593 | 3,824 | 1.44 | 1.53 |
| perf-2 | 3,601 | 3,767 | 1.44 | 1.51 |
| perf-3 | 3,577 | 3,765 | 1.43 | 1.51 |

- **Decision step.** The games reach 2,000 events sooner, so the sample shrank from 12,450 steps to 11,808. Its 1.2x headroom is the same as before this change.
- **New game.** Its p95 rose by 0.78 ms, and it keeps 14x headroom. Game creation records no zone change. What it gains is the cause on its events and the two new recorded-cause fields, which are encoded and hashed for about 400 objects and 4 players. The cause of the rise was not isolated from the load difference between the two runs.

**Documentation (task 6.2).** The rules-library paragraph of `docs/architecture.md` now describes:
- the closed event catalog;
- the cause every event carries;
- the zone-change, damage, and life events;
- the interaction signatures and diagnostic profiles, which nothing stores or hashes.

`pnpm run check:docs` passes.

**Playtester (task 6.4).** The playtester suites (the `Playtesting` namespace of `Grimoire.Server.IntegrationTests`) pass 618 of 618 on the slice E tree against `rules-engine-3` with the slice C walk pins. That includes the seeded walks, `TheWalksTogetherReachAiAttacksBlocksAndACommanderReturn`, and the redaction and wire-redaction checks. The playtester landed first, so this change owns these reruns (Decision 9).

The playtest resource suite (`scripts/perf/playtest/perf.mjs`) ran on 2026-12-01 on a freshly reset and bootstrapped `grimoire-validate` stack, with `web` and `db` limited to 2 CPUs and 2 GiB. Every workload passed with zero errors.

| Workload | Budget | Per-Repetition p95 |
| --- | --- | --- |
| readiness | 1,500 ms | 8.1, 8.6, 12.5 ms |
| start | 2,000 ms | 15.6, 12.8, 13.4 ms |
| action with AI work | 400 ms | 27.0, 24.9, 28.2 ms |
| read | 50 ms | 3.6, 3.4, 3.5 ms |

Sixteen sessions at 500 log steps added −5.6 MiB, within garbage-collector noise and against a 512 MiB budget. The stack was stopped afterwards.

**Coverage tracking (task 6.5).**
- **Capability and map.** `cap.closed-events-with-causes` is `present: true` in `capability-taxonomy.json`. Steel Hellkite's deck-map entry no longer requires it, and its note says the combat-damage condition now reads the damage records with their source. That note is a map correction.
- **Report.** A fresh catalog coverage report was generated in `grimoire-validate` from this worktree. The status check found no containers, then `catalog:bootstrap` and `playtest:coverage --commander-catalog` ran, and the containers were stopped. The image's platform manifest was `sha256:1909e6401eea51377030629e736dc8b9c8d6bb5962826e04b6fa578cec5e155f` both after the bootstrap and after the report. The capability version is `initial-capabilities-v1`. The report covers 704 supported cards of 32,643, and its SHA-256, `237c0a8ded483e250e91f3e8fe580fe1a85804f4c21d3c1bbe60304b5a37b1d3`, equals the previous report's, because the report carries no engine version.
- **Extracts and maps.** Both regenerated support extracts are byte-identical. No support moved, so no map changed beyond the correction above.
- **Pins and outputs.**
  - `pin --coverage` re-pinned the taxonomy and deck map.
  - `inputs.json` names the slice D commit as `coverageReport.headCommit`, with `generatedAt` 2026-12-01, the two image fields, and `rulesContract.engineVersion` `rules-engine-3`.
  - `rank` and `deck` regenerated the outputs, and `pnpm check:rules-coverage` passes.

**Local anchor check (task 6.6).**
- **Anchor coverage.** `AnchorCoverageTests.EveryPresentCapabilityAnchorHasATest` passes with the capability present. All 69 default `RuleIndex` tests pass.
- **Explicit check.** It ran on `.tmp/catalog-imports/mtg_rules_20261106.txt`:
  - edition 2026-11-06;
  - SHA-256 `d7cdcc11f2b7ab88b1164791dd0cafb6bf0c4e1f0863e0ee6abca2d3a7fb7674`;
  - parser `structural-v1`;
  - 3,556 entries and 3,339 distinct numbers;
  - 287 numbers checked, none missing; passed.

**Per-change evidence (task 6.7), per the coverage README.**
1. **Estimated points:** 8, the taxonomy's effort.
2. **Actual effort:** 13 points in hindsight. There were 47 event sites to attribute, plus the state-difference helper and the signature table, which the 8 did not anticipate. The branch has seven commits: the plan refresh, slices A to E, and the archive.
3. **Capabilities:** none added, split, merged, or found unneeded.
4. **Map corrections:** one, Steel Hellkite's entry in the deck map. The staple map is unchanged.
5. **Staples and milestone decks unlocked:** predicted 0, actual 0.
   - Supported staples stay at 46, and no deck becomes playable.
   - Each milestone deck's points to playable drop by 8: from 284, 276, 249, and 240 to 276, 268, 241, and 232.
   - Points to all 300 staples drop from 372 to 364 on the unweighted and rank-weighted curves, and from 488 to 472 on the doubled-framework run.
6. **Performance:** the p95 values and machine load above.
7. **Compiler effects:** no production or template added, and no card moved tier. `SupportManifestTests` passes with the manifest unchanged.
8. **Walk, AI policy, and fingerprint effects:** the walk pins were regenerated in slices B and C with no action count changed, and the AI policy is untouched. Playtest fingerprints change with the bundle digest under `rules-engine-3`.

**Validation (task 6.8).** `pnpm validate` passed every lane on the slice E tree, and `pnpm check:naming` passed. Only wording in this file and `docs/architecture.md` changed after the run, and `pnpm run check:docs` passes on the result.

**Cross-slice review (task 6.9).** One independent reviewer covered the whole branch since `3208dabf` and the slice E evidence.
- **Code.** It traced every public zone write, damage path, and life path against the spec's requirements and exemptions, the recorded causes and origins, every signature cell against its apply path, and `GameEvent.Create`'s single caller. It found no gap between slices.
- **Evidence.** It confirmed that every test named in the requirement-to-test map exists and asserts its scenario. It also checked the coverage data, digests, and outputs, the per-change items, and the performance arithmetic.
- **Checks.** In a scratch copy, the library suite passed 1,287 of 1,292, with 5 skipped and 0 failed. `check:rules-coverage`, `check:docs`, `check:naming`, and strict OpenSpec validation all passed.
- **Material findings (fixed).**
  - The performance evidence said setup now records its moves. It does not: game creation emits no zone change. The evidence now names what game creation actually gained.
  - `docs/architecture.md` said every zone change leaves an `object_zone_changed` event, without the spec's exemptions. It now defers to them and names three examples.
- **Minor finding (fixed).** One map row also cited a naming test that does not prove reachability. The row now cites only the reachability test.
- **Rereview.** The same reviewer confirmed all three fixes are accurate and stated no material findings.

**Known follow-up outside this write set.** The Seed Refresh steps in `scripts/rules-coverage/README.md` do not mention regenerating the rules support manifest; `docs/development/development.md` does.

**Requirement-to-test map (task 6.3).** Each added scenario and the test that proves it. All of them pass in the slice E library run. Class names are relative to `tests/Grimoire.GameRules.Tests`.

| Requirement | Scenario | Test |
| --- | --- | --- |
| Closed Game Event Type Catalog | A seeded walk is checked against the catalog | `Properties/Determinism/EventPropertyTests.EveryWalkEventHasATypeFromTheClosedCatalog` (32 seeds) |
| | Library code names an unpublished event type | `CodeSets/CodeSetClosureTests.EventTypesReachEventsOnlyAsOneConstantOfTheirSet` and `CodeSinksNeverTakeAStringLiteral`, with the probe `TheSourceChecksSeeConstantsAliasesStaticImportsLiteralsAndSinks` |
| | A published event type is never emitted | `CodeSets/CodeSetClosureTests.EveryCodeHasAnEmissionSiteInTheLibrary` and `EveryCodeIsAssertedByATest` over the eighth code set; `Engine/Foundation/FoundationRecordTests.TheEventTypeCatalogHoldsTheInventoriedTypes` |
| Complete Zone-Change, Damage, And Life Events | A targeted effect destroys a creature | `Engine/Resolution/TargetTests.ADestroyEffectRecordsTheDestroyedCreatureBeforeItsSummary` |
| | A sweeper destroys several creatures | `Engine/Resolution/SpellEffectTests.ASweeperRecordsEachDestroyedCreatureConsecutivelyBeforeItsSummary` |
| | A permanent spell resolves | `Engine/Mana/CastingTests.APermanentSpellRecordsItsCastAndItsResolutionOntoTheBattlefield` |
| | Lethal damage is applied by a state-based action | `Engine/Turn/StateBasedActionTests.LethalDamageAndZeroToughnessDeathsRecordTheirMovesBeforeTheirActions` |
| | A dead commander returns to the command zone | `Engine/Turn/CommanderZoneChoiceTests.ReturningADeadCommanderRecordsItsMoveWithAPlayerActionCauseBeforeTheChoice` |
| | A dead commander stays in the graveyard | `Engine/Turn/CommanderZoneChoiceTests.LeavingADeadCommanderInTheGraveyardRecordsNoZoneChange` |
| | An effect deals damage to a player | `Engine/Resolution/TargetTests.ADamageEffectOnAPlayerRecordsTheDamageThenTheLifeLossBeforeItsSummary` |
| | An unblocked attacker deals combat damage | `Engine/Resolution/CombatTests.AnUnblockedAttackerRecordsItsCombatDamageAndTheLifeLossBeforeItsCombatDamageEvent` |
| | An attacker with no power deals no damage | `Engine/Resolution/CombatTests.AnAttackerWithNoPowerRecordsNoDamageOrLifeLoss` |
| | A mass damage effect damages each creature | `Engine/Resolution/SpellEffectTests.AMassDamageEffectRecordsEachCreaturesDamageConsecutivelyBeforeItsSummary` |
| | A card is drawn | `Engine/Resolution/SpellEffectTests.ACardDrawnByAnEffectKeepsItsDrawEventAndHasNoZoneChange` |
| | A player loses with permanents on the battlefield | `Engine/Turn/StateBasedActionTests.APlayerWhoLosesWithPermanentsRecordsTheLossAndNoZoneChange` |
| | A zone-change reason is never produced | `Engine/Foundation/ZoneChangeReasonReachabilityTests.EveryZoneChangeReasonIsProduced`; the requirement's every-step clause is `Properties/Determinism/EventPropertyTests.EveryWalkStepRecordsEventsForItsStateDifference` (32 seeds) |
| Event Cause Attribution | A spell's effect is applied | `Engine/Resolution/TargetTests.ASpellsEffectEventsCarryItsStackItemCause` |
| | A mana ability damages its controller | `Engine/Mana/ManaAbilityTests.APainLandsDamageCarriesItsManaAbilityCause` |
| | A creature dies to damage from a spell | `Engine/Resolution/TargetTests.ACreatureKilledByASpellsDamageCarriesTheSpellAsItsOrigin` |
| | A creature dies to combat damage | `Engine/Resolution/CombatTests.CreaturesKilledInCombatCarryTheCreatureThatDamagedThemAsTheirOrigin` |
| | A player loses to burn | `Engine/Resolution/TargetTests.APlayerBurnedToZeroLifeCarriesTheSpellAsTheLossOrigin` |
| | A creature dies to zero toughness | `Engine/Turn/StateBasedActionTests.AZeroToughnessDeathCarriesNoOrigin` |
| | Damage wears off | `Engine/Resolution/TargetTests.DamageWearingOffClearsItsRecordedCause` |
| | An enters trigger is put on the stack | `Engine/Resolution/TriggerTests.AnEntersTriggerCarriesTheCauseOfThePermanentsEntry` |
| | A walk's events are checked for causes | `Properties/Determinism/EventPropertyTests.EveryWalkEventCarriesAWellFormedCause` (32 seeds) |
| | A sacrifice cost is paid | `Engine/Mana/ActivationTests.ASacrificeCostIsRecordedWithACostCauseBeforeTheLifePayment` |
| | A land pays life as it enters | `Engine/Mana/LandPlayTests.AShockLandsLifePaymentCarriesACostCauseIntoALoss` |
| | A player pays their last life | `Engine/Mana/LandPlayTests.AShockLandsLifePaymentCarriesACostCauseIntoALoss`; `Engine/Turn/StateBasedActionTests.APlayerAtZeroLifeAfterAManaAbilityLosesBeforeAnyoneGetsPriority` and `APlayerAtZeroLifeAfterALifeCostActivationLosesBeforeAnyoneGetsPriority` |
| | A static effect untaps permanents | `Engine/Turn/TurnTests.AStaticUntapNamesThePermanentThatHasIt` |
| | An unblocked attacker's damage names the attacker | `Engine/Resolution/CombatTests.AnUnblockedAttackerRecordsItsCombatDamageAndTheLifeLossBeforeItsCombatDamageEvent` |
| | A player loses to commander damage | `Engine/Resolution/CombatTests.UnblockedCommanderDamageNamesTheCommanderOnTheDamageTheLifeLossAndTheLoss` |
| | A cause kind is never produced | `Engine/Foundation/EventCauseReachabilityTests.EveryEventCauseKindIsProduced` |
| Declared Interaction Signatures | A targeted destroy effect is asked for its signature | `Capabilities/InteractionSignatureTests.AnEffectKindHasItsDeclaredSignature("destroy")` |
| | A sweeper is asked for its signature | `AnEffectKindHasItsDeclaredSignature("sweeper with life gain")` |
| | A damage effect's signature depends on its fields | `AnEffectKindHasItsDeclaredSignature("targeted damage")` and `("damage to the controller")`; `AnAbilityKindHasItsOwnEntriesAndTheUnionOfItsEffects("mana ability with damage")` |
| | An Aura's modifier names the attached object | `AnEffectKindHasItsDeclaredSignature("power and toughness modifier")` |
| | A triggered ability carries its effect's signature | `AnAbilityKindHasItsOwnEntriesAndTheUnionOfItsEffects("enters draw trigger")` |
| | A new effect kind is added without a signature | `EveryEffectAndAbilityKindHasADeclaredSignature` |
| | A structural effect has no interaction | `AnEffectKindHasItsDeclaredSignature("enters tapped")` and the other structural rows |
| | A walk's effect events are checked against signatures | `EveryWalkEventCausedByAnEffectHasATypeItsKindEmits` (32 seeds) and `EveryScenarioEventCausedByAnEffectHasATypeItsKindEmits` |
| | A signature names an event type its kind never produces | `EveryEmittedTypeIsProducedByAnApplicationOfItsKind`, with `EveryRowSharingAnEffectNameEmitsTheSameTypes` |
| | A category or subject is never produced | `Capabilities/CardInteractionProfileTests.EveryCategoryAndSubjectIsProduced` |
| Diagnostic Card Interaction Profiles | A removal spell is profiled | `Capabilities/CardInteractionProfileTests.ACuratedCardHasItsExpectedProfile("murder")` |
| | A mana rock and a land are profiled | `ACuratedCardHasItsExpectedProfile("thought-vessel")` and `ABasicLandMakesManaWithoutRamp` |
| | A fetch land is profiled | `ACuratedCardHasItsExpectedProfile("terramorphic-expanse")` |
| | A card with unknown card types is profiled | `ACuratedCardHasItsExpectedProfile("sol-ring")` |
| | An unsupported card is profiled | `AnUnsupportedCardHasAnEmptyProfileThatNamesIt` and `AnUnsupportedCardWithExecutableRecordsStillHasNoEntries` |
| | Profiles are built twice | `ProfilesAreInOrdinalCardOrderAndEqualOnASecondBuild` |
| | Building profiles does not affect a game | `BuildingProfilesDoesNotAffectAGameInProgress` |

### Archive

- **Rebase (task 7.1).** Since the plan refresh, `main` has gained only the job-operations test fixes (`104ee822`), and `openspec/specs/**` is unchanged. There is nothing to reconcile, and the branch is not rewritten. Strict validation of the change and `pnpm run check:openspec` pass.
- **Rehearsal (task 7.2).** A throwaway worktree at `ec4b3cca` ran `openspec archive surface-card-interactions --yes`. It added the five requirements to `mtg-rules-capabilities` (5 added, 0 modified, 0 removed). After the synced spec's trailing blank lines were stripped, `pnpm run check:openspec`, `pnpm run check:docs`, and strict validation of every main spec passed. The worktree was then removed.
- **Archive (task 7.3).** The same archive ran here with normal spec sync. The archive move and the main-spec change are committed together.
