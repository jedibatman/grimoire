## TL;DR

- **What:** a pure C# rules library, `src/backend/Grimoire.GameRules`, with only shared-framework references. Only `Decks` and `Playtesting` may reference it.
- **How it is native:**
  - typed immutable records for all state, with keyed collections sorted by `StringComparer.Ordinal`;
  - a closed `RulesValue` union (with nested maps) only for event details, error details, caller action arguments, and caller-hashed values;
  - hashes under `canonical-json-sha256-v1`, a hand-written canonical JSON writer with domain-tagged SHA-256;
  - a state hash that is a pure function of the current state;
  - a seeded rank shuffle, `sha256-rank-v1`.
- **What specifies behavior:** the old kernel's tests (252 in scope, counted 2026-11-23), ported as behavior-named xunit tests, plus determinism and redaction properties over 32 seeded walks, closed code-set tests, and a few pinned format vectors. No golden corpus, no export script, no byte-exact reproduction.
- **What changes deliberately:** fixes and format changes are logged in the Behavior Changes table (Decision 15). No per-fix sign-off is needed; the owner may read the log at slice reviews.
- **How it lands:**
  - Slice 2: the orchestrator lays the foundation serially.
  - Slice 3: lanes C (capabilities) and T (turn structure).
  - Slice 4: lanes M (mana and casting) and R (resolution and combat).
  - Slice 5: proof lanes.
  - Slice 6: docs and the gate.
  - Slice 7: archive with normal sync.
- **Downstream:** 5.5 gets `CatalogCardFacts` at the task 2.3 commit and the capability layer at the task 3.4 commit. 5.7 gets the frozen surface at the task 2.5 commit and every legal-action family at the task 4.3 commit (Decision 1).

## Context

`port-mtg-rules-kernel` is umbrella child 5.6 (`openspec/changes/modernize-grimoire-platform/`: Decision 2, Decision 3, Decision 7's "Pure rules kernel" row, Gate 3's "Port rules independently", and task 5.6). Its prerequisites, the baseline and bootstrap children, are archived. `migrate-decks-and-import` (5.5) and `migrate-commander-playtesting` (5.7) consume it.

**Owner redirect (Repository Owner, 2026-11-23).** The Slice 1 plan, approved on 2026-11-20, reproduced the old kernel byte for byte: an Erlang term encoder, stored-hash lag emulation, and a golden export with load-order reruns. The owner replaced that with three rules:

- The old app is a behavior reference, not an oracle. Its tests plus new .NET tests are the specification. Behavior that looks wrong is fixed and logged (Decision 15).
- The library is pure and canonical, with no notion of earlier implementations or technologies. Its code, names, comments, and tests never mention them (Decision 11's vocabulary scan). These change documents name the old source files only in mapping and evidence tables.
- Nothing persisted depends on the old hash format or shuffle order, so neither is reproduced.

**The source being ported** (frozen reference, read only; a mapping table):

| Area | Source files under `src/lib/grimoire/mtg/` | Lines |
| --- | --- | --- |
| Facade | `rules.ex` (legal-action composition at 76–100, replay at 335–342, the untrusted boundary at 461–529) | 591 |
| Game | `rules/game.ex` (state, setup, priority, stack, mana, casting, resolution, attachments, state-based actions, combat, views, hashing) | 7,017 |
| Capability schema and bundle | `rules/capability_schema.ex`, `capability_classifier.ex`, `capability_bundle.ex`, `initial_capabilities.ex`, `capability_registry.ex`, `capability_requirement.ex`, `card_capability.ex`, `capability_provider.ex` | 1,767 |
| Providers | 14 families under `rules/capabilities/` | 3,350 |
| Values | `rules/` `mana_pool`, `cost`, `cost_request`, `activation_cost_request`, `target`, `target_requirement`, `action_input`, `action`, `event`, `player`, `object`, `stack_item`, `format`, `replay`, `snapshot_bundle`, `catalog_card_snapshot`, `deck_commander`, `ruleset_manifest`, `scenario` | 1,138 |
| Outside the kernel, ported pure parts only | `ruleset_parser.ex` (98); `card_snapshot_adapter.ex` (220, row in, snapshot out); the grouping in `src/lib/grimoire/decks/playtest_coverage.ex` and `src/lib/mix/tasks/grimoire.playtest.coverage.ex` | — |

**In-scope tests** (counted 2026-11-23 under `src/test/grimoire/`): `mtg/rules_test.exs` 166, `mtg/capability_bundle_test.exs` 64, `mtg/capability_coverage_test.exs` 6, `mtg/card_snapshot_adapter_test.exs` 5, `mtg/contracts_test.exs` 3, `mtg/scenario_test.exs` 3, and `mtg/rulesets_test.exs` 4 (parser assertions only; persistence assertions go to 5.7). That is 251, plus the grouping assertion of the `decks_playtest_test.exs` test at line 242, for 252. Decision 12 allocates them.

**Consumers.** Commander validation in 5.5 builds snapshots and capability bundles. The playtester in 5.7 builds bundles and fingerprints, ranks AI tie-breaks, and drives the facade. Both are being re-planned under the same simplification; this change describes only what they receive.

**The target today.** `src/backend/Grimoire.slnx` holds `Grimoire.Server`, two test projects (`Grimoire.Server.Tests` with xunit.v3 and ArchUnitNET, and `Grimoire.Server.IntegrationTests`), and `Grimoire.Server.OperationsSpikeHost`. Each test project imports `src/backend/Directory.Build.props` and has its own `Directory.Packages.props` that imports the backend one; `global.json` selects Microsoft.Testing.Platform. `Directory.Build.props` sets `net11.0`, warnings as errors, analyzers at `latest-recommended`, and `Deterministic`. Nothing references a rules library yet.

**Salvage.** An earlier Slice 2 attempt left uncommitted work in the worktree `.claude/worktrees/agent-abc90deee22c25dec` (based on `1d20d40`). Task 2.1 salvages its project skeleton and architecture tests (Decision 11) and discards its term model.

## Goals / Non-Goals

**Goals:**

- A pure, native C# kernel whose behavior is specified by behavior-named tests, determinism properties, and redaction properties.
- One canonical hash format and one seeded shuffle, both versioned and published.
- Proven viewer redaction, closed failure sets, purity, and three performance budgets.
- A stable public surface that 5.5 and 5.7 can build on without reaching into internals.

**Non-Goals:**

- **Byte-exact reproduction** of the old hashes, shuffle order, event payload encoding, or error payload shapes.
- **Playtest sessions, AI, readiness, adapter fingerprints, coverage commands, and transports:** 5.7 owns them.
- **Commander construction validation and the banlist read side:** 5.5 owns them.
- **Ruleset and banlist writers, tables, and operator commands:** 5.7 owns them, by the owner decision in Decision 1.
- **Database access:** no persistence, no schema, no migration step.
- **New card support:** the port covers what the old kernel's tests cover; new providers need their own change.
- **A `Grimoire.Server` reference, Dockerfile, Compose, or CI workflow edits:** 5.5 or 5.7 adds the first server reference.

## Decisions

### 1. Capabilities, handoffs, and scope

This child modifies `mtg-rules-capabilities`, as the umbrella assigns, by adding target requirements, and adds one `modern-dotnet-platform` requirement for the library. No baseline requirement is modified: the baseline already calls hashes "opaque engine-contract identifiers" with no cross-language wire format, which is exactly the new design.

Routing of the baseline requirements (unchanged from the approved plan):

| Baseline requirement | Owner after this change |
| --- | --- |
| Pure Snapshot-Bound Deterministic Kernel Contracts; Safe Current-Legal-Action Application; Explicit Partial Conformance; Validated Composable Capability Providers; Verified Typed Primitives | this child, in full |
| Regeneratable Deterministic Capability Coverage Inventory | this child: the classifier, requirement records, and group ordering. 5.7: both command modes, the selected-table assembly, the fingerprints, and the JSON report |
| Versioned Rules And Banlist Provenance, banlist half | 5.5: the banlist table shape, the web role's `SELECT`-only grant, the latest-completed reader, and the two reader scenarios. 5.7: the banlist writers, ingestion, operator commands, and the two ingestion scenarios |
| Versioned Rules And Banlist Provenance, ruleset half | this child ports the pure structure parser. 5.7: the ruleset tables, ingestion, the rules-ingest command, and latest-completed selection |

**Owner decision (Repository Owner, 2026-11-20).** 5.7 owns the ruleset and banlist tables and their operator commands, including a rules-ingest command built on this library's `RulesetStructureParser`. 5.5 still creates or adopts the banlist table shape and reads it for validation with `SELECT` only; 5.7 adds the writers and extends the grants.

**What the library offers 5.5.**

- `CatalogCardFacts` (Decision 9), frozen in the task 2.3 commit. 5.5 derives its Catalog-side card-facts contract field for field from it; Decks maps one onto the other, and Catalog never references the library.
- `CardSnapshotNormalizer.Normalize(facts)` and `CapabilityBundle.Build(snapshots, bundleVersion, includeInitialCapabilities, builtAt)`, landed in the task 3.4 commit. `builtAt` is a `DateTimeOffset`, so 5.5 passes `TimeProvider.GetUtcNow()` directly.
- The bundle's unsupported-card list, capability records, and version string for warnings.

5.5 adds the first `Grimoire.Server` reference and the backend Dockerfile's restore and copy lines for `Grimoire.GameRules.csproj`.

**What the library offers 5.7.**

- **The engine:** `RulesEngine`, the read-only state records, `Viewer`, the projections, legal actions with typed input metadata, `GameEvent`, `Replay`, `RulesResult`, and the closed code sets.
- **Contract and bundles:** `RulesContract`, and `SnapshotBundle` with typed `RulesetManifest` and `BanlistManifest` (a missing manifest is `null`).
- **The capability layer and tools:** the capability layer, `CoverageGrouping`, `Scenario`, and `RulesetStructureParser`.
- **Hashing for its own records:**
  - `CanonicalHash.Compute(tag, parts)` and `CanonicalWriter.Write(value)` over `RulesValue` for deck and session fingerprints, which are maps of lists of maps, under its own domain tags; the library's five tags are reserved.
  - `SeededRank.Compute(seed, parts)` for AI tie-breaks.
- **Its obligations:**
  - build bundles with `builtAt = DateTimeOffset.UnixEpoch`;
  - never expose the omniscient projection to a browser;
  - map the typed action and input records to its own DTOs; there are no term maps to serialize.

5.7's own test strategy is its re-plan's business; there is no golden export to extend.

**Commit points for downstream children.** The approved plan named different task numbers, so the downstream drafts still cite the old ones:

| Commit | What lands | Who waits | Old task |
| --- | --- | --- | --- |
| task 2.3 | every state record, `CatalogCardFacts`, the capability record shapes, `SnapshotBundle`, the manifests, `RulesContract`, the three code-set files (empty), and lane C's public entry-point stubs | 5.5's card-facts contract | 2.6 |
| task 2.5 | the frozen `PublicSurface.txt`: the facade, the dispatcher, the canonical tools, and the stub lane files | 5.7's contract compilation | 2.6 |
| task 3.4 | the capability layer, the parser, setup, mulligans, turns, priority, the boundary, and `Scenario` | 5.5's capability warnings; 5.7's adapter, readiness, and coverage work | 3.6 |
| task 4.3 | every legal-action family, with every ported test passing | 5.7's AI and full session journeys | 4.5 |

The umbrella's text already follows this table and Decisions 4 to 6: its tasks 5.5, 5.6, and 5.7, its `Action.input_keys` compatibility row, its child row, its "Pure rules kernel" row, and its kernel risk were realigned in Round 7 (task 1.4). They name ported tests, properties, and pinned vectors as the proof.

### 2. Library placement

`src/backend/Grimoire.GameRules/Grimoire.GameRules.csproj` is a plain `Microsoft.NET.Sdk` class library under the shared `Directory.Build.props`, with no package or project references. `tests/Grimoire.GameRules.Tests/` imports `src/backend/Directory.Build.props`, takes versions from its own `Directory.Packages.props`, which imports the backend one, and references only the library and `xunit.v3`. Both join `Grimoire.slnx`. `tests/Grimoire.Server.Tests` gains one test-only project reference for the reference-boundary test; no `src/backend` project references the library in this change.

This is not a project per feature. Decision record 0004 and umbrella Decision 3 name the pure game-rules library as the one allowed exception: it has no endpoints, persistence, or composition, it is shared by two features, and a separate assembly is how its framework-only rule is enforced. It is not a feature, so it has no `IFeatureModule` and no `IProductRule` marker.

| Namespace | Contents |
| --- | --- |
| `Grimoire.GameRules.Canonical` | `CanonicalWriter`, `CanonicalHash`, `SeededRank`, `RulesValue`, `SortedKeyed` (internal), `StableSort` (internal) |
| `Grimoire.GameRules.Snapshots` | `CatalogCardFacts`, `CatalogCardSnapshot`, `CardSnapshotNormalizer`, `SnapshotBundle`, `RulesetManifest`, `BanlistManifest`, `DeckCommander` |
| `Grimoire.GameRules.Capabilities` | `CardCapability`, the ability and effect records, `CapabilitySchema` with `CapabilitySchemaError`, `CapabilityUnsupportedReasons`, `ICapabilityProvider`, `CapabilityRegistry`, `Providers/*`, `InitialCapabilities`, `CapabilityBundle`, `CapabilityClassifier`, `CapabilityRequirement`, `CoverageGrouping` |
| `Grimoire.GameRules.Engine` | `RulesEngine` and its partial files, `GameState` and its partial files, the state records, `Viewer`, the projections, `GameAction`, `ActionInput`, `GameEvent`, `Format`, `Replay`, `RulesResult`, `RulesError`, the code sets, `RulesContract` |
| `Grimoire.GameRules.Scenarios` | `Scenario`, `ScenarioError`, `ScenarioErrorCodes`, `ScenarioResult`, and the typed summary records `ScenarioSummary`, `ScenarioVersions`, `ScenarioUnsupported`, and `ScenarioPlayerSummary` |
| `Grimoire.GameRules.Provenance` | `RulesetStructureParser` |

### 3. Typed state model

- **Records.** Every fixed-shape value is a sealed, immutable `record`:
  - the game: `GameState`, `PlayerState`, `GameObject`, and `StackItem`;
  - mana and costs: `ManaPool`, `Cost`, `CostRequest`, and `ActivationCostRequest`;
  - targets and actions: `Target`, `TargetRequirement`, `ActionInput`, and `GameAction`;
  - events and bookkeeping: `GameEvent`, `SetupState`, `CombatState`, and `CommanderState`;
  - snapshots and bundles: `SnapshotBundle`, `CatalogCardSnapshot`, `CardCapability`, and `CapabilityBundle`.

  Fields that were maps with a fixed shape (setup, combat, and commander bookkeeping, counters, and modifier metadata) become records too. Task 2.3 records each record's source struct or map in the Source Map (Decision 17).
- **Collections.** Sequences are `ImmutableArray<T>` or `ImmutableList<T>`. Every keyed collection is an `ImmutableSortedDictionary<string, T>` or `ImmutableSortedSet<string>` created by the internal `SortedKeyed` factory, which always supplies `StringComparer.Ordinal`. Keys are strings: player, object, stack-item, action, and designation identifiers, color codes, and format keys. Hash-ordered collections are banned (Decision 11).
- **Closed hierarchies.** Capability abilities and effects are abstract records with sealed subtypes, one per kind the schema accepts (mana, activated, triggered, and static abilities; draw, destroy, exile, counter, damage, life, search, scry, untap, attach, and the other effect kinds the providers author). An unknown variant or an extra field cannot be constructed. `CapabilitySchema` keeps only the semantic rules that types cannot express, for example positive amounts, closed color codes, and legal target-requirement combinations. A supported candidate that fails them is still downgraded, as the baseline requires.
- **`RulesValue`.** A closed union of text, 64-bit integer, boolean, null, list, and map. A map has string keys held in ordinal order; `RulesValue.Map` construction throws `ArgumentException` on a duplicate key at any depth, so a caller builds argument maps from validated input; `RulesValue.TryCreateMap` returns a failure instead, which the request boundary maps to `unexpected_action_args`. It carries only event details (a top-level map, which may nest maps such as attack and block assignments or `targets` lists of `{id, type}` maps), error details, caller action arguments (which may be lists of maps, such as combat declarations), and the values callers hash with `CanonicalHash` (Decision 4). Every other value is typed.
- **Identifiers and seeds.** Identifiers are strings. A seed is any non-empty string; integers are passed as their decimal text, and 5.7 passes a UUID string. An empty seed returns `invalid_seed`.
- **Dates.** Instants are `DateTimeOffset`, normalized to UTC when a record is built. Effective dates are `DateOnly`.
- **Viewer.** `Viewer.Public`, `Viewer.Seat(playerId)`, and `Viewer.Omniscient`. A seat identifier that names no seat gets the public view.
- **Manifests.** `RulesetManifest` and `BanlistManifest` are typed records whose fields come from the manifest maps the playtest adapter builds; task 2.3 lists them in the Source Map.
- **Equality.** Tests compare states by their full canonical bytes, not by record `Equals`, which compares immutable collections by reference. The hash memo (Decision 4) lives in a holder that compares equal to every other holder, so it never affects record equality either way.
- **Concurrency.** No static mutable state. One game is a value; the caller serializes commands on it.

### 4. Canonical form and hashes (`canonical-json-sha256-v1`)

`CanonicalWriter` is a hand-written, forward-only writer that produces canonical UTF-8 JSON:

- **No whitespace.** Nothing between tokens.
- **Records** are objects whose fields appear in the record's fixed declared order, with camelCase names. Each record writes itself through one internal method, and a duplicate field name in one object is a programming error that throws.
- **Keyed collections and `RulesValue` maps** are objects whose entries are sorted by `string.CompareOrdinal` on their keys. Sets and sequences are arrays. A `RulesValue` is written as its JSON counterpart, recursively.
- **Integers** are `long` decimal text with a leading `-` when negative and no leading zeros. There is no floating-point overload, so a float cannot reach a hash.
- **Booleans and null** are `true`, `false`, and `null`. An absent optional value is written as `null`.
- **Strings** escape only `"` as `\"`, `\` as `\\`, and U+0000 to U+001F as `\u00xx` (lowercase hex). Every other character is written as UTF-8. A string that is not valid UTF-16 (a lone or reversed surrogate) is refused. `NewGame` and `Replay` check every string in the seed, the seats, and the snapshot bundle before anything is hashed and return `invalid_trusted_input`. Action arguments name objects, players, colors, and options the game already holds, so a malformed string matches none of them and fails with that argument's error code. The writer itself throws `ArgumentException` on such a string; that is the documented caller error of the direct hashing calls (`CanonicalHash.Compute`, `CanonicalWriter.Write`, `SeededRank.Compute`, and `SnapshotBundle.Digest`) and a backstop everywhere else.
- **Instants** are `yyyy-MM-ddTHH:mm:ss.fffffffZ` in UTC, formatted with the invariant culture. **Dates** are `yyyy-MM-dd`.
- **Enumerations** are snake_case strings from an explicit mapping, never `ToString()`.

**Hash roots.** Every hash is lowercase hex SHA-256 of the canonical array `[tag, part, ...]`, whose first element is a domain tag. The library reserves five tags:

| Tag | Root | Use |
| --- | --- | --- |
| `bundle` | `["bundle", bundle]` | the snapshot bundle digest |
| `event` | `["event", event without its hash]` | each event's hash; the event includes its sequence index |
| `state` | `["state", state]` | the state hash |
| `shuffle` | `["shuffle", seed, scope, playerId, objectId]` | shuffle ranks (Decision 5) |
| `rank` | `["rank", seed, part, ...]` | `SeededRank.Compute` |

**Public API for callers.** 5.7 fingerprints its own records by expressing them as `RulesValue`s (maps of lists of maps included):

- `CanonicalHash.Compute(string tag, params RulesValue[] parts)` returns the lowercase hex hash of `[tag, part, ...]`. The tag must be non-empty and must not be one of the five reserved tags.
- `CanonicalWriter.Write(RulesValue)` returns the canonical UTF-8 bytes of one value, for callers that need the bytes themselves.

The record-writing methods stay internal.

**State hash.** The state hash is a pure function of the current state. It covers the canonical `GameState` without its snapshot bundle and seats; the bundle is bound through its digest in replays instead. The event list enters the hash as two fields: the event count and the event chain.

- The chain starts at 32 zero bytes.
- Each new event sets `chain = SHA-256(previous chain ‖ event hash)` over the raw 32-byte digests, not their hex text.
- The record stores the chain as lowercase hex, which is how it appears in the canonical state.

A state hash therefore costs one pass over the non-event state, not over the history.

Every transition that changes the state changes its hash. `AdvanceUntilChoice` returns the game unchanged, because the only statuses are waiting and finished; should it ever change the state, the hash follows (Decision 15, row 1).

**Memo.** `GameState` memoizes its hash per immutable instance. The memo is published with `Interlocked.CompareExchange`, so concurrent readers compute the same string and observe one published instance. `GameState` defines its own copy constructor, which every `with` expression calls, and gives the copy an empty memo. A unit test reads the hash before and after a copy, in both orders.

**Bundle digest.** `SnapshotBundle` carries `EngineVersion` and `ShuffleAlgorithm` from `RulesContract`, so its digest binds a replay to both.

### 5. Seeded shuffle (`sha256-rank-v1`)

An object's rank is `SHA-256(canonical ["shuffle", seed, scope, playerId, objectId])`. A library is ordered by ascending rank, comparing the raw digest bytes as unsigned values, with ties broken by ordinal `objectId`. The scopes are:

- `setup`: each library at game creation;
- `mulligan:<n>`: a player's library at their nth mulligan, counting from 1;
- `search:<stackItemId>`: a library shuffled by the search on that stack item.

`SeededRank.Compute(string seed, params RulesValue[] parts)` is the public companion under the `rank` tag. It returns lowercase hex, whose ordinal order equals the digest byte order. Its parts are `RulesValue`s, so callers can rank by text, integers, or nested lists and maps.

### 6. Facade, boundary, and legal actions

- **Facade.** `RulesEngine` exposes `NewGame`, `View`, `LegalActions`, `ApplyAction` (trusted), `ApplyLegalAction` (untrusted), `AdvanceUntilChoice`, `Replay`, and `ReplayFromGame`. Every operation returns `RulesResult<T>` and never throws for a rules outcome. `RulesResult` has non-generic factories (`RulesResult.Success`, `RulesResult.Failure`) because of CA1000 and CA1716. `BindLegalAction` is public too: `GameAction` has an internal constructor, so it is the only way a caller turns a legal action and its inputs into a replayable action.
- **Direct transitions.** `BeginCombat`, `DeclareAttackers`, `DeclareBlockers`, `AssignCombatDamage`, `CheckStateBasedActions`, `AttachObject`, `DetachObject`, and `IncrementCommanderTax` are internal and reached by tests through `InternalsVisibleTo`. The baseline permits trusted direct transitions; it does not require them to be public.
- **Dispatcher.** `ApplyAction` dispatches on the action type to the subsystem partial files.
- **Untrusted boundary.** Four checks run in this order:
  1. **Viewer:** the viewer must be `Viewer.Seat(actorId)`; otherwise `unauthorized_viewer`.
  2. **State hash:** the caller's hash must equal the current state hash; otherwise `stale_game_state`.
  3. **Legal-action membership:** the action identifier must be in the actor's current legal actions; otherwise `illegal_action_id`.
  4. **Argument binding:** caller arguments arrive as an ordered list of string-keyed `RulesValue` pairs, so a duplicate key stays representable and the boundary can reject it as the baseline requires. Keys compare ordinally. A key the engine binds returns `engine_bound_action_arg`; that check runs first, so an engine-bound key is never reported as undeclared. Otherwise a duplicate or undeclared key returns `unexpected_action_args`. Value checks stay inside each transition, as the baseline describes.
- **Legal-action order.** The composition in `RulesEngine.LegalActions.cs` concatenates the families in the ported order (Source Map). Each family sorts with `StableSort` and an explicit ordinal comparer. Every action publishes its declared input keys and typed input metadata: kind, options with their identifiers, and bounds.

### 7. Replay and versioning

- **Replay** carries format, seats, seed, snapshot digest, and the ordered actions. `RulesEngine.Replay` verifies the digest first (`snapshot_digest_mismatch`), then applies each action through the trusted path. It stops at the first failure and returns that code with the zero-based `ActionIndex` on `RulesError`.
- **`RulesContract`** publishes:
  - `HashFormat`: `canonical-json-sha256-v1`;
  - `EngineVersion`: `rules-engine-1`;
  - `ShuffleAlgorithm`: `sha256-rank-v1`;
  - `CapabilitySchemaVersion`.

  The capability bundle version stays a bundle input (`initial-capabilities-v1`).
- **Version rule.**
  - A change to the writer's encoding rules (Decision 4's list, the hash roots, or the chain) publishes a new `HashFormat` and updates the pinned vectors (Decision 12) in the same change.
  - A change to rules behavior or to the state model, including adding, removing, or renaming a record field, bumps `EngineVersion`. Such a change alters hashes without changing `HashFormat`.
  - A capability-authoring change bumps the capability bundle version.

  Because the bundle digest includes `EngineVersion`, a replay recorded under another engine fails the digest check instead of replaying under different rules.

### 8. Viewer redaction

Projections:

- **Own seat:** its hand and its library count.
- **Opponents, the public viewer, and an unknown seat:** hand and library counts only.
- **Everyone:** public zones, a reduced stack view, setup, combat, commander bookkeeping, the state hash, and the event count.
- **Omniscient:** everything, including whole stack items with their payload and the latest event hash; a trusted diagnostic view only.

The latest event hash is omniscient-only. An event hash covers object identifiers and card identities, so a viewer who knows a decklist could recover a hidden draw by trying each library position.

A selector is a redaction input, not authentication.

Proof runs at every checkpoint of the redaction scenario tests and at every 25th step and the final step of each seeded walk (Decision 12), for every non-omniscient viewer:

1. **Leak check:** no identifier of an object in any library, or in another player's hand, appears anywhere in the projection's canonical form, except on paths in a reviewed reveal allowlist. The allowlist covers only the owner's own looks at its library through its own legal actions, a search (rule 701.19) and a scry (rule 701.18), not public reveal events; projections have no allowlist entries. The check compares whole JSON string values and object keys for exact equality, not substrings, so `p1:library:1` does not match inside `p1:library:12`.
2. **Legal-action secrecy:** a seat's legal actions never name another seat's hidden objects. Each payload the allowlist removes must be a real card of the seat's own library (the top card for a scry) and must name no other hidden object.
3. **Hidden-card permutation invariance:** object identifiers are deck positions and survive zone moves, while objects also carry card identity, name, and capability data, so an identifier check alone is not enough. The test permutes card contents among one player's hidden objects, keeping identifiers, zones, and counts, and leaves commander-designated cards out, because commanders are public. Every viewer who cannot see those objects must then get byte-identical projections and legal actions, apart from the state, event, and chain hash fields.
   - **Library permutation:** every non-omniscient projection, including the owner's, stays identical, and so do the other seats' legal actions. The owner's legal actions stay identical once two kinds of payload are removed: each `library_card` input's whole options list (option identifiers included) and each scry choice's card payload. These legitimately show the owner's own library, and the removed options, as a set, must match the permuted objects' contents.
   - **Hand permutation:** checked against every viewer except the owner.

### 9. Capability layer

The library ports the snapshot normalizer (with the card-presentation helpers it calls), the closed capability schema, the provider contract and registry with the 14 provider families in their declared order, `InitialCapabilities`, `CapabilityBundle`, `CapabilityClassifier`, `CapabilityRequirement`, and `CoverageGrouping` (grouping, counting, and ordering).

**`CatalogCardFacts`, frozen in the task 2.3 commit.** This is 5.5's contract. It carries raw catalog values, and every derivation stays in the normalizer. Every member is nullable, and an absent value is the same as `null`.

| Member | Type | Used for |
| --- | --- | --- |
| `OracleCardId`, `Name` | `string` (required) | identity |
| `FaceNames` | `ImmutableArray<string>?` | face names |
| `Layout`, `OracleText`, `Power`, `Toughness`, `Loyalty`, `Defense` | `string?` | the matching snapshot fields |
| `Keywords`, `ColorIdentity` | `ImmutableArray<string>?` | keywords, color identity, and Commander eligibility |
| `Legalities` | `ImmutableSortedDictionary<string, string>?` (ordinal) | legality and Commander eligibility |
| `Cmc` | `decimal?` | mana value, truncated to an integer by the normalizer |
| `PayloadName`, `PayloadManaCost`, `PayloadTypeLine` | `string?` | the single face when `CardFaces` is null or empty, and each face's fallback |
| `CardFaces` | `ImmutableArray<CatalogCardFace>?`, each with `Name`, `ManaCost`, `TypeLine`, and `OracleText` as `string?` | face texts, mana costs, and the first face's type line |

A Slice 2 test pins the member list against this table, and `PublicSurface.txt` pins the signatures. Any later change to the record is a change to 5.5's contract and needs both orchestrators.

**Build time.** `CapabilityBundle.Build` takes an explicit `builtAt` `DateTimeOffset`, normalized to UTC, and never reads a clock.

**Text handling.**

- Lowercasing uses `ToLowerInvariant`.
- Regular expressions spell out their character classes (for example `[ \t\n\v\f\r]` where ASCII whitespace is meant, and `[^\n]` instead of `.`) and never use `RegexOptions.IgnoreCase` or an inline `(?i`. Each one passes `Regex.InfiniteMatchTimeout`, so no process-wide default timeout can change a result.
- Each ported pattern's intended classes are decided when it is ported. A difference from the old pattern's matches is a Behavior Changes row.

**Proof.** Lane C's tests cover a curated card set: every card a provider claims in the ported tests, every basic land, unsupported cards, catalog blockers, conflicts, identity mismatches, and semantic-schema downgrades. There is no full-catalog run.

### 10. Explicit unsupported behavior

Failures are typed values in closed, published sets:

| Failure | Library value |
| --- | --- |
| condition not met, insufficient mana with a color, Commander seat count, a commander also in its library | `RulesError` with `Code` and a `RulesValue` `Detail` (the condition, the color, the count, or the player and card) |
| commander replacement required | a deferral, not a failure: the deferred-effect event carries reason `commander_replacement_required`, the designation identifier, and, for a targeted effect, the target (Behavior Changes 56 and 68) |
| every other rules failure, including insufficient mana without a color | `RulesError` with `Code` only |
| replay failure | `RulesError` with `Code` and `ActionIndex` |
| semantic capability-schema failure | `CapabilitySchemaError` |
| a scripted scenario action that fails or is invalid | `ScenarioError` |

`RulesErrorCodes`, `CapabilitySchemaErrorCodes`, and `DeferredEffectReasons` publish their snake_case strings as constants and as one `All` set each. Task 2.3 creates the three files empty, so lane C can start from that commit. Lane C fills `CapabilitySchemaErrorCodes`. Task 2.4 fills `RulesErrorCodes` and `DeferredEffectReasons` from the ported source (the Source Map lists where each code comes from). It also adds `invalid_trusted_input` and `invalid_seed`, and drops any code a type has made unreachable, recording each drop as a Behavior Changes row.

Deferred effects stay `capability_effect_deferred` events with a reason. The named baseline boundaries each have a test: the commander zone-replacement blocker, multiple blockers per attacker, single-target-only requirements, and the inert no-maximum-hand-size metadata. Malformed trusted input returns `invalid_trusted_input`.

### 11. Purity, guards, and public surface

**Salvaged from the worktree** (task 2.1), each with its "design Decision N" comments and any banned vocabulary removed.

- **Copied unchanged** (none of these depends on the term model):
  - the two project files and `CultureRules.globalconfig` (CA1304, CA1305, CA1309, CA1310, and CA1311 as errors);
  - the test project's `Directory.Packages.props`, the `Grimoire.slnx` entries, and the test-only reference in `Grimoire.Server.Tests.csproj`;
  - `MetadataScanner.cs`, which reads every metadata table that can name a type or member and never skips compiler-generated code;
  - `PurityProbes.cs` and `RepositoryPaths.cs`.
- **Reworked**, because each references `Grimoire.GameRules.Terms` types or term comparers:
  - `PurityRules.cs`, retargeted to this design;
  - `PurityRuleTests.cs`, where each rule must still report its probes exactly;
  - `LibraryProjectTests.cs` (no package or project references, shared-framework assemblies only, and the analyzer-weakening scan);
  - the `PublicSurfaceTests.cs` mechanism;
  - `GameRulesReferenceBoundaryTests.cs` and `GameRulesReferenceProbes.cs`, re-anchored on the method-body rule below.

  Each one that needs a library type anchors on a type that survives, such as `RulesContract`.
- **Rewritten into `Canonical/`:**
  - `StableSort`, keeping only a stable `By(source, keySelector, comparer)` and an ordinal string helper;
  - `SortedKeyed`, supplying only `StringComparer.Ordinal`.

**Discarded:** the rest of `Terms/**` and its tests, the old `PublicSurface.txt` contents, `Utf8OrdinalComparer`, `MapKeyOrder`, `ErlangTermOrder`, and the term-specific rules.

**Rules kept** from the salvaged code:

- **References:** no package or project references, shared-framework assemblies only, and an exact type and member allowlist. `System.Text.Json` and `System.Numerics` leave the allowlist, and task 2.1 reconciles the rest against the references the compiler emits for a skeleton.
- **Ambient APIs banned:** clocks, `TimeProvider`, `Random`, `Guid.NewGuid`, `Environment` (except the iterator-emitted `CurrentManagedThreadId`), file, directory, and network APIs, `Thread`, `Task.Run`, `Stopwatch`, the current culture, and `string.GetHashCode`.
- **Ordering:** no hash-ordered collections (`Dictionary`, `HashSet`, `ImmutableDictionary`, `ImmutableHashSet`, the frozen and concurrent collections, and their builders), and sorted collections created only in `SortedKeyed`.
- **Sorting:** no unstable sorts and no mutable sorted collections.
- **Static state:** every static field is `readonly` and of an immutable allowlisted type, and static arrays are banned.
- **The rest:** the public-surface comparison and the `NotImplementedException` ban, whose library scan is off until task 4.3 turns it on while its probe is always checked.

**Guard fixes** (task 2.1; each gets a probe the rule must report exactly):

| Rule | Fix |
| --- | --- |
| Dates | `DateTime`, `DateTimeOffset`, and `DateOnly` usable only through an explicit member list. Local-time members are banned: `Now`, `Today`, `UtcNow`, `ToLocalTime`, `LocalDateTime`, `DateTime.ToUniversalTime`, and `TimeZoneInfo` (probe: `ToLocalTime`) |
| Case-insensitive regex | a source scan bans `RegexOptions.IgnoreCase` and inline `(?i`, because an enum flag compiles to a constant the metadata scan cannot see (probe: a probe source file) |
| String comparison | only `StringComparer.Ordinal` and `string.CompareOrdinal` are allowed. Every other `StringComparer` member, `string.Compare`, `string.CompareTo`, `Comparer<string>.Default`, `MemoryExtensions.CompareTo` with a `StringComparison`, and `MemoryExtensions.SequenceCompareTo<char>` are banned |
| Randomized or hash-grouped LINQ | `Enumerable.Shuffle`, `CountBy`, and `AggregateBy` are banned |
| Formatting | banned: no-provider `ToString()` on numeric primitives and `BigInteger`, `StringBuilder.Append` numeric and `object` overloads, and the provider-less `DefaultInterpolatedStringHandler(int, int)` constructor, so interpolation must use `string.Create(CultureInfo.InvariantCulture, …)` |
| Comparer-less sorts | `OrderBy`, `ThenBy`, `Order`, `Min`, `Max`, `MinBy`, `MaxBy`, and `BinarySearch` without a comparer are flagged when the key or element type is `string`, a tuple containing one, or a generic parameter |
| Analyzer weakening | the salvaged scan (`NoWarn`, `WarningsNotAsErrors`, `TreatWarningsAsErrors`, `AnalysisLevel`, and `AnalysisMode` overrides in the library project, `dotnet_diagnostic` severities in an applicable `.editorconfig` or `.globalconfig`, `#pragma warning disable`, and `SuppressMessage`) also covers `dotnet_code_quality.*` options |
| Reference boundary | `GameRulesReferenceBoundaryTests` reuses the IL method-body rule behind `CodeOutsideAFeatureNeverReachesItsInternalsInMethodBodies` (`tests/Grimoire.Server.Tests/ArchitectureBoundaryTests.cs`), so references inside async state machines and top-level `Program` statements count (probe: an async method under a probe `Catalog` namespace) |
| Vocabulary | a source scan of `src/backend/Grimoire.GameRules/**`, `tests/Grimoire.GameRules.Tests/**`, and the reference-boundary test and probes fails on the whole words Phoenix, Elixir, Erlang, ETF, atom, atoms, legacy, and parity (case-insensitive). It reads identifiers and comments only. A small test-side lexer drops string and character literals (regular, verbatim, raw, and the literal text of interpolated strings), so test data is skipped and no new package is needed. That way Magic's Legacy format and card names such as "Legacy Weapon" do not trip it. The word list lives in one data file that the scan skips (probe: a probe source file with a banned identifier, a banned comment, and an allowed string literal) |

Kept out on purpose, because the owner wants the guards simple (Round 7, m12): scans for hand-applied `CompilerGeneratedAttribute`, `Unsafe` or `MemoryMarshal` use, `*.g.cs` or `<auto-generated` markers, and pinned ancestor build properties.

**Public surface.** A sorted list of public types and members is compared with `tests/Grimoire.GameRules.Tests/PublicSurface.txt`. Task 2.5 freezes it after settling names against CA1000, CA1710, CA1716, and CA1720. Every later change to it is deliberate and reviewed.

**Reference boundary.** The test loads `Grimoire.Server` and the library, asserts the library type set is not empty, scopes its subjects to `Grimoire.Server.*`, and fails when a type outside `Grimoire.Server.Features.Decks` or `Grimoire.Server.Features.Playtesting` reaches a library type, in signatures or method bodies. It passes trivially until 5.5 adds the reference, and then it guards it.

### 12. Test strategy

**Ported tests.** Each in-scope test becomes one or more idiomatic xunit tests named after the behavior (for example `PriorityPassesInApnapOrderAndResolveTheStackLastInFirstOut`). Test code never cites the old source. Direct state edits in the old tests become `with` expressions over states built by internal test builders: `TestGames` for seats, decks, zones, and setup completion, and `TestCards` for cards and capability records. A test whose subject a type now makes unrepresentable (for example malformed trigger or modifier metadata, an unknown ability variant, or an atom-versus-string key collision) is recorded in the Test Mapping as "made unrepresentable by type" with the type that prevents it. If the risk survives in another form, a test covers that form, for example the semantic schema validator.

| Source file | Tests | Owner | Test directory |
| --- | --- | --- | --- |
| `rules_test.exs`: game creation and views | 4 | orchestrator, task 2.4 | `Engine/Foundation/` |
| `rules_test.exs`: setup, mulligans, turns, priority, the boundary, and the state-based-action framework | about 15 | lane T | `Engine/Turn/` |
| `rules_test.exs`: mana, lands, costs, casting, activation, and commander tax | about 77 | lane M | `Engine/Mana/` |
| `rules_test.exs`: resolution, targets, attachments, modifiers, triggers, and combat | about 70 | lane R | `Engine/Resolution/` |
| `capability_bundle_test.exs`, `capability_coverage_test.exs`, `card_snapshot_adapter_test.exs` | 64, 6, 5 | lane C | `Capabilities/`, `Snapshots/` |
| `rulesets_test.exs` parser assertions | 4 | lane C | `Provenance/` |
| `decks_playtest_test.exs` 242, grouping assertion | 1 | lane C | `Capabilities/` |
| `contracts_test.exs` | 3 | orchestrator, task 2.3 | `Snapshots/`, `Engine/Foundation/` |
| `scenario_test.exs` | 3 | orchestrator, task 3.4 | `Scenarios/` |

The `rules_test.exs` split follows the test's subject (the approximate counts come from line ranges); a lane may move a test with the orchestrator's agreement. A test that compared two runs for equality becomes a direct comparison of canonical bytes or joins the determinism properties.

**Lane completion.** A lane is done when every test it ported passes, except tests that fail only on another lane's `NotImplementedException` stub. The lane lists those in its handoff, and they must pass at integration.

**Determinism properties** (`Properties/`, an xunit `Theory` over 32 fixed seeds):

- **Walker:** `SeededWalker` plays the four fixture seats from `TestCards`: each a 30-card deck of modeled lands and supported cards, most spells costing one or two mana, and a cheap two-color commander. A coverage test requires the 32 walks to take every listed action type (all but `begin_combat`, which is trusted-only) and to fill every input kind.
  - **Acting seat:** the priority player if that seat has legal actions, otherwise the first seat in turn order that has any.
  - **Action choice:** the action with the lowest `SeededRank.Compute(walkSeed, "walk", step, actionId)`.
  - **Inputs:** a single-value input gets the option with the lowest `SeededRank.Compute(walkSeed, "walk", step, actionId, inputKey, optionId)`; a list input takes distinct options in that rank order (Behavior Change 67).
  - **Application and log:** the choice is applied with `ApplyLegalAction`. The walker logs each step's action identifier, caller arguments, and the state hash it expects afterward.
  - **Length:** a property walk stops after 400 steps or when no seat can act. Performance walks have their own cap (Decision 13).
- **Properties:**
  - the same seed and actions give equal canonical state, events, and hash;
  - replaying the walker's log (action identifier, arguments, and expected hash) from `NewGame` through `ApplyLegalAction` reproduces each logged hash and the live game's event hashes;
  - the memoized hash equals a fresh computation on a copy;
  - every listed legal action, with inputs filled from its published options, applies without an error, apart from reviewed exceptions recorded in the test;
  - forged action identifiers, the previous state's hash, and another seat's viewer are rejected with `illegal_action_id`, `stale_game_state`, and `unauthorized_viewer`;
  - the Decision 8 redaction properties hold at the walk checkpoints.

**Pinned format vectors** (`Canonical/`):

- canonical bytes and hashes for sample values: escapes, non-ASCII text, negative and boundary `long` values, null, nested lists, a keyed collection whose keys sort differently by ordinal and by culture, a `RulesValue` map of lists of maps (with a refusal case for a duplicate nested key), an instant with a non-UTC offset, and a date;
- one shuffle order for a fixed seed, scope, player, and set of object identifiers;
- one `SeededRank` value;
- one three-event chain.

No vector depends on rules behavior. There is no golden corpus.

**Code-set tests** (`CodeSets/`): each code and reason in the five sets (rules errors, capability-schema errors, deferred-effect reasons, capability unsupported reasons, and scenario failure codes) must be produced by at least one test, and every code a test observes must be in its set. Each code has a library emission site and a test that asserts it by its constant (source scan); the library spells codes only in their set files, sinks never take literals, and codes seen while probing seeded walks are in their sets.

### 13. Performance budget

Measurements are local evidence, not service-level objectives. They are `[Fact(Explicit = true)]` tests, run on demand by one documented command: the library test project alone, in Release, with `--explicit only`, with parallelization off, single-threaded, after 10 warm-up iterations. `Stopwatch` is used only in the test project.

**Performance walks.** These are seeded-walker games with their own cap of 2,500 steps, separate from the 400-step property walks. The run draws walk seeds in a fixed sequence and keeps the first walks that reach both 1,000 actions and 2,000 events. It fails after 50 seeds without one. The late-game step workload measures steps in those walks up to 2,000 events, and the replay workload replays the first 1,000 logged actions of one of them.

| Workload | Budget |
| --- | --- |
| `NewGame` with four 100-card seats | p95 ≤ 25 ms |
| One decision step (the acting seat's `LegalActions`, one `ApplyLegalAction`, and the first seat's `View`), in games with up to 2,000 events | p95 ≤ 5 ms |
| Replaying 1,000 actions from `NewGame` | ≤ 2 s, every repetition |

The evidence records the machine, OS, runtime, repetitions, and percentiles. A miss fails the run and is a material finding to fix before Slice 5 closes.

### 14. Public surface for downstream children

The public surface is exactly what Decision 1 offers 5.5 and 5.7, plus the types those signatures need:

- `CanonicalHash.Compute(string tag, params RulesValue[] parts)`, `CanonicalWriter.Write(RulesValue)`, `SeededRank.Compute(string seed, params RulesValue[] parts)`, and `RulesValue` with its six cases (text, integer, boolean, null, list, and map);
- `CatalogCardFace`, `DeckCommander`, `Format`, and the projections;
- `ActionInput`, `CostRequest`, and `ActivationCostRequest` as read-only records;
- `RulesError` and `ScenarioError`.

Everything else is `internal`, with `InternalsVisibleTo` for the test project only.

### 15. Behavior changes

Every deliberate difference from the old kernel's behavior is a row here. Rows are added as the work lands: a lane that finds behavior that looks wrong fixes it, adds a test named after the corrected behavior, and reports the row to the orchestrator, who records it. No per-fix sign-off is needed; the owner may read the table at each slice review.

| # | Area | Previous behavior (source) | New behavior | Why |
| --- | --- | --- | --- | --- |
| 1 | State hash | a stored field set only by transitions that emitted an event, so a transition that changed the state without emitting left it stale; `advance_until_choice` could set the status without rehashing (`rules.ex` 296–302) | a pure function of the current state, so every transition that changes the state changes the hash, including one that changes only the status, such as finishing the game after a state-based loss; `AdvanceUntilChoice` returns the game unchanged (Decision 4) | a hash that lags its state lets a stale request pass the concurrency check |
| 2 | Hash format | SHA-256 of Erlang term bytes of three canonical term forms | `canonical-json-sha256-v1` with domain tags and an event chain | native and simpler; nothing persisted depends on the old bytes |
| 3 | Shuffle | sort by SHA-256 of a term tuple (`game.ex` 3120 and 6744–6748) | `sha256-rank-v1` with `setup`, `mulligan:<n>`, and `search:<id>` scopes | native; library orders differ for the same seed |
| 4 | Version strings | `engine_version: "m4-foundation-v1"`, `rng_algorithm: "sha256-sort-v1"` (`snapshot_bundle.ex`) | `rules-engine-1`, `sha256-rank-v1` | the contract changed |
| 5 | Seeds | a binary or an integer | a non-empty string; an empty seed returns `invalid_seed` | one seed type |
| 6 | Caller arguments and actor | atom or binary keys, and the viewer as a player identifier or a `{:player, id}` tuple (`rules.ex` 461–529) | string keys only, in an ordered pair list; the viewer only as `Viewer.Seat(id)` | one representation; duplicates stay detectable |
| 7 | Replay failure | the error code only (`rules.ex` 335–342) | the code and the zero-based failing action index | callers can locate the failure |
| 8 | Malformed trusted input | raised an exception | returns `invalid_trusted_input` | rules outcomes never throw |
| 9 | Bundle build time | defaulted to the current time (`capability_bundle.ex` 26) | an explicit `builtAt`, normalized to UTC | no clock in the library |
| 10 | Card facts | an absent payload key took the default, while an explicit `null` did not | absent and `null` are the same and both take the default | one meaning for "no value" |
| 11 | Instants | a microsecond value with a precision of 0 to 6 | a UTC instant written with seven fractional digits | no precision tuple |
| 12 | Lowercasing | full Unicode case mapping | `ToLowerInvariant` (simple case mapping) | culture-free and allowed by the analyzers; differences are limited to special-casing characters |
| 13 | State-based action log | a `state_based_actions` list on the game, each entry also emitted as a `state_based_action_applied` event (`game.ex` 4250, 4328, 4441) | no separate log; the event is the only record | one record of each action; ported tests assert through the events |
| 14 | Unsupported format | `Format.normalize!` raised for a non-Commander format | returns `invalid_trusted_input`; `unsupported_format` is dropped as unreachable | rules outcomes never throw (row 8) |
| 15 | Views | the stack view and a `stack_count` varied by viewer, and every viewer saw the latest event hash | public and seat viewers get a uniform reduced stack view with no `stack_count` and no latest event hash; the omniscient viewer gets whole stack items and the latest event hash; every view carries hand and library counts, the active player, and public mulligan counts | the event hash let a viewer who knows a decklist recover hidden draws |
| 16 | Permanent keywords | printed keywords as stored, lowercased only when a modifier applied | always lowercased and de-duplicated | one casing whether or not a modifier applies |
| 17 | Seat characteristics | a seat card's values were put with `Map.put_new` over the capability | seat values merge over the capability, and flags are OR-ed, so a seat `false` no longer overrides a capability `true` | non-nullable flags cannot express "unset"; no old test sets a seat flag false |
| 18 | `commander_in_library` | the error tuple carried the player and card | `RulesError.Detail` carries `player_id` and `card_id` (Decision 10) | callers can locate the duplicate |
| 19 | Target codes | `invalid_target_id`, `invalid_target_shape`, and `invalid_target_type` existed but were always reported as `illegal_target` (`game.ex` 4931–4946) | left out of `RulesErrorCodes` | unreachable codes |
| 20 | Value equality | Elixir terms compared structurally | `RulesList` and `RulesMap` compare by content, so `GameEvent` and `RulesError` do too | record equality would otherwise compare collection references |
| 21 | Mulligan zones | cards shuffled back from the hand kept their hand zone inside the library (`game.ex` 6743) | they become library cards | a bug |
| 22 | Bottoming input | `bottom_hand` published no options | it lists the player's hand cards as options, by object id | callers and the walker can fill it |
| 23 | Draw-step state | `draw_step_drawn?` existed only during the draw step | `TurnState.DrawStepDrawn` is always present; `turn_step_advanced` carries only number, phase, and step | one typed field |
| 24 | Malformed setup input | a bottoming list that was not a list of text raised; losing an unknown player crashed | `unexpected_action_args`, checked after the setup and pending checks; losing an unknown player leaves the game unchanged | rules outcomes never throw (row 8) |
| 25 | Lost active or priority player | `next_player_id` looked the lost seat up among living seats only, so it counted as position 0 and the next turn or priority went to the second living seat, which could skip a player (`game.ex` 3707–3711); `living_active_player_id` and `normalize_priority_after_sba` fell back to the first living seat, and `apnap_order` started from the first living seat when the active player had lost (`game.ex` 1087–1098, 6795–6818) | play goes to the next living seat after theirs in turn order: `NextLivingPlayerAfter`, `LivingActivePlayerId`, `NormalizePriorityAfterStateBasedActions`, and `ApnapOrder` all start from the lost player's seat | a bug |
| 26 | Empty-library draw | the draw step's draw failed with `empty_library`, leaving no legal action | the draw counts, the player is recorded in `TurnState.EmptyLibraryDrawPlayerIds`, and the next state-based check makes them lose (`empty_library_draw_loss`, rule 704.5b) | the game froze |
| 27 | Draw step after the active player lost | the step waited for a draw that could never happen | the living players may pass on to the precombat main phase | the game froze |
| 28 | Direct actions on a finished game | relied on unrelated checks | draw, pass, mulligan, keep, and bottom refuse with `game_not_active` | one condition, shared with `LegalActions` |
| 29 | Face oracle texts | maps of index, name, and text | one plain string per face, `""` for a face without text | typed |
| 30 | Unsupported reasons | `capability_not_authored` could be listed twice | reasons are de-duplicated | a bug |
| 31 | Type-line split | the dash split accepted Unicode whitespace, the word split ASCII | ASCII whitespace for both | one rule; real type lines use ASCII |
| 32 | Mana value | a non-integral decimal raised; a negative passed through | truncated toward zero; negative or out of range gives null | rules outcomes never throw |
| 33 | Capability schema shapes | 45 per-index cases tested unknown kinds, extra or missing fields, the `optional?` flag, strings for numbers, and explicit nil | unrepresentable in the typed records; 3 cases kept as typed stand-ins | the types enforce them |
| 34 | Cost flags | an explicit `tap: false`, `sacrifice_self: false`, or `discard_self: false` made an activated-ability cost invalid, while the absent key was valid (`capability_schema.ex` 699–706) | `false` and absent are the same for all three | one meaning for "no value" |
| 35 | Land-mana requirement detail | free-form keys | `is_land` and `is_basic_land` | typed |
| 36 | Power and toughness | out-of-`long` values crashed; an Aura's power or toughness delta was parsed with arbitrary precision, so a delta beyond `long` gave a supported Aura (`simple_auras.ex` 167–190) | the card is unsupported, and the Aura provider declines a delta beyond `long`, so that Aura stays unsupported | rules outcomes never throw; deltas are `long` |
| 37 | Wastes | a subtype-less basic got no mana, so Wastes was `basic_land_mana_unknown` | Wastes and Snow-Covered Wastes produce C, and the snow basics count as basic lands | a bug |
| 38 | Dropped schema codes | returned for shapes the closed records cannot express (`capability_schema.ex` 109–571): an unknown kind or a collection that was not a list (`invalid_ability_shape`, `invalid_effect_shape`, `unsupported_ability`, `unsupported_effect`, and the reason `not_a_list`); extra or missing keys, one code per kind (`unsupported_mana_ability_shape`, `unsupported_activated_ability_shape`, `unsupported_keyword_ability_shape`, `unsupported_triggered_ability_shape`, `unsupported_creature_characteristics_shape`, `unsupported_enters_tapped_shape`, `unsupported_no_maximum_hand_size_shape`, `unsupported_indestructible_shape`, `unsupported_cost_reduction_shape`, `unsupported_static_untap_shape`, `unsupported_continuous_power_toughness_modifier_shape`, `unsupported_continuous_keyword_modifier_shape`, `unsupported_attachment_shape`, `unsupported_draw_cards_shape`, `unsupported_scry_shape`, `unsupported_exile_graveyard_shape`, `unsupported_lose_life_shape`, `unsupported_untap_shape`, `unsupported_dynamic_damage_shape`, `unsupported_destroy_shape`, `unsupported_exile_shape`, and `unsupported_counter_spell_shape`); a wrong timing (`invalid_mana_timing`, `invalid_activated_timing`); an unknown modifier layer (`unsupported_continuous_modifier_layer`); and a non-integer delta (`invalid_continuous_modifier_delta`) | dropped; a null slot throws `ArgumentException`. The shape codes that check value combinations the records can still express, such as `unsupported_damage_shape`, stay | the types enforce them; a null is a caller error |
| 39 | Scenario failures | creation and replay errors were bare rules errors; `{:action_failed, id, reason}`; `{:invalid_action, action}` | a `ScenarioError` with `game_not_created`, `action_failed` (an empty slot carries `invalid_trusted_input`), or `replay_failed`, with the action index and identifier and the `RulesError` | Decision 10 gives scenario failures a closed code set; an empty slot fails as `Replay` does |
| 40 | Unsupported rules | read from the metadata key `unsupported_rules` | a typed `Scenario.UnsupportedRules`; `Metadata` is echoed back unchanged | typed |
| 41 | Mana color codes | `mana_color_not_in_choices`, `mana_color_not_in_opponent_land_choices`, and `mana_color_not_in_commander_identity` (`game.ex` 6242–6271) | one code, `invalid_mana_color` | one condition: the color is not among the ability's options |
| 42 | Commander color identity | commanders the player owns in the command zone, on the battlefield, in the graveyard or exile, or on the stack (`game.ex` 6325–6340) | commanders the player owns in every zone, hand and library included (rule 903.4) | the rule's definition |
| 43 | Tap costs | paying a mana or activated ability's cost rewrote the source's tapped state to "this ability taps", so an ability with no tap cost untapped a tapped source, and the source moved to the front of the battlefield (`game.ex` 900–902, 5646–5662) | only a tap cost taps the source; nothing untaps it, and it keeps its battlefield position | paying a cost never untaps; battlefield order stays stable |
| 44 | Priority checks | mana abilities checked only priority, setup, and a pending draw, skipping the unknown-player and lost-player checks; no mana, land, cast, or activation action checked for a finished game (`game.ex` 876–890) | all four run the same checks first: `game_not_active`, `not_priority_player`, `unknown_player`, `player_lost`, then setup and the pending draw | one gate for every priority action (extends row 28) |
| 45 | Missing source | activating a mana or other ability of an object not on the battlefield returned `object_not_in_hand` (`take_object`, `game.ex` 3914–3921) | `object_not_on_battlefield` | the code names the zone searched |
| 46 | Malformed engine-supplied arguments | a missing or non-text `object_id` failed as a missing object, and a non-integer `ability_index` as an unknown ability | `invalid_trusted_input` (row 8) | these arguments come from the legal action, not the caller |
| 47 | Ability action order | mana and activated-ability legal actions followed battlefield order | sorted by object identifier, then ability index | an order that does not depend on battlefield position |
| 48 | Reveal input | a non-text `reveal_card_id` counted as no reveal, so the land entered tapped (`game.ex` 783–792) | `invalid_reveal_card_choice` | a malformed choice is an error, not a silent default |
| 49 | X value | `x_value` could be numeric text such as `"3"` (`game.ex` 5465–5477) | an integer only; anything else gives `invalid_x_value` | typed input |
| 50 | X options | the search for the largest X started at the pool's payable total and always priced the hand cost (`game.ex` 6525–6538) | the start adds every cost reduction that applies, and the cost is the source zone's, so commander tax counts for a command-zone cast | a reducer made a larger X payable but not offered, and a taxed commander was offered X values it could not pay |
| 51 | Hand activations | a hand ability without a discard-self cost was offered, then failed on apply with `unsupported_activated_source_cost` (`game.ex` 5666–5686, 5778) | offered only with a discard-self cost and no tap cost; any other hand ability fails with that code at the zone check | a listed action applies |
| 52 | Paid sources | a sacrificed source kept its tapped state in the graveyard (`game.ex` 5646–5660) | sacrificed and discarded sources enter the graveyard untapped | tapped is a battlefield state |
| 53 | Searches with no match | the library card choice was always required, so a search spell or ability with no matching card could not be cast or activated (`game.ex` 5530–5541) | the choice is always optional; no choice finds nothing and still shuffles, even when a card matches (rule 701.19b), and a choice that is not text fails with `invalid_library_card_choice`. The codes `library_card_missing` and `library_card_choice_required` are retired | a search may fail to find |
| 54 | Searched card entry (withdrawn) | the found card entered through `put_resolved_object_in_zone`, `enter_battlefield`, and `maybe_enter_tapped`, so its own enters-tapped rules applied, then the effect's untap condition (`game.ex` 3128, 3452–3536, 3177–3184) | the same: the shared enter path, then the effect's tap and untap condition | no behavior changed; the row is kept so later numbers stay stable |
| 55 | Effect draws from an empty library | `draw_effect_failed` only; the player kept playing (`game.ex` 3061) | also recorded in `TurnState.EmptyLibraryDrawPlayerIds`, so the next state-based check makes the player lose (extends row 26) | rule 704.5b |
| 56 | Commander replacement deferral | the deferral reason was a `{:commander_replacement_required, id}` tuple (`game.ex` 2905–2910) | reason `commander_replacement_required` with `commander_designation_id` and `target_id` details, for removal effects and for countering a commander spell | typed details (Decision 10) |
| 57 | Effects on a gone target (withdrawn) | each targeted effect looked its target up again and deferred with `target_missing` when it was gone: damage (`game.ex` 2138–2178), destroy (2409–2435), exile (2478–2517), counter (2646–2677), and untap (2680–2703) | the same | no behavior changed; the row is kept so later numbers stay stable |
| 58 | Event detail keys | `moved_to_bottom?`, `untapped?`, and `tapped?` (`game.ex` 2100, 2693, 3140) | `moved_to_bottom`, `untapped`, and `tapped` | plain snake_case keys |
| 59 | Counterspell targets | any stack item was offered and accepted as the target, and countering an ability raised (`game.ex` 2832–2839) | only spell stack items are offered and accepted; a stack target that is not a spell at resolution defers with `target_missing` | the effect counters spells |
| 60 | Combat damage timing | damage was dealt pair by pair, with lethal creatures destroyed after each blocked pair, so a later pair could find its creature gone and raise (`game.ex` 4127–4183) | all combat damage is dealt at once, then one state-based check runs (rule 510.2); an attacker no longer on the battlefield is skipped, and an attacker whose blocker is gone deals no damage | simultaneous combat damage |
| 61 | Blocks after a player loses | a block whose blocker had left was dropped, so its attacker became unblocked (`game.ex` 4506–4512) | the block stays recorded, so the attacker stays blocked and deals no combat damage (rules 506.4 and 509.1h) | a blocked creature stays blocked |
| 62 | Negative power | combat damage equaled power, so negative power raised the defender's life | combat damage is `max(power, 0)` | damage is never negative |
| 63 | Combat declaration inputs | `declare_attackers` and `declare_blockers` published one input with no options (`rules.ex` 421–451) | each legal attacker-and-defender or blocker-and-attacker row is an option, with Min 0 and Max the number of distinct attackers, or for blockers the smaller of the distinct blockers and the distinct attackers they can block | callers and the walker can fill them |
| 64 | Malformed combat rows | a declaration that was not a list raised (`game.ex` 422, 458) | `unexpected_action_args` | rules outcomes never throw (row 8) |
| 65 | Trigger and modifier metadata | enters-the-battlefield trigger and runtime modifier metadata with missing or ill-typed keys was skipped at run time | unrepresentable in the typed records; typed stand-ins (triggers the engine cannot resolve, modifiers outside the modeled shape) keep the remaining cases tested | the types enforce them (like row 33) |
| 66 | State-based check before priority | checked only at the end of some transitions: combat damage, land play, mana and activated abilities, and resolution (`game.ex` 498, 726, 919, 984, 2980) | checked after every applied action whenever one would apply, before anyone gets priority (rule 704.3), with the events `state_based_action_applied` then `state_based_actions_checked`, repeated pass by pass until none applies. Mana abilities, land plays, and activations no longer run their own check | an empty-library draw, zero life, or lethal damage takes effect at once |
| 67 | Walker inputs (test support, no old counterpart) | the task 2.4 walker gave every input its one lowest-ranked option (Decision 12) | a list input takes distinct options in rank order up to its maximum: an exact-count input fills to its count, and a subset input keeps options by rank, then tops up to its minimum. | list inputs need several distinct values |
| 68 | Lethally damaged commander | a commander that would die from damage made the state-based check fail, so combat damage could not be assigned and the game stopped | the commander stays on the battlefield with its damage, the check records `state_based_action_deferred` with `commander_replacement_required` and the designation, and every other state-based action still applies. `commander_replacement_required` and `library_card_not_found` stay deferral reasons and leave `RulesErrorCodes`, which no longer returns them | commander replacement choices are not ported; the game keeps going |
| 69 | Unreachable rules codes | `empty_library` and `target_missing` were listed in the rules error set | removed, because nothing returns them. An empty-library draw counts (row 26) and `draw_effect_failed` keeps `empty_library` as its event reason; a target that is gone defers with `target_missing` (rows 57, 59) | Decision 10 drops unreachable codes |
| 70 | Colorless mana choices | a choice ability's colorless option was offered, then refused with `invalid_mana_color` when chosen, so an ability whose only choice was colorless was listed but could never apply (`game.ex` 5887, 6095–6121, 6298–6299) | colorless is never offered: a choice lists only colored options, and an ability whose choices leave none is not listed (`ProductionChoices` in `GameState.Mana.cs`) | a listed action applies |

### 16. Validation and acceptance gates

| Gate | Pass condition |
| --- | --- |
| Spec | strict validation of this change and every main spec, `pnpm run check:openspec`, `--deltas-only` inspection, and an archive rehearsal in a throwaway worktree |
| Tests | every ported test passes, and the Test Mapping accounts for all 252 source tests (ported, made unrepresentable by type, or dropped with a reason) |
| Properties | the determinism and redaction properties pass for all 32 seeds |
| Code sets | the Decision 12 code-set tests pass |
| Purity and surface | the Decision 11 tests pass, including every probe and the vocabulary scan, with the `NotImplementedException` ban on |
| Performance | the Decision 13 budgets are met, with results in Implementation Evidence |
| Scenario map | every added requirement and scenario of both capabilities, and every scenario of the baseline requirements this child owns in full, names a passing test; the handed-off scenarios (Decision 1) are listed as handoffs |
| Full | the repository validation gate. `mix precommit` is not required, because no Phoenix file changes |
| Review | one combined plan review of this redirect (task 1.4), and an implementation review for each nontrivial slice until no material feedback remains |

### 17. Slices, ownership, and concurrency

The game module is large and its subsystems call each other, so `GameState` behavior is split into partial files by subsystem. Lanes stay independent through two mechanisms. The foundation owns the shared pieces. Stub files fix every cross-lane signature: methods whose bodies throw `NotImplementedException`, taken from a cross-lane call map that task 2.4 derives from the source's call graph and records in Implementation Evidence. Stubs are ordinary methods, never partial methods, because a partial method that returns a value needs an implementation (CS8795). Lanes replace bodies and never change signatures; a signature change goes through the orchestrator in a shared commit that every active lane rebases onto.

**File ownership and Source Map** (library paths under `src/backend/Grimoire.GameRules/`; tests mirror them under `tests/Grimoire.GameRules.Tests/`):

| Files | Owner | Ported from |
| --- | --- | --- |
| `Canonical/**` | orchestrator, tasks 2.1–2.2 | the `state_hash`, `Event.hash`, `SnapshotBundle.digest`, and `deterministic_shuffle` sites, replaced, not ported |
| `Engine/` state records, `Snapshots/` records, `Capabilities/` record shapes, `RulesContract.cs`, the manifests | orchestrator, task 2.3 | the value modules under `rules/`, `game.ex` struct and map fields, and `src/lib/grimoire/decks/playtest_adapter.ex` 81–108 for manifest fields |
| lane C entry-point stubs (`CardSnapshotNormalizer`, `CapabilityBundle.Build`, `CapabilityClassifier`, `CoverageGrouping`, `RulesetStructureParser`) | orchestrator creates them in task 2.3; lane C fills them | — |
| `Engine/RulesEngine.cs`, `Engine/RulesEngine.LegalActions.cs`, `Engine/GameState.Views.cs`, `Engine/GameState.Modifiers.cs`, `Engine/GameState.Shuffle.cs`, `Engine/Replay.cs`, `NewGame` | orchestrator, task 2.4 | `rules.ex` (composition at 76–100, replay at 335–342), and the view, modifier, and creation code in `game.ex` |
| `RulesErrorCodes.cs`, `CapabilitySchemaErrorCodes.cs`, `DeferredEffectReasons.cs` (created empty in task 2.3; lane C fills `CapabilitySchemaErrorCodes`, the orchestrator fills the other two, and lanes T, M, and R report new codes and reasons), `PublicSurface.txt`, `Grimoire.slnx`, both project files, the test project's `Directory.Packages.props`, the test-only reference, the architecture tests and probes, `Support/TestGames.cs`, `Support/TestCards.cs`, `Support/SeededWalker.cs`, this design's tables | orchestrator | — |
| `Scenarios/Scenario.cs` | orchestrator, task 3.4 | `rules/scenario.ex` |
| `Engine/RulesEngine.Boundary.cs`, `RulesEngine.LegalActions.Turn.cs`, `GameState.Setup.cs` (with mulligans), `GameState.Priority.cs` (with APNAP order), `GameState.Stack.cs`, `GameState.StateBasedActions.cs` | lane T | `rules.ex` 461–529 and the matching `game.ex` sections |
| `RulesEngine.LegalActions.Mana.cs`, `GameState.Mana.cs`, `ManaPayment.cs` (the mana pool and cost operations), `GameState.Lands.cs`, `GameState.Costs.cs`, `GameState.Casting.cs`, `GameState.Activation.cs` | lane M | `mana_pool.ex` and `cost.ex` (`ManaPayment.cs`), `cost_request.ex`, `activation_cost_request.ex`, and the matching `game.ex` sections |
| `RulesEngine.LegalActions.Resolution.cs`, `GameState.Resolution.cs`, `GameState.ResolutionEffects.cs`, `GameState.Targets.cs`, `GameState.Attachments.cs`, `GameState.Triggers.cs`, `GameState.Combat.cs` | lane R | `target.ex`, `target_requirement.ex`, the `game.ex` effect resolution (`GameState.ResolutionEffects.cs`), and the matching `game.ex` sections |
| everything else under `Snapshots/**`, `Capabilities/**`, and `Provenance/**` | lane C | the capability modules and providers, `card_snapshot_adapter.ex`, `ruleset_parser.ex`, and the coverage grouping sources |

Each lane owns its own test directory (Decision 12). Lanes report Test Mapping rows, Behavior Changes rows, and `PublicSurface.txt` additions to the orchestrator, who records them.

**Slices.**

- **Slice 1, plan approval:** the approved 2026-11-20 plan, then this redirect, reviewed and committed in task 1.4.
- **Slice 2, foundation (orchestrator, serial):** salvage and guards (2.1); `Canonical/**` (2.2); records, the empty code-set files, then a commit and the 5.5 notice (2.3); facade, `NewGame`, replay, views, modifiers, composition, code sets, stubs, test builders, and the walker skeleton (2.4); review, the frozen surface, a commit, and the 5.7 notice (2.5).
- **Slice 3:**
  - **Lane C** starts in a worktree at the task 2.3 commit and rebases onto the task 2.5 commit before integration.
  - **Lane T** starts at the task 2.5 commit.
  - The orchestrator integrates both, ports `Scenario`, and commits (3.4).
- **Slice 4:** lanes M and R start at the task 3.4 commit. The orchestrator integrates them, completes the walker's input filling, makes every ported test pass, turns on the `NotImplementedException` ban, and commits (4.3).
- **Slice 5, proof:** four lanes with disjoint test directories (`Properties/Determinism/`, `Properties/Redaction/`, `CodeSets/`, `Performance/`) use the walker read-only. The orchestrator completes the Test Mapping and Behavior Changes tables, obtains review, and commits.
- **Slice 6:** documentation and the full gate.
- **Slice 7:** verification and archive with normal sync.

The orchestrator owns every commit and every shared ledger. Only the orchestrator runs the repository validation gate. No step touches Compose, the `grimoire` Compose project, `grimoire-db-1`, or `grimoire_postgres-data`.

**Shared files.** This child follows the umbrella rule for shared files (umbrella design Decision 1): one active child edits such a file at a time, rebased on the current branch head first. It edits only `src/backend/Grimoire.slnx` and `tests/Grimoire.Server.Tests/Grimoire.Server.Tests.csproj` among shared files.

## Risks / Trade-offs

- **Behavior drifts unnoticed without an oracle.** The ported tests carry the old kernel's assertions, the walks add breadth, and the Test Mapping accounts for every source test. Deliberate drift is visible in Behavior Changes.
- **A guessable seed reveals libraries.** `StateHash` is public and covers the seed, so a viewer who knows the decklists and can guess a weak seed could replay the public actions, match the hash, and learn every library order. The library takes the seed as given; the caller that creates a game (`migrate-commander-playtesting`) must generate it with at least 128 bits from a cryptographic source and never let a player choose it.
- **A test is dropped too easily as "made unrepresentable".** Each such row names the type that prevents the case, and the slice review reads those rows.
- **Hidden ordering or culture semantics.** Ordinal-only comparison, stable sorts with explicit comparers, sorted collections from one factory, culture analyzers as errors, and the strengthened IL and source scans (Decision 11) guard them.
- **A hand-written canonical writer has an escaping or ordering bug.** The pinned vectors cover each rule, and the writer is small.
- **Cross-lane coupling.** Stubs fix signatures; tests blocked only by another lane's stub wait for integration.
- **Downstream churn.** 5.5 and 5.7 were planned against the term-based surface. Decision 1's commit-point table and the umbrella alignment in task 1.4 give their re-plans a fixed target, and `PublicSurface.txt` makes later changes explicit.
- **The walker misses rare paths.** The targeted ported tests cover them; the walker adds breadth, not completeness.
- **A lethally damaged commander stays in play.** Until commander replacement choices are ported, a commander that would die from damage stays on the battlefield with a `state_based_action_deferred` event (Behavior Change 68), instead of going to the command zone or graveyard at its owner's choice.
- **Haste is not modeled.** A creature with haste is still summoning sick. The capability schema accepts only the defender, flying, reach, and vigilance keywords, so a card with haste is classified unsupported rather than played wrong.

## Migration Plan

None at runtime. The change adds a library and a test project. Nothing references the library at runtime until 5.5 adds the server reference. Rolling back means reverting the commits.

## Open Decisions

None. The owner redirect of 2026-11-23 settles the hash, shuffle, and test strategy; the 2026-11-20 owner decision settles ruleset and banlist ownership; every other choice above is an orchestrator decision recorded with its reason.

## Test Mapping

The evidence table for Decision 12. Rows were added by tasks 2.3 to 4.3 and completed in task 5.5. Every source test has exactly one disposition, and a row may group several tests: 252 in all, from `rules_test.exs` (166), `capability_bundle_test.exs` (64), `capability_coverage_test.exs` (6), `card_snapshot_adapter_test.exs` (5), `rulesets_test.exs` (4), `contracts_test.exs` (3), `scenario_test.exs` (3), and the `decks_playtest_test.exs` grouping assertion (1).

| Source test (file:line) | .NET test | Disposition |
| --- | --- | --- |
| `contracts_test.exs:6` | `Engine/Foundation/FoundationRecordTests.CommanderFormatHasTheCommanderKeyAndNumbers` | ported |
| `contracts_test.exs:16` | `Snapshots/SnapshotContractTests.RulesetManifestCarriesProvenanceWithoutRulesText` | ported |
| `contracts_test.exs:35` | `Snapshots/SnapshotContractTests.DeckCommanderCarriesItsCardAndDesignation` | ported |
| `rules_test.exs:26` | `Engine/Foundation/GameViewTests.ViewsHideLibrariesAndOtherHandsButShowCounts`, `GameViewTests.ViewsAreDeterministicAndAnUnknownSeatSeesThePublicView`, `GameCreationTests.NewGameIsDeterministicForASeedAndShufflesBySeed` | ported |
| `rules_test.exs:59` | `Engine/Foundation/GameCreationTests.NewGameRequiresFourCommanderSeatsAndInitializesSetupBookkeeping`, `Engine/Turn/SetupTests.OnlyTheNextDeclarerMayKeepOrMulliganDuringSetup` | ported |
| `rules_test.exs:235` | `Engine/Foundation/GameCreationTests.AdvanceUntilChoiceKeepsFinishedGamesFinished` | ported |
| `rules_test.exs:509` | `Engine/Foundation/GameCreationTests.NewGameRejectsCommandersDuplicatedInLibraries` | ported |
| `rules_test.exs:244` | `Engine/Turn/TurnTests.DrawTakesTheDrawStepCardAndReplaysToTheSameState` | ported |
| `rules_test.exs:285` | `Engine/Turn/PriorityTests.PlayersWithoutPriorityCannotPassOrDraw` | ported |
| `rules_test.exs:318` | `Engine/Turn/BoundaryTests.ApplyLegalActionAcceptsOnlyTheSeatViewersCurrentActionIds` | ported |
| `rules_test.exs:340` | `Engine/Turn/BoundaryTests.ApplyLegalActionRejectsStaleStateHashes` | ported |
| `rules_test.exs:367` | `Engine/Turn/BoundaryTests.CallerArgumentsCannotOverrideTheLegalActionsIdentity` | ported (Behavior Change 6) |
| `rules_test.exs:419` | `Engine/Turn/TurnTests.CommanderGamesStartAtFortyLifeWithStableActionOrdering` | ported |
| `rules_test.exs:444` | `Engine/Turn/TurnTests.EmptyStackPriorityAdvancesThroughTheDrawStepIntoTheNextTurn` | ported |
| `rules_test.exs:522` | `Engine/Turn/PriorityTests.PriorityPassesInApnapOrderAndResolveTheStackLastInFirstOut` | ported |
| `rules_test.exs:588` | `Engine/Turn/PriorityTests.PriorityPassesSkipLostPlayersAndOtherActionsResetThePassStreak` | ported |
| `rules_test.exs:647` | `Engine/Turn/StateBasedActionTests.StateBasedActionsMovePriorityAwayFromLostPlayers` | ported |
| `rules_test.exs:683` | `Engine/Turn/StateBasedActionTests.StateBasedActionsMarkZeroLifePlayersAsLost` | ported (Behavior Change 13) |
| `rules_test.exs:699` | `Engine/Turn/StateBasedActionTests.StateBasedActionsMoveLethallyDamagedAndZeroToughnessCreatures` | ported |
| `rules_test.exs:770` | `Engine/Turn/StateBasedActionTests.ACommanderThatWouldDieStaysWithADeferralWhileOtherActionsApply` | ported (Behavior Change 68) |
| `rules_test.exs:2112` | `Engine/Turn/TurnTests.ManaPoolsEmptyWhenTheStepAdvances` | ported by lane T |
| `rules_test.exs:2664`, `:2714` | `Engine/Turn/TurnTests.NewTurnsUntapTheNewActivePlayersPermanents`, `StaticArtifactUntapEffectsUntapControllerArtifactsOnOtherPlayersTurns` | ported by lane T |
| `rules_test.exs:9606` | `Engine/Turn/SetupTests.CommanderMulligansBottomingAndTaxAreDeterministic` | ported |
| `rules_test.exs:9704`, `:9714`, `:9766` | `Engine/Turn/SetupTests.SetupClosesAfterEveryPlayerKeeps`, `SetupRejectsDuplicatePlayersAndKeepsByLostPlayers`, `MulligansStopBeforeAZeroCardOpeningHand` | ported |
| `rules_test.exs:1385`, `:1396`, `:1419` | `Engine/Mana/ManaPaymentTests.ManaCostPaymentSpendsColoredAndGenericManaDeterministically`, `RestrictedManaPaymentRequiresAMatchingSpendContext`, `MainPhaseLandPlayAndManaActivationFeedPayableCasting` | ported |
| `rules_test.exs:1666` | `Engine/Mana/ManaPaymentTests.RestrictedProducedManaGatesCastLegalityAndPayment`, `RestrictedProducedManaMakesOnlyMatchingCastsPayable` | ported |
| `rules_test.exs:1510`, `:1588` | `Engine/Mana/ManaAbilityTests.ManaAbilityActivationCostsGateLegalActionsAndSpendBeforeProduction`, `LifeCostManaAbilitiesApplyLifePaymentAndStateBasedLoss` | ported |
| `rules_test.exs:2153` | `Engine/Mana/ManaAbilityTests.CapabilityDerivedBasicLandsTapForManaOnceInTheCurrentTurn`, `TappedManaSourcesFailBeforeAnythingIsPaid` | ported (Behavior Change 45) |
| `rules_test.exs:2414`, `:2575` | `Engine/Mana/ManaAbilityTests.CapabilityDerivedLlanowarWastesProducesColorlessWithoutDamage`, `CapabilityDerivedLlanowarWastesDamageCanCausePlayerLoss` | ported |
| `rules_test.exs:2459`, `:2517` | `Engine/Mana/ManaAbilityTests.CapabilityDerivedPainLandsDealControllerDamageForColoredMana` (one theory) | ported |
| `rules_test.exs:3128`, `:3221`, `:3296`, `:3511` | `Engine/Mana/ManaAbilityTests.CommanderIdentityManaChoicesAreValidated`, `FiniteManaColorChoicesProduceExactlyOneSelectedColor`, `OpponentLandManaChoicesDeriveColorsFromSupportedOpponentLands`, `OpponentLandManaChoicesAreUnavailableWithoutColoredOpponentLandProduction` | ported (Behavior Change 41) |
| `rules_test.exs:2624` | `Engine/Mana/CastingTests.APermanentSpellMarkedEntersTappedResolvesTapped` | ported |
| `rules_test.exs:2788` | `Engine/Mana/CastingTests.CapabilityDerivedUnwindingClockResolvesWithItsStaticUntap` | ported (the untap step is `TurnTests.StaticArtifactUntapEffects…`) |
| `rules_test.exs:2980` | `Engine/Mana/ActivationTests.CapabilityDerivedVoltaicKeyHandlesAlreadyUntappedAndIllegalResolutionTargets` | ported |
| `rules_test.exs:4995` | `Engine/Mana/LandPlayTests.CapabilityDerivedBojukaBogCanTargetAnEmptyGraveyard` | ported |
| `rules_test.exs:3589` | `Engine/Mana/ManaAbilityTests.CreatureTapManaAbilitiesRespectSummoningSickness` | ported; the test card's haste keyword is dropped, because haste is not modeled (Risks) |
| `rules_test.exs:3669`, `:3933`, `:8208` | `Engine/Mana/ManaAbilityTests.CapabilityDerivedElvishMysticCannotTapOnTheTurnItResolves`, `CapabilityDerivedFilterLandPaysColoredActivationCostAndProducesSelectedPair`, `NoncreatureTapManaSourcesIgnoreSummoningSicknessMetadata` | ported |
| `rules_test.exs:3707`, `:3883` | `Engine/Mana/ManaAbilityTests.CapabilityDerivedNoMaximumHandSizeSourcesTapForColorless` (one theory) | ported |
| `rules_test.exs:3764`, `:3823` | `Engine/Mana/ManaAbilityTests.CapabilityDerivedTalismanOfHierarchyDamagesOnlyForColoredMana` (one theory) | ported |
| `rules_test.exs:6380`, `:6429` | `Engine/Mana/ManaAbilityTests.CapabilityDerivedTempleOfTheFalseGodNeedsFiveLands` (one theory) | ported |
| `rules_test.exs:1739`, `:1824`, `:1930`, `:2025` | `Engine/Mana/CostReducerTests.StaticArtifactCostReducersGateCastLegalityAndPayment`, `StaticAuraCostReducersGateCastLegalityAndPayment`, `CapabilityDerivedEnthusiasticMechanautFliesAndReducesArtifactSpells`, `CapabilityDerivedTranscendentEnvoyFliesAndReducesAuraSpells` | ported |
| `rules_test.exs:2191` | `Engine/Mana/LandPlayTests.LandsWithEnteredTappedMetadataEnterTappedAndCannotActivateImmediately` | ported |
| `rules_test.exs:2238`, `:2325` | `Engine/Mana/LandPlayTests.CapabilityDerivedTypedTappedDualsEnterTappedAndLaterProduceSelectedMana` (one theory) | ported |
| `rules_test.exs:3054` | `Engine/Mana/LandPlayTests.SorcerySpeedSpellsAndLandPlaysRequireEmptyStackMainPhase`, `LandPlayWindowRequiresTheActivePlayersEmptyStackMainPhaseOncePerTurn` | ported (Behavior Change 46) |
| `rules_test.exs:4007`, `:4059` | `Engine/Mana/LandPlayTests.CapabilityDerivedCheckLandEntersTappedWithoutAControllerSubtypeLand`, `CapabilityDerivedCheckLandEntersUntappedWithOwnBasicSubtypeLand` | ported (Behavior Change 41) |
| `rules_test.exs:4123`, `:4149` | `Engine/Mana/LandPlayTests.CapabilityDerivedCheckLandCountsOnlyOwnSubtypeLands` (one theory) | ported |
| `rules_test.exs:4175` | `Engine/Mana/LandPlayTests.CapabilityDerivedRevealLandExposesRevealInputAndEntersUntappedWhenRevealed` | ported |
| `rules_test.exs:4281` | `Engine/Mana/LandPlayTests.CapabilityDerivedRevealLandEntersTappedWithoutARevealAndRejectsInvalidReveals` | ported (Behavior Change 48) |
| `rules_test.exs:4330`, `:4387`, `:4490` | `Engine/Mana/LandPlayTests.CapabilityDerivedShockLandEntersTappedByDefaultAndRejectsInvalidPayLifeInput`, `CapabilityDerivedShockLandCanPayLifeToEnterUntapped`, `OrdinaryLandPlayRejectsUnexpectedRevealArgs` | ported |
| `rules_test.exs:5199` | `Engine/Mana/LandPlayTests.CapabilityDerivedBasicCountDualLandEntersTappedWithFewerThanTwoOwnBasicLands` | ported |
| `rules_test.exs:5259`, `:5399` | `Engine/Mana/LandPlayTests.CapabilityDerivedBasicCountDualLandEntersUntappedWithTwoOwnBasicLands` (one theory) | ported |
| `rules_test.exs:5331`, `:5365` | `Engine/Mana/LandPlayTests.CapabilityDerivedBasicCountDualLandIgnoresOpponentBasicsAndOwnNonbasics` (one theory) | ported |
| `rules_test.exs:5473`, `:5534`, `:5609` | `Engine/Mana/LandPlayTests.CapabilityDerivedSlowLandEntersTappedWithFewerThanTwoOtherOwnLands`, `CapabilityDerivedSlowLandEntersUntappedWithTwoOwnOtherLands`, `CapabilityDerivedSlowLandIgnoresOpponentLands` | ported |
| `rules_test.exs:5643`, `:5704`, `:5776`, `:5807` | `Engine/Mana/LandPlayTests.CapabilityDerivedTurbulentLandEntersTappedBelowEightOpponentLands`, `CapabilityDerivedTurbulentLandEntersUntappedAtEightOpponentLands`, `CapabilityDerivedTurbulentLandIgnoresControllerLands`, `CapabilityDerivedTurbulentLandCountsOpponentLandsCollectively` | ported |
| `rules_test.exs:5839` | `Engine/Mana/LandPlayTests.CapabilityDerivedArtifactBridgeEntersTappedAndProducesMana`, `Engine/Resolution/TargetTests.DestroyingAnIndestructiblePermanentIsPreventedAndRecorded` | ported; the surviving-destroy half uses a test creature |
| `rules_test.exs:2879` | `Engine/Mana/ActivationTests.CapabilityDerivedVoltaicKeyTargetsAnArtifact` | ported, except the public view's stack targets (Behavior Change 15) |
| `rules_test.exs:4687` | `Engine/Mana/ActivationTests.CapabilityDerivedCampusLandEntersTappedAndCanActivatePaidScry` | ported (Behavior Change 58) |
| `rules_test.exs:5034` | `Engine/Mana/ActivationTests.CapabilityDerivedCyclingLandCanBeCycledFromHand` | ported |
| `rules_test.exs:5110` | `Engine/Mana/ActivationTests.CapabilityDerivedCyclingLandDoesNotExposeHandCyclingFromBattlefield`, `HandActivationsCheckTheSourceZoneAndItsCosts` | ported (Behavior Change 45) |
| `rules_test.exs:5946`, `:6043` | `Engine/Mana/ActivationTests.CapabilityDerivedTerramorphicExpanseSacrificesToSearchABasicLand`, `CapabilityDerivedSakuraTribeElderSacrificesToSearchABasicLand` | ported (Behavior Change 52) |
| `rules_test.exs:6217`, `:6267` | `Engine/Mana/ActivationTests.CapabilityDerivedFabledPassageUntapsTheFetchedLandOnlyAtFourLands` (one theory) | ported (Behavior Change 52) |
| `rules_test.exs:6317` | `Engine/Mana/ActivationTests.CapabilityDerivedFloodedStrandPaysLifeAndSearchesPlainsOrIslandLands` | ported (Behavior Change 52) |
| `rules_test.exs:8050`, `:8110`, `:8137` | `Engine/Mana/ActivationTests.CapabilityDerivedWarRoomPaysCommanderColorIdentityLifeCost`, `CapabilityDerivedWarRoomRejectsDynamicLifeCostWhenLifeIsInsufficient`, `CapabilityDerivedWarRoomSupportsZeroAndExactLethalDynamicLifeCosts` | ported |
| `rules_test.exs:6132` | `Engine/Mana/CastingTests.CapabilityDerivedNaturesLoreCastsWithAnExplicitForestChoice` | ported |
| `rules_test.exs:8256`, `:8349`, `:8424` | `Engine/Mana/CastingTests.CommanderCastsFromCommandZoneUseLegalActionsAndIncreaseTax`, `CommanderTaxIsPayableOnSubsequentCommandZoneCasts`, `ArtifactCommanderCastsApplyCommanderTaxBeforeArtifactCostReducers` | ported |
| `rules_test.exs:8505` | `Engine/Mana/CastingTests.CommandZoneCastsAreLimitedToOwnSupportedCommanderPermanents`, `CommandZoneCastabilityNeedsAnOwnedDesignatedPermanentCommander` | ported |
| `rules_test.exs:4516`, `:4593` | `Engine/Resolution/TriggerTests.ScryTriggersOfferAKeepOrBottomChoiceToTheirController` | ported with a test trigger in place of the Temple (Behavior Change 58); the Temple's capability is covered by `Capabilities/CapabilityProviderTests` and entering tapped by the land-play tests |
| `rules_test.exs:4640`, `:4836` | `Engine/Resolution/TriggerTests.ScryWithAnEmptyLibraryAsksForNoChoice` | ported with a test trigger in place of the Temple and Campus |
| `rules_test.exs:4893` | `Engine/Resolution/TriggerTests.ExileGraveyardTriggersRequireATargetPlayerChoice` | ported with a test trigger in place of Bojuka Bog |
| `rules_test.exs:5153` | `Engine/Resolution/SpellEffectTests.EffectDrawsFromAnEmptyLibraryMakeThePlayerLoseBeforeAnyoneGetsPriority` | ported (Behavior Change 55); a draw spell stands in for the cycling land |
| `rules_test.exs:87` | `Engine/Resolution/TriggerTests.CapabilitiesDriveNoTargetSpellEffects` | ported |
| `rules_test.exs:124` | `Engine/Resolution/TriggerTests.EntersTheBattlefieldDrawTriggersResolveWithoutMovingTheirSource`, `EntersTriggersStackWithTheFirstTriggerOnTop` | ported |
| `rules_test.exs:185` | `Engine/Resolution/TriggerTests.UnmodeledEntersTriggersDoNotCreateStackItems` | ported (Behavior Change 65); the malformed metadata is unrepresentable by `TriggeredAbility` and `DrawCardsEffect`, and triggers the engine cannot resolve stand in |
| `rules_test.exs:805`, `:855`, `:907`, `:931` | `Engine/Resolution/AttachmentTests.AttachAndDetachAreDeterministicAndPublicOnBattlefieldObjects`, `AttachmentRelationsAreClearedOutsideTheBattlefield`, `PermanentAttachmentHostsAcceptLands`, `AttachRejectsHiddenIllegalUnmarkedAndSelfAttachments` | ported |
| `rules_test.exs:960`, `:1010` | `Engine/Resolution/AttachmentTests.StateBasedActionsDetachAttachmentsWhoseHostsLeave`, `StateBasedActionsDetachSurvivingAttachmentsAfterAPlayerLossRemovesTheirHosts` | ported |
| `rules_test.exs:1047` | `Engine/Resolution/AttachmentTests.StateBasedActionsPutAurasIntoTheGraveyardWhenTheirHostsLeave`, `StateBasedActionsPutUnattachedAurasIntoTheGraveyardAndCleanUpUnmodeledAttachments` | ported |
| `rules_test.exs:1095`, `:1146`, `:1189` | `Engine/Resolution/AttachmentTests.DestroySpellResolutionAppliesAttachmentCleanupBeforePriorityResumes`, `AttachedModifiersDeriveTheHostsPublicCharacteristicsWithoutChangingItsState`, `PublicViewsKeepUnmodifiedCreatures` | ported |
| `rules_test.exs:1212` | `Engine/Resolution/AttachmentTests.ModifiersOutsideTheModeledShapeAreIgnoredSafely` | ported (Behavior Change 65); missing deltas and unknown conditions are unrepresentable by `PowerToughnessModifierEffect` and `KeywordModifierEffect`, and modifiers outside the modeled shape stand in |
| `rules_test.exs:1260`, `:1291`, `:1338` | `Engine/Resolution/AttachmentTests.CombatDamageUsesAttachedPowerModifiers`, `AttachedKeywordModifiersAffectCombatLegality`, `StateBasedActionsUseAttachedToughnessModifiers` | ported |
| `rules_test.exs:6474` | `Engine/Resolution/SpellEffectTests.ChainReactionCountsCreaturesAtResolutionAndSweepsThem` | ported |
| `rules_test.exs:6533`, `:6625` | `Engine/Resolution/SpellEffectTests.FumigateDestroysCreaturesAndGainsLifePerCreatureDestroyed`, `FumigateDefersInsteadOfDestroyingACommander` | ported (Behavior Change 56) |
| `rules_test.exs:6683`, `:6782` | `Engine/Resolution/SpellEffectTests.WindsOfRathDestroysOnlyUnenchantedCreatures`, `WindsOfRathDefersOnlyForAffectedCommanders` | ported (Behavior Change 56) |
| `rules_test.exs:6900`, `:6964` | `Engine/Resolution/SpellEffectTests.FractureDestroysOnlyArtifactEnchantmentOrPlaneswalkerTargets`, `FractureRechecksTheTargetKindAtResolution` | ported |
| `rules_test.exs:7029`, `:7091`, `:7161` | `Engine/Resolution/SpellEffectTests.InfernalGraspDestroysACreatureAndLosesLife`, `InfernalGraspSkipsTheLifeLossWhenTheTargetBecomesIllegal`, `InfernalGraspDefersInsteadOfDestroyingACommander` | ported (Behavior Change 56) |
| `rules_test.exs:7211`, `:7272`, `:7322`, `:7381`, `:7449` | `Engine/Resolution/SpellEffectTests.SwordsToPlowsharesExilesACreatureAndItsControllerGainsLifeEqualToItsPower`, `SwordsToPlowsharesExilesIndestructibleCreatures`, `SwordsToPlowsharesAppliesAuraCleanupBeforePriorityResumes`, `SwordsToPlowsharesRechecksTheTargetKindAtResolution`, `SwordsToPlowsharesDefersInsteadOfExilingACommander` | ported (Behavior Change 56) |
| `rules_test.exs:7498`, `:7566`, `:7633` | `Engine/Resolution/SpellEffectTests.AnguishedUnmakingExilesANonlandPermanentAndLosesLife`, `AnguishedUnmakingRechecksTheNonlandTargetAtResolution`, `AnguishedUnmakingDefersInsteadOfExilingACommander` | ported (Behavior Change 56) |
| `rules_test.exs:7687` | `Engine/Resolution/SpellEffectTests.NightsWhisperDrawsTwoCardsAndLosesLife` | ported |
| `rules_test.exs:7780` | `Engine/Resolution/SpellEffectTests.SecretRendezvousTargetsAnOpponentAndBothPlayersDraw`, `CastTargetTests.SecretRendezvousTargetsOnlyOpponentsAndBothPlayersDraw` | ported |
| `rules_test.exs:7852` | `Engine/Resolution/SpellEffectTests.SecretRendezvousDefersEveryDrawWhenTheTargetOpponentIsIllegal` | ported |
| `rules_test.exs:7901`, `:8001` | `Engine/Resolution/SpellEffectTests.StrokeOfGeniusDrawsXCardsForTheTargetPlayer`, `StrokeOfGeniusDefersTheDrawWhenTheTargetPlayerIsIllegal` | ported |
| `rules_test.exs:8569` | `Engine/Resolution/TargetTests.DestroyAndDamageSpellsOfferTheirLegalTargets`, `CastTargetTests.TargetedSpellsOfferOneCastPerLegalTargetAndRejectAnyOther` | ported |
| `rules_test.exs:8637` | `Engine/Resolution/TargetTests.TargetIdentityIsTypedAndAForgedTargetTypeNeverResolves`, `CastTargetTests.CastTargetsAreCheckedForShapeTypeAndCount` | ported |
| `rules_test.exs:8688` | `Engine/Resolution/TargetTests.CounterspellTargetsAStackSpellAndMovesItToTheGraveyard`, `CastTargetTests.CounterspellIsOfferedAgainstTheSpellOnTheStack` | ported (Behavior Change 59) |
| `rules_test.exs:8739`, `:8956` | `Engine/Resolution/TargetTests.TargetedEffectsRecheckTargetLegalityAtResolution`, `CounterspellRechecksItsStackTargetAtResolution` | ported |
| `rules_test.exs:8785`, `:8850`, `:8903` | `Engine/Resolution/TargetTests.AuraSpellsTargetCreaturesAndResolveAttachedWithStaticModifiers`, `AuraSpellsGoToTheGraveyardWhenTheirCreatureTargetIsGone`, `AuraResolutionAppliesStateBasedActionsBeforePriorityResumes` | ported |
| `rules_test.exs:9013` | `Engine/Resolution/TargetTests.CounterspellCannotBypassTheCommanderReplacementForACommanderSpell` | ported (Behavior Change 56) |
| `rules_test.exs:9068`, `:9170` | `Engine/Resolution/TargetTests.DamageEffectsApplyStateBasedActionsBeforePriorityResumes`, `IndestructibleCreaturesSurviveLethalDamageButNotZeroToughness` | ported |
| `rules_test.exs:9236` | `Engine/Resolution/CombatTests.LethalCommanderCombatDamageLeavesTheCommanderInPlaceWithADeferral` | ported (Behavior Change 68) |
| `rules_test.exs:9263` | `Engine/Resolution/CombatTests.CombatCanBeDrivenThroughLegalActionsFromTheMainPhase`, `CombatLegalActionsDeclareAttackersBlockersAndDamage` | ported (Behavior Change 63) |
| `rules_test.exs:9344`, `:9404`, `:9443`, `:9480` | `Engine/Resolution/CombatTests.CombatLegalActionsAcceptBatchBlockerAssignments`, `FlyingAttackersNeedFlyingOrReachBlockers`, `DefendersCannotAttackAndVigilantAttackersStayUntapped`, `UnblockedCommanderDamageCountsAndTwentyOneDamageLoses` | ported |
| `rules_test.exs:9517`, `:9549` | `Engine/Resolution/CombatTests.BlockersExchangeDamageAndLethalCreaturesGoToGraveyards`, `CombatDamageStaysSimultaneousWhenCommanderDamageCausesALoss` | ported (Behavior Change 60) |
| `rules_test.exs:9576` | `Engine/Resolution/CombatTests.CombatRejectsSelfAttacksAndMultipleBlockers` | ported |
| `card_snapshot_adapter_test.exs:9`, `:44`, `:88`, `:136`, `:155` | `Snapshots/CardSnapshotNormalizerTests.NormalizesABasicLandIntoASupportedSnapshotAndCapability`, `MarksALegendaryCreatureCommanderEligibleButUnsupported`, `PreservesNormalizedPerFaceRulesText`, `KeepsAMissingTypeLineExplicit`, `KeepsUnknownBasicLandManaExplicit` | ported |
| `capability_coverage_test.exs:7`, `:39`, `:61`, `:86`, `:112`, `:149` | `Capabilities/CapabilityCoverageTests.ClassifiesModalFaceTextWithoutChangingSupport`, `ClassifiesCountersProliferateStationTokensAndChoices`, `ClassifiesNonbasicManaReplacementSearchShuffleAndDraw`, `ClassifiesGoadVotingStaticModifiersAndNonTapActivatedAbilities`, `ClassifiesAttachmentSubtypesAndVehiclesAsBlockedMechanics`, `KeepsCatalogDataBlockersExplicit` | ported |
| `decks_playtest_test.exs:242` | `Capabilities/CapabilityCoverageTests.GroupsUnsupportedCardsByMechanicRequirement` | ported |
| `rulesets_test.exs:16`, `:42`, `:55`, `:77` | `Provenance/RulesetStructureParserTests.ParsesStructuralEntriesWithoutRuleBodies`, `ComputesEachEntryDigestFromItsTrimmedLine`, `ParsesTheSameStructureAcrossLineBreakStyles`, `RejectsTextWithNoRuleEntries` | parser ported; persistence assertions go to 5.7 |
| `capability_bundle_test.exs:11`, `:31`, `:1264`, `:1330`, `:1390`, `:1451` | `Capabilities/CapabilityProviderTests.BuildIncludesHandAuthoredInitialCapabilitiesWhenRequested`, `BuildIncludesSelectedManaSourceCapabilities`, `BuildIncludesFetchLandCapabilities`, `BuildIncludesShockLandCapabilities`, `BuildIncludesForestSearchSpellCapabilities`, `BuildIncludesSakuraTribeElderBasicLandSearcher` | ported |
| `capability_bundle_test.exs:1544`, `:1598`, `:1653`, `:1728`, `:1799`, `:1871`, `:1955` | `Capabilities/CapabilityProviderTests.BuildIncludesChainReactionCapabilities`, `BuildIncludesFumigateSweeperCapabilities`, `BuildIncludesWindsOfRathConditionalSweeperCapabilities`, `BuildIncludesFractureTargetedRemovalCapabilities`, `BuildIncludesInfernalGraspDestroyAndLifeLossCapabilities`, `BuildIncludesSwordsToPlowsharesExileAndLifeGainCapabilities`, `BuildIncludesAnguishedUnmakingExileAndLifeLossCapabilities` | ported |
| `capability_bundle_test.exs:2035`, `:2104`, `:2184`, `:2263`, `:2327`, `:2416`, `:2507`, `:2583` | `Capabilities/CapabilityProviderTests.BuildIncludesNightsWhisperDrawAndLifeLossCapabilities`, `BuildIncludesSecretRendezvousTargetOpponentDrawCapabilities`, `BuildIncludesStrokeOfGeniusXTargetPlayerDrawCapabilities`, `BuildIncludesEtheriumSculptorCostReducerCapabilities`, `BuildIncludesEnthusiasticMechanautCostReducerCapabilities`, `BuildIncludesTranscendentEnvoyCostReducerCapabilities`, `BuildIncludesUnwindingClockStaticUntapCapabilities`, `BuildIncludesVoltaicKeyTargetedUntapCapabilities` | ported |
| `capability_bundle_test.exs:2647`, `:2691`, `:2752`, `:2803` | `Capabilities/CapabilityProviderTests.BuildIncludesOrdinaryTextlessPermanentCapabilities`, `BuildIncludesCombatKeywordCreatureCapabilities`, `BuildIncludesSimpleAuraCapabilities`, `BuildIncludesSelfEntersDrawTriggerCapabilities` | ported |
| `capability_bundle_test.exs:2857`, `:2917`, `:2982`, `:3044` | `Capabilities/CapabilityProviderTests.EntersDrawProviderRejectsMixedOrUnsupportedTriggerText`, `SimpleAuraProviderRejectsAttachmentsWithExtraText`, `CombatKeywordProviderRejectsUnsupportedKeywordsAndExtraText`, `OrdinaryPermanentProviderRejectsUnmodeledPermanentShapes` | ported |
| `capability_bundle_test.exs:3166`, `:3186`, `:3201`, `:3210`, `:3236`, `:3254`, `:3272`, `:3292` | `Capabilities/CapabilityProviderTests.BuildIncludesTargetedInitialCapabilities`, `BuildKeepsNonAuthoredCardsUnsupportedInsteadOfGuessing`, `BuildKeepsInitialCapabilitiesOptIn`, `BuildUsesInjectedProvidersOnlyWhenOptedIn`, `BuildValidatesProviderAuthoredCapabilities`, `BuildKeepsProviderConflictsUnsupportedInsteadOfPickingAWinner`, `BuildKeepsProviderIdentityMismatchesUnsupportedForTheOriginalSnapshot`, `BuildDoesNotUpgradeMalformedExactNameSnapshots` | ported |
| `capability_bundle_test.exs:3307`, `:3410`, `:3435`, `:3487`, `:3514`, `:3528` | `Capabilities/CapabilitySchemaTests.ValidatesCurrentlyExecutableAbilityAndEffectShapes`, `ValidatesCostReductionEffectsAsClosedExecutableShapes`, `ValidatesTopLevelLibrarySearchEffectsAsClosedForestSearchSpellShapes`, `ValidatesStaticArtifactUntapEffectsAsClosedExecutableShapes`, `ValidatesNoMaximumHandSizeEffectsAsClosedExecutableShapes`, `ValidatesDynamicDamageEffectsAsClosedExecutableShapes` | ported; the per-index cases at lines 3420, 3424, 3497, 3520, and 3538 are unrepresentable (Behavior Change 33) |
| `capability_bundle_test.exs:3551`, `:3593`, `:3653`, `:3685`, `:3702` | `Capabilities/CapabilitySchemaTests.ValidatesSelfEnterDrawTriggeredAbilitiesAsClosedExecutableShapes`, `ValidatesScryEffectsAsClosedScryOneShapes`, `ValidatesGraveyardExileEffectsAsClosedTargetPlayerShapes`, `ValidatesCombatKeywordAbilitiesAsClosedExecutableShapes`, `FromCapabilitiesDowngradesInvalidSupportedAbilityAndEffectShapes` | ported; the per-index cases at lines 3580, 3609, 3621, 3632, 3638, 3669, 3674, and 3692 are unrepresentable (Behavior Change 33); a typed stand-in replaces line 3707 |
| `capability_bundle_test.exs:3725`, `:3821`, `:3853`, `:3995` | `Capabilities/CapabilitySchemaTests.ValidatesMinimalContinuousModifiersAsClosedExecutableShapes`, `FromCapabilitiesDowngradesInvalidAttachmentAndModifierRecords`, `ValidatesSupportedManaAbilitiesAsClosedExecutableShapes`, `ValidatesSupportedActivatedAbilitiesAsClosedExecutableShapes` | ported; the per-index cases at lines 3733, 3783, 3829, 3830, 3864, 3875, 3882, 3969, 4028, 4032, and 4059 are unrepresentable (Behavior Change 33) |
| `capability_bundle_test.exs:4185`, `:4234`, `:4265`, `:4315`, `:4355`, `:4488` | `Capabilities/CapabilitySchemaTests.ValidatesUntapEffectsAsArtifactTargetOnlyShapes`, `ValidatesSupportedEffectsAsClosedExecutableShapes`, `ValidatesTargetOpponentDrawEffectsAsClosedExecutableShapes`, `RejectsXTargetPlayerDrawEffectsInsideAbilityContexts`, `ValidatesConditionalTappedEntryEffectsAsClosedExecutableShapes`, `ValidatesPayLifeTappedEntryEffectsAsClosedExecutableShapes` | ported; the per-index cases at lines 4218, 4223, 4242–4248, 4401, 4406, 4410, 4415, 4419, 4424, 4428, 4438, 4507, and 4508 are unrepresentable (Behavior Change 33) |
| `capability_bundle_test.exs:4523`, `:4537`, `:4560`, `:4610`, `:4644`, `:4665` | `Capabilities/CapabilitySchemaTests.RequiresRegenerationMarkerForUnenchantedCreatureSweepers`, `ValidatesTargetedDestroyTargetKindsAsClosedExecutableShapes`, `ValidatesTargetedExileTargetKindsAndLifeGainRiderAsClosedExecutableShapes`, `ValidatesControllerLifeLossEffectsAsClosedExecutableShapes`, `FromCapabilitiesDowngradesSupportedShapesTheEngineCannotExecute`, `FromCapabilitiesLeavesUnsupportedRecordsVisibleWithoutSchemaValidation` | ported; the per-index cases at lines 4593 and 4632 are unrepresentable (Behavior Change 33); typed stand-ins replace lines 4650 and 4670 |
| `scenario_test.exs:16` | `Scenarios/ScenarioTests.RunReturnsADeterministicReplayVerifiedSummary` | ported (Behavior Change 4) |
| `scenario_test.exs:43` | `Scenarios/ScenarioTests.RunReportsAFailingScriptedActionByItsIdentity` | ported (Behavior Change 39) |
| `scenario_test.exs:55` | `Scenarios/ScenarioTests.AScenarioWithOnlyItsRequiredInputsRunsAndVerifiesItsReplay` | ported |

## Scenario Map

The task 7.1 evidence: each scenario this change must prove, and the tests that assert its THEN clause. It covers every scenario of the added requirements of both capabilities and every scenario of the five baseline requirements this change owns in full (Decision 1). Tests are named `Folder/Class.Method` under `tests/Grimoire.GameRules.Tests/`; a `Grimoire.Server.Tests/` prefix names a test in that project. A class named once in a cell is not repeated for its other methods. Tests marked "added in 7.1" were written by task 7.1 because no existing test asserted the THEN clause. The performance tests are explicit facts that run only through the Decision 13 command.

**Added `mtg-rules-capabilities` requirements (30 scenarios).**

| Capability | Requirement | Scenario | .NET Tests |
| --- | --- | --- | --- |
| `mtg-rules-capabilities` | Canonical State Hash And Seeded Shuffle | Encode the pinned sample values | `Canonical/CanonicalFormatVectorTests.EscapesOnlyQuoteBackslashAndControlCharacters`, `WritesNonAsciiTextAsRawUtf8`, `WritesIntegersAsSignedDecimalIncludingBoundaries`, `WritesNullBooleansAndNestedLists`, `OrdersKeyedEntriesByOrdinalNotCulture`, `WritesAMapOfListsOfMaps`, `WritesInstantsAsUtcWithSevenFractionalDigits`, `WritesDatesAsYearMonthDay` |
| `mtg-rules-capabilities` | Canonical State Hash And Seeded Shuffle | A state-based loss finishes the game | `Engine/Turn/BoundaryTests.AStateBasedLossThatFinishesTheGameChangesTheStateHash` |
| `mtg-rules-capabilities` | Canonical State Hash And Seeded Shuffle | A caller builds a map with a duplicate nested key | `Canonical/CanonicalFormatVectorTests.RefusesADuplicateKeyInANestedMap` |
| `mtg-rules-capabilities` | Canonical State Hash And Seeded Shuffle | A memoized hash is compared with a fresh one | `Engine/Foundation/FoundationRecordTests.StateHashIsMemoizedPerInstanceAndRecomputedForACopy`; `Engine/Foundation/ReplayAndMemoTests.StateHashReadAfterACopyMatchesAFreshComputation`; `Properties/Determinism/StateHashMemoTests.TheMemoizedStateHashEqualsAFreshComputationOnACopy` |
| `mtg-rules-capabilities` | Canonical State Hash And Seeded Shuffle | Two instants name the same moment with different offsets | `Snapshots/SnapshotContractTests.BundleDigestIgnoresTheOffsetOfAnEqualInstant`, `BuildingABundleTwiceWithTheSameInputsAndBuildTimeGivesTheSameDigest`; `Canonical/CanonicalFormatVectorTests.WritesInstantsAsUtcWithSevenFractionalDigits` |
| `mtg-rules-capabilities` | Canonical State Hash And Seeded Shuffle | A library is shuffled | `Canonical/SeededRankAndChainTests.ShufflesByRankForTheSeedScopeAndPlayer`, `NamesTheMulliganAndSearchScopes`; `Engine/Foundation/GameCreationTests.CreationAndMulligansOrderEachLibraryByAscendingShuffleRankForTheirScope` (added in 7.1); `Engine/Mana/CastingTests.ASearchSpellWithNoMatchingCardFindsNothingAndStillShuffles` |
| `mtg-rules-capabilities` | Canonical State Hash And Seeded Shuffle | A caller hashes under a reserved domain tag | `Canonical/CanonicalFormatVectorTests.RefusesReservedAndEmptyDomainTags` |
| `mtg-rules-capabilities` | Behavioral Test Specification | The same seed and actions run twice | `Properties/Determinism/RepeatedWalkTests.TheSameSeedAndActionsGiveEqualCanonicalStateEventsAndHash` |
| `mtg-rules-capabilities` | Behavioral Test Specification | A walk is replayed | `Properties/Determinism/WalkLogReplayTests.ReplayingTheWalkLogThroughTheBoundaryReproducesEveryHashAndEvent`, `WalksRunTheirFullLengthThroughTheBoundary` |
| `mtg-rules-capabilities` | Behavioral Test Specification | Every listed legal action is applied | `Properties/Determinism/LegalActionApplicationTests.EveryListedLegalActionAppliesApartFromReviewedExceptions`, `EveryReviewedExceptionIsObservedByAWalk` |
| `mtg-rules-capabilities` | Behavioral Test Specification | A forged or stale request reaches the boundary | `Properties/Determinism/BoundaryRejectionTests.ForgedIdentifiersStaleHashesAndOtherViewersAreRejected`; `Engine/Turn/BoundaryTests.TheBoundaryChecksTheViewerThenTheHashThenTheActionId` |
| `mtg-rules-capabilities` | Behavioral Test Specification | A rules change alters behavior | `Canonical/CanonicalFormatVectorTests` and `Canonical/SeededRankAndChainTests` (every vector is built from canonical values, ranks, or appended events, and none calls a rules transition); the behavior tests listed in Test Mapping |
| `mtg-rules-capabilities` | Target Replay And Kernel Contract Versioning | Replay with the matching bundle | `Engine/Foundation/ReplayAndMemoTests.ReplayWithoutActionsReproducesTheCreatedGame`; `Properties/Determinism/TrustedReplayTests.TheWalkBoundAsATrustedReplayReproducesTheGame` |
| `mtg-rules-capabilities` | Target Replay And Kernel Contract Versioning | Replay with a different bundle | `Engine/Foundation/ReplayAndMemoTests.ReplayRejectsADifferentSnapshotBeforeCreatingTheGame` |
| `mtg-rules-capabilities` | Target Replay And Kernel Contract Versioning | Replay reaches a failing action | `Engine/Foundation/ReplayAndMemoTests.ReplayStopsAtTheFirstFailingActionAndAppliesNoLaterAction` (added in 7.1), `ReplayReportsTheIndexOfTheFirstFailingAction`, `ReplayRejectsANullActionWithItsIndex` |
| `mtg-rules-capabilities` | Target Replay And Kernel Contract Versioning | A replay was recorded under another engine version | `Snapshots/SnapshotContractTests.BundleDigestHashesTheEngineVersionAndShuffleAlgorithm`; `Engine/Foundation/ReplayAndMemoTests.ReplayRejectsADifferentSnapshotBeforeCreatingTheGame` |
| `mtg-rules-capabilities` | Target Replay And Kernel Contract Versioning | A canonical-form change is made | `Canonical/CanonicalFormatVectorTests` (pinned bytes and hashes); `Engine/Foundation/FoundationRecordTests.ContractNamesTheHashEngineShuffleAndSchemaVersions` |
| `mtg-rules-capabilities` | Target Viewer Redaction Proof | A seat views the table | `Engine/Foundation/GameViewTests.ViewsHideLibrariesAndOtherHandsButShowCounts`; `Properties/Redaction/RedactionWalkTests.RedactionHoldsAtEveryWalkCheckpoint`; `Properties/Redaction/RedactionScenarioTests` (all four scenarios) |
| `mtg-rules-capabilities` | Target Viewer Redaction Proof | A public or unknown viewer views the table | `Engine/Foundation/GameViewTests.ViewsHideLibrariesAndOtherHandsButShowCounts`, `ViewsAreDeterministicAndAnUnknownSeatSeesThePublicView`; `Properties/Redaction/RedactionWalkTests.RedactionHoldsAtEveryWalkCheckpoint` |
| `mtg-rules-capabilities` | Target Viewer Redaction Proof | The omniscient view is requested | `Engine/Foundation/GameViewTests.ViewsHideLibrariesAndOtherHandsButShowCounts`, `OnlyTheOmniscientViewerSeesWholeStackItems`; `Properties/Redaction/RedactionCheckerTests.TheLeakScanFindsEveryHiddenCardInTheOmniscientProjection` |
| `mtg-rules-capabilities` | Target Viewer Redaction Proof | Hidden cards are permuted | `Properties/Redaction/RedactionWalkTests.RedactionHoldsAtEveryWalkCheckpoint`, `EveryRevealAllowanceRemovesAPayloadAtSomeWalkCheckpoint`; `Properties/Redaction/RedactionCheckerTests.ThePermutationKeepsIdentifiersZonesAndCountsAndMovesContents`, `ThePermutationCheckFindsSurfacesThatDependOnHiddenCardContents` |
| `mtg-rules-capabilities` | Target Viewer Redaction Proof | A hidden identifier leaks | `Properties/Redaction/RedactionCheckerTests.ALeakedIdentifierIsReportedWithItsViewerCheckpointAndPath` (added in 7.1), `TheLeakScanMatchesWholeValuesAndKeysButNotSubstrings`, `AnAllowedPayloadThatShowsAnotherSeatsCardOrTheWrongCardIsReported`, `ARemovedPayloadThatNamesAnotherHiddenObjectIsReported` |
| `mtg-rules-capabilities` | Target Closed Unsupported Outcome Catalog | An unsupported rules path is reached | `Engine/Turn/StateBasedActionTests.ACommanderThatWouldDieStaysWithADeferralWhileOtherActionsApply`; `Engine/Resolution/TargetTests.CounterspellCannotBypassTheCommanderReplacementForACommanderSpell`, `TargetRequirementsAreSingleTargetAndUnsupportedOtherwise`; `Engine/Resolution/CombatTests.CombatRejectsSelfAttacksAndMultipleBlockers`; `Engine/Resolution/CastTargetTests.CastTargetsAreCheckedForShapeTypeAndCount`; `Engine/Foundation/ReplayAndMemoTests.ReplayReportsTheIndexOfTheFirstFailingAction`; `CodeSets/BaselineBoundaryTests.AManaCostTheEngineCannotParseIsAnUnsupportedCost`, `AManaAbilityLandConditionWithoutAPositiveCountIsAnUnsupportedCost`; `Engine/Mana/ActivationTests.HandActivationsCheckTheSourceZoneAndItsCosts`; `Engine/Mana/CastingTests.CommandZoneCastabilityNeedsAnOwnedDesignatedPermanentCommander` |
| `mtg-rules-capabilities` | Target Closed Unsupported Outcome Catalog | A new error code appears | `CodeSets/CodeSetClosureTests.EveryCodeHasAnEmissionSiteInTheLibrary`, `EveryCodeIsAssertedByATest`, `TheLibrarySpellsEachCodeOnlyInItsOwnSetFile`, `CodeSinksNeverTakeAStringLiteral`, `RulesErrorsAndDeferralsSeenWhileProbingSeededWalksAreInTheirSets`; `Engine/Foundation/FoundationRecordTests.CodeSetsAreOrdinalSnakeCaseAndMatchTheirConstants` |
| `mtg-rules-capabilities` | Target Closed Unsupported Outcome Catalog | Trusted input is malformed | `Engine/Foundation/GameCreationTests.MalformedSeatsAreInvalidTrustedInput`, `StringsThatAreNotValidUtf16AreInvalidTrustedInputAtEntry`; `Engine/Foundation/ReplayAndMemoTests.ReplayRejectsANullActionWithItsIndex`; `Scenarios/ScenarioTests.AnEmptyScriptedActionSlotFailsAsInvalidTrustedInput` |
| `mtg-rules-capabilities` | Target Capability Layer Behavior | Normalize and build a curated card | `Snapshots/CardSnapshotNormalizerTests` (all); `Capabilities/CapabilityProviderTests` (every `BuildIncludes…` and `…ProviderRejects…` test); `Capabilities/CapabilityCoverageTests` (every `Classifies…` test) |
| `mtg-rules-capabilities` | Target Capability Layer Behavior | Card facts omit a value or carry null | `Snapshots/CardSnapshotNormalizerTests.AnOmittedFactAndANullFactNormalizeAlike` (added in 7.1) |
| `mtg-rules-capabilities` | Target Capability Layer Behavior | Build without a clock | `Snapshots/SnapshotContractTests.BuildingABundleTwiceWithTheSameInputsAndBuildTimeGivesTheSameDigest`; `Architecture/PurityRuleTests.LibraryCallsNoAmbientApi` |
| `mtg-rules-capabilities` | Target Rules Kernel Performance Budget | Measure a decision step late in a game | `Performance/PerformanceBudgetTests.ADecisionStepInGamesWithUpToTwoThousandEventsStaysWithinItsBudget` (explicit; p95 2.901 ms in task 5.4) |
| `mtg-rules-capabilities` | Target Rules Kernel Performance Budget | A budget is missed | `Performance/PerformanceBudgetTests.NewGameWithFourHundredCardSeatsStaysWithinItsBudget`, `ADecisionStepInGamesWithUpToTwoThousandEventsStaysWithinItsBudget`, `ReplayingOneThousandActionsFromNewGameStaysWithinItsBudget` (each fails with a message naming the workload, the measured value, and the budget) |

**Added `modern-dotnet-platform` requirement (8 scenarios).**

| Capability | Requirement | Scenario | .NET Tests |
| --- | --- | --- | --- |
| `modern-dotnet-platform` | Pure Game Rules Library | The library references a forbidden assembly | `Architecture/LibraryProjectTests.LibraryProjectHasNoPackageOrProjectReferences`, `LibraryReferencesOnlySharedFrameworkAssemblies`; `Architecture/PurityRuleTests.LibraryUsesOnlyAllowlistedTypesAndMembers` |
| `modern-dotnet-platform` | Pure Game Rules Library | The library calls an ambient source | `Architecture/PurityRuleTests.LibraryCallsNoAmbientApi`, `LibraryFormatsOnlyWithAProvider`, `LibraryHoldsNoMutableStaticState`, `RulesReportExactlyTheProbeViolations` |
| `modern-dotnet-platform` | Pure Game Rules Library | The library uses a hash-ordered collection or a non-ordinal string order | `Architecture/PurityRuleTests.LibraryUsesNoHashOrderedCollectionOrOtherStringOrder`, `LibraryCreatesSortedCollectionsOnlyInSortedKeyed`, `LibrarySortsOnlyStablyWithAComparer`; `Architecture/SourceScanTests.LibraryUsesNoCaseInsensitiveRegex` |
| `modern-dotnet-platform` | Pure Game Rules Library | A build setting weakens the analyzers | `Architecture/LibraryProjectTests.NoSourceOrBuildFileWeakensTheAnalyzers`, `LibraryProjectRaisesTheCultureRulesToErrors`, `WeakeningScanReportsExactlyTheProbeEntries` |
| `modern-dotnet-platform` | Pure Game Rules Library | Sources use replaced-technology vocabulary | `Architecture/SourceScanTests.ScopeUsesNoBannedVocabulary`, `VocabularyScanReportsExactlyTheProbeWords` |
| `modern-dotnet-platform` | Pure Game Rules Library | The public surface changes | `Architecture/PublicSurfaceTests.PublicSurfaceMatchesTheCheckedInList` |
| `modern-dotnet-platform` | Pure Game Rules Library | Another feature references the library | `Grimoire.Server.Tests/GameRulesReferenceBoundaryTests.OnlyDecksAndPlaytestingReferenceTheGameRulesLibrary`, `OnlyDecksAndPlaytestingReferenceTheGameRulesLibraryInMethodBodies`, `SignatureRuleReportsExactlyTheProbeViolation`, `MethodBodyRuleReportsExactlyTheProbeViolations` |
| `modern-dotnet-platform` | Pure Game Rules Library | A scan misses a probe | `Architecture/PurityRuleTests.RulesReportExactlyTheProbeViolations`; `Architecture/SourceScanTests.RegexScanReportsExactlyTheProbeLines`, `VocabularyScanReportsExactlyTheProbeWords`; `Architecture/LibraryProjectTests.WeakeningScanReportsExactlyTheProbeEntries`; `Grimoire.Server.Tests/GameRulesReferenceBoundaryTests.SignatureRuleReportsExactlyTheProbeViolation`, `MethodBodyRuleReportsExactlyTheProbeViolations` |

**Baseline `mtg-rules-capabilities` requirements owned in full (18 scenarios).**

| Capability | Requirement | Scenario | .NET Tests |
| --- | --- | --- | --- |
| `mtg-rules-capabilities` | Pure Snapshot-Bound Deterministic Kernel Contracts | The same immutable inputs are executed twice | `Properties/Determinism/RepeatedWalkTests.TheSameSeedAndActionsGiveEqualCanonicalStateEventsAndHash`, `TheSameSeedAndActionsGiveTheSameLegalActionOrderAtEveryState` (added in 7.1); `Engine/Foundation/GameCreationTests.NewGameIsDeterministicForASeedAndShufflesBySeed`; `Engine/Turn/TurnTests.CommanderGamesStartAtFortyLifeWithStableActionOrdering` |
| `mtg-rules-capabilities` | Pure Snapshot-Bound Deterministic Kernel Contracts | The kernel receives a game-projection selector | `Engine/Foundation/GameViewTests.ViewsHideLibrariesAndOtherHandsButShowCounts`, `ViewsAreDeterministicAndAnUnknownSeatSeesThePublicView`; `Properties/Redaction/RedactionWalkTests.RedactionHoldsAtEveryWalkCheckpoint` |
| `mtg-rules-capabilities` | Pure Snapshot-Bound Deterministic Kernel Contracts | A replay uses different snapshot inputs | `Engine/Foundation/ReplayAndMemoTests.ReplayRejectsADifferentSnapshotBeforeCreatingTheGame` |
| `mtg-rules-capabilities` | Safe Current-Legal-Action Application And Deterministic Gameplay Foundation | An authorized player applies a current legal action | `Engine/Turn/BoundaryTests.ApplyLegalActionAcceptsOnlyTheSeatViewersCurrentActionIds`, `EngineBoundKeysAreReportedBeforeUndeclaredOrDuplicateKeys`; `Properties/Determinism/WalkLogReplayTests.ReplayingTheWalkLogThroughTheBoundaryReproducesEveryHashAndEvent`; `Properties/Determinism/BoundaryRejectionTests.EveryStepChangesTheStateHash` |
| `mtg-rules-capabilities` | Safe Current-Legal-Action Application And Deterministic Gameplay Foundation | A caller submits stale or forged action data | `Engine/Turn/BoundaryTests.ApplyLegalActionAcceptsOnlyTheSeatViewersCurrentActionIds`, `ApplyLegalActionRejectsStaleStateHashes`, `CallerArgumentsCannotOverrideTheLegalActionsIdentity`, `EngineBoundKeysAreReportedBeforeUndeclaredOrDuplicateKeys`; `Properties/Determinism/BoundaryRejectionTests.ForgedIdentifiersStaleHashesAndOtherViewersAreRejected` |
| `mtg-rules-capabilities` | Safe Current-Legal-Action Application And Deterministic Gameplay Foundation | A trusted action trace is replayed | `Properties/Determinism/TrustedReplayTests.TheWalkBoundAsATrustedReplayReproducesTheGame`; `Engine/Foundation/ReplayAndMemoTests.ReplayStopsAtTheFirstFailingActionAndAppliesNoLaterAction` (added in 7.1); `Engine/Turn/TurnTests.DrawTakesTheDrawStepCardAndReplaysToTheSameState` |
| `mtg-rules-capabilities` | Safe Current-Legal-Action Application And Deterministic Gameplay Foundation | Trusted engine code invokes a direct transition | `Engine/Turn/BoundaryTests.TrustedCodeAppliesAnUnlistedActionDirectlyWhileTheBoundaryRejectsIt` (added in 7.1); `Engine/Resolution/CombatTests.DeclarationsCheckPhaseActorAndEveryRow` |
| `mtg-rules-capabilities` | Explicit Partial Conformance And Unsupported Behavior | Classification detects mechanics in unsupported card text | `Capabilities/CapabilityCoverageTests.ClassifiesModalFaceTextWithoutChangingSupport`, `ClassifiesGoadVotingStaticModifiersAndNonTapActivatedAbilities`, `ClassifiesAttachmentSubtypesAndVehiclesAsBlockedMechanics`, `KeepsCatalogDataBlockersExplicit` |
| `mtg-rules-capabilities` | Explicit Partial Conformance And Unsupported Behavior | A scenario includes missing or unsupported capability data | `Scenarios/ScenarioTests.RunReturnsADeterministicReplayVerifiedSummary`, `BattlefieldCardsCountAndAFullBundleIsNotInsufficient`, `WithoutCapabilitiesEverySeatCardIsMissing` |
| `mtg-rules-capabilities` | Explicit Partial Conformance And Unsupported Behavior | A supported effect requires a Commander zone-replacement choice | `Engine/Resolution/SpellEffectTests.InfernalGraspDefersInsteadOfDestroyingACommander`, `SwordsToPlowsharesDefersInsteadOfExilingACommander`, `AnguishedUnmakingDefersInsteadOfExilingACommander`, `FumigateDefersInsteadOfDestroyingACommander`, `WindsOfRathDefersOnlyForAffectedCommanders`; `Engine/Resolution/TargetTests.CounterspellCannotBypassTheCommanderReplacementForACommanderSpell`; `Engine/Resolution/CombatTests.LethalCommanderCombatDamageLeavesTheCommanderInPlaceWithADeferral`; `Engine/Turn/StateBasedActionTests.ACommanderThatWouldDieStaysWithADeferralWhileOtherActionsApply` |
| `mtg-rules-capabilities` | Explicit Partial Conformance And Unsupported Behavior | Combat assigns multiple blockers to one attacker | `Engine/Resolution/CombatTests.CombatRejectsSelfAttacksAndMultipleBlockers`, `TheBlockersInputAllowsNoMoreRowsThanAttackersCanTake` |
| `mtg-rules-capabilities` | Validated Composable Capability Providers | Exactly one provider authors a valid matching capability | `Capabilities/CapabilityProviderTests.BuildUsesInjectedProvidersOnlyWhenOptedIn`, `ProvidersAreAskedInTheirDeclaredOrder` |
| `mtg-rules-capabilities` | Validated Composable Capability Providers | Providers conflict or return a different identity | `Capabilities/CapabilityProviderTests.BuildKeepsProviderConflictsUnsupportedInsteadOfPickingAWinner`, `BuildKeepsProviderIdentityMismatchesUnsupportedForTheOriginalSnapshot`; `CodeSets/CodeReachabilityTests.TwoProviderClaimsOrAClaimForAnotherCardStayUnsupported` |
| `mtg-rules-capabilities` | Validated Composable Capability Providers | A provider returns an invalid supported shape | `Capabilities/CapabilityProviderTests.BuildValidatesProviderAuthoredCapabilities`; `Capabilities/CapabilitySchemaTests.FromCapabilitiesDowngradesInvalidSupportedAbilityAndEffectShapes`; `CodeSets/CodeReachabilityTests.ASupportedCapabilityThatFailsTheSchemaIsDowngraded` |
| `mtg-rules-capabilities` | Verified Typed Primitives And Authored Provider Coverage | A normalized card matches a verified authored shape | `Snapshots/CardSnapshotNormalizerTests.NormalizesABasicLandIntoASupportedSnapshotAndCapability`, `EveryBasicLandTapsForItsColor`; `Capabilities/CapabilityProviderTests` (every `BuildIncludes…` test); `Capabilities/CapabilitySchemaTests` (every `Validates…` test) |
| `mtg-rules-capabilities` | Verified Typed Primitives And Authored Provider Coverage | A structure-sensitive near match contains extra behavior | `Capabilities/CapabilityProviderTests.EntersDrawProviderRejectsMixedOrUnsupportedTriggerText`, `SimpleAuraProviderRejectsAttachmentsWithExtraText`, `CombatKeywordProviderRejectsUnsupportedKeywordsAndExtraText`, `OrdinaryPermanentProviderRejectsUnmodeledPermanentShapes`; `Capabilities/CapabilitySchemaTests.FromCapabilitiesDowngradesSupportedShapesTheEngineCannotExecute`, `RejectsOutOfRangeAmountsTargetsAndScopesWithOneCodeEach` |
| `mtg-rules-capabilities` | Verified Typed Primitives And Authored Provider Coverage | An exact-name provider recognizes a current card | `Capabilities/CapabilityProviderTests.BuildIncludesHandAuthoredInitialCapabilitiesWhenRequested`, `BuildIncludesTargetedInitialCapabilities`, `BuildIncludesSelectedManaSourceCapabilities`, `BuildKeepsNonAuthoredCardsUnsupportedInsteadOfGuessing`, `BuildDoesNotUpgradeMalformedExactNameSnapshots` |
| `mtg-rules-capabilities` | Verified Typed Primitives And Authored Provider Coverage | Catalog facts are insufficient for a derived capability | `Snapshots/CardSnapshotNormalizerTests.KeepsAMissingTypeLineExplicit`, `KeepsUnknownBasicLandManaExplicit`; `CodeSets/CodeReachabilityTests.SnapshotsWithoutATypeLineOrWithAnUnknownBasicLandAreUnsupported`; `Capabilities/CapabilityProviderTests.BuildDoesNotUpgradeMalformedExactNameSnapshots` |

**Handoffs (11 scenarios).** These baseline scenarios belong to the downstream children by Decision 1, so this change does not prove them. The supporting tests prove only the pure parts this change ports.

| Capability | Requirement | Scenario | Owner | Supporting Tests Here |
| --- | --- | --- | --- | --- |
| `mtg-rules-capabilities` | Regeneratable Deterministic Capability Coverage Inventory | Selected-table coverage is regenerated from unchanged inputs | 5.7 (coverage command modes) | `Capabilities/CapabilityCoverageTests.GroupsUnsupportedCardsByMechanicRequirement`, `GroupsSeveralCardsWithCountsCardOrderAndTheHighestConfidence` |
| `mtg-rules-capabilities` | Regeneratable Deterministic Capability Coverage Inventory | Catalog coverage is regenerated from unchanged inputs | 5.7 (coverage command modes) | as above |
| `mtg-rules-capabilities` | Regeneratable Deterministic Capability Coverage Inventory | Selected decks change | 5.7 (coverage command modes) | as above |
| `mtg-rules-capabilities` | Regeneratable Deterministic Capability Coverage Inventory | Queried catalog rows change | 5.7 (coverage command modes) | as above |
| `mtg-rules-capabilities` | Regeneratable Deterministic Capability Coverage Inventory | The queried catalog rows are all supported | 5.7 (coverage command modes) | as above |
| `mtg-rules-capabilities` | Versioned Rules And Banlist Provenance Without Verbatim Redistribution | A rules source is ingested successfully | 5.7 (ruleset persistence) | `Provenance/RulesetStructureParserTests.ParsesStructuralEntriesWithoutRuleBodies`, `ComputesEachEntryDigestFromItsTrimmedLine`, `ParsesTheSameStructureAcrossLineBreakStyles` |
| `mtg-rules-capabilities` | Versioned Rules And Banlist Provenance Without Verbatim Redistribution | A source has no structural rules | 5.7 (ruleset persistence) | `Provenance/RulesetStructureParserTests.RejectsTextWithNoRuleEntries` |
| `mtg-rules-capabilities` | Versioned Rules And Banlist Provenance Without Verbatim Redistribution | Banlist names have different resolution outcomes | 5.7 (banlist ingestion) | none |
| `mtg-rules-capabilities` | Versioned Rules And Banlist Provenance Without Verbatim Redistribution | Banlist source provenance changes while entries remain the same | 5.7 (banlist ingestion) | none |
| `mtg-rules-capabilities` | Versioned Rules And Banlist Provenance Without Verbatim Redistribution | Completed undated banlists have different ingestion seconds | 5.5 (banlist reader) | none |
| `mtg-rules-capabilities` | Versioned Rules And Banlist Provenance Without Verbatim Redistribution | Completed undated banlists share an ingestion second | 5.5 (banlist reader) | none |

**Judgment calls.** Four scenarios describe a future change or a failure that a passing suite cannot stage, so their rows cite the mechanism that makes the THEN clause hold:

- "A rules change alters behavior": no vector calls a rules transition, so a rules change cannot fail one; updating the behavior tests in the same change is a review obligation, not something a test can observe.
- "A canonical-form change is made": the vectors pin exact bytes and hashes, and `ContractNamesTheHashEngineShuffleAndSchemaVersions` pins `canonical-json-sha256-v1`, so any encoding change fails both until they are updated together.
- "A replay was recorded under another engine version": `SnapshotBundle.EngineVersion` is a read-only constant, so the test substitutes the version in the canonical bundle text and shows the digest changes; a changed digest is then the snapshot-mismatch case.
- "A budget is missed": each budget test fails with a message naming the workload, the measured value, and the budget; no run has missed one.

## Implementation Evidence

Tasks record here the salvaged files, the reconciled allowlist, the cross-lane call map, review closeouts, the performance results, and the scenario map.

**Tasks 2.1–2.3 (2026-11-23).**
- **Salvaged:** both project files, `CultureRules.globalconfig`, the test `Directory.Packages.props`, the `Grimoire.slnx` and `Grimoire.Server.Tests.csproj` edits, `MetadataScanner`, the purity probes, and `RepositoryPaths` were copied; the purity rules, purity tests, project, public-surface, and reference-boundary tests were re-anchored on `RulesContract`; `StableSort` and `SortedKeyed` were rewritten into `Canonical/` with ordinal comparison only. The rest of the earlier term model was discarded.
- **Allowlist reconciliation:** removed `System.Text.Json`, `System.Numerics`, `BitConverter`, `IncrementalHash`, `HashAlgorithmName`, and `BuffersExtensions`; `DateTime` and `DateTimeOffset` are limited to a member list. Added the compiler-emitted types (`ICollection`, `IList`, `ObsoleteAttribute`, `ParamArrayAttribute`, `PreserveBaseOverridesAttribute`, `ImmutableCollectionsMarshal::AsImmutableArray`, two- and three-element `ValueTuple`, `IComparable`1`, `DefaultInterpolatedStringHandler`), `Convert::ToHexStringLower` and `Convert::FromHexString`, and `StringComparer::get_Ordinal`; fixed the `KeyNotFoundException` namespace.
- **Guard details:** the formatting rule exempts only a compiler-generated `PrintMembers`; builder members are allowed but sorted-collection and builder creation (including `WithComparer` and `set_KeyComparer`) only in `SortedKeyed`; comparer-less sorts on a generic parameter are flagged; an abstract type counts as immutable only if every derived type is; the method-body reference rule is copied into `GameRulesReferenceBoundaryTests` because the shared architecture test file is outside this change; the vocabulary scan reads project and configuration files as plain text, and probe files use a `.probe` extension.
- **Naming:** CA1720 renames `StackItem.Object` to `StackItem.Card` and the `RulesValue` factories to `FromString`, `FromInt64`, and `FromBoolean`; `TargetType.GameObject` writes `object`. Open-ended kinds (action, input, event, adjustment types, requirement codes) stay snake_case strings; closed state values are enums.
- **State model:** pending triggers, the random counter, and object counters are omitted because no old code path reads them; the state-based action log is dropped (Behavior Change 13); priority passes are an ordered list of player identifiers, because a losing player's pass is removed. `GameState.StateHash` is public and read-only; the bundle and seats stay out of the hash.
- **Source Map detail:** `game.ex` → `GameState`, `TurnState`, `SetupState`, `CombatState`, `CommanderState`, `Seat`, `SeatCard`; `player.ex` → `PlayerState`, `PlayerZones`; `object.ex` → `GameObject`, `ObjectCharacteristics`; `stack_item.ex` → `StackItem`, `StackPayload`, `TriggerCondition`; `target.ex` → `Target`; `target_requirement.ex` → `TargetRequirement`; `cost.ex` → `Cost`; `mana_pool.ex` → `ManaPool`, `RestrictedMana`; `cost_request.ex` → `CostRequest`, `CostAdjustment`; `activation_cost_request.ex` → `ActivationCostRequest`; `action.ex` → `GameAction`; `action_input.ex` → `ActionInput`, `ActionInputOption`; `event.ex` → `GameEvent`; `format.ex` → `Format`; `card_capability.ex` and `capability_schema.ex` → the ability and effect records; `capability_bundle.ex`, `capability_requirement.ex`, `catalog_card_snapshot.ex`, `ruleset_manifest.ex`, and `deck_commander.ex` → their namesakes; `card_snapshot_adapter.ex` → `CatalogCardFacts`; `snapshot_bundle.ex` → `SnapshotBundle`, `CatalogManifest`, `BanlistManifest`, `BanlistEntryManifest`; `rule_entry.ex` → `RulesetRuleEntry`.
- **`CatalogCardFacts` (frozen for 5.5):** 17 public `init` members; `OracleCardId` and `Name` are required; `FaceNames`, `Keywords`, and `ColorIdentity` are nullable immutable arrays; `Layout`, `OracleText`, `Power`, `Toughness`, `Loyalty`, `Defense`, `PayloadName`, `PayloadManaCost`, and `PayloadTypeLine` are nullable strings; `Legalities` is a nullable sorted dictionary (the normalizer orders keys ordinally); `Cmc` is a nullable decimal (the normalizer truncates it); `CardFaces` is a nullable array of `CatalogCardFace` (`Name`, `ManaCost`, `TypeLine`, `OracleText`). A missing value means null. `CatalogCardFactsMembersArePinned` fixes the member list.
- **Review:** the independent implementation review found 1 material item (priority passes as a count) and 8 minor items (m1 is Behavior Change 13, m8 is this ledger); all are fixed or recorded above. The rereview found no material items; its order-sensitivity minor added `StateHashCoversPriorityPassOrder`.

**Task 2.4 (2026-11-23).**
- **Landed:** the `RulesEngine` facade (`NewGame`, `View`, `LegalActions`, `ApplyAction`, `ApplyLegalAction`, `BindLegalAction`, `AdvanceUntilChoice`, `Replay`, `ReplayFromGame`), game creation with the seeded shuffle and opening hands, views, modifier derivation, shared object helpers, `RulesResult`, `RulesError`, `Viewer`, 101 `RulesErrorCodes`, 9 `DeferredEffectReasons`, 17 lane stub files, and `TestCards`, `TestGames`, and the `SeededWalker` skeleton. New tests beyond the Test Mapping rows: the hash-memo copy test in both orders, replay (no actions, digest mismatch, failing-action index, null action, a game that cannot be created), seed order, default player ids, seat life, malformed seats, keyword casing, viewer redaction of the stack and event hash, and `RulesValueEqualityTests`.
- **Source Map additions:** `rules.ex` facade → `Engine/RulesEngine.cs`, `RulesEngine.LegalActions.cs`; `game.ex` `new_game`, shuffle, and opening hands → `GameState.Create.cs`, `GameState.Shuffle.cs`; `game.ex` views → `GameState.Views.cs`, `GameView.cs`, `Viewer.cs`; `game.ex` current power, toughness, and keywords → `GameState.Modifiers.cs`; `game.ex` shared helpers (mana pool clearing, zone and battlefield helpers, target conversion) → `GameState.Objects.cs` (orchestrator-owned); `game.ex` `start_combat_declarations` → `GameState.Combat.cs` (lane R); `replay.ex` → `Replay.cs`; the error tuples → `RulesResult.cs`, `RulesErrorCodes.cs`, `DeferredEffectReasons.cs`.
- **Cross-lane call map (frozen in task 2.5):**

| From → To | Calls |
| --- | --- |
| Foundation → T | `BindLegalAction`, `SetupActions`, `DrawActions`, `PassPriorityAction`, `Draw`, `PassPriority`, `TakeMulligan`, `KeepOpeningHand`, `BottomOpeningHandCards` |
| Foundation → M | `LandActions`, `ManaAbilityActions`, `ActivatedAbilityActions`, `CommanderCastActions`, `HandCastActions`, `CastSpell`, `PlayLand`, `ActivateManaAbility`, `ActivateAbility`, `ApplyEntersTapped` (through the shared `EnterBattlefield`) |
| Foundation → R | `CombatDeclarationActions`, `BeginCombat`, `DeclareAttackers`, `DeclareBlockers`, `AssignCombatDamage` |
| T → R | `ResolveStackItem`, `BindPriorityPassInputs`, `PassPriorityInputs`, `DetachInvalidAttachments`, `StartCombatDeclarations` |
| M → T | `CheckStateBasedActions`, `DrawStepPending` |
| M → R | `TargetRequirementOf`, `TargetOptions`, `PutEntersBattlefieldTriggersOnStack`, `AttachObject`, `DetachObject` |
| R → T | `CheckStateBasedActions`, `DestroyLethallyDamagedCreatures`, `LosePlayer`, `FinishIfDecided` |
| R → M | `ControlsMinimumLands`, `SearchSelectorMatches`, `IncrementCommanderTax` |
| Tests → T | `ApnapOrder` |

- **Review:** the rereview found no material items; its doc-comment minors are fixed, and its seed-entropy note is a Risks entry for the playtesting change. The independent implementation review found 4 material items (this ledger, a missing T → R combat stub, the latest event hash leaking hidden draws to non-omniscient viewers, and the omniscient view missing stack payloads) and 9 minor items; all are fixed, with Decision 8 and Behavior Changes 15–20 updated. Every analyzer at `latest-all` reports no CA1000, CA1710, CA1716, or CA1720 warning.

**Tasks 5.1–5.4 (2026-11-24).**
- **5.1 Determinism** (`Properties/Determinism/`, 259 tests over 32 seeds of 400-step walks): walker-log replay through `ApplyLegalAction`, repeated walks, trusted replay, the memoized hash, boundary rejections checked in the order viewer, state hash, action identifier, and every listed legal action applying. The exception list is empty. The fixture seats are four 30-card decks with cheap commanders, shock, fetch, scry, and graveyard-exile lands, zero- to two-mana creatures with and without enter triggers, burn, destroy and exile removal, a counter, an Aura, a search spell, an X draw, an any-color rock, and Voltaic Key; every fixture capability passes the capability schema. Across the 32 walks (turns 10–11): all 12 listed action types, with 249 casts, 98 block declarations (27 with blockers), 25 activated abilities, and 10,310 priority passes; all 9 input kinds filled (`attackers` 100, `blockers` 27, `boolean` 30, `integer` 20, `library_card` 17, `mana_color` 60, `object_id` 9, `object_ids` 50, `player` 3); applied effects include damage 30, exile 7, destroy 1, counter 2, attachment 11, scry 8, search 16, untap 7, and graveyard exile 3, with 13 triggers, 4 commander casts, and 19 lethal-damage state-based actions. `WalkCoverageTests` guards the action types (all but the trusted-only `begin_combat`) and input kinds. No engine bug surfaced.
- **5.2 Redaction** (`Properties/Redaction/`, 45 tests): 4 scripted scenarios checked after every action, 32 walks checked at every 25th step, an aggregate requiring each allowance to remove a payload at some walk checkpoint (both do), and 8 checker self-tests, including a removed payload that names another seat's hidden object and leaky surfaces that only the permutation check can catch. The reveal allowlist has 2 entries, both the seat's own legal actions: `search_options` (rule 701.19) and `scry_card` (rule 701.18). Each removed payload is leak-scanned against the seat's hidden set minus its own library. Projections have no allowlist entries. The permutation leaves commander-designated cards out, because commanders are public. Deliberate sabotage of `GameState.Views.cs` was caught.
- **5.3 Code sets** (`CodeSets/`, 20 tests): five sets, scenario failure codes included with `new ScenarioError` as a sink. Both directions through source scans (an emission site and a constant-asserting test per code; codes spelled only in their set files; sinks never take literals), a runtime probe over seeded walks (34 rules codes seen, all in the set), and shared helpers (`AssertFails`, the boundary rejection check, the schema error check, and `Deferred`) that require every code they observe to be in its set. The dead `EmptyLibrary` and `TargetMissing` codes are removed (Behavior Change 69). Boundaries newly covered: the inert no-maximum-hand-size metadata, `unsupported_mana_cost`, and `unsupported_mana_ability_condition`. Already covered: the commander zone-replacement blocker, multiple blockers, single-target requirements, unsupported action types and sources, and `invalid_trusted_input`. Open items, decided in the broad review (2026-11-24): `TargetRequirement.Reason` (`multiple_targets`, `unsupported_target_type`) is removed, because nothing outside the library could read it and no rule branched on it; event types and loss reasons stay outside the closed sets, because the spec closes only rules errors, schema errors, deferral reasons, unsupported reasons, and scenario codes; `GameState.Create` keeps passing capability `UnsupportedReasons` through unchecked, because they are trusted caller data the engine only carries and never branches on.
- **5.4 Performance** (`Performance/`): the three budgets are `[Fact(Explicit = true)]`, so the default suite reports 3 skipped. Command: `dotnet test --project tests/Grimoire.GameRules.Tests -c Release --explicit only --parallel none --max-threads 1 --show-live-output on --output detailed --filter-namespace '*Performance*'`. Four 100-card seats (each fixture deck cycled to 99 cards plus its fixture commander); seeds `perf-game` and `perf-walk` 1–3 qualified (2,500 actions and about 3,590 events each). Each workload runs 10 warm-up iterations first. Repetitions: `NewGame` 200 creations; the decision step 3 passes over the 3 walks, 12,453 steps; replay 10 runs. About 98% of a step is the new state's first hash, which is the lever if headroom shrinks. Re-measurement after the broad-review fixes (2026-11-24; macOS 27.2.1 arm64, 14 logical processors, .NET 11.0.0, Release, server GC off, no debugger; not idle: a virtual machine and another process each held a core, load average about 5):

| Workload | Result | Budget |
| --- | --- | --- |
| `NewGame` (n = 200) | p50 1.494 ms, p95 2.296 ms | p95 ≤ 25 ms (10.9x headroom) |
| Decision step (n = 12,453) | p50 2.018 ms, p95 2.901 ms, p99 4.800 ms | p95 ≤ 5 ms (1.7x headroom) |
| Replay of 1,000 actions (n = 10) | median 8.716 ms, max 12.174 ms | ≤ 2 s on the max |

- **Integration:** all 757 GameRules tests pass (760 in total, 3 explicit tests skipped); build 0 warnings; format clean.

**Task 6.2 broad review (2026-11-24).** The broad implementation and evidence review found 4 material items and a set of minors; all are resolved:
- **Rereview (2026-11-24):** no material findings. Its two optional minors were applied: the ruleset parser's last `.` pattern is now `[^\n]+`, as Decision 9 says; and `EntersTappedUnless` becoming a list changes the state model without an `EngineVersion` bump, which is acceptable because no game state has been published or persisted yet, so `rules-engine-1` names the first released model and the bump rule applies from then on.

- **Status scenario.** The `mtg-rules-capabilities` scenario about advancing to a choice could not happen, because `AdvanceUntilChoice` returns the game unchanged. It is now "A state-based loss finishes the game", tested by `BoundaryTests.AStateBasedLossThatFinishesTheGameChangesTheStateHash`: finishing changes only the status and still changes the hash, and the earlier hash is `stale_game_state`. Behavior Changes row 1 is corrected.
- **Colon clauses.** `CapabilityClassifier` matched `.{1,120}:\s`; it now spells `[^\n]{1,120}:[\t\n\v\f\r \u0085\p{Z}]`, which matches the same text. `CapabilityCoverageTests.ColonClausesNeedTextBeforeTheColonAndWhitespaceAfterIt` covers ASCII, tab, no-break, and em-space separators and the two non-matches. All 13 regular expressions pass `Regex.InfiniteMatchTimeout`; the allowlist admits `System.TimeSpan` as a bare type with no members.
- **UTF-16 at entry.** Only the writer checked UTF-16, so a lone surrogate in a seed, player identifier, card name, or bundle field made `NewGame` or `Replay` throw. Both now return `invalid_trusted_input` before hashing (Decision 4); `GameCreationTests.StringsThatAreNotValidUtf16AreInvalidTrustedInputAtEntry` covers lone high and low surrogates and a reversed pair in each place. `SnapshotBundle.Digest` keeps its documented `ArgumentException`.
- **Countering a commander.** The commander check sat in the up-front target check, so it deferred every effect of the countering item. It now lives in the counter effect, as before: `TargetTests.CounteringACommanderSpellDefersOnlyTheCounterAndTheItemsOtherEffectsStillResolve` counters with a draw attached, and the draw still resolves.
- **Fixed instead of recorded:** a land now keeps every enters-tapped condition its capability lists and enters tapped unless all hold, as before (`LandPlayTests.ALandWithSeveralEntryConditionsEntersTappedUnlessEveryConditionHolds`; `EntersTappedUnless` is a list), and coverage counts a card with no support status as `unknown` again (`CoverageCard.SupportStatus` is nullable).
- **Rows.** Rows 25, 34, 36, and 38 are completed against the old source; rows 54 and 57 are withdrawn, because the old engine already did the same; row 70 records that colorless is no longer offered as a mana choice.
- **Minors.** Integer sorts and minimums name `StableSort.Integers`; the normalizer treats a default list as empty; the unused `CapabilityRequirement.Text` and `TargetRequirement.Reason` are removed from the surface; Decision 10 lists the commander replacement as a deferral; new tests pin the declared provider order, the engine version and shuffle algorithm in the bundle digest, equal digests for repeated builds, and grouping over several cards.
- **Validation:** build 0 warnings; format clean; GameRules 771 passed, 3 explicit performance tests skipped; the reference-boundary tests pass; performance as above.

**Task 7.1 (2026-11-24).** The Scenario Map maps 56 scenarios to tests (30 added `mtg-rules-capabilities`, 8 added `modern-dotnet-platform`, and 18 from the five baseline requirements owned in full) and lists 11 handoffs (5 coverage command modes and 2 ruleset persistence scenarios to 5.7, 2 banlist ingestion scenarios to 5.7, and 2 banlist reader scenarios to 5.5). Each mapped test was read against its scenario's THEN clause. Six tests were added where no test asserted it:
- `GameCreationTests.CreationAndMulligansOrderEachLibraryByAscendingShuffleRankForTheirScope`: creation and mulligan orders match ranks computed independently under `setup` and `mulligan:1`; the search scope was already asserted.
- `ReplayAndMemoTests.ReplayStopsAtTheFirstFailingActionAndAppliesNoLaterAction`: a failure at index 1 is reported although a later action would fail differently.
- `RedactionCheckerTests.ALeakedIdentifierIsReportedWithItsViewerCheckpointAndPath`: whole-checkpoint findings name the viewer, checkpoint, and path, for a projection and for legal actions; `RedactionProperties.Check` gained an overload that takes the viewer surfaces.
- `CardSnapshotNormalizerTests.AnOmittedFactAndANullFactNormalizeAlike`: equal canonical snapshots and bundles.
- `BoundaryTests.TrustedCodeAppliesAnUnlistedActionDirectlyWhileTheBoundaryRejectsIt`: `begin_combat` applies through `ApplyAction` and is `illegal_action_id` through `ApplyLegalAction`.
- `RepeatedWalkTests.TheSameSeedAndActionsGiveTheSameLegalActionOrderAtEveryState`: over the 32 seeds, every seat's legal actions at every state are identical in a second game.
- **Validation:** build 0 warnings; format clean; GameRules 808 passed, 3 explicit performance tests skipped; the reference-boundary tests pass.

## Plan Review Evidence

**Redirect (2026-11-23).** The Repository Owner redirected the design (Context). Rounds 1 to 6 below reviewed the superseded golden-parity design, and their decision numbers refer to it. Their findings about term encoding, map order, the golden export, load-order reruns, stored-hash lag, and dated term forms are superseded and kept only as history.

These findings still shape this design:

- the ban on hash-ordered collections;
- the comparer-less sort ban;
- the scanner that reads every metadata table, with probes and compiler-generated code included;
- the public-surface items 5.5 and 5.7 need;
- the `CatalogCardFacts` freeze;
- the explicit performance-test mechanism;
- the owner's legal-action exception in redaction;
- lane file ownership with stubs;
- the `NotImplementedException` ban;
- the CA naming rules.

Task 1.4's combined review of this redirect is recorded as Round 7.

### Round 7 (2026-11-23)

One combined lane reviewed the redirected proposal, design, deltas, and tasks (task 1.4). It found 3 material and 12 minor findings, all fixed.

**Material.**

| Finding | Resolution |
| --- | --- |
| M1: `RulesValue` had no keyed form. Event details nest maps (attack and block assignments, `targets` lists of `{id, type}`), combat caller arguments are lists of maps (`rules_test.exs` about 9299–9303), and 5.7's fingerprints are maps of lists of maps (`decks/playtest_adapter.ex` 220–226) | Decision 3 adds a `RulesValue` map case with ordinal string keys, refusing duplicate keys at any depth when the map is built. Decision 4 writes maps in ordinal key order and defines the public API as `CanonicalHash.Compute(string tag, params RulesValue[] parts)` and `CanonicalWriter.Write(RulesValue)`. Decision 5 gives `SeededRank.Compute` the same parts. Decisions 1 and 14 list the API. Decision 12 adds a pinned nested-map vector with a duplicate-key refusal. The capabilities delta and tasks 2.2 and 2.4 match |
| M2: a 1,000-action replay and 2,000-event late-game steps cannot come from 400-step walks | Decision 13 adds performance walks with their own 2,500-step cap, drawing seeds until walks reach both 1,000 actions and 2,000 events and failing after 50 seeds. The performance requirement and task 5.4 match |
| M3: the umbrella's acceptance text still demanded golden proof | With the coordinator's scope extension, edited the umbrella's task 5.6 clause and its 5.5, 5.6, and 5.7 kernel handoff text; its design's child row, Decision 7 "Pure rules kernel" row, "Rules compile but differ" risk, and `Action.input_keys` row. They name ported tests, properties, and pinned vectors as the proof. The orchestrator then realigned the umbrella enduring-handoff row for `mtg-rules-capabilities` the same way |

**Minor.**

| Finding | Resolution |
| --- | --- |
| m1: salvaged files listed as "copy unchanged" depend on the term model, and `StableSort.cs` uses term comparers and old vocabulary | Decision 11 and task 2.1 move them to "Reworked", re-anchored on a surviving type such as `RulesContract`. `StableSort` is rewritten into `Canonical/` with only a stable `By(…, comparer)` and an ordinal string helper |
| m2: the event chain's byte input was ambiguous | Decision 4 and the capabilities delta specify raw 32-byte digests, not hex text |
| m3: the hash-format bump rule conflated encoding and record shape | Decision 7 and the replay requirement: encoding-rule changes bump `HashFormat`; record-shape and rules changes bump `EngineVersion` |
| m4: the walker's rank inputs were underspecified | Decision 12: `["walk", step, actionId]` for actions and `["walk", step, actionId, inputKey, optionId]` for inputs; task 2.4 |
| m5: the replay property should replay the walker's log through the untrusted path | Decision 12, the Behavioral Test Specification requirement, and task 5.1: replay the walker's log of action identifier, arguments, and expected hash through `ApplyLegalAction` |
| m6: the delta gave every insufficient-mana failure a detail | the delta now says "insufficient-mana-with-a-color", matching Decision 10 |
| m7: "no projection MUST contain" | reworded to "a projection MUST NOT contain" |
| m8: the precedence between `engine_bound_action_arg` and an undeclared key was unstated | Decision 6: the engine-bound check runs first |
| m9: the vocabulary scan would trip on Magic's Legacy format and card names | Decision 11, the platform delta, and task 2.1: the scan reads identifiers and comments only, through a small lexer that drops string and character literals, with no new package |
| m10: the leak check could match substrings | Decision 8 and the redaction requirement: whole JSON string values and keys are compared exactly |
| m11: lane C starts at the task 2.3 commit but the code-set files arrived in task 2.4 | Decision 10, Decision 17, the commit-point table, and task 2.3: the three files are created empty in task 2.3. Lane C fills `CapabilitySchemaErrorCodes`; the orchestrator fills the other two |
| m12: the guards should stay simple (owner preference) | dropped the hand-applied `CompilerGeneratedAttribute` scan, the `Unsafe` and `MemoryMarshal` bans, the `*.g.cs` and `<auto-generated` detection, and the ancestor build-property pinning from Decision 11, the platform delta, and task 2.1. Kept the date, ordinal-comparison, comparer-less sort, formatting, hash-ordered collection, and vocabulary guards |

Closeout: all findings are incorporated. The rereview found no material findings; its four minor notes (old commit numbers in the umbrella 5.7 dependency, this record, the TL;DR wording, and the duplicate-key failure path) are fixed. No further material feedback remains.

### Round 1 (2026-11-20)

One combined reviewer lane covered determinism and encoding, rules semantics and slicing, and platform and downstream contracts. Its findings, and the changes made for each:

| Severity | Finding | Incorporated change |
| --- | --- | --- |
| P1 | Map ordering: the design said map pairs are encoded in Erlang term order and that iteration equals Phoenix for up to 32 keys. On OTP 26 and later, atom-keyed small maps use atom-index order, which depends on load order, and `GameCanonical` and `EventCanonical` keep tuples, and so maps inside them, raw | `erl` experiments recorded in Context; the raw-map rule (at most one pair, or at most 32 pairs with only integer or binary keys) and the tie-break rule in Decision 3 and the hash-contract delta; the export's raw-map check and two-VM load-order rerun in Decision 6, tasks 2.3 and 2.4, and a golden-parity scenario; the first-pass iteration inventory in Decision 4 and task 2.7; corrected wording in Decision 4, Risks, and the delta |
| P2 | Hash-ordered .NET collections: `ImmutableDictionary` and `ImmutableHashSet` enumerate in hash order under randomized string hashing, and an IL ban on `string.GetHashCode` cannot see BCL calls | Decision 4 bans hash-ordered collections and requires sorted collections with `Utf8OrdinalComparer` or `ErlangTermOrder`; Decision 10 adds the IL scan and the `SortedKeyed` factory rule; the `modern-dotnet-platform` delta adds the requirement and a scenario |
| P2 | Legal-action partial files: lanes M and R add legal actions, but only `RulesEngine.LegalActions.cs` was named, and lane T owned it | Decision 16 and tasks 2.5, 3.4, 4.1, and 4.3: the orchestrator owns the composition in `RulesEngine.LegalActions.cs`; lanes T, M, and R own `RulesEngine.LegalActions.Turn.cs`, `.Mana.cs`, and `.Resolution.cs` |
| Minor | Event encoding cache: the cached bytes must be the `GameCanonical` form, which includes `hash` | Decision 4's state-hash bullet and task 2.5 |
| Minor | Coverage export: `mix grimoire.playtest.coverage` runs `app.start`, which starts Oban cron | Decision 6's coverage wrapper under `mix run --no-start` with `testing: :manual` and an `oban_jobs` count check; task 5.5 |
| Minor | Performance budgets lacked a stated basis | Decision 11 records a Phoenix reference benchmark and a basis per budget; the stop-on-miss rule stays |
| Minor | "Catalog-published `CatalogCardFacts`" implied Catalog references the library | Decision 1's 5.5 handoff: Decks maps catalog rows onto the library's `CatalogCardFacts` |
| Minor | `migrate-decks-and-import` derives `ICatalogDeckCards` from `CatalogCardFacts`, so Slice 2 must freeze the record completely | Decision 8's member table (including keywords, power, toughness, loyalty, defense, face names, and every payload and face field the adapter and `CardPresentation` read, with absent-versus-null preserved); Decision 16 and task 2.5 freeze it in Slice 2; the handoff is recorded in Decision 1 |
| Minor | Shared generated files needed the umbrella serialization rule | Decision 16 references the rule and applies it to `Grimoire.slnx`; task 1.3 |

Decisions recorded in the same round: the Repository Owner's ruleset and banlist ownership decision and its reconciliation with 5.5 (Decision 1), and the orchestrator's decision to keep `etf-sha256-v1` permanently (Decision 3). Open Decisions is now empty.

### Round 2 (2026-11-20)

The same combined lane rereviewed the Round 1 changes and found no material feedback.

| Severity | Finding | Incorporated change |
| --- | --- | --- |
| P3 | The scope of the load-order rerun was implicit; reviewers could expect a catalog-mode rerun | Decision 6 states the rerun covers pure mode only, and why that is enough: catalog mode hashes only bundle digests, and `BundleCanonical` turns maps into sorted pair lists and tuples into lists |

Closeout: no further material feedback from the combined lane. Task 1.2 still names three lanes; whether this combined lane satisfies them is the coordinator's call.

### Round 4 (2026-11-20)

Two specialist lanes reviewed the Round 2 design. Each finding was checked against the cited Phoenix source before it was incorporated. The tables give each lane's findings and dispositions.

**Lane A, determinism and encoding (4 P2, 8 P3).**

| Severity | Finding | Disposition and change |
| --- | --- | --- |
| P2-A1 | The load-order rerun cannot reorder atoms that exist before it runs (`id` and `type` from `supervisor`; the mana colors from `IO.ANSI`) | Accepted. Decision 6: a boot hook before Mix loads the project, an assertion that no kernel module is loaded, the `preexisting-atoms.txt` list, and a 20-pair positive control; task 2.7 treats sites keyed by pre-existing atoms as not covered. "Catches" became "can expose an order only among the atoms it created" in Context, Decision 6, Risks, the spec, and tasks 2.4 and 5.1 |
| P2-A2 | The per-step legal-action and projection digests were undefined, and their terms contain structs and atom-keyed maps | Accepted. Decision 3 defines a step digest as `etf-sha256-v1` over the `GameCanonical` form, with vectors, inside the raw-map check; Decision 6 reports the nearest full checkpoint on a mismatch; the spec states the definition |
| P2-A3 | The OTP 26 cross-check covered only the encoding vectors, and the flatmap experiment ran only on OTP 28 and 29 | Accepted. The flatmap experiment was repeated on OTP 26.2.5.2 inside the locally built Phoenix image (no network) with the same results, now recorded in Context. Task 2.4 covers encoding and new-game exports, and new task 5.2 reruns the full pure export in the Phoenix image toolchain for a byte-identical tree apart from the manifest's runtime fields |
| P2-A4 | The ordering scan missed comparer-less sort APIs, which fall back to the culture-sensitive `Comparer<string>.Default` | Accepted. Decision 4 adds `StableSort`; Decision 10 bans unstable sorts, mutable sorted collections, and comparer-less sorts, minimums, and maximums over strings, terms, or byte arrays; `Term` is not `IComparable`; the platform delta covers it |
| P3-1 | The mulligan string is the player component, not the seed (`game.ex` 6744–6748) | Accepted. Context corrected; the spec delta already stated it correctly |
| P3-2 | Define the key string form | Accepted, with one refinement: Elixir's `to_string/1` does print floats, so Phoenix would not raise on a float key, but no kernel map has one, so the contract refuses it rather than defining float text. Decision 3 and the spec define the form; vectors cover `nil`, integer, and negative keys |
| P3-3 | `EventCanonical` must refuse a struct | Accepted. Phoenix's event canonicalizer would raise on one; Decision 3 adds the refusal and a vector |
| P3-4 | Map keys need an exact order, because `ErlangTermOrder` treats `1` and `1.0` as equal | Accepted. Decision 3 adds `MapKeyOrder` (integers, then floats, then atoms, then the rest), matching OTP's observed flatmap order, for `TermMap` and `TermJson` |
| P3-5 | Assert `state_hash(g) == g.state_hash` at every boundary; clear the hash memo on copies; note `advance_until_choice` | Partly rejected. Phoenix's stored hash legitimately lags the state after `advance_until_choice` (`rules.ex` 302) and test edits (Round 5 removed `maybe_finish_game` from this list, because its callers emit); the boundary compares the stored value (`rules.ex` 465). A plain equality assertion would fail on real Phoenix behavior, and clearing a memo on copies would recompute the hash from the edited state and break parity. Decision 4 instead adopts stored-hash semantics with a hash source, and Decision 6 asserts equality except after a declared non-emitting edit, recording both values there |
| P3-6 | Make the writer deterministic | Accepted. Decision 6 defines the writer and excludes manifest runtime fields from every comparison |
| P3-7 | `TermJson` needs one form per term | Accepted. Decision 6: integral numbers only, `{"i"}` beyond 2^53−1, rejected `nil`/`true`/`false` atom aliases, and a rejecting decoder |
| P3-8 | Prove the raw-map check is faithful, say how private shuffle calls are observed, and cover a map shrunk by `Map.drop` | Accepted. Decision 6 re-hashes every rebuilt term against Phoenix's digest and traces `deterministic_shuffle/3` with local call tracing; the OTP 26, 28, and 29 experiment showed a 40-key map reduced to 30 is written in term order, and a vector pins it |

**Lane B, rules semantics and slicing (2 P1, 5 P2, 6 P3).**

| Severity | Finding | Disposition and change |
| --- | --- | --- |
| P1-B1 | The trace model cannot express most Phoenix tests (direct state edits, trusted transitions, internal calls, value tests, schema validation), and some tests edit state without refreshing the hash before the boundary | Accepted, with one correction: the cited `rules_test.exs` 376–395 calls `put_test_hand`, which does refresh (12628–12634). The mechanism is real anyway: `complete_setup` (12476) does not refresh, nor does `advance_until_choice` (Round 5 removed `maybe_finish_game`, whose callers emit). Decision 6 adds the step kinds (`legal`, `trusted`, `inject`, `internal`, `check`), the `GameDecoder`, the `vectors/` set, and traceability to ported xunit tests; Decision 4 adds stored-hash semantics. A local count found about 450 lines of direct edits, not 585, which does not change the fix |
| P1-B2 | The lanes depend on each other (joined legal actions, lane T tests that cast and resolve, state-based actions calling lane R, views calling modifiers, `Scenario` needing `keep_hand` and replay) | Accepted. Decision 6 adds subsystem tags; Decision 16 moves modifier derivation, the shuffle, views, `Replay`, `ReplayFromGame`, and `AdvanceUntilChoice` into Slice 2, moves `Scenario` to task 3.6, and defers joint goldens to integration |
| P2-B3 | Some helpers had no owner and some files had two; partial methods that return values need implementations (CS8795) | Accepted. Decision 16 adds a file-ownership table (with the boundary in lane T's `RulesEngine.Boundary.cs` and the capability record shapes with the orchestrator) and Slice 2 stub files with fixed cross-lane signatures instead of partial methods |
| P2-B4 | `{:insufficient_mana, color}` is missing, and deferred-effect reasons need a closed set | Accepted. The source check also found that the design's "three tuple errors" was incomplete: Decision 9 now maps four rules tuple errors, the bare `:insufficient_mana`, the schema errors, and the scenario errors to separate closed sets, plus `DeferredEffectReasons` |
| P2-B5 | The redaction check covers only object identifiers, which are deck positions | Accepted. Decision 7 adds hidden-card invariance under permutation; the spec adds a scenario |
| P2-B6 | Full projections every 25 steps would exceed the 15 MB cap | Accepted as an estimate. Walks store digests only, with full content at the initial and final states; task 2.3 measures one walk early; gzip for walk files is decided now if the projection exceeds the cap |
| P2-B7 | Walks are too short for the replay and late-game budgets | Accepted. Decision 6 adds `perf-1` and `perf-2` (at least 1,500 steps and 2,000 events), used by Decision 11 |
| P3-F8 | Map the `rulesets_test.exs` parser assertions and name the `CoverageGrouping` source | Accepted. Parser assertions become `vectors/` (task 3.3), persistence goes to 5.7, and the grouping source joins task 2.7's inventory |
| P3-F9 | The "fixed build time" claim was false for tests | Accepted. Decision 8 corrected; every port pins `built_at` |
| P3-F10 | Specify the walk driver | Accepted. Decision 6 defines the seat choice, the policy context, the fallback, and the SHA-256 uniform chooser |
| P3-F11 | Phoenix replay returns no index | Accepted. Decision 5 and the spec list the index as a sanctioned addition |
| P3-F12 | Caller arguments need atom and string keys, and the `{:player, id}` viewer needs goldens | Accepted. Decision 4 uses a `TermMap`; the boundary corpus adds both |
| P3-F13 | The adapter tests should use in-memory Oracle structs with fixed identifiers in pure mode | Accepted as a porting instruction. Today the tests use `Grimoire.DataCase` and database fixtures; pure mode now builds `%OracleCard{}` structs instead |

No finding needs a Repository Owner decision. The existing stop rules still apply: an observable atom-keyed or large-map iteration site, a Phoenix redaction leak, a compressed corpus over 15 MB, and a missed budget.

Closeout pending: both lanes rereview these changes, and the platform and downstream-contracts lane still needs its own pass (task 1.2).

### Round 5 (2026-11-20)

The two Round 4 lanes rereviewed the revised design, and the platform and downstream-contracts lane ran its first pass. Every finding was checked against the cited source first; all were confirmed, and none needs a Repository Owner decision.

**Determinism and encoding, rereview (1 P2, 6 P3).**

| Severity | Finding | Disposition and change |
| --- | --- | --- |
| P2 | `beam_lib`'s atom reader creates the atoms it returns, so the boot hook would create every name in file order before its reverse pass, and the Context preload result is invalid | Accepted. Confirmed in OTP 28.4.2: `chunk_to_data(atoms)` calls `binary_to_atom`. The hook now reads the raw `AtU8` chunk, which a local check showed returns a binary (negative count, compact-encoded lengths on OTP 28) and leaves `deterministic_shuffle` nonexistent. It tests existence with `binary_to_existing_atom/2` and creates the rest in descending order. The positive control now uses pairs that the normal VM writes in ascending name order, so the hooked VM must differ. Context withdraws the 2,049-atom claim |
| P3 | `maybe_finish_game` is not a lag source | Accepted. Both callers emit afterward (`game.ex` 1011–1015; and `apply_commander_damage_losses` inside `assign_combat_damage`, followed by `check_state_based_actions` at 496–498). Removed from Context, Decisions 4 and 6, and the Round 4 rows, each marked |
| P3 | The stored-hash allowance "directly after" an edit is too narrow | Accepted. Decision 6 allows a difference until the next transition that sets the hash, with both values recorded at every step in that span |
| P3 | The list-key reason is wrong: lists have `String.Chars` (`string/chars.ex` 52) | Accepted. Lists stay refused, with the reason that they print as charlists or raise and no kernel map uses them |
| P3 | Keyed collections still named `ErlangTermOrder` | Accepted. Decisions 4 and 10 and the platform delta use `MapKeyOrder` for keys; `ErlangTermOrder` serves sorts and values only |
| P3 | Record equality would compare hash sources recursively, and a value cannot reference itself | Accepted. Decision 4: a `null` source means the value itself, an `inject` state carries a fixed recorded hash, and `Equals` and `GetHashCode` exclude the source and the memo |
| P3 | `trace_pattern` alone produces no messages, and return values need a match spec | Accepted. Decision 6 adds `:erlang.trace(self(), true, [:call])` and a `return_trace` match spec |

**Rules semantics and slicing, rereview (1 material N1, 6 P3).**

| Severity | Finding | Disposition and change |
| --- | --- | --- |
| N1 | Tags from action, transition, and event types miss what a step calls (one `pass_priority` can resolve a spell, run state-based actions, and deal damage), so lane gates could pass goldens that need other lanes | Accepted. Decision 6 derives tags from a local call trace, mapping each called function to its C# file through the cross-lane call map. Decision 16 and task 3.5 state that lane T's own gate is then mostly setup and pre-transition boundary goldens, and that priority, stack, and state-based actions are proven at task 4.5 |
| P3 | `rulesets_test.exs` is missing from the in-scope count | Accepted. Context counts it (4 tests), giving 251; task 5.3 and Risks updated |
| P3 | The three coverage-grouping tests (`decks_playtest_test.exs` 242, 376, 419) have no mapping | Accepted. 242's grouping assertion maps to a `CoverageGrouping` vector; its database-fixture report assembly and the command-output tests 376 and 419 go to 5.7 in `traceability.json` |
| P3 | Nothing proves every stub is gone | Accepted. Decision 10 bans `NotImplementedException`, enabled at task 4.5 |
| P3 | A perf walk may end before its thresholds | Accepted. The export tries attempt seeds until both 1,500 steps and 2,000 events are met, failing after 50 |
| P3 | The owner sees only a library count, so library permutations must include the owner's view | Accepted. Decision 7, the spec, and task 5.4 check library permutations against every non-omniscient viewer and hand permutations against every viewer except the owner |
| P3 | Full `Game` states on every `inject` step repeat the bundle and seats | Accepted. The trace header stores them once, and the export fails if an edit changes them |

**Platform and downstream contracts, first pass (5 P2, 9 P3).**

| Severity | Finding | Disposition and change |
| --- | --- | --- |
| P2-1 | The public surface misses what 5.5 and 5.7 call: cost-request `to_map` (`session_state.ex` 19, 411–412), players and objects (459–460), the embedded stack (`game.ex` 1545), plain-map manifests (`playtest_adapter.ex` 81–108), and a precise `built_at` (23) | Accepted. Decision 13 adds `ActivationCostRequest` and `CostRequest` with `ToTerm()`, `Player`, `GameObject`, `StackItem`, `ElixirDate`, and `ElixirDateTime` with explicit precision and `FromDateTimeOffset`; `SnapshotBundle` takes `Term` manifests and catalog. 5.5 passes `TimeProvider.GetUtcNow()` at precision 6; 5.7 passes the epoch at precision 0 |
| P2-2 | `SortedKeyed` and the platform delta still used term order for keys | Accepted. Same fix as the determinism P3 above |
| P2-3 | The IL scans read only member references and could pass vacuously; the server tests guard each rule with non-empty checks and probes (`ArchitectureBoundaryTests.cs` 86–128 and 406–478) | Accepted. Decision 10 scans every metadata table that names a type or member, adds non-empty guards and `PurityProbes/` that must be reported exactly, and models the boundary test on `OnlyOperationsInternalsUseQuartz` with a probe namespace. That needs a test-only library reference in `Grimoire.Server.Tests`, which corrects the earlier "no reference" claim in Decision 10 and the proposal |
| P2-4 | "References only `System.*`" admits anything with that prefix, and culture use is unchecked | Accepted. Decision 10 adds a namespace allowlist, the shared-framework and no-package checks, and CA1304, CA1305, CA1309, CA1310, and CA1311 as errors with no suppression |
| P2-5 | `Category=Performance` has no opt-in mechanism under xunit.v3 and Microsoft.Testing.Platform, and working set was undefined | Accepted. Decision 11 uses `[Fact(Explicit = true)]`, a dedicated single-project command with `--explicit only`, no parallelization, and `Environment.WorkingSet` sampling |
| P3 | The test project shape was wrong | Accepted. Decision 2 and task 2.1: import `src/backend/Directory.Build.props`, a per-project `Directory.Packages.props`, and the runner from `global.json` |
| P3 | Context said three test projects | Accepted. Two test projects plus `Grimoire.Server.OperationsSpikeHost` |
| P3 | Public names will trip CA1000, CA1716, CA1720, and CA1710 | Accepted. `Term` cases are `TermAtom` to `TermMap`, `RulesResult` factories move to a non-generic class, and task 2.6 settles names before freezing `PublicSurface.txt` |
| P3 | The static-state rule would flag lambda caches and miss mutable arrays | Accepted. Decision 10 excludes compiler-generated types, adds an immutable-type allowlist, bans static readonly arrays, and Decision 4 publishes the memo atomically |
| P3 | The reference test relied on a name prefix | Accepted. It reads the project file for package and project references |
| P3 | 5.5 cannot wait on a lane commit, because the orchestrator commits only at integration | Accepted. Decision 1 and task 1.3 name the task 3.6 commit for capability warnings and the task 2.6 commit for `ICatalogDeckCards` |
| P3 | Stale spec wording: "once a later change adds the reference" and an archive-process scenario | Accepted. Both removed; a budget miss now fails the performance run |
| P3 | "Randomized string hashing" is the wrong rule | Accepted. The platform delta now says no hash code may decide an order or output |
| P3 | Task 3.6's 5.5 notice named the lane | Accepted with the commit fix above |

Closeout pending: the three lanes rereview the Round 5 changes (task 1.2).

### Round 6 (2026-11-20)

All three lanes rereviewed the Round 5 changes. Each finding was checked against the cited source first; all were confirmed (`game.ex` 1272–1300, 5258–5259, 5339–5340, and 5381–5401; `beam_lib.erl` 987; `session_state.ex` 403; `ArchitectureBoundaryTests.cs` 537–540), and none needs a Repository Owner decision.

**Determinism and encoding: closed.** No material findings. Its three P3s are incorporated.

| Severity | Finding | Disposition and change |
| --- | --- | --- |
| P3 | The positive control records pairs in the normal VM after the hooked VM has already finished | Accepted. The normal VM now runs first and records 100 ascending pairs; the hooked VM drops pairs that contain a pre-existing atom, requires at least 20 to remain, and checks that each is reversed |
| P3 | Reading the raw chunk still creates each beam's module name (`beam_lib.erl` 987) | Accepted. Decision 6 says so, and module names land in `preexisting-atoms.txt` |
| P3 | A record's default copy keeps the original's hash source and memo | Accepted. Decision 4 requires a custom copy constructor that points the copy at the original or its source and clears the memo, plus a before-and-after-copy unit test |

**Rules semantics and slicing (1 P2, 2 P3).**

| Severity | Finding | Disposition and change |
| --- | --- | --- |
| N2, P2 | The owner's legal actions legitimately show the owner's library cards through search options and scry payloads, so library invariance cannot hold for them unchanged | Accepted. Decision 7, the spec, and task 5.4: every projection, including the owner's, stays identical; other seats' legal actions stay identical; the owner's legal actions stay identical after the `library_card` and scry `card` payloads are removed, and the export checks each removed payload is the permuted object's own contents |
| P3 | The probe test's expected list would change with the `NotImplementedException` toggle | Accepted. The scanner always runs every rule over the probes; the toggle applies only to the library scan |
| P3 | The call map must handle anonymous functions | Accepted. `-name/arity-fun-N-` maps to its enclosing function |

**Platform and downstream contracts (1 P2, 5 P3).**

| Severity | Finding | Disposition and change |
| --- | --- | --- |
| P2 | The allowlist and bans would reject compiler-emitted references, and no probe catches a scan that skips lambda, local-function, and iterator bodies | Accepted. Decision 10 allows the compiler-emitted members and types by exact name (including `Environment.CurrentManagedThreadId` only inside iterator types), allows `DateTime` and `DateTimeOffset` while banning `DateTime.Today`, the `Now` and `UtcNow` getters, and `TimeZoneInfo.Local`, never excludes generated code from the API or ordering bans, adds lambda, local-function, and iterator probes, and task 2.1 reconciles the allowlist against a skeleton library first |
| P3 | Limit the boundary test's subjects to `Grimoire.Server.*` | Accepted, through the existing scope filter |
| P3 | The suppression scan misses `.editorconfig`, `.globalconfig`, `WarningsNotAsErrors`, and analysis overrides | Accepted. Decision 10 and task 2.1 |
| P3 | 5.7 serializes `ActionInput.to_map` (`session_state.ex` 403) | Accepted. `ActionInput` gets a public `ToTerm()` |
| P3 | Decision 1 cased `TimeProvider` as a variable | Accepted. Fixed |

Closeout: the determinism and encoding lane has no further material feedback. The rules and platform lanes rereview the Round 6 changes (task 1.2).

### Round 6 Closeout (2026-11-20)

The rules semantics and slicing lane and the platform and downstream-contracts lane rereviewed Round 6 and found no material findings; the determinism and encoding lane had already closed in Round 6. The rules lane's last P3 is applied: the owner's `library_card` options are removed as a whole list, identifiers included, and compared as a set. The platform lane's note that "primitives" and "compiler helpers" stay loose until task 2.1's skeleton reconciliation is recorded there. All three lanes named in task 1.2 have closed with no further material feedback.
