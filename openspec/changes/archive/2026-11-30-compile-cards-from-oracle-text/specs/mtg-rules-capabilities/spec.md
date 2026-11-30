## ADDED Requirements

### Requirement: Oracle Text Compilation To Closed Capabilities
The rules library SHALL compile a card's catalog facts into a compilation result by a pure, deterministic function of those facts and the library's grammar, with no I/O, clock, randomness, or culture. Compilation SHALL run only outside a game, in tests and in tools that build capability data; no kernel transition SHALL call it, and the kernel SHALL keep receiving only closed capability records.

Compilation SHALL work per Oracle face in four stages:

- **Normalize.** Each reference to the card's own name, the face's name, or, for a legendary card, the part of its name before the first comma SHALL become a self-reference token that keeps its printed form; a possessive ending that follows it SHALL be its own token. Parenthesized reminder text SHALL be removed, and whitespace SHALL be normalized. The text SHALL be split into closed token classes: words, numbers, power and toughness changes, brace symbols, punctuation and other symbol characters, self references, possessive endings, other characters, and line breaks. Words SHALL admit any letter, not only ASCII letters, and each punctuation, symbol, or other character outside a word or brace group SHALL be one token. Matching SHALL use invariant lowercasing and explicit character classes and MUST NOT use culture-sensitive or case-insensitive regular-expression matching. A control character other than a line break or tab, an unbalanced or nested parenthesis, or an unbalanced or nested brace SHALL fail the face.
- **Parse.** A characteristic rule MAY claim one exact ability line of a card it applies to; claims SHALL be checked before any production, and a claimed line SHALL become a node of a closed node kind naming that rule, not an unmapped span, and SHALL NOT be offered to the productions. Productions SHALL be tried in their declared order. Each production is a template of literal tokens and typed slots that must consume a whole ability line. A line that no production accepts SHALL be an unmapped span. A line that two or more productions accept SHALL be ambiguous, and no production SHALL be chosen. Each node SHALL record its production or characteristic rule identifier, its node kind from a closed set, and its span: the face index plus start and end UTF-16 offsets into that face's Oracle text as the catalog facts store it, before any trimming. A production MAY recognize wording whose behavior the engine does not execute; its node SHALL be recognized but not lowerable and SHALL name each capability it waits for from the committed capability taxonomy, distinct and in line order, or no capability when the taxonomy has none.
- **Lower.** Each node SHALL lower through its production or characteristic rule, and the card's characteristics, such as a creature's power and toughness or a basic land's mana, SHALL lower through declared characteristic rules, to the closed ability and effect records the kernel executes. The result MUST pass the capability schema. A characteristic that no characteristic rule models SHALL block lowering and name the characteristic. The keywords the catalog facts list for the card MUST equal the keywords its keyword nodes name.
- **Round trip.** The tree SHALL be rendered back through the same templates, a claimed line through its characteristic rule's template, and the rendered token sequence MUST equal the normalized token sequence, compared ordinally by token class and printed form.

Each card SHALL receive exactly one outcome. **Complete** means every face has a tree, every span is in a node, every node lowers, no characteristic blocks lowering, the keyword facts agree, the round trip is equal, and the lowered capability passes the schema. **Partial** means a tree exists but at least one of those conditions fails. **Failed** means no tree exists. Every Partial and Failed card SHALL carry reason codes, and each reason SHALL name its span and capability where it has one. The reason codes SHALL form closed sets that the library emits and that are held to the same closure and reachability checks as the sets of "Target Closed Unsupported Outcome Catalog". The library SHALL define a parser version string and a grammar digest: the canonical hash, under the caller domain tag `oracle-grammar`, which the compilation layer uses as a caller without adding a library domain tag, of the ordered descriptors of its productions and characteristic rules, each giving its identifier, kind, template, and lowering kind. A change that alters a card's tree or outcome while the facts the compiler reads are unchanged SHALL change the parser version or the grammar digest.

A compilation result SHALL be diagnostic data. Compiling, or failing to compile, MUST NOT change a card's support status, a capability bundle's contents or version, readiness, or any game.

#### Scenario: A card in tested templates compiles completely
- **WHEN** every Oracle line of a single-faced card is accepted by exactly one production, its characteristics are modeled, and its tree renders back to its normalized text
- **THEN** its outcome is Complete, every node carries its production, node kind, and span, and its lowered capability passes the capability schema

#### Scenario: A near match carries an extra word
- **WHEN** a line matches a production's template except for one extra word, such as an added condition
- **THEN** no production consumes the line, the line is an unmapped span, and the outcome is Partial with a reason naming that span

#### Scenario: Two productions accept the same line
- **WHEN** two productions both accept one ability line
- **THEN** neither is chosen, and the outcome is Partial with an ambiguity reason naming both productions

#### Scenario: Wording is recognized before its handler exists
- **WHEN** a production recognizes a keyword that the engine does not execute
- **THEN** the node is recognized but not lowerable, names the capability from the committed taxonomy, and the outcome is Partial

#### Scenario: A rendered tree differs from its text
- **WHEN** a tree's rendering differs from the normalized text by any token
- **THEN** the outcome is Partial with a round-trip reason, even when every line was accepted

#### Scenario: The keyword facts disagree with the tree
- **WHEN** every line of a card is accepted, but the catalog's keyword list names a keyword that no keyword node names, or omits one that a node names
- **THEN** the outcome is Partial with a keyword-facts reason

#### Scenario: A card's layout is not compiled
- **WHEN** a card has a layout the grammar does not compile, or its text holds a control character or a nested or unbalanced parenthesis or brace
- **THEN** its outcome is Failed with the matching reason, and no tree is produced

#### Scenario: The same card is compiled twice
- **WHEN** the same catalog facts are compiled twice under the same parser version and grammar digest
- **THEN** both results, their canonical encodings, and their tree digests are equal

#### Scenario: Compilation leaves bundles alone
- **WHEN** the catalog is compiled and a capability bundle is then built from the snapshots of the same facts
- **THEN** the bundle's records, support statuses, version, and digest equal those of a bundle built without compiling

### Requirement: Card Support Tiers From Parser And Engine Coverage
The repository SHALL assign every compiled card one support tier, `not_supported` or `covered`, from evidence alone. A card SHALL be `covered` only when all of the following hold:

- its outcome is Complete;
- every production and characteristic rule its compilation uses has at least one passing golden and at least one passing rule-indexed engine template case;
- its generated smoke scenario passes. That scenario builds a synthetic four-seat game from the card's lowered records alone, pays the card's cost by activating synthetic mana sources through the engine's published legal actions, plays or casts the card through those actions, observes the effect each lowered record declares, reaches no rules error and no deferred effect, and reaches equal state hashes when run twice.

In this release, `covered` SHALL NOT require interaction-signature or caused-event assertions in the generated scenario.

Every other card SHALL be `not_supported`, with closed tier reason codes that the library emits. In this release tiers SHALL be recorded and never granted: capability bundles SHALL still come from the basic-land derivation and the capability providers, and no tier SHALL change a card's support status, a bundle, readiness, the capability bundle version, or the engine version.

The repository SHALL commit a support manifest at `src/catalog-seed/mtg/rules_support_manifest.jsonl`, in JSON Lines. Its first line is a header holding the manifest format, the parser version, the grammar digest, the SHA-256 of the committed seed's card file and of its seed manifest, the number of cards and of rows, and counts of cards by outcome, tier, and comparison category. Then follows one row per face of every Commander-legal Oracle card in the committed seed, ordered by Oracle ID and then face index. Each row holds the card-level fields, repeated on every face row of the card: the Oracle ID, the card name, the input digest, the outcome, the tier with its reasons, and the comparison category. It also holds the face-level fields: the face index, the text digest, the reasons located on that face with their spans and capabilities (a card-level reason with no span goes on face 0), and the face's tree digest. The text digest is the canonical hash, under the caller domain tag `oracle-text`, of the face's Oracle text as the catalog facts store it (absent text counts as empty). The input digest is the canonical hash, under the caller domain tag `oracle-input`, of the card's normalized catalog snapshot together with its stored Oracle texts, which together hold every catalog fact the compiler reads. The tree digest is the canonical hash under the caller domain tag `oracle-tree`, null without a tree. The comparison category compares the card's compiled capability with the one today's providers and basic-land derivation build. The compiled side counts as supported only when the card's outcome is Complete. The category is `same` when both are supported with equal canonical encodings, `records_differ` when both are supported with different records, `provider_only` or `compiler_only` when only one is supported, and `neither` otherwise.

A check SHALL regenerate the manifest from committed files alone and compare it byte for byte with the committed file. It MUST NOT need a running stack, a database, or an ignored file. It MUST fail with a distinct seed-mismatch message when the seed digests differ from the header, and with a distinct version-mismatch message when the parser version or grammar digest differs. Otherwise it MUST fail when any byte differs, listing the changed rows by kind: tier gained, tier lost, outcome changed, tree changed, and comparison changed. The regeneration that writes the manifest MUST refuse to write when a card's tree digests or outcome changed for an unchanged input digest while the parser version and grammar digest are unchanged.

#### Scenario: A card meets every evidence condition
- **WHEN** a Complete card uses only productions with passing goldens and engine template cases, and its generated scenario passes
- **THEN** its manifest row records `covered`, and its support status in every bundle is unchanged

#### Scenario: A production lacks engine evidence
- **WHEN** a Complete card uses a production or characteristic rule that has goldens but no engine template case
- **THEN** its row records `not_supported` with an untested-template reason naming the production

#### Scenario: A generated scenario fails
- **WHEN** a Complete card's generated scenario reaches a rules error or a deferred effect, or its two runs reach different state hashes
- **THEN** its row records `not_supported` with a scenario-failure reason

#### Scenario: The seed is refreshed without regenerating the manifest
- **WHEN** the committed seed changes and the manifest is not regenerated
- **THEN** the check fails with the seed-mismatch message

#### Scenario: A grammar change rewrites a tree without a version change
- **WHEN** a change alters a card's tree for unchanged compiler inputs but leaves the parser version and grammar digest unchanged
- **THEN** the regeneration refuses to write the manifest, and the committed manifest's check fails

#### Scenario: A seed refresh changes a card's facts but not its text
- **WHEN** a regenerated seed changes a card's keywords, type line, power, toughness, or layout while its Oracle text is unchanged, and the manifest is regenerated
- **THEN** the card's input digest changes, and the regeneration writes the card's new outcome and tree without a version change

#### Scenario: Compiled and provider records are compared
- **WHEN** the manifest is regenerated
- **THEN** each row's comparison category records whether the compiled capability and the provider-built capability are both supported and equal, are both supported and differ, are supported on one side only, or are supported on neither, where the compiled side counts as supported only for a Complete card

## MODIFIED Requirements

### Requirement: Regeneratable Deterministic Capability Coverage Inventory
The system SHALL regenerate coverage from current normalized inputs for either a selected four-deck Commander table or the current Commander-legal catalog. Catalog coverage SHALL report supported and unsupported counts. Selected-table coverage SHALL report its unsupported-card count. Both modes SHALL report unsupported card identities and deterministic mechanic-requirement groups containing code, category, confidence, card-type counts, support-status counts, and stably ordered card summaries; evidence sources SHALL remain attached to the individual classified requirements from which those groups are derived. Selected-table coverage SHALL also record its deck, session, and snapshot fingerprints, component versions, and AI-policy version. The current command derives coverage counts/readiness and fingerprint/version fields from sequential independent loads without equality revalidation, so those fields are diagnostic provenance rather than an atomic binding during concurrent source mutation.

Coverage output SHALL be diagnostic only: generating or serializing it MUST NOT mutate card support, readiness, decks, catalog data, or rules state. Every report MUST derive its current counts and identifiers from normalized inputs rather than substituting fixed totals or local identifiers; for unchanged selected-table inputs, the recorded results and fingerprints MUST remain coherent. A catalog-mode `complete` result SHALL mean only that the currently queried Commander-legal rows have no unsupported capability records; it SHALL NOT prove catalog readiness, a complete Commander card universe, or comprehensive rules conformance.

The repository SHALL also keep a committed compilation inventory: the support manifest of "Card Support Tiers From Parser And Engine Coverage", regenerated from the committed catalog seed without a running stack. Its regeneration SHALL report the counts by outcome, tier, and comparison category; the reason codes, productions, and capabilities that block the most cards; and the rows changed against the committed manifest. The compilation inventory SHALL be diagnostic in the same way: regenerating it MUST NOT change any card's support.

#### Scenario: Selected-table coverage is regenerated from unchanged inputs
- **WHEN** the same normalized selected table, capability version, and deterministic build inputs are used
- **THEN** the semantic counts, ordering, groups, unsupported identities, component versions, and selected-table fingerprints are equivalent

#### Scenario: Catalog coverage is regenerated from unchanged inputs
- **WHEN** the same currently queried Commander-legal rows, capability version, and deterministic build inputs are used
- **THEN** the semantic counts, ordering, groups, unsupported identities, and capability version are equivalent without requiring a catalog-data fingerprint

#### Scenario: Selected decks change
- **WHEN** selected-table coverage is regenerated against a different normalized selected deck set
- **THEN** the report reflects the new counts and selected-table fingerprints without treating historical counts as support requirements or changing any support decision

#### Scenario: Queried catalog rows change
- **WHEN** catalog coverage is regenerated against a different set of currently queried Commander-legal rows
- **THEN** the report reflects the new counts, ordering, groups, and unsupported identities without claiming a catalog-data fingerprint or changing any support decision

#### Scenario: The queried catalog rows are all supported
- **WHEN** catalog-mode coverage finds no unsupported capability among the Commander-legal rows currently present
- **THEN** it may label that row set complete while remaining diagnostic and making no claim that the catalog or Commander rules universe is complete

#### Scenario: The compilation inventory is regenerated from unchanged files
- **WHEN** the support manifest is regenerated twice from the same committed seed, grammar, and evidence
- **THEN** both runs write byte-identical manifests and report the same counts and blockers, and no card's support changes

### Requirement: Behavioral Test Specification
The target rules library's behavior SHALL be specified by its own tests, not by recorded outputs of another implementation. Tests SHALL be named after the behavior they check and SHALL build game states through the library's typed state model. Together they SHALL cover setup and mulligans, turns and priority, the stack, mana and costs, lands, casting and commander tax, activation, resolution and targets, attachments and modifiers, triggers, state-based actions, combat, the untrusted boundary, viewer projections, replay, scenarios, the capability layer, Oracle-text compilation, and the ruleset structure parser.

Determinism SHALL be proven as properties over at least 32 seeds, each driving a seeded walker that chooses legal actions and their inputs by seeded rank:

- the same seed and actions produce equal canonical state, events, and hashes;
- replaying a walk's log of action identifiers, caller arguments, and expected state hashes through the untrusted path reproduces every logged hash and the live game's event hashes;
- a memoized state hash equals a fresh computation;
- every listed legal action, with inputs chosen from its published options, applies without an error, apart from reviewed exceptions recorded in the test;
- forged action identifiers, stale state hashes, and mismatched viewers are rejected.

A small set of pinned format vectors SHALL fix the canonical bytes and hashes of sample values, one shuffle order, one seeded rank, and one event chain. No pinned value SHALL depend on rules behavior.

Every grammar production and characteristic rule SHALL name one or more capabilities from the committed taxonomy whose behavior it lowers to, and SHALL have two kinds of support evidence. Its goldens are committed cases, each mapping a text, or for a characteristic rule a set of card facts, to its expected tree or records, with at least one near miss that it must not accept. Its engine template cases play its lowered records in the engine and declare the rule numbers of the rule anchors of each of those capabilities through the rule attribute of "Rule-Indexed Behavior Tests And Local Rules Anchor Check". The same case code SHALL run as tests and in the support-manifest regeneration, so the manifest's tiers come from the cases the tests run. Each Complete card's generated smoke scenario SHALL be derived from its lowered records by a fixed probe for each record kind, never written by hand. A change that adds a production or characteristic rule SHALL record, in its evidence, an independent review of a sample of the Commander-legal cards that use it, with each sampled card's tree and round trip and a verdict. The sample is every such card when there are at most 25. Otherwise it is up to 25 Complete cards and up to 10 other cards, each chosen by seeded rank over Oracle IDs with the production identifier as the seed, plus every matched staple and milestone-deck card. A misread found in the sample SHALL be fixed, and the sample redrawn, before the change archives.

#### Scenario: The same seed and actions run twice
- **WHEN** two games are created from the same bundle, format, seats, and seed, and the walker applies the same actions to both
- **THEN** their canonical states, events, event hashes, and state hashes are equal

#### Scenario: A walk is replayed
- **WHEN** a walk's log of action identifiers, caller arguments, and expected state hashes is replayed from game creation through the untrusted path
- **THEN** every application is accepted with its logged hash, and the replay reaches the live game's state hash and event-hash sequence

#### Scenario: Every listed legal action is applied
- **WHEN** at a walk step each listed legal action is applied to the current state with inputs chosen from its published options
- **THEN** each applies without an error unless the test's reviewed exception list names it

#### Scenario: A forged or stale request reaches the boundary
- **WHEN** at a walk checkpoint a request carries an action identifier that is not listed, the previous state's hash, or another seat's viewer
- **THEN** the library rejects it as an illegal action, a stale state, or an unauthorized viewer, and the state is unchanged

#### Scenario: A rules change alters behavior
- **WHEN** a change alters what a rule does
- **THEN** no pinned vector fails because of it, and the behavior tests that describe the rule are updated in the same change

#### Scenario: A production's golden no longer matches
- **WHEN** a grammar change makes a production produce a different tree for one of its golden texts, or accept its near miss
- **THEN** that production's golden test fails until the golden is reviewed and regenerated in the same change

#### Scenario: A production is added
- **WHEN** a change adds a grammar production
- **THEN** it adds that production's goldens and rule-indexed engine template cases, and its evidence records the reviewed sample with a verdict for each sampled card
