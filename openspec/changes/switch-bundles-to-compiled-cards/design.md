## Context

TL;DR: run checkpoint 2, then switch capability bundles from providers to compiled cards. New productions reproduce every provider family byte for byte, and entry 3's named gaps close with goldens and engine template cases. Generated scenarios also assert interaction signatures and caused events. A `verified` tier covers the 48 walk-fixture cards. The library gains a public entry that builds a bundle from card facts plus the support manifest, which the server reads once from the seed directory. The capability bundle version becomes a digest. Providers and the fixed copies of `initial-capabilities-v1` are retired, and the walks are regenerated once. The gate: every card supported today stays supported with identical records, except 13 cards whose costs the engine cannot pay. The checkpoint places `report-engine-coverage` and `add-mechanic-glossary` right after this change and before entry 4b.

**Where this sits.** Roadmap entry 4a of M0 in `openspec/changes/archive/2026-11-27-analyze-rules-engine-architecture/analysis/target-architecture.md` (area 10, area 12, area 15, Roadmap Table row 4a, Effects Table row 4a, Entry Notes 4a). Prerequisites: entry 3 (`openspec/changes/archive/2026-11-30-compile-cards-from-oracle-text/`) and entry 4 (`openspec/changes/archive/2026-12-01-surface-card-interactions/`), both archived. Decision record 0005 set the support model. Decision record 0002 holds: rules appear here only as numbers and the 701 and 702 top-level headings.

**Today (read on 2026-12-01 at `0bfcef33`).**
- `CapabilityBundle.Build(snapshots, version, includeInitialCapabilities, builtAt)` supports basic lands with known colors directly and sends every other card through `CapabilityRegistry.DefaultProviders`: 11 exact-name providers (113 cards) and four pattern providers. Production callers: `Features/Playtesting/Internal/Adapter/PlaytestAdapter.cs`, `Features/Decks/Internal/Validation/DeckCommanderValidator.cs`, and `Features/Playtesting/Internal/Coverage/PlaytestCoverageReports.cs`. Test callers include the walk fixture bundle (`tests/Grimoire.Server.IntegrationTests/Playtesting/Game/PlaytestGameFixtures.cs`) and about 50 cases in `tests/Grimoire.GameRules.Tests/Capabilities/CapabilityProviderTests.cs`.
- The committed manifest (`rules-support-manifest-v1`, `oracle-parser-1`) holds 32,643 cards in 33,489 rows. Outcomes: 609 Complete, 30,848 Partial, 1,186 Failed. Tiers: 593 `covered`. Comparison: 592 `same` (579 covered, 13 not covered with `scenario_cost_unpayable`), 112 `provider_only` (all Partial: all 112 have an unmapped span, 74 are blocked by `card_type:Land`, 13 have a keyword-facts mismatch, 3 have a not-lowerable node), 17 `compiler_only` (14 covered, 3 not covered), 0 `records_differ`. The 704 cards supported today are the 592 `same` plus the 112 `provider_only`.
- The engine's cost parser (`ManaPayment.TryParseCost`) rejects hybrid, Phyrexian, and snow symbols, so the 13 `same` cards with `scenario_cost_unpayable` (Sangrite Backlash, Vernadi Shieldmate, Wasp Lancer, Gallant Citizen, Wistful Selkie, Spined Thopter, Rubble Slinger, Wilt-Leaf Cavaliers, Pond Prophet, Old Ghastbark, Vassal Soul, Loamdragger Giant, Golgari Longlegs) are supported by providers but cannot be cast in a game.
- The engine is `rules-engine-3`, with closed caused events and declared interaction signatures (`InteractionSignatures.Of`, `InteractionProfiles.Build`). Generated scenarios do not yet assert signatures: "Card Support Tiers From Parser And Engine Coverage" says so explicitly for entry 3.
- `initial-capabilities-v1` is hard-coded in `Features/Playtesting/Internal/Adapter/PlaytestAdapterContracts.cs` (`PlaytestTableVersions.Capabilities`), `Features/Decks/Internal/Validation/DeckCommanderValidator.cs` (`CapabilityBundleVersion`), `Infrastructure/Diagnostics/DiagnosticEvents.Playtesting.cs` (`PlaytestCapabilityVersions`), `src/frontend/src/features/playtest/testing/fixtures.ts`, four server integration test files (`CommanderReadinessValidationTests.cs`, `PlaytestAdapterTableTests.cs`, `PlaytestSessionStoreLifecycleTests.cs`, `SessionStoreTestSupport.cs`), `scripts/rules-coverage/data/{inputs,staple-support,deck-support}.json`, `docs/architecture.md`, and "Playtest Readiness Inputs And Snapshot Adapter".
- Only `Decks` and `Playtesting` may reference `Grimoire.GameRules` ("Pure Game Rules Library"), and "Decks Feature Owns Deck Persistence" says `Catalog` must not. `Playtesting` already references `Decks` contracts. `Catalog` owns the seed directory (`Features/Catalog/Internal/Seed/CatalogSeedBundle.cs`); the image copies it to `/app/catalog-seed/mtg`.
- The two carried trivial fixes (keyword-action numbers in `RevealAllowlist.cs`, and the manifest step in the rules-coverage Seed Refresh) landed in `0bfcef33`.
- **Supported today, pinned.** The 704 supported Commander-legal cards are the manifest rows at `0bfcef33` whose comparison is `same` or `provider_only`. Their Oracle IDs, sorted ordinally, each followed by a line feed, have SHA-256 `90e3c1cf68c7f623f91ec819b8b6d9bc6a828fc24cff561b5536f00859381ebc`.
- **Keyword actions in the catalog list.** Nine of the 704 (six Temples and three Campuses) list the catalog keyword `Scry`, four list `Cycling`, and three Bridges list `Indestructible`. The keyword-facts check compares the catalog list only with keyword nodes, so a scry line read by any non-keyword production would still fail it.
- **The input digest covers legalities.** `oracle-input` hashes the whole snapshot, including `Legalities` (`Compilation/OracleTree.cs`, `Snapshots/CatalogCardSnapshot.cs`), and the Catalog deck card facts contract withholds legalities for some cards (`Features/Catalog/Internal/DeckSupport/CatalogDeckCards.cs`). The input digest therefore cannot decide whether a row still applies at run time.
- **No hand-size rule.** The engine discards nothing in the cleanup step for any player, so no player has a maximum hand size; `NoMaximumHandSizeEffect` only sets `HasNoMaximumHandSize` (`Engine/GameState.Create.cs`), which nothing reads. The object's state hash does include both its whole `capability` and `hasNoMaximumHandSize` (`Engine/GameObject.cs`), so a card with the record never hashes like the same card without it. The taxonomy gives the cleanup step's hand-size discard to `cap.turn-structure` (absent), not `cap.format-boundary`.
- **The `{X}` short-circuit.** `GeneratedScenario.RunOnce` returns `scenario_cost_unpayable` for any cost holding `{X}`, so Stroke of Genius (`{X}{2}{U}`, supported today) cannot pass a generated scenario until the harness answers X.
- **Test callers of the provider path.** Besides `CapabilityProviderTests`, the providers and `CapabilityBundle.Build` back these test helpers and files: `Engine/Mana/ManaTestGames.cs` (`Derived`, `DerivedBundle`, and `BasicsAnd`: 42 call sites in eight files, `ActivationTests`, `CastingTests`, `CostReducerTests`, `LandPlayTests`, `ManaAbilityTests`, `InteractionSignatureTests`, `BaselineBoundaryTests`, and `ZoneChangeReasonReachabilityTests`); `Capabilities/CapabilityTestSupport.cs` (`Build` and `BuildWith`, used by `Engine/Resolution/ResolutionTestGames.cs` and its seven resolution test files, and by `CardInteractionProfileTests`); `CodeSets/CodeReachabilityTests.cs` and `Compilation/OracleCardChecksTests.cs` (provider types directly); `Scenarios/ScenarioTests.cs`, `Snapshots/SnapshotContractTests.cs`, `Snapshots/CardSnapshotNormalizerTests.cs` (six calls), and `Capabilities/CapabilityCoverageTests.cs`; and in the server, `Playtesting/Game/PlaytestGameFixtures.cs`, `Playtesting/Coverage/PlaytestCoverageReportsTests.cs`, and `Playtesting/Coverage/PlaytestCoverageModePostgreSqlTests.cs`.

## Goals / Non-Goals

**Goals:**
- Run checkpoint 2 and place the two new roadmap entries.
- Productions and characteristic rules that reproduce every provider-built record, with goldens, engine template cases, and reviewed samples.
- Close entry 3's named gaps.
- Generated scenarios that assert signatures and caused events, so Covered matches the roadmap's definition.
- The `verified` tier for the 48 walk-fixture cards.
- Bundles built from compiled cards and the manifest, with a digest version, in every server path.
- Providers, their reason codes, and every fixed copy of `initial-capabilities-v1` retired.
- Evidence: the empty diff, byte-identical walk records, the walk regeneration with unchanged actions and reason sets, and the roadmap's per-change evidence items.

**Non-Goals:**
- New engine behavior or an engine version change. The 13 cost-unpayable cards wait for `cap.mana-cost-symbols`.
- Lowering any keyword outside the current combat four plus Indestructible and Partner. Skulk, Extort, Prowess, landwalk, and the rest become recognized, not lowerable, and wait for their capability entries.
- Covering the 61 capability-ready cards; that is entry 4b, `cover-capability-ready-cards`. Gains that fall out of general productions are accepted after review (Decision 1).
- Coverage views, the badge, or any HTTP surface; that is `report-engine-coverage`. Rule text; that is `add-mechanic-glossary`.
- Sentence-level composition of spell effects (Decision 2).
- Parser version and grammar digest in session metadata. The roadmap's area 10 mentions it; sessions are in memory and the bundle version already binds replay to the granted records, so this change leaves session metadata alone (Resolved Questions).

## Decisions

### Decision 1: The Gate

"Supported today" is the pinned set of 704 Oracle IDs in Context, committed as `tests/Grimoire.GameRules.Tests/Compilation/Gate/supported-at-0bfcef33.txt`. It is never recomputed from the live providers, which stay in place through slices A to C. A test checks the file's count (704) and SHA-256 against the values in Context.

Bundles switch only when the manifest regenerated from the final grammar shows:

- **Kept.** Every pinned card is `same` and `covered` (v1 records no `verified` tier; Decision 8), except the 13 **cost-unpayable exceptions** below.
- **Exceptions closed.** The exception list is pinned by Oracle ID in the gate test. Each listed card must have a hybrid, Phyrexian, or snow symbol in its printed mana cost, must be `same`, and must have `scenario_cost_unpayable` as its only tier reason. A pinned card outside the list with that reason fails the gate (a `compiler_only` card with it, such as one of the three below, is simply not a gain); `{X}` no longer produces it, because slice C removes the harness's `{X}` short-circuit (Decision 6).

| Oracle ID | Card | Printed Cost |
| --- | --- | --- |
| `03220765-8a9d-4d4a-88d5-98df975ce13c` | Sangrite Backlash | `{B/G}{R}` |
| `03e04034-48b5-4f1f-9859-2b46dedf4d8b` | Vernadi Shieldmate | `{1}{G/W}` |
| `12a9a9a4-6b8c-48a1-833f-457a7ece8e7e` | Wasp Lancer | `{U/B}{U/B}{U/B}` |
| `2fcb1c1c-6157-4955-b899-e8a8b337d188` | Gallant Citizen | `{G/W}{G/W}` |
| `4503d0fb-842d-49f1-9769-8509ff0f2ce1` | Wistful Selkie | `{G/U}{G/U}{G/U}` |
| `45f2af87-0235-49f8-a63d-370faff3a097` | Spined Thopter | `{2}{U/P}` |
| `4de340bf-eab6-4066-896d-7084a9c13c2d` | Rubble Slinger | `{2}{R/G}` |
| `69ae765d-03c9-46d9-bdad-8e5936df9616` | Wilt-Leaf Cavaliers | `{G/W}{G/W}{G/W}` |
| `6eabebdf-c1a3-4789-a67f-859f0957c5df` | Pond Prophet | `{G/U}{G/U}` |
| `a5207cb5-7519-4802-85c5-ac8c4313693e` | Old Ghastbark | `{3}{G/W}{G/W}` |
| `ae2329a1-e37b-44aa-8766-077910fa1197` | Vassal Soul | `{1}{W/U}{W/U}` |
| `b7523824-8c3e-4735-8fbc-6a5f99d1e1ac` | Loamdragger Giant | `{4}{R/G}{R/G}{R/G}` |
| `f1534fbf-eab6-4f12-8037-e71d6861b636` | Golgari Longlegs | `{3}{B/G}{B/G}` |

  Each loses support at the switch, which is correct: today's support for them is hollow, because no game can cast them.
- **No difference.** `records_differ` is 0 and `provider_only` is 0.
- **Gains reviewed.** Every `compiler_only` card is a support gain. Productions are written for wording, not names, so gains are expected (for example other painlands, Signets, and cycling cards). They are accepted only through each production's reviewed sample and the catalog-wide diff (Decision 15). A gain whose sample finds a misread blocks the switch until the production is fixed. `compiler_only` cards that are not covered (today Messenger Falcons, Icehide Golem, and Riot Spikes) gain nothing.

The gate is a test in the rules tests, `CompiledSwitchGateTests`, that reads the pinned set and the committed v1 manifest with `comparison`. It runs in slice C and is deleted in slice D, when the comparison field goes away; its last passing output is recorded in Implementation Evidence. The gate covers seed cards only; the 15 walk-fixture cards that are not in the seed are proven by the walk capture (Decision 16, slice C).

The roadmap's phrase "empty diff for every card supported today" is read as this gate. Requiring `compiler_only` to be 0 catalog-wide would force productions keyed on card names, which is exactly what the change retires.

### Decision 2: Grammar Additions

Every new production and characteristic rule follows entry 3's formalism: line level, ordered, whole line, no winner on ambiguity, with a descriptor in the grammar digest. Two node kinds join the closed set: `activated` (mana and non-mana activated abilities) and `spell` (an instant or sorcery effect line). Spell productions are offered by type: only to a card whose card types are exactly Instant or exactly Sorcery (Decision 4); on any other card they are not tried.

New slots:
- `cost`: a closed sequence of activation cost parts in printed order, joined by ", ": `{T}`, a mana cost of brace symbols, "Sacrifice {self}", "Pay N life", and the War Room life payment equal to the number of colors in the controller's commanders' color identity. It lowers to `ActivationCost`.
- `mana_output`: fixed symbols (`{C}{C}`, `{W}{U}`), a choice of two or three symbol groups joined by "or" (with a serial comma for three), "one mana of any color in your commander's color identity", and the two opponent-land phrasings. It lowers to the output list or `ChoiceOf`.
- `land_subtypes`: one or two basic land types joined by "or", for searches and conditions.
- `amount`: a number word, a digit, or `X`. A number lowers anywhere. `X` lowers only where the record has an X field, which today is `DrawCardsEffect` (`AmountIsX`) in `spell.target-player-draws-x`; anywhere else (for example `DamageEffect`, which has no X) an `X` amount is recognized but not lowerable, naming `cap.x-costs`.

Productions, by provider family. Each names capabilities whose taxonomy definitions describe the behavior it lowers to, all marked present after checkpoint 2's corrections (Decision 14), except the metadata-only hand-size production, which names the absent capability that will give it behavior. The rule anchors of those capabilities are what its engine template cases declare. War Room's life payment equal to the commanders' color count is a cost the `cost` slot reads; `cap.simple-activated-abilities` already covers life costs, and checkpoint 2 widens its definition to name this one, so no production needs `cap.computed-amounts`.

| Family (provider) | Production | Wording shape | Lowers to | Capabilities |
| --- | --- | --- | --- | --- |
| Mana sources (`SelectedManaSources`, `InitialCapabilities`) | `activated.mana` | `{cost}: Add {mana_output}.` | `ManaAbility` with cost and outputs; filter-land hybrid costs expand to one ability per color pair, grouped and sorted as today | `cap.mana-abilities` |
| Mana with condition | `activated.mana-land-count` | `{cost}: Add {mana_output}. Activate only if you control {amount} or more lands.` | `ManaAbility` with `LandCountCondition` | `cap.mana-abilities` |
| Painlands | `activated.mana-self-damage` | `{T}: Add {mana_output}. {self} deals 1 damage to you.` | `ManaAbility` with `DamageEffect(1, null, "controller")` | `cap.mana-abilities` |
| Card draw (`CardDraw`) | `activated.draw` | `{cost}: Draw a card.` | `ActivatedAbility` from the battlefield | `cap.simple-activated-abilities`, `cap.fixed-card-draw` |
| Scry lands (Campuses) | `activated.scry` (declares the keyword action Scry) | `{cost}: Scry 1.` | `ActivatedAbility` with `ScryEffect(1)` | `cap.simple-activated-abilities` |
| Basic-land searchers (`BasicLandSearchers`, `FetchLands`) | `activated.search-basic-land` | `{cost}: Search your library for a basic land card, put {it\|that card} onto the battlefield tapped, then shuffle.`, with Fabled Passage's optional second sentence `Then if you control {amount} or more lands, untap that land.` | `SearchLibraryToBattlefieldEffect(basic_land)`, with `LandCountCondition` for the second sentence | `cap.simple-activated-abilities`, `cap.library-search-to-battlefield` |
| Fetch lands (`FetchLands`) | `activated.fetch` | `{cost}: Search your library for a {land_subtypes} card, put it onto the battlefield, then shuffle.` | `SearchLibraryToBattlefieldEffect(land_subtype)` | `cap.simple-activated-abilities`, `cap.library-search-to-battlefield` |
| Untap effects (`UntapEffects`) | `activated.untap-artifact` | `{cost}: Untap target artifact.` | `ActivatedAbility` with `UntapEffect(artifact)` | `cap.simple-activated-abilities` |
| Untap effects | `static.untap-artifacts-each-untap` | `Untap all artifacts you control during each other player's untap step.` | `StaticUntapEffect` | `cap.static-artifact-untap` (new, Decision 14) |
| Cycling | keyword `cycling` with a mana parameter | `Cycling {mana}` | `ActivatedAbility` from hand: discard this card, draw 1 | `cap.simple-activated-abilities`, `cap.fixed-card-draw` |
| Temples, Bojuka Bog | `triggered.self-enters-scry` (declares the keyword action Scry), `triggered.self-enters-exile-graveyard` | `When {self} enters, scry 1.` and `When {self} enters, exile target player's graveyard.` | `TriggeredAbility` | `cap.self-entry-triggers` |
| Enters-tapped lands | `static.enters-tapped` | `{self} enters tapped.` | `EntersTappedEffect` | `cap.enters-tapped-lands` |
| Check lands | `static.enters-tapped-unless-control-subtype` | `{self} enters tapped unless you control a {subtype} or a(n) {subtype}.` | `EntersTappedUnlessControllerControlsLandSubtypeEffect` | `cap.enters-tapped-lands` |
| Basic-count lands | `static.enters-tapped-unless-basic-lands` | `{self} enters tapped unless you control two or more basic lands.` | `EntersTappedUnlessControllerControlsBasicLandsEffect(2)` | `cap.enters-tapped-lands` |
| Slow lands | `static.enters-tapped-unless-other-lands` | `{self} enters tapped unless you control two or more other lands.` | `EntersTappedUnlessControllerControlsOtherLandsEffect(2)` | `cap.enters-tapped-lands` |
| Turbulent lands | `static.enters-tapped-unless-opponents-lands` | `{self} enters tapped unless your opponents control eight or more lands.` | `EntersTappedUnlessOpponentsControlLandsEffect(8)` | `cap.enters-tapped-lands` |
| Shock lands | `static.enters-pay-life-or-tapped` | `As {self} enters, you may pay 2 life. If you don't, it enters tapped.` (one line, two sentences) | `EntersTappedUnlessPaysLifeEffect(2)` | `cap.enters-tapped-lands` |
| Snarls | `static.enters-reveal-or-tapped` | `As {self} enters, you may reveal a {subtype} or {subtype} card from your hand. If you don't, {self} enters tapped.` | `EntersTappedUnlessRevealsLandSubtypeEffect` | `cap.enters-tapped-lands` |
| Hand size | `static.no-maximum-hand-size` (metadata only, Decision 6) | `You have no maximum hand size.` | `NoMaximumHandSizeEffect` | `cap.turn-structure`, named as the capability whose cleanup discard will give the record behavior |
| Cost reducers (`CostReducers`) | `static.cost-reduction` | `Artifact spells you cast cost {1} less to cast.` and the Aura form | `CostReductionEffect(scope, 1)` | `cap.scoped-cost-reduction` |
| Targeted removal (`TargetedRemoval`) | `spell.destroy-target`, `spell.exile-target`, `spell.destroy-target-lose-life`, `spell.exile-target-lose-life`, `spell.exile-creature-controller-gains-life` | one line each, including the two-sentence forms of Infernal Grasp, Anguished Unmaking, and Swords to Plowshares | `DestroyEffect`, `ExileEffect`, plus `LoseLifeEffect` | `cap.single-target-destroy-and-exile`, whose definition checkpoint 2 widens to name these riders (Decision 14) |
| Counterspell | `spell.counter-target-spell` | `Counter target spell.` | `CounterSpellEffect(spell)` | `cap.counterspells` |
| Burn | `spell.damage-any-target` | `{self} deals {amount} damage to any target.` | `DamageEffect(n, any_target)` | `cap.direct-damage` |
| Card draw spells | `spell.draw`, `spell.draw-lose-life`, `spell.you-and-target-opponent-draw`, `spell.target-player-draws-x` | Divination, Night's Whisper, Secret Rendezvous, Stroke of Genius shapes | `DrawCardsEffect`, `LoseLifeEffect` | `cap.fixed-card-draw`, whose definition already names X and the controller's fixed life loss |
| Sweepers (`Sweepers`, `ChainReaction`) | `spell.destroy-all-creatures`, `spell.destroy-all-creatures-gain-life`, `spell.destroy-unenchanted-creatures`, `spell.damage-each-creature-by-count` | Fumigate, Winds of Rath, Chain Reaction shapes | `DestroyAllCreaturesEffect`, `DynamicDamageEffect` | `cap.sweepers`, whose definition already names the creature-count damage and which checkpoint 2 widens to name Fumigate's life gain (Decision 14) |
| Forest-search spells (`ForestSearchSpells`) | `spell.search-land-subtype` | `Search your library for a {land_subtypes} card, put {it\|that card} onto the battlefield, then shuffle.` (and the tapped form where a provider has it) | `SearchLibraryToBattlefieldEffect(land_subtype)` | `cap.library-search-to-battlefield` |

New characteristic rules:
- `characteristic.land-type-mana`: a nonbasic land with one or more basic land types and no `{T}: Add` line of its own. One type lowers to `TapFor(Mana(color))`, two or more to `TapFor(ChoiceOf(...))` in type-line order. Capability `cap.mana-abilities`. The reminder text that states this ability is stripped by the normalizer, so the rule reads the subtypes, as the providers do.
- `characteristic.spell-card` and `characteristic.land-card` (Decision 4).

**Composite lines are templates, not composition.** Infernal Grasp, Anguished Unmaking, Swords to Plowshares, Night's Whisper, the painlands, and Temple of the False God put two sentences on one line. Each gets its own production with its own goldens and engine cases. Matching single sentences and composing their records would add a formalism change and the roadmap's named residual risk ("two templates composing wrongly") in the change that must prove an empty diff. Sentence composition is left for a later entry that needs it at scale.

**Productions follow wording.** A shape that only one provider card prints still gets a general template with slots where the wording varies across the catalog. The slice that adds a production may split or merge templates when goldens or the gate show a need, without a plan change, as long as the descriptor table in Implementation Evidence lists the final set with each production's capabilities and sample verdict.

**Parser version.** `oracle-parser-2`, set in slice A because the self-reference and keyword-slot changes alter trees without a descriptor change. A later slice that again changes trees for unchanged descriptors and inputs bumps it again, because the manifest regeneration refuses to write otherwise. The keyword table and the blocker table are part of the grammar record and so of the grammar digest.

### Decision 3: Slots, Self References, And The Keyword Table

- **Self references.** The `self` slot accepts "this" followed by the lowercased name of any card type or subtype on the card's own type line ("this Aura", "this Vehicle", "this Spacecraft", "this land", "this Equipment"), and "this spell" on an instant or sorcery. Today it accepts only the first of creature, artifact, and enchantment. The normalizer's name-based self tokens are unchanged.
- **Keyword actions a production consumes.** A production descriptor may declare the catalog keywords its wording accounts for (`keywordFacts`), for keyword actions printed inside an ability rather than as a keyword line. `activated.scry` and `triggered.self-enters-scry` declare `Scry`. The keyword-facts check compares the catalog keyword list with the keywords named by keyword nodes together with the `keywordFacts` of every matched production; the existing special case for the enchant production becomes its declared `Enchant`. The field is part of the descriptor and so of the grammar digest. Exempting all 701 keyword actions from the check was rejected: the check would then miss a scry line that no production read. Goldens: a Temple and a Campus whose facts agree, and a near miss whose catalog lists `Scry` while its scry line is unmatched, which must give a keyword-facts reason.
- **Keyword slot.** The keyword slot also accepts any keyword the card's catalog keyword list names, matched case-insensitively and ordinally on whole words. A keyword not in the table becomes a recognized, not lowerable keyword node with the detail `keyword:<lowercased name>` and no capability. Before this, such a line was an unmapped span, which hid the keyword from the keyword-facts check.
- **Keyword table.** `KeywordEntry` holds a capability list instead of one capability, in table order. Indestructible becomes lowerable to `IndestructibleEffect` (`cap.indestructible`, 702.12). New entries:

| Keyword | Rule | Lowerable | Capabilities |
| --- | --- | --- | --- |
| Partner (plain form only) | 702.124 | yes, to no records | none; deck construction already accepts it |
| Prowess | 702.108 | no | `cap.trigger-system`, `cap.until-end-of-turn-effects` |
| Extort | 702.101 | no | `cap.trigger-system`, `cap.resolution-payments`, `cap.life-gain-and-loss-effects`, `cap.mana-cost-symbols` |
| Skulk | 702.118 | no | `cap.restrictions` |
| Landwalk forms (swampwalk, islandwalk, forestwalk, mountainwalk, plainswalk, desertwalk, legendary landwalk, nonbasic landwalk) | 702.14 | no | `cap.restrictions` |
| Shroud | 702.18 | no | `cap.hexproof-and-ward` |
| Phasing | 702.26 | no | `cap.phasing` |
| Station | 702.184 | no | `cap.station` |

"Partner with" a named card stays unmapped: deck validation accepts only plain Partner. Partner, Prowess, Extort, and Skulk each get goldens (one accepted line, one near miss) and, where lowerable, an engine template case. The not-lowerable entries need no engine case, because they produce no records.

### Decision 4: Card-Shape Rules And Entry 3's Other Gaps

- **Every card needs a shape.** A Complete card must be claimed by exactly one shape rule: `characteristic.permanent-card` (unchanged), `characteristic.basic-land-mana` (unchanged), `characteristic.spell-card` (layout `normal` or absent, card types exactly Instant or exactly Sorcery, a printed mana cost, one face, and at least one line that a spell production read; capability `cap.basic-casting-and-costs`), or `characteristic.land-card` (layout `normal` or absent, no Basic supertype, card types Land with at most Artifact beside it, no mana cost, one face; capability `cap.land-play`, added at checkpoint 2). The order is not circular: spell productions are offered by type, and `spell-card` then claims the shape after lines are matched. Basics are left to `characteristic.basic-land-mana`, so no card is claimed twice; a basic with unknown mana keeps its `basic_land_mana_unknown` blocker. A card none of them claims gets `characteristic_not_modeled` with detail `card_shape`. The `card_type:Land` blocker row now applies only to lands that neither `basic-land-mana` nor `land-card` claims.
- **Multi-face `normal` cards.** A card with layout `normal` and more than one face is Failed with `unsupported_layout`.
- **Assembly covers every kind.** `Assemble` handles every ability and effect kind the productions lower to, in the order of Decision 5. Lowering to a kind it does not place throws, and a test proves the throw for a test-only production.
- **Combat keywords need a creature.** A combat keyword on a card whose types do not include Creature is recognized, not lowerable, naming `cap.type-changing`. An Aura's "enchanted creature has flying" is unaffected.
- **Artifact Auras are accepted.** An artifact Aura that enchants a creature compiles as an Aura; a golden pins it.
- **No text borrowing.** A face's text is that face's own stored text, empty when absent. The card-level text is used only for a card with no faces.

Each gap gets an accepted golden and a near miss, and the shape rules get engine template cases (play a land, cast an instant, cast a sorcery).

### Decision 5: Record Assembly Order

Records are assembled in one fixed order, which reproduces every provider order checked while drafting:

- **Abilities:** a `KeywordAbility` for each catalog keyword whose keyword-table entry lowers to a keyword ability (the combat keywords), in catalog keyword order. Today `Assemble` adds one for every catalog keyword except Enchant (`Compilation/OracleCompiler.cs`); that stops, so a Bridge's Indestructible lowers only to its effect, and a Temple's Scry or a cycling card's Cycling, which productions account for, adds no keyword ability; then mana abilities, characteristic rules first and then lines in order; then non-mana activated abilities, including cycling, in line order; then triggered abilities in line order.
- **Effects:** the attachment, then power and toughness modifiers, then the one merged keyword modifier for the attached host, then creature characteristics, then every other effect in line order.

The gate is the proof. If a family needs a different order, the slice changes the rule for every card, regenerates goldens, and records the change; it never adds a per-card exception.

### Decision 6: Generated Scenarios, Probes, And Signatures

The harness (`tests/Grimoire.GameRules.Tests/Compilation/GeneratedScenario.cs`) keeps entry 3's shape: a synthetic four-seat game built from the card's lowered records, driven only through published legal actions, run twice to equal hashes, with no rules error and no deferred effect. It may drive any seat, not only the card's controller. New probes and environment, one per record kind:

| Record kind | Environment | Probe |
| --- | --- | --- |
| Mana ability | the card on the battlefield | activate it; for a land-count condition, first give the controller that many synthetic lands |
| Activated ability | the card on the battlefield, or in hand for cycling | pay the cost through mana sources and the published options, and resolve |
| Triggered ability | the card cast or played | resolve the trigger, choosing published targets |
| Targeted spell effect | a synthetic creature, artifact, or nonland permanent for an opponent, or an opponent player | cast with the first published legal target |
| Counter a spell | another seat casts a synthetic sorcery in its main phase and passes priority | when the card's controller receives priority, cast the card targeting that spell |
| X amount | one extra synthetic mana source per unit of the largest X option | choose the largest published X option; the harness's `{X}` short-circuit in `RunOnce` is removed, so an `{X}` cost no longer yields `scenario_cost_unpayable` |
| Static untap | none | advance turns through passes until another seat's untap step, bounded by its own step limit |
| Enters-tapped condition | the condition left unmet | play the land and observe it tapped |
| Cost reduction | a synthetic artifact or Aura spell in hand | cast it and observe the reduced payment |
| No maximum hand size | none | nothing to observe (metadata only, below) |

**Signature assertions.** After the probes, every event whose cause names one of the card's effect kinds must have a type that kind's signature emits, or be a bookkeeping type, and each of the card's records whose signature emits anything must have produced at least one of those types. A failure is a new tier reason, `scenario_signature_mismatch`. The tier text in "Card Support Tiers From Parser And Engine Coverage" drops its entry 3 exemption.

**Metadata-only records.** `NoMaximumHandSizeEffect` is the one record kind the engine keeps without behavior. That is honest only because the engine already treats every player as having no maximum hand size: it discards nothing in the cleanup step. Both requirements say so explicitly. "Oracle Text Compilation" lets a production lower to a record of a closed metadata-only list (this kind alone) instead of being not lowerable, and "Card Support Tiers" exempts such a record from the observation rule. Its engine template case runs the same game twice, with the card and with the same card minus the record, over two bundles. Because the bundles differ, each state hashes its own `snapshotDigest` (`Engine/GameState.cs`) and `game_started` carries `snapshot_digest` (`Engine/GameState.Create.cs`), so the case compares exactly this: the record is retained on the object; the legal actions are equal at every step; the events are equal by type and details, leaving out `game_started`'s `snapshot_digest`; and the two states' canonical encodings are equal once `snapshotDigest`, the events, and the event chain are removed, each object's `characteristics.hasNoMaximumHandSize` is removed, and every metadata-only record is stripped from every `effects` list and every `capability` on objects and stack items. The record reaches more than one place: an object's `characteristics.capability` and `characteristics.effects` (`Engine/GameObject.cs`, filled from the capability in `Engine/GameState.Create.cs`), and, while the card is a spell on the stack (Thought Vessel cast), the stack item's own `capability` and `effects` and its card's `stack[].card.characteristics.capability` and `stack[].card.characteristics.effects` (`Engine/StackItem.cs`). Stripping the record rather than dropping whole fields keeps every other record in the comparison.

**The anchor exemption.** `EngineTemplateCaseTests.EachCaseMethodDeclaresEveryAnchorOfItsTemplatesCapabilities` requires a case to declare every anchor of its templates' capabilities, which for `cap.turn-structure` means 500, 502, 507, 510, 511, and 514. A production that lowers only to records on the closed metadata-only list is exempt: its case declares the record's own rule (402.2 for `NoMaximumHandSizeEffect`) instead of the awaited capability's anchors. The "Behavioral Test Specification" delta states the exemption, the test reads it from the published metadata-only list, and a probe proves it applies to no other production, including one that lowers to a metadata-only record plus any other record.

A **tripwire** test gives a player more than seven cards and asserts they keep them all from the end step into the next turn; the engine has no cleanup step today (`Engine/GameState.Priority.cs` goes from the end step to the next turn). It is tagged 402.2 only, and names rule 514.1 in its documentation comment, not as a rule tag: a 514.1 tag would make `cap.turn-structure`'s anchor 514 count as covered while the capability is absent, and the anchor report should keep listing it. It fails as soon as a hand-size discard lands, which forces that change to make the record behavioral (observe it keeping the cards), drop it from the metadata-only list, and replace the tripwire. Checkpoint 2 adds a boundary sentence to `cap.turn-structure` saying exactly that. The list is a closed code set held to the usual reachability check. Reliquary Tower and Thought Vessel stay supported this way.

### Decision 7: The Verified Tier

A card is `verified` when it is Covered and a hand-written Verified case for it passes and its pins match. A Verified case lives in `tests/Grimoire.GameRules.Tests/Compilation/Verified/`, is registered in a static registry by card name, and pins:
- each face's text digest (`oracle-text`);
- each face's tree digest (`oracle-tree`);
- the card's records digest (Decision 8).

The case asserts the card's behavior from its own expectations (life totals, zones, mana, tapped state), never from its tree. Existing per-card tests in `CapabilityProviderTests`, `ScenarioTests`, and `CardInteractionProfileTests` are reused through shared helpers where they already assert the behavior. The same registry runs as xUnit tests and inside the manifest builder. A grammar change that alters a Verified card's tree or records fails that card's test until the case and its pins are updated in the same change, which makes every walk-card change a reviewed event (area 12). All 48 walk-fixture cards get cases; a test fails if any walk card lacks one.

### Decision 8: Support Manifest v2 And The Fixture Manifest

- **Format** `rules-support-manifest-v2`. The header replaces the two seed digests with a `source` object: `{"kind":"seed","cardsSha256":…,"manifestSha256":…}` or `{"kind":"fixture","cardsSha256":…}`. Counts are by outcome and tier. Tiers are `not_supported`, `covered`, and `verified`. Rows drop `comparison` and gain a card-level `recordsDigest`: the canonical hash, under the new caller tag `oracle-records`, of the card's printed mana costs and its lowered abilities and effects, null unless the card is Complete. It leaves out identity, name, and legalities, so the seed's and the walk fixture's copies of a card give the same digest. Everything else, including canonical JSON Lines, row order, and the regeneration refusals, is unchanged.
- **Timing.** Slices A to C keep v1, because the gate needs `comparison`; each regeneration in those slices writes v1 under the current parser version. v1 records no `verified` tier and no `verified_pin_mismatch`: in slice C the Verified registry runs only as xUnit tests, and the manifest builder starts recording `verified` with v2 in slice D. Slice D switches to v2 in the same commit that retires providers.
- **Fixture manifest.** `tests/Fixtures/playtest/walks/rules_support_manifest.jsonl`, built by the same builder from `tests/Fixtures/playtest/walks/cards.json` through one rules-test mapping, `tests/Grimoire.GameRules.Tests/Compilation/WalkFixtureFacts.cs`, which maps each entry onto `CatalogCardFacts` member for member as `PlaytestGameFixtures.Facts` does in the server tests; the walk capture (Decision 16) uses the same mapping. An agreement test in the server integration tests maps every fixture card through `PlaytestGameFixtures.Facts` and requires it to assess `current` against the fixture manifest, so the two mappings cannot drift on anything the assessment reads. `source.kind` is `fixture`. A test requires every one of its 48 cards to be `verified`. `SupportManifestTests` checks both files byte for byte and writes both under `GRIMOIRE_SUPPORT_MANIFEST_WRITE=1`.

### Decision 9: Compiled Grants In The Library

The library publishes, pinned in `PublicSurface.txt`, from these files: the manifest model in `src/backend/Grimoire.GameRules/Compilation/SupportManifest.cs` (`SupportManifest`, `SupportManifestParse`, and the parsed row and face types), `Compilation/SupportAssessment.cs`, `Compilation/SupportManifestRows.cs`, and `Compilation/OracleCompilation.cs`; the bundle entry in `Capabilities/CapabilityBundle.Compile.cs` (`Compile`, `Decide`, and `VersionOf`) and `Capabilities/CardSupportDecision.cs`. `report-engine-coverage` adds its face reasons to the parsed row in `Compilation/SupportManifest.cs`.


- `OracleCompilation.ParserVersion` and `OracleCompilation.GrammarDigest`.
- `SupportManifest`: `SupportManifest.Parse(IEnumerable<string> lines)` parses manifest lines passed in as strings (the library does no I/O) and returns a `SupportManifestParse` with an availability (`available`, `manifest_malformed`, or `manifest_version_mismatch`) and a manifest; `SupportManifest.Unavailable` is the manifest a caller holds when it has none, for which every assessment is `unavailable`. A parsed manifest exposes its header and, per Oracle ID, the card's input digest, records digest, outcome, tier, tier reasons, and each face's text and tree digests. A malformed line or a format other than v2 is `manifest_malformed`, never an exception.
- `SupportManifest.Assess(CatalogCardFacts)`: the one predicate. It compiles the card live and returns a `SupportAssessment` with a state and the compiled capability:
  - `unavailable` for `SupportManifest.Unavailable`, which is what a caller holds when the file is missing, malformed, or names another parser version or grammar digest;
  - `not_assessed` when no row names the card's Oracle ID;
  - `stale` when the live compile differs from the row in its face count, any face's text digest or tree digest, its outcome, or its records digest;
  - `current` otherwise, with the row's tier and tier reasons.

  The input digest is not compared. It hashes the whole snapshot, including legalities, which the Catalog deck card facts contract withholds for some cards and which change without changing play (Context). Text and tree digests catch wording changes, the outcome catches keyword and shape changes, and the records digest catches changed mana costs, stats, and lowered records. The input digest stays in the row for the regeneration's refusal rule and for diagnostics.
- `SupportManifestRows.FromCompilation(CatalogCardFacts, tier)` and `SupportManifest.FromRows(...)`: build rows and a manifest that agree with the live compile, for server tests that use synthetic cards. They stay public because the server test assemblies cannot see library internals, and an architecture test in `tests/Grimoire.Server.Tests` fails when any `Grimoire.Server` type references them, with a probe proving the scan.
- `CapabilityBundle.Decide(CatalogCardFacts, SupportManifest)`: the per-card grant decision. It normalizes the card's snapshot, calls `Assess`, and returns a `CardSupportDecision` with the `SupportAssessment` (which carries the row's tier), the snapshot's catalog blocker (`missing_type_line` or `basic_land_mana_unknown`) or none, whether the card is granted, the `CardCapability` the bundle records for the card (the granted capability, or the unsupported record with its reason), and the one unsupported reason when it is not granted. A card is granted only when it has no catalog blocker and its assessment is `current` with tier `covered` or `verified`, and the capability passes `FromCapabilities`' schema check. Otherwise the reason is the catalog blocker, `support_manifest_unavailable`, `capability_not_assessed`, `support_manifest_stale`, `capability_not_covered`, or `invalid_capability_schema`, in that order of precedence. `Decide` does not read legalities. It is public so a reader that shows one card's support, such as `report-engine-coverage`'s card page and badges, gets the bundle's answer without rebuilding a bundle.
- `CapabilityBundle.Compile(IEnumerable<CatalogCardFacts>, SupportManifest, DateTimeOffset builtAt)`: calls `Decide` for each card and records exactly what it decides, then computes the version (Decision 10). It has no per-card logic of its own, so the bundle and any reader of `Decide` cannot disagree.
- `SupportTierReasons.All` and `CompilationReasons.All` as read-only sorted sets, beside the already public `CapabilityUnsupportedReasons.All`, so `report-engine-coverage` can render reasons without a second copy.

`CapabilityBundle.Build` and its `includeInitialCapabilities` parameter are removed. `CapabilityBundle.FromCapabilities` stays for hand-built test bundles.

Reason sets: `CapabilityUnsupportedReasons` gains `capability_not_covered`, `capability_not_assessed`, `support_manifest_stale`, and `support_manifest_unavailable`, each with an emission site and a producing test. It loses `capability_provider_conflict` and `capability_provider_identity_mismatch`. `capability_not_authored` stays: the snapshot normalizer still emits it as the starting state. `SupportTierReasons` gains `scenario_signature_mismatch` and `verified_pin_mismatch`. The second is the one tier reason a `covered` card can carry: a card with a registered Verified case whose pins differ stays `covered`, not `verified`, and its row names the reason, while the xUnit Verified test fails. Every other tier reason belongs to a `not_supported` card. Both requirements state this.

### Decision 10: The Bundle Version

The version is `capabilities-` followed by the 64-hex canonical hash, under the new caller tag `capability-content`, of a map with three fields: `cards` (the bundle's `cardsByOracleId`), `unsupported` (its `unsupportedCardIds`), and `tiers` (each supported card's tier, `covered` or `verified`). `CapabilityBundle.Compile` computes it, and `CapabilityBundle.VersionOf(cards, unsupported, tiers)` is public so a caller that builds a card set in batches can compute one version over the whole set.

**Deck and table versions differ by design.** The deck validator's report carries the version of a bundle built over that deck's cards (`DeckCommanderValidator`); readiness and the table fingerprint carry the version of the bundle over the whole four-deck table (`PlaytestReadinessEvaluator`). The same card set always gives the same version, but a deck's version is not its table's, and nothing compares the two.

This follows area 10: the version is a digest of the bundle's records and tiers, and the parser version and grammar digest stay out of the bundle, so a grammar change touches a bundle only when it changes that bundle's records or tiers. Tiers enter the version but not `CardCapability`, so no record field changes and the engine version stays `rules-engine-3`. `builtAt` stays out of the version, as today.

Fixed copies are replaced:
- `PlaytestTableVersions.Capabilities` and `DeckCommanderValidator.CapabilityBundleVersion` are deleted; reports take the version from the built bundle.
- `PlaytestCapabilityVersions` in diagnostics becomes a form check: `capabilities-` plus 64 lowercase hex digits.
- The catalog coverage report keeps its batches of 500 but asks `ICardCapabilitySupport.Decide` for each batch's decisions instead of building a bundle, since a `CapabilityBundle` carries no tiers. From each decision it takes the recorded capability and, for a granted card, the tier; it counts and groups as today, and at the end computes one version through `VersionOf` over every card's capability, the unsupported identities, and the tiers, which it writes as `versions.capabilities`. `Playtesting` therefore needs no Catalog contract of its own.
- Server tests assert the form, or the exact digest where they pin a fixture bundle. The frontend fixture uses a well-formed sample digest.

### Decision 11: Server Wiring

`Catalog` owns the one manifest loader from the start, so `report-engine-coverage` builds on it instead of moving it.

- **Catalog** publishes `ICatalogSupportManifest` in `Features/Catalog/Contracts/CatalogSupportManifest.cs`, a singleton with two members:
  - `SupportManifest Manifest { get; }`: the parsed manifest, or `SupportManifest.Unavailable`;
  - `CatalogSupportManifestAvailability Availability { get; }`: `Available`, `ManifestMissing`, `ManifestMalformed`, or `ManifestVersionMismatch`, written as `available`, `manifest_missing`, `manifest_malformed`, and `manifest_version_mismatch`;
  - `Task EnsureLoadedAsync(CancellationToken cancellationToken)`: performs the single-flight load, or returns the completed load. `Manifest` and `Availability` throw `InvalidOperationException` until it has completed.

  It reads `rules_support_manifest.jsonl` from the resolved seed directory (`CatalogSeedBundle`) once per process, single-flight, and parses it with `SupportManifest.Parse`. In web mode only, a Catalog hosted service, `CatalogSupportManifestWarmup`, awaits `EnsureLoadedAsync` in its start, which the host completes before it serves requests, so no request path performs the read. Command modes run no hosted services (`Program.cs`) and `OperationsModeRegistrationTests` pins that, so the warm-up is not registered there or in the worker; instead `Program.cs` awaits `EnsureLoadedAsync` for `playtest-coverage`, the only command mode that reaches `ICardCapabilitySupport`, before invoking it. Nothing loads the manifest on first use. The in-memory `ICatalogSupportManifest` that tests register is constructed loaded: its `EnsureLoadedAsync` returns a completed task. It logs exactly one event in each process that loads it (below); a process that never loads it logs neither. `Catalog` therefore references `Grimoire.GameRules`, limited to its read surface: `SupportManifest` and `SupportManifestParse` to parse and hold the manifest, but not `Assess` or `FromRows`; the `CatalogCardFacts` and `CatalogCardFace` records, which it constructs (a multi-face card needs faces); `CapabilityBundle.Decide` and its `CardSupportDecision`; the published reason sets; and, read-only, the public types reachable from those members' signatures, such as `SupportAssessment` and `CardCapability` with its records. `Catalog` may not call `Assess` directly, construct a reachable type, or build a bundle: it gets a card's support only through `Decide`. 4a's `Catalog` uses only the manifest model; the rest is for `report-engine-coverage`'s read model and is allowed here so that change needs no widening delta. The deltas to "Pure Game Rules Library", "Decks Feature Owns Deck Persistence", and "Playtesting Feature Owns Sessions And Rules Persistence" record that.
- **Decks** publishes `ICardCapabilitySupport` in `Features/Decks/Contracts/CardCapabilitySupport.cs` with two members, both using `ICatalogSupportManifest.Manifest`:
  - `CapabilityBundle Build(IReadOnlyCollection<CatalogCardFacts> facts, DateTimeOffset builtAt)`, which calls `CapabilityBundle.Compile`;
  - `ImmutableArray<CardSupportDecision> Decide(IReadOnlyCollection<CatalogCardFacts> facts)`, which calls `CapabilityBundle.Decide` for each card and returns the decisions in input order, for a caller that needs tiers or builds a card set in batches (the catalog coverage report).

   `DeckCommanderValidator` takes it by injection. Its explicit-input form still reads nothing at call time: the manifest is process-lifetime data loaded before any work in every mode that can call it, as the ruleset of a running process is not re-read per call, so no deck-management delta is needed. A test asserts the loader's read count is unchanged across an explicit-form call, and `Manifest` throws rather than read if accessed before `EnsureLoadedAsync` completed.
- **Playtesting** uses `ICardCapabilitySupport` in `PlaytestAdapter` (build time stays the Unix epoch) and in `PlaytestCoverageReports`. The "Playtesting Feature Owns Sessions And Rules Persistence" delta adds it to the consumed contracts.
- **Diagnostics.** A new Catalog support sub-block, `1500`–`1509`, in the unassigned `1500`–`1519` range of the catalog operations block, in `Infrastructure/Diagnostics/DiagnosticEvents.CatalogSupport.cs`, with the sub-block constants and comment in `DiagnosticEvents.Operations.cs`. `1500` `SupportManifestLoaded` (information): format, parser version, card and row counts. `1501` `SupportManifestUnavailable` (warning): the availability reason, and the header's parser version and grammar digest when it has them. Neither carries card data or a path beyond the file's base name. `docs/operations/operations.md` gains both rows and the sub-block, and a `delivery-and-operability` delta adds both events to "Structured Redacted Local Diagnostics", which `report-engine-coverage` builds on.
- **Tests** register an in-memory `ICatalogSupportManifest` built from `SupportManifest.FromRows` and `SupportManifestRows.FromCompilation`, or from the walk fixture manifest for walk tests. The integration test host factory registers the walk fixture manifest by default, because `CatalogSeedDirectory.Resolve` would otherwise find the committed 18 MB manifest and parse it in every web host; only the loader tests and one end-to-end startup test read the committed file, and that test records the parse time. The loader is tested over synthetic files in a temporary directory: each availability, single-flight, and one event.
- **Facts agreement.** `CatalogCardFactsAgreementTests` (`tests/Grimoire.Server.IntegrationTests/Catalog/`) gains an assertion that each of its 12 fixture prints, mapped through the server's facts path both with stored legalities and with legalities withheld, assesses `current` against rows built from the seed reader's facts for the same prints. Server tests also cover a legality-only change, which stays `current`.

### Decision 12: Retiring Providers And Carrying Their Tests

- `src/backend/Grimoire.GameRules/Capabilities/Providers/**` is deleted in slice D. Every `ProviderSupport` member still used moves to `Capabilities/CapabilityBuilders.cs` (internal): the record helpers `TapFor`, `Mana`, `ChoiceOf`, `Distinct`, and `OrEmpty`; `StructurallyAuthored` and `Supported`, which `OracleCompiler` uses; and `Unsupported`, which `Decide` uses. `NotAuthored` is replaced by `CapabilityUnsupportedReasons.CapabilityNotAuthored`. `CardShape`, `Matches`, `SameStrings`, and `SingleFaceTextCovered` are deleted, since only `Matches` used the last two. `CapabilityBundle.FromCapabilities` loses its version parameter and computes its version through `VersionOf`, recording every supported card's tier as `covered`, since a hand-built bundle and the compiler's schema check carry no tier evidence; no caller passes a version string any more (`OracleCompiler.Accepted` passed the parser version, and test helpers passed `manual-v1`).
- Each `CapabilityProviderTests` case becomes a golden of the production that now reads the card, or a near miss for a decline case, or is deleted when it tested only provider mechanics (conflict, identity mismatch, registry order). The conversion table goes in Implementation Evidence.
- `CardInteractionProfileTests`' curated per-provider cards are carried to one card per production, built through `CapabilityBundle.Compile`. These are the per-provider-family card tests the roadmap's Effects row asks this entry to carry over.
- **The other test callers (Context) move to one helper.** Engine and capability tests may depend on the compiler, but only through `tests/Grimoire.GameRules.Tests/Compilation/CompiledTestCards.cs`. Its `Capability(CatalogCardSnapshot)` maps the snapshot to card facts, compiles it, asserts the outcome is Complete, and returns the supported capability; `Bundle(...)` builds a `CapabilityBundle` from such capabilities through `FromCapabilities`. It grants without a manifest, because these tests check what the wording lowers to and how the engine plays it, not tier evidence. `ManaTestGames.Derived`, `DerivedBundle`, and `BasicsAnd`, `CapabilityTestSupport.Build`, and `ResolutionTestGames.CapabilityBundle` become thin calls to it, so their call sites (42 for `ManaTestGames`) do not change. `BuildWith` and the provider types used by `CodeReachabilityTests` and `OracleCardChecksTests` are deleted with the provider-mechanics cases. `ScenarioTests`, `SnapshotContractTests`, `CardSnapshotNormalizerTests`, and `CapabilityCoverageTests` call the helper or `FromCapabilities` directly; a normalizer test that checked the provider path's unsupported reasons now checks `CapabilityBundle.Compile` with a test manifest. The server's `PlaytestGameFixtures` uses the walk fixture manifest, and `PlaytestCoverageReportsTests` and `PlaytestCoverageModePostgreSqlTests` use an in-memory `ICatalogSupportManifest`. Using direct records instead was rejected: the mana and land tests exist to play real Oracle wording, which is now the compiler's job.
- `ProviderComparison.cs`, `ProviderComparisonTests.cs`, and the comparison step of the manifest builder are deleted with v1. The test builder `tests/Grimoire.GameRules.Tests/Compilation/SupportManifest.cs` is renamed `SupportManifestBuilder.cs` (class `SupportManifestBuilder`) in slice A, so it does not clash with the library's new `SupportManifest`.

### Decision 13: Placing And Coordinating The Two New Entries

**Placement.** After this change, in this order: `report-engine-coverage`, then `add-mechanic-glossary`, then entry 4b `cover-capability-ready-cards` and the rest of the roadmap (entry 5 `route-effects-through-handlers`, then 5a, and onward). The order of all other entries is unchanged.

Why:
- **Not before 4a.** Before this change a `covered` tier is recorded but not granted, so a coverage badge would claim support that a playtest does not give. After it, the badge and the bundle use the same predicate (Decision 9).
- **Before 4b.** Entry 4b adds productions until the 61 cards that need no new capability are Covered, and measures the result from a fresh coverage report. Blocking reasons on card detail and per-format totals are its working tools for finding why a card is not yet Covered, and the glossary's mechanic list with catalog counts shows which wording is worth a production. Neither entry shares a write set with 4b's grammar work, so putting them first costs 4b nothing and gives it better instruments.
- **Before 5a.** Entry 5a, `show-card-rules-overlay`, adds a rule-number overlay to the same card detail route. With `report-engine-coverage` first, the overlay reuses its support read and badge instead of building a second tier display; that change's design Decision 9 already divides the page this way. With the glossary first, the overlay can link highlighted keywords to glossary entries and reuse whatever rule-heading read the glossary settles, instead of inventing one.
- **Report before glossary.** The glossary's engine status and coverage counts come from `report-engine-coverage`'s support data (the glossary's own design Decision 7).

**Effects and estimates.** Both are structural entries outside D2, kept out of cumulative D2 totals. Engine, walks, AI, and fingerprints are unchanged; performance is "watch" for the catalog-wide snapshot. On the Decision 8 scale: `report-engine-coverage` 8 (a read model, a snapshot, two route families, OpenAPI, and a frontend page, like 5a's 8); `add-mechanic-glossary` 13 (a new table and `migrate` step, a parser version, mechanics derived from the loaded rules edition, this change's keyword table and productions' `keywordFacts`, and a small alias table, routes, a catalog filter, and a frontend feature). Each plan review may correct its own estimate, recording why.

**Checkpoint carriers.** The roadmap allows at most three changes between checkpoints. With the two new entries, the changes between this change (checkpoint 2) and 5a would be four: `report-engine-coverage`, `add-mechanic-glossary`, 4b, and 5. So `add-mechanic-glossary` carries checkpoint 3, and 5a carries checkpoint 4. All later carriers keep their place (8, 11, 14, 17, 20, 23, 24a, 27, 28a, 30a, 33, 36), renumbered one higher. The glossary's plan already leads with that checkpoint (its task group 2); task 2.4 confirms it is still there.

**Parallel work.** Sequential by default, one contributor at a time. `report-engine-coverage` changes no support, so it may run beside 4b with disjoint ownership if the owner wants speed; the orchestrator then owns shared ledgers and commits.

**What this change publishes for them.** Decision 9's predicate, per-card decision (`CapabilityBundle.Decide`), versions, and reason sets are public, and the `modern-dotnet-platform` delta already lets `Catalog` use them. `report-engine-coverage`'s slice A still adds read-only face reasons on the parsed manifest row; that is the only library surface it adds. It follows manifest v2 and the `verified` tier, and builds on this change's `ICatalogSupportManifest` and its `modern-dotnet-platform` deltas instead of adding its own loader or reference rule. The glossary keeps no hand-kept registry: it derives mechanics from the loaded rules edition, the per-keyword capability lists this change gives the keyword table and the productions' `keywordFacts` (Decision 3), and a small alias table, so both are inputs it reads.

### Decision 14: Checkpoint 2

Task group 2 runs the area 15 procedure before slice A:

1. **Actuals.** Entry 3: estimate 13, actual 13 (structural). Entry 4: estimate 8, actual 13, seven commits (framework).
2. **Ratios.** Structural, with entries 1, 2, and 3 landed: (5 + 3 + 13) / (5 + 3 + 13) = 1.00, so 4b 5, 5a 8, and 13 5 are unchanged after snapping to the Decision 8 scale, and the two new entries enter at 8 and 13 (Decision 13). Framework: one entry landed, so its ratio, 13 / 8 = 1.625, is recorded but not applied. Mechanic: none landed. **This change's own estimate** is not rescaled: the procedure scales entries not yet built, and 4a is the carrier being built. It stays 8 in the roadmap, its overrun risk is recorded in Risks, and its actual feeds checkpoint 3's structural ratio.
3. **Mapping corrections.** Entry 4's Steel Hellkite correction is already committed, and entry 3's D5 comparison (Baleful Strix, Vampire Nighthawk) agreed. This checkpoint folds in these taxonomy corrections, under the tracking requirement, so that every capability a production names describes behavior the engine already runs:
   - **Definitions widened, nothing marked present.** `cap.single-target-destroy-and-exile` names its riders (a fixed life loss for the controller, and life gain for the exiled creature's controller equal to its power); `cap.sweepers` names Fumigate's life gain per creature destroyed; `cap.simple-activated-abilities` names the life cost equal to the number of colors in the commanders' color identity. `cap.life-gain-and-loss-effects` and `cap.computed-amounts` each gain a boundary sentence: those riders and that cost stay with the present capabilities that name them. Marking `cap.life-gain-and-loss-effects` present was rejected: its definition (targeted and each-opponent life changes, counted amounts) is entry 6's work, and marking it would hide that scope.
   - **Split.** A new present capability `cap.static-artifact-untap` (mechanic, rule 502.3, effort 0): "Untapping all artifacts the controller controls during each other player's untap step." `cap.tap-untap-effects` gains a boundary sentence excluding it. Unwinding Clock's production names it.
   - **Hand size.** `cap.turn-structure` stays absent and gains a boundary sentence: when it lands the cleanup step's hand-size discard, it must make `NoMaximumHandSizeEffect` behavioral (rule 402.2), remove it from the metadata-only list, and replace the 402.2 hand-size tripwire (Decision 6). `cap.format-boundary` is unchanged; the hand-size production names `cap.turn-structure`.
   - **Land play.** A new present capability `cap.land-play` (mechanic, rule 305, effort 0): "Playing a land from hand as the turn's land play." The engine already runs it. `characteristic.land-card` names it, and `cap.enters-tapped-lands` gains a boundary sentence that playing a land belongs to `cap.land-play`.
   - **Search with untap.** `cap.library-search-to-battlefield` names Fabled Passage's conditional untap of the found land, which `SearchLibraryToBattlefieldEffect.UntapIf` already runs.
   - **Entry 3's no-capability blockers.** `supertype:Legendary` blocks 4,178 cards, 26 of them otherwise Complete, and names no capability; the engine has no legend rule. A new absent capability `cap.legend-rule` (mechanic, rule 704.5j, effort 1, no prerequisites) is added, and slice A changes the blocker row (`OracleGrammar.cs`, part of the grammar digest) to name it. `rank` orders only capabilities that the staple and deck maps list, so the checkpoint adds `cap.legend-rule` to the `requires` of every staple-map and deck-map card with the Legendary supertype, keeping each list sorted, then reruns `rank`. The capability joins the roadmap entry that carries the ranked step it falls in; if it gets a step of its own, it joins the next mechanic entry at or after that step, since an effort-1 capability does not warrant an entry. The checkpoint records the entry. Legendary cards stay unsupported until that entry. `mana_cost` (26 cards, none otherwise Complete) keeps no capability: no card is held back by it alone, and a card with no mana cost that is cast or put onto the battlefield by another rule names that rule's capability through its other blockers. `card_type:Land` (11 otherwise Complete) is resolved by `characteristic.land-card` in this change. `subtype:Vehicle` (182), `card_type:Kindred` (73), and `subtype:Fortification` (2) hold back no otherwise Complete card and keep no capability; checkpoint 3 revisits any that does.
4. **Rerun** `rank` and `deck` twice after the corrections, commit the taxonomy, pins, and outputs together, and confirm the reruns are byte-identical.
5. **Order.** Decision 13's placement. Nothing else moves unless step 4's `rank` moves a capability, which is then recorded.

Carried items:
- RevealAllowlist numbers and the rules-coverage manifest step: closed by `0bfcef33`; the checkpoint records that.
- 800.4a for a permanent whose control passed to the losing player (`StateBasedActionTests.ALosingPlayerLeavesWithTheirObjectsStackItemsAndCombatAssignments`): carried forward to entry 21, `add-control-and-equipment`, which lands `cap.control-change`. Each checkpoint until then carries it.
- CI time: remeasure the full backend run and `SupportManifestTests` at the checkpoint and again after slices C and E. `SupportManifestTests` always runs in CI. If it exceeds 120 seconds, the slice that pushed it over gives it its own job in `.github/workflows/ci.yml`, running in parallel with the backend test job, and excludes it from that job's filter; it is never moved to an opt-in run.
- **The 82 figure.** The roadmap's Staples column shows 82 for every M0 entry, but 82 Covered staples is entry 4b's stated target, not this change's. Entry 3 recorded no staple Covered against that 82. Task 2.6 restates it: at 4a the expected figure is today's supported staples (46 of 300 at the roadmap pin, recomputed from `scripts/rules-coverage/data/staple-support.json`) minus the cost-unpayable exceptions among them, plus any gains the new productions add; 82 stays 4b's target. Closeout measures the actual Covered and Verified staple counts from the v2 manifest and the refreshed tracking data.

The checkpoint may not change the support model, the invariants, or a decision record.

### Decision 15: Reviewed Samples And The Catalog Diff

Every production and characteristic rule this change adds gets the reviewed sample of "Behavioral Test Specification": every matched card when 25 or fewer, otherwise up to 25 Complete and up to 10 other cards by seeded rank over Oracle IDs with the production identifier as seed, plus every matched staple and milestone-deck card. Entry 3's arrangement holds: an independent subagent lane reviews each sample (tree, round trip, verdict), and the owner signs off on the tables at the closeout gate. Samples go in `samples/reviewed-samples.md` in this change. Each slice that regenerates the manifest also records the catalog-wide diff against the previous commit: tier gained, tier lost, outcome changed, tree changed, comparison changed (v1 only), with every tier change on a staple or milestone-deck card listed by name.

### Decision 16: Slices, Ownership, And Reviews

One contributor writes at a time, and the orchestrator commits. Each slice commits with its evidence and ticked tasks after an independent implementation review.

| Slice | Scope | Gate |
| --- | --- | --- |
| A | Normalizer and matcher changes of Decisions 3 and 4 (self references, keyword slot and table, shape rules, layout, face text, assembly, combat-keyword rule), `oracle-parser-2`, goldens and engine cases for each gap, manifest v1 regenerated | implementation review; catalog diff |
| B | Productions for the land and permanent families (mana, activated, triggered, enters-tapped, static, cycling, `land-type-mana`) with goldens, engine template cases, harness probes, and samples; manifest regenerated | implementation review; samples reviewed |
| C | Spell productions and `spell-card`, the remaining probes and the `{X}` fix, signature assertions, the Verified registry and all 48 cases, the walk capture, the gate test passing; manifest regenerated | implementation review; samples reviewed; gate output recorded |
| D | The switch: manifest v2 and the fixture manifest, the public surface of Decision 9, the version of Decision 10, server wiring of Decision 11, fixed copies, `CompiledTestCards` and the test-caller moves, provider retirement of Decision 12, walk pins regenerated, and the tracking refresh, so `scripts/rules-coverage/data/` is never stale at a commit | implementation review, with a targeted lane on the server wiring and the walk evidence |
| E | Docs, CI time, evidence | implementation review |

**The walk capture.** Slice C commits `tests/Fixtures/playtest/walks/provider-capabilities.json`: the canonical encoding of each of the 48 walk-fixture cards' capability as `CapabilityBundle.Build` builds it today from the fixture snapshots (basic lands with known colors from the derivation, every other card through the providers), mapped through `WalkFixtureFacts`, including the 15 cards that are not in the seed and so never reach the gate. A slice C test compares each card's compiled capability with the capture, byte for byte. Slice D keeps the same test against the bundle that `CapabilityBundle.Compile` builds from the fixture manifest, before it deletes the providers and before it changes any walk pin. Slice E deletes the capture and its test once the evidence is recorded; from then on the Verified pins hold the walk records.

Write set: `src/backend/Grimoire.GameRules/**`, `tests/Grimoire.GameRules.Tests/**`, `src/catalog-seed/mtg/rules_support_manifest.jsonl`, `tests/Fixtures/playtest/walks/**`, `src/backend/Grimoire.Server/Features/{Catalog,Decks,Playtesting}/**`, `src/backend/Grimoire.Server/Program.cs` (the `playtest-coverage` load), `src/backend/Grimoire.Server/Infrastructure/Diagnostics/DiagnosticEvents.Playtesting.cs`, `DiagnosticEvents.Operations.cs` (the sub-block constants), and the new `DiagnosticEvents.CatalogSupport.cs`, `tests/Grimoire.Server.Tests/**`, `tests/Grimoire.Server.IntegrationTests/**`, `src/frontend/src/features/playtest/testing/fixtures.ts`, `scripts/rules-coverage/data/**`, `scripts/rules-coverage/README.md`, `scripts/stack/stack.test.mjs` (only if the seed file list it pins changes, which it should not), `docs/architecture.md`, `docs/development/development.md`, `docs/operations/operations.md`, `.github/workflows/ci.yml` (only under Decision 14's CI rule), `docs/decisions/0005-rules-engine-architecture-direction.md` (the link to the renamed requirement only, at archive), and this change's directory. The archive writes the four touched main specs.

### Decision 17: Validation And Evidence

- Each slice: the rules library tests, the server tests and integration tests it touches, the architecture and purity tests, `pnpm check:naming`, and `pnpm run check:openspec`. Slices D and E: `pnpm validate`.
- The roadmap's per-change evidence items 1 to 8, recorded at closeout, including: the cards moved to Covered and Verified; the catalog-wide diff; the walk evidence (24 pins changed once; every walk card's compiled capability byte-identical to the slice C provider capture; action counts and reason sets unchanged); the 82 figure; CI time; and the actual points.
- The empty-diff evidence: the gate test's last output, the cost-unpayable exception list, and the gains with their sample verdicts.

## Risks / Trade-offs

- **Estimate overrun.** The roadmap's 8 counted the switch, not about 40 new productions with goldens, engine cases, probes, and samples, nor moving more than 60 test call sites off the providers (Decision 12). Entry 3 ran 13 for four productions. Expect 13 to 21; checkpoint 3 records the actual.
- **Gains are support.** Productions written for wording grant cards beyond the 704. Mitigation: per-production samples, the catalog diff, and owner sign-off before archive.
- **Losing 13 cards.** Those cards could be selected in a deck today and now show unsupported. They could never be cast, so playtests that included them were already wrong; the evidence lists them.
- **Stale manifest after a catalog sync.** A synced card whose text or facts changed drops out of support until the seed and manifest are refreshed. That is the intended exact-text guard (area 10); `support_manifest_stale` names it. Slice D measures it first: read-only against a freshly synced catalog in the disposable `grimoire-validate` stack, never `grimoire-app`, it counts how many of the 704 go stale or not assessed, and the owner sees the count before approving the evidence.
- **Bundle build cost.** Each bundle build now compiles its cards. A table is about 400 cards; the catalog coverage report compiles the whole catalog, which entry 3 measured at seconds. Slice D records both timings.
- **A larger public surface.** Decision 9 publishes compiler identity, the manifest model, and the per-card decision. That is reviewed through `PublicSurface.txt` and is what `report-engine-coverage` needs anyway.

## Migration Plan

Fix forward. Slices A to C change only the compiler and its evidence; bundles stay provider-built until slice D, which switches everything in one commit with the walk pins. Rollback is reverting slice D's commit. No database, API, or stack change is involved.

## Re-Plan Checkpoint

Checkpoint 2, run at apply on 2026-12-01 from base `af0d126c` (tasks 2.1 to 2.6). The checkpoint commit carries the taxonomy, maps, pins, and outputs below.

**Actuals (task 2.1).**

| Entry | Kind | Estimate | Actual | Commits |
| --- | --- | --- | --- | --- |
| 3 `compile-cards-from-oracle-text` | structural | 13 | 13 | 8 (checkpoint 1, slices A to E, closeout, archive: `b28904ef` to `ec6aacb2`) |
| 4 `surface-card-interactions` | framework | 8 | 13 | 7 (plan refresh, slices A to E, archive: `6612655f` to `57fe5765`) |

**Ratios (task 2.2).** Structural, entries 1, 2, and 3 landed: (5 + 3 + 13) / (5 + 3 + 13) = 1.00. Old to new after snapping to the Decision 8 scale: 4b 5 to 5, 5a 8 to 8, 13 5 to 5. The new entries enter at `report-engine-coverage` 8 and `add-mechanic-glossary` 13. 4a stays 8 in the roadmap as the carrier being built; its overrun risk is in Risks and its actual feeds checkpoint 3. Framework: one entry landed, ratio 13 / 8 = 1.625, recorded and not applied. Mechanic: none landed.

**Mapping corrections (task 2.3).** None pending from entries 3 and 4 beyond the committed Steel Hellkite correction; entry 3's D5 comparison (Baleful Strix, Vampire Nighthawk) agreed. The Decision 14 step 3 corrections are applied to `scripts/rules-coverage/data/capability-taxonomy.json` (now 128 capabilities):
- widened definitions: `cap.single-target-destroy-and-exile` (the controller's fixed life loss and the exiled creature's controller's power-based life gain), `cap.sweepers` (Fumigate's per-creature life gain), `cap.simple-activated-abilities` (the commanders' color-count life payment), and `cap.library-search-to-battlefield` (Fabled Passage's conditional untap);
- boundary sentences: `cap.life-gain-and-loss-effects` and `cap.computed-amounts` (those riders and that cost stay with the present capabilities that name them), `cap.tap-untap-effects` (static artifact untap), `cap.turn-structure` (its hand-size discard must make the no-maximum-hand-size record behavioral, drop it from the metadata-only list, and replace the tripwire), and `cap.enters-tapped-lands` (land play);
- new present capabilities `cap.land-play` (305, effort 0) and `cap.static-artifact-untap` (502.3, effort 0); both anchors are already declared by tests, so `AnchorCoverageTests` stays green;
- new absent capability `cap.legend-rule` (704.5j, effort 1, no prerequisites), added to the sorted `requires` of the 64 Legendary staples and the 42 Legendary deck-map cards (none of them supported).

`pin` re-pinned the taxonomy and both maps; `rank` and `deck` were each run twice and gave byte-identical outputs (`staple-coverage.json` `3b50eeba…`, `deck-milestones.json` `3525d7bc…`), and `check:rules-coverage` passes. The explicit local rules anchor check passes on the owner's 2026-11-06 edition (SHA-256 `d7cdcc11…7674`, 3,556 entries, 3,339 distinct numbers), so every anchor, including the new 305, 502.3, and 704.5j, exists in that edition.

**Rank moves (task 2.3).** Requiring `cap.legend-rule` on Legendary cards moves D7 greedy steps. In the rank-weighted run, which the roadmap uses: `cap.legend-rule` joins step 11 with `cap.trigger-system`, `cap.leaves-battlefield-triggers`, `cap.tokens`, `cap.object-identity`, and `cap.characteristic-model`; `cap.sacrifice-self-mana-cost` leaves that step for step 12; `cap.attack-taxes` moves from 18 to 9, `cap.library-manipulation` from 14 to 10, and `cap.enters-tapped-permanents` from 4 to 15 (its staple is Legendary). The staple count at 0 points stays 82 and all 300 staples are still reached. The other two runs move too: in the unweighted and the doubled-framework runs `cap.legend-rule` lands at step 10, and `cap.enters-tapped-permanents` moves from 2 to 12 and from 2 to 10; points to all 300 staples rise from 364 to 365 (doubled-framework 472 to 473). The deck-first order is unchanged; each deck's points to playable rise by 1 (Breed Lethality 233, Draconic Domination 242, Vampiric Bloodlust 269, Scions & Spellcraft 277). No roadmap entry moves, but the roadmap's cumulative Staples column now runs up to 2 high between entries 6 and 13: Timeless Lotus (otherwise ready at entry 6) and Muldrotha, the Gravetide (entry 10) now wait for entry 14; checkpoint 3 corrects the column. `cap.enters-tapped-permanents` is a hand placement (entry 6), `cap.library-manipulation` rides with pending decisions (entry 9), `cap.attack-taxes` is deferred outside each deck (entry 32), and `cap.sacrifice-self-mana-cost` stays with tokens (entry 12) because Treasure needs both.

**Where `cap.legend-rule` lands.** Its ranked step's gain arrives only when the step's last member lands, which is `cap.trigger-system` in entry 14, `add-trigger-system`; every milestone deck needs it, and entry 14 is in M1 before Breed Lethality's finish. So `cap.legend-rule` joins entry 14 (effort 1, so entry 14 grows from 16 to 17 points). Legendary cards stay unsupported until then.

**Order of follow-ups not yet proposed (task 2.4).** Decision 13's placement; nothing else moves.

| Position | Change | Checkpoint |
| --- | --- | --- |
| this | 4a `switch-bundles-to-compiled-cards` | 2 |
| next | `report-engine-coverage` (new, owner request 2026-12-01; est. 8) | none |
| next | `add-mechanic-glossary` (new, owner request 2026-12-01; est. 13) | 3 |
| next | 4b `cover-capability-ready-cards` | none |
| next | 5 `route-effects-through-handlers` | none |
| next | 5a `show-card-rules-overlay` | 4 |
| then | 6 onward in roadmap order, with `cap.legend-rule` in entry 14 | carriers 8, 11, 14, 17, 20, 23, 24a, 27, 28a, 30a, 33, 36 unchanged, numbered one higher |

`add-mechanic-glossary`'s tasks still lead with checkpoint 3 (its task group 2, after plan approval), confirmed at `af0d126c`.

**Carried items (task 2.5).**
- RevealAllowlist numbers and the rules-coverage Seed Refresh manifest step: closed by `0bfcef33`.
- 800.4a for a permanent whose control passed to the losing player (`StateBasedActionTests.ALosingPlayerLeavesWithTheirObjectsStackItemsAndCombatAssignments`): carried to entry 21, `add-control-and-equipment`.
- Entry 3's no-capability blockers: `supertype:Legendary` now names `cap.legend-rule` (slice A changes the blocker row); `mana_cost`, `subtype:Vehicle`, `card_type:Kindred`, and `subtype:Fortification` keep no capability; `card_type:Land` is resolved by `characteristic.land-card` in slice A.
- CI time, local Release wall time at `af0d126c` (build excluded): the full backend run 409 s (5,996 tests, 5 skipped; the integration tests set the pace at 6 min 48 s, the rules tests 1 min 15 s), and `SupportManifestTests` alone 10 s (12 tests). `SupportManifestTests` is under the 120-second rule, so CI is unchanged.

**The 82 figure (task 2.6).** 82 Covered staples is entry 4b's target, not 4a's. At the roadmap pin 46 of the 300 staples are supported (`scripts/rules-coverage/data/staple-support.json`), all 46 in the pinned 704 and none among the 13 cost-unpayable exceptions, so 4a's expected Covered staple count is 46 plus any staple gains the new productions add; closeout measures the actual Covered and Verified staple counts from the v2 manifest.

**Checkpoint review (task 2.7).** An independent review lane checked the actuals, ratios, taxonomy corrections, maps, pins, outputs (rerunning `rank` and `deck` twice into scratch, byte-identical), rank and deck claims, order, carried items, and the 82 figure against the repository on 2026-12-01: no material findings. Its four minor notes (the 120-second sentence, the other two runs' moves, the cumulative Staples column, and staging only the checkpoint files) are folded in above.

## Resolved Questions

- **Gate meaning.** No provider-only and no differing records among the pinned 704, with 13 pinned cost-unpayable exceptions; gains reviewed, not forbidden (Decision 1).
- **Composite spell lines.** Line templates, not sentence composition (Decision 2).
- **Where the manifest is read.** `Catalog` reads, parses, and holds it behind `ICatalogSupportManifest`, warmed at startup; `Decks` builds bundles through `ICardCapabilitySupport`; the library does no I/O (Decision 11).
- **When a row still applies.** Text, tree, outcome, and records digests, never the input digest, which covers legalities (Decision 9).
- **Keyword actions.** Declared by the productions that consume them (Decision 3).
- **No maximum hand size.** Metadata only, because the engine already imposes no hand size on anyone (Decision 6).
- **Tiers in the bundle.** In the version digest, not in `CardCapability`, so the engine version stays (Decision 10).
- **Counterspell scenario.** Another seat casts a synthetic sorcery and passes; the card's controller casts on receiving priority (Decision 6).
- **Session provenance.** Not added; the version binds replay to the records (Non-Goals). This departs from area 10's wording, so task 1.4 puts it to the owner.
- **Partner.** Lowerable to no records; "Partner with" stays unmapped (Decision 3).

## Assumptions

- **A1.** The committed seed does not change during this change. If it does, the manifest is regenerated in the same commit and the gate rerun.
- **A2.** `report-engine-coverage` and `add-mechanic-glossary` are not applied before this change archives.
- **A3.** Every provider family's printed wording in the seed is what Context and Decision 2 describe; goldens prove each shape, and a slice may split a production when they do not (Decision 2).
- **A4.** The engine already executes every record the providers emit, so no engine change is needed for an empty diff; a gate failure that needs engine work stops the change for a plan revision.

## Plan Review Evidence

Task 1.3. Independent plan-review lane, run by the orchestrator on 2026-12-01; each round's findings were checked against the repository and fixed in this change's directory, none escalated.

| Round | Material | Minor | Main changes |
| --- | --- | --- | --- |
| 1 | 8 | 13 | `keywordFacts` for Scry; staleness without the input digest; the pinned 704 and 13 exceptions, `{X}` fix; taxonomy widening and `cap.static-artifact-untap`; metadata-only hand size; `CompiledTestCards`; the walk capture; `cap.legend-rule`. Cross-change: the loader moved into `Catalog` as `ICatalogSupportManifest`, the `modern-dotnet-platform` deltas, and `CapabilityBundle.Decide` with the `Catalog` read surface |
| 2 | 2 | 13 | Hand-size case and tripwire under `cap.turn-structure`; the `Catalog` read surface with reachable types and no direct `Assess`; the `delivery-and-operability` delta; helper inventory; shape rules; assembly; `cap.land-play`; legend-rule assignment; walk facts mapping; the stale count task |
| 3 | 3 | 8 | The metadata-only anchor exemption; the hand-size comparison without snapshot digests; `ICardCapabilitySupport.Decide` for the coverage version; `EnsureLoadedAsync` and the web-only warm-up; event scope; the integration default manifest; `spell-card` moved to slice C; named reason sets |
| Cross-change | 3 | 5 | Metadata-only records stripped from every `effects` list and `capability` on objects and stack items; `Program.cs` and the decision record 0005 link in the write set; four main specs at archive; the model's file locations |
| Closing verification | 0 | 1 | 2026-12-01: no material findings; `stack[].card.characteristics` named for the cast case |

Plan review is closed with no further material feedback.

**Owner approval (task 1.4).** On 2026-12-01 the owner approved the plan in their own words, "Approve, build 4a", with these defaults approved:

1. The 13 pinned hybrid and Phyrexian cost cards lose support at the switch (Decision 1).
2. Reliquary Tower and Thought Vessel stay supported through the closed metadata-only no-maximum-hand-size exception, with the 402.2 tripwire (Decision 6).
3. The departure from area 10: no parser provenance in playtest session metadata (Non-Goals).
4. The empty-diff reading: no card in the pinned 704 loses support or changes records except the 13, and newly supported cards are allowed after a reviewed sample and the catalog-wide diff (Decision 1).

The rest of the plan (the placement and estimates of the two new entries, the taxonomy corrections, and the sample-review lane) was approved as written. The evidence and sample approval of task 8.2 is a separate owner gate.

## Implementation Evidence

### Apply Preflight (Tasks 1.1 And 1.2)

- **1.1** (2026-12-01, at `af0d126c`): `openspec validate switch-bundles-to-compiled-cards --strict` valid; `check:openspec`, `check:naming`, and `check:docs` pass.
- **1.2**: entries 3 (`2026-11-30-compile-cards-from-oracle-text`) and 4 (`2026-12-01-surface-card-interactions`) are archived; `report-engine-coverage` and `add-mechanic-glossary` are proposed with no task ticked. Every MODIFIED block names an existing main-spec requirement (the two renamed ones by their old names). The last main-spec commit, `57fe5765`, is an ancestor of this change's proposal commit, and no main spec changed after it, so the deltas already carry the newest synced wording; each removed sentence in the block diffs is one this change replaces on purpose.

### Slice A (Tasks 3.1 To 3.7)

- **3.1**: the test builder is `SupportManifestBuilder`. The pinned set `Compilation/Gate/supported-at-0bfcef33.txt` holds the 704 Oracle IDs the manifest at `0bfcef33` supports, in ordinal order (SHA-256 `90e3c1cf…`); `SupportedSetTests` pins its count, digest, order, and distinctness.
- **3.2 to 3.5**: the `self` slot, keyword table, `keywordFacts`, shape rules, blockers, and assembly order follow Decisions 3 to 5. Two implementation decisions:
  - Keyword-table lowerings are written `recognized_only`, `keyword_ability`, `indestructible_effect`, and `no_records`; `not_lowerable` is already a compilation reason code, and the code-set closure test keeps each code text in one set.
  - Until slice B adds `characteristic.land-type-mana`, `characteristic.land-card` does not claim a land with a basic land type. Without this, the eight original dual lands compiled Complete with no mana ability. Slice B removes the exclusion when that rule reads the types' mana.
- **Anchor check.** `EngineTemplateCaseTests` now checks each template's anchors against the union of the rule tags of all its case methods, matching the spec's plural "its engine template cases ... declare". The new cases are tagged 702.12b (Indestructible), 702.124 (Partner, no records), and 305.1 and 305.2 (playing a land). The explicit local anchor check passes on the 2026-11-06 edition.
- **Goldens.** New or extended: `characteristic.land-card` (Command Tower, Razortide Bridge, Ancient Den, and Temple of Enlightenment from the seed, two synthetic lands, near misses Dryad Arbor and a synthetic Saga land); `triggered.self-enters-draw` ("this Aura", "this Vehicle", "this Spacecraft", "this land", "this spell", near misses naming a type the card lacks); `keyword.list` (Skulk, Extort, Partner, Prowess, Swampwalk, Devoid unlisted, near misses for an uncataloged Devoid, "Partner with", "Skulk 2", "Extort each opponent", "Prowess 2"). Unit tests cover the multi-face `normal` failure, own-face text, the `card_shape` blocker (including a textless instant), the Legendary row, the narrowed Land row, a flying noncreature artifact, an artifact Aura, Indestructible and Partner lowering, the `keywordFacts` check, and assembly throwing on an unplaced kind. A Bridge (synthetic, all lines read) gains no keyword ability, and `AKeywordAProductionAccountsForAddsNoKeywordAbility` proves with test productions declaring `Scry` and `Cycling` that such keywords add none; the seed Temple and cycling goldens need slice B's productions and are added in tasks 4.4 and 4.3, whose text now says so, as does task 4.2 for removing the land-card exclusion.
- **3.6, catalog-wide diff** (`oracle-parser-2`, against the manifest at `2769d70d`): 1,943 cards change trees and 13,567 change reasons (mostly the new `card_shape` and narrowed `card_type:Land` blockers); no card loses Covered; no pinned card changes outcome, tier, or comparison. 12 cards gain Covered, none a staple or milestone-deck card, each read against its Oracle text and correct: Darksteel Relic, Darksteel Myr, Darksteel Gargoyle, and Seraph of the Suns (Indestructible to its effect, flying as a keyword ability), and Scavenged Weaponry, Scourgemark, Frog Tongue, Sheltering Boughs, Future Flight, Flight of Fancy, Angelic Gift, and Chosen by Heliod (an Aura with "When this Aura enters, draw …" and a host modifier). Counts: Complete 609 → 621, Covered 593 → 605.
- **3.7**: `Grimoire.GameRules.Tests` passes in full (1,329 tests), including the architecture and purity tests.
- **Slice A review.** An independent implementation review found one material item: task 3.5 was ticked while its seed Temple and cycling goldens and the land-card exclusion's removal were carried only in this evidence. Tasks 3.5, 4.2, 4.3, and 4.4 now carry them. Minor items: a Prowess near miss was added; assembly now throws on a keyword modifier for anything but the attached host instead of relabelling it. Two were accepted as they are. First, a not-lowerable keyword on a noncreature names its own capability rather than `cap.type-changing`; only the lowerable combat keywords wait for type changing. Second, assembly placement is checked only on cards with no other reason, since only those are assembled. A rereview found no further material finding.
