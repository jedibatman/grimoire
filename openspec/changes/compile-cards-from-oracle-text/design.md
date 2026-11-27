## Context

TL;DR: build the Oracle-text compiler and its support evidence in shadow mode. A pure compiler in the rules library turns each card's Oracle text into a tree with spans, lowers it to today's closed records, and proves a round trip. A starter grammar covers the four pattern provider families and basic lands. Every production and characteristic rule has goldens and rule-indexed engine cases, and every Complete card gets a generated engine scenario. A committed manifest records each Commander-legal face's outcome, tier, and comparison with the provider-built record. Nothing grants support: bundles, versions, walks, and games are unchanged. The change also carries roadmap checkpoint 1.

**Where this sits.** Roadmap entry 3 of M0 in `openspec/changes/archive/2026-11-27-analyze-rules-engine-architecture/analysis/target-architecture.md` (Roadmap Table, Effects Table row 3, Entry Notes 3, area 10). Decision record 0005 accepted parser-based support and its residual risk. Prerequisites: entry 1 (`promote-rules-coverage-tracking`) and entry 2 (`index-rules-tests-by-number`). Entry 4a (`switch-bundles-to-compiled-cards`) consumes this change's output.

**Today (read on 2026-11-27 at `e39c6135`).**
- `CapabilityBundle.Build` (`Capabilities/CapabilityBundle.Build.cs`) supports basic lands with known colors directly. Every other card goes through `CapabilityRegistry.DefaultProviders`: 15 providers in a fixed order, where a conflict makes the card unsupported. Eleven are exact-name tables keyed by exact printed shape and whole Oracle text (`ProviderSupport.CardShape`), 113 cards in all. Four are pattern providers in `Providers/PatternProviders.cs`: `SimpleAuras`, `EnterDrawTriggers`, `OrdinaryPermanents`, and `CombatKeywords`. All four exclude legendary cards and the subtypes Equipment, Fortification, and Vehicle (`PermanentShape.NoUnmodeledTypes`).
- `CapabilityClassifier` detects requirement codes and never grants support.
- The engine version is `rules-engine-2`, and the capability bundle version is `initial-capabilities-v1`.
- The library has no package references. Architecture tests hold it to a framework type allowlist with no I/O, clock, randomness, or culture. Its internals are visible to `Grimoire.GameRules.Tests`.
- The committed seed (`src/catalog-seed/mtg`, refreshed 2026-11-27) holds 120,184 prints of 39,412 Oracle cards, 32,643 of them Commander-legal. A scratch scan on 2026-11-27 found that every print of an Oracle card agrees on name, layout, type line, mana cost, Oracle text, faces, power, toughness, keywords, and color identity. Of the Commander-legal cards, 31,457 have layout `normal`, 343 have no text, 10,510 carry reminder text, 14,854 refer to themselves as "this creature" and similar, and 2,239 by name.
- The server builds card facts from the featured print's stored payload (`CatalogDeckCards.Facts`). A pure seed reader can therefore produce the same facts from any print.

## Goals / Non-Goals

**Goals:**
- A pure, deterministic Oracle-text compiler: normalize, parse, lower, round trip, with closed outcomes and reasons.
- A starter grammar that reaches Complete for the cards the pattern providers and the basic-land derivation support. Together with the catalog-wide comparison against providers, that proves every stage end to end.
- Support evidence that tests both sides: goldens, rule-indexed engine template cases, and generated smoke scenarios, all run by the same code in tests and in the manifest regeneration.
- A committed, stack-free, byte-identical support manifest with seed and version pins.
- A first measured catalog-wide parse outcome, CI time, and manifest size, which are the roadmap's open figures.
- Checkpoint 1.

**Non-Goals:**
- Granting support from tiers, switching bundles, retiring providers, changing the capability bundle version, or editing its fixed copies. Those are entry 4a.
- Productions for the 113 exact-name cards, spells, activated abilities, nonbasic lands, multi-face layouts, or new engine behavior. Those are entries 4a, 4b, and the capability entries.
- The `Verified` tier and hand-written per-card scenarios. Those are entry 4a, for the 48 walk-fixture cards.
- Interaction-signature assertions in generated scenarios. Entry 4a adds them after `surface-card-interactions` lands.
- Server wiring, parsing at bundle build time, the overlay, OpenAPI, the frontend. Those are entries 4a and 5a.
- Any Comprehensive Rules text. Rules appear only as numbers (decision record 0002).

## Decisions

### Decision 1: Shadow Mode, With A Starter Grammar

The compiler runs in tests and in the manifest regeneration only. No production code path calls it. `CapabilityBundle`, `CapabilityRegistry`, the providers, the normalizer, and the server are not edited. The proof is the existing suite: the 24 seeded walks, the snapshot contract tests, and the public surface test pass unchanged.

The grammar ships with four text productions and three characteristic rules (Decision 6). They cover the four pattern provider families and the basic-land derivation, the cards the providers recognize by structure rather than by name. That gives the catalog-wide comparison hundreds of supported cards to compare at once, while the 113 exact-name cards stay with entry 4a, as the roadmap assigns. A framework-only change with no productions could not show its own comparison working. A grammar for all 113 cards would take 4a's work and its estimate.

### Decision 2: Where Things Live

| Path | Content | New Or Edited |
| --- | --- | --- |
| `src/backend/Grimoire.GameRules/Compilation/**` | Normalizer, tokens, templates, matcher, renderer, tree, lowering, outcomes, reason sets, grammar registry, versions. All `internal` | New |
| `tests/Grimoire.GameRules.Tests/Compilation/**` | Seed reader, goldens and their files, engine template cases, scenario harness, tier evaluation, manifest builder and checks | New |
| `tests/Grimoire.GameRules.Tests/CodeSets/CodeSetCatalog.cs` | Two new `CodeSet` entries | Edited (two lines) |
| `tests/Grimoire.Server.IntegrationTests/Catalog/CatalogCardFactsAgreementTests.cs` | Server facts against the shared fixture (no database) | New |
| `tests/Fixtures/catalog/card-facts-agreement/**` | Sample print payloads and their expected facts | New |
| `src/catalog-seed/mtg/rules_support_manifest.jsonl` | The support manifest | New |
| `docs/architecture.md`, `docs/development/development.md` | Rules-library paragraph; regeneration commands and the seed step | Edited |

- **Internal only.** Every new library type is `internal`. The tests see it through the existing `InternalsVisibleTo`. `PublicSurface.txt` does not change. Entry 4a makes the entry points public when the server needs them.
- **The library does no I/O.** The seed reader, goldens files, and the manifest writer live in the test project. They call the library as a pure function.
- **Why the manifest sits in the seed directory.** It is derived from the seed and pins the seed's digests. The image already copies the whole directory (`Dockerfile`, `COPY src/catalog-seed/mtg`), and `pnpm verify` hashes every file on both sides, so 4a can read it at run time with no build change. `catalog-seed-refresh` writes only its own four files into a scratch directory, so a refresh leaves the manifest stale, and the check then fails with the seed-mismatch message, which is the intended rule. Task 7.5 confirms the stack tests and `verify` accept the extra file.
- **Purity.** The compiler uses only types the library allowlist already admits. If implementation needs another framework type, the allowlist edit in `tests/Grimoire.GameRules.Tests/Architecture/PurityRules.cs` is in scope and named in the slice review.

### Decision 3: Normalization

Each face is normalized separately: the face's text for multi-face cards, the card's text otherwise. Absent text is the empty string.

1. **Self references.** These are replaced by a self token that keeps its printed form: whole-word, case-sensitive occurrences of the face name (or card name), and for a card with the Legendary supertype, the part of its name before the first `", "`. Longest match wins. "This creature", "this artifact", and similar phrases stay words. The `self` slot accepts them (Decision 4).
2. **Reminder text.** Every parenthesized segment is removed, together with the one space before it. A nested or unbalanced parenthesis fails the face (`malformed_text`).
3. **Whitespace.** Runs of spaces and tabs collapse to one space, each line is trimmed, and empty lines are dropped. A line is an ability line.
4. **Tokens.** These classes only, matched by explicit character classes:
   - `word`: ASCII letters, with internal apostrophes or hyphens;
   - `number`: ASCII digits;
   - `pt_change`: a signed number or X, a slash, and a signed number or X, such as `+1/+1`;
   - `symbol`: a brace group such as `{T}`, `{2}{G}`, or `{W/P}`, one token per brace pair;
   - `punctuation`: `.`, `,`, `:`, `;`, `"`, the em dash, the bullet, and the minus sign;
   - `self`;
   - `line_break`.

   Any other character, or an unbalanced brace, fails the face (`malformed_text`). Matching compares `ToLowerInvariant` forms. No regular expression is used.
5. **Offsets.** The normalizer keeps a map from every token to its UTF-16 start and end in the face's text as stored. Spans in the tree and the manifest use those offsets, which is what entry 5a's overlay needs.
6. **Symbology.** Tokenization is lexical, so the library needs no symbol table. A test reads `src/catalog-seed/mtg/symbology_seed.json` and checks two things: every listed symbol tokenizes as one symbol token, and every symbol token found in Commander-legal Oracle text is listed. That is the "existing symbology" check without I/O in the library.

### Decision 4: Grammar Formalism

- **Templates are data.** A production is a record: a stable identifier, a node kind, a template, a lowering kind, and a lowering function. A template is a sequence of literal tokens (written lowercase) and typed slots. The same template drives matching and rendering, so the round trip compares the text against the production's own definition, not against a copy of the input.
- **Slots form a closed set:**
  - `keyword`: one entry of the keyword table, Decision 6;
  - `keyword_list`: one or more keywords separated by `,` tokens;
  - `pt_change`: one `pt_change` token with integer parts;
  - `card_count`: `a card`, or a number word from `two` to `ten` followed by `cards`;
  - `self`: a self token, or `this` followed by the card's first permanent type in the order creature, artifact, enchantment.

  A slot that later grammars need is added by the change that needs it.
- **Matching.** Grammar `oracle-parser-1` is line level. Every production is tried, in declared order, against each whole ability line. Exactly one match makes a node. No match makes the line an unmapped span (`unmapped_span`). Two or more matches make it ambiguous (`ambiguous_production`, naming the productions), and none is chosen, as with provider conflicts. Finer units, such as sentences, are a later grammar's decision. For this grammar the smallest unmapped unit is a line.
- **Rendering.** Literals render as written, slots render from node fields, and the first letter of each line is capitalized. A self slot renders its recorded printed form.
- **Round trip.** The rendered token sequence of every line must equal the normalized sequence, compared ordinally on class and printed form, or the card gets `round_trip_mismatch`.

### Decision 5: The Tree

- A `CompiledCard` holds the Oracle ID, the parser version, the grammar digest, the outcome, the reasons, and one `CompiledFace` per face, each with its ability nodes in line order.
- **Node kinds form a closed set: `keyword`, `triggered`, `static`.** Later changes add `spell_effect`, `activated`, and `replacement` when their productions arrive.
- A node holds its production identifier, its kind, its span, its slot values, and either its lowered records or a not-lowerable marker. The marker carries the capability identifier from the committed taxonomy, or none.
- Every tree record is an `ICanonicalRecord`. The tree digest is `CanonicalHash.Compute("oracle-tree", tree)`. Tags `oracle-tree` and `oracle-grammar` are caller tags, not the library's reserved ones. No main requirement on hashing changes.

### Decision 6: The Starter Grammar

**Text productions.**

| Production | Kind | Template | Lowers To | Capability And Rule Anchors | Family Reproduced |
| --- | --- | --- | --- | --- | --- |
| `keyword.list` | keyword | `keyword_list` | `KeywordAbility(lowercase)` for each lowerable keyword; not lowerable for the rest | `cap.basic-combat-keywords` (702.3, 702.9, 702.17, 702.20) | `CombatKeywords` |
| `keyword.enchant-creature` | keyword | `enchant creature` | `AttachmentEffect("creature")` | `cap.simple-auras` (303.4) | `SimpleAuras` |
| `static.enchanted-creature-modifier` | static | `enchanted creature gets {pt_change} .`, `enchanted creature has {keyword} .`, or `enchanted creature gets {pt_change} and has {keyword} .`, with a lowerable keyword | `PowerToughnessModifierEffect("attached_host", "static", p, t)`; the keyword joins the card's one `KeywordModifierEffect` | `cap.simple-auras` (303.4) | `SimpleAuras` |
| `triggered.self-enters-draw` | triggered | `when {self} enters , draw {card_count} .` | `TriggeredAbility("enters_battlefield", "self", DrawCardsEffect(n, false, "controller", null))` | `cap.self-entry-triggers` (603.6a), `cap.fixed-card-draw` (121) | `EnterDrawTriggers` |

`static.enchanted-creature-modifier` declares its three template variants as one production, so the digest lists all three.

**Keyword table.** Lowerable: flying, reach, defender, vigilance, the keywords the engine executes today. Recognized but not lowerable:

| Keyword | Capability |
| --- | --- |
| first strike, double strike | `cap.first-and-double-strike` |
| deathtouch | `cap.deathtouch` |
| haste | `cap.haste` |
| trample | `cap.trample` |
| lifelink | `cap.lifelink` |
| menace | `cap.menace` |
| hexproof | `cap.hexproof-and-ward` |
| flash | `cap.flash-and-timing-permissions` |

Task 5.1 confirms each identifier against the committed taxonomy. A keyword with parameters (ward, protection, equip) is not in the table, and its line stays unmapped.

**Characteristic rules.** These are the card-level checks of `PermanentShape`, `CardShape`, and the basic-land derivation, stated once.

| Rule | Applies When | Lowers To |
| --- | --- | --- |
| `characteristic.creature-stats` | The card types include Creature and power and toughness are integers | `CreatureCharacteristicsEffect(power, toughness)` |
| `characteristic.basic-land-mana` | The Basic supertype, known produced colors, and empty normalized text | `TapFor` of each produced color, as the derivation builds it |
| `characteristic.permanent-card` | Layout `normal` or absent, card types only Artifact, Creature, and Enchantment, a printed mana cost, a single face | The capability's printed facts (`ProviderSupport.Supported`) |

Characteristics no rule models block lowering with `characteristic_not_modeled`. The detail names the characteristic and, where the taxonomy has one, the capability:

| Characteristic | Detail | Capability |
| --- | --- | --- |
| Legendary supertype | `supertype:Legendary` | none |
| Equipment subtype | `subtype:Equipment` | `cap.equipment` |
| Vehicle subtype | `subtype:Vehicle` | none |
| Fortification subtype | `subtype:Fortification` | none |
| Planeswalker card type | `card_type:Planeswalker` | `cap.planeswalkers` |
| Battle card type | `card_type:Battle` | none |
| Nonbasic land | `card_type:Land` | none |
| A permanent with no mana cost | `mana_cost` | none |
| Non-integer power or toughness | `power_toughness` | `cap.computed-amounts` |

Instants and sorceries have no characteristic blocker. Their lines are unmapped until spell productions arrive.

Rows with no capability are evidence for the checkpoints. The taxonomy has no legend-rule capability, and the engine has no legend rule. Commander singleton play makes the gap rare, but copies make it real. Task 7.8 counts the cards each blocker alone stops.

**Keyword facts.** The catalog's `keywords` list must equal the keywords the card's keyword nodes name, ignoring case and order, counting the enchant node as `Enchant`. Otherwise the card gets `keyword_facts_mismatch`. Today's `CombatKeywords` and `SimpleAuras` predicates check the same thing.

**Layouts.** Only `normal`, or an absent layout with a single face, is compiled. Any other layout fails with `unsupported_layout`: one Failed row per face, using the faces in `CardFaces` when present.

**Snapshot gate.** A snapshot the normalizer marks unsupported for anything but "not authored" fails with `catalog_facts_insufficient`. These are the snapshots `ProviderSupport.StructurallyAuthored` rejects.

### Decision 7: Lowering And Record Order

- Lowering builds one `CardCapability` with `ProviderSupport.Supported`, so its printed facts match a provider's.
- **Abilities**, in this order: keyword abilities, in the order of the catalog `keywords` list (as `CombatKeywords` does), then triggered abilities in line order, then the basic-land mana ability.
- **Effects**, in this order: `AttachmentEffect`, then power and toughness modifiers in line order, then one `KeywordModifierEffect` holding the distinct modifier keywords in line order, then `CreatureCharacteristicsEffect`.
- Records are compared by canonical encoding, where order counts. These orders are the providers' orders, so the 4a gate can be empty.
- The lowered capability passes through `CapabilityBundle.FromCapabilities`'s validation. A schema rejection gives `lowering_rejected`.

### Decision 8: Outcomes And Reason Sets

| Outcome | Meaning |
| --- | --- |
| Complete | Every face has a tree, every line is a node, every node lowers, no characteristic blocks, keyword facts agree, the round trip is equal, and the schema accepts the result |
| Partial | A tree exists, and at least one of those conditions fails |
| Failed | No tree: `unsupported_layout`, `catalog_facts_insufficient`, or `malformed_text` |

- **`CompilationReasons`** (`Compilation/CompilationReasons.cs`): `unsupported_layout`, `catalog_facts_insufficient`, `malformed_text`, `unmapped_span`, `ambiguous_production`, `not_lowerable`, `characteristic_not_modeled`, `keyword_facts_mismatch`, `lowering_rejected`, `round_trip_mismatch`.
- **`SupportTierReasons`** (`Compilation/SupportTierReasons.cs`): `not_complete`, `template_untested`, `scenario_cost_unpayable`, `scenario_action_unavailable`, `scenario_rules_error`, `scenario_effect_deferred`, `scenario_probe_unobserved`, `scenario_nondeterministic`.
- Both sets are added to `CodeSetCatalog`, so the existing closure, sink, and reachability tests hold them. Each member gets a test that produces it. None collides with an existing code (checked 2026-11-27).
- A reason carries its code, its span when it has one, its capability when it has one, and, for `characteristic_not_modeled` and `ambiguous_production`, its detail. Reasons sort by face, then span start, then code.

### Decision 9: Versions And Digests

- **Parser version:** `oracle-parser-1`. It covers the normalizer, matcher, renderer, and lowering code, and is bumped by hand.
- **Grammar digest:** `CanonicalHash.Compute("oracle-grammar", descriptors)`, over the ordered list of productions and characteristic rules. Each descriptor holds its identifier, its kind (`production` or `characteristic`), its node kind, its template variants as token lists, and its lowering kind. Adding, removing, reordering, or editing any of them changes the digest.
- **Oracle text digest:** lowercase SHA-256 of the face's stored text in UTF-8, so anyone can reproduce it.
- **Enforcement.** The manifest writer refuses to write when a row's tree digest or outcome changed for an unchanged text digest while the parser version and grammar digest are unchanged. A code change that alters compile output therefore cannot land without a version change. Tier-only changes are allowed, because tiers follow the evidence.
- **Nothing else moves.** Neither version enters `CapabilityBundle`, `RulesContract`, or session metadata in this change. The engine version and `initial-capabilities-v1` are unchanged.

### Decision 10: Support Evidence

- **Goldens.** There is one file per production or characteristic rule: `tests/Grimoire.GameRules.Tests/Compilation/Goldens/<id>.json`. Each case names its source (an Oracle ID from the seed, or `synthetic`) and holds the face text (or the card facts, for characteristic rules) and either the expected canonical tree (or records) or `rejected`. Each file has at least three accepted cases and at least one near miss, where a single extra or changed word must be rejected. `OracleGoldenTests` checks every case. `GRIMOIRE_ORACLE_GOLDENS_WRITE=1` rewrites the expected values for review, the pattern `DeckImportCorpusTests` uses.
- **Engine template cases.** `EngineTemplateCases` registers, per production or rule, pure cases that build a typed state holding the template's lowered records, apply legal actions, and assert the rule's effect:
  - `keyword.list`: a flyer cannot be blocked by a creature without flying or reach; reach blocks a flyer; a defender cannot attack; a vigilant attacker stays untapped.
  - `keyword.enchant-creature` and `static.enchanted-creature-modifier`: an Aura enters attached to the chosen creature and changes its power, toughness, and keywords.
  - `triggered.self-enters-draw`: the trigger goes on the stack when the permanent enters, and drawing follows.
  - The three characteristic rules: stats on the battlefield, mana from a basic, and a textless permanent resolving.

  Each case's test method carries entry 2's `[Rule]` attribute with its capability's anchors. A test asserts that every registered production and rule has at least one golden and one engine case.
- **Generated smoke scenarios.** For each Complete card, `GeneratedScenario` builds a synthetic four-seat game in seat 1's first main phase with priority and an empty stack. Seat 1 holds the card in hand and controls one untapped synthetic basic land per mana point: a land of the symbol's color for each colored symbol, and a Forest for each generic point. Its library holds 10 synthetic vanilla cards. For an Aura, seat 1 also controls a synthetic 2/2. The scenario uses only the compiled capability and synthetic helpers, never a provider record. It selects the published legal action that casts or plays the card, answers declared inputs from their published options in order, and passes priority, for at most 32 steps, until the stack is empty. Then it runs the probe of each lowered record kind:
  - characteristics are on the battlefield object;
  - each keyword is on the object;
  - an Aura is attached, and the host's power, toughness, and keywords changed;
  - the controller's hand grew by n and the library shrank by n;
  - the land's mana ability adds its color.

  The scenario fails with:
  - `scenario_rules_error` on any rules error;
  - `scenario_effect_deferred` on any deferred-effect event;
  - `scenario_cost_unpayable` when the cost has a symbol the harness cannot pay (hybrid, Phyrexian, X, snow);
  - `scenario_action_unavailable` when no legal action casts or plays the card;
  - `scenario_probe_unobserved` when a probe fails.

  It runs twice under the seed `generated-scenario:<oracle id>`. Different final state hashes fail with `scenario_nondeterministic`.
- **One code path.** The xUnit tests and the manifest builder call the same case runners, so a tier is computed from the evidence the tests run, not from xUnit results.
- **Tier.** A card is `covered` when it is Complete, every production and rule it uses has passing goldens and engine cases, and its scenario passes. Otherwise it is `not_supported`, with tier reasons.

### Decision 11: Seed Reader And Facts Agreement

- `CatalogSeedReader` streams `default_cards_seed.json.gz` (657 MB as JSON) through `GZipStream` and `Utf8JsonReader`, one print at a time. The Oracle ID is the print's `oracle_id`, or the first face's for a reversible card. The first print in file order supplies the facts.
- Every later print must agree on the fact fields, or the reader fails and names the card. The 2026-11-27 scan found no disagreement.
- Cards are kept when `legalities.commander` is `legal`, the filter of catalog-mode coverage.
- Facts map field for field as `CatalogDeckCards.Facts` maps a stored payload, with legalities included, and face names as the import derives them.
- **Agreement.** `tests/Fixtures/catalog/card-facts-agreement/payloads.json` holds about 12 print payloads taken unchanged from the committed seed: normal, Aura, basic, snow basic, split, transform, adventure, reversible, a `*` power card, a planeswalker, a battle, and a colorless card. `expected-facts.json` holds their facts in the member names of `CatalogCardFacts`.
  - `CatalogCardFactsAgreementTests` (server integration project, no database) maps each payload through `CatalogDeckCards.Facts` and the import's face-name derivation and compares the result with the expected file.
  - `CatalogSeedReaderTests` (rules tests) maps the same payloads through the seed reader and compares too.

  Drift on either side fails a test. Neither project references the other, which keeps `GameRulesReferenceBoundaryTests` true.

### Decision 12: The Support Manifest

- **Format.** JSON Lines. Each line is the canonical JSON (`CanonicalWriter.Write`) of one value, so bytes are stable, and the file ends with a newline.
  - Line 1, the header: `format` (`rules-support-manifest-v1`), `parserVersion`, `grammarDigest`, `seedCardsSha256`, `seedManifestSha256`, and `counts` (by outcome, tier, and comparison).
  - Then one row per face of every Commander-legal Oracle card, ordered by Oracle ID and then face: `oracleId`, `name`, `face`, `textSha256`, `outcome`, `reasons` (each with `code`, optional `start`, `end`, `capability`, and `detail`), `treeDigest`, `tier`, `tierReasons`, and `comparison`.
- **Size.** About 34,000 rows at about 200 bytes, roughly 7 MB, measured at task 7.4. Rows change only when a card's text, outcome, tree, tier, or comparison changes, so diffs stay reviewable.
- **Comparison.** For each card, the provider-built capability is computed: the record that `CapabilityBundle.Build(…, includeInitialCapabilities: true, …, DefaultProviders)` validates. Its canonical bytes are compared with the compiled capability's. The categories are `same`, `records_differ`, `provider_only`, `compiler_only`, and `neither`. Entry 4a's gate is "no `records_differ` or `provider_only` row".
- **Checks** (`SupportManifestTests`, one regeneration per test run, shared by the three facts):
  - `ManifestPinsTheCommittedSeed` gives the seed-mismatch message.
  - `ManifestPinsTheCurrentParserAndGrammar` gives the version-mismatch message.
  - `ManifestRegeneratesByteIdentically` gives a summary of changed rows by kind (tier gained, tier lost, outcome changed, tree changed, comparison changed) and the first 50 rows of each.
- **Regeneration.** Run the following, review the printed summary and the diff, and commit:

  ```bash
  GRIMOIRE_SUPPORT_MANIFEST_WRITE=1 dotnet test --project tests/Grimoire.GameRules.Tests -c Release --filter-class Grimoire.GameRules.Tests.Compilation.SupportManifestTests
  ```

  The summary also lists the reason codes, productions, and capabilities that block the most cards. That list is the catalog-wide diff the roadmap asks CI to report, and the auditor's first input.

### Decision 13: Reviewed Samples

For each production and characteristic rule, task 7.6 draws the sample the Behavioral Test Specification delta defines:
- every user when there are at most 25;
- otherwise 25 Complete users and 10 other users, ranked by `SeededRank.Compute(<production id>, oracle id)`;
- plus every matched staple and milestone-deck card, from the tracking data of entry 1.

An independent review lane, a subagent that did not write the grammar, checks each sampled card. It compares the tree, the spans, the round trip, and the lowered records with the card's Oracle text, and records a verdict and a note. The table goes into Implementation Evidence for the owner to approve with the change.
- **What a clean sample shows.** A clean 25-card sample bounds the misread rate among a production's Complete users at about 12 percent with 95 percent confidence (the rule of three). It is a check, not a proof. The other four defenses are the round trip, the goldens, the catalog-wide diff, and, from 4a, Verified walk cards.
- **When the sample finds a misread.** The grammar is fixed and the sample redrawn. A fix that changes the digest also changes the sample.

### Decision 14: Checkpoint 1

This change carries the first checkpoint (Common Rules, carriers). Its first apply task runs after entries 1 and 2 have archived, and records its result in a "Re-Plan Checkpoint" section of this design, which then holds the order until the next checkpoint.
1. **Ratios.** No framework or mechanic has landed, so their ratios are not applied. Entries 1 and 2 are structural (estimates 5 and 3). Since two structural entries have landed, the structural ratio is computed. It is the actual points over 8, from their Implementation Evidence. It scales the structural estimates of the entries not yet proposed: 4a (8), 4b (5), 5a (8), and 13 (5). Each is snapped to the Decision 8 scale, and a tie snaps to the higher value. Entry 3's own 13 is not rescaled.
2. **Mappings.** The D5 and deck-map corrections that entries 1 and 2 recorded are folded in through the tracking requirement of entry 1. That means updating the data under `scripts/rules-coverage/data/`, rerunning `rank` and `deck` twice with byte-identical output, and committing inputs, pins, and outputs together. With no corrections, nothing is written.
3. **Order.** Structural points are outside the cumulative totals, so the order changes only through corrections. The recorded order is the roadmap's, unless step 2 moved a capability.

The comparison between parser-derived requirements and D5 (task 7.8) is new evidence. It is folded in at checkpoint 2, which entry 4a carries.

### Decision 15: Sequencing And Overlap

- **Entries 1 and 2 first.** Task 1.2 confirms both have archived. Engine template cases use entry 2's `[Rule]` attribute and its anchor check; the samples and the D5 comparison read entry 1's data. If either renamed a file or attribute at apply, this change follows the synced main spec.
- **`surface-card-interactions` (entry 4).** Entries run one at a time in roadmap order, so this change lands first.
  - The only shared file is `CodeSetCatalog.cs`, where both add `CodeSet` entries; surface rebases onto this change's two lines.
  - This change adds no event type, no `AppendEvent` call site, and no effect or ability kind, so surface's Decision 9 inventory is unchanged.
  - Generated scenarios assert state, not event types, so surface's new events do not touch them.
  - Surface's version bump does not change the manifest unless a scenario breaks, and the check would then show it.
  - If the owner ever runs the two side by side, which the roadmap allows for entries 2 and 3, ownership is: this change owns `Compilation/**`, the manifest, the fixtures, and its two `CodeSetCatalog.cs` lines; surface owns the rest of the library.
- **What entry 4a inherits.** It inherits:
  - the gate list (`records_differ` and `provider_only` rows);
  - public entry points;
  - the `Verified` tier;
  - signature and caused-event assertions in generated scenarios;
  - the bundle version digest;
  - server reading of the manifest;
  - productions for the 113 exact-name cards.

### Decision 16: Slices And Ownership

One contributor works at a time, and the orchestrator commits. Each slice compiles, passes `dotnet test` for the library tests (and the server integration test where touched), gets an independent implementation review, and is committed with its tasks checked.

| Slice | Content | Writes |
| --- | --- | --- |
| A | Seed reader, facts agreement fixture and both tests, normalizer, tokens, offsets, symbology check, reason sets in `CodeSetCatalog` | `Compilation/**` (library and tests), `CodeSetCatalog.cs`, the server integration test, `tests/Fixtures/catalog/card-facts-agreement/**` |
| B | Templates, slots, matcher, renderer, round trip, tree, grammar registry and digest, parser version, the four productions, their goldens | `Compilation/**` |
| C | Characteristic rules, lowering and record order, outcomes, the comparison with providers, characteristic goldens | `Compilation/**` |
| D | Engine template cases, generated scenarios, probes, tier evaluation | `tests/Grimoire.GameRules.Tests/Compilation/**` |
| E | Manifest builder, checks, writer guard, summary, committed manifest, documentation, evidence | `Compilation/**` tests, the manifest, the two docs |

### Decision 17: Validation And Evidence

- **Validation.** `pnpm validate` must pass before handoff, along with `pnpm check:naming`, `pnpm run check:docs`, `pnpm run check:openspec`, and `pnpm exec openspec validate compile-cards-from-oracle-text --strict`. All tests run in the `grimoire-validate` scope or with no stack. Nothing touches `grimoire-app`.
- **No-change proof.** The 24 walks pass with their committed hashes. The snapshot contract tests still read `rules-engine-2` and `initial-capabilities-v1`. `PublicSurface.txt` is unchanged. The explicit performance command's p95 values are recorded with machine load.
- **Implementation Evidence** records the eight items of area 15:
  1. Estimate: 13.
  2. Actual points in hindsight, and the commit count.
  3. Capabilities added, split, or found unneeded; none is expected, and the no-capability blockers are listed.
  4. D5 and deck-map corrections: none here; the D5 comparison goes to checkpoint 2.
  5. Staples and decks, predicted against actual: 82 unlocked, no deck, and no support change.
  6. Performance: p95 values, plus the Release wall time of `SupportManifestTests` and of the generated scenarios.
  7. The four productions and three rules, the samples, and the would-be Covered counts.
  8. Walks, AI, and fingerprints: unchanged.
- **Catalog-wide results.** Also recorded:
  - outcome counts;
  - the top blockers;
  - the comparison counts, with the full `records_differ` and `provider_only` lists;
  - the outcomes of the 48 walk-fixture cards;
  - manifest size.
- **CI time.** If `SupportManifestTests` takes more than 120 seconds in Release on the development machine, the evidence flags it, and checkpoint 2 decides whether to move it to its own CI step.

## Risks / Trade-offs

- **Misparse.** A production that round-trips while meaning something else. The round trip, goldens with near misses, the sample, and the catalog-wide diff narrow it; 0005's residual risk remains and is visible per row.
- **Line-level grammar.** Spans are whole lines in this grammar, so the overlay shows coarse spans until a later grammar refines them. Accepted for M0.
- **CI time.** Reading the 62 MB gzip seed and running a few hundred scenarios adds to every `dotnet test`. It is measured here, with the 120-second flag.
- **Manifest churn.** About 7 MB committed, regenerated on every grammar change and seed refresh. Rows are stable for unchanged cards. The refresh guide gains the step.
- **Generated scenarios prove execution, not meaning.** They show the engine runs what was parsed. The defenses for the parse itself are the round trip, goldens, and samples.
- **Seed and server facts drift.** The agreement fixture covers the mapping. The full seed is checked only for print agreement.
- **Harness payability.** Cards with hybrid, Phyrexian, X, or snow costs are not Covered until the harness pays those symbols. They are listed by reason, not hidden.

## Migration Plan

Nothing migrates. The change adds code, tests, fixtures, a data file, and documentation. Rolling back is reverting its commits. No stored data, replay, or session changes.

## Re-Plan Checkpoint

Filled by task 2.5 at apply.

## Resolved Questions

- **Manifest location.** `src/catalog-seed/mtg/rules_support_manifest.jsonl` (Decision 2).
- **Grammar formalism.** Data templates over closed token classes, line level, ordered, no winner on ambiguity (Decision 4).
- **Node set.** `keyword`, `triggered`, `static` in this change (Decision 5).
- **Sample size.** 25 Complete users plus 10 others, plus matched staples and milestone-deck cards (Decision 13).
- **Who reviews samples.** An independent review lane, approved by the owner with the change (Decision 13). The owner may instead review the tables personally at the approval gate.
- **Hash domains.** Caller tags `oracle-grammar` and `oracle-tree`; no reserved tag added (Decision 5).

## Plan Review Evidence

Recorded by task 1.3.

## Implementation Evidence

Recorded by tasks 3 to 8.
