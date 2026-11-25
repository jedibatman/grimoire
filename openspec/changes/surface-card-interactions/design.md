## Context

`src/backend/Grimoire.GameRules` is a pure, deterministic Commander rules library (archived change `port-mtg-rules-kernel`, engine version `rules-engine-1`). It has about 113 hand-authored cards plus four narrow pattern families, 27 sealed effect records, four sealed ability records, immutable hashed state, seeded shuffles, and replay. No server feature runs games with it yet: `Decks` uses it for Commander validation, and `migrate-commander-playtesting` (plan approved, apply not started) will run sessions on its public surface.

The owner wants the engine to surface the interactions cards produce, as the basis for a later model of per-card interaction vectors and pairwise interaction densities. Read against that goal, the library today has these gaps (file references are to `Engine/` unless noted):

- **Event types are free strings.** `GameState.AppendEvent(string type, ...)` is called from 47 sites in 15 files, with 33 distinct literals and 4 private constants: 37 event types and no published set. Loss types such as `player_lost` are not event types; `LosePlayer` writes them into the details of a `state_based_action_applied` event.
- **Some state changes emit no event.** `MoveFromBattlefield` (destroy, exile), `ApplyDestroyAllCreatures`, `ApplyCounterSpell`, the sacrifice and discard costs, the land play, casting, and resolution all move objects without a zone-change event. Three paths lower a life total with no life event: `ApplyDamage` against a player, `DamagePlayer` in combat, and the mana-ability damage in `GameState.Mana.cs`. `ApplyDynamicDamage` records only a count.
- **Cause is uneven.** `Applied` and `Deferred` (`GameState.Resolution.cs`) record the stack item and source object. State-based deaths record the action but not what dealt the damage.
- **Nothing declares interaction meaning.** `CapabilityClassifier` has category strings, but it is keyword matching on Oracle text, and the spec makes it diagnostic and unrelated to execution.

Constraints that shape the design:

- The library has two kinds of closed vocabulary. Codes that travel as strings (`RulesErrorCodes`, `DeferredEffectReasons`, and three more) are static classes of constants with an `All` set, checked by `tests/Grimoire.GameRules.Tests/CodeSets/**`. One of those checks, `TheLibrarySpellsEachCodeOnlyInItsOwnSetFile`, fails on any library string literal equal to any catalog code unless it is listed in `CoincidentLiterals`. State vocabularies (`Zone`, `GameStatus`, `StackItemType`, and others in `StateEnums.cs`) are C# enums written to the canonical form through `CanonicalNames.Of`.
- `PublicSurface.txt` pins every public member. Purity rules ban clocks, randomness, I/O, hash-ordered collections, and unstable sorts.
- The spec requires an engine version change for any rules-behavior or state-model change, including an added record field, and forbids pinned vectors that depend on rules behavior. One pinned vector does today: `Canonical/SeededRankAndChainTests.ChainsThreeEventsOverRawDigests` builds three events through `AppendEvent` and pins their hashes.
- Stack item identifiers embed the event count at creation, and the search shuffle scope embeds the stack item identifier, so adding events changes both.
- Non-omniscient projections carry an event count but no events.

## Goals / Non-Goals

**Goals:**

- Every event type comes from one closed, tested set.
- Every card-object move into or out of a public zone, every instance of damage, and every life change has its own event.
- Every event names its cause, and state-based deaths and losses name the origin of the condition they apply.
- Every executable ability and effect has a declared interaction signature, and every card in a bundle has a deterministic interaction profile.
- The work is additive for callers: no existing public member changes type or is removed.

**Non-Goals:**

- New card support, new effect kinds, new keywords, or any change to what a card does. The capability schema version and every provider stay as they are.
- A general trigger system, layers, replacement effects, tokens, counters, recursion, or protection keywords. Those are later changes; this one makes them measurable when they arrive.
- What an ability listens for, and pairwise edges between cards. Today only a card's own enters trigger responds to an event; cost reduction and static untap are continuous effects, not listeners. A listens-for declaration designed on that would link unrelated cards. Both belong with the trigger system.
- Interaction weights, densities, simulation, a decision policy, or any consumer of the events. The measurement harness is a later change and will propose its own boundary for referencing the library.
- A version for signatures or profiles. Nothing stores them.
- A format other than Commander, and any server, frontend, persistence, OpenAPI, or stack change.

## Decisions

### Decision 1: Event Types Are A Closed String Code Set

Add `Engine/GameEventTypes.cs`: a public static class of `const string` members with an `All` sorted set, in the shape of `DeferredEffectReasons`, holding the 37 existing types plus `object_zone_changed` and `damage_dealt`. `GameEvent.Type` stays `string`. `GameEventTypes` joins `CodeSetCatalog` as the sixth set, and `AppendEvent` becomes a sink in `CodeSinks`, so the existing "code sinks never take a string literal" test covers every call site. The sink matcher skips the method's own declaration.

Two existing closure tests shape slice A. `EveryCodeIsAssertedByATest` requires every constant of a set to be named by its constant in a test file, and string literals do not count. Tests name event types only as literals today, and seven types appear in no test at all (`mana_ability_activated`, `mulligan_declared`, `opening_hand_bottomed`, `combat_begun`, `attackers_declared`, `blockers_declared`, `combat_damage_assigned`). Slice A therefore converts the tests' event-type literals to constants and adds a behavior assertion for each of the seven. `Engine/Foundation/FoundationRecordTests` lists the code sets and the canonical enums by hand; each slice that adds a set or an enum extends those lists.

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
    EventCause? Origin         // lethal-damage deaths and zero-life losses only
```

`GameEvent` gains `public EventCause Cause { get; internal init; }`, written into the canonical encoding after `details`. `AppendEvent` gains a required `EventCause cause` parameter, so a call site cannot forget it.

`EventCauseKind` has eight members:

| Kind | Used For | Carries |
| --- | --- | --- |
| `Setup` | game creation, mulligans, keeping and bottoming hands | controller when a player acts |
| `PlayerAction` | the direct result of an applied legal action: playing a land, casting, activating, declaring attackers or blockers, passing priority | controller; source object and card when the action has one |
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
- **Three choices that tests would accept either way, fixed here because they are hashed:** `commander_cast_recorded` is a player action naming the commander; `combat_begun` is a turn rule, whether an action or a step advance reached it; and the blocked-pair `combat_damage_dealt` summary is a combat cause naming the attacker.
- **Two effect records share an effect kind name.** `EffectName` returns `continuous_modifier` for both modifier effects. Neither emits an event, so the cause's effect kind stays unambiguous for every event that carries one.

Internal factory helpers keep call sites to one line: `EventCause.Setup(playerId?)`, `PlayerAction(playerId, GameObject? source)`, `Cost(GameObject source, string? effect)`, `ForManaAbility(GameObject source, long abilityIndex, string? effect)`, `ForStackItem(StackItem item, string? effect)`, `Combat(GameObject? source)`, `TurnRule(GameObject? source, string? effect)`, and `StateBased(EventCause? origin)`, which drops the origin's own origin.

The cause has to reach the helpers that change state. `Applied`, `Deferred`, `DrawForEffect`, `GainLife`, `MoveFromBattlefield`, `DamageObject`, and the player-damage paths each gain a cause or effect-name parameter, which touches about 25 call sites beyond the 47 `AppendEvent` sites.

*Alternative: put the cause in the free-form `Details` map.* Rejected. It is untyped, so "every event has a cause" could only be checked by key convention.

*Alternative: a causal graph by event index.* Rejected for now. The engine applies several changes in one transition and appends events afterwards, so indices are not available where state changes are made.

### Decision 4: Origins Are Recorded In State

Add `GameObject.DamageCause` (`EventCause?`) and `PlayerState.LifeLossCause` (`EventCause?`), both in the canonical encoding.

- `DamageObject` takes a cause and sets `DamageCause` when the amount is greater than zero. `ClearMarkedDamage` in `BeginNextTurn` (`GameState.Priority.cs`), which resets `Damage`, also clears it. `MoveToZone` clears it; `DestroyLethalCreatures` reads it before the move.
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

**Zone changes.** A private `RecordZoneChange(GameObject before, Zone to, ZoneChangeReason reason, EventCause cause)` appends `object_zone_changed` with the object, its owner as the event's player, the destination zone, and details `from_zone`, `to_zone`, `card_id`, `owner_id`, `controller_id` (before the move), and `reason`. `ZoneChangeReason` has 12 members:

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

A consumer reads "dies" as battlefield to graveyard; there is no separate event for it. Three things emit no `object_zone_changed`, as the spec states: library-and-hand moves, placement at game creation (`GameState.Create.cs`), and objects leaving the game because their owner lost. The third covers `LosePlayer` removing a loser's objects and a spell that leaves the stack with no owner to receive it (`GameState.Resolution.cs`); neither has a destination zone. Stack items that are not cards (triggers, whose `Card` is the battlefield source, and activated abilities) are not card objects.

**Damage.** `DamageObject` and the three player-damage paths append `damage_dealt` when the amount is greater than zero, with the damaged object or player and details `amount`, `target_type`, `combat`, and for an object its `card_id` and `controller_id`. `ApplyDynamicDamage` therefore emits one per creature.

**Life.** One private `ChangeLife(string playerId, long delta, EventCause cause)` replaces the scattered life writes for losses and gains, emits `life_lost` or `life_gained` when the delta is not zero, and sets `LifeLossCause`. One private `PayLife` replaces the three payment writes and keeps `life_paid`.

**Order.** Within one effect: per-object events first, consecutively, in the order the engine already moves or damages the objects (which is deterministic), then the effect's existing `capability_effect_applied` summary. Existing summary events and their details are unchanged.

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

Add `Capabilities/CardInteractionProfile.cs` and `InteractionProfiles.Build(CapabilityBundle)`, returning profiles in ordinal card-identifier order. A profile holds `OracleCardId`, `SupportStatus`, `Entries` (category, subject, count; ordered by category name then subject name), and `Emits`. Counts come from the signatures of the card's abilities and of its top-level effects; an effect inside an ability is counted once, through the ability. It is a plain record with value equality; it has no canonical encoding or hash, because nothing consumes one yet.

The one profile-level rule is `Ramp`: a supported card whose `CardTypes` is not empty and does not contain `Land`, and that has a `ManaAbility` or a `SearchLibraryToBattlefieldEffect`, gets one `Ramp`, `Controller` entry. A fetch land therefore has `LandSearch` and no `Ramp`, and a card with unknown types gets no `Ramp`. An unsupported card gets a profile with no entries.

Profiles are not stored in the bundle and do not enter its digest.

### Decision 8: Versioning

`RulesContract.EngineVersion` becomes `rules-engine-2`, once, in the first commit that changes a hash (slice B). Slice C changes events again under the same value, so slices B and C reach `main` together: the branch merges only after slice E. The versioning requirement is about what a published engine version means, and `rules-engine-2` is first published when this change archives; no replay is stored anywhere, and no consumer runs games before then. `HashFormat`, `ShuffleAlgorithm`, and `CapabilitySchemaVersion` do not change.

Replays recorded under `rules-engine-1` return the snapshot-mismatch outcome, as the existing "A replay was recorded under another engine version" scenario requires. Stack item identifiers and search shuffle scopes shift because they embed the event count; that is part of the same behavior change and needs no separate handling.

Signatures and profiles have no version. They are computed from the bundle on demand, nothing stores them, and binding them to the engine version would invalidate replays whenever a category is renamed. The harness change decides how to version anything it stores.

**The pinned event-chain vector.** `ChainsThreeEventsOverRawDigests` pins three event hashes built through `AppendEvent`, so it depends on the event record's shape, which the spec forbids a pinned value to do. Slice A rewrites it to pin what its name says: `CanonicalHash.ExtendChain` over three fixed raw digests, with no `GameEvent` involved. After that, no pinned vector changes in this change, and one that does signals a mistake in the canonical encoding rules. `Snapshots/SnapshotContractTests` and `Engine/Foundation/FoundationRecordTests` assert the engine version string and are updated in slice B. `SnapshotContractTests` also proves the digest depends on the version by swapping `-1` for `-2`, which the bump would turn into a no-op; slice B changes that swap to a value that differs from the new version.

### Decision 9: Sequencing With Other Changes

*Refreshed 2026-11-25:* `migrate-decks-and-import`, `migrate-analytics`, `migrate-commander-playtesting`, and `modernize-grimoire-platform` are archived, and `close-commander-playtest-gaps` started. The bullets below keep the original reasoning, with the outcome added.

- **`migrate-decks-and-import`:** references the library for Commander validation only and runs no game. Unaffected.
- **`migrate-analytics`:** does not reference the library. Unaffected.
- **`migrate-commander-playtesting`:** its proposal states the rules library is unchanged by that change, and its design routes library changes to "a later change that bumps `EngineVersion`". This is that change. It derives fingerprints from the bundle digest, so it picks up `rules-engine-2` without edits, and it maps its wire types explicitly from the `p1` projection rather than serializing library records. Neither change edits the other's files. Whichever lands second reruns its own seeded walks, its redaction and wire-redaction checks (the two new state fields appear on projected objects and players), and its resource suite, and rebases `PublicSurface.txt` if both touched it. Default: this change does not wait for playtesting. **Outcome:** playtesting landed first (archived 2026-11-25), so this change is second and owns the reruns (task 6.4).
- **`modernize-grimoire-platform`:** this change was never a child. The umbrella archived on 2026-11-25 before this change was applied, so task 1.4, which asked to be recorded in its cross-change notes, is retired.
- **`close-commander-playtest-gaps`** (in progress, 2026-11-25): adds rules-library behavior, the owner's choice to return a commander to the command zone and deterministic AI attack and block decisions, which add `AppendEvent` call sites and may touch `PublicSurface.txt` and the seeded walks. Neither change edits the other's files. Whichever lands second recounts the event inventory (37 types and 47 call sites when this change was drafted), gives every new call site a cause and the complete zone-change, damage, and life events, gives new abilities and effects interaction signatures, rebases `PublicSurface.txt`, and reruns the seeded walks.
- **Shared files:** `docs/architecture.md` may also be edited by other changes; slice E edits only the rules-library paragraph and rebases first. No other shared file is edited. `scripts/naming/terms.json` already lists `src/backend/Grimoire.GameRules*/**` and `tests/Grimoire.GameRules*/**` under `rulesPaths`.

The plan was drafted on branch `plan/surface-card-interactions` in its own worktree and merged to `main` on 2026-11-25.

### Decision 10: Slices

One contributor works at a time and the orchestrator commits. Every slice writes only under `src/backend/Grimoire.GameRules/**` and `tests/Grimoire.GameRules.Tests/**`; slice E also writes `docs/architecture.md`. The archive writes `openspec/specs/mtg-rules-capabilities/spec.md` by normal sync. Each slice compiles, passes the library's tests, and gets an independent implementation review before its commit.

| Slice | Content | Hashes |
| --- | --- | --- |
| A | Rewrite the event-chain vector over raw digests. `GameEventTypes` with the 37 existing types, call sites use constants, sixth code set, `AppendEvent` sink. | unchanged |
| B | `EventCauseKind`, `EventCause`, the `AppendEvent` cause parameter, recorded origins, `rules-engine-2`. | change |
| C | `ZoneChangeReason`, `RecordZoneChange`, `damage_dealt`, `ChangeLife`, `PayLife`, the state-difference helper. | change |
| D | `InteractionCategory`, `InteractionSubject`, signatures, profiles, totality and emits properties. | unchanged |
| E | Performance run, documentation, requirement-to-test mapping, broad review. | unchanged |

Slice A is proven behavior-neutral by review evidence, not by a test: the reviewer runs the determinism walks' seeds at the parent commit and on the slice's working tree and records in Implementation Evidence that every seed's final `EventChain` is equal. A test cannot read the parent commit, and a stored chain would be a pinned rules-dependent value.

### Decision 11: Validation

| Requirement | Proof |
| --- | --- |
| Closed Game Event Type Catalog | closure and reachability tests over the sixth code set; the `AppendEvent` sink test with a probe; a walk property that every event type is in `All` |
| Complete Zone-Change, Damage, And Life Events | one behavior test per scenario and per reason in Decision 5, each ending with the state-difference helper; the helper after every walk step; enum reachability for `ZoneChangeReason` |
| Event Cause Attribution | one behavior test per scenario; the walk property (published kind; the fields each kind must carry; no nested origin); enum reachability for `EventCauseKind` |
| Declared Interaction Signatures | a reflection test over every sealed subtype of `CapabilityEffect` and `CapabilityAbility`; table tests for every row of Decision 6; the emits walk property and the per-row emits reachability test; enum reachability for categories and subjects |
| Diagnostic Card Interaction Profiles | curated-card tests per provider family, a basic land, a fetch land, and an unsupported card; equality and order on a second build with an unchanged digest; unchanged legal actions and state hash |
| Existing requirements | the full library suite; the redaction properties over the new fields; pinned vectors unchanged after slice A; the performance run within budget |

Each new source check (the `AppendEvent` sink) gets a probe in the style of `TheSourceChecksSeeConstantsAliasesStaticImportsLiteralsAndSinks`, so the check is shown to fire.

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

## Migration Plan

No data or deployment step: nothing persists games, and no server feature reads events. Rollback is reverting the slice commits; slice A can stay because it changes no behavior.

## Later Changes

Recorded so the boundary of this change is clear; none is a requirement here.

1. A general trigger system (abilities that listen for other objects' events), with listens-for declarations and pairwise candidate edges.
2. Coverage by leverage: mechanics chosen from the coverage grouping by how many Commander-legal cards they unlock, each new effect arriving with its signature.
3. A measurement harness: with-and-without scenarios over seeded games that turn caused events into interaction densities and weights, with its own consumer boundary, decision policy, and versioning of what it stores.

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

**Closeout.** The round-3 reviewer stated that it had no further material feedback once the one finding was fixed. The fix is the edits listed above; the author checked them and reran strict validation and the governance, naming, and documentation checks. No reviewer has reread the text after that last edit.

## Implementation Evidence

Empty until apply. Each slice's independent review, the slice A chain-equality check, the performance results, and the requirement-to-test map are recorded here.
