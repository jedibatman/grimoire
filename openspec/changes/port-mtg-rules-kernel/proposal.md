## TL;DR

Port Grimoire's deterministic MTG rules kernel to a pure C# library, `Grimoire.GameRules`, written as native .NET: typed immutable records, a hand-written canonical JSON hash, and a seeded SHA-256 shuffle. The current kernel's own tests, ported as behavior-named xunit tests, plus new determinism and redaction properties, are the specification. Nothing is reproduced byte for byte. Behavior that looks wrong is fixed and logged in the design's Behavior Changes table. The Repository Owner set this direction on 2026-11-23, replacing the earlier golden-parity plan.

## Why

The current Phoenix app owns the rules kernel: about 13,900 lines of pure code with a 7,017-line game module at its center. The target has no kernel, so neither Commander construction warnings (`migrate-decks-and-import`, 5.5) nor the playtester (`migrate-commander-playtesting`, 5.7) can move. Umbrella task 5.6 ports it.

The first plan reproduced the old kernel's Erlang term hashes and shuffle order exactly, through a golden export, a term encoder, and stored-hash emulation. Nothing persisted depends on those hashes or that shuffle order: playtest sessions live in memory and are lost on restart. The Repository Owner therefore redirected the port on 2026-11-23. The old app is a behavior reference, not an oracle, and the new library must be pure and canonical, with no notion of the technology it replaces.

## What Changes

- Add `src/backend/Grimoire.GameRules`, a pure class library with only shared-framework references, and `tests/Grimoire.GameRules.Tests`. Only the `Decks` and `Playtesting` features may reference the library; a reference-boundary test in `tests/Grimoire.Server.Tests` enforces it. `Grimoire.Server` does not reference it in this change.
- Model all game state as typed immutable records. Keyed collections are sorted with ordinal string comparison. A small closed value union, `RulesValue` (text, integer, boolean, null, list, and string-keyed map), carries only event details, caller action arguments, and the values callers hash.
- Hash with `canonical-json-sha256-v1`: SHA-256 over a hand-written canonical UTF-8 JSON form, with a domain tag on every hash. The state hash is a pure function of the current state, memoized per immutable value, with events folded into a running chain.
- Shuffle with `sha256-rank-v1`: each card's rank is a SHA-256 over the seed, a scope (`setup`, `mulligan:<n>`, or `search:<stack item>`), the player, and the card.
- Port the facade and dispatcher, the trusted and untrusted paths with their four boundary checks, stable legal-action order with input metadata, setup and mulligans, turns and priority, the stack, mana, lands, costs, casting and commander tax, activation, resolution and targets, attachments and modifiers, triggers, state-based actions, combat, viewer projections, replay, the scenario summary, the capability layer with its 14 providers, and the pure ruleset structure parser.
- Specify behavior with tests:
  - the about 252 in-scope tests of the current kernel, ported as idiomatic xunit tests named after behavior, with the source-to-test mapping kept only in a design evidence table;
  - determinism properties over 32 seeds driven by a seeded walker;
  - redaction properties;
  - closed code-set tests;
  - a few pinned format vectors.
- Enforce purity with salvaged and strengthened architecture tests, including a vocabulary scan that keeps the names of the replaced technology out of library and test sources.
- Meet three on-demand performance budgets: game creation, one decision step, and a 1,000-action replay.

## Capabilities

### New Capabilities

<!-- None. Every enduring outcome lands in `mtg-rules-capabilities`, which the umbrella assigns to this child, plus `modern-dotnet-platform` below. -->

### Modified Capabilities

- `mtg-rules-capabilities`: adds target requirements for the canonical state hash and seeded shuffle, the behavioral test specification, replay and contract versioning, viewer redaction proof, the closed unsupported-outcome catalog, capability-layer behavior, and the kernel performance budget. The baseline requirements are unchanged; they already call hashes opaque engine-contract identifiers.
- `modern-dotnet-platform`: adds the pure game-rules library requirement: no package or project references, allowlisted framework types, culture analyzers as errors, no ambient clock, randomness, I/O, or mutable static state, no hash-ordered collections, ordinal string ordering only, a pinned public surface, a vocabulary rule, and which features may reference the library.

## Impact

- **Backend:** a new `src/backend/Grimoire.GameRules` project, added to `src/backend/Grimoire.slnx`. No file under `src/backend/Grimoire.Server/**` changes.
- **Tests:** a new `tests/Grimoire.GameRules.Tests` project (xunit.v3, already pinned centrally), and one new reference-boundary test file with its probes and a test-only library reference in `tests/Grimoire.Server.Tests`. No fixture corpus.
- **Dependencies:** none. `System.Collections.Immutable` and `System.Security.Cryptography` ship in the shared framework.
- **Data:** no persistence and no schema. The library never touches a database, and no step reads or writes the preserved database.
- **Documentation:** `docs/architecture.md` (the library, its boundary, and its consumers) and the backend development guide under `docs/development/` (the performance command).
- **Downstream:** `migrate-decks-and-import` consumes the capability layer and derives its card-facts contract from `CatalogCardFacts`, frozen in the task 2.3 commit. `migrate-commander-playtesting` consumes the whole library. Both are re-planned separately under the same simplification; design Decision 1 describes what the library offers them and which commits they wait for.
- **Unchanged:** the Phoenix code, `Grimoire.Server`, the Dockerfiles, Compose, CI workflow files, and the frontend.
