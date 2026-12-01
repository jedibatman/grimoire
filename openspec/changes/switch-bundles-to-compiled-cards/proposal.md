## Why

Entry 3, `compile-cards-from-oracle-text`, built the Oracle-text compiler in shadow mode. It records a tier for every Commander-legal card in a committed support manifest, but grants nothing: bundles still come from 113 exact-name entries, four pattern providers, and the basic-land derivation. Support therefore still means "a provider recognized this exact card", not "the parser read it and the engine played it", which is the model decision record 0005 set.

This change is roadmap entry 4a (`openspec/changes/archive/2026-11-27-analyze-rules-engine-architecture/analysis/target-architecture.md`, area 10, Entry Notes 4a, Effects Table row 4a). It switches bundles to compiled cards once the compiler reproduces every card supported today with no difference, retires the providers, makes the capability bundle version a digest of what the bundle grants, replaces the fixed copies of `initial-capabilities-v1`, and gives the 48 walk-fixture cards a Verified scenario. It also carries roadmap checkpoint 2, which entry 4 did not run, and places two new roadmap entries the owner asked for on 2026-12-01: `report-engine-coverage` and `add-mechanic-glossary`.

**Status: drafted 2026-12-01; plan review closed with no further material feedback (design Plan Review Evidence); approved by the owner on 2026-12-01 (task 1.4); apply in progress.**

## What Changes

- **Checkpoint 2 first.** Task group 2 runs the roadmap's re-plan procedure (area 15) and writes the design's Re-Plan Checkpoint section, which also places `report-engine-coverage` and `add-mechanic-glossary` after this change and before entry 4b.
- **Grammar for every provider family.** New productions, slots, and characteristic rules reproduce the records of all 15 providers byte for byte: mana abilities, activated abilities, enter triggers, the enters-tapped land families, static abilities, cost reduction, cycling, and the spell families. The parser version becomes `oracle-parser-2`.
- **Entry 3's named gaps closed.** Card-shape rules for spells and lands, so a card no shape rule claims is blocked; a `normal` card with more than one face is Failed; record assembly covers every record kind; combat keywords on a noncreature card are not lowerable; a face with no text compiles as empty instead of borrowing the card's text; self references accept "this" plus any of the card's own types and subtypes (so "this Aura", "this Vehicle", "this Spacecraft", "this land"); keywords outside the keyword table, such as Skulk, Extort, Partner, and Prowess, are recognized instead of unmapped; and a production declares a keyword action it consumes, such as Scry on Temples and Campuses, so the keyword-facts check counts it. Each gap gets goldens and engine template cases.
- **Stronger generated scenarios.** Every generated scenario also asserts the card's interaction signatures and caused events, as the roadmap's Covered definition requires. The harness gains probes for activated abilities, targets, a spell to counter, X costs, land-count conditions, and turn advance.
- **Verified tier.** A third tier, `verified`, for a card that is Covered and whose hand-written scenario passes and whose pins (text, tree, and records digests) match. All 48 walk-fixture cards are Verified.
- **Support manifest v2.** Format `rules-support-manifest-v2`: a `source` header, three tiers, a card-level records digest, and no `comparison` field once providers are gone. A second manifest for the walk fixture cards, `tests/Fixtures/playtest/walks/rules_support_manifest.jsonl`.
- **Bundles from compiled cards.** A new public library entry builds a bundle from card facts and a parsed support manifest. A card is supported only when its row is `covered` or `verified` and the live compile agrees with the row on text, tree, outcome, and records (never on legalities). The `Catalog` feature reads the manifest once at startup from the seed directory behind a new `ICatalogSupportManifest` contract, so `Catalog` becomes a library consumer limited to a read surface (the manifest model, card facts and faces, the per-card decision `CapabilityBundle.Decide`, the reason sets, and read-only the types their signatures expose); `Decks` publishes `ICardCapabilitySupport`, which builds every bundle and returns per-card decisions with tiers for batched callers.
- **Version as a digest.** The capability bundle version becomes `capabilities-` plus a 64-hex digest of the bundle's cards, unsupported identities, and tiers. Every fixed copy of `initial-capabilities-v1` is replaced, and the diagnostics allow-list becomes a form check.
- **Providers retired.** `Capabilities/Providers/**` is deleted; its record helpers move to the capability layer. `capability_provider_conflict` and `capability_provider_identity_mismatch` are retired; `capability_not_covered`, `capability_not_assessed`, `support_manifest_stale`, and `support_manifest_unavailable` are added.
- **Test callers moved.** About 60 test call sites that built bundles through the providers move to one compiling test helper, and the walk cards' provider-built records are captured before the providers go.
- **Walks regenerated.** The 24 walk pins change once because the version string changes; records, actions, and reason sets stay the same.
- **Tracking refreshed.** Checkpoint 2 corrects the capability taxonomy (widened definitions, new present `cap.static-artifact-untap` and `cap.land-play`, a new absent `cap.legend-rule`), and the switch regenerates the coverage report, extracts, pins, and outputs under `scripts/rules-coverage/data/` in the same commit.
- **Diagnostics.** Two Catalog events, `1500` (manifest loaded) and `1501` (manifest unavailable), in a new sub-block.

The engine version (`rules-engine-3`), the AI policy, the public HTTP API, OpenAPI, the database, and Compose are unchanged. The CI workflow changes only if `SupportManifestTests` needs its own job.

## Capabilities

### New Capabilities

<!-- None. Compiled grants and the Verified tier are behavior of the existing rules capability. -->

### Modified Capabilities

- `mtg-rules-capabilities`: renames "Validated Composable Capability Providers" to "Validated Compiled Capability Grants" and "Verified Typed Primitives And Authored Provider Coverage" to "Verified Typed Primitives And Covered Grammar Templates", and rewrites both. Modifies "Explicit Partial Conformance And Unsupported Behavior", "Regeneratable Deterministic Capability Coverage Inventory", "Behavioral Test Specification", "Target Replay And Kernel Contract Versioning", "Target Capability Layer Behavior", "Oracle Text Compilation To Closed Capabilities", and "Card Support Tiers From Parser And Engine Coverage".
- `commander-playtesting`: modifies "Playtest Readiness Inputs And Snapshot Adapter" (the bundle comes from compiled cards and the manifest, with a digest version).
- `modern-dotnet-platform`: modifies "Pure Game Rules Library" (`Catalog` may reference the library's read surface: the support manifest model without `Assess`, the card facts and face records, `CapabilityBundle.Decide`, the published reason sets, and read-only the public types their signatures expose), "Decks Feature Owns Deck Persistence" (consumes the Catalog support manifest contract; publishes the card capability support contract), and "Playtesting Feature Owns Sessions And Rules Persistence" (consumes the card capability support contract).
- `delivery-and-operability`: modifies "Structured Redacted Local Diagnostics" (the support manifest load and unavailability events, 1500 and 1501).

## Impact

- **Rules library:** `src/backend/Grimoire.GameRules/Compilation/**` (grammar, harness-facing lowering, manifest model, public compile-and-grant surface), `Capabilities/**` (bundle entry, version digest, reasons, helpers moved out of `Providers/`, which is deleted), and `tests/Grimoire.GameRules.Tests/PublicSurface.txt`.
- **Rules tests:** `tests/Grimoire.GameRules.Tests/Compilation/**` (goldens, engine template cases, harness, Verified registry, manifest builder), `Capabilities/**` (provider tests converted, profile tests moved to the compile path), `CodeSets/CodeSetCatalog.cs`, and `Engine/Foundation/FoundationRecordTests.cs`.
- **Data:** `src/catalog-seed/mtg/rules_support_manifest.jsonl` (v2) and the new `tests/Fixtures/playtest/walks/rules_support_manifest.jsonl`; `tests/Fixtures/playtest/walks/walks.json` pins.
- **Server:** `Features/Catalog` (the support manifest contract, loader, and startup warm-up), `Features/Decks` (the card capability support contract and the validator's version), `Features/Playtesting` (adapter, coverage reports, table versions), `Infrastructure/Diagnostics` (`DiagnosticEvents.Playtesting.cs`, `DiagnosticEvents.Operations.cs`, and the new `DiagnosticEvents.CatalogSupport.cs`), and their tests.
- **Frontend:** `src/frontend/src/features/playtest/testing/fixtures.ts` only.
- **Tracking:** `scripts/rules-coverage/data/**` (taxonomy corrections at checkpoint 2, regenerated outputs at the switch).
- **Docs:** `docs/architecture.md`, `docs/development/development.md`, `docs/operations/operations.md`, and `scripts/rules-coverage/README.md`.
- **CI:** `.github/workflows/ci.yml`, only if `SupportManifestTests` passes 120 seconds and needs its own job.
- **Other changes:** `report-engine-coverage` and `add-mechanic-glossary` follow this change and reconcile with what it publishes (design Decision 13). Neither is edited here.
- **Effort:** roadmap estimate 8 (structural); design Risks expects 13 to 21.
