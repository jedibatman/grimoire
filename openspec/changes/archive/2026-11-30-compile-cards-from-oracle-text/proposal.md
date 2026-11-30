## Why

Decision record 0005 sets the direction for card support: cards are compiled from their Oracle text by our own versioned grammar into the closed records the engine already executes, so each trait is implemented once, as a handler plus the grammar that recognizes its wording. A card counts as supported only when its parse is complete and round-trips, every template it uses has parser and engine tests, and its own generated engine scenario passes. The owner accepted that model and its residual risk.

Today support comes from 113 exact-name entries and four pattern providers. Nothing reads Oracle text into a tree, nothing traces a span of text to an effect, and nothing ties support to test coverage. This change is roadmap entry 3 of milestone M0 (`openspec/changes/archive/2026-11-27-analyze-rules-engine-architecture/analysis/target-architecture.md`, area 10 and Entry Notes 3). It builds the compiler and its evidence in **shadow mode**: the parser runs over the whole committed catalog seed, tiers and a support manifest are reported, and nothing about support, bundles, or games changes. Entry 4a, `switch-bundles-to-compiled-cards`, later switches bundles once the parser reproduces every provider with no difference.

**Status: drafted 2026-11-27 on branch `claude/xenodochial-roentgen-cca9d5`; plan review closed 2026-11-30 after four rounds, recorded in the design. The owner approved the plan on 2026-11-30 (task 1.4).**

## What Changes

- Add an internal Oracle-text compiler to the rules library (`src/backend/Grimoire.GameRules/Compilation/`). Per Oracle face it normalizes the text (self references, reminder text, whitespace, symbols), parses it with ordered, declared productions into a typed ability tree whose nodes keep their spans, lowers the tree and the card's characteristics to today's closed capability records through today's schema validation, and renders the tree back to prove a round trip. Each card gets one closed outcome: Complete, Partial, or Failed, with closed reason codes.
- Ship a **starter grammar** that covers the four pattern provider families and the basic-land derivation: combat keywords, simple Auras, "when this enters, draw" triggers, textless permanents, and basic lands. It also recognizes common keywords the engine lacks, as "recognized, not lowerable" nodes that name the capability they wait for. The 113 exact-name cards are left to entry 4a.
- Add the support evidence: parser goldens and rule-indexed engine template cases for every production, and one generated smoke scenario per Complete card, built from its lowered records and played through the engine's published legal actions.
- Add two support tiers, `not_supported` and `covered`, computed from that evidence and recorded, never granted.
- Commit a support manifest, `src/catalog-seed/mtg/rules_support_manifest.jsonl`: one row per face of every Commander-legal Oracle card in the committed seed. Each row holds the face's text digest, the card's input digest, its outcome, reasons, tree digest, tier, and how its compiled record compares with the provider-built one. A test regenerates it from committed files alone and fails, with separate messages, on a seed mismatch, a version mismatch, or stale content.
- Carry roadmap checkpoint 1 as task group 2, right after task 1.2 confirms entries 1 and 2 have archived, recorded in this design's Re-Plan Checkpoint section.

Nothing else changes. Bundles still come from the basic-land derivation and the providers. The engine version, the capability bundle version `initial-capabilities-v1`, the 24 seeded walks, the AI policy, fingerprints, the public surface, the server, the frontend, and the stack are unchanged.

## Capabilities

### New Capabilities

<!-- None. Oracle-text compilation and support tiers are behavior of the existing rules capability. -->

### Modified Capabilities

- `mtg-rules-capabilities`: adds "Oracle Text Compilation To Closed Capabilities" and "Card Support Tiers From Parser And Engine Coverage" (shadow mode). Modifies "Regeneratable Deterministic Capability Coverage Inventory" (the committed compilation inventory) and "Behavioral Test Specification" (goldens, engine template cases, generated scenarios, and the per-production sample review).

## Impact

- **Rules library:** new internal files under `src/backend/Grimoire.GameRules/Compilation/` only, including the reason sets and the tier evaluation, so every reason code is emitted in the library. No existing library file changes, no public type is added, and `tests/Grimoire.GameRules.Tests/PublicSurface.txt` is unchanged. The compiler obeys the library's purity and culture rules.
- **Tests:** new files under `tests/Grimoire.GameRules.Tests/Compilation/` (seed reader, goldens, engine template cases, scenario harness, manifest checks). Two existing test files gain entries: `tests/Grimoire.GameRules.Tests/CodeSets/CodeSetCatalog.cs` lists the two new reason sets, with `KnownUnproduced` entries while members are staged, and `tests/Grimoire.GameRules.Tests/Engine/Foundation/FoundationRecordTests.cs` adds them to its hand-written set list. `tests/Grimoire.GameRules.Tests/Architecture/PurityRules.cs` changes only if the compiler needs a framework type the allowlist lacks. One new server test, `tests/Grimoire.Server.IntegrationTests/Catalog/CatalogCardFactsAgreementTests.cs` (no database; that project sees the server's internals), and one shared fixture under `tests/Fixtures/catalog/card-facts-agreement/` keep the seed reader's facts equal to the server's.
- **Stack script tests:** `scripts/stack/stack.test.mjs` pins the seed directory's file list, which gains the manifest.
- **Data:** one new committed file, `src/catalog-seed/mtg/rules_support_manifest.jsonl` (about 34,000 rows). The seed's own four files are untouched. The image carries the manifest because it copies the seed directory, but nothing reads it yet.
- **Documentation:** the rules-library paragraph and the `src/catalog-seed/mtg` line of `docs/architecture.md`; `docs/development/development.md` (manifest and goldens regeneration, and a manifest step in Regenerating The Seed Bundle).
- **Server, frontend, OpenAPI, database, Compose, CI workflow:** unchanged. CI's existing `dotnet test` step runs the new checks.
- **Other changes:** none is edited. `surface-card-interactions` (entry 4) shares `CodeSetCatalog.cs`, `FoundationRecordTests.cs`, and the rules-library paragraph of `docs/architecture.md`; the design records the rebase. The tracking data of `promote-rules-coverage-tracking` (entry 1) changes only if the checkpoint folds in a mapping correction, under that change's tracking requirement.
- **Effort:** estimated 13 points outside D2 (roadmap entry 3).
