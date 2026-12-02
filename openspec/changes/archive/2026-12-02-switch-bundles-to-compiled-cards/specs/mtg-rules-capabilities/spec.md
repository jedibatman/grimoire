## RENAMED Requirements

- FROM: `### Requirement: Validated Composable Capability Providers`
- TO: `### Requirement: Validated Compiled Capability Grants`

- FROM: `### Requirement: Verified Typed Primitives And Authored Provider Coverage`
- TO: `### Requirement: Verified Typed Primitives And Covered Grammar Templates`

## MODIFIED Requirements

### Requirement: Explicit Partial Conformance And Unsupported Behavior
The system SHALL NOT infer executable support from Oracle text classification, a parse alone, a production or family label, successful replay of unrelated actions, historical coverage status, or the presence of a card in a selected deck. A card SHALL be marked supported only when its normalized facts compile to a current executable capability whose published ability/effect shape validates and the support manifest grants it under "Validated Compiled Capability Grants". No capability SHALL be authored for a card by its name. Missing catalog facts, cards the manifest does not list, lists for other facts, or lists below `covered`, an unavailable manifest, and invalid or partial capability shapes SHALL remain explicitly unsupported with machine-readable reasons. A `supported` capability SHALL mean only that the card's compiled shape passed the current executable gate and its tier evidence; it SHALL NOT claim complete Oracle-text or comprehensive Magic conformance.

Coverage classification SHALL remain non-executable diagnostic data: detecting a mechanic requirement MUST NOT change card support. Deterministic scenario summaries SHALL identify unsupported and missing card IDs, caller-declared unsupported rules, snapshot/component versions, and catalog insufficiency. Published runtime blockers SHALL produce explicit error, deferred, or unsupported outcomes instead of silently approximating unimplemented behavior. Current explicit boundaries include the Commander zone-replacement choice for a destroy, sweep, exile, or counter effect, more than one blocker assigned to an attacker, single-target-only target requirements, and mana costs with hybrid, Phyrexian, or snow symbols; schema-recognized no-maximum-hand-size metadata is retained but does not currently enforce a hand-size rule.

#### Scenario: Classification detects mechanics in unsupported card text
- **WHEN** normalized card facts match one or more capability-requirement classifiers
- **THEN** the system reports deterministic requirement codes, categories, confidence, and source evidence while leaving the card unsupported

#### Scenario: A scenario includes missing or unsupported capability data
- **WHEN** a seat references a card absent from the capability bundle or marked unsupported, or the scenario declares an unsupported rule
- **THEN** the deterministic summary lists the missing and unsupported identifiers and rules and marks catalog insufficiency when applicable without claiming full conformance

#### Scenario: A supported effect requires a Commander zone-replacement choice
- **WHEN** a current destroy, exile, counter, or sweep transition would move a commander and the replacement choice is not modeled
- **THEN** the system returns or records the explicit commander-replacement blocker instead of choosing a destination or applying an approximation

#### Scenario: Combat assigns multiple blockers to one attacker
- **WHEN** a declaration assigns more than one blocker to the same attacker
- **THEN** the current kernel rejects the declaration as explicitly unsupported

#### Scenario: A card parses completely but lacks coverage
- **WHEN** a card's compilation is Complete but its manifest row records `not_supported`, for example because its cost holds a hybrid symbol the engine cannot pay
- **THEN** the bundle marks it unsupported with the not-covered reason and grants no capability

### Requirement: Regeneratable Deterministic Capability Coverage Inventory
The system SHALL regenerate coverage from current normalized inputs for either a selected four-deck Commander table or the current Commander-legal catalog. Catalog coverage SHALL report supported and unsupported counts. Selected-table coverage SHALL report its unsupported-card count. Both modes SHALL report unsupported card identities and deterministic mechanic-requirement groups containing code, category, confidence, card-type counts, support-status counts, and stably ordered card summaries; evidence sources SHALL remain attached to the individual classified requirements from which those groups are derived. Selected-table coverage SHALL also record its deck, session, and snapshot fingerprints, component versions, and AI-policy version. Catalog coverage SHALL record one capability version computed over the grants of every card it covered. The current command derives coverage counts/readiness and fingerprint/version fields from sequential independent loads without equality revalidation, so those fields are diagnostic provenance rather than an atomic binding during concurrent source mutation.

Coverage output SHALL be diagnostic only: generating or serializing it MUST NOT mutate card support, readiness, decks, catalog data, or rules state. Every report MUST derive its current counts and identifiers from normalized inputs rather than substituting fixed totals or local identifiers; for unchanged selected-table inputs, the recorded results and fingerprints MUST remain coherent. A catalog-mode `complete` result SHALL mean only that the currently queried Commander-legal rows have no unsupported capability records; it SHALL NOT prove catalog readiness, a complete Commander card universe, or comprehensive rules conformance.

The repository SHALL also keep committed compilation inventories: the support manifest of "Card Support Tiers From Parser And Engine Coverage" for the committed catalog seed, a second one for the playtest walk fixture cards, and a third for the browser playtest fixture cards, all regenerated from committed files without a running stack. Their regeneration SHALL report the counts by outcome and tier; the reason codes, productions, and capabilities that block the most cards; and the rows changed against the committed manifest. Regenerating them is diagnostic in the same way: the regeneration itself MUST NOT change any card's support, which changes only when a committed manifest changes.

#### Scenario: Selected-table coverage is regenerated from unchanged inputs
- **WHEN** the same normalized selected table, support manifest, and deterministic build inputs are used
- **THEN** the semantic counts, ordering, groups, unsupported identities, component versions, and selected-table fingerprints are equivalent

#### Scenario: Catalog coverage is regenerated from unchanged inputs
- **WHEN** the same currently queried Commander-legal rows, support manifest, and deterministic build inputs are used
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
- **WHEN** a support manifest is regenerated twice from the same committed source cards, grammar, and evidence
- **THEN** both runs write byte-identical manifests and report the same counts and blockers

### Requirement: Validated Compiled Capability Grants
The rules library SHALL build a capability bundle from card facts and a parsed support manifest that the caller passes in; the library SHALL NOT read the manifest itself. For each card it SHALL normalize the snapshot, compile the facts live, and assess the card against the manifest through one published predicate, which every caller that decides or displays a card's support SHALL use. The assessment is:

- `unavailable` when the caller has no readable manifest, or the manifest's format is not the current one, or its parser version or grammar digest differs from the library's;
- `not_assessed` when the manifest has no row for the card's Oracle ID;
- `stale` when the live compile differs from the row in its face count, any face's text digest or tree digest, its outcome, or its records digest;
- `current` otherwise, carrying the row's tier and tier reasons.

The assessment SHALL NOT compare the input digest, because that digest covers catalog facts the compiler does not read, such as legalities, which may be withheld or change without changing play.

A card SHALL be supported only when its snapshot has no catalog blocker, its assessment is `current`, and its tier is `covered` or `verified`; its capability SHALL then be the live compile's lowered records. Otherwise it SHALL be unsupported with exactly one reason: its snapshot blocker, or `support_manifest_unavailable`, `capability_not_assessed`, `support_manifest_stale`, or `capability_not_covered`. A candidate marked supported but failing the executable schema SHALL be downgraded to unsupported, have its executable abilities/effects removed, and retain an invalid-schema reason. Records already marked unsupported MAY retain non-executable diagnostic shapes and reasons but SHALL NOT be treated as executable.

The library SHALL publish this per-card decision as one function: the card's assessment, its catalog blocker if any, whether it is granted, and its one unsupported reason. The bundle SHALL call that function for each card and add no per-card rule of its own, and the decision SHALL NOT read legalities, so a caller that shows one card's support gets the answer a bundle would give.

The server's `Catalog` feature SHALL read the committed support manifest from the catalog seed directory once per process, before the web host serves requests, and hold it for every caller. It SHALL treat a missing, malformed, or version-mismatched file as an unavailable manifest rather than failing startup, and SHALL record exactly one diagnostic event in each process that loads it: the load, or the unavailability with its reason. A process that never loads the manifest records neither.

#### Scenario: A covered card is granted
- **WHEN** a card's live compile agrees with its manifest row and the row records `covered` or `verified`
- **THEN** the bundle records the compiled capability as supported and executable

#### Scenario: The catalog changed after the manifest
- **WHEN** a card's current facts give a different text digest, tree digest, outcome, or records digest from its manifest row
- **THEN** the card is unsupported with `support_manifest_stale` until the seed and manifest are regenerated

#### Scenario: Only a card's legalities differ
- **WHEN** a card's current facts differ from the facts its row was built from only in legalities, including legalities the Catalog withholds
- **THEN** its assessment is `current`, and its support is unchanged

#### Scenario: A card has no row
- **WHEN** the manifest has no row for a card's Oracle ID
- **THEN** the card is unsupported with `capability_not_assessed`

#### Scenario: The manifest is unavailable
- **WHEN** the manifest file is missing, malformed, or names a parser version or grammar digest the library does not have
- **THEN** every card without a snapshot blocker is unsupported with `support_manifest_unavailable`, and the server records one diagnostic event naming the reason

#### Scenario: A compiled card is not covered
- **WHEN** a card's row agrees with its live compile but records `not_supported`
- **THEN** the card is unsupported with `capability_not_covered`

#### Scenario: A reader asks for one card's decision
- **WHEN** a caller asks the library for one card's decision with the same facts and manifest a bundle receives, with or without the card's legalities
- **THEN** the decision grants the card exactly when the bundle does, with the same unsupported reason

#### Scenario: A compiled shape fails the schema
- **WHEN** a granted capability's abilities or effects fail the closed executable schema
- **THEN** the bundle downgrades it to unsupported, clears executable shapes, and records the schema-validation reason

### Requirement: Verified Typed Primitives And Covered Grammar Templates
Within published executable ability and effect records, the current capability schema SHALL accept only the closed ability, effect, nested cost, target, and condition shapes that the kernel currently consumes. Unknown variants, unsupported values, missing required fields, and unmodeled extra fields within those executable shapes SHALL fail validation rather than being partially executed. Legal actions SHALL separately publish typed caller-input metadata as a description of intended values; this baseline SHALL NOT treat that metadata as proof that every submitted value is runtime-validated. Normalized catalog snapshots SHALL preserve card identity, faces and rules text, mana and type facts, keywords, color identity, legality, characteristics, Commander eligibility, support state, and explicit catalog blockers as immutable engine inputs.

Current coverage SHALL be limited to schema-valid records lowered by the grammar's productions and characteristic rules of "Oracle Text Compilation To Closed Capabilities" for cards at tier `covered` or `verified`. The covered templates are: the implemented combat keywords and Indestructible, Partner as a keyword with no records, simple Auras, mana abilities with fixed, chosen, commander-identity, or opponent-land output and optional mana cost, life cost, land-count condition, or self-damage, land-type mana, activated abilities that draw, scry 1, search for a basic land or a land of listed subtypes, or untap a target artifact, cycling, self enter triggers that draw, scry 1, or exile a target player's graveyard, enters-tapped lands with their conditions, no maximum hand size, scoped cost reduction, static untap of artifacts, single-target destroy and exile with life riders, counterspells, fixed direct damage, card draw with life loss and X, sweepers, land searches to the battlefield, creature characteristics, the card shapes for permanents, basic lands, other lands, instants, and sorceries, and legendary permanents under the legend rule. A template or family name SHALL NOT imply that every card or every variation in that family is supported; a complete parse, the tier evidence, and a closed executable output remain mandatory.

#### Scenario: A normalized card matches covered templates
- **WHEN** a card's compilation is Complete through covered templates, its tier is `covered` or `verified`, and its lowered capability is schema-valid
- **THEN** the bundle records only the typed executable abilities and effects those templates lower to

#### Scenario: A near match contains extra behavior
- **WHEN** a card's line matches a template except for extra rules text, an unsupported keyword, or an unmodeled value
- **THEN** the line is an unmapped span or a not-lowerable node, the card is not Complete, and it stays unsupported instead of executing a partial approximation

#### Scenario: No card is supported by name
- **WHEN** a card's name matches a card that was supported by name before compiled grants
- **THEN** its support depends only on its compilation and tier, and no name table exists to consult

#### Scenario: Catalog facts are insufficient for a derived capability
- **WHEN** the catalog adapter lacks a type line or cannot derive mana production for a purported basic land
- **THEN** the normalized snapshot and capability bundle retain an explicit catalog blocker and do not mark the card supported

### Requirement: Behavioral Test Specification
The target rules library's behavior SHALL be specified by its own tests, not by recorded outputs of another implementation. Tests SHALL be named after the behavior they check and SHALL build game states through the library's typed state model. Together they SHALL cover setup and mulligans, turns and priority, the stack, mana and costs, lands, casting and commander tax, activation, resolution and targets, attachments and modifiers, triggers, state-based actions, combat, the untrusted boundary, viewer projections, replay, scenarios, the capability layer, Oracle-text compilation, and the ruleset structure parser.

Determinism SHALL be proven as properties over at least 32 seeds, each driving a seeded walker that chooses legal actions and their inputs by seeded rank:

- the same seed and actions produce equal canonical state, events, and hashes;
- replaying a walk's log of action identifiers, caller arguments, and expected state hashes through the untrusted path reproduces every logged hash and the live game's event hashes;
- a memoized state hash equals a fresh computation;
- every listed legal action, with inputs chosen from its published options, applies without an error, apart from reviewed exceptions recorded in the test;
- forged action identifiers, stale state hashes, and mismatched viewers are rejected.

A small set of pinned format vectors SHALL fix the canonical bytes and hashes of sample values, one shuffle order, one seeded rank, and one event chain. No pinned value SHALL depend on rules behavior.

Every grammar production and characteristic rule SHALL name one or more capabilities from the committed taxonomy whose behavior it lowers to, and SHALL have two kinds of support evidence. Its goldens are committed cases, each mapping a text, or for a characteristic rule a set of card facts, to its expected tree or records, with at least one near miss that it must not accept. Its engine template cases play its lowered records in the engine and declare the rule numbers of the rule anchors of each of those capabilities through the rule attribute of "Rule-Indexed Behavior Tests And Local Rules Anchor Check". The one exemption is a production that lowers only to records on the closed metadata-only list of "Oracle Text Compilation To Closed Capabilities": its case SHALL declare each record's own rule instead of the anchors of the capability it waits for, and SHALL show the record is retained without changing any legal action, or any event other than `game_started`'s snapshot digest. The anchor check SHALL apply the exemption to no other production. The same case code SHALL run as tests and in the support-manifest regeneration, so the manifest's tiers come from the cases the tests run. Each Complete card's generated smoke scenario SHALL be derived from its lowered records by a fixed probe for each record kind, never written by hand. A change that adds a production or characteristic rule SHALL record, in its evidence, an independent review of a sample of the Commander-legal cards that use it, with each sampled card's tree and round trip and a verdict. The sample is every such card when there are at most 25. Otherwise it is up to 25 Complete cards and up to 10 other cards, each chosen by seeded rank over Oracle IDs with the production identifier as the seed, plus every matched staple and milestone-deck card. A misread found in the sample SHALL be fixed, and the sample redrawn, before the change archives.

Each card at tier `verified` SHALL have a hand-written Verified case that asserts its behavior from its own expectations, never from its tree, and pins each face's text digest and tree digest and the card's records digest of "Card Support Tiers From Parser And Engine Coverage". The same case code SHALL run as tests and in the support-manifest regeneration. A change that alters a pinned value SHALL fail that card's case until the case and its pins are updated in the same change. Every card of the playtest walk fixture SHALL be `verified`.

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

#### Scenario: A grammar change alters a walk card
- **WHEN** a grammar change alters the tree or lowered records of a card in the playtest walk fixture
- **THEN** that card's Verified case fails until its pins and assertions are updated in the same change

#### Scenario: A walk card has no Verified case
- **WHEN** a card in the playtest walk fixture has no registered Verified case
- **THEN** the Verified coverage test fails and names the card

### Requirement: Target Replay And Kernel Contract Versioning
The target rules library SHALL bind every replay to the digest of its snapshot bundle, which carries the engine version and the shuffle algorithm. It SHALL verify that digest before applying any recorded action. Replay MUST apply the recorded actions in order through the trusted contract and stop at the first failing action, reporting its error code and zero-based index. The library SHALL publish its hash format, engine version, shuffle algorithm, and capability schema version as one queryable contract. A change to the canonical encoding rules SHALL publish a new hash format identifier and update the pinned format vectors in the same change. A change to rules behavior or to the state model, including a record field added, removed, or renamed, SHALL change the engine version without changing the hash format.

The capability bundle version SHALL be `capabilities-` followed by the lowercase hexadecimal canonical hash, under the caller domain tag `capability-content`, of the bundle's capabilities by card, its unsupported card identities, and each supported card's tier. It SHALL NOT include the build time, the parser version, or the grammar digest, so a grammar or manifest change changes a bundle's version only when it changes that bundle's records, unsupported identities, or tiers. The library SHALL publish the version function so a caller that builds a card set in batches can compute one version over the whole set. No caller SHALL hard-code a capability bundle version; a check of a recorded version SHALL check its form.

#### Scenario: Replay with the matching bundle
- **WHEN** a recorded replay is applied to the bundle whose digest it records
- **THEN** the library reaches the final state hash and event-hash sequence of the game that produced it

#### Scenario: Replay with a different bundle
- **WHEN** a recorded replay names a digest that differs from the supplied bundle's digest
- **THEN** the library returns the snapshot-mismatch outcome and applies no action

#### Scenario: Replay reaches a failing action
- **WHEN** a recorded action is not applicable at its position in the trace
- **THEN** replay stops at that action and reports its index and error code without applying later actions

#### Scenario: A replay was recorded under another engine version
- **WHEN** a replay recorded with a bundle built under an earlier engine version is applied to a bundle built under the current one
- **THEN** the digests differ and replay returns the snapshot-mismatch outcome instead of replaying under different rules

#### Scenario: A canonical-form change is made
- **WHEN** a change alters the canonical encoding rules
- **THEN** the pinned format vectors fail until the change publishes a new hash format identifier and updates the vectors

#### Scenario: A grammar change leaves a bundle's cards alone
- **WHEN** the grammar digest changes but every card of a bundle keeps its lowered records, support, and tier
- **THEN** that bundle's capability version and digest are unchanged

#### Scenario: A card's tier changes
- **WHEN** a supported card of a bundle moves between `covered` and `verified` with the same records
- **THEN** the bundle's capability version changes

### Requirement: Target Capability Layer Behavior
The target rules library SHALL provide the capability layer:

- normalized card snapshots built from a published card-facts record that carries every catalog value the normalizer reads, treating an absent value and a null value the same;
- the closed executable schema, expressed through closed record types plus a semantic validator, and the downgrade of a supported candidate that fails it;
- compiled grants from card facts and a support manifest, with the assessment states of "Validated Compiled Capability Grants";
- capability bundles, their unsupported-card lists, and their digest versions;
- classifier requirements with code, category, confidence, and evidence;
- the coverage grouping, counts, and order.

Building a bundle MUST take an explicit build time, normalized to UTC, and MUST NOT read a clock. Text normalization and matching MUST use invariant lowercasing and explicit character classes, and MUST NOT use culture-sensitive or case-insensitive regular-expression matching. Tests over a curated set of cards SHALL specify the layer's behavior. The set covers at least one card per grammar production and characteristic rule, basic lands, unsupported cards, catalog blockers, each assessment state, and semantic-schema downgrades.

#### Scenario: Normalize and build a curated card
- **WHEN** the library normalizes a curated card's facts and builds its capability bundle with a support manifest
- **THEN** the snapshot, capability record, support status, unsupported reasons, and requirements equal what that card's tests specify

#### Scenario: Card facts omit a value or carry null
- **WHEN** two card-facts records differ only in that one omits a value and the other sets it to null
- **THEN** both normalize to the same snapshot

#### Scenario: Build without a clock
- **WHEN** a caller builds a capability bundle
- **THEN** it must supply the build time, and two builds with the same inputs, manifest, and build time produce the same digest

### Requirement: Oracle Text Compilation To Closed Capabilities
The rules library SHALL compile a card's catalog facts into a compilation result by a pure, deterministic function of those facts and the library's grammar, with no I/O, clock, randomness, or culture. Compilation SHALL run only outside a game: in tests, in tools that build capability data, and when a capability bundle is built. No kernel transition SHALL call it, and the kernel SHALL keep receiving only closed capability records.

Compilation SHALL work per Oracle face in four stages. A face's text is that face's own stored Oracle text, empty when absent; the card-level text is used only for a card with no faces.

- **Normalize.** Each reference to the card's own name, the face's name, or, for a legendary card, the part of its name before the first comma SHALL become a self-reference token that keeps its printed form; a possessive ending that follows it SHALL be its own token. Parenthesized reminder text SHALL be removed, and whitespace SHALL be normalized. The text SHALL be split into closed token classes: words, numbers, power and toughness changes, brace symbols, punctuation and other symbol characters, self references, possessive endings, other characters, and line breaks. Words SHALL admit any letter, not only ASCII letters, and each punctuation, symbol, or other character outside a word or brace group SHALL be one token. Matching SHALL use invariant lowercasing and explicit character classes and MUST NOT use culture-sensitive or case-insensitive regular-expression matching. A control character other than a line break or tab, an unbalanced or nested parenthesis, or an unbalanced or nested brace SHALL fail the face.
- **Parse.** A characteristic rule MAY claim one exact ability line of a card it applies to; claims SHALL be checked before any production, and a claimed line SHALL become a node of a closed node kind naming that rule, not an unmapped span, and SHALL NOT be offered to the productions. Productions SHALL be tried in their declared order. Each production is a template of literal tokens and typed slots that must consume a whole ability line. Productions of the spell node kind SHALL be offered only to cards whose card types are exactly Instant or exactly Sorcery; the spell-card shape rule SHALL claim such a card after matching, only when a spell production read at least one of its lines. The self slot SHALL accept a self-reference token, or "this" followed by a card type or subtype on the card's own type line, or "this spell" on an instant or sorcery. The keyword slot SHALL accept a keyword from the grammar's keyword table or from the card's catalog keyword list; a keyword the table does not list SHALL be recognized but not lowerable. A line that no production accepts SHALL be an unmapped span. A line that two or more productions accept SHALL be ambiguous, and no production SHALL be chosen. Each node SHALL record its production or characteristic rule identifier, its node kind from a closed set, and its span: the face index plus start and end UTF-16 offsets into that face's Oracle text as the catalog facts store it, before any trimming. A production MAY recognize wording whose behavior the engine does not execute; its node SHALL be recognized but not lowerable and SHALL name each capability it waits for from the committed capability taxonomy, distinct and in line order, or no capability when the taxonomy has none. The one exception is a record of a closed, published metadata-only list, which a production MAY lower to although the engine keeps it without behavior, only while the engine already treats every player as the record states; the list holds only the no-maximum-hand-size record, which is honest because the engine imposes no maximum hand size on any player. A rule-indexed test SHALL fail as soon as the engine discards a player's cards to a maximum hand size, so the change that adds that rule also makes the record behavioral and removes it from the list. A combat keyword on a card whose types do not include Creature SHALL be recognized but not lowerable.
- **Lower.** Each node SHALL lower through its production or characteristic rule, and the card's characteristics, such as a creature's power and toughness, a basic land's mana, or a nonbasic land's basic land types, SHALL lower through declared characteristic rules, to the closed ability and effect records the kernel executes, assembled in one fixed order by record kind and line. The result MUST pass the capability schema. A characteristic that no characteristic rule models SHALL block lowering and name the characteristic. Exactly one card-shape rule (permanent card, basic land, other land, or instant or sorcery) SHALL claim the card, and a card that none claims SHALL be blocked naming its shape. The keywords the catalog facts list for the card MUST equal the keywords its keyword nodes name together with the keywords that the descriptors of its matched productions declare they account for, such as a keyword action like Scry printed inside an ability.
- **Round trip.** The tree SHALL be rendered back through the same templates, a claimed line through its characteristic rule's template, and the rendered token sequence MUST equal the normalized token sequence, compared ordinally by token class and printed form.

Each card SHALL receive exactly one outcome. **Complete** means every face has a tree, every span is in a node, every node lowers, no characteristic blocks lowering, the keyword facts agree, the round trip is equal, and the lowered capability passes the schema. **Partial** means a tree exists but at least one of those conditions fails. **Failed** means no tree exists; a card with layout `normal` and more than one face SHALL be Failed. Every Partial and Failed card SHALL carry reason codes, and each reason SHALL name its span and capability where it has one. The reason codes SHALL form closed sets that the library emits and that are held to the same closure and reachability checks as the sets of "Target Closed Unsupported Outcome Catalog". The library SHALL publish a parser version string and a grammar digest: the canonical hash, under the caller domain tag `oracle-grammar`, which the compilation layer uses as a caller without adding a library domain tag, of the ordered descriptors of its productions and characteristic rules, each giving its identifier, kind, template, lowering kind, and the catalog keywords it accounts for, together with its keyword table and characteristic blocker table. A change that alters a card's tree or outcome while the facts the compiler reads are unchanged SHALL change the parser version or the grammar digest.

A compilation result alone SHALL NOT grant support: a card is supported only through "Validated Compiled Capability Grants", which requires its manifest tier as well as its compilation.

#### Scenario: A card in tested templates compiles completely
- **WHEN** every Oracle line of a single-faced card is accepted by exactly one production, its characteristics are modeled, a shape rule claims it, and its tree renders back to its normalized text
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

#### Scenario: A keyword outside the table is printed
- **WHEN** a card's line is a keyword that its catalog keyword list names but the grammar's keyword table does not, such as Devoid
- **THEN** the line is a recognized, not-lowerable keyword node naming that keyword, not an unmapped span, and the outcome is Partial

#### Scenario: A keyword action is printed inside an ability
- **WHEN** a land's catalog keywords list Scry and its enter trigger "scry 1" is read by a production that declares Scry
- **THEN** the keyword facts agree; and when no production reads that line, the outcome is Partial with a keyword-facts reason

#### Scenario: A self reference names the card's own subtype
- **WHEN** an Aura's line refers to itself as "this Aura", or a Vehicle's as "this Vehicle"
- **THEN** the self slot accepts it as it accepts "this creature" on a creature

#### Scenario: No shape rule claims a card
- **WHEN** every line of a card is accepted but no card-shape rule applies, such as an instant with no text or a card of an unmodeled type
- **THEN** the outcome is Partial with a characteristic reason naming the card shape

#### Scenario: A rendered tree differs from its text
- **WHEN** a tree's rendering differs from the normalized text by any token
- **THEN** the outcome is Partial with a round-trip reason, even when every line was accepted

#### Scenario: The keyword facts disagree with the tree
- **WHEN** every line of a card is accepted, but the catalog's keyword list names a keyword that no keyword node names, or omits one that a node names
- **THEN** the outcome is Partial with a keyword-facts reason

#### Scenario: A card's layout is not compiled
- **WHEN** a card has a layout the grammar does not compile, a `normal` layout with more than one face, or text that holds a control character or a nested or unbalanced parenthesis or brace
- **THEN** its outcome is Failed with the matching reason, and no tree is produced

#### Scenario: The same card is compiled twice
- **WHEN** the same catalog facts are compiled twice under the same parser version and grammar digest
- **THEN** both results, their canonical encodings, and their tree digests are equal

### Requirement: Card Support Tiers From Parser And Engine Coverage
The repository SHALL assign every compiled card one support tier, `not_supported`, `covered`, or `verified`, from evidence alone. A card SHALL be `covered` only when all of the following hold:

- its outcome is Complete;
- every production and characteristic rule its compilation uses has at least one passing golden and at least one passing rule-indexed engine template case;
- its generated smoke scenario passes. That scenario builds a synthetic four-seat game from the card's lowered records alone, pays the card's cost by activating synthetic mana sources through the engine's published legal actions, plays, casts, or activates the card through those actions, driving any seat it needs, observes the effect each lowered record declares (a record of the metadata-only list has nothing to observe), reaches no rules error and no deferred effect, and reaches equal state hashes when run twice. Every event whose cause names one of the card's effect kinds MUST have a type that kind's interaction signature emits, or be a bookkeeping type of "Declared Interaction Signatures", and each of the card's records whose signature emits any event type MUST produce at least one of them.

A card SHALL be `verified` when it is `covered` and its Verified case of "Behavioral Test Specification" passes with matching pins. Every other card SHALL be `not_supported`, with closed tier reason codes that the library emits. Tier reasons SHALL appear only on `not_supported` cards, with one exception: a `covered` card whose registered Verified case has pins that differ from its compilation SHALL stay `covered` and carry the reason `verified_pin_mismatch`. Tiers SHALL be granted through "Validated Compiled Capability Grants".

The repository SHALL commit a support manifest at `src/catalog-seed/mtg/rules_support_manifest.jsonl`, in JSON Lines, for every Commander-legal Oracle card in the committed seed, a second one at `tests/Fixtures/playtest/walks/rules_support_manifest.jsonl` for the cards of the playtest walk fixture, and a third one at `tests/Fixtures/playtest/e2e-seed/rules_support_manifest.jsonl` for every Oracle card those three fixture files insert with game `mtg` and provider `scryfall`, the rows the Catalog read contract serves to the browser playtest servers. Only the browser playtest servers read the third one, through their seed-directory setting; the image and production configuration never name it. Each file's first line is a header holding the manifest format, the parser version, the grammar digest, a source object (its kind, `seed` or `fixture`, and the SHA-256 of the source's card file, or for the browser fixture of `tests/Fixtures/catalog/catalog.v1.data.sql`, `tests/Fixtures/decks/deck-catalog.supplement.sql`, and `tests/Fixtures/playtest/playtest-decks.supplement.sql` concatenated in that order, plus of the seed's manifest for a seed source), the number of cards and of rows, and counts of cards by outcome and tier. Then follows one row per face of every card, ordered by Oracle ID and then face index. Each row holds the card-level fields, repeated on every face row of the card: the Oracle ID, the card name, the input digest, the outcome, and the tier with its reasons. The card-level fields also include the records digest: the canonical hash, under the caller domain tag `oracle-records`, of the card's printed mana costs and its lowered abilities and effects, without its identity, name, or legalities, null unless the card is Complete. It also holds the face-level fields: the face index, the text digest, the reasons located on that face with their spans and capabilities (a card-level reason with no span goes on face 0), and the face's tree digest. The text digest is the canonical hash, under the caller domain tag `oracle-text`, of the face's Oracle text as the catalog facts store it (absent text counts as empty). The input digest is the canonical hash, under the caller domain tag `oracle-input`, of the card's normalized catalog snapshot together with its stored Oracle texts, which together hold every catalog fact the compiler reads. The tree digest is the canonical hash under the caller domain tag `oracle-tree`, null without a tree.

A check SHALL regenerate each manifest from committed files alone and compare it byte for byte with the committed file. It MUST NOT need a running stack, a database, or an ignored file. It MUST fail with a distinct source-mismatch message when the source digests differ from the header, and with a distinct version-mismatch message when the parser version or grammar digest differs. Otherwise it MUST fail when any byte differs, listing the changed rows by kind: tier gained, tier lost, outcome changed, and tree changed. The regeneration that writes a manifest MUST refuse to write when a card's tree digests or outcome changed for an unchanged input digest while the parser version and grammar digest are unchanged.

#### Scenario: A card meets every evidence condition
- **WHEN** a Complete card uses only productions with passing goldens and engine template cases, and its generated scenario passes with its signature assertions
- **THEN** its manifest row records `covered`, and every bundle built with that manifest for the card's current facts grants it

#### Scenario: A production lacks engine evidence
- **WHEN** a Complete card uses a production or characteristic rule that has goldens but no engine template case
- **THEN** its row records `not_supported` with an untested-template reason naming the production

#### Scenario: A generated scenario fails
- **WHEN** a Complete card's generated scenario reaches a rules error or a deferred effect, cannot pay the card's cost, or its two runs reach different state hashes
- **THEN** its row records `not_supported` with a scenario-failure reason

#### Scenario: A generated scenario sees an undeclared event
- **WHEN** a Complete card's effect causes an event whose type its kind's signature does not emit, or a record whose signature emits events produces none
- **THEN** its row records `not_supported` with the signature-mismatch reason

#### Scenario: A walk card's pins no longer match
- **WHEN** a covered card of the walk fixture has a registered Verified case whose pins differ from its compilation
- **THEN** its rows record `covered` with `verified_pin_mismatch`, and its Verified test fails

#### Scenario: A walk card passes its Verified case
- **WHEN** a covered card of the walk fixture passes its Verified case with matching pins
- **THEN** its rows in the seed and walk fixture manifests record `verified`

#### Scenario: The seed is refreshed without regenerating the manifest
- **WHEN** the committed seed changes and the manifest is not regenerated
- **THEN** the check fails with the source-mismatch message

#### Scenario: A grammar change rewrites a tree without a version change
- **WHEN** a change alters a card's tree for unchanged compiler inputs but leaves the parser version and grammar digest unchanged
- **THEN** the regeneration refuses to write the manifest, and the committed manifest's check fails

#### Scenario: A seed refresh changes a card's facts but not its text
- **WHEN** a regenerated seed changes a card's keywords, type line, power, toughness, or layout while its Oracle text is unchanged, and the manifest is regenerated
- **THEN** the card's input digest changes, and the regeneration writes the card's new outcome and tree without a version change

## ADDED Requirements

### Requirement: Legend Rule Choice
The rules library SHALL model rule 704.5j. When a player controls two or more legendary permanents with the same name, the library MUST make a legend-rule choice pending for that group. A permanent's name is its object name, or else its capability's name, compared ordinally. A permanent with no name MUST match none.

The choice MUST follow every other state-based action, once they reach a fixpoint, so a permanent that a state-based action already removes is never offered. A pending command-zone choice MUST come before it. Groups MUST be taken in APNAP order of their controller, then by name.

While a legend-rule choice is pending:
- the group's controller MUST have exactly one legal action of type `keep_legendary_permanent` per member, each with the ID `keep_legendary_permanent:<object_id>`, exactly the argument `object_id`, its object bound by the engine, and no inputs;
- every other seat MUST have no legal action;
- every other trusted action MUST fail with `legend_rule_choice_pending`.

Applying the action for an object outside the next group, or by any player other than its controller, MUST fail with `legend_rule_choice_not_pending`.

Keeping a permanent MUST put every other member of the group into its owner's graveyard, whether or not it is indestructible. Each move MUST have the zone-change reason `legend_rule`, a state-based cause with no origin, and a `state_based_action_applied` event whose action is `legend_rule`. A commander put into a graveyard this way MUST get the command-zone choice.

The pending choice MUST be derived from the battlefield and not stored, so the state encoding does not change. Adding the rule MUST change the engine version.

The compiler SHALL claim the Legendary supertype of a card with at least one of the card types Artifact, Battle, Creature, Enchantment, Land, or Planeswalker and neither Instant nor Sorcery through the characteristic rule `characteristic.legendary-permanent`, which names `cap.legend-rule` and lowers to no records. The `supertype:Legendary` blocker SHALL apply only to a legendary card that rule does not claim, such as an instant or a sorcery, and SHALL name no capability.

#### Scenario: Two copies of a legendary permanent
- **WHEN** a player controls two legendary permanents with the same name and no other choice is pending
- **THEN** that player has exactly two `keep_legendary_permanent` actions, no other seat has a legal action, and keeping one puts the other into its owner's graveyard with the reason `legend_rule`

#### Scenario: Permanents that do not trigger the rule
- **WHEN** a player controls legendary permanents with different names, two players each control one copy of the same legendary permanent, or a player controls two nonlegendary permanents with the same name
- **THEN** no legend-rule choice is pending and every permanent stays

#### Scenario: An indestructible copy is not kept
- **WHEN** the controller keeps one copy and the other copy is indestructible
- **THEN** the other copy is in its owner's graveyard

#### Scenario: Another action while the choice is pending
- **WHEN** a trusted action of another type is applied while a legend-rule choice is pending
- **THEN** it fails with `legend_rule_choice_pending` and the state does not change

#### Scenario: The wrong object or player
- **WHEN** `keep_legendary_permanent` is applied for an object outside the next group, or by a player other than the group's controller
- **THEN** it fails with `legend_rule_choice_not_pending` and the state does not change

#### Scenario: A legendary creature with no other text compiles Complete
- **WHEN** a legendary creature card whose only text is its stats is compiled
- **THEN** its outcome is Complete, `characteristic.legendary-permanent` is among its applied rules, and no `supertype:Legendary` reason is recorded

#### Scenario: A legendary sorcery stays blocked
- **WHEN** a legendary sorcery is compiled
- **THEN** its outcome is not Complete and its reasons include `supertype:Legendary`, naming no capability
