## TL;DR

Add an in-app glossary of Magic's keyword abilities and keyword actions, for signed-in users in the browser only.
- **Rule text.** It comes only from the owner's hand-downloaded rules file through `rules-ingest --file`; a `--url` ingest stores structure without text. It goes into a new `mtg_rule_texts` table, which a new `migrate` shape creates without touching existing tables. The parser also learns to skip the file's table of contents, so each rule's stored line is its body line, and it keeps the few unnumbered continuation lines with their rule.
- **The mechanic list.** No committed list. Every keyword rule (701.N and 702.N, N of 2 or more) of the latest loaded edition is a mechanic. Its identifier comes from its name, and its capabilities come from 4a's keyword table and the taxonomy's rule anchors. The only committed glossary data is a small alias table for catalog keyword forms such as landwalk variants.
- **Status and coverage.** Engine status, coverage counts, and example cards come from one new published `Catalog` contract over `report-engine-coverage`'s support data and the catalog list query, which gains a `keywords[]` filter.
- **Where it lives.** The `Playtesting` feature, which owns the rule tables, serves `/app-api/rules/mtg/mechanics` and `/{id}`. The Vue app adds `/glossary` and `/glossary/:id` to the header.
- **Keyword matching.** Every keyword comparison lowercases both sides in .NET with `ToLowerInvariant`, as the Oracle compiler does, and compares ordinally, because the engine's keyword table is lowercase, rule names are capitalized, and catalog keywords use their own casing.
- **Exclusions.** No bearer route serves rule text. Ability words and edition-change markers are out.
- **Sequencing.** The change carries roadmap checkpoint 3 as task group 2. It ran on 2026-12-02, before plan approval, so the owner approves the plan and the checkpoint together; it changed no data file, so nothing waits on approval. Decision record 0006 is accepted now and becomes current, superseding 0002, when this change archives. The main-spec requirement keeps its name; only its body changes.

## Context

- **Rules storage today.**
  - `RulesetStructureParser` (`src/backend/Grimoire.GameRules/Provenance/RulesetStructureParser.cs`, version `structural-v1`) returns each numbered line's number, parent, depth, order, a title for all-digit numbers, and a SHA-256 of the trimmed line, never the text.
  - `rules-ingest` (`Playtesting/Internal/Commands/RulesIngestCommand.cs`) keeps the first occurrence of each number and stores provenance and entries in `mtg_rulesets` and `mtg_rule_entries`.
  - The `rules` shape (`RulesShape.v1.json`, step at 900) creates or verifies those two tables and never alters them. A duplicate SHA-256 and parser version is refused.
- **The rules file's shape (owner's 2026-11-06 edition, read for counts and line positions only).**
  - It opens with a table of contents: the first numbered line (number `1`, line 13) recurs at line 183, just before the first subrule line (`100.1`, line 187). Because ingest keeps the first occurrence, every section and top-level rule today is stored from its table of contents line, with that line's order position.
  - After the last rule comes an end-of-file glossary whose numbered senses (`1.` to `5.`) also look like rule numbers.
  - 278 unnumbered lines begin with `Example:` and follow the rule they illustrate; none follows the last rule.
  - Three other unnumbered, non-blank lines inside the rules body continue the rule above them (after 205.4c, 509.1b, and 704.5z). The first unnumbered line after the last subrule (905.6) starts the end-of-file glossary, not a continuation.
  - It has 266 keyword rules: 195 under 702 and 71 under 701, not counting the general rules 701.1 and 702.1.
- **Decision records.** 0002 forbids storing or showing rule text. 0005 says rule text needs a new decision. The owner made it on 2026-12-01, and record 0006 holds it.
- **4a (`switch-bundles-to-compiled-cards`, archived 2026-12-02 at `3e66cc33`, `openspec/changes/archive/2026-12-02-switch-bundles-to-compiled-cards/`), Decision 3.** The grammar is `OracleGrammar.Starter` (`src/backend/Grimoire.GameRules/Compilation/OracleGrammar.cs`, parser version `oracle-parser-2`), a `Grammar` record with `Productions`, `CharacteristicRules`, `Keywords`, and `Blockers`.
  - **Keyword table.** `KeywordEntry(Name, Lowering, Capabilities)`: `Name` is lowercase, `Lowering` is an `OracleKeywordLowering` (`NotLowerable`, `KeywordAbility`, `IndestructibleEffect`, or `NoRecords`), `Capabilities` is a list in table order, and the derived `Lowerable` is true unless `Lowering` is `NotLowerable`. It has 29 entries: the 14 earlier ones (Indestructible now lowerable), plus Partner (`NoRecords`, no capability), Prowess, Extort, Skulk, eight landwalk forms, Shroud, Phasing, and Station.
  - **Productions that declare keywords.** A production (`GrammarRule`) has `Capabilities` and `KeywordFacts` (canonical field `keywordFacts`), the catalog keywords its wording accounts for, in catalog spelling. Four declare one: `keyword.enchant-creature` (`Enchant`), `activated.scry` and `triggered.self-enters-scry` (`Scry`), and `keyword.cycling` (`Cycling`).
  - **Generic keyword node.** The keyword slot accepts any keyword in a card's catalog keyword list, matched case-insensitively. A keyword not in the table becomes a recognized, not lowerable node with detail `keyword:<lowercased name>` (`OracleGrammar.KeywordDetailPrefix`) and no capability.
  - **Also landed.** A minimal legend rule (Decision 18): `characteristic.legendary-permanent` names `cap.legend-rule`, anchored on 704.5j and now present. And a browser fixture support manifest, `tests/Fixtures/playtest/e2e-seed/rules_support_manifest.jsonl`, which the `playtest` and `playtest-restart` e2e servers read through `Catalog__SeedDirectory`.
  - 4a's Decision 13 places this change after `report-engine-coverage`, assigns it checkpoint 3, and says the glossary must follow the keyword table's new shape.
- **`report-engine-coverage` (archived 2026-12-02 at `df932806`, merged as `0def7d23`, `openspec/changes/archive/2026-12-02-report-engine-coverage/`).** As built:
  - `Catalog` owns the one parsed support manifest behind 4a's `ICatalogSupportManifest` (`Features/Catalog/Contracts/CatalogSupportManifest.cs`).
  - `Catalog` embeds the capability taxonomy. Its reader, `CapabilityTaxonomy` (`Internal/RulesSupport/CapabilityTaxonomy.cs`), keeps each capability's id, name, kind, and rule numbers in a map by id. It keeps neither the `present` flag nor the file's order.
  - `Catalog` builds one in-memory snapshot per completed catalog import over the cards legal or restricted in at least one format. Each card (`RulesSupportSnapshotCard`) holds its stored `Keywords`, its `LegalFormats`, its `Decide` result (`Decision`, `Granted`), its effective `Tier`, and its `Assessment`.
  - The snapshot is reached through the internal `IRulesSupportReads.GetAsync` (`Internal/RulesSupport/RulesSupportSnapshots.cs`), which stays internal because every type in `Contracts/` is public. It answers `Ready`, `CatalogUnavailable` (including `catalog_privilege_denied` after a `42501`), or `SupportUnavailable` (a manifest reason or `snapshot_failed`). It refuses only an absent or incompatible catalog, so a caller checks readiness first.
  - Requests await one shared single-flight build per import (budgeted at 15 seconds p95, measured at 5.74 seconds). A failed build is remembered with backoff; there is no `building` state. The web host starts the build in the background at startup unless `Catalog:RulesSupport:BuildAtStartup` is off, and `GrimoireWebApplicationFactory` turns it off, so integration hosts build on demand.
  - Covered means granted by `CapabilityBundle.Decide`: `current`, tier `covered` or `verified`, and no catalog blocker.
  - Provenance carries no seed date (`seed_data_as_of` was dropped), and the format card list's provenance sits in `meta` because `data` is an array.
  - Its Decision 10 lists what the glossary may reuse: `IRulesSupportReads`, the label table, and the taxonomy reader.
  - It modified "Catalog Read Feature", which this change also modifies; this delta carries the synced text.
- **Catalog keywords.** The committed seed has 941 distinct card keywords across 39,412 Oracle cards: keyword abilities, keyword actions, ability words, and forms such as landwalk and typecycling names. 223 of the 266 keyword rule names equal a seed keyword exactly, and 238 when letter case is ignored. One seed keyword has a non-ASCII letter. The engine's keyword table (`OracleGrammar`) holds its names in lowercase. They live in `catalog_oracle_cards.payload` (`keywords` array), with no column or index, and the catalog list has no keyword filter.
- **Feature edges today.** `Playtesting` consumes `Catalog`'s published contracts. `Catalog` consumes nothing from `Playtesting`, and `Playtesting` publishes no type for other features. `Catalog`, `Decks`, and `Playtesting` reference the rules library. 4a added `Catalog`, limited to the read surface of "Pure Game Rules Library" (the manifest model, `CatalogCardFacts`, `CapabilityBundle.Decide`, and the reason sets). This change adds no `Catalog` use of the library; only `Playtesting` calls the new `Glossary` types.

## Goals / Non-Goals

**Goals:**

- A glossary entry for every keyword ability and keyword action of the loaded edition, with name, kind, rule number, official rule text and examples, engine status, parser recognition, coverage counts, example cards, and a link into catalog browse.
- Rule text only from the owner's local file, only in the database, never in Git, logs, or fixtures, and shown only on signed-in browser routes.
- Each rule stored from its body line, not the table of contents.
- No change to any existing table shape; the owner's database gains one table through `migrate`.
- Each missing input says what is missing: no edition, an edition without text, missing coverage data, or no catalog.
- Search over names, catalog keywords, rule numbers, and rule text, accessible and usable at phone width.
- Checkpoint 3 run and recorded.

**Non-Goals:**

- **Bearer exposure.** No `/api/v1` glossary operation, no public OpenAPI entry, and no bearer path to stored rule text (orchestrator decision, 2026-12-01).
- Ability words, the rules file's end-of-file glossary, and rules outside a mechanic's own subtree.
- The card rules overlay (`show-card-rules-overlay`, 5a), and links from a card's keyword list to the glossary. 5a makes those links with a frontend join: it reads the glossary list and matches a card's keywords against each mechanic's `catalog_keywords` under keyword equality, so `Catalog` never depends on `Playtesting`.
- Edition-change markers (changed, unchanged, or new since the previous edition). They need a second-edition read path and comparison for a page whose purpose is the current text. A later change may add them.
- Any change to card support, tiers, bundles, readiness, games, walks, AI policy, or fingerprints.
- A new OAuth scope, a keyword picker in the catalog filter panel, or a keyword index in the catalog shape.
- Removing `rules-ingest --url`, or storing text from it. A URL ingest keeps structure and provenance only, so no automated fetch ever puts rule text in the database.
- Any edit to decision record 0005 (5a's call).

## Decisions

### Decision 1: Decision Records

Record 0006 (`docs/decisions/0006-local-rule-text-in-the-app.md`) is written now with `Status: Accepted` and `Current state: Not current`, and names this change under `Becomes Current When`. It says signed-in users see the text in the browser only, and that the only committed glossary data is the alias table of Decision 2. The index lists it. Record 0005 is not touched.

Record 0002 keeps its status for now. The index says acceptance never claims something is running, and a record's current state says whether the app implements it. Until this change archives, the app and the main spec still forbid rule text, so 0002 is the current description. 0002's metadata list stays as the index defines it; one sentence in its Consequences names the accepted successor, as an in-place wording edit.

In the archive commit, after the main-spec sync:
- 0002 becomes `Superseded` in both fields, with `Superseded by` linking 0006, and loses the successor line;
- 0006 becomes `Current` with a dated line;
- the index rows change to match;
- `scripts/rules-coverage/README.md`, which cites 0002 for "no Comprehensive Rules text", cites 0006 and says the data holds no rule bodies or examples;
- `pnpm check:docs` passes.

The provenance requirement keeps its name, "Versioned Rules And Banlist Provenance Without Verbatim Redistribution", and only its body changes. `openspec/specs/deck-management-and-import/spec.md` cites that name, and the records link its anchor, so no reference needs to change. The name still fits: the text is stored locally and never redistributed.

*Alternative: supersede 0002 now.* Rejected: it would leave no current record for what runs.

### Decision 2: Mechanics Are Derived From The Edition, Not A Committed Registry

**The derivation.** For the latest completed ruleset with text, the library derives each mechanic as the "Mechanic Glossary Read Model" requirement defines:
- **Which rules.** Every keyword rule (701.N and 702.N, N of 2 or more) is one mechanic.
- **Kind.** `keyword_action` under 701 and `keyword_ability` under 702.
- **Name.** The first line of the rule's own text, trimmed, with one trailing period removed.
- **Identifier.** A slug of the name. On a clash, the later mechanic gets its rule number added.
- **Catalog keywords.** The name plus its aliases.
- **Capabilities.** The keyword table's capability lists for those keywords, the capabilities of every production that declares one of them in its `keywordFacts`, and taxonomy capabilities anchored on a rule in its subtree.
- **Parser recognition.** Read from 4a's grammar, not only the keyword table, because 4a's keyword slot accepts any catalog keyword as a generic node and productions declare keywords they consume (`activated.scry` and `triggered.self-enters-scry` declare `Scry`, `keyword.enchant-creature` declares `Enchant`, and `keyword.cycling` declares `Cycling`):
  - `lowerable`: a lowerable keyword-table entry names one of the mechanic's catalog keywords, or a production declares one in its `keywordFacts`;
  - `recognized`: a keyword-table entry names one and is not lowerable, and no production declares one;
  - `catalog_only`: neither holds, so only the generic keyword node (detail `keyword:<lowercased name>`, no capability) would read it. `report-engine-coverage` reports the same node as a card's `keyword:<name>` blocker, so a `catalog_only` mechanic and that blocker describe one gap.

**Engine status** (Decision 7) has a fourth value, `no_capability_needed`, for a `lowerable` mechanic with no capability. 4a lowers plain Partner "to no records" because deck construction already handles it; calling that `not_implemented` would be false. The page labels it "No engine support needed".

**Keyword equality.** Three sources spell the same keyword differently: `OracleGrammar`'s keyword table is lowercase (`"flying"`, `"first strike"`), rule names are capitalized, and seed keywords use their own casing. 223 of the 266 rule names equal a seed keyword exactly, and 238 do once case is ignored. Every keyword comparison in the glossary therefore lowercases both sides with `ToLowerInvariant` and compares with `StringComparer.Ordinal`: alias keys and targets, keyword-table and production lookups, catalog keyword matching, coverage counting, the catalog filter, and the drift check. Lowering happens in .NET, never in PostgreSQL, because PostgreSQL's `lower()` depends on the database's character-type setting and could disagree with .NET on the one non-ASCII seed keyword.

**One lowering.** Keyword equality uses `ToLowerInvariant` everywhere, in the library and in `Catalog`. That mirrors the compiler, which already lowers catalog keywords this way (`OracleCompiler.cs`, `OracleCharacteristics.cs`, `OracleTokens.cs`), so the glossary agrees with what the grammar matches.
- `TextCaseMapping.Downcase`, which catalog search text uses, differs from `ToLowerInvariant` only on U+0130. No seed keyword contains U+0130, so the difference cannot change a keyword match.
- Search text keeps its own mapping; nothing about search changes.
- No helper is shared across the library boundary, and slice C does not depend on slice A.

`MechanicKind`, the engine status, the parser recognition, and the match kind are public enums in `Glossary/`. `CanonicalNames` is internal to the library and lives in `Engine/StateEnums.cs`, so it is not used. Instead `Glossary/GlossaryNames.cs` has a public `NameOf` overload per enum, with an exhaustive switch that throws on an unmapped value, as `OracleGrammar.NameOf` does. That gives `keyword_ability`, `keyword_action`, and the other snake_case tokens. `GlossaryRepresentations` writes these to the wire, and `PublicSurface.txt` pins them.

**The only committed data.** `src/backend/Grimoire.GameRules/Glossary/KeywordAliases.cs` is a static table from a catalog keyword form to the mechanic name it belongs to, such as one landwalk or typecycling form, or a "Partner with" form. Slice A seeds it from the drift check's candidate report over the committed seed. A form joins only when the keyword rule's own text says the form is that mechanic; the implementer checks that by reading the local file, never by copying it.

**Why not the 266-entry registry of the first draft.**
- **It duplicates.** Names and kinds repeat what the edition already says. Capabilities repeat what 4a's keyword table now holds per keyword, as a list, and what the taxonomy's anchors already say. Three copies drift.
- **It costs upkeep.** A new edition with a new keyword would need a registry edit before the glossary showed it. Derivation shows it on ingest.
- **The edition is needed anyway.** The glossary's purpose is rule text. Without a loaded edition the page could only show names and counts, and the empty state tells the owner how to load one.
- **Identifiers still survive renumbering.** They come from names, so a URL like `/glossary/landwalk` outlives the 2026-11-06 renumbering of keyword actions. A renamed mechanic gets a new URL; the old one answers not found.

The alias table is the one piece neither the edition nor the keyword table knows. 4a's keyword table lists the landwalk forms with their capabilities, but not which rule they belong to.

**Following 4a's grammar.** The library reads the internal grammar `OracleGrammar.Starter` directly: its `Keywords` (`KeywordEntry(Name, Lowering, Capabilities)`, using the derived `Lowerable`), and each of its `Productions`' `KeywordFacts` and `Capabilities`. Characteristic rules declare no keyword facts and are not read. No capability ID is copied into glossary code. Task 1.2 confirmed these names on `main` at `3e66cc33`.

**Library rules the alias table must meet.** "Pure Game Rules Library" forbids mutable static state (a static array counts), hash-ordered collections, and any string order but the ordinal comparer. So `KeywordAliases` is an immutable sorted map built with the ordinal comparer, keyed by the lowered form, and the read model's lookups use sorted or immutable collections too.

**Staying in step.**
- **Default run (CI):** `KeywordAliasTests` checks that keys are unique, that no key equals its target, that no target is also a key, and that every key equals a keyword of the committed seed, all under keyword equality. Without an edition there is nothing else to check in CI.
- **Seed keywords.** Both checks read the keyword lists of every Oracle card in the committed seed print file, not only the Commander-legal cards that `CatalogSeedReader` returns. The design's counts (941 keywords over 39,412 Oracle cards) are over all cards. A small reader, `tests/Grimoire.GameRules.Tests/Glossary/SeedKeywords.cs`, opens that file the way `CatalogSeedReader` does and leaves the reader unchanged.
- **Owner-run:** `GlossaryDriftCheck` (`tests/Grimoire.GameRules.Tests/Glossary/GlossaryDriftCheck.cs`) is an explicit test that uses the local rules anchor check's environment variable and file rules. It derives the glossary from the local edition and fails when:
  - an alias target names no keyword rule;
  - a keyword-table entry resolves to no mechanic, directly or through an alias;
  - two keyword rules share a normalized name.

  It reports candidate aliases without failing, in two groups:
  - **contains:** after lowercasing, the seed keyword contains a mechanic's name;
  - **shares an ending:** the keyword and a mechanic's name end with the same run of at least four characters, shorter than the name.

  On the committed seed and the 2026-11-06 edition, 703 seed keywords resolve to no mechanic. The "contains" group lists 77 of them, including all 12 typecycling forms but only 3 of the 8 landwalk forms. The "shares an ending" group brings the total to 204 and holds the other 5 landwalk forms, because those share only "walk" with the landwalk rule's name; it also lists Wind Walk, which is not a landwalk form and stays out of the alias table. Whole-word matching, the earlier rule, found none of the typecycling forms. The report is long but never fails, and task 3.3 reads it to seed the alias table. It prints numbers, IDs, and seed keyword names only. The rules-coverage README's owner-run procedure gains one step for it.

### Decision 3: Ability Words Are Out

Orchestrator decision, 2026-12-01. Ability words have no rules meaning of their own and no keyword rule, so the derivation never produces them, and the alias table may not name them. The catalog keyword filter still accepts them by URL (`keywords[]=Landfall`).

### Decision 4: Rule Text Lives In A New Table With Its Own Shape

**Why a new table.** `migrate` never alters a shape it finds, so a text column on `mtg_rule_entries` would make every existing database `incompatible`. A new table in a new shape is created where it is missing and verified where it exists.

**Schema** (`Playtesting/Internal/Persistence/RulesTextShape.v1.json`, DDL in `RulesTextShapeDdl.cs`):

```sql
CREATE TABLE public.mtg_rule_texts (
    id uuid NOT NULL,
    ruleset_id uuid NOT NULL,
    number character varying(255) NOT NULL,
    body text NOT NULL,
    examples jsonb NOT NULL,
    inserted_at timestamp(0) without time zone NOT NULL,
    CONSTRAINT mtg_rule_texts_examples_must_be_array CHECK (jsonb_typeof(examples) = 'array')
);
ALTER TABLE ONLY public.mtg_rule_texts ADD CONSTRAINT mtg_rule_texts_pkey PRIMARY KEY (id);
CREATE UNIQUE INDEX mtg_rule_texts_ruleset_id_number_index
    ON public.mtg_rule_texts USING btree (ruleset_id, number);
ALTER TABLE ONLY public.mtg_rule_texts
    ADD CONSTRAINT mtg_rule_texts_ruleset_id_fkey FOREIGN KEY (ruleset_id)
        REFERENCES public.mtg_rulesets(id) ON DELETE CASCADE;
```

No `updated_at`: rows are never updated, and the web role cannot update them. The foreign key points at `mtg_rulesets(id)` like the entries' does, so the rules shape's verification sees nothing new.

**The step needs the rules shape.** The foreign key needs `mtg_rulesets`, so `AddRulesShapeStep` registers the rules text step and its owned table together with the rules shape step, and any test that removes the rules step removes both. Tests that drop the ruleset tables change too:
- `MigrateWithoutRulesStepAsync` (`tests/Grimoire.Server.IntegrationTests/Decks/Persistence/DecksPersistenceTestSupport.cs`), used by `DeckRulesStepPostgreSqlTests`, removes the rules text step and `mtg_rule_texts` with the rules step. Its count assertion grows by two.
- The plain `DROP TABLE … mtg_rulesets` in `RulesShapePostgreSqlTests`, `PlaytestingAvailabilityPostgreSqlTests`, and `PlaytestRulesetReaderPostgreSqlTests` drops `mtg_rule_texts` first.
- `RulesShapePostgreSqlTests`' `DROP … CASCADE` either drops `mtg_rule_texts` too, or its next `migrate` expects the rules text step's refusal.
- `CatalogShapePostgreSqlTests` builds its platform facts from a hard-coded owned-table list that includes `RulesShape.QualifiedTableNames`. It gains the rules text shape's table, or its no-violation assertions fail on the web role's grant on `mtg_rule_texts`.

**Step.** `RulesTextShapeStep` at `MigrationStepOrder.RulesTextShape = 950` mirrors `RulesShapeStep`:
- a read-only preflight for ownership and name and type collisions;
- create-or-verify in one transaction, then the `rules_text` stamp with `v1`;
- a grant list of exactly `SELECT, INSERT` on `mtg_rule_texts`;
- owned-table registration, and privilege facts forbidding `UPDATE`, `DELETE`, `TRUNCATE`, `REFERENCES`, and `TRIGGER`.

Feature availability adds a `RulesText` probe. Ingest requires it, and the glossary uses it only to choose the `unavailable` rules state. `PlaytestingAvailability` is a positional record built in test hosts outside this change (`Playtesting/Http/PlaytestHttpTestHost.cs`), so `RulesText` is an init-only member defaulting to `available`, and those callers do not change. The probe sets it explicitly on every path, including the closed-gate and failed-read paths, so it never fails open; a test proves a mismatched marker gives `RulesText` `absent`.

**Parser.** `RulesetRuleEntry` gains `Body` (string) and `Examples` (`ImmutableArray<string>`), and `RulesetStructureParser.Version` becomes `structural-v2`.
- `Body` is the regex's existing `body` group, trimmed, followed by each continuation line after a line feed. A continuation line is a later non-blank unnumbered line, trimmed, that does not start with `Example:`, before the next numbered line.
- Each later line, trimmed, that starts with `Example:` (ordinal) is added to the current numbered line's examples until the next numbered line.
- Blank lines and lines before the first kept numbered line are dropped. When some numbered line's number contains a period, every line after the last such line is dropped too, so the last subrule never carries a continuation line or example; when none does (as in `RulesetStructureParserTests`' one-line `100. General`), nothing is cut. On the 2026-11-06 layout that keeps the three continuation lines inside the rules body and drops the end-of-file glossary, which starts right after the last subrule.
- Entry digests stay the SHA-256 of the trimmed numbered line.
- The class summary changes from "never returns rule bodies" to "returns rule text for storage; callers must never print it".

**Table of contents (the first-occurrence fix).** The parser, not ingest, now decides which occurrence of a number is kept, so the local anchor check and ingest agree:
1. When some numbered line's number contains a period, find the number of the first numbered line. If that number occurs again before the first numbered line whose number contains a period, every line before that second occurrence is a table of contents and is skipped. A source with no such line skips nothing.
2. Of the remaining lines, keep the first occurrence of each number, with that occurrence's examples.

On the 2026-11-06 layout, step 1 skips lines 13 to 182, and step 2 keeps the body occurrences of sections 1 to 9 over the end-of-file glossary's numbered senses. A file with no table of contents skips nothing: its first number recurs, if at all, only after the first subrule. Ingest's `FirstOfEachNumber` stays as a guard and now finds nothing to drop. Section and top-level titles and line digests do not change, because the table of contents lines and body lines are identical on that layout. Order positions move to the body, which puts top-level rules beside their subrules in source order. That is what the glossary's subtree ordering needs, and it is part of why the parser version changes.

**Ingest.**
- `IsStorable` also checks `Body` and every example.
- For a `--file` source, one `RuleTextRow` per entry is added in the same `SaveChangesAsync`. A `--url` source stores no text row, so a URL ingest reads as `no_text` and no automated fetch ever puts rule text in the database.
- A `--file` source whose SHA-256 and parser version match a completed ruleset with no text rows (one fetched by URL) adds that ruleset's text rows in one transaction and changes nothing else. The unique `(source_sha256, parser_version)` index would refuse a second ruleset row, and filling in text avoids it without any shape change. Any other match is refused as a duplicate, as today. Two fill-ins of the same ruleset can race. The loser hits the unique index `mtg_rule_texts_ruleset_id_number_index`, and the command maps that violation, as it maps `SourceIndex` today (`RulesIngestCommand.cs`), to the duplicate outcome: exit `2`, no row added.
- Diagnostics live in `Infrastructure/Diagnostics/DiagnosticEvents.Playtesting.cs`. Event 2180 (`RulesIngestCompleted`) gains a numeric text-row count and a `text_added` outcome for the fill-in case. The rules text shape step logs four new events in the rules shape block, where 2170 to 2173 are taken: 2174 `PlaytestRulesTextShapeCreated`, 2175 `PlaytestRulesTextShapeVerified`, 2176 `PlaytestRulesTextShapeRefused`, and 2177 `PlaytestRulesTextShapeOwnershipRefused`. The block comment changes to "the rules and rules text shape steps", and `DiagnosticEventRegistryTests` covers the new events. No event carries text. The delivery-and-operability "Playtest Diagnostics" requirement assigned 2170–2199 to "the rules shape step" and the ingest modes, which does not name the new step, so this change carries a small delta for it. `report-engine-coverage` and 4a both modify "Structured Redacted Local Diagnostics"; this change does not touch that requirement.

**Where the version bump lands.** Slice A changes the parser and its version together, so that slice also updates the three tests that read the parser's output or version:
- `RulesetStructureParserTests` (the version);
- `tests/Grimoire.Server.IntegrationTests/Playtesting/Commands/RulesIngestPostgreSqlTests.cs` (asserts `structural-v1` at line 52);
- `LocalRulesAnchorCheckLogicTests` (the summary's parser line, and entry counts that now equal distinct numbers).

`RulesIngestPostgreSqlTests.ARepeatedRuleNumberKeepsItsFirstLine` also changes meaning. It ingests a contents list (`100.`, `903.`) before the rules and today expects the contents lines to win: numbers `[100, 903, 100.1, 100.1a, 903.1]` at order positions `[1, 2, 5, 6, 8]`. With the table-of-contents skip, the body lines win: `[100, 100.1, 100.1a, 903, 903.1]` at `[4, 5, 6, 7, 8]`. Slice A rewrites it as `TableOfContentsLinesYieldToTheRulesBody`, with that expectation and a summary saying the body occurrence is stored.

Slice B touches two more pins when `PlaytestingDbContext` maps `mtg_rule_texts`. `ArchitectureBoundaryTests` pins Playtesting's mapped tables to the four it maps today, and gains `mtg_rule_texts`. `PostgreSqlFixture` builds schemas for tests that skip `migrate`. `ApplyMigrationsDirectlyAsync` runs each shape's DDL, ending with `RulesShapeDdl.CreateSql`, and grants nothing; `GrantWebPrivilegesAsync` grants the web role `SELECT, INSERT` on the ruleset tables. The first gains a `RulesTextShapeDdl.CreateSql` run after the rules shape DDL, and the second gains the same grant on `mtg_rule_texts`. `PersistencePostgreSqlTests`' allowed owned-table list gains the rules text shape's table.

Other `structural-v1` literals in the test suite are stored fixture values that do not come from the parser, and stay.

**The local anchor check.** It reads the parser's output, so the version bump changes what it sees. It now gets one entry per number with body-line digests, instead of every occurrence. `LocalRulesAnchorCheck.Diff` and `Index` group entries by number and join their digests; with one entry per number the join is a no-op, and the comment saying "only top-level numbers repeat in an edition" becomes "each number occurs once". Slice A updates that comment and the logic tests. Missing-number results are unchanged, because the same numbers are present. Entry counts and the diff statuses of section and top-level numbers may change, because those numbers no longer join table-of-contents and glossary lines. Task 3.2 records the check's output before and after the bump, and explains every line that differs.

**Re-ingest.** A database whose latest ruleset was stored under `structural-v1` reads as `no_text`. The owner runs `pnpm rules:ingest --file <name> --rules-version <version> --effective-date <date>` on the same file, repeating the version and date given the first time, because an absent rules version falls back to the source SHA-256. That is a new SHA-256 and parser-version pair, so it is accepted and becomes the latest completed ruleset. Old rulesets are kept; the web role cannot delete them.

**Effect on playtest snapshots.** The playtest snapshot's `RulesetManifest` includes `parserVersion` (`Snapshots/Manifests.cs`), and the bundle digest covers the manifest (`Snapshots/SnapshotBundle.cs`). Sessions started after the re-ingest therefore record `structural-v2` and get a different snapshot digest from sessions started before it, even though the rules engine is unchanged. Sessions already running keep their snapshot. This is expected: the digest records which ruleset a session read. No fingerprint or walk changes, because walk fixtures pin their own manifests.

### Decision 5: Identifiers, Duplicates, And Subtrees

- **Normalized name.** The name lowered with `ToLowerInvariant`, as keyword equality does. The identifier replaces each run of characters other than ASCII letters and digits with one hyphen and trims hyphens at the ends.
- **Duplicates.** Two keyword rules with the same normalized name keep only the first in source order. The drift check fails on this, so it never reaches the owner silently. Two names with the same identifier (such as a hyphen against a space) keep the first identifier, and the later one gets `-` plus its rule number with periods as hyphens.
- **Subtree.** A mechanic's rules are every stored entry whose number equals its keyword rule's or starts with it followed by `.` or a lowercase letter, in order-position order. Depth is relative: the keyword rule is 0 and its lettered subrules are 1. The keyword rule's own text is the name, so the page shows it as the heading of the rules list.

### Decision 6: One Edition At A Time

The glossary reads only the latest completed ruleset, as readiness does, and shows which edition its text comes from. It does not compare editions. Edition-change markers would need a second ruleset read, a pairing rule, and a comparison that ignores the 2026-11-06 renumbering, all for a page whose purpose is the current text. They are a non-goal, and a later change can add them on top of name-derived identifiers.

### Decision 7: Engine Status, Coverage, And Examples Come Through One Catalog Contract

This change computes no support data. It reuses `report-engine-coverage`'s, as that change's Decision 10 offers, through one new published `Catalog` contract, `ICatalogMechanicSupport` (`Features/Catalog/Contracts/PlaytestCatalogMechanics.cs`, named like the other contracts Playtesting consumes, `PlaytestCatalogCards.cs` and `PlaytestCatalogOracleNames.cs`). `Catalog` implements it in `Internal/PlaytestSupport/CatalogMechanicSupport.cs`, registered by `AddCatalogPlaytestSupport` (`CatalogPlaytestSupportServiceCollectionExtensions.cs`) beside the other contracts Playtesting consumes, over its embedded taxonomy, its internal `IRulesSupportReads`, and its list query. It uses only the per-card data the snapshot exposes: each card's stored keywords, legal formats, and `Granted` decision. `report-engine-coverage` computes no per-capability or per-keyword counts. `CapabilityTaxonomy` keeps only id, name, kind, and rule numbers in a map by id, so slice C extends it to keep each capability's `present` flag and the file's order, leaving its existing members, the blocker labels, and the rules support routes unchanged. The contract's tests, including those for the `present` flag and order, go in `tests/Grimoire.Server.IntegrationTests/Catalog/PlaytestSupport/CatalogMechanicSupport*` beside the existing Playtesting contract tests, using `PlaytestCatalogTestHost.cs`; `RulesSupportReferenceDataTests` is not edited. It needs no library member beyond the read surface 4a lets `Catalog` use; the taxonomy is embedded JSON and keyword cards come from SQL.

| Method | Answers | Source |
| --- | --- | --- |
| `CapabilityPresence()` | Every taxonomy capability, in taxonomy order, with its present flag and rule anchors | The embedded taxonomy, compiled into the server, so it is always available |
| `KeywordCoverageAsync(keywordSets)` | Per set of catalog keyword names: the support state (`available` or `unavailable`). While `available`, the number of distinct Oracle cards legal or restricted in Commander with a keyword equal to any name in the set, and how many of those count as covered (granted by `CapabilityBundle.Decide`) | The current snapshot, with keyword equality applied in .NET. `stale`, `not_assessed`, and catalog-blocked cards count as not covered, as in that change. A set counts as a union, so a card with two landwalk forms counts once |
| `KeywordCardsAsync(keywords, limit)` | The catalog state, and while `available`, the keyword-filtered browse total and its first concepts | The catalog list query (Decision 10) |

`KeywordCoverageAsync` follows `report-engine-coverage`'s lifecycle: with no snapshot for the current import, it awaits the same shared single-flight build the format routes await (budgeted there at 15 seconds p95), and a cancelled request stops waiting without stopping the build. A remembered build failure or an unavailable support manifest answers `unavailable`, and the glossary still serves everything else. Keyword coverage also answers `unavailable` while the catalog is `absent`, `incompatible`, or `not_ready`, and when a permission failure (`42501`) ends its read, rather than throwing. Commander is the only format counted, because the support manifest covers Commander-legal cards only: a card counts when its `LegalFormats` holds `commander`. The glossary does not separate `verified` from `covered`. `IRulesSupportReads` refuses only an absent or incompatible catalog, so `KeywordCoverageAsync` checks catalog readiness first and answers `unavailable` for `not_ready` without reading; it maps `CatalogUnavailable` and `SupportUnavailable` to `unavailable`. Integration hosts turn `Catalog:RulesSupport:BuildAtStartup` off, so the contract's tests build the snapshot through their first read, which is the awaited-build case.

Engine status uses `CapabilityPresence()` and parser recognition:
- `implemented` when the mechanic has at least one capability and all are present;
- `partial` when some are present;
- `no_capability_needed` when it has no capability and its recognition is `lowerable` (labelled "No engine support needed");
- `not_implemented` otherwise.

*Check against the built change (task 1.2, 2026-12-02, `main` at `df932806`).* The snapshot keeps each card's stored keywords, legal formats, and `Decide` result, so keyword coverage needs no change to its builder and no second pass. `IRulesSupportReads` awaits the shared build and reports a remembered failure, and the list query serves `KeywordCardsAsync`. The one gap is capability presence: the taxonomy reader drops `present` and the file's order, and slice C extends it as above. The main specs do not limit which taxonomy fields `Catalog` reads, so this needs no delta; `scripts/rules-coverage/README.md`, which says the server reads only four fields, changes with it (Decision 14).

### Decision 8: The Glossary Lives In `Playtesting`

Three homes were weighed, judged by how many feature edges and library consumers each adds.

| Home | Rule text | Support data and examples | New edges | Verdict |
| --- | --- | --- | --- | --- |
| `Playtesting` | Its own tables | One new published `Catalog` contract | None: `Playtesting` already depends on `Catalog` | Chosen |
| `Catalog` | Needs a new published `Playtesting` contract | Its own | `Catalog` to `Playtesting`, while `Playtesting` already depends on `Catalog`: a cycle through contracts, and `Playtesting` would stop being "publishes no type" | Rejected |
| A new rules-reference feature | Needs a `Playtesting` contract, or moves the ruleset tables, contexts, shape, and ingest out of `Playtesting` | Needs the `Catalog` contract | Two new edges and a third library consumer, or a table-ownership migration | Rejected: most moving parts for no behavior gain |

`Playtesting` owns the rule tables, the ingest, and a rules-library reference. The one thing it lacks, support data and catalog examples, comes over the edge it already has. The feature's name is narrower than its job now; a rename, or moving the rules reference out together with the tables, is a later cleanup.

**The edge stays one-way for 5a too.** When 5a links a card's keywords to glossary entries, the Vue app joins them: it reads the glossary list once and matches each card keyword against the mechanics' `catalog_keywords` under keyword equality. No server code in `Catalog` asks `Playtesting` for anything.

**Library** (`Grimoire.GameRules/Glossary/`, public):
- `MechanicGlossary.Build(edition, capabilities)` returns the rule-dependent model. `edition` is a `GlossaryEdition` value: ruleset provenance plus `(number, orderIndex, body, examples)` rows. `capabilities` is presence plus rule anchors. The alias table and keyword table are read inside the library.
- `MechanicGlossary.Search(model, query, kind, status)` returns ordered matches with their match kinds.

Both are pure, with ordinal and invariant comparisons only, and are covered by the purity and determinism tests.

**Server** (`Playtesting/Internal/Glossary/GlossaryReadService`):
1. Probe `rules` and `rules_text`. If either is unavailable, the rules state is `unavailable` and no rule table is read.
2. Read the latest completed ruleset with readiness's ordering, and whether it has text rows (one `EXISTS`).
3. When it has text, read its 701 and 702 rows (`number LIKE '701.%' OR number LIKE '702.%'`) from `mtg_rule_texts` joined to `mtg_rule_entries`, in one read-only transaction.
4. Build the rule-dependent model once per ruleset identifier, in a singleton cache of one entry, and only once that ruleset has text rows. The model includes capabilities and their presence. Presence comes from the taxonomy embedded in the server at build time, so it never changes within a process and is safe to cache with the rules. Entries are never updated and a ruleset's text rows are all added in one transaction, so the key is exact even when text is filled in after a URL ingest.
5. Per request, read keyword coverage through `ICatalogMechanicSupport` (one call for all mechanics' keyword sets) and attach it to the cached model, then apply search and filters. Capability presence is read once, when the model is built (step 4). The detail operation also asks for 12 example cards.

No glossary operation returns `503`.

### Decision 9: Routes And The Auth Boundary

| Route | Pipeline and auth | Failures |
| --- | --- | --- |
| `GET /app-api/rules/mtg/mechanics` | Authenticated-session policy; application OpenAPI document | Problem Details `400` (the catalog list's invalid-request shape), `401` |
| `GET /app-api/rules/mtg/mechanics/{id}` | Same | Adds `404` `urn:grimoire:problem:mechanic-not-found`, carrying `rulesState`, declared in `Playtesting/Internal/Glossary/GlossaryProblems.cs` |

Order inside each operation: the session policy, then query validation, then reads. `{id}` is matched against the derived identifiers only; nothing from it reaches SQL. A bearer token without a session gets `401`, as on every `/app-api` route. Nothing is mapped under `/api/v1`, and the public OpenAPI document gains nothing from the glossary. A test asserts both. The routes are mapped in `PlaytestingModule` through a `GlossaryEndpoints` class.

### Decision 10: Catalog Keyword Filter

`CatalogParameterBinder` binds `keywords[]` and plain `keywords` like `types[]`: trimmed, blanks dropped, order kept. Both catalog transports get it, so bearer clients can filter catalog cards by keyword; no rule text is involved. Catalog search adds one predicate when any keyword is given:

Keyword equality is applied in .NET, not in SQL:
1. `Catalog` keeps, per latest completed import identifier, the catalog's distinct stored keyword spellings, read with one query, `SELECT DISTINCT jsonb_array_elements_text(c.payload -> 'keywords') FROM public.catalog_oracle_cards AS c WHERE c.game = 'mtg' AND c.provider = 'scryfall'`, with the same game and provider scope as `CatalogSearchSql`'s base filter (about 950 values). The identifier check is the same one indexed read the support snapshot uses.
2. The request's keywords are lowercased with `ToLowerInvariant` and matched ordinally against the lowercased spellings, giving the exact stored spellings to look for. When none matches, the result is empty.
3. The search adds one exact predicate:

```sql
EXISTS (
  SELECT 1 FROM jsonb_array_elements_text(c.payload -> 'keywords') AS k(value)
  WHERE k.value = ANY(@keyword_spellings))
```

So PostgreSQL's `lower()`, whose behavior depends on the database's character-type setting, never decides a match, and the one non-ASCII seed keyword matches the same way the glossary and coverage match it. The catalog shape and its indexes do not change. The filter scans the Oracle cards the other predicates leave, at most about 39,000 rows. Slice C records its p95 and stops for the owner if a keyword browse is more than twice as slow as the same browse without it.

The filter options endpoint offers no keywords; the list shows "Keyword" chips from the URL only.

`KeywordCardsAsync` takes keyword names and a limit of at most 24. It runs the list query with only the keyword filter, page 1, in the list's order, and returns the catalog state, the total, and the first concepts as `(Id, Name, TypeLine, ManaCost, ThumbnailUri)`, with the list's display-print rules. A test proves its total and order equal the list operation's for the fixture catalog.

### Decision 11: Wire Shape

List. The mechanic name and rule number are real (keyword-rule names and rule numbers may be committed, per record 0006); every count is a placeholder:

```json
{
  "data": [
    {
      "id": "flying",
      "name": "Flying",
      "kind": "keyword_ability",
      "rule_number": "702.9",
      "engine_status": "implemented",
      "parser_recognition": "lowerable",
      "catalog_keywords": ["Flying"],
      "coverage": { "covered": 120, "total": 2900 },
      "match": null
    }
  ],
  "meta": {
    "total_entries": 1,
    "rules": { "state": "available", "rules_version": "2026-11-06", "effective_date": "2026-11-06", "parser_version": "structural-v2" },
    "coverage": { "state": "available" }
  }
}
```

Detail adds the following. The subrule and example texts are placeholders, and the depth 0 text is the keyword rule's name:

```json
{
  "rules": [
    { "number": "702.9", "depth": 0, "text": "Flying", "examples": [] },
    { "number": "702.9a", "depth": 1, "text": "Placeholder text for a subrule.", "examples": ["Example: Placeholder example text."] }
  ],
  "capabilities": [ { "id": "cap.basic-combat-keywords", "present": true } ],
  "examples": { "catalog_state": "available", "total": 2900, "cards": [ { "id": "00000000-0000-0000-0000-000000000001", "name": "Placeholder Card", "type_line": "Creature", "mana_cost": "{1}{W}", "thumbnail_uri": null } ] }
}
```

`meta.total_entries` counts the summaries in `data` after the query and filters, so it is 266 only for an unfiltered list of the 2026-11-06 edition. Names are snake_case, as in the catalog contract. Representation records live in `Playtesting/Internal/Glossary/GlossaryRepresentations.cs`.

### Decision 12: Frontend

- **Feature:** `src/frontend/src/features/glossary/` with:
  - `index.ts` (route records, type-only and `import()` imports, registered in `src/frontend/scripts/check-boundaries.mjs`);
  - `GlossaryListView.vue`, `GlossaryDetailView.vue`, `MechanicStatusBadge.vue`, `RuleTextList.vue`, and `ExampleCards.vue`;
  - `useGlossary.ts` (TanStack Query hooks).
- **API:** `src/frontend/src/api/glossary.ts` in the app-owned adapter, with `listMechanics({ q, kind, status })` and `getMechanic(id)`. The URL and adapter call the filter `status`; the adapter sends it as the API's `engine_status` with the same value, and drops an unknown value before sending. Both functions return typed success or Problem outcomes. Query keys are `['glossary', 'list', q, kind, status]` and `['glossary', 'mechanic', id]`, with a 5-minute stale time. The first read after a catalog import may wait for the support snapshot build; the loading state says the counts are being prepared.
- **Header:** a "Glossary" `RouterLink` in `AppShell.vue`, next to `report-engine-coverage`'s "Rules Support" link, shown whenever the session is signed in.
- **URL state:** `q`, `kind`, and `status`. Input is debounced 300 milliseconds and written with `router.replace`. Unknown `kind` or `status` values are dropped. A `q` over 100 characters shows the validation message and sends no request.
- **Catalog list:** reads `keywords[]` into filter state, renders a removable chip "Keyword: <value>" per value, and carries keywords through back-to-search and print-family links. The Filters dialog gains no keyword group.
- **Registration files.** The entrypoint lint rule's file list is in `src/frontend/eslint.config.js`; `check-boundaries.mjs` only tests that rule, so slice E edits both. `src/frontend/src/app/admin.test.ts` pins the Primary Navigation link list and gains "Glossary".
- **Accessibility:**
  - one `h1` per route, with `h2` sections (Rules, Engine Support, Coverage, Example Cards);
  - results in a `ul`, and status as text, not color alone;
  - the polite live region for the result count, loading, and errors;
  - examples labelled "Example" once: stored examples keep their leading `Example:`, and `RuleTextList.vue` removes that prefix (and the space after it) for display, so the label is not doubled;
  - a rule's continuation lines kept on their own lines (`white-space: pre-line`);
  - interpolation only, never `v-html`;
  - card names as thumbnail `alt` text.
- **Mobile:** single column under 768 pixels, `overflow-wrap: anywhere` for rule text and numbers, controls above results, and a two-column example grid at 390 pixels.
- **Budget:** a lazy `glossary` chunk group of at most 40 KiB gzip, added to `src/frontend/scripts/check-bundle-budgets.mjs`.

### Decision 13: Tests (Synthetic Only)

No test reads the real rules text except the two explicit local checks, which print no text.

**Fixtures.**
- `tests/Fixtures/glossary/rules-edition.txt`, a synthetic edition with:
  - a table of contents;
  - general rules 701.1 and 702.1;
  - keyword rules with synthetic mechanic names in capitalized words, lettered subrules with placeholder text, and `Example:` lines;
  - a continuation line under a subrule, and blank lines;
  - unnumbered lines and numbered senses after the last subrule;
  - two keyword rules whose names differ only by a hyphen.
- `tests/Fixtures/glossary/rules-edition-renumbered.txt`, the same edition with one mechanic under a different number, for the identifier test.
- A no-table-of-contents fixture for the parser.
- The existing `tests/Fixtures/playtest/e2e-ingest/rules.txt`, extended with a 702 keyword rule whose name is a keyword in `tests/Fixtures/catalog/catalog.v1.data.sql`, such as `Flying`, with placeholder subrule and example text. The fixture ends at `903.1`, so the new rule is inserted before `903.`; appended after `903.1`, it would become the last subrule and the cut rule would drop its example. A keyword-rule name may be committed; its subrules may not. The browser rows run on the `playtest` e2e server, which ingests this fixture, so the glossary there has an edition with text, except the `no_ruleset` row, which runs on the `available` e2e server, where no ruleset is ingested.
- **Support data on the e2e servers (4a Decision 18).** The `playtest` server reads its support manifest from `tests/Fixtures/playtest/e2e-seed/`, which covers every Oracle card the three catalog fixture SQL files load, so keyword coverage there is `available` over the fixture catalog. Browser rows assert the coverage state and labels, not counts. The manifest's `cardsSha256` hashes only those three SQL files, so extending `rules.txt` needs no manifest regeneration. Slice E adds no catalog row; a later change that does regenerates that manifest and reruns `BrowserFixtureManifestAgreementTests`. The `available` server reads the committed seed manifest, and its only glossary row checks `no_ruleset`.

Library tests use synthetic alias and keyword-table inputs through internal overloads where the real tables would tie a test to real names.

| Layer | Tests |
| --- | --- |
| Library | Parser: text, continuation lines, examples, blank-line drop, lines after the last subrule dropped, table-of-contents skip, end-of-file senses, no-table-of-contents file, `structural-v2`. Anchor check logic tests for one entry per number. Aliases: default-run checks under keyword equality. Read model: every rules state, derivation, kinds, general rules excluded, identifiers and clashes, identifiers kept across renumbering, duplicates, subtree order and depth, capabilities from table and anchors, parser recognition, keyword casing that differs across the rule name, keyword table, and catalog keyword, every engine status, every match kind and ordering, determinism, purity. Explicit: `GlossaryDriftCheck` skipped without a file. `PublicSurface.txt` updated |
| Server unit | Keyword binder, keyword spelling expansion including a synthetic uppercase non-ASCII spelling, lowered with `ToLowerInvariant`, glossary query validation, the architecture rule that `Playtesting` uses only published `Catalog` contracts, no `/api/v1` glossary route |
| Integration | Rules text shape: create on clean, add to an existing v1 rules database with rows, verify, mismatch and partial refusal, ownership, collisions, grants, the excess-privilege fact. Ingest: text rows, continuation lines, examples, table-of-contents skip through the real command, `--url` through a local stub storing no text, text filled in by a later `--file` of the same bytes, re-ingest of a `structural-v1` source, duplicates, failed and unstorable sources, captured output and logs holding no fixture rule body or example, exit `3` without the shape, the new diagnostic events. Mechanic support contract: union counts with differing case, a shared build awaited, `unavailable` for a missing manifest and a remembered build failure, keyword cards equal to the list's first page. Glossary: every rules state including `no_text` after a URL ingest, coverage unavailable, catalog not ready, session refusals, `400` and `404`, read-only statements. OpenAPI: the application document regenerated; the public document unchanged except catalog `keywords[]` |
| Frontend unit | Adapter, URL state, debounce, status text, markup-like text rendered literally |
| Browser (on the `playtest` e2e server unless noted) | `glossary.e2e.ts`: header link, search, kind, shared URL, detail with synthetic text, the browse-all link to catalog chips, and the `no_ruleset` state on the `available` e2e server, which has no ruleset. `glossary-accessibility.e2e.ts`, a per-feature file like `playtest-accessibility.e2e.ts` with the matrix's helpers from `src/frontend/e2e/support/fixtures.ts`: both routes, available and empty states, at 390 and 1440 pixels, in the matrix's three color schemes (light, dark, and a stored choice that contradicts the operating system setting). A per-feature file keeps the glossary out of the shared `accessibility-matrix.e2e.ts` ("Split On Second Touch" in `docs/development/parallel-changes.md`) |

### Decision 14: Documentation

- `README.md`: a Glossary row in the features table; the catalog `keywords[]` filter; rules text loads from a local file and shows only in the browser.
- `docs/architecture.md`: the glossary in the `Playtesting` section (routes, pipeline, auth boundary, the `Catalog` contract edge, read model, cache), `mtg_rule_texts` and the `rules_text` shape, the step order, grants, and `rules-ingest` storing text and skipping the table of contents.
- `docs/development/development.md`: loading rules for the glossary locally (the owner downloads by hand into `.tmp/catalog-imports/`, then `pnpm rules:ingest --file <name>`), synthetic fixtures, the drift check.
- `docs/operations/operations.md`: "What is stored" for `rules-ingest` (text from `--file` only; `--url` stores structure only, and a later `--file` of the same bytes fills in its text); re-ingest after upgrade, repeating `--rules-version` and `--effective-date`, and that new playtest sessions then record a different snapshot digest; the glossary's rules states and their fixes; the `rules_text` shape and events 2174 to 2177 in migrate diagnosis.
- `scripts/rules-coverage/README.md`: the drift check in the owner-run rules-file procedure, and the server's taxonomy reads now include each capability's `present` flag.
- `docs/architecture.md`'s Catalog internal-areas line: `Internal/PlaytestSupport` also holds the mechanic support contract's implementation, and the list of contracts Playtesting consumes gains `ICatalogMechanicSupport` (`PlaytestCatalogMechanics.cs`).

### Decision 15: Slices, Ownership, And Review Gates

| Slice | Write set | Depends on |
| --- | --- | --- |
| Checkpoint 3 | `scripts/rules-coverage/data/**` (only if a mapping correction is found), this design's Re-Plan Checkpoint section | 4a and `report-engine-coverage` archived; run before plan approval at the orchestrator's request (2026-12-02), and approved with the plan |
| A. Rules library | `src/backend/Grimoire.GameRules/Provenance/RulesetStructureParser.cs`, `src/backend/Grimoire.GameRules/Glossary/**`, `tests/Grimoire.GameRules.Tests/Glossary/**` (including `GlossaryDriftCheck.cs` and `SeedKeywords.cs`), `Provenance/RulesetStructureParserTests.cs`, `RuleIndex/LocalRulesAnchorCheck.cs` and its logic tests, the shared `PublicSurface.txt` and `Architecture/**` lists, `tests/Fixtures/glossary/**`, and in `tests/Grimoire.Server.IntegrationTests/Playtesting/Commands/RulesIngestPostgreSqlTests.cs` the parser-version assertion and `ARepeatedRuleNumberKeepsItsFirstLine` | Checkpoint 3 |
| B. Persistence and ingest | `Playtesting/Internal/Persistence/**`, `Playtesting/Internal/Commands/**`, `Infrastructure/Persistence/PlatformPersistenceContracts.cs`, `Infrastructure/Diagnostics/DiagnosticEvents.Playtesting.cs`, the availability probe, their integration tests including `Diagnostics/DiagnosticEventRegistryTests.cs`, the Playtesting table pin in `tests/Grimoire.Server.Tests/ArchitectureBoundaryTests.cs`, in `tests/Grimoire.Server.IntegrationTests/Persistence/PostgreSqlFixture.cs` the `RulesTextShapeDdl.CreateSql` run in `ApplyMigrationsDirectlyAsync` and the `mtg_rule_texts` grant in `GrantWebPrivilegesAsync`, the owned-table list in `Persistence/PersistencePostgreSqlTests.cs`, the existing `Playtesting/Persistence/**` and `Playtesting/Commands/**` tests that drop ruleset tables or name the gating shape, and the shared `Decks/Persistence/DecksPersistenceTestSupport.cs` | A |
| C. Catalog filter and contract | `Features/Catalog/Contracts/PlaytestCatalogMechanics.cs`, `Features/Catalog/Internal/PlaytestSupport/CatalogMechanicSupport.cs`, `Internal/Http/**`, `Internal/Reading/**` (not `CatalogPrintLookup.cs`), `Internal/Persistence/CatalogSearchSql.cs`, and the shared `Internal/CatalogModule.cs` (the keyword spelling cache's registration), `Internal/PlaytestSupport/CatalogPlaytestSupportServiceCollectionExtensions.cs`, and `Internal/RulesSupport/CapabilityTaxonomy.cs`, catalog tests including `Catalog/PlaytestSupport/CatalogMechanicSupport*` and the shared `PlaytestCatalogTestHost.cs`, the search-parameter pin in `tests/Grimoire.Server.IntegrationTests/OpenApi/PublicOpenApiDocumentTests.cs`, the positional search records in `Catalog/CatalogReadSqlShapeTests.cs` and `Persistence/PersistencePostgreSqlTests.cs`, keyword spelling unit tests under `tests/Grimoire.Server.Tests/Catalog/Keywords/**`, the catalog list route, both OpenAPI documents (catalog parts), `src/frontend/src/api/generated/schema.ts`, `src/frontend/src/api/catalog.ts`, `src/frontend/e2e/catalog-journeys.e2e.ts` | Checkpoint 3; B by default |
| D. Glossary service and routes | `Playtesting/Internal/Glossary/**`, `Playtesting/Internal/PlaytestingModule.cs`, glossary integration tests, `tests/Grimoire.Server.Tests/ArchitectureBoundaryTests.cs`, the application OpenAPI document, `src/frontend/src/api/generated/schema.ts` | A, B, C |
| E. Frontend glossary | `src/frontend/src/features/glossary/**`, `src/frontend/src/api/glossary.ts` and its test, the shared `src/frontend/src/api/index.ts` and `problem.ts`, `src/frontend/src/app/AppShell.vue`, `router.ts`, and a new `glossary.test.ts`, `src/frontend/scripts/check-boundaries.mjs` and `check-bundle-budgets.mjs`, `src/frontend/eslint.config.js`, `src/frontend/src/app/admin.test.ts`, `src/frontend/src/api/problem.test.ts`, `src/frontend/e2e/glossary.e2e.ts` and `glossary-accessibility.e2e.ts`, the e2e rules fixture | C, D |
| F. Docs and evidence | The files in Decision 14, this design's evidence sections | A to E |

C may run beside A with a separate contributor: their write sets are disjoint, and C uses no library type from A, because keyword equality is plain `ToLowerInvariant` on both sides. C follows B by default: both edit `Persistence/PersistencePostgreSqlTests.cs` (B the owned-table list, C the positional search record). They may run together only if each contributor adds only its own lines and the orchestrator merges them. C adds no `CatalogInternalAreas` entry, because its implementation goes in the existing `PlaytestSupport` area. D adds `Glossary` to `PlaytestingInternalAreas`. B and D both edit `ArchitectureBoundaryTests.cs`, and C, D, and E all touch the generated browser schema, but those slices run in order (B before D, C before D before E), so no two contributors hold a file at once. The orchestrator alone then edits `tasks.md` and commits. Slices regenerate the OpenAPI documents and browser schema themselves (tasks 5.3 and 6.4).

**The planned write set.** `write-set.json` (phase `planned`, event ids `2174-2177`) is the union of the slice rows above, with new files owned and list files shared. At the claim, `owned` narrows to the first slice's paths and widens slice by slice through `pnpm change:claim`, as the parallel-changes guide describes. Before `pnpm change:claim`, which runs only after plan approval and after `report-engine-coverage` archives:
- `add-collection-import`, whose `src/frontend/**` ownership overlapped every frontend path here, archived on 2026-12-02 (`18256044`), so it no longer blocks the claim. The `exclude` of `Internal/Reading/CatalogPrintLookup.cs` stays: that file is import's lookup, which this change does not edit.
- `report-engine-coverage`, which also modified "Catalog Read Feature", archived on 2026-12-02 (`df932806`), so it no longer blocks the claim. No other active change modifies a requirement this change modifies.
- If a change still `building` at claim time shares `ArchitectureBoundaryTests.cs` or `PostgreSqlFixture.cs`, the first slice that edits the file splits it per feature first ("Split On Second Touch").
- `scripts/rules-coverage/data/**` is shared and written only if checkpoint 3 finds a mapping correction.

**`adopt-independent-change-conventions` may move the shared lists first.** That change is `building` with no paths claimed. Its slices B to E, which its owner may run before this change claims, replace several list edits this plan makes. Its tasks 3.7 and 4.11 hand this change a pointer when each lands. At the recheck (task 1.2), each slice that has merged changes this plan as follows:
- **B:** the new app API operations go in an `OpenApi/Areas/` expectations file, and events 2174 to 2177 in the Playtesting partial of `DiagnosticEventRegistryTests`, not in the shared list files.
- **C:** the glossary route, header link, and 40 KiB budget come from `src/frontend/src/features/glossary/index.ts`'s `feature` manifest and a `budget.json` beside it, and the lint rule's glob covers the entrypoint. Slice E then does not edit `router.ts`, `AppShell.vue`, `eslint.config.js`, or the two scripts.
- **E:** the mechanic support contract follows that slice's consumer-named rule, as a contract file and a `<Consumer>Support` area registered through `ICatalogSupportRegistration`, so it adds no line to `CatalogModule.cs` and no `CatalogInternalAreas` entry. The consumer name is `PlaytestSupport`, settled at the recheck below.

The design, tasks, and `write-set.json` are revised to match before the claim, and the revision is rereviewed. If none of those slices has merged, the plan stands as written.

*Recheck (task 1.2, 2026-12-02, `main` at `df932806`):* none of slices B to E has merged. That change's tasks 3 to 6 are open and its `owned` is empty, so the plan stands as written. The consumer name is settled without slice E: `Catalog` already keeps the contracts Playtesting consumes in the consumer-named `Internal/PlaytestSupport` area, so the mechanic support implementation goes there (Decision 7). It needs no `CatalogInternalAreas` entry and already meets slice E's "ends in `Support`" rule. If slice E merges before slice C, C registers it through `ICatalogSupportRegistration` instead of `AddCatalogPlaytestSupport`: the registration type is a new file under `Internal/PlaytestSupport/`, which joins `write-set.json`, and if slice E has not already moved `AddCatalogPlaytestSupport` behind that registration, the plan says which one registers the area so it is not registered twice. If slice B or C merges first, the matching bullet above applies. The orchestrator checks again at the claim. Every slice ends with an independent implementation review, fixes, and rereview until no material findings remain. F ends with an evidence review across all slices.

### Decision 16: Validation

Each slice runs `pnpm validate` and `pnpm check:naming` before its commit. Browser checks run in the `grimoire-validate` project only. Evidence maps every added and modified scenario to a passing test.

Slice F also records:
- the drift check and the local anchor check on the owner's local edition, as numbers, IDs, and digests only;
- the anchor check's output before and after the parser version bump: identical missing-number lines, and an explanation for each changed entry count or section and top-level diff status;
- glossary list and detail p95, warm and on the first request after a start;
- the keyword browse p95.

No slice touches the owner's `grimoire-app` project. Running `migrate` and the re-ingest there is the owner's step after merge.

### Decision 17: Checkpoint 3 And Roadmap Duties

This change is a structural entry outside D2, placed by 4a's checkpoint 2 (4a design Decision 13). It adds no capability and changes no support, engine, walk, AI policy, fingerprint, or performance budget. 4a's Decision 13 set its estimate at 13 on the Decision 8 scale. Dropping the registry is offset by the parser work (table-of-contents skip, continuation lines), the alias table and drift check, and the URL fill-in path. Checkpoint 3 rescaled it to 21 (Re-Plan Checkpoint). It stays out of cumulative D2 totals.

*Projection and result.* Plan review projected a ratio of about 1.32 if `report-engine-coverage` landed at 8. It landed at 13, so checkpoint 3 measured 55 / 38 ≈ 1.45. The snapped values are the ones projected: this change 21, 4b 8, 5a 13, and entry 13 8.

**Checkpoint 3** is task group 2. It runs the area 15 procedure (archived `analyze-rules-engine-architecture`, `analysis/target-architecture.md`) before slice A, and changes no support model, invariant, or decision record:

1. **Actuals.** Take 4a's and `report-engine-coverage`'s estimates, actual points, and commit counts from their Implementation Evidence.
2. **Ratios and efforts.**
   - Structural: entries 1, 2, 3, 4a, and `report-engine-coverage`, whose estimate 4a's Decision 13 set at 8. Scale the remaining structural entries (4b, 5a, 13, and this change), snap them to the scale with ties going up, and record old and new values.
   - Framework: still only entry 4 has landed, so its ratio is recorded but not applied.
   - Mechanic: none landed, and none is applied.
3. **Mapping corrections.** Fold in any corrections recorded by 4a and `report-engine-coverage`. Rerun `rank` and `deck` twice. With corrections, commit inputs, pins, and outputs together under the tracking requirement. With none, confirm both runs match the committed outputs. Also read 4a's slice D tracking refresh, which replaced checkpoint 2's legend-rule rank moves, and record the corrected cumulative Staples column of the roadmap: 4a's Re-Plan Checkpoint ("Rank moves") hands that correction to this checkpoint.
4. **Order.** Record the order of the follow-ups not yet proposed: 4b, 5, then 5a (checkpoint 4), then 6 onward with carriers 8, 11, 14, 17, 20, 23, 24a, 27, 28a, 30a, 33, and 36. Anything moves only if step 3 moved a capability.
5. **Carried items.** From checkpoint 2:
   - 800.4a for borrowed permanents, carried to entry 21;
   - CI time: the full backend run and `SupportManifestTests`, remeasured;
   - the 82 figure: 4b's staple target, with the Covered and Verified staple counts 4a actually measured beside it.

**Per-change evidence** (area 15), recorded in Implementation Evidence:
1. the estimate;
2. the actual points and commit count;
3. capabilities added, split, merged, or found unneeded: none expected;
4. D5 or deck-map corrections: none expected;
5. staples and decks unlocked: none, predicted and actual;
6. the explicit performance command's p95 values with machine load, which should be unchanged because the engine is untouched;
7. productions, templates, and tier moves: none;
8. walk, AI policy, and fingerprint effects: none.

## Re-Plan Checkpoint

Checkpoint 3, run on 2026-12-02 from base `df932806` (tasks 2.1 to 2.6), and committed with this section. It changed no support model, invariant, taxonomy, map, or decision record.

**Actuals (task 2.1).** Commits count each change's own non-merge commits from its first apply commit to its archive, as checkpoint 2 counted them; proposals, claims, and merges are left out.

| Entry | Kind | Estimate | Actual | Commits |
| --- | --- | --- | --- | --- |
| 4a `switch-bundles-to-compiled-cards` | structural | 9 (8, plus 1 for the legend rule, 4a Decision 18) | 21 | 10 (checkpoint 2, slices A to C, the legend-rule amendment, slices D and E, closeout fixes, the owner gate record, archive: `2769d70d` to `3e66cc33`) |
| `report-engine-coverage` | structural, outside D2 | 8 (4a Decision 13) | 13 | 11 (plan reconciliation, owner approval record, slices A to E, docs, gap tests, evidence, archive: `d5370174` to `df932806`) |

**Ratios (task 2.2).**
- Structural, entries 1, 2, 3, 4a, and `report-engine-coverage`: (5 + 3 + 13 + 21 + 13) / (5 + 3 + 13 + 9 + 8) = 55 / 38 ≈ 1.45 (checkpoint 2: 1.00 over entries 1 to 3).
- Framework: 13 / 8 = 1.625 from entry 4 alone, recorded and not applied, because no second framework entry has landed.
- Mechanic: none landed, none applied.

Rescaled structural estimates, snapped to the nearest Decision 8 value (no ties arose):

| Entry | Old | Scaled | New |
| --- | --- | --- | --- |
| 4b `cover-capability-ready-cards` | 5 | 7.2 | 8 |
| 5a `show-card-rules-overlay` | 8 | 11.6 | 13 |
| 13 `trim-decision-step-cost` | 5 | 7.2 | 8 |
| `add-mechanic-glossary` | 13 | 18.8 | 21 |

The structural total of the seven roadmap entries outside D2 moves from 47 (estimates) to 71: entries 1, 2, and 3 (5, 3, 13), 4a's actual 21, and the rescaled 4b, 5a, and 13 (8, 13, 8). The two added entries stand at 13 (`report-engine-coverage`, actual) and 21 (this change).

**Mapping corrections (task 2.3).** None. `report-engine-coverage` recorded none (its evidence item 4), and 4a's were applied at checkpoint 2 and in its slice D tracking refresh, already committed. `rank` and `deck` each ran twice into scratch, and both runs equal the committed outputs byte for byte (`staple-coverage.json` `637d28bc…`, `deck-milestones.json` `2a2d8ec7…`); `check:rules-coverage` passes.

**The roadmap's cumulative Staples column (task 2.3).** 4a's slice D tracking refresh supersedes checkpoint 2's rank moves. With `cap.legend-rule` and `cap.enters-tapped-permanents` now present, Timeless Lotus is supported, and 83 staples need no absent capability: the 79 supported plus Birds of Paradise, Farseek, Opt, and Rampant Growth (`staple-coverage.json` `today`). Recomputed from the committed staple map and taxonomy with each entry's scope added in roadmap order, the corrected column is:
- entries 1 to 5a: 83, not 82 (4b: 83 supported, Covered or Verified);
- entries 6 onward: unchanged (91, 107, 119, 132, 134, 136, 146, 146, 168, and so on to 300).

So the column no longer runs high between entries 6 and 13, as checkpoint 2 feared: Muldrotha, the Gravetide still arrives with entry 10's capability, and Timeless Lotus moved ahead of entry 6 rather than behind it.

**Order of follow-ups not yet proposed (task 2.4).** Unchanged, because no capability moved:

| Position | Change | Checkpoint |
| --- | --- | --- |
| landed | 4a `switch-bundles-to-compiled-cards` | 2 |
| landed | `report-engine-coverage` | none |
| this | `add-mechanic-glossary` | 3 |
| next | 4b `cover-capability-ready-cards` | none |
| next | 5 `route-effects-through-handlers` | none |
| next | 5a `show-card-rules-overlay` | 4 |
| then | 6 onward in roadmap order | carriers 8, 11, 14, 17, 20, 23, 24a, 27, 28a, 30a, 33, 36 |

**Carried items (task 2.5).**
- 800.4a for a permanent whose control passed to the losing player: still carried to entry 21, `add-control-and-equipment`.
- CI time, local Release wall time at `df932806` (build excluded): the full backend run took 9 min 27 s (6,767 tests, 11 skipped, 0 failed; the integration tests set the pace, the rules tests took 2 min 14 s), and `SupportManifestTests` alone 25.4 s (20 tests). Other sessions held the one-minute load average at 14 to 23, against 6.1 for 4a's 6 min 21 s (6,357 tests), so this run is not a baseline: the rise is partly load and partly tests added since 4a's run by `add-collection-import` and `report-engine-coverage`, about 210 test cases each. `SupportManifestTests` stays under the 120-second rule, so `.github/workflows/ci.yml` is unchanged.
- The 82 figure: 4b's target is now 83 supported staples (Covered or Verified), the corrected column's value. 4a measured 79 supported staples (63 Covered and 16 Verified, its evidence item 5), so 4b must bring the four capability-ready staples above to Covered, which would make 67 Covered and 16 Verified. Most of the staple work the roadmap gave 4b landed in 4a; 4b's own plan recounts its cards to cover.

**Checkpoint review (task 2.7).** An independent lane recounted the commits from git and rechecked the ratios, the snapping, and the rescaled values. It reran `rank` and `deck` twice into scratch (byte-identical) and ran `check`. It also recomputed the cumulative Staples column from the staple map, the taxonomy, and the roadmap's Scope column. Two material findings, both fixed:
- the structural total read 66, and the sum is 71;
- the checkpoint ran before plan approval, which this design and the proposal placed after it. The orchestrator asked for that order, so the TL;DR, Decision 15, the proposal, and task group 2 now record it.

Minor, fixed: "83 Covered" now reads "83 supported (Covered or Verified)"; the CI-time line names both changes that added tests since 4a's run and says the run is not a baseline; and the proposal no longer claims review rounds not yet recorded. A fresh rereview (Plan Review Evidence, round 8) confirmed both fixes.

## Risks / Trade-offs

- **No glossary before an edition is loaded.** With mechanics derived from the edition, a fresh database shows only the "load the rules" message. Accepted: rule text is the point of the page, and the owner has the file.
- **Name-derived identifiers.** A mechanic renamed by an edition gets a new URL; the old URL answers not found with the rules state. Renumbering, which is far more common, costs nothing.
- **Alias gaps.** A catalog keyword form missing from the alias table makes coverage and examples undercount for that mechanic. The drift check lists candidates at every owner-run check.
- **Coverage while a snapshot builds.** The first glossary read after a start or catalog import waits for `report-engine-coverage`'s shared snapshot build, budgeted there at 15 seconds p95. The loading state says the counts are being prepared. A failed build shows "Coverage unknown" and the rest of the glossary.
- **New playtest snapshot digests after re-ingest.** Sessions started after the owner re-ingests record `structural-v2` in their ruleset manifest, so their snapshot digest differs from earlier sessions' (Decision 4). Expected, and documented in the operations guide.
- **Two changes modified one requirement.** `report-engine-coverage` modified "Catalog Read Feature" before this change. This delta carries its synced text plus the mechanic support contract; task 1.2 corrected the one phrase that moved during its reconciliation. Task 9.1 checks again before archive.
- **Feature name drift.** `Playtesting` now also serves reference data. A rename is deferred.
- **Rule text exposure.** Visible to every signed-in user in the browser, as accepted. Record 0006's reassessment trigger covers a wider audience.

## Migration Plan

1. Deploy: `migrate` creates `mtg_rule_texts` and stamps `rules_text`. Existing rows are untouched, and the glossary reads `no_text` or `no_ruleset`.
2. The owner runs `pnpm rules:ingest --file <name> --rules-version <version> --effective-date <date>` on the hand-downloaded file, repeating the version and date given at the first ingest. The new `structural-v2` ruleset becomes the latest, and the glossary fills in.
3. Rollback is fix-forward, per the owner's preference. An older image does not register `mtg_rule_texts` as owned, so its privilege facts would refuse the web role's grant on it. Rolling back therefore needs the table and its shape row dropped by hand, which is the owner's call.

## Later Changes

- Link a card's keywords on Oracle detail to glossary entries, which 5a may do with a frontend join on `catalog_keywords` (Decision 8).
- Edition-change markers between the latest and previous editions (Decision 6).
- Ability words as a glossary kind, if the owner wants them.
- Cross-references between rules (number pairs), as area 13 suggested.
- Moving the rules reference (tables, ingest, glossary) out of `Playtesting` into its own feature, or renaming the feature.

## Assumptions

- 4a's grammar members stay as task 1.2 found them at `3e66cc33` (Context). A later change that renames them updates this design's wording only.
- `report-engine-coverage`'s snapshot, `IRulesSupportReads`, and taxonomy reader stay as task 1.2 found them at `df932806` until slice C, which extends the reader with the `present` flag and order (Decision 7).
- The 2026-11-06 layout holds for later editions: continuation lines sit inside the rules body, and the first unnumbered line after the last subrule starts the end-of-file glossary. So the last subrule (905.6 in that edition) has no continuation line or example. If a later edition gave it one, the cut rule would drop it.
- The owner's rules file keeps one rule per line, `Example:` lines after their rule, a table of contents whose first number recurs before the first subrule, and keyword rules under 701 and 702 whose text is the mechanic's name, as the 2026-11-06 edition does.
- 12 example cards in the catalog list's order are enough for study.
- 266 mechanics in one unpaginated response stay under 100 KB uncompressed.

## Resolved Questions

- **Ability words:** out (orchestrator, 2026-12-01).
- **Bearer routes:** none; rule text only on the signed-in browser route (orchestrator, 2026-12-01).
- **Decision record 0005:** left alone; 5a decides what the overlay shows (orchestrator, 2026-12-01).
- **Registry or derivation:** derivation plus a small alias table (Decision 2).
- **Feature home:** `Playtesting` (Decision 8).
- **Table of contents occurrences:** fixed in the parser in this change (Decision 4).
- **Requirement name:** kept; only the provenance requirement's body changes (orchestrator, 2026-12-01).
- **What may be committed:** rule numbers, section and top-level headings, and keyword-rule names; never rule bodies or examples (orchestrator, 2026-12-01).
- **Text from `--url`:** none; text comes only from `--file` (orchestrator, 2026-12-01).
- **Keyword case:** lowercase both sides with `ToLowerInvariant`, as the compiler does, then compare ordinally (orchestrator, 2026-12-01; Decision 2).
- **Edition-change markers:** deferred (orchestrator, 2026-12-01).

## Apply Preflight (Task 1.2)

Run on 2026-12-02 on branch `change/add-mechanic-glossary/1`, cut from `main` at `3e66cc33`. Task 1.1's checks pass there. `main` was then merged in at `18256044`, the archive of `add-collection-import`: its spec sync changed none of the ten requirements this change modifies. After `report-engine-coverage` archived, the branch moved to `main` at `df932806` (a fast-forward, since `main` already held it) for the coverage half.

**The 4a half: done.** 4a archived at `3e66cc33`.
- **Decision 2's inputs exist.** `KeywordEntry` carries a capability list, and production descriptors carry `KeywordFacts`. The names differ from this plan's draft, which said `KeywordEntry(Name, Lowerable, Capabilities)`. Context and Decision 2 now use the real members: `OracleGrammar.Starter`, `KeywordEntry(Name, Lowering, Capabilities)` with the derived `Lowerable`, and `GrammarRule.KeywordFacts`. They also name the fourth declaring production, `keyword.cycling`, and the lowercased generic-node detail.
- **Library consumers.** 4a, not `report-engine-coverage`, made `Catalog` a library consumer, limited to the read surface. Context is corrected. `ICatalogMechanicSupport` stays inside that surface, because it uses the embedded taxonomy, `IRulesSupportReads`, and SQL. The library's purity rules now bind the alias table explicitly (Decision 2).
- **Synced specs.** Of the requirements this change modifies, 4a modified only "Playtesting Feature Owns Sessions And Rules Persistence". This delta already carries 4a's synced text: a word diff against `main` shows only this change's additions and edits. Eight of the other nine match `main` apart from this change's own edits, and "Catalog Read Feature" also carries `report-engine-coverage`'s draft (below). This plan cites none of 4a's renamed requirements ("Validated Compiled Capability Grants" and "Verified Typed Primitives And Covered Grammar Templates"). It cites no 4a path except `ICatalogSupportManifest`, now given with its file.
- **`cap.legend-rule` (704.5j).** No effect on the mechanic list, aliases, or support rollup. Its only anchor is outside 701 and 702, the rule that names it (`characteristic.legendary-permanent`) is a characteristic rule with no keyword facts, and "Legendary" is a supertype, not a catalog keyword. Legendary cards whose text is otherwise Complete now count as covered, which only moves coverage numbers.
- **`tests/Fixtures/playtest/e2e-seed/**`.** It affects the e2e plan only. The `playtest` server's coverage reads it, so coverage is `available` there. Extending `rules.txt` needs no regeneration. Decision 13 says so, and slice E adds no catalog row.
- **Checkpoint inputs.** 4a's estimate is 9, not 8 (Re-Plan Checkpoint). Its evidence also hands checkpoint 3 the cumulative Staples column correction, which task 2.3 now carries.
- **Paths.** `PlaytestingModule.cs` is under `Playtesting/Internal/`, and the boundaries and budget scripts are under `src/frontend/scripts/`. The glossary's accessibility rows move to their own `glossary-accessibility.e2e.ts`, so the shared matrix file stays untouched.

**The coverage half: done.** `report-engine-coverage` archived at `df932806` (merged as `0def7d23`).
- **Snapshot and `IRulesSupportReads`.** As Context describes. Keyword coverage reads `Keywords`, `LegalFormats`, and `Granted` from the snapshot's cards, and the three methods need no change to its builder. `IRulesSupportReads` refuses only an absent or incompatible catalog, so Decision 7 now checks readiness first for `not_ready`.
- **Embedded taxonomy.** The reader keeps id, name, kind, and rule numbers in a map by id, without `present` or order. Slice C extends it (Decision 7, task 5.2, and `write-set.json`); no main spec limits which fields `Catalog` reads.
- **Implementation home.** `Catalog` already has the consumer-named `Internal/PlaytestSupport` area for Playtesting's contracts, so the implementation goes there instead of a new `MechanicSupport` area. Slice C no longer edits `ArchitectureBoundaryTests.cs`.
- **The orchestrator's four reminders.** No glossary shape used `seed_data_as_of`. `IRulesSupportReads` stays internal, as planned. `Catalog:RulesSupport:BuildAtStartup` is off in integration hosts, which only means the contract's tests build on demand (Decision 7). The card list's provenance in `meta` matches the glossary list's `meta.rules`.
- **Synced specs.** Of the ten modified requirements, only "Catalog Read Feature" changed in substance since `18256044`; the Playtesting requirement lost only a trailing blank line in the sync. A word diff of this delta against the synced "Catalog Read Feature" found one drift: the problem-type phrase now reads "its `reason` on the browser transport and with `errors.reason` on the bearer transport", which the delta now carries. Everything else in it is this change's sentence and four scenarios. Every requirement this change cites exists in the main specs or in its own deltas.
- **Decisions 9 and 10 of `report-engine-coverage`.** No change needed: 5a still owns the overlay, and the glossary reuses only what Decision 10 lists.
- **`adopt-independent-change-conventions`.** None of slices B to E has merged (Decision 15's recheck). Its deltas modify none of this change's requirements.

## Plan Review Evidence

Independent plan review lane (orchestrator-run reviewer, 2026-12-01). Task 1.3 records later rounds and the no-further-material-feedback closeout here.

**Round 1: five material, seven minor.** Material:
- keyword casing differed across the engine table, rule names, and the seed;
- the requirement rename broke a deck spec reference;
- the "no headings" ban contradicted committed names;
- slice A was not committable alone (parser version test, diagnostics IDs);
- `--url` versus text was unclear.

Changes: keyword equality everywhere; requirement name kept; the ban narrowed to rule bodies and examples; the version bump with its tests in slice A and the diagnostics in slice B; `--url` stores no text, with a `--file` fill-in. Minor items: continuation lines, a narrowed anchor-check claim, the 0002 metadata line, the 5a frontend join, the snapshot digest note, the third color scheme, and deferred edition markers.

**Round 2: three material, nine minor.** Material:
- slice tests that pin the table-of-contents order, the mapped tables, and the fixture grants were missing from the write sets;
- parser recognition ignored 4a's grammar;
- the alias-candidate rule missed most typecycling and walk forms.

Changes: those tests added to slices A and B; recognition from the grammar, with `catalog_only` and `no_capability_needed`; containment plus shared-ending candidates. Minor items: the no-subrule cut, the concurrent fill-in, the estimate of 13, the `Example:` prefix, the `status` mapping, `total_entries`, the keyword query scope, and one case mapping.

**Round 3: two material, ten minor.** Material:
- the duplicated case mapping, replaced by `ToLowerInvariant` everywhere, as the compiler does;
- the exit `3` guard refusal, restored.

Minor items:
- these review records;
- the fixture DDL run, and keyword coverage while the catalog is not ready;
- the diagnostics delta, and the two stale references;
- normalized-name wording and the presence cache;
- the slice C and D write sets;
- browser rows on the `playtest` server with a fixture keyword;
- landwalk counts.

**Final cross-change review: no material findings for the glossary, four minor.** Fixed:
- slice B's write set names the fixture DDL run;
- the e2e rule is inserted before `903.`;
- the `no_ruleset` browser check runs on the `available` server;
- the status lines are updated.

**Closing verification (2026-12-01): no material findings.**

**Closeout (2026-12-01).** No further material feedback at that time. The rounds below reopened review after 4a archived.

**Round 4 (2026-12-02, after the 4a reconciliation): seven material, thirteen minor.** Two independent lanes ran: one on the rules library and Playtesting persistence and ingest, and one on Catalog, the API, the frontend, and the write set. Both found the Catalog Read Feature delta equal to `report-engine-coverage`'s draft plus this change's additions, the modified requirements carrying the full main text, and the 4a member names right. Material:
- the rules text table's foreign key breaks tests that remove the rules step or drop `mtg_rulesets`, some outside the write set;
- `CanonicalNames` is internal to the library, so the planned enum mapping could not reach the wire;
- the Playtesting delta named the rules shape step as the only source of ruleset privileges while granting on `mtg_rule_texts` from another step;
- slice C must add `MechanicSupport` to `CatalogInternalAreas`, which also put it beside slice B in `ArchitectureBoundaryTests.cs`;
- `keywords[]` breaks the public search-parameter pin and two positional search-record call sites outside the write set;
- slice E missed the lint rule's file list in `eslint.config.js` and the navigation pin in `admin.test.ts`;
- `adopt-independent-change-conventions`, still `building`, may move the shared lists this plan edits.

Changes: the text step is registered with the rules step, and the dropping tests are listed (Decision 4, task 4.1); a public `GlossaryNames.NameOf` replaces `CanonicalNames` (Decision 2, task 3.3); the grant clause is limited per step; C follows B by default, D adds `Glossary` to `PlaytestingInternalAreas`, and the missing files join their slices and `write-set.json`; a conditional plan for each conventions slice, checked at task 1.2 (Decision 15). Minor: the estimate projection (Decision 17); the fixture's grant method and owned-table list; the init-only availability member; the renamed gating test; the drift check's location and its all-cards seed reader; presence read once and coverage attached by the server, in the design and the delta; the snapshot fallback stops for the orchestrator; where `mechanic-not-found` is declared; keyword unit tests' folder; `owned` narrowed per slice at the claim; the `q` validation state and the meaning of N in the delta; no keyword group in the Filters dialog; slices regenerate contracts. The import-overlap note was already updated by the `main` merge. `report-engine-coverage`'s Decisions 9 and 10 need no change.

**Round 5 (2026-12-02, rereview of round 4): two material, four minor.** A fresh reviewer confirmed every other round 4 fix against the code. Material:
- `CatalogShapePostgreSqlTests` builds platform facts from a hard-coded owned list, so the web role's grant on `mtg_rule_texts` would fail its no-violation tests. The file was outside the write set.
- The narrowed grant clause called the rules shape step the only source of banlist privileges, but the deck step grants `SELECT` on the banlist tables, and two main specs require that.

Changes: that test is added to Decision 4, task 4.1, and `write-set.json`. The clause now covers the two ruleset tables and banlist write privileges only. Minor:
- B and C both edit `PersistencePostgreSqlTests.cs`;
- C's row now depends on B;
- the availability probe sets `RulesText` on every path, with a marker-mismatch test;
- the consumer name for the conventions change's `<Consumer>Support` rule is settled at the recheck.

**Round 6 (2026-12-02, rereview of round 5 and closing scan): no material findings, one minor.** A fresh reviewer confirmed both round 5 fixes against `DeckShapeStep.cs`, `RulesShapeStep.cs`, and the two main specs. It also grepped `tests/` for every hard-coded shape table, owned-table, and grant-fact list: each one that breaks is in the write set and named by a task, and the rest are dynamic or unaffected. Minor, fixed: task 4.1 also updates `PlaytestingAvailabilityPostgreSqlTests`' whole-record assertions and shape-row theory for `RulesText`.

**Closeout (2026-12-02, before `report-engine-coverage` archived).** No further material feedback on the plan as reconciled with 4a and with `main` at `18256044`. Two parts stay open and rerun after `report-engine-coverage` archives (tasks 1.2 and 1.3): a recheck of the coverage-dependent parts against its synced specs and code, with a closing rereview of them, and the conventions-change check of Decision 15. Then the Repository Owner approves (task 1.4).

**Round 7 (2026-12-02, after `report-engine-coverage` archived): no material findings in scope, six minor.** An independent lane rechecked the coverage-dependent parts against the code and specs on `main` at `df932806`:
- the snapshot cards and `IRulesSupportReads`;
- the readiness-first rule and `BuildAtStartup` in `GrimoireWebApplicationFactory`;
- that extending `CapabilityTaxonomy` breaks no test (`RulesSupportReferenceDataTests` pins only id, name, kind, and rules);
- the `PlaytestSupport` home, against `CatalogInternalAreas` and the conventions change's "Per-Consumer Catalog Contracts";
- that no conventions slice has merged;
- the "Catalog Read Feature" word diff.

It found one material governance item outside its scope: ticked tasks 2.5 and 2.6 while the CI-time line was a placeholder. That is now filled in. Minor, fixed:
- the contract file is `Contracts/PlaytestCatalogMechanics.cs`, after the other Playtesting contracts;
- the contract's tests, including those for the `present` flag and order, go in `Catalog/PlaytestSupport/CatalogMechanicSupport*` with the shared `PlaytestCatalogTestHost.cs`;
- `docs/architecture.md`'s list of Playtesting contracts gains the new one;
- the slice E conditional names its registration file and the double-registration risk;
- C's row says why it still edits `CatalogModule.cs`;
- task 1.3 names the rescaled estimate.

**Round 8 (2026-12-02, rereview of round 7 and the checkpoint review): no material findings, two minor.** A fresh reviewer checked every fix against the code, the write-set path grammar, and the main specs. It confirmed that `declaresPath` matches the new test glob, that the "Catalog Read Feature" delta differs from the synced text only by this change's sentence and scenarios, the total of 71, and the recorded checkpoint order. Minor, fixed: one awkward parenthesis in the Staples column note. The status lines saying the owner approves next were early while tasks 1.3 and 2.7 were open; they are accurate now that both are closed.

**Closeout (2026-12-02).** No further material feedback on the plan as reconciled with 4a and with the archived `report-engine-coverage` at `df932806`, or on checkpoint 3. The Repository Owner approves the plan and the checkpoint next (task 1.4).

**Owner Approval (task 1.4, 2026-12-02).** The orchestrator put the plan to the Repository Owner: the plan was reconciled and clean, checkpoint 3 raised this change's estimate from 13 to 21 along with the other rescales, and 4b shrinks to 4 staples. The owner answered "Approve, build it" in the orchestrator's session. That approves the plan, checkpoint 3, and this change's estimate of 21. The orchestrator then claimed the write set as `building` (`35bb1cf2`).

## Implementation Evidence

Each later slice adds its own subsection here with its tests, reviews, and measurements, and the area 15 items of Decision 17.

### Slice A (Tasks 3.1 To 3.7)

**Parser (tasks 3.1 and 3.2).**
- `RulesetRuleEntry` gains `Body` and `Examples`. Its equality compares examples by sequence, so two parses of the same text are equal, and a default `Examples` is stored as empty, so equality never throws.
- `RulesetRuleEntry`, `GlossaryEditionRule`, and `MechanicRule` override `PrintMembers`, so `ToString()` prints numbers, order, depth, digest, and an example count, never rules text, a title, or examples.
- `RulesetStructureParser` captures each kept line's text, its continuation lines (joined with a line feed), and its `Example:` lines. It skips a table of contents when the first number recurs before the first subrule, keeps the first remaining occurrence of each number, and drops every line after the last subrule. Its version is `structural-v2`, entry digests are unchanged, and the class summary now says it returns rule text for storage that callers must never print.
- It uses only library-allowed collections (the purity rules refuse `List` and `HashSet`), and `PublicSurface.txt` gains the two new properties.
- `LocalRulesAnchorCheck` indexes one digest per number, and its comment says each number occurs once.

**Tests.**
- Synthetic fixtures `tests/Fixtures/glossary/rules-edition.txt`, `rules-edition-renumbered.txt` (Moonwake moves from 702.6 to 702.7), and `rules-edition-no-contents.txt`.
- `RulesetStructureParserTests`: 16 tests, 16 pass. They cover text, continuation lines, examples, digests on the numbered line, blank lines, the contents skip, the cut with its numbered senses, the first remaining occurrence with its examples, a file with no table of contents, a file with no subrule, the renumbered fixture, line-break styles, the version, an entry's `ToString()` leaving out its title, text, and examples, and a default `Examples` comparing equal to an empty one.
- `LocalRulesAnchorCheckLogicTests`: 22 tests, 22 pass. They now expect one entry per number. A changed contents line changes nothing, and a new test shows a changed body heading still reads `line-changed`.
- `RulesIngestPostgreSqlTests`: 47 tests, 47 pass. They assert `structural-v2`, and `TableOfContentsLinesYieldToTheRulesBody` stores `[100, 100.1, 100.1a, 903, 903.1]` at `[4, 5, 6, 7, 8]`.
- The GameRules project: 1,652 tests, 1,647 pass, 5 skipped (the explicit local anchor checks and performance budgets), 0 fail.

**Local anchor check (owner's 2026-11-06 edition, SHA-256 `d7cdcc11f2b7ab88b1164791dd0cafb6bf0c4e1f0863e0ee6abca2d3a7fb7674`).** The check ran before and after the bump, both alone and against the same file as the previous edition.

| Line | Before (`structural-v1`) | After (`structural-v2`) |
| --- | --- | --- |
| Entries | 3,556 | 3,339 |
| Distinct numbers | 3,339 | 3,339 |
| Checked numbers | 291 | 291 |
| Missing-number lines | none | none (identical) |
| Diff against itself | `same 291` | `same 291` |

- **Why entries fell by 217.** The 157 numbered contents lines (lines 13 to 177) are skipped, and the 60 numbered senses of the end-of-file glossary (numbers 1 to 5, after the last subrule on line 7,145) are cut. Each of those numbers also appears in the rules body, so distinct numbers stay at 3,339, and entries now equal distinct numbers.
- **Diff statuses.** None changed. The check parses both editions with the same parser, so the bump changes no status. All 157 contents lines are identical to their body lines, so section and top-level line digests change only by no longer being joined with the contents and glossary lines.
- **Text kept.** 278 examples and 3 continuation lines fall inside the kept span, which matches the counts in Context.

**Glossary library (tasks 3.3, 3.5, and 3.6).** Everything is in `src/backend/Grimoire.GameRules/Glossary/`.
- **Enums and tokens.** `MechanicKind`, `MechanicEngineStatus`, `MechanicParserRecognition`, `MechanicMatchKind`, and `GlossaryRulesState`, with `GlossaryNames.NameOf` per enum (an exhaustive switch that throws).
- **Alias table.** `KeywordAlias(Form, Mechanic)` and `KeywordAliases.All`, an ordinal sorted map keyed by the lowered form. The internal `Entries` is the source list, and the internal `From` builds a synthetic table.
- **Inputs.** `GlossaryEdition` (a `RulesetManifest` plus `GlossaryEditionRule(Number, OrderIndex, Body, Examples)` rows) and `GlossaryCapability(Id, Present, Rules)` in taxonomy order.
- **Model.** `Mechanic`, `MechanicRule`, `MechanicCapability`, `MechanicMatch`, and `MechanicGlossaryModel` (rules state, ruleset, mechanics in source order, and `Find(id)`).
- **Functions.** `MechanicGlossary.Build(edition, capabilities)`, `Empty(state, ruleset)`, `Search(model, query, kind, status)`, `IsQueryValid`, and `MaxQueryCodePoints`. An internal `Build` overload takes the alias table, keyword table, and productions.
- `PublicSurface.txt` gains 153 lines for the namespace. No purity or architecture list changed. The purity test caught one `List` that a collection expression with a spread emitted, and that line was rewritten.

**Tests (tasks 3.4 and 3.5).** All are in `tests/Grimoire.GameRules.Tests/Glossary/`.
- `KeywordAliasTests`: 7, all pass. They check the committed table against the seed, and use synthetic tables to show each check fires: an alias pointing at an alias names both keys, a key no seed card lists, keys differing only by case, and a key equal to its target.
- `GlossaryDriftLogicTests`: 12 (7 facts, 5 theory rows), all pass. They cover a clean edition, a keyword-table entry the edition lacks, an alias with no keyword rule, duplicate normalized names, both candidate groups, an aliased keyword that is no candidate, the shared-ending rule, and a report free of fixture text.
- `MechanicGlossaryTests`: 40 (24 facts, 16 theory rows), all pass. They cover every bullet of task 3.5, plus the three empty rules states, a capability the taxonomy lacks, the query length in code points, and the two rule records' `ToString()` leaving out text and examples. One query puts a name, keyword, rule-number, and rule-text match side by side to show the full order.
- `GlossaryNamesTests`: 2, all pass.
- `GlossaryDriftCheck`: 1 explicit test, reported skipped when `GRIMOIRE_RULES_FILE` is unset. It reads the file with `LocalRulesAnchorCheck`'s variables and file rules (run it with `--explicit only --filter-class '*GlossaryDriftCheck'`).
- `SeedKeywords` reads 39,412 Oracle cards and 941 distinct keywords, 940 under keyword equality (`Family Gathering` and `Family gathering`).
- The GameRules project: 1,716 tests, 1,710 pass, 6 skipped (the three explicit local checks and the three performance budgets), 0 fail. The Release build, `dotnet format --verify-no-changes`, and `pnpm check:naming` are clean.

**Drift check (the same 2026-11-06 edition and SHA-256 as above).** The first column is the alias table left empty, the second is the table as committed.

| Line | No aliases | 29 aliases |
| --- | --- | --- |
| Keyword rules | 266 (71 under 701, 195 under 702) | 266 |
| Mechanics | 266 | 266 |
| Duplicate normalized names | none | none |
| Seed keywords resolved | 238 | 267 |
| Seed keywords unresolved | 702 | 673 |
| Failures | 8: the eight landwalk keyword-table entries | 0 |
| Contains group | 77 | 56 |
| Shares-an-ending group | 126 | 118 |

The check counts keywords under keyword equality, so the one case pair counts once. That is why Decision 2's 703 unresolved keywords and 204 candidates read 702 and 203 here.

**Alias entries chosen (29).** Each group is listed under the mechanic's identifier, with the subrule that says the form is that mechanic.
- `landwalk`, 8 (702.14a, walk forms named for a land type or a kind of land): Islandwalk, Legendary landwalk, and Nonbasic landwalk from the contains group; Swampwalk, Forestwalk, Mountainwalk, Plainswalk, and Desertwalk from the shares-an-ending group. Wind Walk stays out.
- `cycling`, 11 (702.29e, typecycling forms named for a card type, subtype, or supertype): Typecycling, Landcycling, Basic landcycling, Plainscycling, Islandcycling, Swampcycling, Mountaincycling, Forestcycling, Slivercycling, Wizardcycling, and Halflingcycling.
- `partner`, 3 (702.124a lists the partner abilities): Partner with; Choose a background, which the report placed under `rebound`; and Doctor's companion, which it placed under `companion`.
- One each, from the subrule that calls the form a variant: Hexproof from to `hexproof` (702.11d), Multikicker to `kicker` (702.33c), Megamorph to `morph` (702.37b), Commander ninjutsu to `ninjutsu` (702.49d), and Double agenda to `hidden-agenda` (702.106f; the report placed it under `double`).
- `daybound-and-nightbound`, 2 (702.145b and 702.145e): Daybound and Nightbound.
- **Left out.**
  - Affinitycycling, the contains group's twelfth cycling form. Its card searches for a card with affinity, which is not a card type, subtype, or supertype, so 702.29e's general wording does not cover it.
  - Every other candidate. Each is a named ability, an ability word, or a word the keyword rule does not mention, such as Devour Intellect, Metalcraft, Magecraft, and Warp Blast.

**Not anticipated by the design.**
- **Fewer typecycling forms.** The table holds 11 typecycling forms, not the 12 that Decision 2 counts, because Affinitycycling fails 702.29e. The owner can overrule this with one entry.
- **More forms than expected.** The rules text also names Choose a background, Doctor's companion, Double agenda, Daybound, Nightbound, Hexproof from, Multikicker, Megamorph, and Commander ninjutsu as forms of their mechanics. Three of them sat in a candidate group under the wrong mechanic.
- **Extra public members.** `Empty(state, ruleset)` gives the server a model for the three empty rules states, and `IsQueryValid` with `MaxQueryCodePoints` lets it reuse the query rule.
- **Edge cases with no spec text.**
  - A capability the grammar names but the given taxonomy lacks counts as not present and sorts last.
  - A rule-number query may end with one period, and matches after lowering. Accepting the trailing period is a deliberate choice the spec does not state.
  - The drift check's keyword-table failure does not read productions' `keywordFacts`. The four declaring productions name Enchant, Scry, and Cycling, which are all rule names.
- **README step.** The owner-run drift-check step in `scripts/rules-coverage/README.md` (Decision 2) is outside this part's write scope; task 8.1 (slice F) owns it.

**Review (task 3.7).** An independent reviewer read the whole slice: the parser against Decision 4, library purity, the read model against every bullet of its requirement, the 29 alias entries by rule number against the local file, the drift check, and the write set.
- **Material (fixed).** `ARuleNumberMatchRanksAfterKeywordsAndBeforeRuleText` never produced a keyword match, so the name > keyword > rule number > rule text order was only partly tested. It is now `MatchesRankNameThenKeywordThenRuleNumberThenRuleText`: one synthetic query matches four mechanics, one per kind, and the test asserts the full order.
- **Minor (fixed).**
  - The generated `ToString()` of `RulesetRuleEntry`, `GlossaryEditionRule` and `MechanicRule` printed rule text and examples. Each now overrides `PrintMembers` to print only number, order, depth, digest and an example count, and two tests prove it.
  - A default `Examples` made `RulesetRuleEntry` equality throw. It is now stored as empty, with a test.
  - Three evidence corrections: the Affinitycycling reason, the README step's owner (task 8.1), and the trailing-period choice recorded as deliberate.
- **Minor (carried to slice B).** `Mechanic`, `MechanicRule`, `GlossaryEditionRule` and `GlossaryCapability` compare their `ImmutableArray` members by reference, while `RulesetRuleEntry` compares examples by sequence. Nothing relies on either today; slice B aligns them if its cache needs value equality.
- **Rereview.** No material findings. It confirmed each fix and rescanned purity, rules text in fixtures, the write set and `PublicSurface.txt`. Its one optional minor, a hash assertion in `DefaultExamplesAreStoredAsEmpty`, was not taken: `GetHashCode` returns `OrderIndex`, so the assertion holds trivially.
- **Validate.** `pnpm validate` passed before the fixes (13 min 00 s, all lanes) and again after them (13 min 38 s, all lanes: GameRules 1,716 tests with 1,710 passed, integration 4,684 with 4,678 passed, server 442 passed, 0 failed).

### Slice B (Tasks 4.1 To 4.5)

**Rules text shape (task 4.1).** Everything is in `src/backend/Grimoire.Server/Features/Playtesting/Internal/Persistence/`.
- `RulesTextShape.v1.json` is the manifest for `public.mtg_rule_texts`: six columns, the primary key, the unique `(ruleset_id, number)` index, the `examples` array check, and the cascading foreign key to `mtg_rulesets`. `RulesTextShapeDdl.cs` holds Decision 4's `CREATE` statements.
- `RulesTextShape.cs` loads the manifest, names the shape `rules_text` at version 1, and lists its owned table.
- `RulesTextShapeStep.cs` runs at `MigrationStepOrder.RulesTextShape = 950`, right after the rules shape step. Its preflight refuses a table the migration role does not own, a shape mismatch, and an index or type that takes one of its names. It creates the table on a database without it, adds it to an existing rules database, and otherwise verifies it without DDL. It stamps `rules_text`, grants the web role `SELECT` and `INSERT`, and asserts five privilege facts. It logs events 2174 to 2177.
- `AddRulesShapeStep` also registers this step and its owned table, so one call still adds every rules table.
- `PlaytestingDbContext` maps `RuleTextRow` (`examples` as `jsonb` text, like the catalog payload), and the availability probe reports a `RulesText` state from the `rules_text` stamp.

**Ingest (task 4.2).** `RulesIngestCommand` now requires both shapes (`RulesTextAvailable`) and exits `3` naming the one that is missing.
- A `--file` source stores one text row per stored entry in the same save. A `--url` source stores none.
- A completed ruleset with no text rows, matched by a `--file` source with the same SHA-256 and parser version, gets its text filled in. The bytes are parsed again; a parse that is empty, gives a different entry count, or holds an unstorable entry is treated as a duplicate. A unique violation on `mtg_rule_texts_ruleset_id_number_index` from a concurrent fill-in is mapped to the duplicate exit `2`. Every other match stays a duplicate.
- Storability now also covers each body and example, with the same text rule as titles.
- Output and events carry counts only: `Stored completed ruleset …: N rules, H headings, T text rows` and `Added rule text to completed ruleset …: T text rows`.

**Diagnostics (task 4.3).** `DiagnosticEvents.Playtesting.cs` adds 2174 to 2177 (`PlaytestRulesTextShapeCreated`, `Verified`, `Refused`, and `OwnershipRefused`) and updates the block comment. Event 2180 gains `textRowCount` and the `text_added` outcome. `DiagnosticEventRegistryTests` declares the four events, counts 29 logging methods, and feeds hostile values through every new wrapper and both 2180 outcomes.

**Tests (task 4.4).** All pass.
- `RulesTextShapePostgreSqlTests` (new): 45. They cover:
  - clean create, adding the table to a rules database with rows, a second run verifying without DDL, and restamping. Like the sibling shape tests, "without DDL" is shown by its effects, not by capturing statements: the catalog projection, the rows, and `stamped_at` are unchanged, and the run logs 2175 only;
  - the check, unique, foreign-key, and not-null constraints, and the cascade delete;
  - 15 mismatches, plus a text table left without the ruleset tables;
  - ownership, four name and type collisions, a plan that only reads, and the step order;
  - the grant list and facts, web-role read and insert only, and seven excess privileges.
- `RulesIngestPostgreSqlTests`: 57 (47 before). New cases:
  - text, continuation lines, and examples from the rules body after a contents list;
  - `--url` storing no text, and a second `--url` fetch of the same bytes being a duplicate (exit `2`, no text rows, reason `duplicate`); this test fails when the `--file` guard on the fill-in is removed;
  - a later `--file` of the same bytes filling in the text, and a third run being a duplicate;
  - two concurrent fill-ins (one exits `0`, one `2`);
  - a `structural-v1` source ingested again;
  - three nul cases in text, a continuation line, and an example;
  - exit `3` for every non-available state of either shape;
  - text-table update and delete refused for the web role.
- Updated for the new table: `PlaytestingAvailabilityPostgreSqlTests` 19, `PlaytestingContextPostgreSqlTests` 9, `RulesShapePostgreSqlTests` 72, `PlaytestRulesetReaderPostgreSqlTests` 14, `DiagnosticEventRegistryTests` 26, `PersistencePostgreSqlTests` 12, `CatalogShapePostgreSqlTests` 46, the Decks persistence tests 76 (`DeckRulesStepPostgreSqlTests` 11 of them), and `ArchitectureBoundaryTests` 74 (which pins `mtg_rule_texts` to Playtesting).
- Namespace runs: `Playtesting.Persistence` 169, `Playtesting.Commands` 122, the root `Playtesting` namespace 20, `Persistence` 121, and the other `Playtesting.*` namespaces 371, all passing. The server unit tests: 442 pass. The GameRules project: 1,716 tests, 1,710 pass, 6 skipped.
- `PlaytestModesProcessTests.RulesIngestStoresAFileFromTheImportDirectory` now expects the text-row column (`{ 1, 5, 5, 0, 0 }`).
- The Release build, `dotnet format --verify-no-changes`, and `pnpm check:naming` are clean.

**Not anticipated by the design.**
- **Write set widened.** The new manifest is an embedded resource, so `src/backend/Grimoire.Server/Grimoire.Server.csproj` joined `shared` (`main` at `732e0f79`) for one `EmbeddedResource` line.
- **One availability gate.** `RulesTextAvailable` requires both the rules and rules text shapes, so ingest refuses when either is missing.
- **Fill-in checks.** A fill-in whose parse does not reproduce the stored ruleset is a duplicate, not a failure.
- **Event 2180's shape.** It takes a `textAdded` flag that picks the `text_added` or `completed` outcome.
- **URL storability.** A `--url` source still checks text storability and fails if a body or example is unstorable, though it stores no text.
- **Test support.** `CountsAsync` gains a fifth column for text rows, and `PlaytestingContextPostgreSqlTests` now maps five tables with three foreign keys.
- **Partial refusal.** "Partial" is read as a text table left without the ruleset tables. The step refuses it as a `constraint` mismatch, because its foreign key no longer resolves.
- **Insert order.** EF Core orders a save's inserts by key, and version 7 ids made in the same millisecond are not ordered. Two concurrent fill-ins deadlocked on the unique index. Text row ids are now sorted to follow the entry order, so the later fill-in waits and exits `2`.
- **Process test in scope.** `tests/Grimoire.Server.IntegrationTests/Playtesting/PlaytestModesProcessTests.cs` asserted the old four counts, so it joined the write set (`main` at `8a2daef5`) for the fifth column.

**Review (task 4.5).** An independent reviewer checked the slice against Decision 4, the spec deltas and every bullet of task 4.4, then reran the affected classes against a throwaway Testcontainers database. It found no material findings.
- **Deadlock fix: sound.** Both racing fill-ins insert the same keys in the same order. The loser blocks on the first key before it holds a lock the winner needs, then gets the unique violation and exits `2`. The fix holds whether EF Core orders inserts by key or by insertion order, and the race test passed 5 of 5 repeated runs.
- **Minor (fixed).**
  - Deleting the `storesText` guard in the fill-in check broke no test. The new test `ASecondUrlFetchOfTheSameBytesIsADuplicateAndAddsNoText` covers it, and it fails with the guard removed.
  - This evidence said the process test was outside the write set and the root `Playtesting` namespace passed 19 of 20. Both lines are refreshed above.
  - "Verify without DDL" is shown by its effects, as in the sibling shape tests. The tests bullet above now says so.
- **Rereview.** None was needed, since no material finding was raised. The fixes add one test and correct the evidence, and the guard was confirmed restored after the fail-without-guard check.
- **Validate.** `pnpm validate` passed after the fixes in 19 min 14 s, across all lanes. GameRules ran 1,716 tests (1,710 passed), integration ran 4,744 (4,738 passed) and server ran 442 (all passed), with 0 failures.

### Slice C (Tasks 5.1 To 5.6)

**Keyword filter (task 5.1).** Everything is in `src/backend/Grimoire.Server/Features/Catalog/Internal/`.
- `Http/CatalogParameterBinder.cs` binds `keywords[]` and plain `keywords` like the other list keys. `CatalogSearchRequest` gains `Keywords`: each value trimmed, blanks dropped, lowered with `ToLowerInvariant`, and deduplicated keeping the first. `Http/CatalogEndpoints.cs` documents the parameter on both transports.
- `Reading/CatalogKeywordSpellings.cs` holds the keyword-equality helpers (`CatalogKeywords`) and the spelling cache. The cache reads the latest completed import's identifier through `CatalogImportAuditReads.LatestSuccessful` on every keyword search, and reads the distinct stored spellings again only when that identifier changed. The spelling query (`CatalogSearchSql.KeywordSpellingsSql`) has the base filter's `game = 'mtg'` and `provider = 'scryfall'` scope.
- `Persistence/CatalogSearchSql.cs`: `CatalogSearchCriteria` gains the exact stored spellings, and `Where()` adds Decision 10's `EXISTS … = ANY(@keyword_spellings)` predicate with one text-array parameter.
- `Reading/CatalogReadService.cs` expands the keys to spellings before the count and page queries. When no spelling matches, it answers an empty page without running a search. `CatalogModule.cs` registers the cache and the read service as singletons.
- Both OpenAPI documents and `src/frontend/src/api/generated/schema.ts` were regenerated with `pnpm contract:regenerate`; the only change is the `keywords[]` parameter.

**Mechanic support contract (task 5.2).**
- `Contracts/PlaytestCatalogMechanics.cs` adds `ICatalogMechanicSupport` and its result records. `Internal/PlaytestSupport/CatalogMechanicSupport.cs` implements it, and `AddCatalogPlaytestSupport` registers it.
- `CapabilityPresence` lists every taxonomy capability in file order, with its `present` flag and rule anchors.
- `KeywordCoverageAsync` checks catalog readiness first, then reads `IRulesSupportReads`. Per snapshot it indexes the Commander-legal cards by keyword-equality key once, then takes each set's union and counts its granted cards.
- `KeywordCardsAsync` checks readiness, then runs the list's browse with only the keyword filter (page 1, the en-US presenter), and maps a `42501` read to `Unavailable`.
- `Internal/RulesSupport/CapabilityTaxonomy.cs` keeps each capability's `present` flag and an `Ordered` list in file order; `Capabilities`, `Embedded`, and `Parse` keep their signatures.

**Tests (task 5.3).** All pass. Keyword fixtures are synthetic.
- `Catalog/Keywords/CatalogKeywordSpellingTests` (new): 9. Normalization, grouping spellings by key, and expansion, including a synthetic `Skjærstep` / `SKJÆRSTEP` pair.
- `Catalog/Keywords/CatalogKeywordFilterPostgreSqlTests` (new): 17, in their own Testcontainers collection with four synthetic cards. They cover:
  - any-match, whole-keyword match with no search run for a near miss, letter case on either side, and an uppercase non-ASCII letter;
  - the filter combined with colors, types, text, and set, and blank values dropped;
  - the spellings read once per import, with every statement a read;
  - a newer completed mtg/scryfall import (`ANewerCompletedImportReadsTheSpellingsAgain`): the held import id changes, the spelling query runs again, and a keyword first stored with that import matches. The test removes its import and card afterwards.
- `Catalog/PlaytestSupport/CatalogMechanicSupportTests` (new): 21. They cover:
  - presence in file order, and the taxonomy keeping its members;
  - a capability whose `present` is missing, a string, or null, rejected with the "no present flag" message (3 cases);
  - an id listed twice with both `present` flags, rejected with the "lists cap.a twice" message, so the present check does not hide the duplicate-id guard;
  - union coverage with differing letter case, the awaited shared build, and a cancelled wait;
  - an unavailable manifest (3 cases), and a `42501` read;
  - a remembered build failure that answers `unavailable` without a second read, then recovers once the clock reaches the end of the 30-second backoff;
  - a catalog that is not `available` (3 states, no reads), blank keywords, the limit bounds, and the registration.
- `Catalog/PlaytestSupport/CatalogMechanicSupportPostgreSqlTests` (new): 6. `KeywordCardsAsync` gives the same total and first concepts as the list operation's first page for the deck catalog fixture (limits 1, 12, 21, and 24), matches under keyword equality with only reads, and answers `Incompatible` on a `42501` read.
- Updated: `CatalogParameterBinderTests` 59, `CatalogReadSqlShapeTests` 327 (a keyword dimension, the exact predicate and its one array parameter, and the scoped spelling query), `CatalogTransportContractTests` 66, `PublicOpenApiDocumentTests` 14 (the parameter pin), and `PersistencePostgreSqlTests` 12. Unchanged and passing: `PublicApiSurfaceTests` 11, `AppOpenApiDocumentTests` 10, `RulesSupportReferenceDataTests` 34, and the server unit tests 442, including `ArchitectureBoundaryTests`.
- `tests/Grimoire.Server.IntegrationTests/Catalog/RulesSupport/RulesSupportReferenceDataTests.cs` is outside the write set and unchanged. Its duplicate-id case in `ATaxonomyThatIsNotOneIsRejected` has no `present` flags, so it now fails on the missing flag before the duplicate check. It still passes, because it accepts any `InvalidDataException`; the duplicate-id guard is covered by the new `CatalogMechanicSupportTests` case above.
- The Release build, `dotnet format --verify-no-changes`, and `pnpm check:naming` are clean.

**Catalog list route (task 5.4).** `keywords` is a catalog filter key in `src/frontend/src/features/catalog/urlState.ts`, so it parses from `keywords[]` and plain `keywords`, serializes as `keywords[]`, counts as an active filter, and clears with the others. Its values keep their spelling, so the chip shows the name the link carried. `CatalogListView.vue` labels its chips "Keyword: …". Back-to-search and print-family links already carry every filter key, and the API adapter sends `keywords[]`. The filters dialog offers no keywords.
- Unit tests: 1,352 pass. New keyword cases:
  - `urlState.test.ts`: parsing, serializing, canonical form, and clearing, and the full round trip now includes `keywords[]`;
  - `src/api/catalog.test.ts`: the adapter sends `keywords[]`;
  - `src/app/catalog.test.ts`: chips, the Oracle detail URL, every print-family link carrying the keywords, a print page's back-to-search, removing one chip, and clearing.
- `e2e/catalog-journeys.e2e.ts` adds the glossary-link journey: two `keywords[]` values, one in lower case, give two chips and only matching cards, survive a result and back-to-search, and clear. The file ran locally against the release build: 24 of 24 pass at both viewports.
- Type check, lint, the boundary check, the generated-contract check, the build, and the bundle budgets pass (catalog chunk 29,277 of 153,600 bytes gzip).

**Keyword browse p95 (task 5.5).** The keyword browse is not slower than the same browse without the filter: the worst keyword p95 is 0.89 times the worst unfiltered p95, under the 2× gate.

| Workload | Query | Concurrency-1 p95 per repetition (ms) |
| --- | --- | --- |
| `browse-p1` | none | 3,196.8, 3,582.4, 3,812.5 |
| `keyword-common` | `keywords[]=Flying` (3,529 cards) | 2,688.2, 2,425.2, 3,229.9 |
| `keyword-rare` | `keywords[]=pavitr's sevā` (1 card, the non-ASCII seed keyword, lower case) | 3,108.1, 3,378.9 |

- **Ratio.** Worst against worst: 3,378.9 / 3,812.5 = 0.89. Median p95 against median p95: 0.75 for `Flying`, and at most 0.94 for the rare keyword.
- **Method.** Repeatable with the two files below. The `grimoire-validate` stack built from this branch, reset, and bootstrapped from the committed seed: 120,184 prints and 39,412 Oracle cards. `web` and `db` were each limited to 2 CPUs and 2 GiB with no extra swap, and `web` was restarted. The run used `scripts/perf/catalog/perf.mjs` with a one-off workloads file that named these entries, against `/api/v1/catalog/mtg/cards` with a bearer token: 10 sequential warm-ups per workload, then 3 repetitions of 50 requests at concurrency 1, nearest-rank p95 per repetition. The host was shared and loaded (load average about 8 to 9 on 14 cores), which is why the unfiltered p95 sits above its 2026-11-21 value of 2,585 ms.
- **Interrupted.** Partway through `keyword-rare`'s third repetition another session recreated the `grimoire-validate` project, and every later request failed with a socket error. That repetition and the planned `keyword-multi` workload (`flying`, `Trample`, `WARD`) have no valid samples and are left out. The workloads ran in order, so `browse-p1` and `keyword-common` finished before the interruption.
- **Files.** Save both in one directory, then run `node scripts/perf/catalog/perf.mjs --workloads <dir>/workloads.json --out .tmp/perf/keywords/perf.json --containers db,web` after the prerequisites in `scripts/perf/README.md`. The budgets are placeholders (the frozen `browse-p1` budget, and twice it for keywords); the gate is the ratio.

  `workloads.json`:

  ```json
  {
    "description": "Slice C keyword browse p95 against unfiltered browse; budgets are placeholders, the gate is the ratio.",
    "corpus": "corpus.json",
    "locale": "en-US",
    "warmups": 10,
    "repetitions": 3,
    "requestsPerRepetition": 50,
    "concurrency": [1],
    "workloads": [
      { "id": "browse-p1", "budgetMs": 2896, "entries": ["browse-p1"] },
      { "id": "keyword-common", "budgetMs": 5792, "entries": ["keyword-common"] },
      { "id": "keyword-rare", "budgetMs": 5792, "entries": ["keyword-rare"] },
      { "id": "keyword-multi", "budgetMs": 5792, "entries": ["keyword-multi"] }
    ]
  }
  ```

  `corpus.json`:

  ```json
  {
    "name": "catalog-keyword-perf",
    "description": "Slice C keyword browse against the same browse without the filter, over the committed MTG seed.",
    "locales": ["en-US"],
    "entries": [
      { "id": "browse-p1", "kind": "index", "params": [] },
      { "id": "keyword-common", "kind": "index", "params": [["keywords[]", "Flying"]] },
      { "id": "keyword-rare", "kind": "index", "params": [["keywords[]", "pavitr's sevā"]] },
      { "id": "keyword-multi", "kind": "index", "params": [["keywords[]", "flying"], ["keywords[]", "Trample"], ["keywords[]", "WARD"]] }
    ]
  }
  ```

**Not anticipated by the design.**
- **Spelling unit tests location.** They are in `tests/Grimoire.Server.IntegrationTests/Catalog/Keywords/`, not `tests/Grimoire.Server.Tests/Catalog/Keywords/`, because the server unit test project cannot see `internal` types. Both paths are in the write set.
- **Concrete read service.** `ICatalogReadService` is unchanged, because a test double outside the write set implements it. `CatalogModule` registers the concrete `CatalogReadService`, maps the interface to it, and the mechanic support uses its new `KeywordBrowseAsync`. The three-argument constructor stays for `CatalogReadTestHost.cs`, a test host outside the write set, but it is now `internal`, so dependency injection, which picks only public constructors, cannot use it to create a second cache. The test hosts inside the write set pass an explicit cache.
- **Presence required.** The taxonomy reader now requires every capability to have a boolean `present`, and rejects the file otherwise. The flag is checked as each capability is read, before the duplicate-id check.
- **Coverage reasons.** Unavailable coverage carries a fixed reason token: the catalog's readiness reason, `catalog_privilege_denied`, a support manifest reason, or `snapshot_failed`.
- **Card limit.** The `KeywordCardsAsync` limit is 1 to 24, published as `ICatalogMechanicSupport.MaximumKeywordCards`. Blank keywords answer no cards after the readiness check, and the browse uses the en-US presenter.
- **Keyword case in the URL.** The browser keeps each keyword's spelling, and its duplicate check is case-sensitive. The server dedupes under keyword equality.
- **Test host.** `PlaytestCatalogTestHost.cs` gains `CatalogReads()` and `MechanicSupport(...)` for the PostgreSQL contract tests.
- **Documentation.** The `README.md`, `docs/architecture.md`, and `scripts/rules-coverage/README.md` lines from Decision 14 are left to slice F.

**Review (task 5.6).** An independent reviewer checked the slice against Decisions 7 and 10, the spec deltas and every bullet of tasks 5.1 to 5.5. It found two material findings, both test gaps rather than code defects.
- **Material (fixed).**
  - The duplicate-id guard was no longer tested. The `present` check runs first, so a duplicate case without `present` flags failed for the wrong reason. `CatalogMechanicSupportTests` now checks exact messages: a theory for a missing, string or null `present`, and a duplicate case where both entries carry `present`. Removing either check fails its test.
  - No test showed the spelling cache refreshing after a new import. `ANewerCompletedImportReadsTheSpellingsAgain` adds a newer completed mtg/scryfall import and a card with a new keyword, then asserts the held import changes, the spellings are read again, the new keyword matches, and every statement is a read. It removes its rows afterwards.
- **Minor (fixed).**
  - The three-argument `CatalogReadService` constructor is now `internal`, so dependency injection cannot build a second cache with it.
  - `SearchPageAsync` has a comment saying an empty keyword list means no filter until the spellings are filled in.
  - The remembered-failure test now moves the clock to the end of the backoff and asserts the next request succeeds.
  - The app test checks that every print-family link and the print page's Back To Search carry `keywords[]`, and the `urlState` round trip includes keywords.
  - The p95 workloads, corpus and run command are recorded above, and the `TaxonomyCapability` doc comment lists `present`.
- **Accepted as is.** The six deviations listed above, the p95 evidence without a three-keyword row (the rare keyword already forces the full scan), and keeping each keyword's spelling in the URL.
- **Outside the write set.** `RulesSupportReferenceDataTests.cs` keeps a duplicate-id case with no `present` flags, which now trips the `present` check first and still passes because it accepts any `InvalidDataException`. `CatalogReadTestHost.cs` still calls the internal constructor. Both are left for a later change.
- **Rereview.** A second reviewer checked all eight fixes, the write set, the synthetic fixtures and the test counts, and found no material findings.
- **Validate.** `pnpm validate` passed in 13 min 18 s across all lanes. GameRules ran 1,716 tests (1,710 passed), integration ran 4,962 (4,956 passed), server ran 442 (all passed), and the frontend ran 1,352 unit tests and the e2e suite, with 0 failures. Three earlier runs failed for reasons outside the slice: a host load of over 200 timed out vitest tests that pass alone, and one run crossed midnight UTC, which gave the empty analytics fixture user a second daily snapshot.

### Slice D (Tasks 6.1 To 6.5)

**Read model (task 6.1).** Everything is in `src/backend/Grimoire.Server/Features/Playtesting/Internal/Glossary/`.
- `GlossaryReadService.cs` follows Decision 8. The probe runs first, and an unavailable `rules` or `rules_text` shape answers `unavailable` with no ruleset table read. Then one `REPEATABLE READ` transaction, set `READ ONLY`, reads the latest completed ruleset and one `EXISTS` for its text rows. Readiness and the glossary share one ordering, `PlaytestRulesetReader.LatestCompletedFirst`. Unless the cache holds that ruleset's model, the same transaction reads its 701 and 702 text rows joined to their entries for the order position.
- `GlossaryModelCache` keeps one entry, keyed by ruleset identifier, and is filled only for a ruleset with text. It stores a model only when nothing is held or the held entry is for the same or an older ruleset (`GlossaryRulesetKey`: ingested, then inserted, then identifier), so a slow request never replaces a newer model. Capability presence comes from `ICatalogMechanicSupport.CapabilityPresence()` when the model is built.
- Per request, coverage is one `KeywordCoverageAsync` call. A detail read also asks `KeywordCardsAsync` for 12 cards. Neither refuses the request: an unavailable answer is reported in the body.
- `GlossaryRepresentations.cs` holds the list and detail bodies from Decision 11 and the wire enums, whose tokens are `GlossaryNames`'s.
- `GlossaryRegistration.cs` registers the cache and the service as singletons, in the `web` mode only.

**Routes (task 6.2).**
- `GlossaryEndpoints.cs` maps `GET /app-api/rules/mtg/mechanics` and `GET /app-api/rules/mtg/mechanics/{id}` behind `AccountsPolicies.AuthenticatedUser` and the app-api request protection. `PlaytestingModule.cs` registers and maps them. Nothing is mapped under `/api/v1`.
- The list binds `q`, `kind`, and `engine_status` from the raw query string. A too-long `q`, a value outside the tokens, or any of the three keys given twice is a `400` with the catalog list's validation shape, keyed by the refused key. An operation transformer documents the three parameters.
- `GlossaryProblems.cs` adds `urn:grimoire:problem:mechanic-not-found` with the `rulesState` member and the fixed failure texts. Every unknown or malformed identifier gets that one `404`.
- `pnpm contract:regenerate` updated `src/backend/Grimoire.Server/openapi/grimoire.json` and `src/frontend/src/api/generated/schema.ts`. The public document is unchanged.

**Tests (tasks 6.3 and 6.4).** All pass. Every edition is synthetic placeholder text, stored by the production `rules-ingest` command.
- `Playtesting/Glossary/GlossaryRoutePostgreSqlTests` (new): 13, in their own Testcontainers collection over the whole web host. They cover:
  - the list's fields, order, metadata, and one coverage call over the whole model;
  - name, rule number, and rule text search, kind and engine status filters, blank and empty values, ignored keys, and a 100 code point query;
  - the detail's rules, depths, continuation line, examples, capabilities, coverage for its one keyword set, and 12 example cards;
  - the production contract on a database with no catalog import (`not_ready`), with coverage `unavailable` and `not_ready` in `examples`;
  - `no_ruleset`; `no_text` after a URL ingest, then `available` once a file fills the text in; `no_text` for a `structural-v1` ruleset;
  - `unavailable` for a missing or mismatched `rules` or `rules_text` row, with no statement naming `mtg_rule_texts`, `mtg_rulesets`, or `mtg_rule_entries`;
  - ten unknown or malformed identifiers, each the one `404` with the rules state, and nine refused inputs, each a `400` with no rules read;
  - a bearer token with every advertised scope (`ApiScopes.All`) and no session, and no credentials, both `401` with no rules statement;
  - read statements only, with the rules, rule text, and catalog row digests unchanged. This test uses the scripted contract; slice C's `CatalogMechanicSupportPostgreSqlTests` shows the production contract's reads are reads;
  - the model built once per ruleset and rebuilt for a newer one.
- `Playtesting/Glossary/GlossaryModelCacheTests` (new): 3. An older ruleset's model never replaces a newer one, a same or newer one does, and the key order.
- `Playtesting/Glossary/GlossaryRouteTableTests` (new): 3. Exactly two session-only `GET` routes, nothing under `/api/`, no glossary path, schema, or problem type in the public document, and wire tokens equal to `GlossaryNames`.
- Updated: `AppOpenApiDocumentTests` 10 (the two paths, their tag, and their problem types) and `ArchitectureBoundaryTests` 76 (`Glossary` in `PlaytestingInternalAreas`, `TheGlossaryReachesTheCatalogOnlyThroughTheMechanicSupportContract`, and `CatalogNeverDependsOnPlaytesting`). Unchanged and passing: `PlaytestRulesetReaderPostgreSqlTests` 14 (over the shared ordering), `PublicOpenApiDocumentTests` 14, `PlaytestHttpAuthorizationTests` 64, and `AccountHttpBoundaryTests` 80.
- The Release build, `dotnet format --verify-no-changes`, `pnpm check:naming`, and the frontend type check are clean.

**Not anticipated by the design.**
- **Tag.** The glossary operations carry the existing `Playtests` OpenAPI tag. A tag of their own needs an edit to `src/backend/Grimoire.Server/Http/OpenApiDocuments.cs`, which is outside the write set.
- **Identity `503`.** Decision 9 lists `400`, `401`, and `404`. The routes also declare the `503` `identity-unavailable` the session pipeline answers while the identity gate is closed, as every other `/app-api` operation does. No glossary data state answers `503`.
- **Coverage with no mechanics.** When the rules state is not `available`, the model has no mechanics, so coverage is not read and `meta.coverage.state` is `unavailable`.
- **Detail coverage.** The detail read asks coverage for its own mechanic's keyword set only, not every mechanic's.
- **Query keys.** An empty `kind` or `engine_status` value means no filter, other keys are ignored, and a repeated `q`, `kind`, or `engine_status` is a `400`.
- **One transaction.** The ruleset read, the `EXISTS`, and the text-row read share one read-only transaction.
- **Request protection.** The routes carry the app-api request protection for consistency; a `GET` passes it.
- **Logging.** No new diagnostic event, and no test captures the glossary's logs.
- **Test location.** Query validation and the no-`/api/v1` check are tested in `tests/Grimoire.Server.IntegrationTests/Playtesting/Glossary/`, over the real host, not in `tests/Grimoire.Server.Tests/Glossary/` as Decision 13 names: the server unit test project cannot see `internal` types.
- **Slashed identifiers.** An identifier with a slash, such as `/app-api/rules/mtg/mechanics/a/b`, matches no glossary route, so it gets the `/app-api` fallback `404`, not `mechanic-not-found`.

**Review (task 6.5).** An independent reviewer checked the slice against Decisions 7, 8, 9, 11 and 13, the spec deltas and every bullet of tasks 6.1 to 6.4, and ran the glossary integration tests (16 of 16 passed). It found no material findings, and judged both the declared identity `503` and the reused `Playtests` tag acceptable, since the spec forbids `503` only for glossary data states and names no tag.
- **Minor (fixed).**
  - The glossary copied the latest-ruleset ordering. `PlaytestRulesetReader.LatestCompletedFirst` now holds it, and readiness and the glossary both use it.
  - An older model could replace a newer one in the cache. The cache now stores a model only when it is empty or holds the same or an older ruleset, ordered the way readiness orders them. `GlossaryModelCacheTests` covers it.
  - The bearer `401` test now asserts that no `mtg_` statement ran, and the catalog test asserts `not_ready` exactly.
  - The bearer token carries every API scope, and the evidence above records the test location, slashed identifiers, and the scripted catalog contract.
- **Accepted as is.** Log capture was skipped, since no small helper exists. If the database is swapped for one whose latest ruleset sorts earlier while the process runs, the cache refuses the new model and rebuilds on each request until restart; answers stay correct.
- **Rereview.** The reviewer checked every fix, confirmed the shared ordering leaves readiness unchanged and the cache order matches it, and found no material findings.
- **Validate.** `pnpm validate` passed in 10 min 37 s across all lanes. GameRules ran 1,716 tests (1,710 passed), integration ran 4,981 (4,975 passed), server ran 444 (all passed), and the frontend ran 1,352 unit tests and the e2e suite, with 0 failures.

### Slice E (Tasks 7.1 To 7.4)

**Adapter and registration (task 7.1).**
- `src/frontend/src/api/glossary.ts` adds `listMechanics({ q, kind, status })` and `getMechanic(id)` on the typed transport, re-exported through `src/api/index.ts`. Blank search text is not sent, `status` goes out as `engine_status` with the same value, and an unknown `kind` or `status` is dropped before sending. A success body without `data`, `meta`, and `meta.rules` (and, for the detail, `rules` and `examples`) is an unreadable success.
- `src/api/problem.ts` adds the `mechanic-not-found` kind with its `rulesState`, classified by type only; a missing or unknown `rulesState` is `unexpected`.
- `src/frontend/src/features/glossary/` holds `index.ts` (route records with `import()` components only), `GlossaryListView.vue`, `GlossaryDetailView.vue`, `MechanicStatusBadge.vue`, `RuleTextList.vue`, `ExampleCards.vue`, `GlossaryProblem.vue`, `useGlossary.ts`, `urlState.ts`, and `presentation.ts`. Query keys are `['glossary', 'list', q, kind, status]` and `['glossary', 'mechanic', id]` with a 5-minute stale time.
- `router.ts` adds `/glossary` and `/glossary/:id`, both `requiresSession`. `AppShell.vue` shows "Glossary" after "Rules Support" to every signed-in user.
- The glossary entrypoint joins the lint rule's file list in `eslint.config.js` and `check-boundaries.mjs` (two rejected imports and the current entrypoint allowed). `check-bundle-budgets.mjs` adds the `glossary` group at 40,960 bytes gzip. `admin.test.ts` pins "Glossary" in the Primary Navigation list.

**Views (task 7.2).**
- List: a labelled search field (`maxlength` 100), the kind as a native radio group in a `fieldset` (All, Keyword abilities, Keyword actions), and an engine status `select`. `q`, `kind`, and `status` live in the URL; typing is debounced 300 milliseconds, and every URL change from the controls uses `router.replace`. A non-canonical address is replaced with its canonical form. Results are a `ul` whose items show the name as a link, the kind, the rule number, the engine status as text, the coverage as "covered of total cards" or "Coverage unknown", and, during a search, what matched. The count is announced in a polite live region.
- Detail: the name as the only `h1`; kind, rule number, and edition; `h2` sections Engine Support (status, its one-sentence explanation, card parser recognition, capabilities with Present or Missing), Coverage, Rules, and Example Cards. `RuleTextList.vue` keeps continuation lines with `white-space: pre-line`, labels each example "Example" once, and strips the stored `Example:` and the space after it. Example cards link to the Oracle detail, with the thumbnail (alt text the card name) or a "No image" state; "Browse all N cards in the catalog" opens `/catalog/mtg/cards` with one `keywords[]` per catalog keyword name, N being `examples.total`.
- States: loading (which says coverage counts may be prepared), unexpected error with a Retry button, empty search, the too-long validation message with no request, `no_ruleset` and `no_text` naming `pnpm rules:ingest --file <name>` and a hand-downloaded file, `unavailable` naming `migrate`, the same messages for a `404` carrying such a state, the not-found state otherwise, and the catalog state in place of the example cards. Every text is interpolated; nothing uses `v-html`.
- Layout: one column under 768 pixels with controls above the results, `overflow-wrap: anywhere` on names, rule numbers, and rule text, and a two-column example grid.

**Tests (task 7.3).**
- Frontend unit tests, all passing: `src/app/glossary.test.ts` (new) 30, covering the header link and its order, the anonymous redirect with no request, every list field, coverage unknown, the debounce (one replaced URL change and one request, at least 300 milliseconds), the radio group and select with `engine_status`, a shared URL restored, unknown values dropped, the too-long message with no request, the loading text, each rules state on both routes, empty search, error and retry on both routes, a previous failure hidden while the next search loads, Clear Search (not a link to itself) on the list's validation state, the list state carried to the detail and back, the detail sections and order, continuation lines, one "Example" label per example with the prefix removed, card and browse links, `no_capability_needed`, markup-like rule text, examples, and names rendered literally with no element added, the catalog states in place of cards, and not found with both ways back keeping the list's search. `src/api/glossary.test.ts` (new) 6; `src/features/glossary/urlState.test.ts` (new) 6; `src/features/glossary/presentation.test.ts` (new) 5; `src/api/problem.test.ts` 36 (2 new); `src/app/admin.test.ts` 34.
- `tests/Fixtures/playtest/e2e-ingest/rules.txt` gains `702. Placeholder Keyword Abilities`, `702.9. Flying`, two placeholder subrules, one continuation line, and one placeholder example, inserted before `903.`. No catalog fixture row was added.
- `src/frontend/e2e/glossary.e2e.ts` (new) on the `playtest` server: the header link and list fields, search, kind, and status through refresh and a second tab, the detail's synthetic rules with the labelled example and an example card followed to its catalog detail, the browse-all link landing on the catalog with the "Keyword: Flying" chip and the same total, and not found; and the `no_ruleset` state on the `available` server for both routes. `src/frontend/e2e/glossary-accessibility.e2e.ts` (new) on the `playtest` server, in the three color schemes at both viewport projects. List rows: results, empty search, search too long (over 100 characters of short words, so the address holds no token-shaped run), each of `no_ruleset`, `no_text`, and `unavailable` (the real list read with `meta.rules` rewritten through `page.route`), and a 500 with its Retry button and trace id. Detail rows: the mechanic, a catalog `not_ready` in place of the example cards (the real detail read rewritten), not found, each rules state (the real unknown-mechanic 404 with `rulesState` changed), and a 500. A keyboard journey searches, changes the kind by arrow key, opens the mechanic, and follows an example card, with visible focus at every stop. The continuation-line check in `glossary.e2e.ts` compares `innerText`, so it needs the rendered line break.
- Browser runs. In the first `pnpm validate`, `glossary.e2e.ts` passed and the too-long row failed in all six cells: its 101-letter query matched the storage guard's token-shaped pattern. After the fixes above, both files ran alone through the release harness (`pnpm --filter @grimoire/frontend run e2e:release e2e/glossary.e2e.ts e2e/glossary-accessibility.e2e.ts`, its own disposable stack, not `grimoire-app`): 30 of 30 passed.
- Scenario map. Open the glossary from the header: `app/glossary.test.ts` and `glossary.e2e.ts`. Search and share: both, the second tab in `glossary.e2e.ts`. Study a mechanic: both. Browse the catalog by mechanic: the browse link with two keyword names in `app/glossary.test.ts`, the landing with one keyword and the same total in `glossary.e2e.ts`, and two `keywords[]` chips in `catalog-journeys.e2e.ts` (slice C, from line 365). Glossary before any rules ingest: `app/glossary.test.ts` (each state, both routes) and `glossary.e2e.ts` (`no_ruleset`, both routes). Keyboard at phone width: `glossary-accessibility.e2e.ts`. Markup-like rule text: `app/glossary.test.ts`.
- Type check, lint, the boundary check, the build, the bundle budgets, and `pnpm check:naming` pass. The `glossary` group measures 11,585 of 40,960 bytes gzip; initial JavaScript is 62,931 of 256,000.

**Not anticipated by the design.**
- **Extra feature files.** `GlossaryProblem.vue` (the rules-state and error panel), `urlState.ts`, and `presentation.ts` sit beside the files Decision 12 names, with their own unit tests.
- **Every control replaces.** Kind and status changes and pressing Enter in the search also use `router.replace`, not only typing.
- **List state on the detail.** A result link carries `q`, `kind`, and `status` to the detail, and its Back To The Glossary link restores them.
- **Detail title.** The detail sets the document title to the mechanic name; the route's own title is "Glossary".
- **Status label.** `partial` reads "Partly implemented".
- **Boundary script counts.** The summary line in `check-boundaries.mjs` said 4 entrypoint imports and 7 allowed seams before this slice, against 6 and 9 checks; it now states the true 8 and 10.
- **Coverage loading.** The list and detail share one loading message for the whole read, since coverage arrives in the same response.
- **Ways back.** The problem panel's Back To The Glossary on the detail keeps the list's search, like the link above the heading; on the list itself the panel offers Clear Search instead.
- **Stale answers while loading.** While a new search loads, a previous failure, rules state, or empty answer is hidden and only the status says it is loading; a previous list of mechanics stays, dimmed.
- **Known and left as is.** The field's `maxlength` counts UTF-16 code units while the limit counts code points, so a search of astral characters stops early in the field; a URL still carries up to 100 code points. The live region repeats an unchanged count after a search that returns the same number.

**Review (task 7.4).** An independent reviewer checked the slice against Decisions 11, 12 and 13, the "Mechanic Glossary Experience" requirement and every bullet of tasks 7.1 to 7.3, and reran the four glossary unit files. It found one material finding.
- **Material (fixed).** The accessibility e2e covered only the list's results, empty and too-long states and the detail's found and not-found states, while task 7.3 asks for both routes and their states. It now also checks, through `page.route` rewrites of real responses, the list's `no_ruleset`, `no_text` and `unavailable` states and a `500` with Retry and the trace ID, and the detail's catalog `not_ready`, its `404` under each rules state, and a `500`.
- **Validate failure (fixed).** The first validate failed the too-long row in all six matrix cells: its 101-character query was token-shaped, so the shared URL guard refused it. The query is now space-separated words over the limit.
- **Minor (fixed).**
  - The continuation-line check compares `innerText`, so it fails if the line break is lost.
  - Both ways back on the detail keep the list's search, and the list's own error panel offers Clear Search instead.
  - Capability rows read "id: Present".
  - A new search hides a previous error, rules state or empty answer while it loads.
  - The scenario-to-test map above names where each scenario is tested, including the two-keyword browse.
- **Accepted as is.** The `maxlength` code-unit limit and the repeated-count announcement, both noted above. `page.unrouteAll()` without `ignoreErrors`, the edition line hiding briefly during a reload, and Clear Search adding a history entry are cosmetic.
- **Rereview.** The reviewer checked every fix, the response shapes behind each rewritten row, and the guard's run length, and approved the slice with no material findings.
- **Validate.** `pnpm validate` passed in 9 min 19 s across all lanes. GameRules ran 1,716 tests (1,710 passed), integration ran 4,981 (4,975 passed), server ran 444 (all passed), and the frontend ran 1,407 unit tests and the e2e suite, with 0 failures. Two earlier runs on the same files each failed one test outside the slice, and each passed in the other run: a browser-context teardown timeout in the administrator accessibility matrix, and a worker check-in timeout in `JobRecoveryPostgreSqlTests`.

### Slice F (Tasks 8.1 To 8.5)

All runs at `1b59c412`, the slice E commit, on 2026-12-02 (local time; 2026-12-03 UTC). "Load" is the host's one-minute load average on 14 cores, from `uptime`.

**Documentation (task 8.1).** Decision 14's lines, written from the code:
- `README.md`: a Glossary row in the status table, the catalog `keywords[]` filter, and the glossary's rules states among the operations guide's topics. The row says the rules text comes only from the owner's hand-downloaded file and only signed-in users see it, in the browser.
- `docs/architecture.md`: a new Glossary Routes section after Playtest Routes (routes, pipeline and auth boundary, order of checks, read model, cache, the `ICatalogMechanicSupport` edge, and the browser routes); `mtg_rule_texts`, the rules text shape step at order 950, and its grants under Persistence And Database Roles; `rules-ingest` with `structural-v2`, the table-of-contents skip, text from `--file` only, and the fill-in under Playtest Commands; a Keyword filter bullet under Catalog Routes; and, in Platform Shape, `Internal/PlaytestSupport` holding the mechanic support implementation, `ICatalogMechanicSupport` (`PlaytestCatalogMechanics.cs`) among the contracts Playtesting uses, and `Internal/Glossary`.
- `docs/development/development.md`: a Glossary In Development section (loading the hand-downloaded file into `.tmp/catalog-imports/` with `pnpm rules:ingest --file`, the synthetic fixtures, the two explicit local checks, and the glossary test commands), and the rules ingest bullet under Playtest Data now says what `--file` and `--url` store.
- `docs/operations/operations.md`: a Glossary States section (each rules state with its cause and fix, coverage unknown, missing example cards, and the slow first read); "What is stored", duplicates with the fill-in, re-ingest after an upgrade with the new snapshot digest, and exit `3` naming the `rules_text` shape under Rules And Banlist Ingest; the rules text shape step and its refusals (2176 and 2177) under Rules Shape Refusals; and rows for 2174 to 2177 and the widened 2180 in the diagnostics table.
- `scripts/rules-coverage/README.md`: step 4 of Local Rules Reference runs the drift check, with what it fails on and what it only reports, and In The App says the server now reads each capability's `present` flag in file order and rejects a taxonomy without it. Its citation of decision record 0002 is unchanged; task 9.3 moves it to 0006.
- Where the code and the design differ, the documents follow the code: the glossary operations carry the `Playtests` tag and declare the identity `503`, the detail asks coverage for its own keyword set only, and a slashed identifier gets the `/app-api` fallback `404` (slice D); `partial` reads "Partly implemented" (slice E).
- `pnpm check:docs` passes.

**Local checks on the owner's edition (task 8.2).** The file is the one slice A used: edition 2026-11-06, SHA-256 `d7cdcc11f2b7ab88b1164791dd0cafb6bf0c4e1f0863e0ee6abca2d3a7fb7674`. Both checks ran with `GRIMOIRE_RULES_FILE` and `GRIMOIRE_RULES_EDITION`, the anchor check with `--filter-namespace '*RuleIndex*'` and the drift check with `--filter-class '*GlossaryDriftCheck'`, both `--explicit only` in Release. Every figure equals slice A's.

| Line | Slice A | Slice F |
| --- | --- | --- |
| Parser | `structural-v2` | `structural-v2` |
| Entries, distinct numbers | 3,339, 3,339 | 3,339, 3,339 |
| Checked numbers, missing | 291, none | 291, none |
| Diff against itself | `same 291` | `same 291` |
| Keyword rules (701, 702) | 266 (71, 195) | 266 (71, 195) |
| Mechanics, alias entries | 266, 29 | 266, 29 |
| Seed Oracle cards, keywords (under keyword equality) | 39,412, 941 (940) | 39,412, 941 (940) |
| Seed keywords resolved, unresolved | 267, 673 | 267, 673 |
| Drift failures | 0 | 0 |
| Contains, shares-an-ending groups | 56, 118 | 56, 118 |

**Glossary p95 (task 8.2).** No design or spec names a glossary budget, so these are recorded, not judged; the only budget they meet is `report-engine-coverage`'s 15-second snapshot build, which the first read awaits.
- **Stack.** The disposable `grimoire-validate` project, under the validate-profile lock taken the way `pnpm validate` takes it: `pnpm reset --profile validate` (image built from this worktree), `pnpm catalog:bootstrap --profile validate` (120,184 prints, 39,412 Oracle cards), then `pnpm rules:ingest --profile validate --file <the edition above> --rules-version 2026-11-06 --effective-date 2026-11-06`, which stored 3,339 rules, 157 headings, and 3,339 text rows under `structural-v2`. `web` and `db` were each limited to 2 CPUs and 2 GiB with no extra swap, as `scripts/perf/README.md` describes. The stack was stopped and the lock released afterwards. `grimoire-app` was not touched.
- **Client.** A one-off Node client, not committed, reused `scripts/perf/decks/lib/session.mjs` to sign in a fresh user through `/dev/mailbox` and `scripts/perf/lib/stats.mjs` for nearest-rank percentiles. It printed numbers and states only. Every answer was `200` with rules `available` and coverage `available`; the list held 266 mechanics.
- **First request after a start.** Three rounds per route: `docker restart` of `web`, wait for `/health/ready` to report the catalog `available` (1.89 to 1.92 s after the restart), sign in (0.18 to 0.21 s), then one read. `web` starts the rules support snapshot build in the background at startup, and the read awaits it; `1510` logged builds of 7.35 to 7.70 s over 33,383 cards, against `report-engine-coverage`'s 5.74 s on an idle host.

  | Route | Round 1 | Round 2 | Round 3 | Load |
  | --- | --- | --- | --- | --- |
  | List, unfiltered | 7,191.8 ms | 7,049.7 ms | 7,198.9 ms | 3.5 to 4.0 |
  | Detail, `flying` | 9,600.4 ms | 10,101.4 ms | 9,851.9 ms | 3.6 to 4.4 |

  The detail's extra 2.5 s is its example cards: `KeywordCardsAsync` runs the catalog's keyword browse, which is not cached.
- **Warm.** One session, 10 warm-ups per workload, then 3 repetitions of 50 sequential requests. The list search cycles `q` over `walk`, `cycling`, `702.9`, and `counter`; the detail cycles `flying`, `landwalk`, `cycling`, `partner`, and `scry`.

  | Workload | p95 per repetition | Max | Load |
  | --- | --- | --- | --- |
  | List, unfiltered | 9.36, 8.39, 6.96 ms | 16.0 ms | 4.4 |
  | List, search | 5.19, 6.59, 7.44 ms | 8.2 ms | 4.4 |
  | Detail | 2,373.0, 2,347.1, 2,340.3 ms | 2,450.4 ms | 4.3 to 5.8 |

  A warm list is served from the cached model plus one coverage call over the shared snapshot. The warm detail is dominated by the keyword browse, as the first read is: it sits under the frozen catalog `browse-p1` budget of 2,896 ms and close to slice C's keyword browse figures.

**Keyword browse p95 (task 8.2).** Slice C's measurement stands and was not repeated, because a repeat costs about 15 minutes of a shared host: worst keyword p95 3,378.9 ms against worst unfiltered 3,812.5 ms, a ratio of 0.89 under the 2× gate (Slice C, "Keyword browse p95", with its workloads, corpus, and command). The glossary detail above runs the same browse at 2.34 to 2.37 s p95 on a lighter host. Slice C's run was interrupted: `keyword-rare` has two repetitions and `keyword-multi` never ran, yet the ratio gate still passes on what was measured, and the warm glossary detail, whose `examples` browse carries every catalog keyword of its mechanic (nine for `landwalk`, twelve for `cycling`), stands as the multi-keyword figure.

**Area 15 per-change items (Decision 17).**
1. **Estimate.** 13 at 4a's Decision 13, rescaled to 21 at checkpoint 3.
2. **Actual and commits.** Six non-merge, non-claim commits on the branch so far (`git log --oneline main..HEAD`): the owner approval record (`342b494f`) and slices A to E (`bdc5aa2d`, `cdb662c2`, `cf7617ab`, `ee97a3bf`, `1b59c412`). Slice F and the archive will make eight. Counted as checkpoint 3 counted `report-engine-coverage`, whose plan reconciliation was included, the reconciliation and checkpoint 3 commit `2d8b4452` on `main` makes nine. Actual points, an estimate in hindsight: **21**. The scope landed as planned, with no slice split, re-plan, or owner gate tripped. Each slice took one commit and one review round, with material findings only in A, C, and E, all test gaps rather than design changes. The unplanned work was small: two narrow write-set widenings in B, the fill-in deadlock fix in B, and the token-shaped e2e query in E. Against `report-engine-coverage`'s 13 (one snapshot, its routes, and pages), this change spans a parser version, a new shape and ingest path, a catalog filter and contract, a service with routes, and a frontend feature, about one and a half times the work, which is 21 on the scale.
3. **Capabilities added, split, merged, or found unneeded.** None.
4. **Staple map or deck map corrections.** None; `scripts/rules-coverage/data/**` is unchanged against `main`.
5. **Staples and decks unlocked.** None predicted and none actual: no support manifest, taxonomy entry, or map changed.
6. **Explicit performance command** (`docs/development/development.md`, "Rules Library Tests"), Release, single-threaded, load 4.7 before and 4.5 after. Every budget passed, as expected with the engine untouched; the figures sit within run-to-run noise of 4a's.

   | Workload | Budget | p95 | Headroom | 4a |
   | --- | --- | --- | --- | --- |
   | New game, four 100-card seats (n=200) | 25 ms | 0.967 ms | 25.9x | 2.331 ms |
   | Decision step in games with up to 2,000 events (n=11,808) | 5 ms | 4.157 ms | 1.2x | 4.304 ms |
   | Replay of 1,000 actions (budget on the max, n=10) | 2,000 ms | max 17.034 ms | 117.4x | max 16.529 ms |

7. **Productions, templates, and tier moves.** None. The compiler, the engine, and the three support manifests are unchanged against `main`.
8. **Walk, AI policy, and fingerprint effects.** None. One expected effect outside the engine: playtest sessions started after a `structural-v2` ingest record that parser version in their ruleset manifest, so their snapshot digest differs from earlier sessions' (Decision 4); walk fixtures pin their own manifests and are unchanged.

**Scenario map (task 8.3).** Every requirement and scenario in the six deltas, with the test that covers it. Paths are relative to `tests/Grimoire.Server.IntegrationTests/` (IT), `tests/Grimoire.Server.Tests/` (UT), `tests/Grimoire.GameRules.Tests/` (GR), or `src/frontend/` (FE). A C# test is named by its method, a frontend test by its title; (T) marks a theory or a looped title. Scenarios that the modified requirements carried over from the main specs map to their existing tests. Two lanes built the map from the code, and each name was checked by grep; the slice runs above and the slice E validate show them passing.

*`mtg-rules-capabilities`: "Versioned Rules And Banlist Provenance Without Verbatim Redistribution".* `RIT` is IT `Playtesting/Commands/RulesIngestPostgreSqlTests`, `BIT` is IT `Playtesting/Commands/BanlistIngestPostgreSqlTests`.

| Scenario | Tests |
| --- | --- |
| A rules source is ingested successfully | `RIT` `AFileStoresProvenanceStructuralEntriesAndOneTextRowPerEntry`, `AFileStoresTextContinuationLinesAndExamplesFromTheRulesBody` (no body or example in output or logs) |
| A rules source is fetched by URL | `RIT` `AnHttpsUrlStoresUrlProvenanceThroughAnOfflineHandler` |
| A source has no structural rules | `RIT` `ASourceWithoutRuleEntriesStoresFailedProvenanceAndExitsOne`; GR `Provenance/RulesetStructureParserTests` `RejectsTextWithNoRuleEntries` |
| Banlist names have different resolution outcomes | `BIT` `ABanlistStoresResolvedUnresolvedCategoryAndConditionalEntries`, `ANameTwoCardsShareIsAmbiguous` |
| Banlist source provenance changes while entries remain the same | `BIT` `IdenticalEntriesAreVersionedBySourceVersionAndDate`, `EachFingerprintInputChangesIt` (T) |
| Completed undated banlists have different ingestion seconds | IT `Decks/Banlists/DeckCommanderBanlistReaderTests` `UndatedSnapshotsWithDistinctSecondsPreferTheLaterIngestion` |
| Completed undated banlists share an ingestion second | same class, `UndatedSnapshotsSharingASecondAnswerOneOfThem` |

*"Ruleset Persistence And Rules Ingest Command".* `RSP` is GR `Provenance/RulesetStructureParserTests`.

| Scenario | Tests |
| --- | --- |
| Ingest a rules file | `RIT` `AFileStoresProvenanceStructuralEntriesAndOneTextRowPerEntry` |
| Attach examples to their rule | `RSP` `CapturesTextContinuationLinesAndExamples`, `BlankLinesAreDropped` |
| Keep a continuation line with its rule | `RSP` `CapturesTextContinuationLinesAndExamples`; `RIT` `AFileStoresTextContinuationLinesAndExamplesFromTheRulesBody` |
| Drop lines after the last subrule | `RSP` `DropsLinesAndNumberedSensesAfterTheLastSubrule` |
| Skip a table of contents | `RSP` `SkipsTheTableOfContents`; `RIT` `TableOfContentsLinesYieldToTheRulesBody` |
| Ignore numbered senses after the rules | `RSP` `DropsLinesAndNumberedSensesAfterTheLastSubrule`; `RIT` `AFileStoresTextContinuationLinesAndExamplesFromTheRulesBody`. `tests/Fixtures/glossary/rules-edition.txt` ends with senses `1.` and `2.`, and the parser test checks that `2` is absent and `1` keeps its body line |
| Read a source without a table of contents | `RSP` `AFileWithNoTableOfContentsSkipsNothing` |
| Fetch rules by URL | `RIT` `AnHttpsUrlStoresUrlProvenanceThroughAnOfflineHandler` (an in-process handler, no network) |
| Add text to a ruleset fetched by URL | `RIT` `AFileOfTheSameBytesFillsInTheTextOfAUrlRuleset` |
| Read a source with no subrule | `RSP` `AFileWithNoSubruleSkipsAndCutsNothing` |
| Two ingests fill in the same text | `RIT` `TwoConcurrentFillInsAddTheTextOnce` |
| Re-ingest a source stored by the previous parser | `RIT` `ASourceStoredByThePreviousParserIsIngestedAgain` |
| Ingest an unparseable source | `RIT` `ASourceWithoutRuleEntriesStoresFailedProvenanceAndExitsOne` |
| Ingest without the rules text shape | `RIT` `RulesIngestIsUnavailableWithoutTheRulesOrRulesTextShape` (T) |
| Name a file outside the import directory | `RIT` `AFileOutsideTheImportDirectoryIsRefused` (T) |
| Fetch rules over plain HTTP or past the size limit | `RIT` `AnUnacceptableUrlIsRefusedWithoutAFetch` (T), `AFetchThatStopsWritesNothing` (T), `ASlowResponseIsAbandonedAtThirtySeconds` (T) |
| Ingest the same rules source twice | `RIT` `TheSameSourceTwiceIsADuplicate`, `ASecondUrlFetchOfTheSameBytesIsADuplicateAndAddsNoText` |

*"Keyword Alias Table And Local Glossary Drift Check" (added).*

| Scenario | Tests |
| --- | --- |
| An alias points at another alias | GR `Glossary/KeywordAliasTests` `AnAliasThatPointsAtAnotherAliasNamesBothKeys` |
| An alias key is not a catalog keyword | same class, `AKeyThatNoSeedCardListsIsNamed` |
| The compiler recognizes a keyword the edition lacks | GR `Glossary/GlossaryDriftLogicTests` `AKeywordTableEntryTheEditionLacksFailsAndIsNamed`, `TheReportPrintsNoRuleText` |
| A seed keyword looks like a missing alias | same class, `CandidatesFallIntoTheContainsAndSharesAnEndingGroupsWithoutFailing`, `ASharedEndingIsAtLeastFourCharactersAndShorterThanTheName` (T) |
| No local edition is supplied | GR `Glossary/GlossaryDriftCheck` `TheLocalEditionAgreesWithTheAliasAndKeywordTables`, explicit: without `GRIMOIRE_RULES_FILE` it reports skipped, which is the scenario |

*"Mechanic Glossary Read Model" (added).* `MGT` is GR `Glossary/MechanicGlossaryTests`, `GRT` is IT `Playtesting/Glossary/GlossaryRoutePostgreSqlTests`.

| Scenario | Tests |
| --- | --- |
| No rules edition has been ingested | `GRT` `AnswersNoRulesetWithAnEmptyListAndTheNotFoundForAnyIdentifier`; `MGT` `EveryOtherRulesStateIsAnEmptyGlossaryThatNamesIt` (T) |
| The latest edition was stored without text | `GRT` `AnswersNoTextAfterAUrlIngestUntilALocalFileStoresTheText`, `AnswersNoTextForAStructuralRulesetThatPredatesRuleText` |
| Mechanics come from a synthetic edition | `MGT` `EveryKeywordRuleIsOneMechanicOfItsKindAndTheGeneralRulesAreNot`, `AMechanicListsItsKeywordRuleAndSubrulesInSourceOrderWithExamples` |
| A form of a mechanic is an alias | `MGT` `CatalogKeywordsAreTheNameAndItsAliasFormsUnderKeywordEquality`; IT `Catalog/PlaytestSupport/CatalogMechanicSupportTests` `KeywordCoverageCountsEachCommanderCardOncePerSet` (partial: the once-per-card count is shown on a synthetic two-keyword set, not on landwalk forms through the routes) |
| Capabilities come from the keyword table and the taxonomy | `MGT` `CapabilitiesComeFromTheKeywordTableAndTheTaxonomyAnchorsInTaxonomyOrder` |
| Recognition comes from the grammar | `MGT` `ParserRecognitionComesFromTheGrammar`, `AProductionMakesAKeywordLowerableEvenBesideANotLowerableTableEntry` |
| Keyword casing differs between sources | `MGT` `KeywordCasingThatDiffersAcrossSourcesStillMatches`; `CatalogMechanicSupportTests` `KeywordCoverageCountsEachCommanderCardOncePerSet` |
| A mechanic is renumbered between editions | `MGT` `AMechanicKeepsItsIdentifierWhenItIsRenumbered` |
| Coverage data is unavailable | `GRT` `KeepsEngineStatusFromCapabilityPresenceWhileCoverageIsUnavailable` (added in slice F: coverage scripted `unavailable`; absent coverage, `partial`, `implemented`, and `not_implemented` on the list and `partial` on the detail, the rest served); `GRT` `ReportsTheCatalogStateInTheBodyWhileTheCatalogIsNotReady` |
| Search by rule number | `MGT` `ARuleNumberMatchesItsMechanicsByRuleNumber` (T); `GRT` `SearchesNamesRuleNumbersAndRuleTextAndFiltersByKindAndEngineStatus` |
| Search by rule text | `MGT` `AWordOnlyInOneMechanicsRuleTextMatchesByRuleText`, `MatchesRankNameThenKeywordThenRuleNumberThenRuleText` |

*`delivery-and-operability`: "Playtest Diagnostics".*

| Scenario | Tests |
| --- | --- |
| Play a session with diagnostics captured | IT `Playtesting/Http/PlaytestHttpDiagnosticsTests` `EveryTransportEventFiresWithItsFieldsAndNoForbiddenValue`; IT `Playtesting/Sessions/PlaytestSessionStoreLifecycleTests` `StoreEventsCarryTheirFieldsAndNoIdentifiers` (carried over; over HTTP, not a browser journey) |
| Migrate and ingest with rule text diagnostics captured | Split across four tests, none running both modes: IT `Playtesting/Persistence/RulesTextShapePostgreSqlTests` `CleanDatabaseGetsTheV1ShapeAndIsStamped` (2174 after 2170); `RIT` `AFileStoresProvenanceStructuralEntriesAndOneTextRowPerEntry` (2180 counts only) and `EventsCarryCountsAndTokensButNoBodyUrlOrPath`; IT `Diagnostics/DiagnosticEventRegistryTests` `PlaytestingEventsSitInTheirSubBlocks` |

*`catalog-management`: "Print-Aware Catalog Filtering".* `CRP` is IT `Catalog/CatalogReadPostgreSqlTests`, `KFT` is IT `Catalog/Keywords/CatalogKeywordFilterPostgreSqlTests`.

| Scenario | Tests |
| --- | --- |
| Set and rarity filters are combined | `CRP` `SetAndRarityMustBeSatisfiedByTheSamePrint` |
| A print satisfies all print filters | `CRP` `AMatchingPrintRepresentsTheConceptOnce` |
| Colorless is selected | `CRP` `ColorlessAloneMeansAnEmptyIdentityAndWithAColorMeansNothing` |
| A submitted type fragment is not an offered top-level type | `CRP` `TypeFragmentsMatchAnySubstringOfTheFullTypeLine` |
| Keywords are filtered | `KFT` `AnyKeywordMatchesAndANearMissDoesNot`, `OnlyAWholeKeywordMatchesAndANonMatchRunsNoSearch` (T) |
| Keywords with a non-ASCII letter are filtered | `KFT` `ASyntheticKeywordWithAnUppercaseNonAsciiLetterMatchesItsLowercaseForm` (T); IT `Catalog/Keywords/CatalogKeywordSpellingTests` `AnUppercaseNonAsciiLetterLowersWithTheInvariantCulture` |
| A special-product concept is searched | `CRP` `ArtSeriesConceptsAreLeftOutOfSearchButKeepTheirDetail`; IT `Catalog/Reading/CatalogImportPrintsPostgreSqlTests` `MemorabiliaPrintsStillResolveByIdentifier` |

*`public-api`: "MTG Catalog Search Contract".* `CTC` is IT `Catalog/CatalogTransportContractTests`, `CPB` is IT `Catalog/CatalogParameterBinderTests`.

| Scenario | Tests |
| --- | --- |
| Return a browse-mode response | `CTC` `SearchTextSelectsTheModeOnBothTransports` (T), `SerializedResponsesConformToTheirDocumentedSchemas` |
| Return a search-mode response | the same two |
| Keep two values for one filter | `CTC` `ArrayKeysBindInRequestOrderOnBothTransports`; `CPB` `BracketAndPlainKeysBindToOneOrderedArray` |
| Filter by a mechanic's catalog keywords | `CTC` `ArrayKeysBindInRequestOrderOnBothTransports` (binding on `/api/v1`); `KFT` `AnyKeywordMatchesAndANearMissDoesNot` (matching, on the read service); IT `OpenApi/PublicOpenApiDocumentTests` `SearchDocumentsBracketArrayParametersAndBounds` |
| Normalize a partly numeric page | `CTC` `PageNormalizationReachesTheReadOnBothTransports` (T); `CRP` `ThePageAfterTheLastIsEmptyAndTheLastPageHasNoNext` |
| Bind plain repeated filter keys | `CRP` `PlainRepeatedSetKeysFilterRealDataToBothSets`; `CPB` `BracketAndPlainKeysBindToOneOrderedArray` |
| Refuse overlong search text | `CTC` `OverlongSearchTextIsAValidationFailureAfterReadiness`; `CPB` `SearchTextBoundCountsCodePointsAfterTrimming` |

*`modern-dotnet-platform`: "Catalog Read Feature".* `MST` is IT `Catalog/PlaytestSupport/CatalogMechanicSupportTests`.

| Scenario | Tests |
| --- | --- |
| Serve the same result to both transports | IT `Catalog/CatalogTransportPostgreSqlTests` `BothTransportsServeTheSameRepresentationFromTheRealReadService`; IT `Catalog/RulesSupport/RulesSupportRoutePostgreSqlTests` `BothTransportsServeTheSameRepresentationWithTheSavedLocalesDate` |
| Refuse a bearer token on the browser transport | `CTC` `BrowserTransportRefusesABearerToken` |
| Prefer a literal catalog route over the fallback | `CTC` `LiteralRoutesOutrankTheFallbacks` |
| Read through an outdated catalog shape version | IT `Persistence/PersistencePostgreSqlTests` `ShapeVersionRowGatesTheCatalogUntilMigrateStampsItAgain`; `CTC` `BrowserTransportAnswersUnavailableForEveryNonAvailableState`; FE `e2e/catalog-states.e2e.ts` "incompatible: a shape-version row naming another version is unavailable on the list and the detail" |
| Leave no bootstrap catalog route | IT `Catalog/BootstrapRetirementTests` `NeitherDocumentNamesABootstrapRouteTagOperationOrExtension`, `RetiredBootstrapPathIsTheAppApiFallback404` |
| Lose a catalog privilege at runtime | `PersistencePostgreSqlTests` `LostCatalogPrivilegeReportsTheCatalogUnavailable`; `CRP` `APrivilegeLostMidServiceInvalidatesReadinessAndReportsUnavailable`; `CTC` `RawPrivilegeDenialDuringAReadIsTheUnavailableAnswer` |
| Read the catalog without writing | `CatalogTransportPostgreSqlTests` `EveryReadOperationOnBothTransportsSendsOnlyReadsAndChangesNoRow`; `RulesSupportRoutePostgreSqlTests` `EveryRulesSupportReadSendsOnlyReadsAndChangesNoRow` |
| Cancel a request that waits for a snapshot build | IT `Catalog/RulesSupport/RulesSupportRouteContractTests` `ACancelledFormatRequestLeavesTheBuildRunningForTheNextRequest`; IT `Catalog/RulesSupport/RulesSupportSnapshotsTests` `ACancelledReadLeavesTheBuildRunning` |
| Read rules support from a misconfigured seed directory | IT `Catalog/RulesSupport/RulesSupportSeedManifestRouteTests` `EveryRouteAnswersTheSeedManifestsReason` (T) |
| Read keyword cards through the published contract | IT `Catalog/PlaytestSupport/CatalogMechanicSupportPostgreSqlTests` `KeywordCardsEqualTheListOperationsFirstConcepts` (T: limits 1, 12, 21, 24) |
| Count a keyword set once per card | `MST` `KeywordCoverageCountsEachCommanderCardOncePerSet` |
| Ask for keyword coverage while rules support is unavailable | `MST` `AnUnavailableSupportManifestAnswersUnavailableWithoutReading` (T), `ARememberedBuildFailureAnswersUnavailableUntilItsBackoffEnds`, `ACatalogThatIsNotAvailableIsAnsweredWithoutReading` (T) (partial: no test reads keyword cards while the manifest is missing or the build failed) |
| Read keyword cards before the catalog is ready | `MST` `ACatalogThatIsNotAvailableIsAnsweredWithoutReading` (T: `absent`, `incompatible`, `not_ready`) |

*"Explicit Persistence Ownership".* `CSP` is IT `Catalog/CatalogShapePostgreSqlTests`.

| Scenario | Tests |
| --- | --- |
| Boot against a clean database | `PersistencePostgreSqlTests` `MigrationCreatesOnlyOwnedObjectsAndIsIdempotent` (includes `mtg_rule_texts`), `CleanMigratedDatabaseReportsNotReady` |
| Create the catalog shape | `CSP` `CleanDatabaseGetsTheV1ShapeAndExtensionsAndIsStamped` |
| Refuse catalog tables the migration role does not own | `CSP` `ACatalogTableTheMigrationRoleDoesNotOwnIsRefusedAsOwnership` |
| Run Operations migrations before the catalog shape step | `CSP` `TheCatalogStepRunsAfterTheOperationsStep` |
| Refuse a partial or mismatched catalog table set | `CSP` `AMismatchedShapeIsRefusedByObjectClassWithoutChanges` (T) |
| Verify a current catalog shape without change | `CSP` `VerifyOfTheCurrentShapeWritesNothing` |
| Refuse catalog access on a shape version mismatch | `PersistencePostgreSqlTests` `ShapeVersionRowGatesTheCatalogUntilMigrateStampsItAgain`; IT `Catalog/Ingestion/CatalogShapeVersionGatePostgreSqlTests` `SeedAndSnapshotImportsAreRefusedWithoutChangingTheSixTables` (T) |
| Grant the web role an excess privilege | `CSP` `AForbiddenWebPrivilegeFailsTheFactCheck` (T); IT `Operations/OperationsSchemaPostgreSqlTests` `EachForbiddenOperationsPrivilegeTripsTheFactCheck` (T); IT `Persistence/PlatformWebRoleGrantTests` `EachForbiddenWebPrivilegeTripsTheFactCheck` (T) |
| Prove the web role's catalog and job privileges | `CSP` `TheWebRoleHasCatalogDmlAndTemporaryButNoDdl`; `OperationsSchemaPostgreSqlTests` `WebRoleHoldsExactlyDmlOnTheJobRecordAndEveryQuartzTable`; IT `Operations/SchedulerRolesPostgreSqlTests` `UnstartedWebSchedulesButNeverExecutesAndOneStartedWorkerRunsEachTriggerOnce` |
| Use only the application database | IT `Persistence/FeatureContextConnectionPostgreSqlTests` `EveryFeatureContextResolvesTheModesConnection` (T); UT `ConnectionSettingTests` `TheServerReadsOnlyThePlatformConnectionSettings`, `ShippedSettingsNameOnlyThePlatformConnection` |
| Run migration steps as the migration role | `FeatureContextConnectionPostgreSqlTests` `EveryFeatureContextResolvesTheModesConnection` (T); UT `DatabaseGuardContractTests` `EveryModeHasAnExplicitGuardPolicy` (T) |

*"Playtesting Feature Owns Sessions And Rules Persistence".* `RSH` is IT `Playtesting/Persistence/RulesShapePostgreSqlTests`, `RTS` is IT `Playtesting/Persistence/RulesTextShapePostgreSqlTests`.

| Scenario | Tests |
| --- | --- |
| Create the rules shape on a clean database | `RSH` `CleanDatabaseGetsTheV1ShapeAndIsStamped`, `TheRulesStepRunsAfterTheDeckAndAnalyticsSteps` |
| Verify an existing rules shape | `RSH` `ASecondRunVerifiesTheShapeAndKeepsEveryRow` |
| Refuse a partial or mismatched ruleset table set | `RSH` `APartialTableSetIsRefusedWithoutChanges` (T), `AMismatchedShapeIsRefusedByObjectClassWithoutChanges` (T) |
| Refuse ruleset tables the migration role does not own | `RSH` `ATableTheMigrationRoleDoesNotOwnIsRefusedAsOwnership` (T) |
| Grant the web role an excess ruleset privilege | `RSH` `AForbiddenPrivilegeFailsTheFactCheck` (T) |
| Reach into another feature | UT `ArchitectureBoundaryTests` `PlaytestingNeverDependsOnAnotherFeaturesInternals` (T), `TheGlossaryReachesTheCatalogOnlyThroughTheMechanicSupportContract` |
| Query a banlist table from Playtesting | UT `ArchitectureBoundaryTests` `PlaytestingOnlyInsertsBanlistRows`, `FeatureContextsShareOnlyTheBanlistTablesBetweenDecksAndPlaytesting`, `BanlistUseProbesAreRejected` |
| Ingest a banlist without the deck or catalog shape | `BIT` `BanlistIngestIsUnavailableWithoutEveryShape` (T) |
| Add the rules text shape to an existing database | `RTS` `AnExistingRulesDatabaseWithRowsGetsTheTable` |
| Refuse a mismatched rules text table | `RTS` `AMismatchedShapeIsRefusedByObjectClassWithoutChanges` (T) |
| Grant the web role an excess rule text privilege | `RTS` `AnExcessPrivilegeFailsTheFactCheck` (T), `TheWebRoleMayOnlyReadAndInsertTextRows` |
| Look for a bearer glossary route | IT `Playtesting/Glossary/GlossaryRouteTableTests` `MapsTwoSessionOnlyGetRoutesAndNothingUnderTheBearerApi`, `ThePublicDocumentHasNoGlossaryOperationOrSchema` |
| Refuse a bearer token on the browser glossary route | `GRT` `RefusesARequestWithoutASessionEvenWithABearerToken` |
| Read the glossary while the rules text shape is unavailable | `GRT` `AnswersUnavailableWithoutReadingRuleTextWhileEitherShapeIsUnavailable` |
| Read the glossary without writing | `GRT` `SendsOnlyReadStatementsAndChangesNoRow` |

*"Mechanic Glossary Browser Operations" (added).* All in `GRT` unless noted.

| Scenario | Tests |
| --- | --- |
| List the glossary with an edition | `ListsEveryMechanicOfTheLatestEditionWithItsSupportAndCoverage` |
| List the glossary before any rules ingest | `AnswersNoRulesetWithAnEmptyListAndTheNotFoundForAnyIdentifier` |
| Search the glossary | `SearchesNamesRuleNumbersAndRuleTextAndFiltersByKindAndEngineStatus` |
| Refuse an overlong glossary query | `RefusesEachInvalidListInputBeforeAnyRulesRead` |
| Read one mechanic | `ReadsOneMechanicWithItsRulesCapabilitiesCoverageAndExampleCards`; IT `Catalog/PlaytestSupport/CatalogMechanicSupportPostgreSqlTests` `KeywordCardsEqualTheListOperationsFirstConcepts` (T) for the total |
| Read a mechanic before the catalog is ready | `ReportsTheCatalogStateInTheBodyWhileTheCatalogIsNotReady` |
| Request an unknown mechanic | `AnswersOneNotFoundForUnknownAndMalformedIdentifiers`, `AnswersNoRulesetWithAnEmptyListAndTheNotFoundForAnyIdentifier` |

*`vue-frontend-application`: "Catalog Browse, Search, And Detail Experience".* `CAT` is FE `src/app/catalog.test.ts`.

| Scenario | Tests |
| --- | --- |
| Render available catalog results | `CAT` "renders results with stable-id links, query state, and pagination"; FE `e2e/catalog-states.e2e.ts` "browse: renders the first page with results and pagination" |
| Filter by an offered type | `CAT` "filters by an offered type and a color together, then clears back to browse results" |
| Open the catalog from a glossary link | `CAT` "shows a chip per URL keyword, keeps them through a result, its print-family links, and back, and clears them"; FE `e2e/catalog-journeys.e2e.ts` "a glossary keyword link shows keyword chips, keeps them through a result, and clears them" |
| Refresh an available catalog detail | FE `e2e/catalog-journeys.e2e.ts` "direct load and refresh of Oracle and print detail URLs"; `CAT` "loads a card, its prints, and its featured print on direct load" |
| Flag legality the catalog has not caught up with | `CAT` "replaces legality with a notice when the catalog data may predate the card’s first release"; `catalog-states.e2e.ts` "legality pending refresh: catalog data older than the first release replaces the table with a notice" |
| Date the legality list | `CAT` "dates the legality list when the catalog data postdates the first release"; `catalog-states.e2e.ts` "dated legality: catalog data after the first release shows the table with its date" |
| Legality with an unknown catalog data date | `CAT` "shows the legality list without a date when the catalog data date is unknown"; `catalog-states.e2e.ts` "undated legality: the fixture records no source time, so the table shows without a date" |
| Navigate print families | `CAT` "opens a variation and a special print from the Oracle detail as the featured print"; `catalog-journeys.e2e.ts` "a variation and a special print open from the Oracle detail as the featured print" |
| Render a clean-database state | `CAT` "explains the not_ready catalog state with the bootstrap command"; `catalog-states.e2e.ts` "not_ready: a migrated catalog with no import names the bootstrap command" |
| Render a catalog that needs migration | `CAT` "explains the %s catalog state (reason %s) with the migrate action" (T); `catalog-states.e2e.ts` "absent: a missing catalog shape row names migrate on the list and the detail" |
| Recover from a request failure | `CAT` "replaces an unexpected error with results after a keyboard-operable retry"; `catalog-states.e2e.ts` "retryable error: keyboard retry replaces the error with results" |

*"Bounded Frontend Payload And Browser Storage".*

| Scenario | Tests |
| --- | --- |
| Check release bundle budgets | FE `scripts/check-bundle-budgets.mjs` (`glossary` at 40,960 bytes), run by the frontend lane's budget check: a validation script, not a test |
| Inspect browser storage | FE `e2e/support/fixtures.ts` `storageGuard`, after every release e2e test; `CAT` "stores nothing in Web Storage, cookies, or the URL fragment across catalog flows" |

*"Mechanic Glossary Experience" (added).* `GLT` is FE `src/app/glossary.test.ts`, `GLE` is FE `e2e/glossary.e2e.ts`.

| Scenario | Tests |
| --- | --- |
| Open the glossary from the header | `GLT` "shows a Glossary link after Rules Support and opens the list"; `GLE` "the header link opens the glossary, which lists the edition with kind, rule, engine status, and coverage" |
| Search and share | `GLE` "search, kind, and status live in the URL, survive a refresh, and open the same in a new tab"; `GLT` "restores the search, kind, and status from a shared URL" |
| Study a mechanic | `GLE` "the detail shows the synthetic rules in order with a labelled example, engine support, coverage, and example cards"; `GLT` "lists the rules in order, keeps continuation lines, and labels each example once without its prefix" |
| Browse the catalog by mechanic | `GLT` "links each example card to its catalog detail, and the browse link to the keyword-filtered catalog"; `GLE` "Browse all N cards opens the catalog with the keyword chip and the same total"; the two-chip test in `catalog-journeys.e2e.ts` above |
| Glossary before any rules ingest | `GLE` "both routes keep their heading, show no results or rule text, and explain how the owner loads the rules"; `GLT` "replaces the results with the ${state} message and keeps the heading and controls" (T), "shows the ${state} message for a 404 that carries it" (T) |
| Use the glossary with a keyboard at phone width | FE `e2e/glossary-accessibility.e2e.ts` "a keyboard-only user searches, changes the kind, opens a mechanic, and follows an example card" (T: three schemes at both viewports) |
| Render markup-like rule text | `GLT` "renders markup-like rule text, examples, and names literally and adds no element" |

No scenario is without a test. Four are covered only in part, as marked: the alias union count, the split diagnostics scenario, the keyword cards read while support is unavailable, and the bundle budget, which a script enforces. Slice F added `KeepsEngineStatusFromCapabilityPresenceWhileCoverageIsUnavailable` for coverage-unavailable engine status; `GlossaryRoutePostgreSqlTests` then ran 14 of 14 passing. "No local edition is supplied" is covered by an explicit test whose default-run skip is the scenario. Task 8.5's review decides whether any partial one needs a test before archive.

**Validate (task 8.4).** After `main` was merged at `2483198a`, `pnpm validate` passed in 9 min 41 s across all lanes. GameRules ran 1,716 tests (1,710 passed), integration ran 4,982 (4,976 passed), server ran 444 (all passed), and the frontend ran 1,407 unit tests and the e2e suite, with 0 failures. `pnpm check:naming` and `pnpm check:write-set` pass.

**Review (task 8.5).** An independent reviewer read all six slices against the specs, every decision and every slice's evidence. It checked each documentation claim against the code, matched the drift and anchor figures to slice A, read eight scenario-map tests in full and confirmed every named test exists, grepped the branch for rules text, compared the representations with the generated schema and the frontend adapter, checked the spec deltas against the main specs for archive, and checked every changed path against the write set. It found no material findings.
- **Minor (fixed).**
  - The numbered-senses scenario was marked partial, but the fixture has exactly `1.` and `2.` and the parser test checks both. It now counts as covered.
  - No test asserted engine status while coverage is unavailable. `KeepsEngineStatusFromCapabilityPresenceWhileCoverageIsUnavailable` now does, on the list and the detail.
  - The keyword browse figure now says slice C's run was interrupted and the warm glossary detail is the multi-keyword figure.
  - The glossary browser-test row in `docs/development/development.md` now follows the other rows' commands.
- **Accepted as is.** The four partial scenarios listed above; each THEN clause is asserted somewhere or holds by construction.
- **Rereview.** None was needed, since no material finding was raised. The fixes add one test and correct the evidence and one documentation row, and the validate above ran after them.
