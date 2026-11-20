## Why

Phoenix owns Grimoire's deterministic MTG rules kernel: about 13,900 lines of pure Elixir under `src/lib/grimoire/mtg/rules.ex` and `src/lib/grimoire/mtg/rules/**`, with a 7,017-line `Game` module at its center. The target has no kernel, so neither Commander construction warnings (`migrate-decks-and-import`, 5.5) nor the playtester (`migrate-commander-playtesting`, 5.7) can move. Umbrella task 5.6 ports the kernel as a pure C# library and must prove golden deterministic semantics, replay, version and hash behavior, viewer redaction, capability coverage, explicit unsupported behavior, and performance.

The kernel's hashes are SHA-256 digests of Erlang External Term Format (ETF) bytes, and its library shuffles sort cards by those digests. Identical games therefore need byte-identical term encoding in .NET, not just equivalent logic. Translation confidence is not enough here (umbrella risk "Rules compile but differ"); the proof is Phoenix-exported goldens replayed in .NET with identical hashes.

## What Changes

- Add `src/backend/Grimoire.GameRules`, a pure class library with only base-class-library dependencies, and `tests/Grimoire.GameRules.Tests`, as umbrella Decision 3 and decision record 0004 already allow. `Grimoire.Server` does not reference it in this change; only `tests/Grimoire.Server.Tests` gains a test-only reference for the reference-boundary test.
- Port the kernel:
  - a canonical term model, an ETF encoder for the subset the kernel produces, and the kernel's three canonicalizers (snapshot bundle, game state, event) under one permanent, versioned hash contract, `etf-sha256-v1`, which admits a raw map only when its key order cannot depend on the Erlang VM's atom load order;
  - the immutable game state, setup and mulligans, the deterministic shuffle, priority and turns, the stack, lands and mana, costs and casting, commander tax, abilities, effects and targets, attachments and modifiers, state-based actions, combat, viewer projections, and the legal-action boundary;
  - snapshot bundles, replay, and the scenario summary;
  - the capability layer: the normalized card snapshot and its pure normalizer, the closed capability schema, 14 provider families, initial capabilities, the capability bundle, the classifier, and the coverage grouping;
  - the pure ruleset structure parser.
- Add a read-only golden export under `scripts/target/rules-goldens/`, run with `mix run --no-start`. Pure traces need no database. Capability goldens read the disposable seeded parity database that `migrate-catalog-read-api` already uses. The checked-in goldens live in `tests/Fixtures/rules/`. The export fails on a hashed term that breaks the raw-map rule, and must produce identical goldens under two different atom load orders.
- Prove parity: byte-identical encoding vectors, snapshot digests, initial zones, legal-action order and metadata, events and event hashes, state hashes, viewer projections, error codes, replay outcomes, and capability records, plus a traceability map from every in-scope Phoenix test to a golden.
- Prove purity, redaction, the explicit unsupported catalog, and performance budgets (design Decisions 9 to 12).
- Name the only sanctioned differences, which no golden can observe: a required explicit `builtAt` instead of a clock default, lazy computation of Phoenix's stored state hash (whose value, including its lag after non-emitting edits, is reproduced exactly), a failing-action index added to replay errors, and typed errors in place of Elixir exceptions for malformed trusted input.

## Capabilities

### New Capabilities

<!-- None. Every enduring outcome lands in `mtg-rules-capabilities`, which the umbrella assigns to this child, plus `modern-dotnet-platform` below. -->

### Modified Capabilities

- `mtg-rules-capabilities`: defines the cross-language canonical term hash contract in place of "opaque, no wire serialization", and adds target requirements for golden parity, replay and contract versioning, viewer redaction proof, the closed unsupported-outcome catalog, capability-layer parity, and the kernel performance budget. The baseline requirements stay stack-neutral; Phoenix already conforms to the hash contract.
- `modern-dotnet-platform`: adds the pure game-rules library requirement (no package or project references, allowlisted framework namespaces, culture analyzers as errors, no ambient clock, randomness, I/O, or mutable static state, no hash-ordered collections or non-UTF-8 string ordering, a pinned public surface, and which features may reference it). The umbrella row for this child gains this capability in the planning commit.

## Impact

- **Backend:** a new `src/backend/Grimoire.GameRules` project, added to `src/backend/Grimoire.slnx`. No file under `src/backend/Grimoire.Server/**` changes.
- **Tests:** a new `tests/Grimoire.GameRules.Tests` project (xunit.v3, already pinned centrally), goldens under `tests/Fixtures/rules/` (capped at 15 MB), and one new reference-boundary test file with its probes and a test-only library reference in `tests/Grimoire.Server.Tests`.
- **Dependencies:** none. `System.Collections.Immutable` and `System.Security.Cryptography` ship in the shared framework.
- **Scripts:** `scripts/target/rules-goldens/` (the export script, scenario modules, and a README).
- **Data:** no persistence and no schema. The kernel never touches a database. The capability export reads only the disposable parity database, never the preserved database.
- **Documentation:** `docs/architecture.md` and `docs/development/target-development.md` (the library, the golden export, and the regeneration rule).
- **Downstream:** `migrate-decks-and-import` consumes the capability layer for Commander construction warnings and derives its card-facts contract from the `CatalogCardFacts` record frozen in Slice 2. `migrate-commander-playtesting` consumes the whole library and, by the Repository Owner's decision of 2026-11-20, owns the ruleset and banlist tables' writers and operator commands, including a rules-ingest command on this change's pure parser; `migrate-decks-and-import` keeps the banlist read side. The handoffs are in design Decision 1.
- **Unchanged:** the Phoenix code, `Grimoire.Server`, the Dockerfiles, Compose, CI workflow files, and the frontend.
