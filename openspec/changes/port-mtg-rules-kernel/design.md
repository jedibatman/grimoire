## Context

`port-mtg-rules-kernel` is umbrella child 5.6 (`openspec/changes/modernize-grimoire-platform/`: Decision 2, Decision 3, Decision 7's "Pure rules kernel" row, Gate 3's "Port rules independently", and task 5.6). Its prerequisites, the baseline and bootstrap children, are archived. `migrate-commander-playtesting` (5.7) depends on it.

**Discovery (2026-11-20).** One read-only pass over the umbrella, the governance spec, decision record 0004, the main specs, the Phoenix kernel and its tests, the target backend, and the active drafts drives the decisions below.

**The Phoenix kernel** (frozen reference, read only):

| Area | Modules | Lines |
| --- | --- | --- |
| Facade | `mtg/rules.ex` (legal actions, the untrusted apply boundary, replay) | 591 |
| Game | `mtg/rules/game.ex` (state, setup, priority, stack, mana, casting, resolution, attachments, state-based actions, combat, views, hashing; 37 public functions and 706 private function clauses) | 7,017 |
| Capability schema and bundle | `capability_schema.ex` 945, `capability_classifier.ex` 333, `capability_bundle.ex` 147, `initial_capabilities.ex` 132, `capability_registry.ex` 116, `capability_requirement.ex` 42, `card_capability.ex` 39, `capability_provider.ex` 13 | 1,767 |
| Providers | 14 families under `mtg/rules/capabilities/`, led by `selected_mana_sources.ex` (1,355) | 3,350 |
| Values | `mana_pool`, `cost`, `cost_request`, `activation_cost_request`, `target`, `target_requirement`, `action_input`, `action`, `event`, `player`, `object`, `stack_item`, `format`, `replay`, `snapshot_bundle`, `catalog_card_snapshot`, `deck_commander`, `ruleset_manifest`, `scenario` | 1,138 |
| **Pure kernel total** | `rules.ex` and `rules/**` | **13,863** |
| Persistence-bound, outside the kernel | `mtg.ex` (ingestion and latest selection) 317, `ruleset.ex`, `rule_entry.ex`, `banlist_snapshot.ex`, `banlist_entry.ex`, `ruleset_parser.ex` (pure) 98, `card_snapshot_adapter.ex` (Ecto row in, snapshot out) 220 | 890 |

Its in-scope tests are `rules_test.exs` (166 tests, 12,786 lines), `capability_bundle_test.exs` (64 tests, 4,820 lines), `contracts_test.exs` (3), `scenario_test.exs` (3), `capability_coverage_test.exs` (6), `card_snapshot_adapter_test.exs` (5), and `rulesets_test.exs` (4; its parser assertions are in scope and its persistence assertions go to 5.7), 251 in all. No test pins a hash literal; Phoenix tests compare runs with each other. No rules data lives under `src/priv`.

**How Phoenix hashes.** Every hash is lowercase hex SHA-256 over `:erlang.term_to_binary/1` of a canonical term:

- `SnapshotBundle.digest/1`: structs become maps carrying `__struct__` as the module name string, maps become key-sorted pair lists, and tuples become lists, recursively.
- `Game.state_hash/1`: the game struct minus `snapshot_bundle`, `seats`, and `state_hash`; structs and maps become key-sorted pair lists without `__struct__`; tuples are left as tuples, so a map inside a tuple is encoded as a raw map.
- `Event.hash/1`: the event minus `hash`, with maps sorted the same way.
- Keys sort by `to_string(key)`.
- The deterministic shuffle (`game.ex` `deterministic_shuffle/3`, private) sorts objects by `sha256(term_to_binary({seed_component, player_component, object_id}))`. At game creation the components are the game seed and the player identifier. For a mulligan they are the game seed and the string `"<player>:mulligan:<count>"`, which takes the player position (`game.ex` 6744–6748). For a library search they are the tuple `{game_seed, stack_item_id, :library_search}` and the player identifier (`game.ex` 3120).
- **The state hash is a stored field, not a function of the current state.** `emit/6` appends the event and then stores `state_hash(game)`, and a few transitions call `recompute_state_hash/1`. Other edits do not: `Rules.advance_until_choice/2` sets `status: :waiting` without rehashing (`rules.ex` 302), and the tests edit state directly (about 450 lines use `complete_setup`, `put_test_*`, `put_in`, `update_in`, or `Map.put`) and call `refresh_state_hash/1` 88 times only where they choose to. The untrusted boundary compares the caller's hash with the stored field (`rules.ex` 465). So `game.state_hash` can legitimately differ from `Game.state_hash(game)`, and parity means reproducing the stored value. `maybe_finish_game/1` also sets `status: :finished` without rehashing (`game.ex` 4527), but both of its callers emit afterward: the first at `game.ex` 1015, and the second inside `apply_commander_damage_losses`, which `assign_combat_damage` follows with `check_state_based_actions` (496–498). Its change therefore never reaches a boundary unhashed.

Byte-level parity therefore depends on ETF details: atoms versus binaries, `SMALL_INTEGER_EXT` versus `INTEGER_EXT`, and `STRING_EXT` for any list of 0–255 integers. A `DateTime`'s `microsecond: {0, 0}` becomes `[0, 0]` and is encoded as a two-byte string. The Phoenix image runs OTP 26.2.5.2; the parity toolchain runs OTP 28.4.2, and CI pins 28.4.1. All three default to UTF-8 atoms and new floats.

**How OTP orders small maps (experiment, 2026-11-20).** A map of at most 32 pairs is a flatmap, and `term_to_binary/1` writes its pairs in the flatmap's internal key order. On OTP 26 and later that order is not Erlang term order. Read-only `erl` runs on OTP 26.2.5.2 (inside the locally built Phoenix image, whose base is `hexpm/elixir:1.19.5-erlang-26.2.5.2`, with no network), 28.4.2, and 29, with atoms created at run time from command-line arguments so that the compiler could not fold them into module literals, gave the same result on all three:

| Keys | Encoded pair order | Stable across VM runs? |
| --- | --- | --- |
| two top-level atoms, `zzz_dyn` created before `aaa_dyn` | `zzz_dyn`, `aaa_dyn` (atom-index order); reversing creation reversed the bytes and the SHA-256 | no |
| binaries `<<>>`, `"a"`, `"ab"`, `"b"`, `"zz"`, `"é"` | bytewise, shorter prefix first (term order) | yes |
| integers from −10^20 to 10^20 | numeric (term order) | yes |
| integers and floats `2`, `1.5`, `1`, `1.0`, `-3.0`, `-7` | `-7`, `1`, `2`, `-3.0`, `1.0`, `1.5`: every integer, ascending, before every float, ascending, which is not term order | yes, but not term order |
| integers and binaries `-1`, `9`, `"0"`, `"a"` | `-1`, `9`, `"0"`, `"a"` (term order) | yes |
| 40 binary keys reduced to 30 by `maps:without` | term order; the shrunken map is written like a flatmap | yes |
| mixed classes (integer, atom, binary) | numbers, then atoms, then binaries; atoms among themselves by index | only with at most one atom key |
| tuples, lists, or maps whose elements are atoms | term order by atom name | yes |

`term_to_binary(Map, [deterministic])` restores term order, but Phoenix calls `term_to_binary/1`. So a hashed term that contains a raw map with two or more atom keys gets a digest that depends on atom creation order, which depends on module load order. Phoenix's canonicalizers turn every map they reach into a sorted pair list, so the risk is limited to maps they do not reach: maps inside tuples in the game-state and event forms, and maps inside a shuffle seed. A Phoenix walk of 2,500 steps (see Decision 11) contained no raw map in its final canonical state. That is a first data point, not proof; Decisions 3 and 6 make it a checked rule. An earlier load-order experiment proved nothing: it read the kernel's 2,049 atom names with `beam_lib:chunks(Beam, [atoms])` and then created them in reverse order, but that reader creates every atom it returns (`chunk_to_data(atoms)` calls `binary_to_atom`, OTP 28.4.2), so the names already existed in file order before the reverse pass ran. Decision 6 reads the raw `AtU8` chunk instead, which returns a binary and creates nothing; a check confirmed that `deterministic_shuffle` does not exist as an atom after that read. Even a correct reverse preload is weaker than it looks: atoms that already exist when the VM boots or when Mix loads (for example `id` and `type`, used by `supervisor`, and `black`, `red`, `green`, `blue`, and `white`, which `IO.ANSI` defines and which are also the mana-pool keys) keep the same index in both VMs, so it cannot reorder them (Decision 6 bounds this).

**Consumers outside the kernel.**

- `Decks.CommanderValidationReport` (5.5's capability) calls `CardSnapshotAdapter` and `CapabilityBundle.build/2` for eligibility, legality, color, and capability warnings.
- `Decks.PlaytestAdapter`, `PlaytestReadiness`, `PlaytestCoverage`, `Playtest.SessionState`, `Playtest.OpponentPolicy`, and `mix grimoire.playtest.coverage` (5.7's capability) build bundles and fingerprints with their own canonicalizer, hash AI tie-breaks with `term_to_binary`, and drive the facade.

**Ingestion and data.** Rules ingestion (`Mtg.ingest_ruleset_*`) has no runtime caller; only tests and an interactive shell reach it. Banlist ingestion is likewise callable only from code. Ownership is settled by the owner decision in Decision 1.

**The target today.** `src/backend/Grimoire.slnx` holds `Grimoire.Server`, two test projects (`Grimoire.Server.Tests` with xunit.v3 and ArchUnitNET, and `Grimoire.Server.IntegrationTests` with xunit.v3), and `Grimoire.Server.OperationsSpikeHost`. Each test project imports `src/backend/Directory.Build.props` and has its own `Directory.Packages.props` that imports the backend one; `global.json` selects Microsoft.Testing.Platform as the test runner, so no runner package is referenced. `Directory.Build.props` sets `net11.0`, warnings as errors, analyzers at `latest-recommended`, and `Deterministic`. `Features/Catalog/Internal/Rules/*ProductRule.cs` are catalog presentation policies under the `IProductRule` architecture marker, unrelated to MTG game rules. `Dockerfile.target` restores and publishes only `Grimoire.Server.csproj`, and CI builds and tests the whole solution. Nothing in the target references a rules kernel yet.

## Goals / Non-Goals

**Goals:**

- A pure C# kernel whose outputs are byte-identical to Phoenix for every exported golden: digests, state and event hashes, legal actions, projections, errors, and replay outcomes.
- An explicit, versioned hash contract that both stacks satisfy, replacing "opaque, no wire serialization".
- Proven viewer redaction, a closed unsupported-outcome catalog, capability-layer parity, purity, and a performance budget.
- A stable public surface that 5.5 and 5.7 can build on without reaching into internals.

**Non-Goals:**

- **Playtest sessions, AI, readiness, adapter fingerprints, coverage commands, and transports:** all of these belong to `migrate-commander-playtesting` (5.7).
- **Commander construction validation and the banlist read side:** these belong to `migrate-decks-and-import` (5.5).
- **Ruleset and banlist writers, tables, and operator commands:** these belong to `migrate-commander-playtesting` (5.7), by the owner decision in Decision 1.
- **Database access:** no persistence, no schema, no migration step. The preserved database is never read or written.
- **Rules fixes or new card support:** any change that alters a golden needs its own OpenSpec change.
- **A `Grimoire.Server` reference, the Dockerfile, Compose, or CI workflow edits:** 5.5 or 5.7 adds the first server reference.

## Decisions

### 1. Capabilities, handoffs, and scope

This child modifies `mtg-rules-capabilities`, as the umbrella assigns, and adds one `modern-dotnet-platform` requirement:

- **Why `modern-dotnet-platform`:** the umbrella's handoff table already lists "later pure game kernel" among that capability's enduring outcomes, and the library's dependency and purity rules belong beside the feature-first rule. Orchestrator decision: add one requirement rather than restating "Feature-First .NET Modular Monolith".
- **Why the hash contract is stack-neutral:** Phoenix already produces exactly these bytes, so writing the contract without "on the target" keeps the frozen reference conformant. Requirements about the C# library itself say "the target rules library".
- **Why the baseline requirements stay:** "Safe Current-Legal-Action Application", "Explicit Partial Conformance", "Validated Composable Capability Providers", and "Verified Typed Primitives" are stack-neutral. The target proves them through goldens, and the deltas add target requirements beside them. Only "Pure Snapshot-Bound Deterministic Kernel Contracts" is modified, to replace its no-serialization sentence.

Routing of the baseline requirements (orchestrator decision; umbrella edits in task 1.3):

| Baseline requirement | Owner after this change |
| --- | --- |
| Pure Snapshot-Bound Deterministic Kernel Contracts; Safe Current-Legal-Action Application; Explicit Partial Conformance; Validated Composable Capability Providers; Verified Typed Primitives | this child, in full |
| Regeneratable Deterministic Capability Coverage Inventory | this child: the classifier, requirement records, and group ordering. 5.7: both command modes, the selected-table assembly, the fingerprints, and the JSON report |
| Versioned Rules And Banlist Provenance, banlist half | 5.5: the banlist table shape (create or adopt and verify), the web role's `SELECT`-only grant, the latest-completed reader, and the two reader scenarios. 5.7: the banlist writers, ingestion, operator commands, and the two ingestion scenarios |
| Versioned Rules And Banlist Provenance, ruleset half | this child ports the pure structure parser. 5.7: the ruleset tables, ingestion, the rules-ingest command, and latest-completed selection |

**Owner decision (Repository Owner, 2026-11-20), formerly OD-1.** `migrate-commander-playtesting` (5.7) owns the ruleset and banlist tables and their operator commands, including a rules-ingest command built on this kernel's pure `RulesetStructureParser`.

**Reconciliation (orchestrator, 2026-11-20).** Commander validation in `migrate-decks-and-import` (5.5) must read banlists before 5.7 exists. So 5.5 still creates or adopts and verifies the banlist table shape and reads it for validation, with the web role holding `SELECT` only. 5.7 adds the writers and extends the grants when it does. The 5.5 draft records the same split. This child is unaffected beyond the routing above: it stays pure, owns no table, and only publishes the parser.

Handoffs, appended to the umbrella in the planning commit:

| To | Handoff |
| --- | --- |
| `migrate-decks-and-import` (5.5) | Consume `Grimoire.GameRules` for Commander construction: `CardSnapshotNormalizer` and `CapabilityBundle.Build` for capability warnings (Phoenix `CommanderValidationReport` uses both). Do not reimplement them. Decks maps catalog rows onto the library's `CatalogCardFacts` record; Catalog never references the library. 5.5 derives its `ICatalogDeckCards` contract field for field from `CatalogCardFacts`, which this child freezes in its task 2.6 commit, the Slice 2 commit (Decision 8), so 5.5's `ICatalogDeckCards` work waits for that commit. 5.5's capability-warning tasks wait for this child's task 3.6 commit, the Slice 3 integration commit that lands lane C's `CardSnapshotNormalizer` and `CapabilityBundle.Build`; lanes are never committed on their own (Decision 16). 5.5 passes `builtAt` as `ElixirDateTime.FromDateTimeOffset(TimeProvider.GetUtcNow(), 6)`, matching Phoenix's `DateTime.utc_now()` (Decision 13). 5.5 adds the first `Grimoire.Server` reference and the `Dockerfile.target` copy and restore lines for `Grimoire.GameRules.csproj`. The architecture rule that only `Decks` and `Playtesting` may reference the library already exists from this child (Decision 10) |
| `migrate-commander-playtesting` (5.7) | Build sessions, the AI, readiness, the adapter, and the coverage commands on the public library surface (Decision 13). Pass the adapter's fixed `builtAt` as the Unix epoch at precision 0, matching `@deterministic_built_at ~U[1970-01-01 00:00:00Z]` (`playtest_adapter.ex` 23), and the ruleset and banlist manifests as `Term` maps, as the adapter does (81–108). Port the adapter's own canonicalizer (dates as ISO 8601 strings) and the AI tie-break hash on the library's `Term` and `EtfEncoder`, under the same raw-map rule (Decision 3). Never expose the omniscient projection to a browser. Extend the golden export for adapter, session, and AI parity. Own the Catalog read projection for Commander-legal snapshots used by the catalog coverage mode. Own the ruleset and banlist tables' writers, the ruleset tables, ingestion, the rules-ingest command on `RulesetStructureParser`, latest-completed ruleset selection, and the "missing or incomplete ruleset" readiness input (owner decision above) |

### 2. Library placement

`src/backend/Grimoire.GameRules/Grimoire.GameRules.csproj` is a plain `Microsoft.NET.Sdk` class library under the shared `Directory.Build.props`. It has no package references and no project references. `tests/Grimoire.GameRules.Tests/` follows the existing test projects (Context): it imports `src/backend/Directory.Build.props`, takes package versions from its own `Directory.Packages.props`, which imports the backend one, and references only the library and `xunit.v3`; Microsoft.Testing.Platform comes from `global.json`, not a package. Both projects join `Grimoire.slnx`. `tests/Grimoire.Server.Tests` gains one test-only project reference to the library for the reference-boundary test (Decision 10); no `src/backend` project references it in this change.

This is not a project per feature. Decision record 0004 and umbrella Decision 3 name the pure game-rules library as the one allowed exception, because the kernel has no endpoints, persistence, or composition of its own. It is the shared engine for two features, and a separate assembly is how the BCL-only rule is enforced. The library is not a feature, so it gets no `Features/Rules` folder, no `IFeatureModule`, and no `IProductRule` marker.

Namespaces:

| Namespace | Contents |
| --- | --- |
| `Grimoire.GameRules.Terms` | `Term` and its cases, `MapKeyOrder`, `EtfEncoder`, `ErlangTermOrder`, `Utf8OrdinalComparer`, `SortedKeyed`, `StableSort`, `RawMapRule`, the three canonicalizers, `CanonicalHash`, `TermJson` (the golden codec) |
| `Grimoire.GameRules.Snapshots` | `CatalogCardFacts`, `CatalogCardSnapshot`, `CardSnapshotNormalizer`, `SnapshotBundle`, `RulesetManifest`, `DeckCommander`, `ElixirDate`, `ElixirDateTime` |
| `Grimoire.GameRules.Capabilities` | `CardCapability`, `CapabilitySchema`, `ICapabilityProvider`, `CapabilityRegistry`, `Providers/*`, `InitialCapabilities`, `CapabilityBundle`, `CapabilityClassifier`, `CapabilityRequirement`, `CoverageGrouping` |
| `Grimoire.GameRules.Engine` | `RulesEngine` (facade), `Game` and its partial files, `Player`, `GameObject`, `StackItem`, `ManaPool`, the cost, target, and input records, `GameAction`, `GameEvent`, `Format`, `Viewer`, `Replay`, projections, `RulesError` |
| `Grimoire.GameRules.Scenarios` | `Scenario` |
| `Grimoire.GameRules.Provenance` | `RulesetStructureParser` |

### 3. Canonical term and hash contract `etf-sha256-v1`

**Term model.** `Term` is a closed, immutable hierarchy: `TermAtom`, `TermBinary` (bytes), `TermInteger` (`BigInteger`-backed), `TermFloat`, `TermList`, `TermTuple`, and `TermMap`. The prefixed names avoid identifiers that match type keywords (CA1720), and `TermList` and `TermMap` expose immutable members instead of implementing `IEnumerable` (CA1710). `nil`, `true`, and `false` are atoms. `ErlangTermOrder` implements Erlang term order for this subset: numbers, then atoms, then tuples (by arity, then elements), then maps (by size, then keys, then values), then lists, then binaries (bytewise). Integers and floats compare numerically. All string ordering anywhere in the library compares UTF-8 bytes, never culture or UTF-16 order.

**Encoder.** `EtfEncoder` writes version byte 131, then:

| Term | Tag |
| --- | --- |
| integer 0–255 | `SMALL_INTEGER_EXT` (97) |
| other 32-bit signed integer | `INTEGER_EXT` (98), big-endian |
| larger integer | `SMALL_BIG_EXT` (110) up to 255 digit bytes, else `LARGE_BIG_EXT` (111); sign byte, little-endian magnitude |
| float | `NEW_FLOAT_EXT` (70), IEEE 754 big-endian |
| atom | `SMALL_ATOM_UTF8_EXT` (119) up to 255 bytes, else `ATOM_UTF8_EXT` (118); module atoms carry the `Elixir.` prefix |
| binary | `BINARY_EXT` (109) |
| tuple | `SMALL_TUPLE_EXT` (104) up to arity 255, else `LARGE_TUPLE_EXT` (105) |
| empty list | `NIL_EXT` (106) |
| proper list of only integers 0–255, length at most 65,535 | `STRING_EXT` (107) |
| other list | `LIST_EXT` (108), elements, `NIL_EXT` tail |
| map allowed by the raw-map rule | `MAP_EXT` (116): integer keys in ascending numeric order, then binary keys in bytewise order |

**Raw-map rule.** A raw map is a map that reaches the encoder as a map, because no canonicalizer turned it into a sorted pair list: a map inside a tuple in the game-state or event form, or a map inside a shuffle seed. The contract allows a raw map only when:

- it has at most one pair (any key the table can encode), or
- it has at most 32 pairs and every key is an integer or a binary.

Why this rule, from the experiment in Context:

- **Atom keys are excluded.** Two or more top-level atom keys are written in atom-index order, which changes with module load order, so no implementation can reproduce them reliably. One atom key beside non-atom keys would be stable, but nothing in the kernel needs it, and a narrower rule is easier to check.
- **Float keys are excluded.** OTP writes every integer key before every float key, which is not term order. Excluding floats keeps one comparator for map keys, and no kernel map is keyed by floats.
- **Compound keys are excluded.** Tuple, list, and map keys were stable by atom name in the experiment, but nothing needs them, and every allowed key type should be one whose order is proven by an encoding vector.
- **More than 32 pairs is excluded.** Larger maps are hash maps, written in internal hash order.
- **Integer and binary keys are allowed.** For them, OTP order equals Erlang term order on OTP 26 to 29, independent of load order. The OTP 26 cross-check (task 2.4) confirms it on the Phoenix image's version.

`RawMapRule` is the one implementation of this check. `EtfEncoder` throws `UnsupportedCanonicalTermException` for a disallowed raw map or any term outside the table instead of guessing, and the golden export applies the same rule to Phoenix's own hashed terms (Decision 6).

**Canonicalizers.** There are three, named after their Phoenix functions and each ported exactly: `BundleCanonical` (structs carry `__struct__` as the module-name binary, and tuples become lists), `GameCanonical` (structs drop `__struct__`, and tuples are kept raw, so the raw-map rule applies inside them), and `EventCanonical` (also keeps tuples raw). Each one sorts map pairs by the UTF-8 bytes of the key's string form (`Utf8OrdinalComparer`). Elixir's sort is stable, so a tie keeps the map's internal order. A tie needs two keys with equal string forms, which must be of different types (an atom `:a` and a binary `"a"`, or an integer `1` and a binary `"1"`); two atoms can never tie. In a map of at most 32 pairs, internal order puts numbers before atoms before binaries, so the canonicalizers break a tie by that type rank. In a larger map the tie order is hash order, so the canonicalizers refuse a tie there with `UnsupportedCanonicalTermException`, and the export check flags it.

**Key string form.** "String form" means Elixir's `to_string/1` of the key:

- a binary is itself;
- an atom is its name, so `nil` is the empty string, `true` and `false` are their names, and a module atom keeps its `Elixir.` prefix;
- an integer is its decimal text, with a leading `-` when negative, so `10` sorts before `9`;
- a float, tuple, list, or map key is refused. Tuples and maps have no `String.Chars` implementation, so Phoenix raises on them. Lists have one (`string/chars.ex` 52), but a list prints as a charlist or raises on a non-character element, and floats print too; no kernel map is keyed by a list or a float, so both stay outside the contract.

Vectors cover a `nil` key beside a `""` key (a tie: the atom comes first), integer keys whose decimal text sorts differently from their value, and a negative integer key.

**Structs in events.** Phoenix's event canonicalizer has no struct clause, and `Enum.sort_by/2` raises on a struct, so no Phoenix event can carry a struct in its metadata. `EventCanonical` therefore refuses any map that has a `__struct__` key, with a refusal vector.

**Map key order.** `TermMap` stores its pairs in `MapKeyOrder`, an exact total order: integers ascending, then floats ascending, then atoms by UTF-8 name, then tuples, maps, lists, and binaries in term order. For integer and binary keys this is OTP's flatmap order (Context), and it keeps `1` and `1.0` as distinct keys. `ErlangTermOrder` compares `1` and `1.0` as equal, as Erlang's `==` does, so it orders values and sort keys but is never a map-key comparer. `TermJson` writes map pairs in `MapKeyOrder`.

**Step digests.** A recorded legal-action digest or projection digest (Decision 6) is `etf-sha256-v1` over the `GameCanonical` form of the legal-action list or the projection: structs drop `__struct__`, maps become sorted pair lists, and tuples, such as viewer selectors or error payloads, stay raw under the raw-map rule. Encoding vectors cover a digest of each kind, and the export's raw-map check covers every digest it records.

**Hash contract.** `etf-sha256-v1` means lowercase hexadecimal SHA-256 of these bytes. It is a library constant and is never added to a hashed structure, so Phoenix digests stay reproducible. The state model never adds, removes, or renames a hashed field. Every record mirrors its Elixir struct's full field set, including defaults, and every Elixir map-typed field stays a `TermMap`, so key presence versus `nil` is preserved exactly.

**Contract lifetime (orchestrator decision, 2026-11-20, formerly OD-2).** `etf-sha256-v1` is the kernel's permanent, versioned contract, not a bridge until Phoenix retirement. The encoder is small, tested, and needed for shuffle parity anyway, and a successor would change every hash and shuffle for no user-visible gain. A later change may still introduce a new contract identifier together with a new engine version under Decision 5's regeneration rule; it never redefines `etf-sha256-v1`.

The contract is published for 5.7, whose adapter fingerprints and AI tie-breaks use the same encoder with their own canonicalizers.

### 4. Deterministic state model and action application

- **State:** immutable records. Sequences use `ImmutableArray` or `ImmutableList`. Every keyed collection uses `ImmutableSortedDictionary` or `ImmutableSortedSet` with `Utf8OrdinalComparer` for string keys or `MapKeyOrder` for `Term` keys; `ErlangTermOrder` treats `1` and `1.0` as equal, so it orders sorts and values but never keys. Hash-ordered collections (`ImmutableDictionary`, `ImmutableHashSet`, `Dictionary`, `HashSet`, `FrozenDictionary`, `FrozenSet`, and `ConcurrentDictionary`) are banned from the library entirely, because they enumerate in hash order, which randomized string hashing changes per process, and a ban on `string.GetHashCode` cannot see the calls the BCL makes inside them. `StringComparer.Ordinal` is not enough either: it orders UTF-16 code units, which differs from UTF-8 byte order for characters above U+FFFF against U+E000–U+FFFF. Decision 10's IL test enforces both rules. Elixir structs with fixed fields (Game, Player, Object, StackItem, Event, Action, ActionInput, ManaPool, Target, the cost records, SnapshotBundle, CapabilityBundle, CardCapability, CatalogCardSnapshot) become typed records with one `ToTerm()` each. Elixir map-typed fields whose keys vary (`setup`, `combat`, `commander_*`, `metadata`, `payload`, `counters`, ability and effect shapes, event metadata) stay `TermMap` with typed accessors. Capability abilities and effects are validated by the ported closed schema and executed from the validated `Term` shapes. This avoids a second shape vocabulary that could drift from the hashed form.
- **Identifiers and seeds:** player, object, and action identifiers are strings encoded as binaries. A seed is a `Term`, restricted to a binary or an integer (5.7 passes a UUID string). Phoenix tests also use integers.
- **Sorting:** every Phoenix `Enum.sort` and `Enum.sort_by` (for example `rules.ex` 106, 122, and 129 and `game.ex` 1323, 4992–5053, and 5389) is a stable sort in term order, bytewise for binaries. The library sorts only through `StableSort`, which wraps the stable LINQ `OrderBy` with an explicit `Utf8OrdinalComparer`, `ErlangTermOrder`, or a composite of them for tuple keys. Unstable sorts and comparer-less sorts are banned (Decision 10).
- **Iteration order:** Phoenix iterates a small map in its internal order (numbers, then atoms by atom index, then binaries) and a map of more than 32 keys in hash order. The library iterates its sorted collections in `MapKeyOrder`, which equals Phoenix only for integer- or binary-keyed maps of at most 32 keys. So every Phoenix site that iterates a map and lets the order reach a hashed or observable output (an event sequence, a hash input, a legal-action list, a projection, an error payload, or a capability record) must have only integer or binary keys and at most 32 of them, or its order must be proven irrelevant. Task 2.7 completes the inventory below; a site that fails both tests stops for the Repository Owner rather than being emulated.
- **Map iteration inventory, first pass (grep over `Map.values`, `Map.keys`, `Map.to_list`, `Enum` and `for` over maps, and pair-destructuring callbacks in `rules.ex` and `rules/**`, 2026-11-20):**

  | Site | Map and keys | Order reaches | First-pass disposition |
  | --- | --- | --- | --- |
  | `game.ex` `check_state_based_actions` (`game.players` filter for losing players) | players; binary ids; exactly 4 (seat count is validated) | order of `player_lost` events | term order; safe |
  | `game.ex` `apply_commander_damage_losses` (nested reduce) | `commander_damage`; binary player and designation ids | order of `commander_damage_loss` events | term order while each level has at most 32 keys; safe |
  | `game.ex` `mulligan_player_ids` | `setup.mulligan_declarations`; binary player ids | mulligan order, shuffle calls, and events | term order; safe |
  | `game.ex` `blocker_ids_for_attacker` | `combat.blockers`; binary object ids | blocker order in damage assignment | term order up to 32 blockers; more than 32 is a hazard the walks must cover or the owner must accept |
  | `game.ex` `opponent_battlefield_objects`, `battlefield_objects`, `continuous_modifiers`, `ensure_no_lethal_commanders`, `target_options` (the last re-sorts by id) | players; binary ids | cost-reduction and modifier order, keyword lists, the `commander_replacement_required` payload | term order; safe |
  | `capabilities/selected_mana_sources.ex` `output_mana_entries` (`Enum.frequencies`) | binary color codes | the order of `produces` entries in a capability record | term order; safe |
  | `game.ex` `commander_objects_for_player` (`Map.take(player.zones, …)` then `Map.values`) | zones; atom keys | none: folded into a `MapSet` | order irrelevant |
  | `mana_pool.ex` `add` and `unrestricted_total` | mana colors; atom or binary keys | none: commutative sums | order irrelevant |
  | `rules.ex` `normalize_caller_args` | caller arguments; atom or binary keys | which failure ends the scan, but every failure is `unexpected_action_args` | order irrelevant |
  | `game.ex` destroy-all `map_reduce`, view and rebuild `Map.new` calls, `remove_lost_player_combat_assignments`, `capability_schema.ex` key-set checks, `capability_bundle.ex` unsupported ids (re-sorted), `scenario.ex` player summary | various | a rebuilt map, a boolean, or a re-sorted list | order irrelevant |

  The first pass found no atom-keyed iteration whose order is observable. The grep cannot see every case, for example a map passed through a variable into `Enum`, so task 2.7 finishes the inventory by reading every `Enum`, `for`, and `Map` call in the kernel and records the result in Implementation Evidence.
- **Facade:** `RulesEngine` mirrors `Grimoire.Mtg.Rules`: `NewGame`, `View`, `LegalActions`, `ApplyAction` (trusted), `ApplyLegalAction` (untrusted), the direct trusted transitions, `AdvanceUntilChoice`, `Replay`, `ReplayFromGame`, and `EventHash`. Every operation returns `RulesResult<Game>`, either `Ok(game)` or `Error(RulesError)`, and never throws for a rules outcome.
- **Untrusted boundary:** checks run in Phoenix's order. First, actor and viewer alignment (`unauthorized_viewer`). Second, the state hash (`stale_game_state`). Third, current legal-action membership (`illegal_action_id`). Fourth, caller-argument binding. Caller arguments arrive as a `TermMap` whose keys may be atoms or binaries, because Phoenix accepts both (`rules.ex` 497–529); an atom key and a binary key with the same name are therefore representable and return `unexpected_action_args`, as in Phoenix. Binary keys are normalized to the declared atom keys, a duplicate or undeclared key returns `unexpected_action_args`, and an engine-bound key returns `engine_bound_action_arg`. The actor check accepts the viewer as the player identifier or as the `{:player, id}` tuple (`rules.ex` 461–462). The bound arguments then hash as atoms, as in Phoenix. This settles the umbrella compatibility row for `Action.input_keys`: the string boundary is preserved, and the internal atom form exists only as hashed terms.
- **State hash, stored semantics:** `Game.StateHash` is Phoenix's stored field (Context), not a function of the current value. The transitions that call `emit` or `recompute_state_hash` set it; every other edit, such as `AdvanceUntilChoice`'s status change or an injected test state, leaves it unchanged. To avoid Phoenix's quadratic rehash at every `emit`, a setting point records a reference to the immutable `Game` value at that point, its hash source, and `StateHash` is computed lazily from the source and memoized on the source. A non-emitting edit, a `with` copy, carries the same hash source, so it reports the old stored value exactly as Phoenix does, and no memo ever belongs to the edited copy. A setting `Game` has a `null` hash source, meaning itself, because an immutable record cannot reference itself; a copy references the setting value; and a state decoded for an `inject` step (Decision 6) carries a source that holds the recorded stored hash as a fixed value. `Game` defines its own copy constructor, which every `with` expression calls: the copy's hash source is the original when the original is a setting value, or the original's source otherwise, and the copy's memo starts empty. A unit test shows that the stored hash reads the same before and after a copy, whichever is read first. `Game`'s `Equals` and `GetHashCode` exclude the hash source and the memo, so equality never walks a chain of earlier states. The memo is an immutable string published with `Interlocked.CompareExchange`, so threads that read one value concurrently compute the same hash and all observe one published instance. An internal `ComputeStateHash` gives the current value's hash for tests and the decoder. Each event caches its encoded bytes in the `GameCanonical` form, which is how the event appears inside the state hash: a sorted pair list that includes the event's `hash` field. That is not the `EventCanonical` form behind `Event.hash`, which drops `hash`; that form is encoded once, when the event is built, to compute the hash. A state hash then costs one streaming SHA-256 pass that encodes the non-event fields and copies the cached event bytes, without re-encoding history.
- **Concurrency:** no static mutable state. Distinct `Game` values may be used from different threads. One game is a value, so the caller serializes commands on it (5.7's session does).

### 5. Replay and versioning

- **Replay:** `Replay` carries format, seats, seed, snapshot digest, and the ordered actions. `RulesEngine.Replay` verifies the digest first (`snapshot_digest_mismatch`), then applies each action through the trusted path and stops at the first error with its index and code. Phoenix's `replay/2` returns only `{:error, reason}`, without an index (`rules.ex` 335–342), so the index is a sanctioned addition: goldens assert the code, and the index is checked against the position the export observed.
- **Versions:** `SnapshotBundle` keeps Phoenix's defaults, `engine_version: "m4-foundation-v1"` and `rng_algorithm: "sha256-sort-v1"`. Both are inside the digest, so a replay is bound to them. The library also exposes `KernelContract` (`etf-sha256-v1`, the two version strings, and the capability schema version) for 5.7's diagnostics and coverage reports.
- **Regeneration rule:** while Phoenix exists, goldens are regenerated only from Phoenix, never from the target. After Phoenix retirement, a change that alters any golden must bump `engine_version` (or the capability bundle version for capability-only changes), regenerate the affected goldens from the target, and show the reviewed diff in its own OpenSpec change. A golden file's manifest records the Phoenix commit, OTP and Elixir versions, the export script version, and the contract.

### 6. Golden export and replay

**Export** (`scripts/target/rules-goldens/`, read only, outside `src/`, so the Phoenix freeze holds):

- **Toolchain:** the parity toolchain (`mise exec elixir@1.19.5-otp-28 erlang@28.4.2`), run from the repository root. The full pure export is also rerun inside the Phoenix image's toolchain (Elixir 1.19.5, OTP 26.2.5.2) and must produce a byte-identical tree, ignoring only the manifest's runtime fields: task 2.4 does this for the encoding and new-game goldens, and task 5.2 for the whole corpus.
- **Modes:**
  - `pure`: `mix run --no-start … --mode pure`. No database. It calls `Grimoire.Mtg.Rules*`, the pure `RulesetParser`, and `CardSnapshotAdapter.from_oracle_card/1` over in-memory `%OracleCard{}` structs with fixed identifiers that mirror the adapter tests' fixture attributes, so those tests need no database.
  - `catalog`: runs against a disposable parity database seeded with `mix catalog.bootstrap mtg` by the `migrate-catalog-read-api` recipe. It starts only the Repo and reads in one read-only transaction. For every Commander-legal Oracle card it exports the facts `CardSnapshotAdapter` reads, the resulting snapshot, the capability record, and the classifier output.
  - `coverage`: the Phoenix coverage report for the same database comes from `mix grimoire.playtest.coverage --commander-catalog --json`, which calls `app.start` and would start Oban with its queues, pruner, and cron plugins. The wrapper runs under `mix run --no-start`, sets the `Grimoire` `Oban` configuration to `testing: :manual` (no queues and no plugins, so no cron) before anything starts, runs the task, and fails if the `oban_jobs` row count changed.

  Catalog and coverage outputs go to the ignored `.tmp/rules-goldens/`. A curated subset is committed: every card a provider claims, every basic land, 300 stratified unsupported cards, and adapter edge cases.
- **Hash-site capture and the raw-map check:** for each hash site the export rebuilds the exact term Phoenix hashes with a script-side copy of the three canonicalizers, and first proves the copy faithful: the rebuilt term's `etf-sha256-v1` must equal Phoenix's own value (`SnapshotBundle.digest/1`, `Game.state_hash/1`, or the event's stored `hash`). Only then does it walk the term for disallowed raw maps and large-map ties. `deterministic_shuffle/3` is private, so the export observes it with local call tracing: `:erlang.trace(self(), true, [:call])` turns on call tracing for the export process, which runs every walk and trace itself, and `:erlang.trace_pattern({Game, :deterministic_shuffle, 3}, [{:_, [], [{:return_trace}]}], [:local])` matches the private function and also reports its return value. The export records each call's seed and player components and its returned order, and checks that sorting by the documented tuple hash reproduces the library order Phoenix produced. Step digests (Decision 3) pass the same check. A violation fails the export, writes nothing, and names the site, the canonical path, and the keys.
- **Stored-hash check:** at every recorded boundary the export compares `game.state_hash` with `Game.state_hash(game)`. A difference is allowed only from a non-emitting edit that the trace declares (an `inject` step or `advance_until_choice`) until the next transition that sets the hash (`emit` or `recompute_state_hash`), and every step in that span records both values. Any other difference fails the export.
- **Load-order rerun (pure mode only):** every pure export runs in two separate VMs. The second VM runs a boot hook, passed with `ELIXIR_ERL_OPTIONS="-eval …"`, before Elixir and Mix load the project. The hook:
  1. reads the atom names of the `Grimoire.Mtg.Rules*` beams and the export's scenario modules from the raw atom chunk, `:beam_lib.chunks(path, [~c"AtU8"])`, which returns the chunk as a binary, loads no module, and creates no atom except each beam's module name, which `beam_lib` extracts from every atom chunk it reads (`beam_lib.erl` 987); the named `atoms` chunk would create every atom it returns (Context). Module names are recorded in `preexisting-atoms.txt` like any other atom that exists before step 4. The parser handles both chunk layouts: a positive count with one-byte name lengths (OTP 26) and a negative count with compact-encoded lengths (OTP 28);
  2. asserts that no `Grimoire.Mtg.Rules*` module is loaded yet;
  3. writes the names that already exist (where `binary_to_existing_atom/2` succeeds) to `.tmp/rules-goldens/preexisting-atoms.txt`;
  4. creates the rest with `binary_to_atom/2` in descending UTF-8 byte order.

  The normal VM runs first. A positive control then proves the reorder took effect. After its export, the normal VM draws 100 pairs of kernel atom names for which `term_to_binary(%{a => 0, b => 0})` writes the two keys in ascending name order, and records the pairs and bytes. The hooked VM runs second, discards every recorded pair that contains an atom from its `preexisting-atoms.txt`, requires at least 20 pairs to remain, and must write every remaining pair the other way round, because its hook created those atoms in descending order. Choosing ascending pairs makes the difference certain when the hook worked, so the control cannot pass by chance or fail by sampling. The two golden trees must be byte-identical. The rerun can only detect an order that depends on atoms the hook created. Atoms that exist before the hook (for example `id` and `type` from `supervisor`, and the mana colors `white`, `blue`, `black`, `red`, and `green`, which `IO.ANSI` defines) keep their index in both VMs, so task 2.7 treats every site keyed by a pre-existing atom as not covered by the rerun. Catalog mode needs no rerun: it hashes only bundle digests, and `BundleCanonical` turns every map into a sorted pair list and every tuple into a list, so no raw map can reach those hashes.
- **Deterministic writer:** the tree holds only JSON objects with string keys written in UTF-8 byte order, `TermJson` values, fixed two-space indentation, and `\n` line endings. It holds no timings, timestamps, absolute paths, or process identifiers. Runtime fields (OTP and Elixir versions, Phoenix commit, export time) live only in `manifest.json`, which every byte comparison (the load-order rerun, the OTP 26 rerun, and the regeneration check) excludes. Phoenix timings go to `.tmp/rules-goldens/timings.json`.
- **`TermJson`, one form per term:** a JSON string is a UTF-8 binary; `{"b":"<base64>"}` is a non-UTF-8 binary; a JSON number must be integral and is an integer with absolute value at most 2^53−1, and `{"i":"<decimal>"}` is any integer beyond that; `{"f":"<16 hex digits>"}` is a float by its IEEE 754 bits; `null`, `true`, and `false` are the atoms `nil`, `true`, and `false`, and `{"a":"nil"}`, `{"a":"true"}`, and `{"a":"false"}` are rejected; `{"a":"…"}` is any other atom; an array is a list; `{"t":[…]}` is a tuple; and `{"m":[[k,v],…]}` is a map with pairs in `MapKeyOrder`. The decoder rejects every other form, so each term has exactly one encoding.

**Trace model.** Phoenix tests build states by editing them directly and call trusted transitions and internal functions, so a trace is a list of typed steps:

| Kind | Records | .NET replay |
| --- | --- | --- |
| `legal` | actor, viewer, action identifier, caller arguments as a `TermMap`, and the expected hash | `ApplyLegalAction` |
| `trusted` | `apply_action` or a direct trusted transition (`begin_combat`, `declare_attackers`, `declare_blockers`, `assign_combat_damage`, `check_state_based_actions`, `attach_object`, `detach_object`, `increment_commander_tax`, or `advance_until_choice`) with its arguments | the matching `RulesEngine` call |
| `inject` | a test's direct state edit, as the resulting `Game` in `TermJson` without its snapshot bundle and seats, including Phoenix's stored `state_hash`. The trace header stores the bundle and seats once, and the export fails if an edit changes them | the internal `GameDecoder` rebuilds the `Game` with the header's bundle and seats, and gives it a hash source that holds the recorded stored hash until the next setting transition (Decision 4) |
| `internal` | a call to an internal `Game` function that the tests call (`casting_cost_request`, `cast_target_options`, `activate_ability`, and similar), with its arguments and result | the internal method, through `InternalsVisibleTo` |
| `check` | a view, a legal-action list, or a hash, with no transition | the matching query |

Each step records its outcome or error code with any payload, the stored hash after it (and the computed hash when they differ), the new events with their hashes, and a digest (Decision 3) of each seat's legal-action list and of each viewer's projection: public, `p1`–`p4`, `{:player, "p1"}`, an unknown viewer identifier, and omniscient. Full lists and projections are stored only at checkpoints (below). On a digest mismatch the test reports the step and the nearest earlier full checkpoint, and `GoldenDiff` replays from that checkpoint to print the first differing canonical path.

**Subsystem tags.** Every golden lists the subsystems it needs: setup, priority, stack, sba, mana, lands, casting, activation, targets, resolution, attachments, modifiers, triggers, combat, boundary, views, replay, capabilities, scenario, or provenance. The export derives the tags from what the trace runs, not from its action, transition, or event types, because one `pass_priority` step can resolve a spell, run state-based actions, and deal combat damage. While a trace runs, local call tracing (the shuffle capture's mechanism, without return values) records every `Grimoire.Mtg.Rules*` function called; the export maps each function to the C# file that ports it through the cross-lane call map (Decision 16), which assigns an anonymous function (`-name/arity-fun-N-`) to its enclosing function and tags the trace with those files' subsystems. A scenario file may add tags but never remove one. A lane passes only the goldens whose tags lie entirely inside its own subsystems plus the Slice 2 foundation (views, modifiers, replay, and the shuffle); every other golden passes at integration (tasks 3.6 and 4.5).

**Walk driver.**

- **Acting seat:** the priority player when it has legal actions; otherwise the first seat in turn order with legal actions (setup choices and combat declarations); otherwise the walk ends.
- **Policy walks (24 seeds):** the context mirrors `SessionState.ai_decision_context/2` (`session_state.ex` 123–139): the player identifier, the fixed fingerprint `golden-walk-<seed>`, the walk seed, the default policy settings, `Rules.view(game, player_id)`, the legal actions mapped through a script-side copy of `action_view/2` (`session_state.ex` 396), and an empty action log. `OpponentPolicy.choose_action/1` picks the action and arguments, applied with `apply_legal_action`.
- **Uniform walks (8 seeds):** the action index is the first 8 bytes of `sha256(term_to_binary({walk_seed, step_index}))`, read as an unsigned big-endian integer, modulo the number of legal actions, with empty arguments.
- **Errors:** a failed choice is recorded as an error step. This is expected, for example when the policy activates a mana ability with empty arguments that need a color choice (`opponent_policy.ex` 68). The driver then falls back to the first legal action whose `input_keys` is empty, and finally to `pass_priority`. Two consecutive failures end the walk.
- **Lengths:** at most 400 steps for the 32 parity walks. Two more policy walks, `perf-1` and `perf-2`, run until they reach at least 1,500 steps and 2,000 events. A walk that ends before both thresholds is discarded, and the export tries the next attempt seed (`perf-<n>-<attempt>`, recorded in the manifest) until both are met; it fails after 50 attempts. They store only the action list, the stored hash every 100 steps, and the final hash and event count, and they serve the replay test and the Decision 11 budgets.

**Corpus** (`tests/Fixtures/rules/`, size cap below, enforced by a test):

| Set | Contents |
| --- | --- |
| `encoding/` | ETF hex and SHA-256 for edge terms: integer boundaries (255/256, ±2^31, big integers), floats, short, long, and non-ASCII atoms, binaries, `STRING_EXT` and its 65,535 limit, mixed lists, tuples, allowed raw maps in tuples (one pair of each key type; integer keys across sign and size; binary keys of different lengths, shared prefixes, and non-ASCII bytes; mixed integer and binary keys; 32 pairs; a map shrunk from more than 32 pairs to 32 or fewer by `Map.drop`), each disallowed raw-map shape as a refusal vector, key string forms and ties (a `nil` key, integer keys, a negative key), a struct inside an event as a refusal vector, step digests, `Date` and `DateTime` struct terms, and each canonicalizer on representative inputs |
| `vectors/` | function-level input and result pairs for pure functions the tests call directly: `Cost.pay`, the `ManaPool` operations, `CapabilitySchema.validate` (about 40 calls in `capability_bundle_test.exs`), `RulesetStructureParser` (including the parser assertions in `rulesets_test.exs` 36–38 and 80), `CardSnapshotAdapter` over in-memory Oracle structs, and `CoverageGrouping` (including the requirement-code grouping that `decks_playtest_test.exs` 242 asserts) |
| `capabilities/` | the curated facts → snapshot → capability → requirements → bundle digest; provider conflict, identity-mismatch, and invalid-schema downgrades; and the grouping |
| `traces/targeted/` | one or more traces per in-scope Phoenix test, ported in `scenarios/*.exs` with the step kinds above; every port pins `built_at` (Decision 8) |
| `traces/walks/` | the 32 parity walks over fixture decks built from the curated corpus |
| `traces/perf/` | `perf-1` and `perf-2` |
| `traces/boundary/` | viewer mismatch, both actor forms (`"p1"` and `{:player, "p1"}`), stale hash, forged and no-longer-legal identifiers, engine-bound, duplicate, and undeclared keys, string keys, atom keys, an atom and a string key with the same name, unknown viewers, and a lost player |
| `replay/` | full replays, a digest mismatch, and a trace that stops at a failing action |
| `scenarios/` | `Scenario.run` summaries |
| `provenance/` | the structure parser over synthetic rules text only (decision record 0002) |
| `traceability.json` | every test of the in-scope Phoenix files mapped to golden identifiers, to a named ported xunit test where the assertion is structural rather than a value (for example `is_binary`), or to an out-of-scope reason with its owning child. It also maps the three Phoenix coverage tests outside the kernel files: the grouping assertion of `decks_playtest_test.exs` 242 maps to its `CoverageGrouping` vector, and that test's report assembly over database fixtures and the command-output tests at 376 and 419 go to 5.7 |

**Checkpoints and size.** Targeted and boundary traces store full legal-action lists and projections at the initial state, at every error, and at the final state. Walks store per-step digests only, with full content at the initial and final states. Seven full projections at every 25th step would have exceeded 200 MB over the walks. Task 2.3 exports one full walk and one targeted file set early and projects the corpus size. The cap is 15 MB. If the projection exceeds it, walk and perf files are written gzip-compressed (`.json.gz`, read with `System.IO.Compression` in the test project only); this is decided now, so no later decision is needed. If the compressed projection still exceeds 15 MB, that stops for the Repository Owner.

**Replay in .NET.** `GoldenTraceTests` loads each trace, decodes the bundle and seats through `TermJson`, runs `NewGame`, replays each step by its kind, and asserts every recorded field.

### 7. Viewer redaction

Projections mirror Phoenix `Game.view/2` and `Player.view/2`:

- **Own player:** the hand and a library count.
- **Opponents, public viewers, and unknown viewer identifiers:** hand and library counts only.
- **Everyone:** public zones, the public stack and setup, combat, commander bookkeeping, the state hash, the event count, and the latest event hash.
- **Omniscient:** everything; a trusted diagnostic view only.

A selector is a redaction input, not authentication (baseline requirement).

Proof has three parts:

1. **Golden equality:** every recorded projection equals Phoenix's.
2. **Leak property:** at every checkpoint of every trace, for every non-omniscient viewer, no object identifier currently in any library, or in another player's hand, appears anywhere in the projection term. The only exceptions are paths on a reviewed allowlist, derived from Phoenix's public reveal events.
3. **Legal-action secrecy:** a seat's legal actions never name another seat's hidden objects.
4. **Hidden-card invariance:** object identifiers are deck positions assigned before the shuffle (`"<player>:<zone>:<index>"`, `game.ex` 1670) and survive zone moves (3491), while objects also carry `card_id`, `name`, and capability metadata (1711). An identifier check alone therefore cannot show that a hidden card's identity stays hidden. At every checkpoint the test permutes the card contents (card identifier, name, and metadata) among one player's hidden objects while keeping identifiers, zones, and counts, and requires the projections and legal actions of every viewer who cannot see those objects to stay byte-identical apart from the state and event hash fields. A library permutation is checked against every non-omniscient viewer: every projection, including the owner's (which shows only a library count), must stay identical, and every other seat's legal actions too. The owner's own legal actions legitimately show the owner's library cards: a search offers them as `library_card` input options (`library_card_options`, `game.ex` 5381–5401, used at 5258–5259 and 5339–5340), and a scry choice carries the top card (`scry_choice_options`, 1272–1300). So the owner's legal actions must stay identical after the whole `options` list of each `library_card` input (option identifiers included, since different deck positions match after a permutation and options sort by identifier, `game.ex` 5389) and each scry `card` payload are removed, and the export checks that the removed options, as a set, match the permuted objects' own card contents. A hand permutation is checked against every viewer except the owner.

The leak and invariance properties also run over the Phoenix projections themselves; the export performs the same permutation in Elixir. If Phoenix leaks, work stops for the owner, because fixing a leak would be a sanctioned difference that changes a golden.

### 8. Capability layer

The library ports, file for file:

- the `CatalogCardSnapshot` normalizer, from a `CatalogCardFacts` input (below), porting `CardSnapshotAdapter` together with the parts of `CardPresentation` it calls;
- the closed capability schema;
- `CapabilityProvider` and its registry with the 14 provider families in the same declared order;
- `InitialCapabilities`, `CapabilityBundle`, `CapabilityClassifier`, and `CapabilityRequirement`;
- the coverage task's grouping, counting, and ordering, as `CoverageGrouping`.

**`CatalogCardFacts`, frozen in Slice 2.** This record is the hand-off contract: `migrate-decks-and-import` derives its Catalog-side `ICatalogDeckCards` record field for field from it, and Decks maps one onto the other. Catalog never references the library. So the record carries raw catalog values, and every Phoenix derivation stays in the ported, golden-tested normalizer. It holds everything `CardSnapshotAdapter` and the `CardPresentation` functions it calls read:

| Member | Source in Phoenix | Used for |
| --- | --- | --- |
| `OracleCardId`, `Name` | Oracle row `id`, `name` | identity |
| `FaceNames` | Oracle row `face_names` (`nil` becomes empty) | `face_names` |
| `Layout`, `OracleText`, `Keywords`, `Legalities`, `Power`, `Toughness`, `Loyalty`, `Defense`, `ColorIdentity`, `Cmc` | payload `layout`, `oracle_text`, `keywords`, `legalities`, `power`, `toughness`, `loyalty`, `defense`, `color_identity`, `cmc` | the matching snapshot fields, commander eligibility ("can be your commander"), and mana value (`cmc` is truncated when it is a float) |
| `PayloadName`, `PayloadManaCost`, `PayloadTypeLine` | payload `name`, `mana_cost`, `type_line` | the single face when `card_faces` is absent or empty, and the fallback for each face's missing field |
| `CardFaces` | payload `card_faces`, in order, each with raw `name`, `mana_cost`, `type_line`, and `oracle_text` | face oracle texts, mana costs, and the type line (first face) |

Every payload member keeps the difference between an absent key, a JSON `null`, and a value, because Phoenix's `Map.get(payload, key, default)` returns the default only for an absent key. Numbers keep their JSON integer-or-float form, and `Legalities` is an `ImmutableSortedDictionary` with `Utf8OrdinalComparer`. A Slice 2 unit test pins the member list against this table, and `PublicSurface.txt` pins the signatures. Any later change to the record is a change to 5.5's contract and needs both orchestrators.

`CapabilityBundle.Build` takes an explicit `builtAt`, an `ElixirDateTime` with explicit precision (Decision 13). Phoenix defaults to `DateTime.utc_now()` (`capability_bundle.ex` 26), and some tests rely on that default (for example `rules_test.exs` 9800 and `scenario_test.exs` 99), so their bundle digests change on every run. Every port therefore passes a fixed `built_at`, recorded in the golden. That changes a test input, not kernel behavior, and no golden can observe the missing default. Text handling is pinned per pattern: `~r/\s+/` without `u` matches ASCII whitespace, `~r/…/u` matches Unicode classes, and `String.downcase/1` uses full Unicode mapping. The full-catalog evidence run checks all three on every Commander-legal card.

### 9. Explicit unsupported behavior

Failures are typed values in closed, published sets. Phoenix's tuple errors map like this:

| Phoenix error | Library value |
| --- | --- |
| `{:commander_replacement_required, designation_id}`, `{:condition_not_met, detail}`, `{:insufficient_mana, color}` (`cost.ex` 106, `mana_pool.ex` 52 and 122; tests at `rules_test.exs` 1392, 1411, and 1537), `{:invalid_commander_seat_count, count}` | `RulesError` with `Code` and a `Detail` term equal to the payload |
| every bare rules atom, including `:insufficient_mana` without a color (`game.ex` 5572) | `RulesError` with `Code` only |
| `{:unsupported_ability, type}`, `{:unsupported_effect, type}` (`capability_schema.ex` 207 and 569) | `CapabilitySchemaError` |
| `{:action_failed, action_id, reason}`, `{:invalid_action, action}` (`scenario.ex` 50 and 54) | `ScenarioError` |

The library publishes `RulesErrorCodes.All` (about 95 atoms, with an `unsupported_*` subset), `CapabilitySchemaErrorCodes.All`, and `DeferredEffectReasons.All`. The deferred-effect reasons are the `reason` values of `capability_effect_deferred` events; the first pass found `target_or_effect_not_modeled`, `target_missing`, `target_player_missing`, `player_missing`, `x_value_missing`, and `library_card_missing` (`game.ex` 2368–2385 and 2944–2960 and their callers), and task 2.5 confirms the list. A test fails when a code or reason appears in the goldens but not in its set, or is in a set with no golden or unit test exercising it.

Deferred effects stay events with Phoenix's reason atoms. The named baseline boundaries each have a targeted golden: the commander zone-replacement blocker, multiple blockers per attacker, single-target-only requirements, and the inert no-maximum-hand-size metadata. Malformed trusted input that would raise in Elixir (an unknown struct or a missing key) returns `invalid_trusted_input` instead of crashing. No golden can observe this, because Phoenix crashes instead of returning.

### 10. Purity and public surface

Architecture tests in `Grimoire.GameRules.Tests`:

- **Scanner:** every IL rule below uses one scanner built on `System.Reflection.Metadata`, the technique `ArchitectureBoundaryTests` already uses. It reads every metadata table that can name a type or member: type references, member references, type specifications (generic instantiations), method specifications, field, method, property, and local-variable signatures, and custom attributes. A type that appears only as a field type, a generic argument, a return type, or a local is therefore still found. Each rule first asserts that the scan found a non-empty set of library types and references, so an empty match cannot pass vacuously.
- **Probes:** `tests/Grimoire.GameRules.Tests/PurityProbes/` holds probe types that break each rule once: a `Dictionary` field, an `ImmutableHashSet` only as a generic argument, a `HashSet` local, a comparer-less `OrderBy` over strings, `Array.Sort`, `DateTime.UtcNow`, `DateTime.Today`, `TimeZoneInfo.Local`, `CultureInfo.CurrentCulture`, `string.GetHashCode`, a non-readonly static field, a static readonly array, a type outside the namespace allowlist, `new NotImplementedException()`, and `Environment.CurrentManagedThreadId` outside an iterator. Three more probes put a banned call (`DateTime.UtcNow`) inside a lambda, a local function, and a `yield` iterator, so a scan that skips compiler-generated bodies fails. The scanner always runs every rule over the probe namespace and must report exactly those violations, as `DependencyRulesReportExactlyTheProbeViolations` does for the server rules; the `NotImplementedException` toggle (below) applies only to the library scan, so the probes' expected list never changes.
- **Compiler-generated code:** lambdas, local functions, iterators, and async state machines compile into generated types and methods. The API, ordering, sorting, and reference rules scan them like any other code and never exclude them. Only the static-state rule treats generated lambda caches specially (below).
- **References:** the library project has no `PackageReference` and no `ProjectReference` (the test reads the project file), and every assembly it references resolves inside the shared framework directory (`Microsoft.NETCore.App`). Every referenced type must also come from an allowlisted namespace: `System` (primitives, `DateTime` and `DateTimeOffset` as values, `Math`, `Span`, `Memory`, the exception types, `Func` and `Action`, `IEquatable<T>`, `IDisposable`, and `Type.GetTypeFromHandle`), `System.Buffers`, `System.Collections` (`IEnumerator` only), `System.Collections.Generic` (interfaces, `KeyValuePair`, `Comparer<T>.Create`, and `EqualityComparer<T>.Default`; the hash-ordered types are banned below), `System.Collections.Immutable`, `System.Linq`, `System.Numerics`, `System.Security.Cryptography` (`SHA256` and `IncrementalHash` only), `System.Text` (`Encoding.UTF8`, `StringBuilder`, and `Rune`), `System.Text.Json` (for `TermJson`), `System.Text.RegularExpressions` (with `RegexOptions.CultureInvariant`), `System.Globalization` (`CultureInfo.InvariantCulture`, `NumberStyles`, and `UnicodeCategory` only), `System.Threading` (`Interlocked` and `Volatile` only), `System.Runtime.CompilerServices` (attributes and compiler helpers), `System.Diagnostics` (`DebuggableAttribute` and the `Debugger*` attributes only), `System.Diagnostics.CodeAnalysis` (attributes), and the assembly-level attributes the SDK emits from `System.Reflection` and `System.Runtime.Versioning`. These entries name exact types or members, not prefixes. Task 2.1 builds a skeleton library first and reconciles this list with the references the compiler actually emits.
- **Analyzers:** the library project raises CA1304, CA1305, CA1309, CA1310, and CA1311 (culture-sensitive comparison, formatting, and case mapping) to errors. A test fails if any library source or build file weakens them: `NoWarn`, `WarningsNotAsErrors`, a `TreatWarningsAsErrors`, `AnalysisLevel`, or `AnalysisMode` override in the project, a `dotnet_diagnostic.CA13xx.severity` entry in an `.editorconfig` or `.globalconfig` that applies to the library, `#pragma warning disable`, or `SuppressMessage`.
- **Banned APIs:** the scanner finds no member reference to `DateTime.Now`, `DateTime.UtcNow`, `DateTime.Today`, `DateTimeOffset.Now`, `DateTimeOffset.UtcNow`, `TimeZoneInfo.Local`, `TimeProvider`, `Random`, `Guid.NewGuid`, `Environment` (except `Environment.CurrentManagedThreadId` inside a compiler-generated iterator type, where the compiler emits it), `System.IO.File*`, `System.IO.Directory*`, `System.Net.*`, `Thread`, `Task.Run`, `Stopwatch`, `CultureInfo.CurrentCulture`, `CultureInfo.CurrentUICulture`, or `string.GetHashCode`. From task 4.5 on the library scan also finds no `NotImplementedException`, so no stub (Decision 16) survives into Slice 5.
- **Ordering:** the scanner finds no reference to the hash-ordered collections named in Decision 4 (`ImmutableDictionary`, `ImmutableHashSet`, `Dictionary`, `HashSet`, `FrozenDictionary`, `FrozenSet`, `ConcurrentDictionary`, and their builders), and no reference to `StringComparer`, `string.Compare`, `string.CompareOrdinal`, `string.CompareTo`, or `Comparer<string>.Default`. Sorted collections are created only through one internal factory, `SortedKeyed`, whose methods supply `Utf8OrdinalComparer` for string keys or `MapKeyOrder` for `Term` keys; `ErlangTermOrder` is used only by `StableSort` and value comparisons. The scanner allows a reference to `ImmutableSortedDictionary.Create*`, `ImmutableSortedSet.Create*`, their `Empty` instances (which carry the default comparer), their builders, `WithComparers`, or `ToImmutableSorted*` only inside `SortedKeyed`. Lookups use the sorted collections too; their O(log n) cost is inside the Decision 11 budget.
- **Sorting:** the scanner finds no unstable sort (`Array.Sort`, `List<T>.Sort`, `ImmutableArray.Sort`, `ImmutableList.Sort`, or `MemoryExtensions.Sort`), no mutable `SortedDictionary`, `SortedSet`, or `SortedList`, and no comparer-less overload of `OrderBy`, `OrderByDescending`, `ThenBy`, `ThenByDescending`, `Order`, `OrderDescending`, `Min`, `Max`, `MinBy`, or `MaxBy` whose element or key type, read from the generic instantiation, is `string`, `Term` or a subtype, `byte[]`, or a tuple containing one. Those overloads use `Comparer<string>.Default`, which is culture-sensitive. All sorting goes through `StableSort` (Decision 4). `Term` does not implement `IComparable`, so a missed comparer-less sort of terms throws instead of ordering silently.
- **Static state:** every static field outside compiler-generated types (those marked `CompilerGeneratedAttribute`, such as lambda caches) is `readonly` and of a type on an immutable allowlist: primitives, `string`, `Term` and its cases, the `System.Collections.Immutable` types, `Utf8OrdinalComparer`, `MapKeyOrder`, `ErlangTermOrder`, `Regex`, and the library's own records whose members are all on the allowlist. A `static readonly` array is banned, because its elements stay writable. The only lazily written field in the library is the per-value hash memo, an instance field published atomically (Decision 4).
- **Public surface:** a sorted list of public types and members is compared with `tests/Grimoire.GameRules.Tests/PublicSurface.txt`, so a change to what 5.5 and 5.7 consume is deliberate and reviewed.

One more test lives in `tests/Grimoire.Server.Tests/GameRulesReferenceBoundaryTests.cs`, a new file, modeled on `OnlyOperationsInternalsUseQuartz`. It loads the `Grimoire.Server` assembly and the library into one ArchUnitNET architecture, asserts that the `Grimoire.GameRules` type set is not empty, and fails when a type outside `Grimoire.Server.Features.Decks` or `Grimoire.Server.Features.Playtesting` depends on a library type. Its subjects are limited to `Grimoire.Server.*` types through the scope filter that `FindFeatureBoundaryViolations` already takes (`ArchitectureBoundaryTests.cs` 537–540), so the library's own types never count as violators. A probe namespace in the test project (one consumer under a probe `Decks` namespace and one under a probe `Catalog` namespace) proves the rule reports exactly the second. Loading the library and compiling the probes need a test-only project reference from `Grimoire.Server.Tests` to the library, which this child adds; it does not give `Grimoire.Server` a reference. The rule passes over the server trivially until 5.5 or 5.7 adds the reference, and then it guards it.

### 11. Performance budget

Measurements are local development evidence, not service-level objectives. They are `[Fact(Explicit = true)]` tests, which xunit.v3 runs only when asked. One dedicated command, documented in `docs/development/target-development.md` (task 6.1), runs `tests/Grimoire.GameRules.Tests` alone in Release with xunit's `--explicit only` option, so no other project or test shares the machine. The performance collection disables parallelization, and each workload runs single-threaded after 10 warm-up iterations, over the parity walks and, for the late-game step and replay budgets, the two perf walks (Decision 6), which reach at least 1,500 steps and 2,000 events. They use `Stopwatch` inside the test project only, so no benchmarking dependency is added.

**Phoenix reference timing (2026-11-20).** A quick read-only benchmark loaded the compiled Phoenix kernel from the shared development build (`elixir` with `ERL_LIBS`, no application start, no database) on an Apple silicon Mac. That build was compiled by the default local toolchain, Elixir 1.20.5 on OTP 29, not the parity toolchain, so these numbers are context, not parity evidence. The fixture was four seats of 99 library cards (half modeled basic Forests, half inert supported cards) and one commander each. The walk took the first `play_land`, `keep_hand`, or `pass_priority` action, for 2,500 steps and 3,731 events:

| Phoenix workload | Measured |
| --- | --- |
| `new_game`, 50 runs after 10 warm-ups | p50 5.8 ms, p95 6.0–6.4 ms, maximum 6.8 ms |
| One step (`legal_actions`, `apply_legal_action`, `p1` view), games with at most 2,000 events | p95 17.5 ms, maximum 25.6 ms |
| The same step, games with 1,000 to 3,731 events | p95 25.9 ms, maximum 47–62 ms |
| One `state_hash` at 3,731 events | 6.4–7.1 ms |
| The first 1,000 steps, including listing and a view per step | 8.4 s |

Phoenix recomputes the full state hash at every `emit`, so its step cost grows with the event history; that rehash, not rules logic, dominates late steps.

| Workload | Budget | Basis |
| --- | --- | --- |
| `NewGame` with four 100-card seats | p95 ≤ 25 ms | about four times Phoenix's measured p95, to absorb machine variance; the work (zone building, one SHA-256 per card for the shuffle, and one state hash) is the same in both stacks |
| One decision step: the acting seat's `LegalActions`, then `ApplyLegalAction`, then the `p1` `View`, with up to 2,000 events in the game | p95 ≤ 5 ms, maximum ≤ 50 ms | Phoenix's p95 is 17.5 ms, mostly per-emit rehashing, which Decision 4 removes. Without it a step is one streaming SHA-256 over cached bytes (well under 1 MB at 2,000 events) plus the rules work, so 5 ms is a conservative target that keeps a four-seat AI round of about 50 steps near a quarter-second for 5.7. The maximum matches Phoenix's worst observed step |
| Replaying a 1,000-action trace from `NewGame` | ≤ 2 s | Phoenix took 8.4 s for 1,000 steps including listing and a view per step; replay uses the trusted path without either. `Scenario.run` verifies every summary by replaying it, and 2 s keeps a 1,000-action replay check practical in 5.7 and in the golden suite |
| The whole golden suite inside `dotnet test` | ≤ 60 s | derived: the corpus holds about 13,000 walk steps (32 seeds × at most 400), about 3,000 perf-walk steps, and roughly 250 targeted traces; at 2 to 3 ms per step including decoding and assertions that is 30 to 40 s, and 60 s keeps the suite a small share of `pnpm target:validate` |
| Normalize, build the bundle, classify, and group every Commander-legal card | ≤ 20 s and ≤ 1 GiB peak working set (sampled as below) | derived, not measured, because measuring needs the parity database: tens of thousands of cards at well under 1 ms each for pure normalization and provider matching, with headroom; memory holds the exported facts and results for every card at once. The coverage export records Phoenix's own time for this workload, and the budget is reviewed against it before Slice 5 |

Peak working set is the largest `Environment.WorkingSet` sample, read by the test (never the library) before the run and after every 1,000 cards; the evidence also records the first sample as the baseline. The export records Phoenix timings for the same workloads, under the parity toolchain, as context only. A miss fails the performance run and stops for the Repository Owner's decision. The evidence records the machine, OS, .NET runtime, repetitions, and percentiles.

### 12. Persistence and diagnostics

- **Persistence:** none. The library has no I/O. Goldens are test inputs, not runtime data.
- **Diagnostics:** the library emits no logs and reserves no diagnostic event block, because 5.7 owns runtime events. Its diagnostics are typed `RulesError` values and `KernelContract`. For developers, golden test failures print the scenario, step, action identifier, and the first differing canonical path with both values, decoded through `TermJson`. A `GoldenDiff` helper also compares two exported canonical states path by path.

### 13. Public surface for downstream children

5.7 and 5.5 consume only these types. The list follows what Phoenix's callers read (`session_state.ex` 19, 411–412, and 459–460; `playtest_adapter.ex` 23 and 81–108; `game.ex` 1545):

- **Engine:** `RulesEngine`; `Game`, `Player`, `GameObject`, and `StackItem` (read-only properties; views embed the stack, and 5.7's session reads players and objects); `Viewer`; `GameProjection` and `PlayerProjection`; `GameAction`; `ActionInput`, `CostRequest`, and `ActivationCostRequest`, each with `ToTerm()` returning the map that Phoenix's `to_map/1` returns, which 5.7's session serializes (`session_state.ex` 403 and 411–412); `GameEvent`; `Replay`; `RulesResult<T>` with its factories on a non-generic `RulesResult` class; `RulesError`, `RulesErrorCodes`, and `DeferredEffectReasons`; `Format`; and `KernelContract`.
- **Snapshots:** `SnapshotBundle`, `RulesetManifest`, `DeckCommander`, `CatalogCardFacts`, `CatalogCardSnapshot`, `CardSnapshotNormalizer`, `ElixirDate`, and `ElixirDateTime`. `SnapshotBundle` takes the ruleset manifest, the banlist manifest, and the catalog as `Term` values, because Phoenix's playtest adapter passes plain maps there (including `effective_date` as a `Date`); `RulesetManifest` is an optional builder that produces such a term.
- **Capabilities:** `CapabilityBundle`, `CardCapability`, `CapabilitySchemaError`, `CapabilitySchemaErrorCodes`, `CapabilityClassifier`, `CapabilityRequirement`, and `CoverageGrouping`.
- **Other:** `Scenario`, `ScenarioError`, `RulesetStructureParser`, `Term` and its cases, `EtfEncoder`, `ErlangTermOrder`, `CanonicalHash`, and `TermJson`.

**Elixir dates.** `ElixirDate` builds the `%Date{}` term. `ElixirDateTime` builds the `%DateTime{}` term in UTC (`Etc/UTC`, `UTC`, zero offsets, the ISO calendar) with a `microsecond` pair `{value, precision}` whose precision is 0 to 6, as Elixir encodes it; Context notes that `{0, 0}` encodes as a two-byte string. `ElixirDateTime.FromDateTimeOffset(value, precision)` converts to UTC and truncates to that precision. `CapabilityBundle.Build` takes `builtAt` as an `ElixirDateTime`: 5.5 passes `TimeProvider.GetUtcNow()` at precision 6, which matches `DateTime.utc_now()`, and 5.7's adapter passes the Unix epoch at precision 0, which matches `~U[1970-01-01 00:00:00Z]`.

**Names.** Slice 2 settles every public name against the naming analyzers before `PublicSurface.txt` is frozen in task 2.6: no static members on generic types (CA1000, hence the non-generic `RulesResult` factories), no member named after a language keyword (CA1716, so the failure factory is not called `Error`), no identifier named after a type keyword (CA1720, hence the `Term` case names), and collection suffixes only on types that implement collection interfaces (CA1710).

Everything else is `internal`, with `InternalsVisibleTo` granted only to the test project.

### 14. Evidence

| Evidence | Pass condition |
| --- | --- |
| Encoding | every `encoding/` and `vectors/` golden byte-identical; the full pure export byte-identical under OTP 26 and 28, ignoring the manifest's runtime fields |
| Map order | the hash-site capture re-hashes every rebuilt term to Phoenix's digest and the raw-map check passes; the stored-hash check passes; the two load-order exports are byte-identical and the positive control passed; the completed iteration-site inventory (task 2.7) shows every observable site safe or irrelevant, including sites keyed by pre-existing atoms |
| Goldens | every trace, replay, scenario, and capability golden passes with zero differences |
| Traceability | every in-scope Phoenix test maps to a passing golden or a named out-of-scope owner |
| Redaction | the four Decision 7 properties hold on target projections and on the Phoenix projections |
| Unsupported | the Decision 9 code-set test passes, and each named boundary has a passing golden |
| Full-catalog capability run | zero differences across every Commander-legal card in snapshots, capability records, requirements, and the grouped report |
| Purity and surface | the Decision 10 tests pass |
| Performance | Decision 11 budgets met; results recorded in Implementation Evidence |
| Full gate | `pnpm target:validate` passes with the new projects |

### 15. Validation and acceptance gates

| Gate | Pass condition |
| --- | --- |
| Spec | strict validation of this change and every main spec, `pnpm run check:openspec`, `--deltas-only` inspection, and an archive rehearsal in a throwaway worktree |
| Scenario map | every added or modified requirement and scenario of both capabilities, and every scenario of the baseline requirements this child owns in full (Decision 1), names a passing test; the coverage-command scenarios (5.7), the banlist reader scenarios (5.5), and the banlist ingestion and ruleset persistence scenarios (5.7) are listed as handoffs |
| Evidence | Decision 14 |
| Full | `pnpm target:validate`. `mix precommit` is not required, because no Phoenix file changes |
| Review | independent plan review (determinism and encoding, rules semantics and slicing, platform and downstream-contract lanes) and per-slice implementation and evidence review until no material feedback remains |

### 16. Slices, ownership, and concurrency

The kernel is about 13,900 Elixir lines, and `Game` alone is 7,017 lines. The C# port splits `Game` into partial-class files by subsystem. The subsystems call each other (state-based actions call lethal-damage and attachment logic, views call modifier derivation, and the legal-action list joins land, cast, activation, and resolution inputs), so lanes stay independent through three mechanisms: the Slice 2 foundation ports the shared pieces, stub files fix every cross-lane signature, and subsystem tags (Decision 6) decide which goldens a lane must pass alone.

**File ownership.**

| Files | Owner | Contents |
| --- | --- | --- |
| `Terms/**` | orchestrator, Slice 2 | `Term`, `MapKeyOrder`, `ErlangTermOrder`, `Utf8OrdinalComparer`, `SortedKeyed`, `StableSort`, `RawMapRule`, `EtfEncoder`, the canonicalizers, `CanonicalHash`, `TermJson` |
| `Engine/Game.cs`, `Engine/GameDecoder.cs` | orchestrator, Slice 2 | the state record with stored-hash semantics; the internal `TermJson` decoder for `inject` steps |
| `Engine/Game.Shuffle.cs` | orchestrator, Slice 2 | the deterministic shuffle used by setup, mulligans, and library search |
| `Engine/Game.Views.cs`, `Engine/Game.Modifiers.cs` | orchestrator, Slice 2 | projections; continuous modifiers and derived objects (`game.ex` 1623–1633 and about 4680–4760), which views and state-based actions need |
| `Engine/RulesEngine.cs` | orchestrator, Slice 2 | the facade and dispatcher, `NewGame`, `View`, `Replay`, `ReplayFromGame`, `AdvanceUntilChoice`, and `EventHash` |
| `Engine/RulesEngine.LegalActions.cs` | orchestrator, Slice 2 | the composition, in Phoenix's order (`rules.ex` 76–100) |
| `Snapshots/CatalogCardFacts.cs`, `CatalogCardSnapshot.cs`, `SnapshotBundle.cs`, `Capabilities/CardCapability.cs`, `Capabilities/CapabilityBundle.cs` | orchestrator, Slice 2 | record shapes and `ToTerm()` only |
| `RulesErrorCodes.cs`, `CapabilitySchemaErrorCodes.cs`, `DeferredEffectReasons.cs`, `PublicSurface.txt`, `Grimoire.slnx`, both new `.csproj` files and the new test project's `Directory.Packages.props`, the test-only library reference in `Grimoire.Server.Tests.csproj`, `GameRulesReferenceBoundaryTests.cs` and its probes, the purity probes, `export.exs` and its shared helpers, `traceability.json` | orchestrator | shared registries and harness |
| `Scenarios/Scenario.cs`, `scenarios/scenario.exs` | orchestrator, task 3.6 | needs lane T's `keep_hand` path and the Slice 2 replay |
| `Engine/RulesEngine.Boundary.cs`, `RulesEngine.LegalActions.Turn.cs`, `Game.Setup.cs` (with mulligans), `Game.Priority.cs` (with `ApnapOrder` and the pass-priority inputs), `Game.Stack.cs`, `Game.StateBasedActions.cs` | lane T | the untrusted boundary, setup, priority, turns, the stack skeleton, and the state-based-action framework |
| `RulesEngine.LegalActions.Mana.cs`, `Game.Mana.cs` (with the `ManaPool` and `Cost` operations), `Game.Lands.cs`, `Game.Costs.cs`, `Game.Casting.cs` (with `CastingCostRequest` and `CastTargetOptions`), `Game.Activation.cs` | lane M | mana, lands, costs, casting, and activation |
| `RulesEngine.LegalActions.Resolution.cs`, `Game.Resolution.cs`, `Game.Targets.cs`, `Game.Attachments.cs` (with invalid-attachment detaching), `Game.Triggers.cs`, `Game.Combat.cs` (with lethal damage) | lane R | resolution, targets, attachments, triggers, and combat |
| `Snapshots/CardSnapshotNormalizer.cs`, `Capabilities/CapabilityBundle.Build.cs`, the rest of `Capabilities/**`, `CoverageGrouping`, `Provenance/**` | lane C | the capability layer and the parser |

Every lane's `scenarios/*.exs` port and its tests belong to that lane.

**Stub files.** Slice 2 creates every lane file. Each holds the internal methods that other files call, taken from a cross-lane call map derived from Phoenix's call graph, as ordinary methods whose bodies throw `NotImplementedException`. The composition calls these methods, never C# partial methods, because a partial method that returns a value needs an implementation (CS8795). Lanes replace bodies and never change signatures; a signature change goes through the orchestrator in a shared commit that every lane rebases onto. The same call map assigns each Phoenix function to its C# file, which is how the export turns a trace's calls into subsystem tags (Decision 6). Task 4.5 turns on the `NotImplementedException` ban (Decision 10), so every stub body is replaced before Slice 5.

**Slices.**

- **Slice 1, plan approval:** strict validation, the plan-review lanes, the umbrella edits, and one commit.
- **Slice 2, foundation (orchestrator, serial):** the projects and solution entries; every file the orchestrator owns above; every state record and its `ToTerm()`; the complete `CatalogCardFacts` record, frozen for 5.5; the stub lane files; `NewGame` with seat validation, zone building, the shuffle, and opening hands; the purity, ordering, and surface tests; the export skeleton with the hash-site capture, raw-map, stored-hash, and load-order checks, the deterministic writer, and the early size measurement; the `encoding/`, digest, new-game, initial-projection, and foundation-tagged goldens; and the completed map-iteration inventory (task 2.7).
- **Slice 3, two lanes** in worktrees reset to the Slice 2 commit:
  - **C, capabilities:** done when its `capabilities/`, `provenance/`, and capability `vectors/` goldens pass and 5.5 can consume the layer.
  - **T, turn structure:** done when its goldens tagged only setup, priority, stack, sba, boundary, and foundation pass. With tags taken from the calls a trace makes, that set is mostly the setup goldens and the boundary goldens that stop before a transition, because passing priority soon resolves spells or runs state-based actions that call lane M and lane R code. Lane T's priority, stack, and state-based-action work is therefore proven at task 4.5, and the rules-semantics review at task 3.6 reads it against Phoenix line by line.

  Lane T reads capability bundles from the exported goldens, never from lane C's builder. Task 3.6 integrates both lanes, ports `Scenario`, and passes the `scenarios/` goldens.
- **Slice 4, two lanes:**
  - **M, mana and casting:** done when its goldens tagged only mana, lands, casting, activation, and foundation or Slice 3 subsystems pass.
  - **R, resolution and combat:** done when its goldens tagged only targets, resolution, attachments, triggers, combat, and foundation or Slice 3 subsystems pass.

  Task 4.5 integrates both lanes and passes every remaining targeted golden, including those that join both lanes (for example a cast followed by resolution, or legal actions that offer both).
- **Slice 5, integration and proof (orchestrator plus one lane):** the walks, the perf walks, replay, the traceability map, the redaction properties, the unsupported code-set test, the full OTP 26 rerun, the full-catalog capability run, and the performance run.
- **Slice 6, documentation and broad review:** `docs/architecture.md`, `docs/development/target-development.md`, the export README, the full gate, and broad review.
- **Slice 7, archive.**

The orchestrator owns every commit. A lane that needs a new state field, error code, or cross-lane signature asks the orchestrator. Only the orchestrator runs `pnpm target:*`, Compose, the Phoenix image, or the parity database. Never touch the `grimoire` Compose project, `grimoire-db-1`, or `grimoire_postgres-data`. No step reads or writes the preserved database.

**Shared generated files.** This child follows the umbrella rule for shared generated files (introduced by the `migrate-collection` planning commit): only one active child edits such a file at a time, and each slice rebases it on the current branch head before editing. This child edits none of the named files (the OpenAPI documents, `schema.ts`, `check-bundle-budgets.mjs`, `TargetDiagnosticEvents*.cs`, `PlatformPersistenceContracts.cs`, the e2e harness, or `scripts/target/stack.mjs`). It does edit `src/backend/Grimoire.slnx` and `tests/Grimoire.Server.Tests/Grimoire.Server.Tests.csproj`, which other children also extend, so the orchestrator applies the same rule to both in Slice 2.

## Risks / Trade-offs

- **ETF subtleties break byte parity** (`STRING_EXT`, integer width, atom encoding, an OTP default change). The encoder covers each tag with `encoding/` vectors, and the OTP 26 cross-check guards the version question. A mismatch stops the slice.
- **Map order that depends on the VM.** OTP writes and iterates atom-keyed small maps in atom-index order, which depends on load order, and maps of more than 32 keys in hash order; the target uses term order. The raw-map rule and its export check keep such maps out of every hash, the load-order rerun can expose an order among atoms its boot hook created (not among pre-existing atoms), and the iteration inventory covers order that reaches an output without being hashed. A hit stops for the owner rather than emulating OTP internals.
- **Hash-ordered .NET collections.** `ImmutableDictionary` and its relatives enumerate in hash order, which changes per process under randomized string hashing. The library bans them and creates every sorted collection through one comparer-supplying factory, enforced by the IL scan (Decision 10).
- **Hidden ordering or text semantics** (stable sorts, UTF-16 versus UTF-8 order, regex whitespace classes, Unicode case mapping). `MapKeyOrder` for keys, `ErlangTermOrder` for sorts, the culture analyzers as errors, per-pattern regex options, and the full-catalog run guard them.
- **Goldens miss behavior that Phoenix tests cover.** `traceability.json` maps every in-scope test, and the walks add breadth beyond the hand-written cases.
- **Golden authoring cost.** Porting about 251 test setups into `scenarios/*.exs` is real work. It is split by lane along the same subsystem lines as the C# port.
- **Phoenix defects become target behavior.** Parity preserves them deliberately. A defect found during the port is recorded in Implementation Evidence and fixed only through a later change that bumps `engine_version`.
- **A redaction leak in Phoenix.** The leak property also runs over Phoenix projections, and a leak stops for the owner (Decision 7).
- **The quadratic hash cost.** Lazy hashing from the stored hash source, with cached event encodings, keeps it linear per action, and the step budget enforces it.
- **Stored-hash drift.** Phoenix's stored hash lags the state after some edits. The target reproduces the lag instead of recomputing, and the export's stored-hash check fails on any lag the trace does not declare.
- **Cross-lane coupling.** Subsystems call each other, so the foundation ports the shared pieces, stub files fix cross-lane signatures, and subsystem tags defer joint goldens to integration (Decision 16).
- **The library surface churns under 5.5 and 5.7.** `PublicSurface.txt` makes every change explicit and reviewed.

## Migration Plan

None at runtime. The change adds a library, a test project, goldens, and an export script. Nothing references the library at runtime until 5.5 or 5.7 adds the server reference. Rolling back means reverting the commits. No database, configuration, or image changes.

## Open Decisions

None. The former OD-1 (ruleset and banlist ownership) is resolved by the Repository Owner's decision in Decision 1, and the former OD-2 (the hash contract's lifetime) by the orchestrator's decision in Decision 3. Every other choice above is an orchestrator decision recorded with its reason.

## Plan Review Evidence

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
