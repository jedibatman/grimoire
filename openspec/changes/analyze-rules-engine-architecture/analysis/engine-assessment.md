# Engine Assessment

TL;DR: at the pin, the rules library is a clean, pure, deterministic kernel that is shaped for the 113 cards it was built around, not for growth. Five things will set the pace as coverage grows. First, every effect kind is spread across twelve per-kind type checks in eight files, so each new mechanic costs the same scattered edits. Second, every supported card is a hand-written entry keyed by exact name and exact Oracle text, so authoring cost grows one-for-one with cards. Third, there is no layer system. Fourth, the only triggers are a permanent's own entry. Fifth, there is no replacement or prevention pipeline. Object identity, targeting, the turn structure, and pending choices are each one framework short of what most Commander staples need. Performance is fine for today's cards. The decision step costs roughly 220 to 260 times a raw transition, though, and both the per-step full-state hash and the quadratic modifier scans grow with board size and with the size of card definitions. The draft taxonomy (`openspec/changes/analyze-rules-engine-architecture/analysis/capability-taxonomy.json`) has 89 capabilities: 15 frameworks and 74 mechanics, 19 of them present today.

## Pin And Method

- **Commit read:** `22d9675d` on `plan/analyze-rules-engine-architecture` (the pin in `openspec/changes/analyze-rules-engine-architecture/analysis/inputs.json`; HEAD equals the pin). `close-commander-playtest-gaps` is merged and archived at this commit, so its work (`rules-engine-2`, `CommanderState.ZoneChoices`, `choose_commander_zone`, AI combat) is current state here, not a pending input. `surface-card-interactions` is not merged.
- **Method:** every file under `src/backend/Grimoire.GameRules` was read or searched at the pin with `git grep` and `git ls-files`. The playtester's coupling was checked under `src/backend/Grimoire.Server/Features/Playtesting`. Counts below were recomputed, not copied from the design.
- **Citations:** repository files are code-formatted, repository-relative paths with a line or a member, as design Decision 1 requires. Comprehensive Rules are cited by number only.
- **Each topic section** has three parts: **Today** (current behavior), **Absent**, and **Strains under** (the growth dimensions: card count, mechanic count, interaction count, game length, format count).

## Leads From Design Context

The design's Context lists survey leads. Each is checked here. "Stale" means the lead was true before `close-commander-playtest-gaps` merged and is wrong at the pin.

| Lead | Verdict | Evidence at the pin |
| --- | --- | --- |
| Library is about 11,800 lines | Confirmed | 11,973 lines over 77 `.cs` files (12,002 with the project and analyzer config) |
| Engine version `rules-engine-1` (proposal) | **Wrong (stale)** | `rules-engine-2`, `src/backend/Grimoire.GameRules/Engine/RulesContract.cs:14` |
| One `GameState` partial record over 21 files | **Wrong (stale)** | 22 files; `src/backend/Grimoire.GameRules/Engine/GameState.CommanderZone.cs:10` was added by the commander change |
| One dispatcher with 13 action strings | **Wrong (stale)** | 14: `ActionTypes` at `src/backend/Grimoire.GameRules/Engine/RulesEngine.cs:167` now includes `choose_commander_zone` |
| Canonical SHA-256 state hash and event hash chain | Confirmed | `GameState.StateHash` (`src/backend/Grimoire.GameRules/Engine/GameState.cs:100`), `GameState.AppendEvent` (`src/backend/Grimoire.GameRules/Engine/GameState.cs:116`) |
| 27 sealed effect records and 4 ability records | Confirmed | `src/backend/Grimoire.GameRules/Capabilities/CapabilityEffects.cs` (27), `src/backend/Grimoire.GameRules/Capabilities/CapabilityAbilities.cs` (4) |
| Effects run in the `ApplyStackEffect` switch | Confirmed | `src/backend/Grimoire.GameRules/Engine/GameState.ResolutionEffects.cs:23` |
| A new effect kind also touches the schema validator, naming, target-kind mapping (duplicated), resolution failure, and SBA checks | Confirmed, and understated | Same sites, plus `GameState.Derive`, `GameState.PassChoiceOf`, and `GameState.IsModeledSelfEntersTrigger`. The two target-kind maps also disagree: `GameState.TargetKindOf` (`src/backend/Grimoire.GameRules/Engine/GameState.Targets.cs:113`) maps `AttachmentEffect`, and `GameState.EffectTargetKind` (`src/backend/Grimoire.GameRules/Engine/GameState.Activation.cs:311`) does not |
| About ten parallel per-kind switches (proposal) | Confirmed (12) | Listed under Capability And Support Model |
| 113 exact-name cards in 10 exact-name provider classes plus `InitialCapabilities`, over three files | Confirmed | 85 in `src/backend/Grimoire.GameRules/Capabilities/Providers/SelectedManaSources.cs`, 21 in nine classes in `src/backend/Grimoire.GameRules/Capabilities/Providers/SpellProviders.cs`, 7 in `InitialCapabilities` (`src/backend/Grimoire.GameRules/Capabilities/Providers/CapabilityRegistry.cs:69`) |
| Four pattern providers | Confirmed | `SimpleAuras`, `EnterDrawTriggers`, `OrdinaryPermanents`, `CombatKeywords` in `src/backend/Grimoire.GameRules/Capabilities/Providers/PatternProviders.cs:44`, `:128`, `:185`, `:215` |
| Binary support status, closed code sets enforced by tests | Confirmed | `SupportStatus` (`src/backend/Grimoire.GameRules/Capabilities/CardCapability.cs:8`); five code sets in `tests/Grimoire.GameRules.Tests/CodeSets/CodeSetCatalog.cs:28` to `:38` |
| No layers or timestamps; power and toughness summed ad hoc | Confirmed | `GameState.ModifiersOf` and `CurrentPower` (`src/backend/Grimoire.GameRules/Engine/GameState.Modifiers.cs:21`, `:64`) |
| No replacement or prevention; commander zone replacement defers with `commander_replacement_required` | Confirmed, but misnamed | Destroy, exile, counter, and sweeper effects on a commander still defer (`GameState.CommanderReplacement`, `src/backend/Grimoire.GameRules/Engine/GameState.Resolution.cs:259`; `src/backend/Grimoire.GameRules/Engine/GameState.ResolutionEffects.cs:269` and `:319`). All four put the commander into a graveyard or exile, which rule 903.9a covers as a state-based choice, not a replacement. Rule 903.9b, the replacement, covers only hand and library. A commander that dies to lethal damage already gets the 903.9a choice; the four deferrals need that path widened, not a replacement pipeline |
| Triggers only for a permanent's own entry | Confirmed | `GameState.IsModeledSelfEntersTrigger` (`src/backend/Grimoire.GameRules/Engine/GameState.Triggers.cs:30`) |
| Tokens, counters, multi-target, multiple blockers, first strike, trample, and the cleanup step absent | Confirmed | Single target: `GameState.SelectedTarget` (`src/backend/Grimoire.GameRules/Engine/GameState.Targets.cs:64`). Multiple blockers rejected: `src/backend/Grimoire.GameRules/Engine/GameState.Combat.cs:115`. `TurnStep.Cleanup` is never referenced outside `src/backend/Grimoire.GameRules/Engine/StateEnums.cs` |
| Flat boolean characteristics on `GameObject` | Confirmed, with a correction | They live on `ObjectCharacteristics` (`src/backend/Grimoire.GameRules/Engine/GameObject.cs:61`), which mixes booleans (`IsLand`, `IsCreature`, `IsAttachment`, `EntersTapped`, `IsIndestructible`) with free string lists |
| Keyword lists repeated in four files | Confirmed (five with the server) | The modeled set is listed in `src/backend/Grimoire.GameRules/Capabilities/CapabilitySchema.cs:28`, `src/backend/Grimoire.GameRules/Engine/GameState.Modifiers.cs:17`, and `src/backend/Grimoire.GameRules/Capabilities/Providers/PatternProviders.cs:243`. It is checked by literal in `src/backend/Grimoire.GameRules/Engine/GameState.Combat.cs:71` and `:272`, and in `src/backend/Grimoire.Server/Features/Playtesting/Internal/Game/OpponentPolicy.cs:275` |
| Two card names hard-coded in `src/backend/Grimoire.GameRules/Engine/GameState.Resolution.cs` | Confirmed, incomplete | `src/backend/Grimoire.GameRules/Engine/GameState.Resolution.cs:309` (Sol Ring, Arcane Signet). `src/backend/Grimoire.GameRules/Engine/GameState.Create.cs:18` also hard-codes the twelve basic land names |
| The event list grows inside state | Confirmed | `GameState.Events` (`src/backend/Grimoire.GameRules/Engine/GameState.cs:94`). The hash covers only the count and the chain (`src/backend/Grimoire.GameRules/Engine/GameState.cs:143`) |
| `Format` is a small record only Commander uses; Commander logic is spread | Confirmed | `Format` (`src/backend/Grimoire.GameRules/Engine/Format.cs:6`); `PlayerCount` and `DeckSize` are never read. "Commander" appears in 25 of the 46 `src/backend/Grimoire.GameRules/Engine/` files |
| Three performance budgets (25 ms, 5 ms, 2 s) | Confirmed | `tests/Grimoire.GameRules.Tests/Performance/PerformanceBudgetTests.cs:17` to `:19`; the replay budget is asserted on the slowest repetition |
| `close-commander-playtest-gaps` in progress with uncommitted engine edits | **Wrong (stale)** | Merged and archived at the pin (`openspec/changes/analyze-rules-engine-architecture/analysis/README.md`) |
| 37 event types (from `surface-card-interactions`) | Confirmed | 37 distinct type arguments over 47 `AppendEvent` call sites, including `commander_zone_chosen` |
| 24 pinned seeded walks | Confirmed | `tests/Fixtures/playtest/walks/walks.json` has 24 entries |
| Starting list: "library search to battlefield or hand" is present | **Wrong** | Only `SearchLibraryToBattlefieldEffect` exists (`src/backend/Grimoire.GameRules/Capabilities/CapabilityEffects.cs:99`); no effect puts a library card into hand |

## State Model

**Today.**

- One immutable `GameState` record (`src/backend/Grimoire.GameRules/Engine/GameState.cs:13`) holds format, seats, seed, status, turn, players, priority, stack, mana pools, land plays, setup, combat, commander bookkeeping, the event list, and the event chain.
- Every transition is a `with` copy. Lookups such as `GameState.FindBattlefieldObject` (`src/backend/Grimoire.GameRules/Engine/GameState.Objects.cs:84`) scan every player's battlefield.
- `GameState.UpdateBattlefieldObject` (`src/backend/Grimoire.GameRules/Engine/GameState.Objects.cs:88`) rebuilds one player's battlefield array for every single-object change.
- Each `GameObject` (`src/backend/Grimoire.GameRules/Engine/GameObject.cs:11`) carries its identity, controller, zone, tapped and damage state, and an `ObjectCharacteristics` (`src/backend/Grimoire.GameRules/Engine/GameObject.cs:61`). That record merges seat-supplied facts with the full `CardCapability` record, which is embedded in every object (`GameState.Merge` and `GameState.Derive`, `src/backend/Grimoire.GameRules/Engine/GameState.Create.cs:212`, `:260`).
- Commander, combat, setup, and turn bookkeeping are separate records: `TurnState`, `SetupState`, `CombatState`, and `CommanderState` (`src/backend/Grimoire.GameRules/Engine/Bookkeeping.cs:7`, `:39`, `:84`, `:116`).
- `SetupState.MultiplayerFirstDrawSkipped` (`src/backend/Grimoire.GameRules/Engine/Bookkeeping.cs:51`) is written into the hash but never set.

**Absent.**

- No computed-characteristics layer. Stored characteristics are printed values plus one ad hoc modifier query.
- No object timestamps.
- No index from object identifier to location.
- No place for continuous effects that are not attachments.
- No per-player designations, such as monarch, beyond commander damage, tax, and casts.

**Strains under.** Interaction count and mechanic count: every new characteristic becomes another field on `ObjectCharacteristics` and another branch in `Derive` and `Merge`. Mechanic count and board size (board size is an added dimension; see Strain Ranking): full capability records, which grow as mechanics are added, are copied into every object and hashed with it.

## Stack And Priority

**Today.**

- The stack is an `ImmutableArray<StackItem>` with the top first (`src/backend/Grimoire.GameRules/Engine/GameState.cs:79`). Its items are spells, activated abilities, and triggered abilities (`src/backend/Grimoire.GameRules/Engine/StackItem.cs:8`, `StackItemType` in `src/backend/Grimoire.GameRules/Engine/StateEnums.cs:74`).
- Priority passes in APNAP order (`GameState.ApnapOrder`, `src/backend/Grimoire.GameRules/Engine/GameState.Priority.cs:78`; `GameState.RecordPass`, `:129`). A full round resolves the top item or advances the step (`GameState.ResolvePriorityRound`, `src/backend/Grimoire.GameRules/Engine/GameState.Stack.cs:12`).
- Resolution rechecks targets first. If any targeted effect fails, the item applies none of its effects and records one deferral (`GameState.ApplyStackItemEffects` and `TargetResolutionFailure`, `src/backend/Grimoire.GameRules/Engine/GameState.Resolution.cs:196`, `:214`).
- State-based actions run after every applied action, and only when one would apply (`GameState.CheckStateBasedActionsBeforePriority`, `src/backend/Grimoire.GameRules/Engine/GameState.StateBasedActions.cs:40`). They also run during resolution for effects that can kill (`GameState.RequiresStateBasedActions`, `src/backend/Grimoire.GameRules/Engine/GameState.Resolution.cs:323`).
- Stack item identifiers embed the event count (`src/backend/Grimoire.GameRules/Engine/GameState.Casting.cs:57`, `src/backend/Grimoire.GameRules/Engine/GameState.Activation.cs:76`, `src/backend/Grimoire.GameRules/Engine/GameState.Triggers.cs:47`).
- There is no automation between choices: `RulesEngine.AdvanceUntilChoice` returns the game unchanged (`src/backend/Grimoire.GameRules/Engine/RulesEngine.cs:96`).

**Absent.**

- Partial fizzle. Rule 608.2b lets an item with several targets resolve against the legal ones; the engine treats any failure as all-or-nothing.
- Split second and other casting locks.
- Holding priority as an explicit choice. A player who acts keeps priority implicitly.
- Copies of stack items.

**Strains under.** Mechanic count: modal spells, multi-target, and copies all need the payload to grow past one `Targets` list and one `Effects` list (`StackPayload`, `src/backend/Grimoire.GameRules/Engine/StackItem.cs:41`). Game length: identifiers derived from `Events.Count` change whenever an event is added anywhere, which couples identifiers to every event-model change.

## Turn Structure

**Today.**

- `TurnStep` lists twelve steps (`src/backend/Grimoire.GameRules/Engine/StateEnums.cs:34`), but `GameState.NextEmptyStackTurnStep` (`src/backend/Grimoire.GameRules/Engine/GameState.Priority.cs:170`) visits only upkeep, draw, precombat main, beginning of combat, postcombat main, and end step.
- Untap happens inside `GameState.BeginNextTurn` with no step (`src/backend/Grimoire.GameRules/Engine/GameState.Priority.cs:189`).
- `Untap`, `DeclareAttackers`, `DeclareBlockers`, `CombatDamage`, `EndOfCombat`, and `Cleanup` have no reference outside the enum.
- Marked damage clears at the start of the next turn (`src/backend/Grimoire.GameRules/Engine/GameState.Priority.cs:192`, `GameState.ClearMarkedDamage`, `:214`), not in cleanup.
- The draw-step draw is an explicit player action (`GameState.Draw`, `src/backend/Grimoire.GameRules/Engine/GameState.Priority.cs:14`).
- Mana pools empty at every step change (`GameState.WithTurnStep`, `src/backend/Grimoire.GameRules/Engine/GameState.Priority.cs:265`).
- Setup runs mulligans with one free mulligan (`FreeMulligans`, `src/backend/Grimoire.GameRules/Engine/GameState.Setup.cs:10`) and a seven-card hand (`OpeningHandSize`, `src/backend/Grimoire.GameRules/Engine/GameState.Create.cs:16`).

**Absent.**

- Cleanup (rule 514): hand-size discard and end-of-turn expiry. `NoMaximumHandSizeEffect` is inert metadata (`src/backend/Grimoire.GameRules/Capabilities/CapabilityEffects.cs:79`).
- Priority inside the combat steps.
- End of combat.
- Extra turns, phases, or skipped steps.
- Phase and step triggers.

**Strains under.** Mechanic count: first strike, double strike, every "until end of turn" effect, upkeep and end-step triggers, and extra combats all need real steps. Every one of them is blocked today, not just costly.

## Continuous Effects And Layers

**Today.**

- The only continuous effects are static power, toughness, and keyword modifiers on attachments, applied to the attached host (`GameState.ModifiersOf`, `src/backend/Grimoire.GameRules/Engine/GameState.Modifiers.cs:21`).
- Current power is printed power plus the sum of deltas (`src/backend/Grimoire.GameRules/Engine/GameState.Modifiers.cs:64`). Current keywords are printed keywords plus granted ones (`src/backend/Grimoire.GameRules/Engine/GameState.Modifiers.cs:70`).
- The schema allows only `static` duration and `attached_host` application (`CapabilitySchema.ModifierError`, `src/backend/Grimoire.GameRules/Capabilities/CapabilitySchema.cs:179`).
- Indestructible, enters-tapped, cost reduction, and static untap are flags or ad hoc queries read where they matter: `GameState.IsIndestructible` (`src/backend/Grimoire.GameRules/Engine/GameState.StateBasedActions.cs:195`), `GameState.ApplyCostReductions` (`src/backend/Grimoire.GameRules/Engine/GameState.Costs.cs:148`), `GameState.ControlsStaticArtifactUntap` (`src/backend/Grimoire.GameRules/Engine/GameState.Priority.cs:241`).

**Absent.**

- Layers per rule 613.
- Timestamps (613.7) and dependencies (613.8).
- Durations other than static.
- Effects from any non-attachment source: anthems, lords, type-changing, control change, copy, and ability removal.
- Characteristic-defining abilities.
- A cache of computed characteristics.

**Strains under.**

- Mechanic count: about a dozen taxonomy mechanics need a layer system as a prerequisite.
- Interaction count: two continuous effects on one object have no defined order.
- Board size (an added dimension; see Strain Ranking): `ModifiersOf` scans the whole battlefield for each object it is asked about, so a full board view or state-based check is quadratic in permanents (see Performance).

## Replacement And Prevention

**Today.**

- There is no pipeline. Events happen directly inside each transition.
- The only replacement-shaped behaviors are hard-coded. Enters-tapped conditions are applied at entry (`GameState.ApplyEntersTapped`, `src/backend/Grimoire.GameRules/Engine/GameState.Lands.cs:82`). Indestructible is checked by destroy and lethal-damage code (`src/backend/Grimoire.GameRules/Engine/GameState.ResolutionEffects.cs:199`, `src/backend/Grimoire.GameRules/Engine/GameState.StateBasedActions.cs:192`).
- Destroy, exile, counter, and sweeper effects that would move a commander record `commander_replacement_required` and do nothing (`DeferredEffectReasons.CommanderReplacementRequired`, `src/backend/Grimoire.GameRules/Engine/DeferredEffectReasons.cs`; `src/backend/Grimoire.GameRules/Engine/GameState.Resolution.cs:259`; `src/backend/Grimoire.GameRules/Engine/GameState.ResolutionEffects.cs:269`, `:319`).
- Those four deferrals are misnamed. Each puts the commander into a graveyard or exile, and rule 903.9a handles that as a state-based choice, not a replacement. The engine already makes that choice for a commander that dies to lethal damage (`src/backend/Grimoire.GameRules/Engine/GameState.StateBasedActions.cs:150`), so the deferrals need that path widened to every cause. The doc comment on `GameState.CommanderReplacement` (`src/backend/Grimoire.GameRules/Engine/GameState.Resolution.cs:255`) and the comment in the counter path (`src/backend/Grimoire.GameRules/Engine/GameState.ResolutionEffects.cs:317`) repeat the misreading.
- Rule 903.9b, the real replacement, covers only a commander going to its owner's hand or library. No effect at the pin does either, so it has no deferral yet.

**Absent.**

- Rules 614 to 616 in general: "instead" and "skip" effects, prevention shields, damage redirection, and self-replacement.
- The affected player's choice of order among several replacements.
- Regeneration. The sweeper's `Regeneration` field is metadata only (`src/backend/Grimoire.GameRules/Capabilities/CapabilityEffects.cs:224`).

**Strains under.**

- Interaction count, which is the dimension it most affects. Replacement effects are where two cards' texts meet in one event.
- Format count: Commander's hand-or-library rule (903.9b) is a replacement.
- This blocks capabilities rather than raising their cost: protection's damage prevention, bouncing or tucking a commander, mana doubling, and token doubling. Commander-safe destroy, exile, and counter effects are not blocked by it; they need the 903.9a choice widened.

## Triggered Abilities

**Today.**

- `TriggeredAbility` has free-string `Event` and `Source` fields (`src/backend/Grimoire.GameRules/Capabilities/CapabilityAbilities.cs:62`).
- The schema accepts only `enters_battlefield` from `self` with three effect shapes (`CapabilitySchema.TriggeredAbilityError`, `src/backend/Grimoire.GameRules/Capabilities/CapabilitySchema.cs:115`).
- Detection is not event-driven. `GameState.PutEntersBattlefieldTriggersOnStack` (`src/backend/Grimoire.GameRules/Engine/GameState.Triggers.cs:18`) is called directly from two entry paths: land play (`src/backend/Grimoire.GameRules/Engine/GameState.Lands.cs:73`) and permanent spell resolution (`src/backend/Grimoire.GameRules/Engine/GameState.Resolution.cs:84`).
- A third entry path, the library search (`GameState.ApplySearchLibrary`, `src/backend/Grimoire.GameRules/Engine/GameState.ResolutionEffects.cs:341`), never checks triggers. No card in the current set lands there with an entry trigger, so the gap is latent.
- The trigger's event name is hard-coded when it goes on the stack (`src/backend/Grimoire.GameRules/Engine/GameState.Triggers.cs:64`, `:73`).
- A target-player trigger chooses its target when its controller passes priority (`PassChoice.TargetPlayer`, `src/backend/Grimoire.GameRules/Engine/GameState.Resolution.cs:137`), not when the trigger goes on the stack.

**Absent.**

- Rule 603 in general: triggers on any event or source.
- Waiting until a player would receive priority, and APNAP ordering of simultaneous triggers with the controller choosing the order.
- Intervening-if conditions.
- Delayed triggers (603.7).
- Leaves-the-battlefield look-back (603.10).
- State triggers.
- Event types are free strings with no cause (`GameEvent.Type`, `src/backend/Grimoire.GameRules/Engine/GameEvent.cs:19`), so there is nothing closed for a trigger to listen to. `surface-card-interactions` fixes this.

**Strains under.**

- Mechanic count and interaction count. Most Commander engines and value cards are triggers.
- Game length: a general system checks every event against every listening ability.
- The current design scales by adding a direct call at each place an event can happen, which is the opposite of a listener model.

## Mana

**Today.**

- `Cost` is fixed WUBRG, colorless, and generic amounts (`src/backend/Grimoire.GameRules/Engine/Mana.cs:8`).
- `ManaPool` adds restricted entries (`src/backend/Grimoire.GameRules/Engine/Mana.cs:40`, `RestrictedMana` at `:75`).
- Mana abilities are separate actions that produce into the pool (`GameState.ActivateManaAbility`, `src/backend/Grimoire.GameRules/Engine/GameState.Mana.cs:16`). They can produce fixed colors, a listed choice, commander identity (`GameState.CommanderColors`, `src/backend/Grimoire.GameRules/Engine/GameState.Mana.cs:105`), or colors an opponent's land could produce (`GameState.OpponentLandColors`, `src/backend/Grimoire.GameRules/Engine/GameState.Mana.cs:175`).
- The only mana-ability side effect is damage to the controller (`GameState.ApplyManaAbilityEffects`, `src/backend/Grimoire.GameRules/Engine/GameState.Mana.cs:298`).
- Payment is automatic, in a fixed order (`ManaPayment`, `src/backend/Grimoire.GameRules/Engine/ManaPayment.cs:13`; `GenericOrder`, `:20`).
- Hybrid costs are not modeled. Filter lands get one ability per hybrid color instead (`SelectedManaSources.Filter`, `src/backend/Grimoire.GameRules/Capabilities/Providers/SelectedManaSources.cs:168`).

**Absent.**

- Hybrid, Phyrexian, and snow symbols.
- X in anything but a spell's draw amount (`GameState.CastInputs`, `src/backend/Grimoire.GameRules/Engine/GameState.Casting.cs:114`).
- A player's choice of which mana pays for what.
- Mana from triggered or static abilities.
- Mana that persists past a step.
- Cost increases.
- Mana doubling, which is a replacement.

**Strains under.** Card count: every mana source is an exact-name entry, and 85 of the 113 are mana sources or lands. Interaction count: automatic payment with restricted and choice mana gives wrong answers once costs and pools get richer.

## Combat

**Today.**

- One combat per turn, begun by the `begin_combat` action or by passing in the beginning-of-combat step (`GameState.BeginCombat`, `src/backend/Grimoire.GameRules/Engine/GameState.Combat.cs:15`; `src/backend/Grimoire.GameRules/Engine/GameState.Priority.cs:177`).
- Attackers attack players only (`GameState.AttackError`, `src/backend/Grimoire.GameRules/Engine/GameState.Combat.cs:206`).
- Each blocker blocks one attacker, and an attacker can have only one blocker (`multiple_blockers_unsupported`, `src/backend/Grimoire.GameRules/Engine/GameState.Combat.cs:115`).
- All combat damage is dealt at once (`GameState.AssignCombatDamage`, `src/backend/Grimoire.GameRules/Engine/GameState.Combat.cs:146`). Commander damage is tracked per designation and the 21-damage loss applies (`src/backend/Grimoire.GameRules/Engine/GameState.Combat.cs:283`, `:305`).
- Modeled keywords: flying, reach, defender, and vigilance (`src/backend/Grimoire.GameRules/Engine/GameState.Combat.cs:71`, `:235`, `:272`).
- No one gets priority between declarations (`CombatDeclarationPending`, `src/backend/Grimoire.GameRules/Engine/GameState.Objects.cs:18`; `src/backend/Grimoire.GameRules/Engine/GameState.Priority.cs:61`).
- AI combat from the commander change lives in the server. It re-derives blocking and lethality rules from the view instead of asking the engine (`OpponentPolicy.CombatCreatures`, `CanBlock`, and `Kills`, `src/backend/Grimoire.Server/Features/Playtesting/Internal/Game/OpponentPolicy.cs:264`, `:282`, `:286`).

**Absent.**

- First strike and double strike.
- Trample, deathtouch, lifelink, and menace.
- Attacking planeswalkers or battles.
- Attack and block requirements and restrictions.
- Combat triggers.
- Damage prevention.
- Extra combats.
- A damage event of its own. Player damage is only a field on `combat_damage_dealt`.

**Strains under.**

- Mechanic count: each keyword touches the engine and the server AI.
- Interaction count: trample with deathtouch, first strike with lifelink, and so on.
- Format count: two-player formats attack one player, so the multiplayer-first design has no conflict there, but planeswalker attacks are needed everywhere.

## Zones

**Today.**

- Each player owns six ordered zones (`PlayerZones`, `src/backend/Grimoire.GameRules/Engine/PlayerState.cs:33`). The stack is on `GameState`.
- An object's identifier is its seat position and **survives zone moves** (`src/backend/Grimoire.GameRules/Engine/GameObject.cs:8`).
- `GameState.MoveToZone` (`src/backend/Grimoire.GameRules/Engine/GameState.Objects.cs:107`) changes only `Zone` and `AttachedToId`. Tapped state, damage, and summoning sickness travel with the object unless a caller resets them: the commander return resets them by hand (`src/backend/Grimoire.GameRules/Engine/GameState.CommanderZone.cs:75`), and the sacrifice and discard cost path resets `Tapped` (`src/backend/Grimoire.GameRules/Engine/GameState.Activation.cs:281`).
- A player who loses has every object they own or control removed from every zone (`GameState.LosePlayer`, `src/backend/Grimoire.GameRules/Engine/GameState.StateBasedActions.cs:95`).
- Viewers see hidden zones as counts (`GameState.PlayerViewOf`, `src/backend/Grimoire.GameRules/Engine/GameState.Views.cs:46`).

**Absent.**

- New-object identity on a zone change (400.7) and look-back.
- Tokens, and their ceasing to exist off the battlefield.
- Face-down objects.
- "Exiled with" links.
- Cards owned by one player on another's battlefield beyond control transfer, which itself does not exist.
- Library positions other than top and bottom.

**Strains under.** Mechanic count: tokens, flicker, recursion, look-back triggers, and "exile until" all depend on identity. Interaction count: state leaking across zones is a latent defect source for every new zone-moving effect.

## Player Choices And Pending Decisions

**Today.**

- Most choices are inputs bound into a legal action when it is taken (`ActionInput`, `src/backend/Grimoire.GameRules/Engine/GameAction.cs:43`): targets, X, the library card, land reveal, and life payment (`src/backend/Grimoire.GameRules/Engine/GameState.Casting.cs:114`; `src/backend/Grimoire.GameRules/Engine/GameState.Activation.cs:128`; `GameState.LandEntryInputs`, `src/backend/Grimoire.GameRules/Engine/GameState.Lands.cs:98`).
- The library card for a search is chosen when the spell is cast and stored in the payload (`StackPayload.SelectedLibraryCardId`, `src/backend/Grimoire.GameRules/Engine/StackItem.cs:55`; `src/backend/Grimoire.GameRules/Engine/GameState.ResolutionEffects.cs:349`). The search itself happens on resolution, so the choice is made earlier than the rules put it.
- Resolution-time choices ride on the controller's priority pass: scry and the target-player trigger (`GameState.BindPriorityPassInputs` and `PassChoiceOf`, `src/backend/Grimoire.GameRules/Engine/GameState.Resolution.cs:92`, `:129`).
- One true pending decision exists. `CommanderState.ZoneChoices` (`src/backend/Grimoire.GameRules/Engine/Bookkeeping.cs:136`) is queued in APNAP order (`GameState.NextCommanderZoneChoice`, `src/backend/Grimoire.GameRules/Engine/GameState.CommanderZone.cs:22`). It is gated in the dispatcher (`src/backend/Grimoire.GameRules/Engine/RulesEngine.cs:54`) and in legal actions (`src/backend/Grimoire.GameRules/Engine/RulesEngine.LegalActions.cs:35`), and answered with `choose_commander_zone`.

**Absent.**

- A general pending-decision queue.
- Choices by players other than the priority player in the middle of resolution, such as each opponent sacrificing or discarding.
- Ordering simultaneous triggers or replacements.
- Modes.
- Choices from hidden information mid-resolution.
- Ordering cards put on the library.

**Strains under.** Mechanic count. Each new choice today means another `PassChoice` case or another gate in two places. The `ZoneChoices` pattern is the right shape but is wired as a Commander special case.

## Capability And Support Model

**Today.**

- A card's behavior is a `CardCapability` (`src/backend/Grimoire.GameRules/Capabilities/CardCapability.cs:18`) of closed ability and effect records, with a binary `SupportStatus` (`src/backend/Grimoire.GameRules/Capabilities/CardCapability.cs:8`).
- Providers run in a fixed order. Two claims make the card unsupported (`CapabilityRegistry.ForSnapshot`, `src/backend/Grimoire.GameRules/Capabilities/Providers/CapabilityRegistry.cs:41`).
- Exact providers match the exact name and the exact printed shape, including the whole Oracle text (`ExactCardProvider.ForSnapshot` and `ProviderSupport.Matches`, `src/backend/Grimoire.GameRules/Capabilities/Providers/ProviderSupport.cs:50`, `:78`).
- Pattern providers match narrow text patterns (`SimpleAuras` through `CombatKeywords`, `src/backend/Grimoire.GameRules/Capabilities/Providers/PatternProviders.cs:44` to `:215`).
- The semantic schema enforces allowed shapes (`CapabilitySchema.Validate`, `src/backend/Grimoire.GameRules/Capabilities/CapabilitySchema.cs:32`).
- The classifier only groups unsupported cards by detected requirement and never proves support (`CapabilityClassifier`, `src/backend/Grimoire.GameRules/Capabilities/CapabilityClassifier.cs:14`).
- Unsupported cards get no castable characteristics (`GameState.Derive`, `src/backend/Grimoire.GameRules/Engine/GameState.Create.cs:267`).
- Support has two levels. The schema can accept a shape that the engine then defers at runtime (`GameState.ApplyStackEffect` default arm, `src/backend/Grimoire.GameRules/Engine/GameState.ResolutionEffects.cs:41`).

The twelve per-kind type checks over the effect and ability hierarchy at the pin, in eight files. Most are switches. `RequiresStateBasedActions` and `IsEntersTappedCondition` are `is` patterns, `Derive` filters with `OfType`, and `PassChoiceOf` is an if-chain.

1. `GameState.ApplyStackEffect` (`src/backend/Grimoire.GameRules/Engine/GameState.ResolutionEffects.cs:23`)
2. `GameState.EffectName` (`src/backend/Grimoire.GameRules/Engine/GameState.Resolution.cs:159`). It throws on an unnamed kind.
3. `GameState.TargetResolutionFailure` (`src/backend/Grimoire.GameRules/Engine/GameState.Resolution.cs:214`)
4. `GameState.RequiresStateBasedActions` (`src/backend/Grimoire.GameRules/Engine/GameState.Resolution.cs:323`)
5. `GameState.PassChoiceOf`, an if-chain over the top item's effect kinds (`src/backend/Grimoire.GameRules/Engine/GameState.Resolution.cs:129`)
6. `GameState.TargetKindOf` (`src/backend/Grimoire.GameRules/Engine/GameState.Targets.cs:113`)
7. `GameState.EffectTargetKind` (`src/backend/Grimoire.GameRules/Engine/GameState.Activation.cs:311`)
8. `GameState.IsModeledSelfEntersTrigger` (`src/backend/Grimoire.GameRules/Engine/GameState.Triggers.cs:30`)
9. `GameState.IsContinuousModifier` (`src/backend/Grimoire.GameRules/Engine/GameState.Modifiers.cs:78`)
10. `GameState.Derive` with `IsEntersTappedCondition` (`src/backend/Grimoire.GameRules/Engine/GameState.Create.cs:260`, `:315`)
11. `CapabilitySchema.EffectError` (`src/backend/Grimoire.GameRules/Capabilities/CapabilitySchema.cs:136`)
12. `CapabilitySchema.AbilityError`, with its activated and triggered sub-switches (`src/backend/Grimoire.GameRules/Capabilities/CapabilitySchema.cs:62`, `:115`, `:245`)

`surface-card-interactions` would add a thirteenth, `InteractionSignatures.Of`.

**Absent.**

- Any link from a supported card to the engine capabilities it exercises, so coverage cannot be tracked per capability or per rule number.
- Partial support, such as "supported except one clause".
- A data form for card definitions.
- A review path that scales past hand-written C# entries.

**Strains under.**

- Card count: one hand-written entry per card, with the whole Oracle text, for about 31,000 cards.
- Mechanic count: twelve type-check sites in eight files per effect kind.
- Interaction count: the schema checks each record alone, not combinations.

Exact Oracle-text matching is a strength for safety: errata or a reprint with new wording turns a card unsupported instead of wrong. The design should keep that property.

## Format And Variant Modeling

**Today.**

- `Format` has a name, player count, starting life, and deck size (`src/backend/Grimoire.GameRules/Engine/Format.cs:6`). Only `commander` resolves (`Format.FromName`, `src/backend/Grimoire.GameRules/Engine/Format.cs:23`), and `GameState.Create` refuses any other (`src/backend/Grimoire.GameRules/Engine/GameState.Create.cs:36`).
- Only `StartingLife` is read (`src/backend/Grimoire.GameRules/Engine/GameState.Create.cs:119`). The seat count is a separate constant (`CommanderSeatCount`, `src/backend/Grimoire.GameRules/Engine/GameState.Create.cs:15`), and `PlayerCount` and `DeckSize` are unused.
- Commander behavior lives in at least eleven engine files:
  - seat and commander validation (`GameState.ValidateSeats`, `src/backend/Grimoire.GameRules/Engine/GameState.Create.cs:65`)
  - commander bookkeeping at creation (`src/backend/Grimoire.GameRules/Engine/GameState.Create.cs:160`)
  - tax (`src/backend/Grimoire.GameRules/Engine/GameState.Costs.cs:16`, `:141`)
  - command-zone casting (`src/backend/Grimoire.GameRules/Engine/GameState.Casting.cs:157`)
  - identity mana (`src/backend/Grimoire.GameRules/Engine/GameState.Mana.cs:105`) and identity life costs (`src/backend/Grimoire.GameRules/Engine/GameState.Activation.cs:269`)
  - commander damage (`src/backend/Grimoire.GameRules/Engine/GameState.Combat.cs:283`)
  - the death choice (`src/backend/Grimoire.GameRules/Engine/GameState.StateBasedActions.cs:150`; `GameState.NextCommanderZoneChoice` and `GameState.ChooseCommanderZone`, `src/backend/Grimoire.GameRules/Engine/GameState.CommanderZone.cs:22`, `:43`)
  - the replacement deferrals (`src/backend/Grimoire.GameRules/Engine/GameState.Resolution.cs:259`)
  - free mulligans (`src/backend/Grimoire.GameRules/Engine/GameState.Setup.cs:10`)
- Deck legality is in the server (`DeckCommanderValidator.Validate`, `src/backend/Grimoire.Server/Features/Decks/Internal/Validation/DeckCommanderValidator.cs:25`), outside the library.

**Absent.**

- Two-player games.
- Other starting life totals, hand sizes, or mulligan rules.
- Sideboards, companions, and other deck rules.
- Team or variant play (Planechase, Archenemy).
- A boundary that gathers one format's rules so another can be added without editing Commander paths.

**Strains under.** Format count. Adding a second format today edits most of the files above, and every new Commander rule makes that worse. Interaction count also suffers: commander-specific branches sit inside general transitions such as resolution and casting.

## Determinism

**Today.**

- All randomness is a seeded SHA-256 rank (`SeededRank`, `src/backend/Grimoire.GameRules/Canonical/SeededRank.cs:10`), scoped by purpose: setup, mulligan, and search shuffles (`GameState.ShuffleLibrary`, `src/backend/Grimoire.GameRules/Engine/GameState.Shuffle.cs:13`; `SeededRank.SearchScope` in `src/backend/Grimoire.GameRules/Engine/GameState.ResolutionEffects.cs:351`).
- Ordered collections are sorted dictionaries and sets (`SortedKeyed`, `src/backend/Grimoire.GameRules/Canonical/SortedKeyed.cs:11`). Ties are broken by ordinal sort (`StableSort.ByOrdinal`, `src/backend/Grimoire.GameRules/Canonical/StableSort.cs:16`).
- Purity is enforced by architecture tests that ban ambient and hash-ordered members (`PurityRules`, `tests/Grimoire.GameRules.Tests/Architecture/PurityRules.cs:20`).
- The canonical writer refuses invalid text before it reaches a hash (`GameState.Create`, `src/backend/Grimoire.GameRules/Engine/GameState.Create.cs:37`).

**Absent.** Coin flips, die rolls, random discard, and random selection each need a new scope. Simultaneous hidden choices have no commit model.

**Strains under.** Mechanic count, mildly: each new random effect needs a new `SeededRank` scope and a test. The model itself scales. This is the library's strongest area.

## Replay And Engine Versioning

**Today.**

- A `Replay` holds creation inputs, the bundle digest, and bound actions (`src/backend/Grimoire.GameRules/Engine/Replay.cs:9`).
- `RulesEngine.Replay` refuses a different bundle digest and applies each action through the trusted path (`src/backend/Grimoire.GameRules/Engine/RulesEngine.cs:109`). The digest binds the engine version and shuffle algorithm (`SnapshotBundle.EngineVersion`, `src/backend/Grimoire.GameRules/Snapshots/SnapshotBundle.cs:22`, `:39`), so any engine-version bump invalidates every recorded replay as `snapshot_digest_mismatch`.
- The playtester pins 24 seeded walks with expected state hashes per step (`tests/Fixtures/playtest/walks/walks.json`).
- The AI policy has its own version, `playtester-ai-policy-v2` (`src/backend/Grimoire.Server/Features/Playtesting/Internal/Adapter/PlaytestAdapterContracts.cs:123`).
- The capability bundle version is a fixed string, `initial-capabilities-v1` (`src/backend/Grimoire.Server/Features/Playtesting/Internal/Adapter/PlaytestAdapterContracts.cs:124`, `src/backend/Grimoire.Server/Features/Decks/Internal/Validation/DeckCommanderValidator.cs:17`).

**Absent.**

- Any versioning finer than the whole engine.
- Migration of old replays.
- A capability-bundle version that changes when providers change.

**Strains under.** Mechanic count and card count. Every behavior change is a new engine version and regenerated walks. Stack identifiers that embed `Events.Count` (see Stack And Priority) make even event-only changes ripple into identifiers and hashes. With frequent capability work, walk churn becomes a fixed cost on every change.

## Public Surface

**Today.**

- `tests/Grimoire.GameRules.Tests/PublicSurface.txt` pins 1,909 lines and 123 public types.
- Every effect and ability record is a public sealed record with public positional members (for example, `DestroyEffect` at `src/backend/Grimoire.GameRules/Capabilities/CapabilityEffects.cs:209`). The closed card-definition vocabulary therefore is the public API.
- Consumers are fenced to the Decks and Playtesting features (`tests/Grimoire.Server.Tests/GameRulesReferenceBoundaryTests.cs:22`). 26 server files reference the library.
- The frontend renders action types by name (`actionLabel`, `src/frontend/src/features/playtest/presentation.ts:203`).

**Absent.** A split between the card-definition vocabulary, which grows with mechanics, and the engine API (create, legal actions, apply, view, replay), which should be stable.

**Strains under.** Mechanic count: each new effect kind is a public surface change. Any move to a handler registry, a DSL, or computed characteristics changes the surface widely.

## Performance

**Budgets** (`tests/Grimoire.GameRules.Tests/Performance/PerformanceBudgetTests.cs:17` to `:22`):

- NewGame with four 100-card seats: p95 within 25 ms.
- Decision step (`LegalActions`, then `ApplyLegalAction`, then the first seat's `View`) in games with up to 2,000 events: p95 within 5 ms.
- Replay of 1,000 actions: the slowest repetition within 2 s.

**Command:** `dotnet test --project tests/Grimoire.GameRules.Tests -c Release --explicit only --parallel none --max-threads 1 --show-live-output on --output detailed --filter-namespace '*Performance*'`, run from the worktree root at the pin.

**Machine:** Apple M4 Pro, 14 logical processors, 48 GiB memory (`hw.memsize` 51539607552). macOS 27.2.1 Arm64, .NET SDK 11.0.100, runtime .NET 11.0.0, workstation GC.

**Load:** runs 1 and 2 were **not idle**. Other sessions were running a server integration test suite, a virtual machine, and browser tests. Run 3 was the quietest the shared machine gets: a 1-minute load average of 3 to 4 on 14 logical processors, with no other build or test running from this session. Run 3 is the baseline of record.

**Workloads:**

- NewGame: 200 measured creations after 10 warm-ups.
- Decision step: 3 repetitions over 3 kept walks, drawn from the first 3 seeds. Each walk has 2,500 actions, about 3,590 events, and is still in progress at the cap. Timing stops once a game passes 2,000 events (`StepPass`, `tests/Grimoire.GameRules.Tests/Performance/PerformanceBudgetTests.cs:115`), so 12,450 steps were timed: about 1,383 per walk in each repetition.
- Replay: 10 measured replays of 1,000 actions after 10 warm-ups.

| Run (2026-11-27) | Load average at start, at end (1 min) | Workload | n | min | p50 | p95 | p99 | max | Budget | Result, margin |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | 13.86, 37.86 | NewGame | 200 | 0.640 | 0.830 | 27.343 | 43.853 | 60.847 | p95 ≤ 25 ms | **Failed**, 2.3 ms over (0.9x) |
| 1 | same | Decision step | 12,450 | 1.340 | 2.995 | 9.980 | 28.368 | 145.840 | p95 ≤ 5 ms | **Failed**, 5.0 ms over (0.5x) |
| 1 | same | Replay of 1,000 actions | 10 | 10.116 | 14.340 | 25.157 | 25.157 | 25.157 | max ≤ 2,000 ms | Passed, 79.5x |
| 2 | 12.35, 6.82 | NewGame | 200 | 1.480 | 1.594 | 2.492 | 2.912 | 5.737 | p95 ≤ 25 ms | Passed, 22.5 ms under (10.0x) |
| 2 | same | Decision step | 12,450 | 1.171 | 2.087 | 3.024 | 4.937 | 6.627 | p95 ≤ 5 ms | Passed, 2.0 ms under (1.7x) |
| 2 | same | Replay of 1,000 actions | 10 | 8.031 | 9.199 | 14.466 | 14.466 | 14.466 | max ≤ 2,000 ms | Passed, 138.3x |
| 3 | 3.04, 3.93 | NewGame | 200 | 0.882 | 1.552 | 3.339 | 4.966 | 6.311 | p95 ≤ 25 ms | Passed, 21.7 ms under (7.5x) |
| 3 | same | Decision step | 12,450 | 1.167 | 1.998 | 2.823 | 4.859 | 6.056 | p95 ≤ 5 ms | Passed, 2.2 ms under (1.8x) |
| 3 | same | Replay of 1,000 actions | 10 | 8.361 | 9.207 | 12.389 | 12.389 | 12.389 | max ≤ 2,000 ms | Passed, 161.4x |

All times are in milliseconds. Run 1's failures come with a p50 inside budget and long tails (NewGame p50 0.83 ms against p95 27 ms), which points to contention, not the code. Run 2 ran as the load fell. Run 3, on the quietest machine, agrees with run 2 within a few percent at p50, so the numbers below use run 3. The decision step's margin is the thin one: 1.8x even in the quietest run.

**What the numbers say.** The timed replay is more than 1,000 trusted actions. `RulesEngine.Replay` digests the bundle (`src/backend/Grimoire.GameRules/Engine/RulesEngine.cs:113`) and then calls `NewGame` (`:123`), which digests it again (`src/backend/Grimoire.GameRules/Engine/GameState.Create.cs:39`). The final state hash is not inside the timing: the test reads it after the clock stops (`tests/Grimoire.GameRules.Tests/Performance/PerformanceBudgetTests.cs:75`, `:77`), and trusted actions never hash the state. Taking run 3's NewGame p50 (1.55 ms) out of its replay p50 (9.21 ms) leaves at most about 7.7 µs per trusted action. The extra digest was not timed on its own, so the true figure is lower. A decision step costs about 2.0 ms at p50, so it costs roughly 220 to 260 times a trusted action. The only firm lower bound is the uncorrected ratio, about 217, because the replay's fixed costs can only make a trusted action look dearer. NewGame's p50 varies between runs, so the correction does too: run 1's p50 (0.83 ms) gives about 240 and run 3's gives about 260. The untimed extra digest could push the ratio higher still.

The step adds three things to the transition. It enumerates legal actions twice: once by the caller, and again inside `RulesEngine.BindLegalAction` (`src/backend/Grimoire.GameRules/Engine/RulesEngine.Boundary.cs:43`). It computes the new state's full canonical hash, because `GameState.View` sets `StateHash` (`src/backend/Grimoire.GameRules/Engine/GameState.Views.cs:21`). And it builds a view whose permanents each call `ModifiersOf`.

So the cost of play is in enumeration, hashing, and projection, not in rules transitions. This is an inference from the two workloads; the components were not profiled separately.

**Growth projection.**

| Cost | Grows with | Why |
| --- | --- | --- |
| Full-state hash per decision | Total objects in all zones × capability size | `CanonicalHash.OfRecord` (`src/backend/Grimoire.GameRules/Canonical/CanonicalHash.cs:52`) serializes every object in every zone, each with its embedded `CardCapability` (`src/backend/Grimoire.GameRules/Engine/GameObject.cs:73`). Richer card definitions make every hash slower, even for cards sitting in a library. Events add a constant (count and chain only). |
| Legal actions | Hand size × castability checks + battlefield × abilities × target options | Each castable card computes payable X values and inputs (`GameState.CastInputs`, `src/backend/Grimoire.GameRules/Engine/GameState.Casting.cs:114`). Each targeted ability enumerates targets over the battlefield (`src/backend/Grimoire.GameRules/Engine/GameState.Targets.cs:103`). Doubled per decision by the bind step. |
| View and state-based actions | Battlefield size squared × continuous-effect sources | `PermanentViewOf` and `HasLethalDamage` call `ModifiersOf`, which scans the whole battlefield per object (`src/backend/Grimoire.GameRules/Engine/GameState.Modifiers.cs:30`; `src/backend/Grimoire.GameRules/Engine/GameState.StateBasedActions.cs:191`). `StateBasedActionsPending` runs after every action (`src/backend/Grimoire.GameRules/Engine/GameState.StateBasedActions.cs:44`). |
| A future layer system | Battlefield × continuous effects, per characteristic read | Computing layers per query, as `ModifiersOf` does today, would make reads cost O(B × C) and board-wide passes O(B² × C). A per-state computed-characteristics cache, memoized like `StateHash`, avoids it. |
| A future trigger system | Events per action × listening abilities | Each emitted event must be matched against every ability that can trigger. Indexing listeners by event type keeps this near linear. |
| Event list | Game length | `ImmutableList` append is logarithmic and each event hashes once (`src/backend/Grimoire.GameRules/Engine/GameState.cs:116`). Memory grows with the game (about 3,600 events per 2,500 actions here). Per-step time should not grow with event count, since the hash covers only the count and the chain. That holds as measured only for games of up to 2,000 events, the range the decision-step budget times; longer games were not timed. |
| Replay | Actions | Linear, and cheap, because trusted actions never hash the state. Each replay digests the bundle twice and runs one `NewGame`, a fixed cost per replay. |

## Touch-Point Table

The files and members an addition must edit at the pin, excluding tests unless noted.

| Addition | Files and members to edit today |
| --- | --- |
| **New effect kind** | `src/backend/Grimoire.GameRules/Capabilities/CapabilityEffects.cs` (new sealed record and `Write`). `src/backend/Grimoire.GameRules/Capabilities/CapabilitySchema.cs` `EffectError`, plus `ValidActivatedAbilityEffect` or `TriggeredAbilityError` if abilities may use it, with new codes in `src/backend/Grimoire.GameRules/Capabilities/CapabilitySchemaErrorCodes.cs`. `src/backend/Grimoire.GameRules/Engine/GameState.ResolutionEffects.cs` `ApplyStackEffect` and a new `Apply…` method. `src/backend/Grimoire.GameRules/Engine/GameState.Resolution.cs` `EffectName`, plus `TargetResolutionFailure` if it targets, `RequiresStateBasedActions` if it can kill, and `PassChoiceOf` and `BindPriorityPassInputs` if it asks at resolution. `src/backend/Grimoire.GameRules/Engine/GameState.Targets.cs` `TargetKindOf` and `src/backend/Grimoire.GameRules/Engine/GameState.Activation.cs` `EffectTargetKind` if it targets. `src/backend/Grimoire.GameRules/Engine/GameState.Create.cs` `Derive` if it is static. `src/backend/Grimoire.GameRules/Engine/GameState.Triggers.cs` `IsModeledSelfEntersTrigger` if a trigger may use it. `src/backend/Grimoire.GameRules/Engine/DeferredEffectReasons.cs` for new deferrals. `tests/Grimoire.GameRules.Tests/PublicSurface.txt`. After `surface-card-interactions`, also `InteractionSignatures.Of`. That is 7 to 10 source files. |
| **New keyword** | `src/backend/Grimoire.GameRules/Capabilities/CapabilitySchema.cs` `CombatKeywords`; `src/backend/Grimoire.GameRules/Engine/GameState.Modifiers.cs` `CombatKeywords`; `src/backend/Grimoire.GameRules/Capabilities/Providers/PatternProviders.cs` `CombatKeywords.ForSnapshot`; the rule's use site in `src/backend/Grimoire.GameRules/Engine/GameState.Combat.cs` (`CannotAttackReason`, `BlockError`, `AssignCombatDamage`) or elsewhere; the server AI in `src/backend/Grimoire.Server/Features/Playtesting/Internal/Game/OpponentPolicy.cs` (`CombatCreatures`, `CanBlock`, `Kills`). `src/backend/Grimoire.GameRules/Capabilities/CapabilityClassifier.cs` `KeywordAbilities` already lists many keywords. |
| **New trigger event** | `src/backend/Grimoire.GameRules/Capabilities/CapabilitySchema.cs` `TriggeredAbilityError`; `src/backend/Grimoire.GameRules/Engine/GameState.Triggers.cs` `IsModeledSelfEntersTrigger` and `PutTriggerOnStack` (the event name is hard-coded); a new direct call at every transition where the event can happen, because there is no event dispatch; `src/backend/Grimoire.GameRules/Engine/StackItem.cs` `TriggerCondition` if the source is not `self`; `src/backend/Grimoire.GameRules/Engine/GameState.Resolution.cs` `PassChoiceOf` if the trigger chooses on resolution. |
| **New target requirement** | `src/backend/Grimoire.GameRules/Engine/StateEnums.cs` `TargetRequirementType` and `CanonicalNames.Of`; `src/backend/Grimoire.GameRules/Engine/GameState.Targets.cs` (the constant, `RequirementType`, `TargetOptions`, `MatchesDestroyTarget` or `MatchesExileTarget`); `src/backend/Grimoire.GameRules/Engine/GameState.Resolution.cs` `TargetResolutionFailure`; `src/backend/Grimoire.GameRules/Engine/GameState.Activation.cs` `ActivationTargetRequirement` for abilities (artifact targets only today); `src/backend/Grimoire.GameRules/Capabilities/CapabilitySchema.cs` per-effect target checks; `src/backend/Grimoire.GameRules/Engine/GameState.Casting.cs` `ReadCastTargets`; `tests/Grimoire.GameRules.Tests/PublicSurface.txt`. |
| **New action type** | `src/backend/Grimoire.GameRules/Engine/RulesEngine.cs` `ActionTypes` and `Dispatch`; a legal-action family and its slot in `src/backend/Grimoire.GameRules/Engine/RulesEngine.LegalActions.cs` `LegalActions`; a transition in a `GameState` partial; `src/backend/Grimoire.GameRules/Engine/RulesErrorCodes.cs` and its `All` list; `tests/Grimoire.GameRules.Tests/Support/SeededWalker.cs`; the server AI (`src/backend/Grimoire.Server/Features/Playtesting/Internal/Game/OpponentPolicy.cs`) and the frontend's action presentation (`actionLabel`, `src/frontend/src/features/playtest/presentation.ts:203`); the 24 walks are regenerated. |
| **New card** | One entry in an exact provider table (`src/backend/Grimoire.GameRules/Capabilities/Providers/SelectedManaSources.cs`, `src/backend/Grimoire.GameRules/Capabilities/Providers/SpellProviders.cs`, or `InitialCapabilities` in `src/backend/Grimoire.GameRules/Capabilities/Providers/CapabilityRegistry.cs`) with its exact name and printed shape, or a widened pattern in `src/backend/Grimoire.GameRules/Capabilities/Providers/PatternProviders.cs`; a new provider class is also added to `CapabilityRegistry.DefaultProviders`; a provider test in `tests/Grimoire.GameRules.Tests/Capabilities/CapabilityProviderTests.cs`. If the card needs anything not already modeled, add the touch points above. |
| **New format** | `src/backend/Grimoire.GameRules/Engine/Format.cs` (`FromName` and a new instance); `src/backend/Grimoire.GameRules/Engine/GameState.Create.cs` (`Create`, `CommanderSeatCount`, `ValidateSeats`, `Build`, `OpeningHandSize`); `src/backend/Grimoire.GameRules/Engine/GameState.Setup.cs` `FreeMulligans`; then every Commander branch listed under Format And Variant Modeling, each made conditional; plus server deck validation (`src/backend/Grimoire.Server/Features/Decks/Internal/Validation/`) and the playtest adapter. That is at least 12 files. |

## Strain Ranking

Severity uses the design's three values. "Multiplies effort" applies per card or per mechanic as the trigger column says.

Triggers use the design's five growth dimensions. Ranks 11, 12, and 14 also name **board size**, which is not one of the five. It is added here on purpose: it is the dimension design Decision 3 names for the performance projection, and these three rows are performance strains. Where a cost grows with the size of each card's capability record, the trigger says mechanic count, because records grow as mechanics are added.

| Rank | Strain point | Trigger | Severity | Anchor |
| --- | --- | --- | --- | --- |
| 1 | Effect behavior split across twelve per-kind type checks in eight files | Mechanic count | Multiplies effort (per mechanic) | `GameState.ApplyStackEffect` (`src/backend/Grimoire.GameRules/Engine/GameState.ResolutionEffects.cs:23`) and the list under Capability And Support Model |
| 2 | Exact-name, exact-text card authoring in C# | Card count | Multiplies effort per card | `ExactCardProvider.ForSnapshot`, `ProviderSupport.Matches` (`src/backend/Grimoire.GameRules/Capabilities/Providers/ProviderSupport.cs:50`, `:78`) |
| 3 | No layer system; modifiers only from attachments | Mechanic and interaction count | Blocks a capability | `GameState.ModifiersOf` (`src/backend/Grimoire.GameRules/Engine/GameState.Modifiers.cs:21`) |
| 4 | Triggers limited to self entry, wired by direct calls | Mechanic and interaction count | Blocks a capability | `GameState.PutEntersBattlefieldTriggersOnStack` (`src/backend/Grimoire.GameRules/Engine/GameState.Triggers.cs:18`); call sites `src/backend/Grimoire.GameRules/Engine/GameState.Lands.cs:73`, `src/backend/Grimoire.GameRules/Engine/GameState.Resolution.cs:84` |
| 5 | No replacement or prevention pipeline | Interaction and format count | Blocks a capability | Zone changes and entry happen directly, with no event to replace: `GameState.MoveToZone` (`src/backend/Grimoire.GameRules/Engine/GameState.Objects.cs:107`), `GameState.ApplyEntersTapped` (`src/backend/Grimoire.GameRules/Engine/GameState.Lands.cs:82`) |
| 6 | Object identity survives zone changes, and object state leaks across zones | Mechanic count | Blocks a capability | `GameObject` (`src/backend/Grimoire.GameRules/Engine/GameObject.cs:8`), `GameState.MoveToZone` (`src/backend/Grimoire.GameRules/Engine/GameState.Objects.cs:107`) |
| 7 | One target per stack item; duplicated, divergent target-kind maps | Mechanic count | Blocks a capability | `GameState.SelectedTarget` (`src/backend/Grimoire.GameRules/Engine/GameState.Targets.cs:64`), `TargetKindOf` (`:113`) against `EffectTargetKind` (`src/backend/Grimoire.GameRules/Engine/GameState.Activation.cs:311`) |
| 8 | Turn skips untap, combat steps, end of combat, and cleanup | Mechanic count | Blocks a capability | `GameState.NextEmptyStackTurnStep` (`src/backend/Grimoire.GameRules/Engine/GameState.Priority.cs:170`) |
| 9 | One pending-decision kind; other choices ride on the priority pass | Mechanic count | Blocks a capability | `CommanderState.ZoneChoices` (`src/backend/Grimoire.GameRules/Engine/Bookkeeping.cs:136`), `GameState.PassChoiceOf` (`src/backend/Grimoire.GameRules/Engine/GameState.Resolution.cs:129`) |
| 10 | Free-string events with no cause; identifiers derived from event count | Mechanic count, game length | Blocks a capability (triggers); multiplies effort (walk churn) | `GameState.AppendEvent` (`src/backend/Grimoire.GameRules/Engine/GameState.cs:116`), `src/backend/Grimoire.GameRules/Engine/GameState.Casting.cs:57` |
| 11 | Full-state hash and doubled legal-action enumeration per decision | Mechanic count (record size), board size (added) | Degrades performance | `GameState.StateHash` (`src/backend/Grimoire.GameRules/Engine/GameState.cs:100`), `RulesEngine.BindLegalAction` (`src/backend/Grimoire.GameRules/Engine/RulesEngine.Boundary.cs:43`) |
| 12 | Modifier lookup scans the battlefield per object | Interaction count (continuous-effect sources) × board size (added) | Degrades performance | `GameState.ModifiersOf` (`src/backend/Grimoire.GameRules/Engine/GameState.Modifiers.cs:30`), `GameState.HasLethalDamage` (`src/backend/Grimoire.GameRules/Engine/GameState.StateBasedActions.cs:184`) |
| 13 | Commander rules spread through general transitions; `Format` mostly unused | Format count | Blocks a capability (new formats); multiplies effort per format | `src/backend/Grimoire.GameRules/Engine/Format.cs:23`, `CommanderSeatCount` (`src/backend/Grimoire.GameRules/Engine/GameState.Create.cs:15`) |
| 14 | Flat characteristics with full capability copied into each object | Mechanic count, board size (added) | Multiplies effort (per mechanic); degrades performance (hash size) | `ObjectCharacteristics` (`src/backend/Grimoire.GameRules/Engine/GameObject.cs:61`), `GameState.Derive` (`src/backend/Grimoire.GameRules/Engine/GameState.Create.cs:260`) |
| 15 | Costs as fixed booleans; hybrid expanded into extra abilities | Mechanic count | Blocks a capability | `ActivationCost` (`src/backend/Grimoire.GameRules/Capabilities/CapabilityAbilities.cs:86`), `SelectedManaSources.Filter` (`src/backend/Grimoire.GameRules/Capabilities/Providers/SelectedManaSources.cs:168`) |
| 16 | AI re-derives combat rules outside the engine | Mechanic count (keywords) | Multiplies effort (per mechanic) | `OpponentPolicy.CombatCreatures` (`src/backend/Grimoire.Server/Features/Playtesting/Internal/Game/OpponentPolicy.cs:264`) |
| 17 | Card names in engine logic | Card count | Multiplies effort per card (small) | `GameState.IsPermanentCapability` (`src/backend/Grimoire.GameRules/Engine/GameState.Resolution.cs:309`), `BasicLandNames` (`src/backend/Grimoire.GameRules/Engine/GameState.Create.cs:18`) |

## Taxonomy Changes From The Starting List

The draft D2 starts from design Decision 7. Present capabilities carry `effort: 0` and `present: true`. The 1 to 21 scale prices work still to do; present capabilities need none. Absent capabilities follow design Decision 8: each effort assumes its prerequisites are already in place, mechanics are estimated against the current code, and frameworks are estimated against a minimal design.

**Split:**

- "Library search to battlefield or hand" became `cap.library-search-to-battlefield` (present) and `cap.tutor-to-hand` (absent, 2). Only the battlefield form exists.
- "Advanced combat keywords" became `cap.first-and-double-strike` (3, needs `cap.turn-structure`), `cap.trample` (3), `cap.menace` (2, needs `cap.multiple-blockers`), `cap.deathtouch` (2), `cap.lifelink` (2), and `cap.haste` (1). Their prerequisites and efforts differ, and vigilance is already present.
- "Sacrifice outlets" became `cap.sacrifice-outlets` (2, needs `cap.cost-model`) for the cost form, where the paying player chooses what to sacrifice, and `cap.edicts` (2, needs `cap.pending-decisions`) for the effect form, where another player chooses mid-resolution. They need different frameworks.
- "Full commander zone replacement" became three entries, because rule 903.9 has two parts:
  - `cap.commander-sba-zone-choice` (present, from the commander change, rule 903.9a): the choice after lethal damage or zero toughness.
  - `cap.commander-zone-choice-any-cause` (absent, 2, no prerequisites, rule 903.9a): the same choice after any cause that puts a commander into a graveyard or exile. This clears today's four `commander_replacement_required` deferrals. It widens the existing `ZoneChoices` queue and adds exile as a starting zone.
  - `cap.commander-zone-replacement` (absent, 3, needs `cap.replacement-pipeline`, rule 903.9b): hand or library only. Its effort fell from 5 to 3 once exile and graveyard moved out.
- "Double-faced cards" became `cap.double-faced-cards` and `cap.split-and-adventure-cards`. The classifier groups all multi-face layouts together (`CapabilityClassifier.MultiFaceLayouts`), but split and adventure cards need no new object identity.
- "Multi-target and divided effects" became `cap.multi-target` (3) and `cap.divided-effects` (2), because divided damage is a separate choice on top of multiple targets.

**Renamed:** "the implemented combat keywords" became `cap.basic-combat-keywords` (flying, reach, defender, vigilance).

**Added frameworks:**

- `cap.effect-handler-registry` (8): strain 1. It unlocks no staple alone; design Decision 9's sequencing rule places it.
- `cap.target-model` (8): strain 7, design area 6.
- `cap.cost-model` (8): strain 15. Sacrifice outlets and alternative costs need it.
- `cap.format-boundary` (8): design area 14.
- `cap.stack-and-priority` and `cap.state-based-actions` (present): so mechanics and the roadmap can name what already exists.

**Added mechanics:**

- Present today but missing from the starting list: `cap.direct-damage`, `cap.indestructible`, and `cap.scoped-cost-reduction`.
- Absent and common in Commander staples:
  - Rules gaps: `cap.until-end-of-turn-effects`, `cap.mana-cost-symbols`, `cap.x-costs` (X exists only for draw), `cap.general-cost-reduction`.
  - Missing effect families: `cap.bounce`, `cap.discard-effects`, `cap.library-manipulation`, `cap.life-gain-and-loss-effects`, `cap.general-sweepers`.
  - Trigger types: `cap.leaves-battlefield-triggers`, `cap.phase-and-step-triggers`.
  - Broader abilities and land drops: `cap.general-activated-abilities`, `cap.extra-land-drops`.
- Absent and needed by common Commander staples, added after independent review:
  - `cap.mana-from-effects` (2): rituals and non-mana abilities that add mana on resolution. Today only mana abilities add mana (see Mana). A beginning-of-phase trigger that adds mana also needs `cap.phase-and-step-triggers`.
  - `cap.triggered-mana-abilities` (3, needs `cap.trigger-system`): mana added when another mana ability is activated, which covers triggered mana doublers. Rule 605.1b makes these mana abilities, and 605.4 says they follow the rules for triggered abilities except that they skip the stack (605.4a). They still need `cap.trigger-system` to detect the activation that triggers them.
  - `cap.mana-replacement` (3, needs `cap.replacement-pipeline`): doublers that produce more mana "instead", which are replacements. Doubling is split between this and the triggered form because the two need different frameworks. Static abilities that grant mana abilities to other permanents are `cap.ability-granting`.
  - `cap.sacrifice-self-mana-cost` (2): Treasure and Lotus Petal. `ManaAbilityCost` has only tap, mana, and life (`src/backend/Grimoire.GameRules/Capabilities/CapabilityAbilities.cs:73`), while `ActivationCost.SacrificeSelf` exists (`:88`). Its payment, `GameState.PayActivationSourceCost` (`src/backend/Grimoire.GameRules/Engine/GameState.Activation.cs:276`), takes an `ActivatedAbility`, so it must be generalized or mirrored for mana abilities. `GameState.ActivateManaAbility` also assumes the source stays on the battlefield: it pays, produces, taps the source, records the event with the battlefield zone, then applies the ability's side effects (`src/backend/Grimoire.GameRules/Engine/GameState.Mana.cs:41` to `:55`). The sacrifice has to slot into that order. That is still a contained change to today's mana-ability path, so it does not wait for `cap.cost-model`, and effort 2 holds.
  - `cap.unless-pays-choices` (3, needs `cap.cost-model` and `cap.pending-decisions`): punisher and tax triggers and soft counterspells, where a player other than the controller decides on resolution whether to pay. That player may need to activate mana abilities mid-resolution, which is the cost model's job.
  - `cap.attack-taxes` (3, needs `cap.cost-model`): attack costs imposed by a permanent. The attacking player pays them while declaring attackers, as part of that player's own action, so no pending decision is needed. It is split from `cap.unless-pays-choices` for that reason.
  - `cap.flicker` (3, needs `cap.object-identity`): exile and return as a new object. Returns delayed to a later step also need `cap.delayed-triggers`; a staple with a delayed return lists both.
  - `cap.edicts` (2): see Split.
  - `cap.phasing` (5, needs `cap.turn-structure`): optional, added because it is cheap to define. Phasing touches every battlefield query, hence 5.
  - `cap.monarch` (3, needs `cap.phase-and-step-triggers`, rule 726): optional, added because it is cheap. The end-step draw is a step trigger. Taking the monarchy on combat damage is a general trigger, which `cap.phase-and-step-triggers` already brings in through `cap.trigger-system`.
- Considered and not added: the initiative (rule 727). It needs dungeons, a new kind of card outside the game, which is far more than a cheap entry.

**One owner per piece of work.** Where two entries could claim the same work, the definitions now say which one owns it:

- `cap.target-model` owns one target requirement per effect: its kind, its legality filter, and its recheck on resolution, in one place. `cap.multi-target` owns everything about several targets: counts, any-number targets, distinct choices, and resolving against those still legal.
- End-of-turn expiry has three parts. `cap.turn-structure` owns the cleanup step: hand-size discard, removing marked damage, and marking when the turn ends. `cap.layer-system` owns durations: every continuous effect carries one, and the layer system removes the effect when it ends. `cap.until-end-of-turn-effects` owns only the effect records, such as pumps and keyword grants, that create a change lasting until end of turn. Its effort fell from 3 to 2 for that reason.
- Ward has two parts. `cap.hexproof-and-ward` owns the trigger that counters a spell or ability targeting the permanent. The choice to pay the ward cost belongs to `cap.unless-pays-choices`, which is now a prerequisite of `cap.hexproof-and-ward`.

**Rule anchors checked.** Every anchor added or changed in review was checked against the current Comprehensive Rules (the 2026-11-06 edition linked from magic.wizards.com/en/rules). That check corrected three older entries and one entry added during review: `cap.menace` (702.111), `cap.sagas` (715), `cap.split-and-adventure-cards` (709 and 716), and `cap.attack-taxes` (508.1h to 508.1j; 508.1g is optional attack costs). Sacrifice is cited as 701.21.

**Prerequisites loosened.** Each was stricter than the work needs:

- `cap.trample` no longer needs `cap.multiple-blockers`. Today an attacker has at most one blocker, and trample over one blocker is complete as it stands. Splitting damage among several blockers is `cap.multiple-blockers`' work.
- `cap.equipment` no longer needs `cap.target-model`. Equip needs one new activation target requirement, "a creature you control", next to today's artifact-only one (`GameState.ActivationTargetRequirement`, `src/backend/Grimoire.GameRules/Engine/GameState.Activation.cs:299`). Its effort rose from 3 to 5 because it is now estimated against the current code.
- `cap.graveyard-recursion` no longer needs `cap.target-model`. A graveyard-card target is one new target requirement on the existing single-target path (the New Target Requirement row of the touch-point table), so the effort stays 3. The untargeted form chooses the card on resolution (rule 608.2d); a staple with that form also lists `cap.pending-decisions`.
- `cap.restrictions` no longer needs `cap.layer-system`. Restrictions are not layered characteristic changes. The common staple form is a static ability of a permanent, which can be checked where each action is legal, much as `GameState.ControlsStaticArtifactUntap` (`src/backend/Grimoire.GameRules/Engine/GameState.Priority.cs:241`) is today. A restriction that lasts for a duration also needs `cap.layer-system`'s durations; a staple with one lists both.

**Design areas with no entry.** Design Decision 9 areas 10 (card authoring), 11 (state growth and caching), 12 (engine versioning), and 13 (testing at scale) have no D2 entry. They are not engine capabilities that a staple needs, so adding them would only put them in the ranking's no-gain tail. D8 places each by Decision 9's second route, immediately before the first ranked step it makes cheaper, with the saving stated. `cap.effect-handler-registry` (area 1) is in D2 but has no dependents, so D8 places it by the same route.

**Kept as named:** the rest of the starting list. "Simple activated abilities" includes hand-zone abilities with a discard-self cost (the cycling lands), since they share a code path.

**Removed:** none.

**Notes for track D:**

- A staple that needs only a framework's base behavior (for example, "whenever a creature enters" needs only `cap.trigger-system`) may list the framework ID directly in D5.
- `cap.counters` requires `cap.layer-system` because +1/+1 counters apply in layer 7. That is the common Commander case, and it is the main judgment call in the prerequisite graph.
- `cap.characteristic-model` is deliberately not a prerequisite of the small keyword mechanics. They can be added today at a few points of effort. Whether the model goes in before them, to cut their touch points, is a D8 sequencing question.
- A staple that makes Treasure needs both `cap.tokens` and `cap.sacrifice-self-mana-cost`.

**Totals.** 89 capabilities: 15 frameworks (2 present) and 74 mechanics (17 present), so 19 present and 70 absent. Absent capabilities total 314 effort points before any sequencing saving.

## Where The Taxonomy Meets Interaction Categories

`surface-card-interactions` proposes 17 interaction categories that say what a card does to a game, such as removal, card advantage, ramp, and protection. The taxonomy says what the engine must be able to do. The two meet in three places:

- **`cap.closed-events-with-causes` is that change.** The trigger system and the replacement pipeline both list it as a prerequisite, and its closed event set is the listening vocabulary for `cap.trigger-system`.
- **One signature per effect kind.** `InteractionSignatures.Of` becomes a thirteenth per-kind switch unless `cap.effect-handler-registry` lands first, in which case the signature is one more member of each handler. This bears on design Decision 10's order.
- **Shared mapping.** A category usually spans several capabilities. Removal spans `cap.single-target-destroy-and-exile`, `cap.bounce`, `cap.general-sweepers`, and `cap.control-change`. One capability can also serve several categories: `cap.tokens` serves card advantage, ramp (Treasure), and blocking. Sharing names would be misleading. A mapping table from capability to categories could reuse both vocabularies without merging them.

## What This Assessment Could Not Do

- **Fully idle baseline.** The machine is shared with other sessions and is never fully idle. Run 3 was taken at its quietest (load 3 to 4 on 14 logical processors) and passed every budget. Run 1 failed two budgets under heavy load. A dedicated machine would tighten the tails, not the p50 values.
- **Profile split.** The split of decision-step cost among enumeration, hashing, and the view is inferred from the replay comparison, not profiled. Profiling would mean adding code, which this change does not do.
