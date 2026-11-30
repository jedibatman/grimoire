## Context

TL;DR: build the Oracle-text compiler and its support evidence in shadow mode. A pure compiler in the rules library turns each card's Oracle text into a tree with spans, lowers it to today's closed records, and proves a round trip. A starter grammar covers the four pattern provider families and basic lands. Every production and characteristic rule has goldens and rule-indexed engine cases, and every Complete card gets a generated engine scenario. A committed manifest records each Commander-legal face's outcome, tier, and comparison with the provider-built record. Nothing grants support: bundles, versions, walks, and games are unchanged. The change also carries roadmap checkpoint 1.

**Where this sits.** Roadmap entry 3 of M0 in `openspec/changes/archive/2026-11-27-analyze-rules-engine-architecture/analysis/target-architecture.md` (Roadmap Table, Effects Table row 3, Entry Notes 3, area 10). Decision record 0005 accepted parser-based support and its residual risk. Prerequisites: entry 1 (`promote-rules-coverage-tracking`) and entry 2 (`index-rules-tests-by-number`). Entry 4a (`switch-bundles-to-compiled-cards`) consumes this change's output.

**Today (read on 2026-11-27 at `e39c6135`).**
- `CapabilityBundle.Build` (`Capabilities/CapabilityBundle.Build.cs`) supports basic lands with known colors directly. Every other card goes through `CapabilityRegistry.DefaultProviders`: 15 providers in a fixed order, where a conflict makes the card unsupported. Eleven are exact-name tables, 113 cards in all: `InitialCapabilities` matches by name alone, and the other ten also match the exact printed shape and whole Oracle text (`ProviderSupport.CardShape`). Four are pattern providers in `Providers/PatternProviders.cs`: `SimpleAuras`, `EnterDrawTriggers`, `OrdinaryPermanents`, and `CombatKeywords`. The last three exclude legendary cards and the subtypes Aura, Equipment, Fortification, and Vehicle (`PermanentShape.NoUnmodeledTypes`). `SimpleAuras` does not call that check: it requires the single card type Enchantment, the Aura subtype, and no keyword but Enchant, so it admits a legendary Aura.
- `CapabilityClassifier` detects requirement codes and never grants support.
- The engine version is `rules-engine-2`, and the capability bundle version is `initial-capabilities-v1`.
- The library has no package references. Architecture tests hold it to a framework type allowlist with no I/O, clock, randomness, or culture. Its internals are visible to `Grimoire.GameRules.Tests`.
- The committed seed (`src/catalog-seed/mtg`, refreshed 2026-11-27) holds 120,184 prints of 39,412 Oracle cards, 32,643 of them Commander-legal. A scratch scan on 2026-11-27 found that every print of an Oracle card agrees on name, layout, type line, mana cost, Oracle text, faces, power, toughness, keywords, and color identity. Prints do not all agree on legalities: 4,228 pairs of prints differ on `oldschool`, and none on `commander`. The import skips a print with no top-level `oracle_id` (`CatalogCardStreamProcessor.cs`). Of the Commander-legal cards, 31,457 have layout `normal`, 343 have no text, 10,510 carry reminder text, 14,854 refer to themselves as "this creature" and similar, and 2,239 by name.
- The server builds card facts from the featured print's stored payload (`CatalogDeckCards.Facts`). A pure seed reader can therefore produce the same facts from any print.
- `CardSnapshotNormalizer` trims each line of the facts' Oracle text when it builds a snapshot (`NormalizeRulesText`), so a snapshot's text is not always the stored text. Spans and text digests in this change are taken over the stored facts text (`CatalogCardFacts.OracleText`, or the face's `OracleText`), never the snapshot's.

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
| `src/backend/Grimoire.GameRules/Compilation/**` | Normalizer, tokens, templates, matcher, renderer, tree, lowering, outcomes, both reason sets, tier evaluation, grammar registry, versions. All `internal` | New |
| `tests/Grimoire.GameRules.Tests/Compilation/**` | Seed reader, goldens and their files, engine template cases, scenario harness, manifest builder and checks | New |
| `tests/Grimoire.GameRules.Tests/CodeSets/CodeSetCatalog.cs` | Two new `CodeSet` entries in `All`, and `KnownUnproduced` entries for members not yet produced (Decision 8) | Edited |
| `tests/Grimoire.GameRules.Tests/Engine/Foundation/FoundationRecordTests.cs` | The two sets added to the hand-written list in `CodeSetsAreOrdinalSnakeCaseAndMatchTheirConstants` | Edited |
| `tests/Grimoire.GameRules.Tests/Architecture/PurityRules.cs` | Only if the compiler needs a framework type the allowlist lacks | Edited only if needed |
| `scripts/rules-coverage/data/**` | Checkpoint 1's mapping corrections, under entry 1's tracking requirement | Edited only if task 2.3 folds one in |
| `tests/Grimoire.Server.IntegrationTests/Catalog/CatalogCardFactsAgreementTests.cs` | Server facts against the shared fixture (no database) | New |
| `tests/Fixtures/catalog/card-facts-agreement/**` | Sample print payloads and their expected facts | New |
| `src/catalog-seed/mtg/rules_support_manifest.jsonl` | The support manifest | New |
| `scripts/stack/stack.test.mjs` | The seed directory's pinned file list gains the manifest (found by task 7.5) | Edited |
| `docs/architecture.md`, `docs/development/development.md` | Rules-library paragraph and the `src/catalog-seed/mtg` line (it now holds a derived manifest too); regeneration commands and the seed step | Edited |

- **Internal only.** Every new library type is `internal`. The tests see it through the existing `InternalsVisibleTo`. `PublicSurface.txt` does not change. Entry 4a makes the entry points public when the server needs them.
- **The library does no I/O.** The seed reader, goldens files, and the manifest writer live in the test project. They call the library as a pure function.
- **Why the manifest sits in the seed directory.** It is derived from the seed and pins the seed's digests. The image already copies the whole directory (`Dockerfile`, `COPY src/catalog-seed/mtg`), and `pnpm verify` hashes every file on both sides, so 4a can read it at run time with no build change. `catalog-seed-refresh` writes only its own four files into a scratch directory, so a refresh leaves the manifest stale, and the check then fails with the seed-mismatch message, which is the intended rule. Task 7.5 confirms the stack tests and `verify` accept the extra file.
- **Purity.** The compiler uses only types the library allowlist already admits. If implementation needs another framework type, the allowlist edit in `tests/Grimoire.GameRules.Tests/Architecture/PurityRules.cs` is in scope and named in the slice review.

### Decision 3: Normalization

The compiler's input is a card's `CatalogCardFacts`. It derives the snapshot the providers see through the existing `CardSnapshotNormalizer.Normalize(facts)` for the characteristic rules, gates, and lowering, and reads Oracle text from the facts themselves. Each face is normalized separately: the face's text for multi-face cards, the card's text otherwise. The input is the text as the catalog facts store it (`CatalogCardFacts.OracleText` or the face's `OracleText`), not the snapshot's line-trimmed copy; the 2026-11-30 recheck found no Commander-legal line that trimming changes, so the two agree on today's seed. Absent text is the empty string.

1. **Self references.** These are replaced by a self token that keeps its printed form: whole-word, case-sensitive occurrences of the face name (or card name), and for a card with the Legendary supertype, the part of its name before the first `", "`. Longest match wins. A possessive ending right after a self token (`'s`, or `'` alone) becomes its own `possessive` token. "This creature", "this artifact", and similar phrases stay word tokens; the `self` slot accepts them and records them as words (Decision 4).
2. **Reminder text.** Every parenthesized segment is removed, together with the one space before it. A nested or unbalanced parenthesis fails the face (`malformed_text`). The 2026-11-27 scan found none in Commander-legal text.
3. **Whitespace.** Runs of spaces and tabs collapse to one space, each line is trimmed, and empty lines are dropped. A line is an ability line.
4. **Tokens.** These classes only, matched by explicit character tests (`char.IsLetter`, `char.IsAsciiDigit`, and `char.GetUnicodeCategory`, all culture-free):
   - `word`: one or more letters of any script, with internal apostrophes or hyphens, so `Dáin` and `Óin` are words;
   - `number`: ASCII digits;
   - `pt_change`: an optionally signed number or X, a slash, and an optionally signed number or X, such as `+1/+1`, `-6/-0`, or `2/2`. Tokenizing is longest match: at a sign, digit, or `X` the tokenizer tries `pt_change` first and falls back to `number`, `word`, or `punctuation` (the 2026-11-30 scan found every power and toughness change both signed or both unsigned, none next to a letter or another `/`);
   - `symbol`: a brace group such as `{T}`, `{2}{G}`, or `{W/P}`, one token per brace pair;
   - `punctuation`: any single character in a Unicode punctuation or symbol category outside a brace group, one token per character, such as `.`, `,`, `:`, `"`, `+`, `/`, `!`, `?`, `|`, `&`, `[`, `]`, the em dash, the bullet, and the minus sign;
   - `self` and `possessive`;
   - `other`: any remaining character that is not a control character, such as a no-break space, a combining mark, or `½`, one token per character. No production accepts it, so its line stays unmapped;
   - `line_break`.

   Only a control character other than a line break or tab, an unbalanced or nested parenthesis, or an unbalanced or nested brace, including a brace group that spans a line break or a parenthesis, fails the face (`malformed_text`). That admits every character in Commander-legal text (rechecked 2026-11-30), including what an ASCII-only class set would fail: loyalty costs such as `[−2]` and `+1:`, "and/or", unsigned power and toughness such as `2/2`, possessives after a name, `!`, `?`, `|`, and accented names. The one card with superscript digits prints them only in reminder text, which is removed, so today's seed has no `other` token; a synthetic test covers the class. Matching compares `ToLowerInvariant` forms. No regular expression is used.
5. **Offsets.** The normalizer keeps a map from every token to its UTF-16 start and end in the face's stored text. Spans in the tree and the manifest use those offsets, which is what entry 5a's overlay needs.
6. **Symbology.** Tokenization is lexical, so the library needs no symbol table. A test reads `src/catalog-seed/mtg/symbology_seed.json` and checks two things: every listed symbol tokenizes as one symbol token, and every symbol token found in Commander-legal Oracle text is listed. That is the "existing symbology" check without I/O in the library.

### Decision 4: Grammar Formalism

- **Templates are data.** A production is a record: a stable identifier, a node kind, a template, and a lowering kind from a closed enumeration. A template is a sequence of literal tokens and typed slots. A literal is written in its printed case: words mid-sentence in lowercase, a word that opens an effect after a cost's `:` capitalized (`Add`), and brace symbols in uppercase (`{T}`). Matching compares lowercased forms; rendering writes the literal as written. The same template drives matching and rendering, so the round trip compares the text against the production's own definition, not against a copy of the input.
- **Lowering is code, not data.** The registry is a static, ordered `ImmutableArray` of these records with no delegates in it (`PurityRules` flags a static field of plain array type). One `switch` over the lowering kind calls each kind's lowering method. That keeps the registry inside the static-state rule of the purity tests (`PurityRules.cs`), which admits immutable static data but not stored functions.
- **Slots form a closed set:**
  - `keyword`: one entry of the keyword table, Decision 6;
  - `keyword_list`: one or more keywords separated by `,` tokens;
  - `pt_change`: one `pt_change` token. The node keeps its printed text, so `-6/-0` and `+2/+0` render back as printed, and lowering parses each part as an optionally signed integer. An `X` part makes the slot not lowerable, naming `cap.computed-amounts`;
  - `card_count`: `a card`, or a number word from `two` to `ten` followed by `cards`;
  - `mana_symbol`: one brace symbol for a single color or colorless, `{W}`, `{U}`, `{B}`, `{R}`, `{G}`, or `{C}`, kept in its printed form;
  - `self`: a self token, or the word `this` followed by the word for the card's first permanent type in the order creature, artifact, enchantment. The node records which form matched and its printed words.

  A slot that later grammars need is added by the change that needs it.
- **Matching.** Grammar `oracle-parser-1` is line level. Every production is tried, in declared order, against each whole ability line. Exactly one match makes a node. No match makes the line an unmapped span (`unmapped_span`). Two or more matches make it ambiguous (`ambiguous_production`, naming the productions), and none is chosen, as with provider conflicts. Finer units, such as sentences, are a later grammar's decision. For this grammar the smallest unmapped unit is a line.
- **Rendering.** Literals render as written, slots render the printed forms recorded in node fields, and the first letter character of each line is capitalized (a line opening with `{T}` is unchanged). A self slot renders its recorded printed form.
- **Round trip.** The rendered token sequence of every line must equal the normalized sequence, compared ordinally on class and printed form, or the card gets `round_trip_mismatch`.

### Decision 5: The Tree

- A `CompiledCard` holds the Oracle ID, the parser version, the grammar digest, the outcome, the reasons, and one `CompiledFace` per face, each with its ability nodes in line order.
- **Node kinds form a closed set: `keyword`, `triggered`, `static`, and `characteristic` (a line a characteristic rule claims, Decision 6).** Later changes add `spell_effect`, `activated`, and `replacement` when their productions arrive.
- A node holds its production or characteristic rule identifier, its kind, its span, its slot values, and either its lowered records or a not-lowerable marker. The marker carries each capability identifier the node waits for from the committed taxonomy, distinct and in line order ("Flying, haste, trample" waits for two), or none. The card gets one `not_lowerable` reason per capability, or one with no capability.
- Every tree record is an `ICanonicalRecord`. A face's tree digest is `CanonicalHash.OfRecord("oracle-tree", face)`, the internal overload for records. Tags `oracle-tree`, `oracle-grammar`, `oracle-text`, and `oracle-input` are caller tags, not the library's reserved ones (`state`, `event`, `bundle`, `shuffle`, `rank`). The compilation layer uses them as a caller would: `CanonicalHash.ReservedTags` and its vector test are unchanged, and no main requirement on hashing changes.

### Decision 6: The Starter Grammar

**Text productions.**

| Production | Kind | Template | Lowers To | Capability And Rule Anchors | Family Reproduced |
| --- | --- | --- | --- | --- | --- |
| `keyword.list` | keyword | `keyword_list` | `KeywordAbility(lowercase)` for each keyword when all are lowerable; otherwise the node is not lowerable, naming the capabilities of the rest | `cap.basic-combat-keywords` (702.3, 702.9, 702.17, 702.20) | `CombatKeywords` |
| `keyword.enchant-creature` | keyword | `enchant creature` | `AttachmentEffect("creature")` | `cap.simple-auras` (303.4) | `SimpleAuras` |
| `static.enchanted-creature-modifier` | static | `enchanted creature gets {pt_change} .`, `enchanted creature has {keyword} .`, or `enchanted creature gets {pt_change} and has {keyword} .` | `PowerToughnessModifierEffect("attached_host", "static", p, t)`; the keyword joins the card's one `KeywordModifierEffect` | `cap.simple-auras` (303.4) | `SimpleAuras` |
| `triggered.self-enters-draw` | triggered | `when {self} enters , draw {card_count} .` | `TriggeredAbility("enters_battlefield", "self", DrawCardsEffect(n, false, "controller", null))` | `cap.self-entry-triggers` (603.6a), `cap.fixed-card-draw` (121) | `EnterDrawTriggers` |

`static.enchanted-creature-modifier` declares its three template variants as one production, so the digest lists all three. Its `keyword` slot accepts any keyword in the table. A keyword that is not lowerable, such as "has haste", makes the node recognized but not lowerable, naming that keyword's capability, which is how today's `SimpleAuras` declines the same card.

**Keyword table.** Lowerable: flying, reach, defender, vigilance, the keywords the engine executes today (`CapabilitySchema.CombatKeywords`). Recognized but not lowerable:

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
| indestructible | `cap.indestructible` |

A test reads the committed taxonomy and checks that every capability identifier named by a production, a characteristic rule, the keyword table, or the blocker table exists in it (task 4.3). Indestructible is present in the taxonomy and the library has an `IndestructibleEffect`, but no pattern provider produces it; only three exact-name bridge lands do. Lowering it here would add `compiler_only` rows with no engine template case behind them, so it stays recognized but not lowerable until entry 4a reproduces those lands. A keyword with parameters (ward, protection, equip) is not in the table, and its line stays unmapped.

**Characteristic rules.** These are the card-level checks of `PermanentShape`, `CardShape`, and the basic-land derivation, stated once. Each names the present capability whose behavior it lowers to, so its engine cases carry that capability's anchors.

| Rule | Applies When | Lowers To | Capability And Rule Anchors |
| --- | --- | --- | --- |
| `characteristic.creature-stats` | The card types include Creature and power and toughness are integers | `CreatureCharacteristicsEffect(power, toughness)` | `cap.basic-casting-and-costs` (601, 202) |
| `characteristic.basic-land-mana` | The Basic supertype, known produced colors, and normalized text that is empty or exactly one line matching the template `{T} : Add {mana_symbol} .` whose symbol is its one produced color, as Wastes prints `{T}: Add {C}.` | One `TapFor` over the produced colors, exactly as `CapabilityBundle.FromSnapshot` builds it | `cap.mana-abilities` (605, 106) |
| `characteristic.permanent-card` | Layout `normal` or absent, card types only Artifact, Creature, and Enchantment, a printed mana cost, a single face | The capability's printed facts (`ProviderSupport.Supported`) | `cap.basic-casting-and-costs` (601, 202) |

A line that a characteristic rule claims, today only the Wastes-style mana line, becomes a node of kind `characteristic` naming the rule. Claims are checked before the productions, and a claimed line is not offered to them, so it cannot be ambiguous with a production. The claimed node carries no records of its own: the rule emits the card's single `TapFor` once, and the node refers to it, so Wastes lowers to one mana ability. It counts as in a node and renders back through the rule's template, so the round trip covers it.

Characteristics no rule models block lowering with `characteristic_not_modeled`. The detail names the characteristic and, where the taxonomy has one, the capability. Any card type not listed here and not modeled (Artifact, Creature, Enchantment, Instant, Sorcery, or a basic Land), such as Kindred, blocks with the detail `card_type:<type>` and no capability.

| Characteristic | Detail | Capability |
| --- | --- | --- |
| Legendary supertype, except on an Aura, which `SimpleAuras` admits today | `supertype:Legendary` | none |
| Equipment subtype | `subtype:Equipment` | `cap.equipment` |
| Vehicle subtype | `subtype:Vehicle` | none |
| Fortification subtype | `subtype:Fortification` | none |
| Planeswalker card type | `card_type:Planeswalker` | `cap.planeswalkers` |
| Battle card type | `card_type:Battle` | none |
| Nonbasic land | `card_type:Land` | none |
| A nonland permanent with no mana cost | `mana_cost` | none |
| Non-integer power or toughness | `power_toughness` | `cap.computed-amounts` |

Instants and sorceries have no characteristic blocker. Their lines are unmapped until spell productions arrive.

Rows with no capability are evidence for the checkpoints. The taxonomy has no legend-rule capability, and the engine has no legend rule. Commander singleton play makes the gap rare, but copies make it real. Task 7.7 counts the cards each blocker alone stops.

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

- Both sets follow the existing pattern: an `internal static` class whose members are `public const string` fields, because `CodeSet.Constants` reflects public constants only.
- **`CompilationReasons`** (`Compilation/CompilationReasons.cs`): `unsupported_layout`, `catalog_facts_insufficient`, `malformed_text`, `unmapped_span`, `ambiguous_production`, `not_lowerable`, `characteristic_not_modeled`, `keyword_facts_mismatch`, `lowering_rejected`, `round_trip_mismatch`.
- **`SupportTierReasons`** (`Compilation/SupportTierReasons.cs`): `not_complete`, `template_untested`, `scenario_cost_unpayable`, `scenario_action_unavailable`, `scenario_rules_error`, `scenario_effect_deferred`, `scenario_probe_unobserved`, `scenario_nondeterministic`.
- **Tier evaluation is in the library.** `CodeSetClosureTests.EveryCodeHasAnEmissionSiteInTheLibrary` scans library files only, so every tier code needs a library emission site. `SupportTiers.Evaluate(compiledCard, untestedTemplates, scenarioResult)` (`Compilation/SupportTiers.cs`) is a pure function that returns the tier and its reasons. The scenario harness in the tests reports its result as a closed library enumeration, `GeneratedScenarioResult` (`Passed`, `CostUnpayable`, `ActionUnavailable`, `RulesError`, `EffectDeferred`, `ProbeUnobserved`, `Nondeterministic`), and only `SupportTiers` maps it to a code. A tier reason carries its code and, for `template_untested`, the production or rule it names as its detail, one reason per untested template the card uses; tier reasons sort by code, then detail.
- Both sets are added to `CodeSetCatalog.All`, so the existing closure, sink, and reachability tests hold them, and to the hand-written list in `FoundationRecordTests.CodeSetsAreOrdinalSnakeCaseAndMatchTheirConstants`. Each member gets a test that produces it. None collides with an existing code (checked 2026-11-27).
- **Staging.** Slice A declares both sets in full. `KnownUnproduced` admits only a member with neither a library emission site nor a producing test (`KnownUnproducedCodesAreStillInTheirSetsAndStillUnproduced`), so each member's emission site and its producing test land in the same slice. Until then the member is listed in `CodeSetCatalog.KnownUnproduced` with a comment naming that slice, and that slice removes it. Slice E confirms the list is back to empty, as it is today.
- A reason carries its code, its span when it has one, its capability when it has one, and, for `characteristic_not_modeled` and `ambiguous_production`, its detail. Reasons sort by face, then span start (none first), then code, then capability and detail.

### Decision 9: Versions And Digests

- **Parser version:** `oracle-parser-1`. It covers the normalizer, matcher, renderer, and lowering code, and is bumped by hand.
- **Grammar digest:** `CanonicalHash.OfRecord("oracle-grammar", grammar)`, where `grammar` is a canonical record holding the ordered list of productions and characteristic rules. Each descriptor holds its identifier, its kind (`production` or `characteristic`), its node kind, its template variants as token lists, its lowering kind, and its capabilities. The grammar record also holds the keyword table, each entry with its lowerability and capability, and the blocker table of Decision 6, each row with its detail and capability. Adding, removing, reordering, or editing any of them changes the digest.
- **Text digest:** `CanonicalHash.Compute("oracle-text", <the face's stored text as a string value>)`. The main spec requires the rules library to compute every hash under `canonical-json-sha256-v1` with a domain tag, so the library does not compute a raw SHA-256. The seed-file pins in the header stay raw SHA-256: the test project computes them over files, as the seed manifest does.
- **Input digest:** `CanonicalHash.OfRecord("oracle-input", inputs)`, where `inputs` is a canonical record holding the card's `CatalogCardSnapshot` (already an `ICanonicalRecord`) and its stored Oracle texts, card and faces. Together they hold every fact the compiler reads, including those `ProviderSupport.Supported` copies into printed facts, such as color identity. The snapshot also carries legalities, which the compiler does not read; a legality-only change therefore changes the input digest, which only relaxes the guard for that card.
- **Enforcement.** The manifest writer refuses to write when a card's tree digests or outcome changed for an unchanged input digest while the parser version and grammar digest are unchanged. A code change that alters compile output therefore cannot land without a version change, while a seed refresh that changes keywords, types, power, toughness, or layout but not text regenerates freely. Tier-only and comparison-only changes are allowed, because tiers follow the evidence and the comparison follows the providers.
- **Nothing else moves.** Neither version enters `CapabilityBundle`, `RulesContract`, or session metadata in this change. The engine version and `initial-capabilities-v1` are unchanged.

### Decision 10: Support Evidence

- **Goldens.** There is one file per production or characteristic rule: `tests/Grimoire.GameRules.Tests/Compilation/Goldens/<id>.json`. Each case names its source (an Oracle ID from the seed, or `synthetic`) and holds one ability line of the face text with reminder text removed, with the card's name and type line (or the card facts, for characteristic rules) and either the expected canonical tree (or records) or `rejected`. Each file has at least three accepted cases and at least one near miss, where a single extra or changed word must be rejected. `OracleGoldenTests` checks every case. `GRIMOIRE_ORACLE_GOLDENS_WRITE=1` rewrites the expected values for review, the pattern `DeckImportCorpusTests` uses.
- **Engine template cases.** `EngineTemplateCases` registers, per production or rule, pure cases that build a typed state holding the template's lowered records, apply legal actions, and assert the rule's effect:
  - `keyword.list`: a flyer cannot be blocked by a creature without flying or reach; reach blocks a flyer; a defender cannot attack; a vigilant attacker stays untapped.
  - `keyword.enchant-creature` and `static.enchanted-creature-modifier`: an Aura enters attached to the chosen creature and changes its power, toughness, and keywords.
  - `triggered.self-enters-draw`: the trigger goes on the stack when the permanent enters, and drawing follows.
  - The three characteristic rules: stats on the battlefield, mana from a basic, and a textless permanent resolving.

  Each case's test method carries entry 2's `[Rule]` attribute with its production's or rule's capability anchors (Decision 6). A test asserts that every registered production and rule has at least one golden and one engine case, and a reflection test asserts that each registered case's method declares every anchor of each of its capabilities.
- **Generated smoke scenarios.** For each Complete card, `GeneratedScenario` builds a synthetic four-seat game in seat 1's first main phase with priority and an empty stack. Its library holds 10 synthetic vanilla cards. The scenario uses only the compiled capability and synthetic helpers, never a provider record.
  - **Mana.** Casting needs the mana already in the pool (`GameState.Casting.cs`, `GameState.Costs.cs`), and mana abilities are separate `activate_mana_ability` actions. So seat 1 controls one untapped synthetic source per mana point, each a land whose synthetic capability is `TapFor` of one mana: a basic of the symbol's color for each colored symbol, and a synthetic colorless source, `TapFor(Mana("C"))`, for each generic point and each `{C}`. A synthetic source keeps the harness independent of any real card's compiled record. The harness first activates each source's published `activate_mana_ability` action, then looks for the cast.
  - **Targets.** For an Aura, seat 1 also controls a synthetic creature with power 2 and toughness 2 or 1 minus the Aura's toughness change, whichever is larger, so a host survives an Aura such as Dead Weight. The harness picks the published cast action, which carries one target in its identifier, that names that creature.
  - **Steps.** It selects the published legal action that casts or plays the card, answers declared inputs from their published options in order, and passes priority, for at most 32 steps, until the stack is empty. It records seat 1's hand and library sizes right after the card leaves the hand, as the draw probe's baseline.
  - **Probes**, one per lowered record kind:
    - characteristics are on the battlefield object;
    - each keyword is on the object;
    - an Aura is attached, and the host's power and toughness changed by the declared amounts and it has the declared keywords;
    - the controller's hand grew by n and the library shrank by n against the baseline;
    - the land's mana ability, once activated, adds its color.

  The scenario fails with:
  - `scenario_rules_error` on any rules error;
  - `scenario_effect_deferred` on any deferred-effect event;
  - `scenario_cost_unpayable` when the cost has a symbol the harness cannot pay (hybrid, Phyrexian, X, snow);
  - `scenario_action_unavailable` when no legal action casts or plays the card once the pool holds the cost;
  - `scenario_probe_unobserved` when a probe fails.

  It runs twice under the seed `generated-scenario:<oracle id>`. Different final state hashes fail with `scenario_nondeterministic`. The harness reports a `GeneratedScenarioResult` (Decision 8).
- **One code path.** The xUnit tests and the manifest builder call the same case runners, so a tier is computed from the evidence the tests run, not from xUnit results.
- **Tier.** `SupportTiers.Evaluate` (Decision 8) makes a card `covered` when it is Complete, every production and rule it uses has passing goldens and engine cases, and its scenario passes. Otherwise it is `not_supported`, with tier reasons. In this release `covered` asserts no interaction signature or caused event; entry 4a adds those.

### Decision 11: Seed Reader And Facts Agreement

- `CatalogSeedReader` streams `default_cards_seed.json.gz` (657 MB as JSON) through `GZipStream` and `Utf8JsonReader`, one print at a time. The Oracle ID is the print's top-level `oracle_id`. A print without one is skipped, as the import skips it (`CatalogCardStreamProcessor.cs`). The first print in file order supplies the facts, including legalities.
- Every later print must agree on the fact fields other than legalities, and on `legalities.commander`, or the reader fails and names the card. Other legalities are not compared, because 4,228 print pairs differ on `oldschool` and the compiler reads no legality. The 2026-11-27 scan found no disagreement on the compared fields.
- Cards are kept when `legalities.commander` is `legal`, the filter of catalog-mode coverage. That is also why the manifest holds Commander-legal cards only: they are the cards decks can use and coverage counts, and the other 6,769 would add rows nothing reads.
- Facts map field for field as `CatalogDeckCards.Facts` maps a stored payload, and face names as the import derives them.
- **Agreement.** `tests/Fixtures/catalog/card-facts-agreement/payloads.json` holds about 12 print payloads taken unchanged from the committed seed: normal, Aura, basic, snow basic, Wastes, split, transform, adventure, a `*` power card, a planeswalker, a battle, and a colorless card. The seed holds no reversible card and no print without an `oracle_id`, so neither kind is in the fixture. `expected-facts.json` holds their facts in the member names of `CatalogCardFacts`.
  - `CatalogCardFactsAgreementTests` (server integration project, no database) maps each payload through `CatalogDeckCards.Facts`, and derives face names through `CatalogPrintNormalizer.Normalize(...).FaceNames` with a `CatalogResolvedSets` value, because the face-name helper itself is private. It compares the result with the expected file.
  - `CatalogSeedReaderTests` (rules tests) maps the same payloads through the seed reader and compares too.
- **Committed-seed count.** A test reads the committed seed and checks that the Commander-legal card count equals the `cards` count in the committed manifest header and that no prints disagree. It pins no number once the manifest exists, so a seed refresh needs only the manifest regeneration. Until task 7.1, before any manifest is committed, it asserts 32,643 temporarily.

  Drift on either side fails a test. Neither project references the other, which keeps `GameRulesReferenceBoundaryTests` true.

### Decision 12: The Support Manifest

- **Format.** JSON Lines. Each line is the canonical JSON (`CanonicalWriter.Write`) of one value, so bytes are stable, and the file ends with a newline.
  - Line 1, the header: `format` (`rules-support-manifest-v1`), `parserVersion`, `grammarDigest`, `seedCardsSha256`, `seedManifestSha256`, `cards`, `rows`, and `counts` of cards by outcome, tier, and comparison.
  - Then one row per face of every Commander-legal Oracle card, ordered by Oracle ID and then face.
    - Card-level fields, repeated on each face row: `oracleId`, `name`, `inputDigest`, `outcome`, `tier`, `tierReasons`, and `comparison`.
    - Face-level fields: `face`, `textDigest`, `reasons` located on that face (each with `code`, optional `start`, `end`, `capability`, and `detail`; a card-level reason with no span goes on face 0, except that a Failed card's `unsupported_layout` reason, which the compiler reports for each face, sits on every face), and `treeDigest`.
- **Size.** About 34,000 rows at about 200 bytes, roughly 7 MB, measured at task 7.4: 33,489 rows at about 545 bytes, 18.2 MB (5.7 MB gzipped). Rows change only when a card's text, outcome, tree, tier, or comparison changes, so diffs stay reviewable.
- **Comparison.** For each card, the provider-built capability is computed: the record that `CapabilityBundle.Build(…, includeInitialCapabilities: true, …, DefaultProviders)` validates. The compiled side counts as supported only when the outcome is Complete; a Partial or Failed card's lowered records are not compared. When both are supported, their canonical bytes are compared. The categories are `same`, `records_differ`, `provider_only`, `compiler_only`, and `neither`. Entry 4a's gate is "no `records_differ` or `provider_only` row".
- **Checks** (`SupportManifestTests`, one regeneration per test run, shared by the three facts):
  - `ManifestPinsTheCommittedSeed` gives the seed-mismatch message.
  - `ManifestPinsTheCurrentParserAndGrammar` gives the version-mismatch message.
  - `ManifestRegeneratesByteIdentically` gives a summary of changed rows by kind (tier gained, tier lost, outcome changed, tree changed, comparison changed) and the first 50 rows of each.
- **Regeneration.** Run the following, review the printed summary and the diff, and commit:

  ```bash
  GRIMOIRE_SUPPORT_MANIFEST_WRITE=1 dotnet test --project tests/Grimoire.GameRules.Tests -c Release --filter-class Grimoire.GameRules.Tests.Compilation.SupportManifestTests --show-live-output on --output detailed
  ```

  The summary also lists the reason codes, productions, and capabilities that block the most cards. That list is the catalog-wide diff the roadmap asks CI to report, and the auditor's first input.

### Decision 13: Reviewed Samples

For each production and characteristic rule, task 7.3 draws the sample the Behavioral Test Specification delta defines, from a regeneration that is not yet committed:
- every user when there are at most 25;
- otherwise up to 25 Complete users and up to 10 other users, ranked by `SeededRank.Compute(<production id>, oracle id)`;
- plus every matched staple and milestone-deck card, from the tracking data of entry 1.

An independent review lane, a subagent that did not write the grammar, checks each sampled card. It compares the tree, the spans, the round trip, and the lowered records with the card's Oracle text, and records a verdict and a note; each row also carries the card's tree digest and round-trip result. The table goes into Implementation Evidence ([reviewed samples](samples/reviewed-samples.md)), and the owner signs it off with the change (task 8.2). The roadmap's wording asks for a person to review; this plan uses a subagent for the per-card check and the owner's sign-off as the person, a deliberate departure the owner approves at task 1.4 or replaces by reviewing the tables personally.
- **What a clean sample shows.** A clean 25-card sample bounds the misread rate among a production's Complete users at about 12 percent with 95 percent confidence (the rule of three). It is a check, not a proof. The other four defenses are the round trip, the goldens, the catalog-wide diff, and, from 4a, Verified walk cards.
- **When the sample finds a misread.** The grammar is fixed, the manifest regenerated, and the sample redrawn and reviewed again before the manifest is committed. A fix that changes the digest also changes the sample.

### Decision 14: Checkpoint 1

This change carries the first checkpoint (Common Rules, carriers). Its first apply task runs after entries 1 and 2 have archived, and records its result in a "Re-Plan Checkpoint" section of this design, which then holds the order until the next checkpoint.
1. **Ratios.** The roadmap's checkpoint procedure computes a ratio "separately for frameworks and mechanics" and applies a kind's ratio only once two capabilities of that kind have landed. No framework or mechanic has landed, so neither ratio is applied. Entries 1 and 2 are structural (estimates 5 and 3). The procedure says nothing about structural entries. This plan extends it by computing a structural ratio, the actual points of entries 1 and 2 over 8, under the same two-landed rule. It scales the structural estimates of the entries not yet proposed: 4a (8), 4b (5), 5a (8), and 13 (5). Each is snapped to the roadmap's Decision 8 scale (1, 2, 3, 5, 8, 13, 21), and a tie snaps to the higher value. Entry 3's own 13 is not rescaled. The extension is flagged for the owner at task 1.4; without approval, step 1 records the ratio and leaves the estimates unchanged.
2. **Mappings.** The D5 and deck-map corrections that entries 1 and 2 recorded are folded in through the tracking requirement of entry 1, by updating the data under `scripts/rules-coverage/data/`. Then, whether or not there were corrections, `rank` and `deck` are rerun twice with byte-identical output, as the procedure's step 4 requires. When corrections changed inputs, inputs, pins, and outputs are committed together. When there were none, the reruns must match the committed outputs, and nothing is written.
3. **Order.** Structural points are outside the cumulative totals, so the order changes only through corrections. The recorded order is the roadmap's, unless step 2 moved a capability.

The comparison between parser-derived requirements and D5 (task 7.7) is new evidence. It is folded in at checkpoint 2, which entry 4a carries.

### Decision 15: Sequencing And Overlap

- **Entries 1 and 2 first.** Task 1.2 confirms both have archived. Engine template cases use entry 2's `[Rule]` attribute and its anchor check; the samples and the D5 comparison read entry 1's data. If either renamed a file or attribute at apply, this change follows the synced main spec. The roadmap's Effects Table (row 2) expected entry 2 to modify "Behavioral Test Specification", so task 1.2 diffs this delta's MODIFIED blocks against the main spec as synced then and carries any synced wording into them, because a MODIFIED block replaces the whole requirement. At apply, entry 2 had added its own requirement instead, and the rediff found nothing to carry (Re-Plan Checkpoint).
- **`surface-card-interactions` (entry 4).** Entries run one at a time in roadmap order, so this change lands first.
  - Three files are shared. In `CodeSetCatalog.cs` both add `CodeSet` entries. In `FoundationRecordTests.cs` both add sets to the hand-written list of `CodeSetsAreOrdinalSnakeCaseAndMatchTheirConstants` (surface's task 2.5). In `docs/architecture.md` both edit the rules-library paragraph (surface's task 6.2, this change's task 7.8). Surface rebases onto this change's lines in all three.
  - This change adds no event type, no `AppendEvent` call site, and no effect or ability kind, so surface's Decision 9 inventory is unchanged.
  - Generated scenarios assert state, not event types, so surface's new events do not touch them.
  - Surface's version bump does not change the manifest unless a scenario breaks, and the check would then show it.
  - If the owner ever runs the two side by side, which the roadmap allows for entries 2 and 3, ownership is: this change owns `Compilation/**`, the manifest, the fixtures, and its own lines in `CodeSetCatalog.cs`, `FoundationRecordTests.cs`, and the rules-library paragraph and seed-directory line of `docs/architecture.md`; surface owns the rest of the library and its own sentences in that paragraph.
- **What entry 4a inherits.** It inherits:
  - the gate list (`records_differ` and `provider_only` rows);
  - public entry points;
  - the `Verified` tier;
  - signature and caused-event assertions in generated scenarios;
  - the bundle version digest;
  - server reading of the manifest;
  - productions for the 113 exact-name cards;
  - the gaps slice C's review and the samples left as is: a `normal` card with several faces, a textless Instant, or an unrecognized type compiles Complete with no characteristic rule (none in the seed); `Assemble` keeps only the record kinds the four productions emit; some shapes the providers reject compile Complete; a face with no Oracle text falls back to the card's text instead of empty text (no seed print is affected); self references written "this Aura", "this Vehicle", or "this Spacecraft" are not self tokens; and keywords outside the keyword table stay unmapped spans.

### Decision 16: Slices And Ownership

One contributor works at a time, and the orchestrator commits. Each slice compiles, passes `dotnet test` for the library tests (and the server integration test where touched), passes `pnpm check:naming` and `pnpm run check:openspec`, gets an independent implementation review, and is committed with its tasks checked. Any slice may edit `PurityRules.cs` if it needs an allowlisted type, and names the edit in its review.

| Slice | Content | Writes |
| --- | --- | --- |
| Checkpoint | Tasks 2.1 to 2.5: ratios, mapping corrections, order, the Re-Plan Checkpoint section | This design, `scripts/rules-coverage/data/**` only if task 2.3 folds in a correction |
| A | Seed reader, facts agreement fixture and both tests, normalizer, tokens, offsets, symbology check, both reason sets with `KnownUnproduced` staging | `Compilation/**` (library and tests), `CodeSetCatalog.cs`, `FoundationRecordTests.cs`, the server integration test, `tests/Fixtures/catalog/card-facts-agreement/**` |
| B | Templates, slots, matcher, renderer, round trip, tree, grammar registry and digest, parser version, the four productions, their goldens | `Compilation/**`, `CodeSetCatalog.cs` (staging entries it produces) |
| C | Characteristic rules, lowering and record order, outcomes, the comparison with providers, characteristic goldens | `Compilation/**`, `CodeSetCatalog.cs` (staging entries it produces) |
| D | Engine template cases, generated scenarios, probes, `GeneratedScenarioResult`, `SupportTiers` | `Compilation/**`, `CodeSetCatalog.cs` (staging entries it produces) |
| E | Manifest builder, checks, writer guard, summary, committed manifest, documentation, evidence | `Compilation/**` tests, `CodeSetCatalog.cs` (confirming the staging list is empty), the manifest, the two docs, and the seed file list that `scripts/stack/stack.test.mjs` pins (found by task 7.5) |

### Decision 17: Validation And Evidence

- **Validation.** `pnpm validate` must pass before handoff, along with `pnpm check:naming`, `pnpm run check:docs`, `pnpm run check:openspec`, and `pnpm exec openspec validate compile-cards-from-oracle-text --strict`. All tests run in the `grimoire-validate` scope or with no stack. Nothing touches `grimoire-app`.
- **No-change proof.** The 24 walks pass with their committed hashes. The snapshot contract tests still read `rules-engine-2` and `initial-capabilities-v1`. `PublicSurface.txt` is unchanged. The explicit performance command's p95 values are recorded with machine load.
- **Implementation Evidence** records the eight items of area 15:
  1. Estimate: 13.
  2. Actual points in hindsight, and the commit count.
  3. Capabilities added, split, or found unneeded; none is expected, and the no-capability blockers are listed.
  4. D5 and deck-map corrections: those that task 2.3 folded in at checkpoint 1, or "none"; the D5 comparison of task 7.7 goes to checkpoint 2.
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
- **CI time.** The roadmap's open figure is CI time, so it is measured in CI where possible. Task 2.5 records the local Release wall time of the full backend test run before slice A, and task 7.4 records it after slice E. Task 8.1 adds the duration of the backend `dotnet test` step from the CI runs of the commit before slice A and of slice E's commit, read from the workflow run logs, once the orchestrator has pushed them. If either run does not exist then, the evidence flags the CI figure as owed to checkpoint 2. Either way, if `SupportManifestTests` adds more than 120 seconds, the evidence flags it, and checkpoint 2 decides whether to move it to its own CI step.

## Risks / Trade-offs

- **Misparse.** A production that round-trips while meaning something else. The round trip, goldens with near misses, the sample, and the catalog-wide diff narrow it; 0005's residual risk remains and is visible per row.
- **Line-level grammar.** Spans are whole lines in this grammar, so the overlay shows coarse spans until a later grammar refines them. Accepted for M0.
- **CI time.** Reading the 62 MB gzip seed and running a few hundred scenarios adds to every `dotnet test`. It is measured here, with the 120-second flag.
- **Manifest churn.** About 18 MB committed (estimated at 7 MB before task 7.4 measured it), regenerated on every grammar change and seed refresh. Rows are stable for unchanged cards. The refresh guide gains the step.
- **Generated scenarios prove execution, not meaning.** They show the engine runs what was parsed. The defenses for the parse itself are the round trip, goldens, and samples.
- **Seed and server facts drift.** The agreement fixture covers the mapping. The full seed is checked only for print agreement.
- **Harness payability.** Cards with hybrid, Phyrexian, X, or snow costs are not Covered until the harness pays those symbols. They are listed by reason, not hidden.

## Migration Plan

Nothing migrates. The change adds code, tests, fixtures, a data file, and documentation. Rolling back is reverting its commits. No stored data, replay, or session changes.

## Re-Plan Checkpoint

Checkpoint 1, run on 2026-11-30 against `main` at `289798bd`, after entries 1 and 2 archived (`openspec/changes/archive/2026-11-30-promote-rules-coverage-tracking/` and `openspec/changes/archive/2026-11-30-index-rules-tests-by-number/`).

**Task 1.2 (sync check).** Both entries archived. The tracking data lives under `scripts/rules-coverage/data/` (taxonomy `capability-taxonomy.json`), as planned. Entry 2's attribute is `[Rule("…")]`, with `[LibraryContract]` for contract tests, in namespace `Grimoire.GameRules.Tests.RuleIndex`, and its requirement is "Rule-Indexed Behavior Tests And Local Rules Anchor Check". Entry 2 added that requirement rather than modifying "Behavioral Test Specification", and entry 1 modified only "Capability Coverage Commands". Diffing this delta's two MODIFIED blocks against the synced main text shows that they differ only by this change's own additions, so no synced wording had to be carried in. The delta now names the rule attribute's requirement instead of "the repository's rule-number test index".

**2.1 Entries 1 and 2.**

| Entry | Estimate | Actual (Hindsight) | Commits |
| --- | --- | --- | --- |
| 1 `promote-rules-coverage-tracking` | 5 | 5 | 6 (four slices, closeout, archive) |
| 2 `index-rules-tests-by-number` | 3 | 3 | 10 (slices A to D, review fix, evidence, retag, closeout, archive, count correction) |

**2.2 Ratios.** The structural ratio, approved at task 1.4, is (5 + 3) / 8 = 1.00, with two structural entries landed. Scaled and snapped, old to new: 4a 8 to 8, 4b 5 to 5, 5a 8 to 8, 13 5 to 5. No framework or mechanic has landed, so neither of those ratios applies, and their efforts are unchanged.

**2.3 Mapping corrections.** None: both entries recorded "none" for D5 and the deck map (evidence item 4 of each). `rank` and `deck` were rerun twice into a scratch directory; both runs gave `fe3544cc…` and `ee5d5676…`, equal to the committed `staple-coverage.json` and `deck-milestones.json`. Nothing under `scripts/rules-coverage/data/` was written.

**2.4 Order.** The roadmap's order holds for the follow-ups not yet proposed, since no capability moved: 4a, 4b, 5, 5a, then 6 onward, after the existing entry 4, `surface-card-interactions`.

**Items carried from entry 2 (its evidence item 3).** Both are recorded follow-ups, outside this change's write set and capability scope:
- `tests/Grimoire.GameRules.Tests/Properties/Redaction/RevealAllowlist.cs` cites the pre-shift keyword-action numbers 701.19 (search) and 701.18 (scry) in two `Reason` strings of its allowance records; the 2026-11-06 edition numbers them 701.23 and 701.22. This is a mechanical string correction with no requirement or task effect, so it is a trivial change of its own, for the orchestrator to schedule; checkpoint 2 (entry 4a) carries it forward if it is still open.
- Whether removing a losing player's objects follows 800.4a for a permanent whose control passed to that player (`StateBasedActionTests.ALosingPlayerLeavesWithTheirObjectsStackItemsAndCombatAssignments`) is a behavior question that belongs with `cap.control-change`, which is absent; roadmap entry 21, `add-control-and-equipment`, which lands control change, takes it up, and checkpoint 2 carries it forward until then.

**Baseline wall time (Decision 17).** Before slice A, at `289798bd`, `dotnet test --solution src/backend/Grimoire.slnx -c Release --no-build` took 450 seconds of wall time (5,596 tests, 5 skipped): rules library tests 52 seconds, server tests 8 seconds, and server integration tests 7 minutes 30 seconds, which run in parallel with the others. The one-minute load average was 7 to 5 on a shared machine, and one short build of this branch overlapped the run. The binaries were built from `289798bd` at the start of the run, before any slice A file existed; the integration project's 4,266 tests exclude the facts agreement test added later.

## Resolved Questions

- **Manifest location.** `src/catalog-seed/mtg/rules_support_manifest.jsonl` (Decision 2).
- **Grammar formalism.** Data templates over closed token classes, line level, ordered, no winner on ambiguity (Decision 4).
- **Node set.** `keyword`, `triggered`, `static`, and `characteristic` in this change (Decision 5).
- **Sample size.** 25 Complete users plus 10 others, plus matched staples and milestone-deck cards (Decision 13).
- **Who reviews samples.** An independent review lane, approved by the owner with the change (Decision 13). The owner may instead review the tables personally at the approval gate.
- **Hash domains.** Caller tags `oracle-grammar`, `oracle-tree`, `oracle-text`, and `oracle-input`; no reserved tag added (Decisions 5 and 9).

## Plan Review Evidence

Task 1.3. A round started on 2026-11-27 was stopped before either lane reported; nothing from it is used.

### Round 1 (2026-11-30, Against `b4f30e83`)

Two independent subagent lanes, neither of which wrote the plan: a source lane (the plan against the rules library, its tests, the server catalog code, and the committed seed) and a spec and governance lane (the delta against the main spec, OpenSpec rules, `AGENTS.md`, the archived roadmap, and decision records 0002 and 0005). Both reported material findings.

| ID | Lane | Material Finding | Change |
| --- | --- | --- | --- |
| G1, S2 | Both | Tier reasons emitted only in tests fail `EveryCodeHasAnEmissionSiteInTheLibrary`; the "pending list" does not exist; `FoundationRecordTests`' hand-written list must change and is shared with surface; later slices' `CodeSetCatalog.cs` edits were missing from write sets | Tier evaluation moved into the library (`SupportTiers`, `GeneratedScenarioResult`); staging through `KnownUnproduced`; `FoundationRecordTests.cs` added to Decision 2, Decision 15, Decision 16, and the write set (Decision 8) |
| G2 | Spec | The delta said the library "publishes" sets and versions that are internal | "Define" and "closed sets that the library emits" |
| G3 | Spec | The delta's Complete omitted keyword-facts agreement and characteristic blockers, and had no nested-parenthesis rule | Added to Normalize, Lower, and Complete, with a keyword-facts scenario |
| G4 | Spec | CI time was measured only locally | Decision 17 measures the CI step, with a local figure and a flag as fallback |
| G5 | Spec | Characteristic rules had no capability or rule anchors for their engine cases | Capability column in Decision 6; the delta requires a capability per production and rule; reflection test for anchors (Decision 10) |
| G6 | Spec | Samples were drawn after the manifest was committed | Drawn in task 7.3 from an uncommitted regeneration; a later fix redoes 7.3 to 7.5 |
| G7 | Spec | A raw SHA-256 text digest breaks the main spec's canonical-hash rule | Text digest under caller tag `oracle-text` (Decision 9) |
| S1 | Source | Casting needs mana in the pool, paid by separate mana-ability actions; the Aura target and the `{C}` source were unspecified | Harness activates synthetic sources first, uses a synthetic colorless source, and picks the target naming the synthetic 2/2 (Decision 10) |
| S3 | Source | An integer-only `pt_change` loses signed zeros such as `-6/-0` | The slot keeps printed text and lowering parses integers; the probe checks declared amounts |
| S4 | Source | 4,228 print pairs differ on `oldschool` legality | Agreement compares `legalities.commander` only; the compiler reads no legality (Decision 11) |
| S5 | Source | The writer guard keyed on text blocks seed refreshes that change keywords, types, or layout | Guard keyed on an input digest over every fact the compiler reads, added as a row column (Decision 9, delta) |
| S6 | Source | ASCII-only token classes fail 1,421 Commander-legal cards | Unicode letters, single-character punctuation and symbols, possessive tokens, optional signs; only control characters and unbalanced or nested brackets fail (Decision 3, delta) |
| S7 | Source | Lowering functions stored in a static registry break the static-state purity rule | Closed lowering-kind enumeration with one `switch` (Decision 4) |
| S8 | Source | `CanonicalHash.Compute` takes values, not records | `CanonicalHash.OfRecord` for tree, grammar, and input digests (Decisions 5 and 9) |

Minor findings also taken: the structural ratio is marked as this plan's extension of the checkpoint procedure and flagged for task 1.4; `rank` and `deck` always rerun at the checkpoint; evidence item 4 records what task 2.3 folded in; the sample reviewer is stated as a deliberate departure from "a person"; the delta states that `covered` has no signature assertions in this release; per-card and per-face row fields and the header's `cards` and `rows` counts are defined; the Commander-legal scope is justified; "up to 10 other cards" and "two or more productions"; `PurityRules.cs` is in the write set; each slice runs `check:naming` and `check:openspec`; the committed-seed count test compares with the manifest header; indestructible is recognized but not lowerable, with the reason; task 1.2 rediffs the MODIFIED blocks; the Today notes on `SimpleAuras`, `InitialCapabilities`, and the Aura subtype are corrected; face names come from `CatalogPrintNormalizer.Normalize(...).FaceNames`; the reversible-card Oracle ID fallback is dropped to match the import; unmodeled card types such as Kindred block by default; "has haste" on an Aura is recognized but not lowerable; "this creature" renders as words; the draw probe's baseline is taken after the cast; spans and digests use the stored facts text, not the snapshot's trimmed copy.

Verified without change: the seed counts, provider order, versions, reserved tags, `InternalsVisibleTo`, taxonomy identifiers and anchors, symbology coverage, the absence of nested parentheses in Commander-legal text, the seed directory's `verify` and `Dockerfile` handling, and the fit of the four pattern families to the grammar.

### Round 2 (2026-11-30, Against `ead90e73`)

The same two lanes, run fresh. Both confirmed the round 1 fixes against the code and the seed: tier evaluation and `KnownUnproduced` staging satisfy the closure tests, the harness can activate synthetic mana and pick an Aura target through published actions, signed zeros match `SimpleAuras`, print agreement holds on every compared field, `OfRecord` takes caller tags, and a scratch simulation of the starter grammar over all 32,643 Commander-legal cards gave 590 `same`, 17 `compiler_only`, 0 `records_differ`, and 2 `provider_only`. Both lanes reported material findings.

| ID | Lane | Material Finding | Change |
| --- | --- | --- | --- |
| S2-1 | Source | Wastes and Snow-Covered Wastes print `{T}: Add {C}.`, so the basic-land rule left them `provider_only` | The rule also claims exactly one `{T}: Add {X}.` line for its produced color, as a `characteristic` node; Wastes joins the fixture and task 5.3's `same` cards |
| S2-2 | Source | The delta compiled a snapshot, which lacks the stored text that spans and digests need (a contradiction round 1 introduced) | The compiler's input is the card's `CatalogCardFacts`; it derives the snapshot through `CardSnapshotNormalizer.Normalize` |
| G2-1 | Spec | `docs/architecture.md`'s rules-library paragraph is also edited by surface's task 6.2 | Named as the third shared file, with ownership and the rebase (Decision 15, proposal) |
| G2-2 | Spec | Every card was lowered as supported, so Partial cards fell into `compiler_only` | The compiled side counts as supported only when Complete (delta, Decision 12) |

Minor findings also taken. Source lane: the Aura host's toughness survives the declared change; no reversible card or `oracle_id`-less print exists, so the fixture drops them; the `&amp;` and 1,421 claims were dropped; "nonland permanent with no mana cost"; the registry is an `ImmutableArray`; descriptors list capabilities and the grammar record includes the keyword table; slice B emits the matcher and round-trip reasons. Spec lane: entry 2 does modify "Behavioral Test Specification", so task 1.2's rediff is load-bearing; any remaining non-control character is an `other` token; the input digest covers the whole derived snapshot (color identity included) plus stored texts; caller tags leave `ReservedTags` unchanged; productions may name several capabilities; a test checks every named capability against the committed taxonomy; "up to 25 Complete"; the roadmap's Decision 8 scale is spelled out; Resolved Questions lists all four tags; the checkpoint and `scripts/rules-coverage/data/**` are in Decisions 2 and 16; the baseline wall time is taken at task 2.5; reason sets use `public const` fields; task 7.8 updates the seed-directory line; tasks 2.5 and 8.3 run `check:naming`. The pause note in `tasks.md` is updated at closeout.

### Round 3 (2026-11-30, Against `d551f70b`)

The same two lanes, run fresh. They confirmed that the compiler can take `CatalogCardFacts` and derive the snapshot through the pure `CardSnapshotNormalizer.Normalize`, that the input digest covers every fact the compiler reads, that the basic-land lowering equals the derivation for all 12 Commander-legal basics, that the Aura host survives every simple Aura's toughness change and is selectable through the published cast action's target, that unsigned power and toughness tokenize unambiguously on the seed, and that the Complete-only comparison is consistent. Each lane found one material defect, both in the Wastes fix.

| ID | Lane | Material Finding | Change |
| --- | --- | --- | --- |
| G3-1 | Spec | The delta still made Wastes' mana line an unmapped span and every node name a production, contradicting Decision 6 and task 5.3 | The delta lets a characteristic rule claim one exact line, checked before productions, as a node naming the rule, rendered through the rule's template |
| R3-1 | Source | Lowercase literals cannot round-trip `{T}: Add {C}.`, and the produced color had no slot | Literals carry printed case; a closed `mana_symbol` slot; slots render recorded printed forms; Wastes goldens (Decisions 4 and 6, tasks 4.1 and 5.1) |

Minor findings also taken: the manifest is staged at task 7.3 and committed with slice E; task 7.4 records the local figure and task 8.1 the CI figure; the taxonomy test covers whatever the registry holds and task 5.1 extends it to blockers; the comparison scenario says "supported on neither"; the proposal names the seed-directory line and places the checkpoint after task 1.2; Decision 11 notes the temporary 32,643 pin; the basic-land rule builds one `TapFor` over the produced colors; tokenizing is longest match with `pt_change` first.

### Round 4 (2026-11-30, Against `e42f2072`)

One fresh lane covering both source and spec fit, focused on the round 3 fixes. It scanned the seed and found that every line of each pattern family and both Wastes round-trip under the printed-case rule, that the basic-land lowering matches `CapabilityBundle.Build.cs`, that the claimed-line rule fits Complete, the node kinds, and the descriptors, and that strict validation passes. No material findings.

Minor findings taken: Lower and Decision 5 name "production or characteristic rule"; the claimed Wastes node carries no records, so the card has one mana ability; task 7.3 switches the count test once the manifest file exists; "the first letter character of each line" is capitalized.

### Closeout

No further material feedback after round 4. Task 1.3 is complete. Two choices went to the owner at task 1.4: the structural-ratio extension of the checkpoint procedure (Decision 14) and the subagent sample review with owner sign-off (Decision 13). On 2026-11-30 the owner approved the plan with both as planned.

## Implementation Evidence

Recorded by tasks 3 to 8.

### Slice Reviews

| Slice | Reviewer Lane | Material Findings | Minor Findings Taken |
| --- | --- | --- | --- |
| A | Independent implementation review (subagent), isolated copy of slice A: 917 rules tests and the server agreement test passed, fixture and expected facts rederived independently, all 33,489 Commander-legal faces probed | None | Surrogate pairs stay one `other` token; a `pt_change` next to a `/` is not one; a self name joined to a word by a hyphen or apostrophe is not a self reference; a brace group holding a line break or parenthesis is malformed; the seed reader skips an empty `oracle_id`; Decision 3's superscript claim corrected; offset tests after reminder text and for self tokens. Left as is: reminder text removed inside a word joins it (no seed case), and the zero-width line-break token sits at the next line's start |
| B | Independent implementation review (subagent): 947 rules tests passed; a seed-wide probe compiled all 32,643 Commander-legal cards with no ambiguity or round-trip mismatch, and the node records of all 259 provider-supported pattern cards matched the providers' once assembled in Decision 7 order. Focused rereview of the fixes: 949 tests passed, no material finding | The not-lowerable marker holds a list of capabilities while the spec and Decision 5 said one: fixed by amending the spec's Parse bullet and Decisions 5, 6, and 10 to the list, which 256 seed nodes need | Templates refuse unknown elements and class digit runs as numbers; rendering capitalizes the first letter outside a brace symbol; a lone surrogate is malformed; a Failed card keeps only its failure reasons; the grammar digest test covers every rule and keyword field; seed-sourced goldens are checked against the committed seed; Decision 8's reason order names the capability and detail tie-break. Carried to slice C: merge modifier keywords into the card's one `KeywordModifierEffect`; expect about 20 `compiler_only` cards (Auras whose reminder text breaks the provider pattern, keyword-plus-draw creatures) |
| C | Independent implementation review (subagent): 985 rules tests passed; a seed-wide probe compiled all 32,643 Commander-legal cards with no exception and compared each with the providers: 592 `same`, 0 `records_differ`, 112 `provider_only` (all exact-name provider cards handed to entry 4a, none from the four pattern families or the basic lands), 17 `compiler_only` (keyword-plus-draw creatures, Auras whose reminder text breaks the provider pattern, one reminder-only creature), 31,922 `neither`; 23 synthetic edge cases probed | None | A default `CardFaces` array is treated as no faces instead of throwing; the blocker test pins the exact `characteristic_not_modeled` reasons; the goldens note that a characteristic case's capability holds only the golden's facts. Left for entry 4a: a `normal` card with several faces, a textless Instant, or an unrecognized type compiles Complete with no characteristic rule (none in the seed; Decision 6's layout rule admits `normal` as stated); `Assemble` keeps only the record kinds the four productions emit; some shapes the providers reject (an Artifact Aura, a flying noncreature artifact) compile Complete; three Complete cards have hybrid or snow costs, which slice D's `scenario_cost_unpayable` reports |
| D | Independent implementation review (subagent): 1,024 rules tests passed; a seed-wide probe ran the generated scenario twice for each of the 609 Complete cards in about 3.2 s with no exception and at most 8 loop steps: 593 passed and 16 cost unpayable (hybrid, snow, and Phyrexian costs), giving 593 `covered`; all 11 declared rule numbers exist in the 2026-11-06 edition and cover every anchor. Focused rereview of the fixes: probe mutations each caught, no material finding | A tier reason could not name the untested production the spec's scenario requires: fixed with a tier reason record holding the template as its detail, one per untested template, recorded in Decision 8. No test failed when any probe was disabled or the host toughness formula flattened: fixed with a test that tampers a passed state for each record kind, and Dead Weight among the seed cases | No first-action fallback while the stack resolves; the step-limit overrun reported as a rules error, documented; `UntestedTemplates` tested with injected failing cases; any exception fails a case; the anchor check extracted and tested by the anchors it names; the Aura case chooses between two creatures; the rules-error detail and a Phyrexian cost pinned. Left as is: the combat case calls the engine's declaration methods directly, like the existing combat tests; a single-select list input is answered with a scalar (never reached in the seed) |
| E | Independent implementation review (subagent): 1,046 rules tests passed and the committed manifest regenerated byte for byte; every catalog-wide count, list, and table in this section recomputed independently from the manifest and matched, and the sample draw recomputed from Decision 13 gave the same 820 sample rows in the same order. Focused rereview of the fixes: 1,048 tests passed, tampering experiments on a copy of the manifest each caught, no material finding | The byte check compared a parsed reconstruction, so a missing final newline or a blank line passed: fixed by comparing the file's raw bytes first, with a test for each case. The sample tables lacked each card's tree and round trip, which the spec's evidence requirement names: fixed with tree digest and round-trip columns, recorded in Decision 13 | The regenerate command prints its summary (`--show-live-output on --output detailed`); the write path is one guarded method with a test that a refusal leaves the file unchanged; an unparsable committed manifest gives a message to check out or delete it; Decision 12 notes the per-face `unsupported_layout` reason; evidence item 5 says the covered deck cards are all basic lands; the test counts note when they were taken |

### Catalog-Wide Results (Task 7.4)

From the committed manifest, `src/catalog-seed/mtg/rules_support_manifest.jsonl`, over the 32,643 Commander-legal cards of the committed seed.

| Count | Cards |
| --- | --- |
| Outcome `complete` / `partial` / `failed` | 609 / 30,848 / 1,186 |
| Tier `covered` / `not_supported` | 593 / 32,050 |
| Tier reason `not_complete` / `scenario_cost_unpayable` | 32,034 / 16 (hybrid, snow, and Phyrexian costs) |
| Comparison `same` / `records_differ` / `provider_only` / `compiler_only` / `neither` | 592 / 0 / 112 / 17 / 31,922 |

**Top 20 blockers.** Cards blocked, across the summary's reason codes, productions, capabilities, and characteristics; one card counts under each blocker it has.

| Rank | Blocker | Cards |
| --- | --- | --- |
| 1 | reason `unmapped_span` | 30,455 |
| 2 | reason `keyword_facts_mismatch` | 10,415 |
| 3 | reason `characteristic_not_modeled` | 6,207 |
| 4 | characteristic `supertype:Legendary` | 4,178 |
| 5 | reason `not_lowerable` | 3,469 |
| 6 | production `keyword.list` | 3,407 |
| 7 | reason `unsupported_layout` | 1,186 |
| 8 | characteristic `card_type:Land` | 1,119 |
| 9 | capability `cap.trample` | 926 |
| 10 | capability `cap.equipment` (and characteristic `subtype:Equipment`) | 613 |
| 11 | capability `cap.haste` | 607 |
| 12 | capability `cap.flash-and-timing-permissions` | 603 |
| 13 | capability `cap.first-and-double-strike` | 460 |
| 14 | capability `cap.menace` | 359 |
| 15 | capability `cap.lifelink` | 325 |
| 16 | capability `cap.deathtouch` | 309 |
| 17 | capability `cap.planeswalkers` (and characteristic `card_type:Planeswalker`) | 300 |
| 18 | capability `cap.computed-amounts` (and characteristic `power_toughness`) | 219 |
| 19 | characteristic `subtype:Vehicle` | 182 |
| 20 | capability `cap.indestructible` | 105 |

Below the top 20: production `static.enchanted-creature-modifier` 76, capability `cap.hexproof-and-ward` 73, characteristic `card_type:Kindred` 73, characteristic `mana_cost` 26, characteristic `subtype:Fortification` 2.

**`records_differ` list.** Empty.

**`provider_only` list (112 cards, all Partial).** Every one is an exact-name provider card handed to entry 4a; none comes from the four pattern families or the basic lands: Adarkar Wastes, Ancient Den, Anguished Unmaking, Arcane Signet, Azorius Signet, Blood Crypt, Bojuka Bog, Boros Signet, Breeding Pool, Cascade Bluffs, Caves of Koilos, Chain Reaction, Clifftop Retreat, Command Tower, Counterspell, Desolate Mire, Dimir Signet, Divination, Eclipsed Steppe, Elvish Mystic, Enthusiastic Mechanaut, Etherium Sculptor, Exotic Orchard, Fabled Passage, Fellwar Stone, Festering Thicket, Fetid Heath, Flooded Grove, Flooded Strand, Fracture, Fumigate, Glacial Fortress, Godless Shrine, Golgari Signet, Great Furnace, Gruul Signet, Hallowed Fountain, Haunted Mire, Hinterland Harbor, Infernal Grasp, Isolated Chapel, Izzet Signet, Lightning Bolt, Llanowar Wastes, Murder, Nature's Lore, Necroblossom Snarl, Night's Whisper, Orzhov Signet, Overflowing Basin, Overgrown Tomb, Quandrix Campus, Radiant Summit, Rain-Slicked Copse, Rakdos Signet, Raugrin Triome, Razortide Bridge, Reliquary Tower, Rugged Prairie, Rustvale Bridge, Sacred Foundry, Sakura-Tribe Elder, Seat of the Synod, Secret Rendezvous, Selesnya Signet, Shineshadow Snarl, Silverbluff Bridge, Silverquill Campus, Simic Signet, Sodden Verdure, Sol Ring, Steam Vents, Stomping Ground, Stormcarved Coast, Stroke of Genius, Sulfur Falls, Sundown Pass, Sunlit Marsh, Swords to Plowshares, Talisman of Hierarchy, Tangled Islet, Temple Garden, Temple of Enlightenment, Temple of Epiphany, Temple of Malady, Temple of Mystery, Temple of Silence, Temple of Triumph, Temple of the False God, Terramorphic Expanse, Thought Vessel, Three Visits, Transcendent Envoy, Tree of Tales, Turbulent Fen, Turbulent Moor, Turbulent Steppe, Turbulent Wilderness, Twilight Mire, Umbral Expanse, Unwinding Clock, Vault of Whispers, Vernal Fen, Vineglimmer Snarl, Viridescent Bog, Voltaic Key, War Room, Watery Grave, Winds of Rath, Witherbloom Campus, Woodland Cemetery, Yavimaya Coast.

**`compiler_only` list (17 cards).** Keyword-plus-draw creatures, Auras whose reminder text breaks the provider pattern, and one reminder-only creature: Carven Caryatid, Cloudkin Seer, Enfeeblement, Gryff Vanguard, Icehide Golem, Jungle Barrier, Mantle of Webs, Marked by Honor, Messenger Falcons, Muse Drake, Riot Spikes, Skyscanner, Tome Raider, Vigilance, Wall of Blossoms, Wall of Omens, Web.

**The 48 walk-fixture cards** (`tests/Fixtures/playtest/walks/cards.json`).

| Cards | Outcome | Tier | Comparison | Blockers |
| --- | --- | --- | --- | --- |
| Plains, Island, Swamp, Mountain, Forest, Grizzly Bears | `complete` | `covered` | `same` | None |
| Breeding Pool, Stomping Ground, Hallowed Fountain, Blood Crypt, Vineglimmer Snarl, Shineshadow Snarl, Bojuka Bog, Terramorphic Expanse, Command Tower | `partial` | `not_supported` | `provider_only` | `characteristic_not_modeled` (`card_type:Land`), `unmapped_span` |
| Temple of Enlightenment, Temple of Malady, Rain-Slicked Copse, Quandrix Campus | `partial` | `not_supported` | `provider_only` | `characteristic_not_modeled` (`card_type:Land`), `keyword_facts_mismatch`, `unmapped_span` |
| Sol Ring, Arcane Signet, Fellwar Stone, Voltaic Key, Elvish Mystic, Divination, Lightning Bolt, Murder, Counterspell, Night's Whisper, Stroke of Genius, Swords to Plowshares, Infernal Grasp, Nature's Lore | `partial` | `not_supported` | `provider_only` | `unmapped_span` |
| Verdant Mantle, Archive Courier, Skyline Gull, Simic Envoy, Thornback Grazer, Kelp Strider, Gruul Envoy, Cinder Hound, Ridge Boar, Azorius Envoy, Lantern Warden, Harbor Sentinel, Rakdos Envoy, Gravel Ghoul, Ember Imp | Not in the seed | | | Fixture-only cards with no Oracle card, so the manifest has no row |

**Manifest size.** 18,247,346 bytes (5.7 MB gzipped), 33,490 lines: the header and 33,489 face rows. Decision 12 estimated about 200 bytes a row and about 7 MB; the measured average is about 545 bytes, because each row carries the three 64-character digests and the card-level fields Decision 12 names. The rows still change only with a card's text, outcome, tree, tier, or comparison.

**Wall times (Release).**
- `SupportManifestTests`: the shared regeneration takes 4.1 s, and the class runs in 9.1 s of real time, well under the 120-second flag of Decision 17.
- Generated scenarios: the 609 Complete cards, two runs each, take 1.2 s with the cards already compiled. Slice D's review measured about 3.2 s for a probe that also compiled them.
- Full backend run after slice E: `dotnet test --solution src/backend/Grimoire.slnx -c Release --no-build` took 396 seconds of wall time (5,750 tests, 5 skipped), against task 2.5's 450 seconds: rules library tests 66 seconds (52 before), server tests 6 seconds, and server integration tests 6 minutes 35 seconds, which run in parallel with the others and set the total. The one-minute load average went from 3.6 to 7.5 on a shared machine. The rules library's 14 extra seconds include the manifest regeneration; the shorter total comes from the integration tests, which this change does not touch, so the difference is machine noise rather than a gain. Task 8.1 adds the CI figures.

**Validation (task 7.5).** `pnpm validate` passed in 10 minutes: format, build, frontend checks, the stack script tests, the image build, and the validate stack's clean start, `verify`, restart gates, and stop. `verify` hashes every file of the image's seed copy, so it accepts the manifest as one more committed seed file. The first run found two defects, both fixed in slice E with no effect on compile output, so the manifest was not redrawn: the stack script test that pins the seed directory's file list now names `rules_support_manifest.jsonl`, and `GeneratedScenario.cs` from slice D had its imports reordered by `dotnet format`. The catalog seed tests and the 1,046 rules library tests (5 explicit performance tests skipped) passed in the same run; the slice E review fixes then added 2 tests, and the rules library run after them gave 1,048 tests, 1,043 passed and 5 skipped. The wall-time and full-run counts above were taken before those fixes.

**CI time (task 8.1).** Owed to checkpoint 2. Neither the commit before slice A (`289798bd`) nor slice E's commit has a CI run: the branch is not pushed, and the repository's latest workflow run predates this change. Locally, `SupportManifestTests` adds about 9 seconds, far below the 120-second flag, and the rules library run grew from 52 to 66 seconds.

### Checkpoint 2 Lists (Task 7.7)

**No-capability blockers, with the cards otherwise Complete.** A card counts when its only reasons are `characteristic_not_modeled` with no capability; in every case the blocker below was the card's sole reason.

| Blocker | Cards Blocked | Otherwise Complete |
| --- | --- | --- |
| `supertype:Legendary` | 4,178 | 26 |
| `card_type:Land` | 1,119 | 11 |
| `subtype:Vehicle` | 182 | 0 |
| `card_type:Kindred` | 73 | 0 |
| `mana_cost` | 26 | 0 |
| `subtype:Fortification` | 2 | 0 |

**D5 comparison.** The 549 cards of the staple map and the deck map, plus the 11 milestone-deck cards in neither map, are all in the Commander-legal seed. 547 of the mapped cards have an unmapped line or failed, so only two are compared, and both agree:

| Card | Outcome | Parser-Derived Blocking Capabilities | D5 `requires` | Difference |
| --- | --- | --- | --- | --- |
| Baleful Strix | `partial` | `cap.deathtouch` | `cap.deathtouch` | None |
| Vampire Nighthawk | `partial` | `cap.deathtouch`, `cap.lifelink` | `cap.deathtouch`, `cap.lifelink` | None |

Of the 11 milestone-deck cards in neither map, the five basic lands compile Complete with no blocking capability, and the other six have an unmapped line.

### Decision 17 Evidence Items (Task 7.9)

1. **Estimate.** 13.
2. **Actual in hindsight.** 13. Commits: the checkpoint 1 record (`b28904ef`), slices A to D (`e3038f6f`, `900a1bec`, `75f78b7f`, `8e1e1017`), slice E, then the closeout and the archive; task 8.3 gives the final count.
3. **Capabilities.** None added, split, or found unneeded. The no-capability blockers are the six characteristics of the checkpoint 2 lists above; `supertype:Legendary` (26 otherwise Complete cards) and `card_type:Land` (11) are the only ones that hold back a card that is otherwise Complete.
4. **D5 and deck-map corrections.** None at checkpoint 1 (task 2.3). The D5 comparison of task 7.7 found no difference for the two comparable cards and goes to checkpoint 2.
5. **Staples and decks, predicted against actual.** Predicted: 82 unlocked, no deck, and no support change. Actual: no support change and no deck, since a tier is recorded and never granted. None of the 300 D5 staples reaches `covered`: 299 have an unmapped line or failed, and Baleful Strix is blocked by `cap.deathtouch`. The four milestone decks have 3, 3, 5, and 4 cards in `covered`, all basic lands, against 92, 88, 87, and 83 distinct cards. The 82 unlocks are therefore not realized by this change alone; checkpoint 2 should restate the figure for entry 4a.
6. **Performance.** The explicit performance command, with a one-minute load average of 5.8 to 6.0 on a shared machine: NewGame with four 100-card seats p95 0.93 ms against 25 ms; a decision step p95 4.13 ms against 5 ms (1.2x headroom, as before this change, which touches no engine code); replay of 1,000 actions max 9.36 ms against 2,000 ms. `SupportManifestTests` regenerates in 4.1 s and runs in 9.1 s; the generated scenarios take 1.2 s for the 609 Complete cards.
7. **Templates, samples, and would-be Covered counts.** The four productions (`keyword.list`, `keyword.enchant-creature`, `static.enchanted-creature-modifier`, `triggered.self-enters-draw`) and three characteristic rules (`characteristic.creature-stats`, `characteristic.basic-land-mana`, `characteristic.permanent-card`) each have goldens and an engine template case. The [reviewed samples](samples/reviewed-samples.md) hold 820 sample rows, 502 distinct cards since a card is sampled under each template it uses, with no misread. Would-be Covered: 593 cards; by template, `keyword.list` 210, `keyword.enchant-creature` 39, `static.enchanted-creature-modifier` 39, `triggered.self-enters-draw` 23, `characteristic.creature-stats` 542, `characteristic.basic-land-mana` 12, and `characteristic.permanent-card` 581.
8. **Walks, AI, and fingerprints.** Unchanged. Since `289798bd` the change touches no file under the library's engine, capability, or snapshot code, the server, `tests/Fixtures/playtest/**`, or `PublicSurface.txt`; the 24 walks pass with their committed hashes, and the snapshot contract tests still read `rules-engine-2` and `initial-capabilities-v1`.

### Closeout (Task 8.1)

An independent closeout review (subagent) of the whole change against `289798bd` found no material finding. It mapped every requirement and scenario of the delta to its tests; it diffed both MODIFIED requirements against the main spec and found only this change's additions, with `main` still at `289798bd`; and it confirmed that the purity scans cover `Compilation/`, that every new type is `internal`, and that `PublicSurface.txt`, `PurityRules.cs`, and every library file outside `Compilation/` are unchanged. It also found nothing that reads the manifest at run time. It recomputed the catalog-wide evidence from the committed manifest and found it correct, and reran the rules tests (1,048 tests, 1,043 passed, 5 skipped), `check:rules-coverage`, `check:naming`, `check:openspec`, `check:docs`, strict validation, and the server facts agreement test.

Minor findings taken:
- The `tasks.md` status lines are current.
- `scripts/stack/stack.test.mjs` is in every write-set list.
- The samples are counted as 820 rows covering 502 distinct cards.
- Decision 12 and Risks give the measured manifest size.
- The two scenario timings are explained.
- What entry 4a inherits now lists the gaps from slice C's review and the samples, and the latent face-text fallback.
- `KnownUnproduced` is back to `[]`.

Left as is:
- The Seed Refresh steps in `scripts/rules-coverage/README.md` do not mention the manifest. `docs/development/development.md` does, and that README is outside this change's write set.
- The rule numbers were checked against the 2026-11-06 edition in slice D, but not again at closeout, since the rules file is local to the owner's machine.

CI time is owed to checkpoint 2, as recorded above.
