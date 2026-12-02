## TL;DR

- **One loader, 4a's.** 4a puts the support manifest loader in `Catalog` from the start, behind a `Catalog` contract (`ICatalogSupportManifest`) that holds the one parsed `SupportManifest` for the process, and carries the spec change that lets `Catalog` reference `Grimoire.GameRules`. This change reads the manifest only through that contract. No database table, no schema change.
- **One decision, the bundle's.** The library publishes the per-card decision its bundle builder applies: the `SupportManifest.Assess` result plus the snapshot's catalog blockers. A card counts as covered only when that decision grants it, so the badge never claims more than a playtest grants.
- **Counting.** Cards are Oracle IDs; faces carry reasons but are never counted. A format's legal cards are those whose stored legality is `legal` or `restricted`. Verified cards count as covered and are also reported as their own subset.
- **Aggregate.** One immutable in-memory snapshot per latest completed catalog import, built over the 33,383 cards legal in at least one format, started in the background at web host startup or on demand, one build at a time. Requests wait for the build in flight. A failed build is remembered for that import with backoff and answered as unavailable; the page shows an error with retry.
- **Routes.** Four reads on both catalog transports: browser routes under the session policy, bearer routes under `catalog:read`.
- **UI.** A tier badge and a "Rules Support" region on the detail routes, a "Rules Support" navigation link, a format overview, and a format page with a paged card list filtered by status and blocker. Capability blockers rank apart from other blockers. No badges in search results.
- **Order.** 4a, then this change, then `add-mechanic-glossary`, then 4b, 5, and 5a. 5a reuses this change's support read and badge.

## Context

Roadmap placement comes from 4a's checkpoint 2 (`openspec/changes/archive/2026-12-02-switch-bundles-to-compiled-cards/design.md`, Decision 13): 4a, then `report-engine-coverage`, then `add-mechanic-glossary` (checkpoint 3), then 4b, 5, and 5a (checkpoint 4). This change changes no support, engine, walk, AI policy, or fingerprint. Kind and estimate: structural, estimate 8 (set by 4a's Decision 13), outside the cumulative D2 totals.

**What 4a provides** (its design Decisions 7 to 11 and its `mtg-rules-capabilities`, `commander-playtesting`, and `modern-dotnet-platform` deltas):

- **Tiers.** `not_supported`, `covered`, and `verified`. A card is `verified` when it is `covered` and its hand-written Verified case passes with matching pins. In the seed manifest 33 cards are `verified`, among them Command Tower, Arcane Signet, Sol Ring, Lightning Bolt, Counterspell, and the five basic lands; the walk's synthetic cards exist only in fixture manifests.
- **Manifest v2.** Format `rules-support-manifest-v2`, with a `source` object in the header (`kind` `seed` or `fixture`, and card and manifest digests), counts by outcome and tier, and per row the card-level Oracle ID, name, outcome, tier, tier reasons, and records digest, and per face the face index, text digest, tree digest, and reasons. Each face reason has `code` and, only when present, `capability`, `detail`, and UTF-16 `start` and `end`. Two fixture manifests exist: the walk's under `tests/Fixtures/playtest/walks/`, which the app never reads, and the browser playtest servers' under `tests/Fixtures/playtest/e2e-seed/` (4a's Decision 18), which only those two test servers read as their seed directory.
- **Published library surface.** `OracleCompilation.ParserVersion` and `GrammarDigest`; `SupportManifest`, whose static `Parse` takes lines and returns a `SupportManifestParse` (`Availability`, `Manifest`, `Header`) and whose instance exposes `Header` (`Format`, `ParserVersion`, `GrammarDigest`, `Source`, counts) and `Rows` keyed by Oracle ID; `SupportManifest.Assess(CatalogCardFacts)`, which compiles the card live and returns a `SupportAssessment` whose `State` is the enum `SupportAssessmentState` (`Unavailable`, no available manifest; `NotAssessed`, no row; `Stale`, the face count, a face's text or tree digest, the outcome, or the row's records digest differs from the live compile, while the input digest, which covers legalities, is not compared; `Current`), with the row's `Tier` and `TierReasons` when current; `CapabilityBundle.Decide(CatalogCardFacts, SupportManifest)`, which clears the facts' legalities itself and returns a `CardSupportDecision` (`Assessment`, `CatalogBlocker` or null, `Capability`, `Granted`, and the one `UnsupportedReason` when not granted), which `CapabilityBundle.Compile` calls for each card. A snapshot catalog blocker (`missing_type_line`, `basic_land_mana_unknown`) is set whatever the assessment and wins over every other reason; otherwise `Decide` grants only a `current` card of tier `covered` or `verified` whose live capability passes the schema check (else `invalid_capability_schema`). 4a's `DecideIgnoresLegalities` test covers stored versus empty legalities. Also `SupportManifestRows.FromCompilation`, and `SupportTierReasons.All`, `CompilationReasons.All`, and `CapabilityUnsupportedReasons.All` as read-only sets. The library keeps the tier and outcome names internal and gives the assessment state no string form, so `Catalog` owns those wire tokens. The one thing 4a does not publish is face reasons: the parser checks that each face row has a `reasons` list and discards it. This change's slice A parses and exposes them.
- **Server wiring.** `Catalog` owns the manifest loader behind `ICatalogSupportManifest` (`Features/Catalog/Contracts/CatalogSupportManifest.cs`, implemented by `Internal/Seed/CatalogSupportManifestLoader.cs`), with three members: `Manifest`, `Availability` (`available`, `manifest_missing`, `manifest_malformed`, `manifest_version_mismatch`, written through `CatalogSupportManifestAvailabilityTokens`), and `EnsureLoadedAsync`, which performs or returns the single-flight load; the first two throw until it completes. It reads the seed directory's manifest once per process: in web mode without document generation a Catalog hosted service, `CatalogSupportManifestWarmup`, awaits `EnsureLoadedAsync` in `StartAsync`, so the load completes before the host serves requests (`CatalogSupportManifestLoaderTests.TheWebHostLoadsTheCommittedSeedManifestBeforeItServes`); `playtest-coverage` awaits it in `Program.cs`; the worker and other command modes never load it. Each process that loads it logs event 1500 or 1501 in the 1500–1509 sub-block (`DiagnosticEvents.CatalogSupport.cs`), and hands out `SupportManifest.Unavailable` when the file cannot be read or used. `Decks`' `ICardCapabilitySupport` (`Build`, `Decide`) builds bundles from it for the deck validator, `PlaytestAdapter`, and `PlaytestCoverageReports`. 4a's `modern-dotnet-platform` deltas to "Pure Game Rules Library" and "Decks Feature Owns Deck Persistence" let `Catalog` use a read surface, enforced by `tests/Grimoire.Server.Tests/GameRulesReferenceBoundaryTests.cs`: `SupportManifest` and `SupportManifestParse` (but not `SupportManifest.Assess` or `SupportManifest.FromRows`), the constructible `CatalogCardFacts` and `CatalogCardFace` records, `CapabilityBundle.Decide` and `CardSupportDecision`, the published reason sets' `All`, and, read-only, the public types reachable from those members' signatures (instance reads only; no static member, constructor, or record equality operator of those types).
- **Also from 4a.** A minimal `cap.legend-rule` (704.5j) is in the taxonomy and present, so a legendary permanent no longer gets `characteristic_not_modeled` for its supertype; only a legendary card with no permanent type does. The playtest perf harness now uses a real commander; this change does not touch it.
- **What 4a does not expose.** Face reasons (unmapped spans, capabilities, characteristic details), which blockers need.

**Today's figures** (the committed v2 seed manifest, `oracle-parser-2`): 32,643 cards in 33,489 rows (846 cards have two faces); outcomes `complete` 1,200, `partial` 30,257, `failed` 1,186; tiers `covered` 1,147, `verified` 33, `not_supported` 31,463. Tier reasons: `not_complete` 31,443, `scenario_cost_unpayable` 20. Face reasons: `unmapped_span` 44,569, `keyword_facts_mismatch` 8,748, `characteristic_not_modeled` 8,298 (largest detail `card_shape` 6,873), `not_lowerable` 5,645 (22 distinct capabilities, led by `cap.trample` 930; 62 distinct `keyword:` details, led by `keyword:devoid` 131), `unsupported_layout` 2,032, `lowering_rejected` 37. Every two-faced card is `failed` with only `unsupported_layout`, recorded on each face. The design does not depend on these numbers.

**Catalog size.** The committed seed holds 39,412 Oracle cards (`default_cards_seed_manifest.json` `oracle_count`). 33,383 of them are legal or restricted in at least one of the thirteen formats, and 32,643 in Commander. The remaining 6,029 are legal nowhere (tokens, art cards, un-sets, and the like) and appear in no format count.

**Seed versus catalog.** The image copies `src/catalog-seed/mtg`, manifest included, to `/app/catalog-seed/mtg` (`Catalog:SeedDirectory`). Snapshot imports and the refresh job replace the catalog with newer Scryfall data, so the stored text of a few cards drifts from the manifest's; `Assess` reports that as `stale`.

**Card facts paths.** `Catalog` has two ways to produce the library's facts, both through the internal `CatalogDeckCards.Facts(row, legalitiesWithheld)`: `ICatalogDeckCards.GetAsync`, which the deck validator and `PlaytestAdapter` use and which returns empty `DeckCatalogCardFacts.Legalities` while a card's release is unsettled (`DeckLegalityRelease.IsWithheld`), and the `ICatalogCommanderLegalCards` stream, which the coverage report uses with stored legalities and which reads only cards whose stored Commander legality is `legal`. `Decks` maps the contract facts onto the library's through `DeckCatalogCardFactsMapping`, `Playtesting` through `PlaytestAdapter.MapFacts`, and `PlaytestFactsMappingTests` holds the copies equal; `Catalog` never references `Decks`.

**Formats.** The catalog lists exactly thirteen formats in a fixed order (catalog-management "Catalog Card Presentation Semantics", `LegalityProductRule`). Cards legal in another format but not in Commander are few: 713 to 716 in each of Historic, Brawl, and Timeless, 256 in Alchemy, and 39 or fewer in every other format. The manifest has no rows for them.

**Other constraints.** Catalog reads run on two transports with identical representations (modern-dotnet-platform "Catalog Read Feature"). The public REST surface is an exact list (public-api "Bounded Public REST Surface"). Catalog diagnostic events use the 1500–1599 block; 4a took 1500–1509, and 1510–1519 is unassigned (delivery-and-operability "Structured Redacted Local Diagnostics", `DiagnosticEvents.Operations.cs`). Decision record 0002: rule numbers and top-level headings only, never Comprehensive Rules text. The capability taxonomy (`scripts/rules-coverage/data/capability-taxonomy.json`) is outside the Docker build context.

## Goals / Non-Goals

**Goals:**

- Every signed-in user can see one card's tier and, when it is not covered, its reasons in plain language, on the card's detail page.
- Every signed-in user can see, per format, legal, covered, and not covered counts, the covered percentage, and the top blockers, and can open the covered and uncovered cards of a format.
- What the app calls covered equals what a playtest bundle built from the same facts grants.
- The data has a shape the mechanic glossary can reuse.

**Non-Goals:**

- Changing any tier, outcome, reason, bundle, digest, or version.
- A second manifest loader, or moving 4a's.
- Tier badges or a tier filter in catalog search results.
- Assessing cards that are not Commander-legal; they show as `not_assessed`.
- Inline Oracle-text highlights or rule headings (5a), and the glossary itself.

## Decisions

### Decision 1: Read The Manifest Only Through 4a's Catalog Loader

The read model takes the parsed manifest and its availability from 4a's `ICatalogSupportManifest` (`Manifest`, `Availability`) and never opens the file. The availability values are used unchanged as this change's reasons:

| Availability | When |
| --- | --- |
| `available` | The file parsed and its parser version and grammar digest equal the library's |
| `manifest_missing` | The file cannot be read: it does not exist, or reading it fails with an I/O or access error |
| `manifest_malformed` | The library reports a parse failure, including a format other than v2 |
| `manifest_version_mismatch` | The header's parser version or grammar digest differs from the library's |

4a's loader logs the one manifest event (1500 or 1501); this change adds none for loading.

**The library reference.** 4a's `modern-dotnet-platform` deltas already let `Catalog` use every library member this change needs, so this change adds no library-reference delta. Checked against that read surface:

| This change uses | Covered by |
| --- | --- |
| The parsed manifest's header (`Header.ParserVersion`, `Header.GrammarDigest`) and rows | `SupportManifest`, `SupportManifestHeader`, `SupportManifestRow`, `SupportManifestFace` |
| Face reasons (slice A) | a new read-only public record, `SupportManifestFaceReason`, reachable through `SupportManifestFace.Reasons` |
| Building `CatalogCardFacts` and its faces from `DeckCatalogCardFacts` | the constructible `CatalogCardFacts` and `CatalogCardFace` |
| The per-card decision, its assessment, tier, tier reasons, catalog blocker, and unsupported reason | `CapabilityBundle.Decide`, `CardSupportDecision`, and the reachable `SupportAssessment` and `SupportAssessmentState`, read-only |
| Label totality over `SupportTierReasons.All`, `CompilationReasons.All`, and `CapabilityUnsupportedReasons.All` | the published reason sets |

This change never calls `Assess` directly, never uses `FromRows` or `SupportManifestRows` outside test assemblies, builds no bundle, and compares library values only through their members (the boundary test forbids the records' static equality operators). Confirmed against 4a as built: all three reason sets are published.

**Load timing.** The web host loads the manifest at startup (4a), before the snapshot build starts and before any rules support request reads `Manifest`, so no request performs the read or meets the not-yet-loaded exception. Confirmed against 4a as built: `CatalogSupportManifestWarmup.StartAsync` awaits the load, and hosted services start in sequence before the host serves.

No seed-digest check runs at run time. The image carries one commit's seed, manifest, and library, and 4a's `SupportManifestTests` holds them together. A misconfigured directory fails the version check or shows up as `stale` cards.

Rejected:

- **Import the manifest into a database table.** A new shape version, a writer, grants, and a reload per image, to copy a file the server already holds in memory.
- **Compute tiers at run time.** A tier needs goldens, engine template cases, Verified cases, and generated scenarios, which only the test run has.
- **A loader of our own.** Two parsed copies could disagree, and 4a already put the loader in `Catalog`.

### Decision 2: Per-Card Status From The Bundle's Own Decision

**4a's decision.** `CapabilityBundle.Decide(CatalogCardFacts, SupportManifest)` returns a `CardSupportDecision`: the `SupportAssessment`, the snapshot's catalog blocker or none, whether the card is granted, and the one unsupported reason when it is not. `CapabilityBundle.Compile` calls it for each card, so the read model and every bundle decide through the same code.

The read model calls `Decide` and maps it:

| Decision | Assessment | Effective tier | Shown |
| --- | --- | --- | --- |
| granted, tier `verified` | `current` | `verified` | outcome, tier reasons if any |
| granted, tier `covered` | `current` | `covered` | outcome, tier reasons if any |
| not granted, `current` (tier `not_supported`, or any tier with a catalog blocker) | `current` | `not_supported` | outcome, tier reasons, face reasons, catalog blocker, blockers |
| `stale` | `stale` | `not_supported` | an explanation that the card's text changed since the manifest was generated; no reasons |
| `not_assessed` | `not_assessed` | `not_supported` | `not_assessed_reason`: `not_commander_legal` when the stored Commander legality is not `legal`, otherwise `not_in_seed`; no reasons |
| `unavailable` | none | none | the route answers rules-support-unavailable |

A card counts as covered exactly when it is granted. Tier reasons are shown whenever the card is current, because 4a lets a `covered` walk card carry `verified_pin_mismatch`. Reasons from a stale row are never shown: their spans describe text the card no longer has. A catalog blocker on a stale or not-assessed card is not shown either: the card is already not supported for a reason the page states.

**Wire tokens.** `Catalog` maps `SupportAssessmentState` to `current`, `stale`, `not_assessed` (and treats `Unavailable` as the unavailable outcome), and holds the tier (`verified`, `covered`, `not_supported`) and outcome (`complete`, `partial`, `failed`) names as its own constants, because the library keeps them internal. A unit test holds those constants equal to the committed manifest's header counts keys.

**Which facts.** Both paths map facts through `CatalogDeckCards.Facts` and then member for member onto `CatalogCardFacts`, as `Decks` and `Playtesting` already do (an integration test holds the third copy equal from the test side, as `PlaytestFactsMappingTests` does, since `Catalog` cannot reference `Decks`):

- The per-card route reads the card through the same internal query `ICatalogDeckCards` uses, so its facts, withheld legalities included, are exactly the ones `PlaytestAdapter` and the deck validator pass. A new internal entry point on `CatalogDeckCards` runs that query in its one read-only transaction and also returns the card's stored Commander legality beside the possibly-withheld facts; the rules support read uses that legality only for `not_assessed_reason`: that query returns empty legalities for a card whose release is unsettled, which would otherwise make every such card `not_commander_legal`. A withheld card therefore shows the same badge and region as any other card with its decision; when it has no manifest row, which is usual for a preview card, it shows `not_in_seed` if its stored Commander legality is `legal`, and `not_commander_legal` otherwise.
- The snapshot streams every card legal in at least one format, with stored legalities, which it needs for format membership. `ICatalogCommanderLegalCards` reads only Commander-legal cards, so slice C adds its own query over the same row shape and `CatalogDeckCards.Facts(row, legalitiesWithheld: false)`.

The two differ only in legalities, and the decision does not read legalities: `Decide` clears them itself, and 4a's `DecideIgnoresLegalities` test proves it. This change's integration test proves a withheld-legality card's badge equals its playtest grant.

**Face reasons (slice A).** The parser reads each face's `reasons` list into a new public record, `SupportManifestFaceReason` (`Code`, `Capability` or null, `Detail` or null, UTF-16 `Start` and `End` or null), exposed in file order as `SupportManifestFace.Reasons`, and rejects a malformed reason as it rejects any malformed row (`manifest_malformed`): a reason is well formed when it has a non-empty string `code`, optional string `capability` and `detail`, and `start` and `end` both present or both absent, integers with 0 ≤ start ≤ end. `Reasons` defaults to an empty list, never a default array. Nothing compares, digests, or validates them beyond their shape, and `SupportManifestRows.FromCompilation` is unchanged; server tests attach reasons to its rows with `with`. These are the reasons the manifest recorded. The grant is decided live, but the reasons of a `current` card can be out of date: staleness compares face count, outcome, text, tree, and records digests, not the keywords, type line, power and toughness, or mana cost that `keyword_facts_mismatch` and `characteristic_not_modeled` depend on, so a refresh that changes only those leaves the card `current` with its recorded reasons (Risks).

### Decision 3: Count Cards, Not Faces

- A card is an Oracle ID. Every count counts cards.
- A card's tier, assessment, and outcome are card-level.
- A card's reasons are the union of its faces' reasons. Blockers derive from that union and are deduplicated per card.
- The detail region lists reasons per face, under the face's name, on the face where the manifest records each. A spanless reason sits where the manifest puts it; `unsupported_layout`, for example, is recorded on every face, and blockers deduplicate it.
- A manifest row whose Oracle ID is not in the stored catalog is ignored. A catalog card absent from the manifest is `not_assessed`.

### Decision 4: Blockers, Their Two Groups, And Labels

A blocker is a `kind` and a `code`, written as the key `kind:code`. Each current, not-granted card gets the distinct keys its reasons produce:

| Source | Key | Group | Label |
| --- | --- | --- | --- |
| A face reason that names a capability (`not_lowerable`, or `characteristic_not_modeled` with a capability) | `capability:<capability id>` | capability | the capability's taxonomy name, such as "Trample" |
| A face reason whose detail is `keyword:<name>` (4a's not-lowerable keyword node) | `keyword:<name>` | other | "Keyword the engine cannot run yet: " plus the keyword in title case, such as "Devoid" |
| A `template_untested` tier reason | `production:<production id>` | other | "Pattern without engine tests: <production id>" |
| A `characteristic_not_modeled` face reason without a capability | `characteristic:<detail>` | other | "Not modeled yet: " plus the detail's prefix label and, when the detail has a `:<value>`, the value, such as "Subtype Vehicle" or "Card shape"; an unknown prefix shows the raw detail |
| The snapshot's catalog blocker | `catalog:<code>` | other | the code's label |
| Any other face reason, or a tier reason other than `not_complete` | `reason:<code>` | other | the code's label |
| The decision's unsupported reason, when a current, not-granted card has no other key (for example `invalid_capability_schema`) | `reason:<code>` | other | the code's label |

`not_complete` is never a key: the face reasons say why the card is not Complete. A granted, stale, or not-assessed card has no blockers. Every current, not-granted card has at least one key.

**Keywords (4a's Decision 3, as built in `OracleCompiler`).** A not-lowerable node gives one `not_lowerable` reason per capability it names, each with that capability and no detail; one reason per keyword the keyword table does not hold, with detail `keyword:<name>` (lowercase in the committed manifest) and no capability; and a bare `not_lowerable` reason when it names neither. So a reason carries at most one capability and never both a capability and a `keyword:` detail. A table keyword such as Prowess gives one `capability:` key per capability of its entry; Devoid, Convoke, and the like give `keyword:` keys, and no `reason:not_lowerable` key; only the bare reason gives `reason:not_lowerable`. The `keyword:` prefix is hard-coded in `Catalog`, since the library keeps it internal.

**Characteristic details (as built).** `supertype:<value>`, `card_type:<value>`, `subtype:<value>`, and the bare tokens `card_shape`, `mana_cost`, and `power_toughness`. `power_toughness` always names `cap.computed-amounts`, `subtype:Equipment` names `cap.equipment`, and `card_type:Planeswalker` names `cap.planeswalkers`, so those give capability keys; the rest give `characteristic:` keys.

**Two rankings (orchestrator decision).** Capability blockers and other blockers rank separately, so broad keys such as `reason:unmapped_span` or `characteristic:card_shape` do not push every capability off the overview. Within each group, a format's blockers rank by the number of its current, not-granted legal cards that have the key, descending, then by key in ordinal order. The overview shows the top five of each group; the format page lists both groups in full.

**Labels.** One English label per code in the library's published `SupportTierReasons.All`, `CompilationReasons.All`, and `CapabilityUnsupportedReasons.All`, in one table in `Catalog`. A unit test fails when a published code has no label or the table labels a code in none of the sets. The sets as built hold exactly the 28 codes below and in the next paragraph:

| Code | Label |
| --- | --- |
| `not_complete` | The parser does not fully understand this card's text |
| `template_untested` | Uses a text pattern that lacks engine tests |
| `scenario_cost_unpayable` | The test game could not pay this card's cost |
| `scenario_action_unavailable` | The test game could not cast or play this card |
| `scenario_rules_error` | The test game hit a rules error |
| `scenario_effect_deferred` | The test game deferred one of this card's effects |
| `scenario_probe_unobserved` | The test game did not see this card's effect happen |
| `scenario_nondeterministic` | The test game gave different results on two runs |
| `scenario_signature_mismatch` | The test game saw events this card's behavior does not declare |
| `verified_pin_mismatch` | This card's hand-written check no longer matches its text |
| `unsupported_layout` | The parser does not handle this card layout yet |
| `catalog_facts_insufficient` | The catalog lacks facts the parser needs |
| `malformed_text` | The parser cannot read this card's text |
| `unmapped_span` | Text the parser does not understand yet |
| `ambiguous_production` | Text that matches more than one pattern |
| `not_lowerable` | Recognized, but the engine cannot run it yet |
| `characteristic_not_modeled` | A card characteristic the engine does not model yet |
| `keyword_facts_mismatch` | The catalog's keywords disagree with the parsed text |
| `lowering_rejected` | The parsed behavior failed the engine's checks |
| `round_trip_mismatch` | The parsed text does not reproduce the card's wording |
| `missing_type_line` | The catalog has no type line for this card |
| `basic_land_mana_unknown` | The catalog does not say which mana this basic land makes |

The remaining `CapabilityUnsupportedReasons` codes (`capability_not_covered`, `capability_not_assessed`, `support_manifest_stale`, `support_manifest_unavailable`, `capability_not_authored`, `invalid_capability_schema`) get labels too, for totality. On a current, not-granted card the decision's unsupported reason can only be a catalog code (which gives the `catalog:` key), `invalid_capability_schema`, or `capability_not_covered`, so only those two can become the fallback `reason:` key (Decision 4); the others restate an assessment that already explains itself, and `Decide` never returns `capability_not_authored`. Every code still needs a label for totality. A capability id missing from the taxonomy at run time is labelled with the raw id rather than failing the read.

Characteristic prefixes: `supertype` "Supertype", `card_type` "Card type", `subtype` "Subtype", `card_shape` "Card shape", `power_toughness` "Power and toughness", `mana_cost` "Mana cost".

**Capability names.** `Grimoire.Server.csproj` embeds the committed `scripts/rules-coverage/data/capability-taxonomy.json` (schema `capability-taxonomy-v1`, 128 capabilities) through a relative `Include` and a fixed `LogicalName`, the first embedded resource from outside the project directory; the `Dockerfile` copies that one file into the publish stage before `dotnet publish`, and `.dockerignore` re-includes it, with a new `scripts/stack/stack.test.mjs` assertion for the line. `Catalog` reads each capability's `id`, `name`, `kind`, and `rules`, not its `definition`, `prerequisites`, `effort`, or `present`. A unit test fails when a capability named in the committed manifest is missing from the taxonomy (all 22 are present today). Rejected: a hand-kept copy of the names, or a runtime file path to configure.

**Excerpts.** A span reason of a current card carries `excerpt`, the substring `[start, end)` of the text the compiler read for that face: the stored card face's Oracle text when the card has faces, otherwise the card's Oracle text (the library's internal stored-faces rule, which `Catalog` repeats and a test holds equal on the committed manifest's spans). The offsets index that stored text, not the detail page's display text, which drops blank lines; an excerpt whose span falls outside the stored text is null. No other text is returned, and capability rules are rule numbers only (decision record 0002).

### Decision 5: One Snapshot Per Catalog Import, Awaited By Requests

The per-format figures come from one immutable snapshot:

1. Require an available manifest (Decision 1).
2. In one read-only `REPEATABLE READ` transaction, read the latest completed catalog import's identifier, which becomes the snapshot's key, and stream the facts and stored legalities of every Magic Scryfall Oracle card that is `legal` or `restricted` in at least one of the thirteen formats (33,383 cards on the committed seed). Cards legal nowhere are not read.
3. For each card: its legal formats (`banned`, `not_legal`, and an omitted format are not legal), its stored keywords, its `Decide` result, effective tier, and blocker keys. The snapshot keeps these per card for `IRulesSupportReads`.
4. Aggregate per format: the counts and both ranked blocker groups. Precompute, per format and status, the card list ordered by invariant-lowercased name, compared ordinally, then Oracle ID.
5. Publish by swapping one reference.

**Lifecycle (orchestrator decision).**

- **Start.** In the web host, 4a's `CatalogSupportManifestWarmup` awaits the manifest load in `StartAsync` as today and then, when the manifest is available, starts a background task without awaiting it; that task, not `StartAsync`, checks catalog readiness and reads the latest completed import's identifier, and starts the build only when the catalog is `available`, so no database read delays startup. `StopAsync` cancels the build in flight and awaits it; a cancellation at shutdown is not a failure, logs no 1511, and remembers nothing. The start is on by default and governed by one setting, `Catalog:RulesSupport:BuildAtStartup`, bound by an options class in `Internal/RulesSupport/` and registered in `CatalogModule`; `GrimoireWebApplicationFactory` turns it off so integration hosts build only on demand or when a test opts in, keeping their readiness cache and privilege tests unaffected. Its registration stays as 4a built it (web mode without document generation), so the worker, document generation, and one-shot commands never build one; `OperationsModeRegistrationTests` keeps pinning that. In the web host, a request builds it on demand if the startup build did not run.
- **Serve.** An aggregate request reads the latest completed import's identifier and its completion order (one indexed read, ordered as `CatalogImportAuditReads.LatestSuccessful` orders imports: `finished_at` with nulls first, then `inserted_at`, then `id`). If the snapshot's import is that one, or completed later, the request is served from memory.
- **Wait.** Otherwise the request waits for the one build in flight, starting it if none runs; at most one build runs at a time. When the build finishes, a waiter accepts its snapshot if the snapshot's import completed no earlier than the one the waiter observed, and otherwise waits for the next build. The build runs on the host's stopping token; a cancelled request stops waiting and leaves the build running. A previous snapshot is never served for an older import than the one observed, so the figures always agree with the per-card badge.
- **Fail.** A failed build is logged and remembered against the import identifier its transaction read. Every build starts with an observed identifier, the starting request's or, for the startup build, the one the hosted service reads before starting it; a build that fails before its transaction reads an identifier is remembered against that observed identifier. No sentinel is used. Until its backoff expires, requests for that identifier get the remembered outcome at once and start no build. The backoff starts at 30 seconds and doubles after each further failure for the same identifier, up to 15 minutes; a new identifier starts fresh.
- The remembered outcome: a permission failure (`42501`) answers catalog-unavailable as every catalog read does (state `incompatible`, the existing privilege-denied reason, readiness invalidated); any other failure answers rules-support-unavailable with reason `snapshot_failed`. The catalog-unavailable problem carries the catalog state, which is still `available` after a non-permission failure, so that case gets its own reason rather than a false catalog state.
- Oracle card facts change only through a completed import (assumption A3).

The per-card route does not use the snapshot: it reads one card's facts and calls `Decide`, so the detail page never waits for a build.

**Budgets**, measured over the full committed catalog and recorded in Implementation Evidence: snapshot build at most 15 seconds at p95 (the compile-cards archive measured a whole-seed compile at 4.1 seconds; the rest is the facts stream); per-card read at most 100 ms at p95 once the manifest is loaded; aggregate and list reads at most 50 ms at p95 from a built snapshot; managed memory growth for the snapshot at most 128 MB beyond 4a's parsed manifest; slice A's face reasons also grow the parsed manifest in every process that loads it, and task 4.7 records that growth separately. A miss stops the slice for the owner.

Rejected:

- **Answer `503` while building and let the page poll.** A build that fails every time would loop forever behind a "preparing" message, and the extra state adds a reason, a header, polling, and tests for a wait of seconds.
- **A table written at import time.** Schema work and a write path for data that is a function of the image.
- **SQL aggregation.** Tiers are not in the database, and the decision is .NET code.
- **Block startup on the build.** Readiness would wait up to the build budget, and a failing build would keep the web host from starting; a background start gives the same warm snapshot without either.
- **Build in every role.** The worker and one-shot commands never serve these routes.

### Decision 6: Routes, Order Of Checks, And Wire Shapes

Both transports, one read service, identical representations:

| Operation | Browser route (`AuthenticatedUser`) | Bearer route (`catalog:read`) |
| --- | --- | --- |
| Card support | `GET /app-api/catalog/mtg/cards/{id}/rules-support` | `GET /api/v1/catalog/mtg/cards/{id}/rules-support` |
| Format overview | `GET /app-api/catalog/mtg/rules-support/formats` | `GET /api/v1/catalog/mtg/rules-support/formats` |
| One format | `GET /app-api/catalog/mtg/rules-support/formats/{format}` | `GET /api/v1/catalog/mtg/rules-support/formats/{format}` |
| Format card list | `GET /app-api/catalog/mtg/rules-support/formats/{format}/cards` | `GET /api/v1/catalog/mtg/rules-support/formats/{format}/cards` |

Pipeline and auth boundary, for every operation: the route group's policy (session, or `catalog:read` bearer; each rejects the other credential), then catalog readiness (`503` catalog-unavailable unless `available`), then parameters (`400` for a malformed identifier, `status`, or `blocker`; `404` for an unknown format), then manifest availability (`503` rules-support-unavailable with a `reason`), then for the card route the card itself (`404` card-not-found), and for the format routes the snapshot (awaited; a remembered failure answers as Decision 5 says). Routes are literal, so the bearer routes outrank the anonymous `/api/v1/{**path}` fallback. Nothing logs an identifier, filter, card name, or Oracle text. Every statement is a read.

Parameters:

- `{format}`: one of the thirteen lowercase legality keys; anything else is `404` with `urn:grimoire:problem:catalog-format-not-found`.
- `status`: `covered` (covered or verified), `verified`, `not_supported`, `stale`, or `not_assessed`; absent or empty means `not_supported`; anything else, or a repeated `status`, is `400`.
- `blocker`: at most 200 code points, the cap catalog search puts on its text; a `kind:code` key whose kind is `capability`, `keyword`, `production`, `characteristic`, `catalog`, or `reason` and whose code is not empty, split at its first colon (so `characteristic:subtype:Vehicle` has kind `characteristic` and code `subtype:Vehicle`) and matched case-sensitively; an empty `blocker` means none, and a repeated `blocker` is `400`. It applies only to not-supported cards, so it is allowed when `status` is absent or `not_supported` and is `400` with any other `status`. A well-formed key no card has returns an empty page.
- `page`: bound as catalog search binds it; twenty cards per page.

Problem types (browser transport, in `CatalogProblemTypes`): the existing `catalog-unavailable` (members `catalogState`, `catalogReason`) and `catalog-card-not-found`, plus `urn:grimoire:problem:rules-support-unavailable` (`503`, member `reason`: `manifest_missing`, `manifest_malformed`, `manifest_version_mismatch`, or `snapshot_failed`, as the playtest problems name theirs) and `urn:grimoire:problem:catalog-format-not-found` (`404`). A browser `400` is the existing validation problem keyed by parameter name. The bearer transport writes through `PublicApiFailures`, whose `404` and `503` carry only `errors.detail` today: its service-unavailable writer gains an optional reason, written as `errors.reason`, and existing callers are unchanged. `page` is never a `400`: as in catalog search, a missing or invalid value means page 1.

Wire shapes (snake_case):

- **Provenance**, on every success: `parser_version` and `grammar_digest` from the manifest header (equal to the library's whenever support is available), and `catalog_data_as_of` (the catalog data date, or null; on the format routes the snapshot's import date, so the counts and the date agree) with `catalog_data_as_of_display`. The display string is a localized date under public-api "Locale-Aware Additive Presentation Fields", as the Oracle detail's `catalog_data_as_of_display` is. No seed date is returned (owner decision, task 1.2): reading the seed's `default_cards_seed_manifest.json` at web time would break catalog-management "Seed Bootstrap And Symbology Refresh" on the browser playtest servers, and the support manifest header carries no date.
- **Blocker:** `key`, `kind` (`capability`, `keyword`, `production`, `characteristic`, `catalog`, `reason`), `code`, `label`, `rules` (the capability's rule numbers for a capability blocker, otherwise empty); in the overview and one-format results also integer `cards`; card-list entries' blockers carry no `cards`.
- **Card support** `data`: `oracle_card_id`, `name`, `tier` (`verified`, `covered`, or `not_supported`), `assessment`, `not_assessed_reason`, `outcome` (null unless `current`), `catalog_blocker` (`code` and `label`, or null), `tier_reasons` (`code`, `label`, `detail`), `blockers`, `faces` (`index`, `name`, `reasons` of `code`, `label`, `capability`, `capability_label`, `detail`, `start`, `end`, `excerpt`; every face of a current card, with an empty `reasons` list when it has none, and an empty `faces` list for a stale or not-assessed card), `provenance`.
- **Format counts:** `key`, `label`, `legal_cards`, `covered_cards` (granted: covered or verified), `verified_cards` (a subset of `covered_cards`), `not_supported_cards` (current, not granted), `stale_cards`, `not_assessed_cards`. Covered, not supported, stale, and not assessed sum to `legal_cards`.
- **Overview** `data`: `provenance`, `formats` in legality-list order, each the counts plus `top_capability_blockers` and `top_other_blockers` (at most five each).
- **One format** `data`: `provenance`, `format` (counts), `capability_blockers` and `other_blockers` (each in full, ranked).
- **Card list:** `data` of `oracle_card_id`, `name`, `tier`, `assessment`, `blockers` (the first three in key order); `meta` of `page`, `page_size`, `total_entries`, `total_pages`, `has_more`, `next_page`, as catalog search names them, without search's `mode`, plus `provenance`, which sits in `meta` because `data` is an array.

Per-capability and per-keyword counts are not computed or returned (orchestrator decision, Decision 10).

Percentages are not on the wire; clients compute them.

**Scope (orchestrator decision).** Bearer routes reuse `catalog:read`: the data is derived from catalog cards, is not personal, and has the same audience.

**Separate route, not a detail field.** The detail contract stays as it is, the detail page renders when support is unavailable, and the two load in parallel.

**Drill-down here, not in catalog search.** A tier filter in catalog search would need tiers in the database or a 33,000-identifier parameter in the search SQL. The format card list is served from the snapshot and links each card to its detail page.

### Decision 7: Generated Contracts

Endpoints declare their response types, problem types, and parameters as the catalog endpoints do. The rules support browser routes document their `503` as one schema covering both problem types: the catalog-unavailable members and an optional `reason` whose values are a named component enum (`manifest_missing`, `manifest_malformed`, `manifest_version_mismatch`, `snapshot_failed`), so runtime bodies still conform; their `404` names `catalog-format-not-found` or `catalog-card-not-found`. The public document's `PublicApiError` gains an optional string `reason`. The application document (`src/backend/Grimoire.Server/openapi/grimoire.json`) gains the browser operations; the committed public document (`grimoire-public.json`) gains the bearer operations under `catalog:read`. `pnpm --filter @grimoire/frontend contract:generate` regenerates `src/frontend/src/api/generated/schema.ts`. `src/frontend/src/api/catalog.ts` adds typed functions and type aliases; feature code imports only the adapter. `src/frontend/src/api/problem.ts` today classifies a `503` as a catalog problem only when it carries a valid `catalogState`, so it gains a `rules-support-unavailable` kind carrying `reason`, checked against the generated reason union as `catalogStates` is, and `problemTypes` gains both new problem types; without it every reason would read as an unexpected error.

### Decision 8: Vue Routes, Components, Accessibility, And Mobile

The views and components live in the lazy catalog route group (`src/frontend/src/features/catalog/`, new files under `rules-support/`) and its 150 KiB budget (`catalog: 153_600` in `src/frontend/scripts/check-bundle-budgets.mjs`). The adapter functions in `src/frontend/src/api/catalog.ts` are re-exported through the `@/api` barrel, so they count against the 250 KiB initial budget; task 6.6 records both.

- **Navigation.** `AppShell.vue` adds "Rules Support" after "Catalog" in Primary Navigation, for every signed-in user.
- **Badge.** On the Oracle and print detail routes, which both render `CatalogDetailView.vue`, beside the card name, an in-page link to `#rules-support` reading "Rules: Verified", "Rules: Covered", or "Rules: Not supported". The words carry the meaning; color only reinforces it. Activating it scrolls to and focuses the region (`tabindex="-1"`) without a route change, because the view reacts to every `fullPath` change and `router.ts` does not scroll to hashes. No badge while loading or when support is unavailable. Search results get no badge (non-goal).
- **Region.** `RulesSupportRegion.vue`, a `section` with `id="rules-support"` and an `h2` "Rules Support". It spans the page width directly after the detail grid whose last column is the Legality section, before Prints; on a card with no released gameplay print, which has no Legality section, it follows the Release Pending section. It shows the tier, the assessment as a sentence, the outcome, the catalog blocker, tier reasons, blockers, the per-face reasons (face name as `h3` on multi-face cards) with each excerpt quoted, and the parser version. A verified card's sentence says a hand-written check also confirms it. Each reason item has the stable id `rules-support-face-<face>-reason-<n>`, `n` its zero-based position in that face's list. Stale and not-assessed cards get a fixed explanation and no reasons. The detail page's existing tests in `src/frontend/src/app/collection.test.ts` and `src/frontend/src/features/collection/productEvents.test.ts` reject unhandled requests, so they gain a rules support handler. The region has its own loading (`aria-busy`), unavailable, and error-with-retry states, and a failure never hides the rest of the detail page.
- **Overview.** Route `/catalog/mtg/rules-support`, name `rules-support`. An `h1`, the provenance line (parser version and the catalog data date's display string), and one `article` per format with an `h2` name, the covered percentage as text, the verified count, a stacked bar (`aria-hidden`; the counts are text beside it), a description list of the counts linking to the matching card list, and two short ordered lists, "Top missing capabilities" and "Other top blockers", each linking to the filtered list. One column below 768 pixels, three at 1440.
- **Format page.** Route `/catalog/mtg/rules-support/:format`, name `rules-support-format`. The counts, the two blocker groups (capability blockers with their rule numbers), a `nav` "Card status" whose links set `status` and mark the current one with `aria-current`, a removable blocker chip, the card list (names link to the detail route; verified cards are labelled), and a pagination control of its own, `rules-support/CardListPagination.vue`, modelled on the inline one in `CatalogListView.vue`, which moves focus to the list heading after a page change. `status`, `blocker`, and `page` are router URL state in one canonical form: `status` omitted for `not_supported`, `blocker` omitted when none, `page` omitted for page 1. A link to any status but `not_supported` drops `blocker`, and any change to `status` or `blocker` drops `page`, so no in-app link leads to a `400`.
- **Percentages.** `Intl.NumberFormat` in the user's locale, one decimal place; "<0.1%" for a nonzero share that rounds to 0.0; ">99.9%" for a share short of all cards that rounds to 100.0; a dash for a format with no legal cards.
- **States.** Both routes: loading (the format routes always say the counts may take a moment to prepare, since the client cannot tell whether a build is running), results, the three catalog states through `CatalogProblem`, and the rest below. The format page adds empty, format not found, and invalid filter (a `400` shows a message with a link that clears the filter), each with its own copy rather than `CatalogProblem`'s card-search copy; rules support unavailable (a fixed message per reason: rebuild the image for `manifest_version_mismatch`; check `Catalog:SeedDirectory` for `manifest_missing` and `manifest_malformed`; try again later for `snapshot_failed`, with a retry button), and an unexpected error with retry. The rules support queries turn off refetch on window focus and on reconnect, so nothing re-requests until the user retries.
- **Accessibility.** Landmarks, heading order, keyboard operation, visible focus, labelled controls, announced status ("Accessible Responsive Baseline"). Long production ids wrap (`overflow-wrap: anywhere`).

### Decision 9: Composition With Entry 5a On The Detail Page

5a comes after this change (4a's Decision 13), so it builds on what this change ships:

| Part of the page | Owner |
| --- | --- |
| Tier badge, tier, assessment, outcome, parser version, catalog blocker, tier reasons, face reasons, blockers, excerpts | This change, in the badge and the "Rules Support" region |
| Highlights inside the Oracle text block, the span-to-node-to-capability-to-rule map, rule numbers and top-level headings for spans | 5a |
| The Oracle text block itself and the page layout | The existing catalog detail view |

5a shows no second tier, outcome, or parser version; it may link a highlighted span to the matching reason item by its stable id; it reads the manifest through `ICatalogSupportManifest` and the per-card decision through `CapabilityBundle.Decide`; and its route sits beside this one under `/cards/{id}/`.

### Decision 10: What The Mechanic Glossary Reuses

`add-mechanic-glossary` comes next and can reuse:

- the read model's internal interface, `IRulesSupportReads` (in `Internal/RulesSupport/`, since every type in `Contracts/` must be public), which exposes the snapshot's per-card keywords, legal formats, decisions, and effective tiers, awaiting the same shared build;
- the label table and the embedded taxonomy reader, both in `Catalog`.

This change computes no per-capability or per-keyword counts (orchestrator decision); the glossary derives what it needs from the per-card data and publishes it through its own contract.

The glossary decides whether to expose capability definitions or rule text; this change does neither.

### Decision 11: Tests

- **Library (slice A):**
  - the parsed row's face reasons equal the committed manifest's file text for a sample covering every reason code present, a two-faced card (whose `unsupported_layout` sits on both faces), a spanless card-level reason, and reasons with and without capability, detail, and span; a malformed reason makes the manifest `manifest_malformed`;
  - `PublicSurface.txt`; `SupportManifestTests` and the walks pass unchanged.
- **Server unit (`tests/Grimoire.Server.IntegrationTests/Catalog/RulesSupport/**`, which sees `Catalog` internals; `tests/Grimoire.Server.Tests` has no `InternalsVisibleTo`):**
  - availability mapping for each of 4a's loader states;
  - the committed manifest loads as `available`, and every capability it names is in the embedded taxonomy;
  - label totality over the three published sets, and the characteristic-prefix labels;
  - the wire token constants equal the committed manifest header's tier and outcome keys;
  - the excerpt's stored-faces rule: for every span reason in the committed manifest, the span falls inside the text `Catalog`'s rule picks for that face from the seed card;
  - per-card status for each decision of Decision 2, with cards built through `SupportManifestRows.FromCompilation` and reasons attached with `with`, including a verified card, a covered card with `verified_pin_mismatch`, and a covered card with a catalog blocker; `not_assessed_reason` from the stored Commander legality when the facts' legalities are withheld; blockers of Decision 4, deduplicated across faces, in their two groups, including a `keyword:` key for an unknown keyword, one `capability:` key per capability a table keyword names, `reason:not_lowerable` only for a bare not-lowerable reason, a `characteristic:` key for a bare token such as `card_shape`, and a `reason:` key from the decision's unsupported reason when no other key applies;
  - snapshot aggregation over fixture cards: a multi-face card counted once, `restricted` legal, `banned` and an omitted format not legal, a card legal nowhere not read, verified counted as covered and as verified, a catalog-blocked card not covered, ranking ties within each group, list order, and each list entry's first three blockers in key order;
  - the new diagnostic sub-block in `DiagnosticEventRegistryTests` (both catalog sub-block tests gain the 1510–1519 bounds), and the `RulesSupport` area in `ArchitectureBoundaryTests`' `Catalog` internal areas;
  - snapshot lifecycle: the web host starts one background build after the manifest loads without delaying readiness, and other roles start none; concurrent requests share the one build in flight; a waiter that observed a newer import than the finished build's waits for the next build; the snapshot and any remembered failure are keyed by the import identifier the build's transaction read; a cancelled request leaves the build running; a failed build is remembered, answers without a new build until its backoff expires, backs off further on a second failure, and resets on a new identifier; a `42501` failure answers catalog-unavailable and a different failure `snapshot_failed`;
  - the start setting: off in the integration host, and with it on, a host stopped during a build cancels the build without a 1511 event or a remembered failure;
  - parameter binding: `blocker` length cap, each known kind including `keyword`, unknown kind, empty code, with and without `status`.
- **Agreement:** for fixture cards that are verified, covered, covered with a catalog blocker, not supported, stale, and not assessed, the card support route reports covered or verified exactly when `ICardCapabilitySupport` grants the card in a bundle built from the same facts.
- **Integration (`tests/Grimoire.Server.IntegrationTests`):**
  - the `Catalog` facts mapping held equal to `DeckCatalogCardFactsMapping` and `PlaytestAdapter.MapFacts` from the test side, beside `PlaytestFactsMappingTests`;
  - a card whose legalities `ICatalogDeckCards` withholds gets the same badge from the route as its grant in a playtest bundle built through `PlaytestAdapter`'s facts, and, with no manifest row and a stored Commander legality of `legal`, `not_in_seed` through the new `CatalogDeckCards` entry point;
  - the route tests build their hosts on `Catalog/CatalogTransportTestHost.cs`, which gains a hook for the rules support services;
  - for each operation, identical representations on both transports, with the display date following the saved locale;
  - `403` with `required_scopes` without `catalog:read`; `401` for a session cookie on a bearer route and a bearer token on a browser route;
  - `503` catalog-unavailable for `absent`, `incompatible`, and `not_ready`, and for a `42501` during a snapshot build; `503` for each manifest reason through a misconfigured seed directory, in a test host that sets `ReadsSeedSupportManifest` so the real `Catalog` loader replaces the default `TestSupportManifests.WalkFixture()`, with `Catalog:SeedDirectory` pointing at a scratch directory; `503` with `snapshot_failed` after an injected non-permission build failure, as `errors.reason` on the bearer transport and the Problem Details `reason` member on the browser transport;
  - `400` for malformed identifier, status, and blocker; `404` for unknown format and card;
  - literal routes beat the fallback; statement capture shows only reads.
- **Contract:** both OpenAPI documents and the generated schema regenerate byte-identically; the public document lists the four bearer operations under `catalog:read` and no browser operation; `tests/Grimoire.Server.IntegrationTests/OpenApi/PublicOpenApiDocumentTests.cs`' exact path list and catalog operation table gain the four operations, so the public surface matches "Bounded Public REST Surface"; the application document's rules support `503` schema names the reason enum component and keeps the catalog and reason members optional, so the identity-unavailable `503` still conforms; the public document's `PublicApiError` has an optional string `reason`.
- **Stack script (`scripts/stack/stack.mjs`):** the inline anonymous browser catalog check and tokenless public catalog check in `verify()` gain the four new routes of each transport. Their route lists move into exported constants, as `COLLECTION_PUBLIC_PROBES` is, and `scripts/stack/stack.test.mjs` checks every listed route against the OpenAPI documents and the four new ones by name; it also asserts the `.dockerignore` taxonomy line.
- **Frontend unit (Vitest):** adapter outcomes and the `rules-support-unavailable` and `catalog-format-not-found` problem kinds in `problem.test.ts`; percentage edges; the badge's three texts and its focus move; the region's states, placement on a release-pending card, and reason ids; the overview and format views' states, the two blocker lists, links, canonical URL state, a status link dropping `blocker`, a filter change dropping `page`, and no refetch after `snapshot_failed` until retry; the navigation link, with `src/frontend/src/app/admin.test.ts`'s Primary Navigation list updated.
- **End to end (Playwright, release mode):** cards with each tier, on the `available` server, which reads the committed seed manifest (only the two playtest servers read the `e2e-seed` fixture manifest). No new fixture is needed: `tests/Fixtures/catalog/catalog.v1.data.sql` already serves current `covered` cards (Llanowar Elves, Lightning Strike, Wastes) and current `verified` ones (Lightning Bolt, Sol Ring, Counterspell); `tests/Fixtures/decks/deck-catalog.supplement.sql` adds `verified` Command Tower, Arcane Signet, and the basics, `not_supported` commanders such as Atraxa, Praetors' Voice (capability blockers `cap.deathtouch` and `cap.lifelink`), and synthetic cards with no seed row (`not_assessed`: Newmoon Herald, legal nowhere, gives `not_commander_legal` on its detail page; Commander-legal synthetic cards such as Dawnward Pilgrim and the Paged Cards give `not_in_seed`; in format lists, Black Lotus and Emrakul are the `not_commander_legal` entries). All their real cards assess `current` against the committed manifest. A new supplement would also load on the playtest servers, whose fixture manifest must cover every card they serve (4a's Decision 18), so the plan adds none and leaves `src/frontend/e2e/support/stack.ts` unchanged. `stale` has no e2e card; the integration tests cover it. Journeys: open each detail, including a `not_in_seed` card, and read the badge and region; open Rules Support from the navigation, open a format, filter by status and blocker, open a card, refresh, go back. The accessibility matrix adds the overview, the format page, and the detail region at 390 and 1440 pixels in light and dark schemes, plus the rules-support-unavailable and catalog-unavailable states through route interception.

### Decision 12: Slices And Review Gates

One contributor writes at a time, on `change/report-engine-coverage/a` in its own worktree, inside the claimed `write-set.json` (`docs/development/parallel-changes.md`), and commits there, merging `main` in often; the orchestrator merges the branch into `main` and archives. Slice E may start once slice D's contract is committed. Because this change grants no support, the owner may run it beside 4b with disjoint ownership (4a's Decision 13); the orchestrator then owns the shared ledgers and commits.

| Slice | Content | Gate |
| --- | --- | --- |
| A | Face reasons on the parsed manifest row | implementation review |
| B | Availability mapping, taxonomy embedding, labels, per-card read, facts mapping | implementation review |
| C | Snapshot builder, lifecycle, failure backoff, diagnostic events, budgets measured | implementation review |
| D | Routes on both transports, problem types, OpenAPI documents, generated schema, stack checks, integration and contract tests | implementation review |
| E | Vue region, badge, navigation, overview, format page, unit and end-to-end tests | implementation review |
| F | Documentation, evidence, `pnpm validate` | implementation and evidence review |

Each slice is independently valid; the app shows nothing new until slice D.

### Decision 13: Diagnostics And Documentation

**Events**, in a new catalog sub-block 1510–1519, after 4a's support sub-block 1500–1509, declared in a new `DiagnosticEvents.CatalogRulesSupport.cs` with its sub-block bounds in `DiagnosticEvents.Operations.cs`:

| Id | Name | Level | Fields |
| --- | --- | --- | --- |
| 1510 | `CatalogRulesSupportSnapshotBuilt` | Information | import id, card count, elapsed time |
| 1511 | `CatalogRulesSupportSnapshotFailed` | Error | import id, failure count, backoff in seconds, outcome token, `errorType` token, elapsed time |

No card data, card identifier, filter, or Oracle text. 4a's loader owns the manifest events 1500 and 1501, and 4a's `delivery-and-operability` delta adds them to "Structured Redacted Local Diagnostics". This change archives after 4a, so its delta copies 4a's delta text of that requirement word for word and appends only two sentences, for the 1510–1519 snapshot sub-block, to the catalog bullet, and one scenario at the end. Re-diffed against the synced main spec on 2026-12-02: the delta equals it plus only those sentences and that scenario.

**Documents:**

- `README.md`: the Rules Support page and badge in the feature list, and the four bearer operations in the API list.
- `docs/architecture.md`: the Catalog paragraph (the support read model, routes, snapshot, and the `Catalog:RulesSupport:BuildAtStartup` setting), and the image paragraph (the embedded taxonomy).
- `docs/development/development.md`: regenerating the manifest changes what the app shows; how to see the page locally; the support-unavailable reasons.
- `docs/operations/operations.md`: what each support-unavailable reason means and its fix, the `Catalog:RulesSupport:BuildAtStartup` setting (on by default; off means the first format request builds the snapshot), and the two events in the catalog event table, replacing the note that 1510–1519 is reserved and unused.
- `scripts/rules-coverage/README.md`: a taxonomy edit reaches the app on the next image build.

## Risks / Trade-offs

- **A confident wrong reading.** A covered card can still have been misread by the parser (roadmap area 10). The region shows the outcome and parser version; 5a will show what was read.
- **Not-assessed share outside Commander.** About 700 cards in each of three formats; shown as its own count.
- **Stored legalities in format counts (deliberate).** Format membership uses stored legalities, including for release-pending cards whose detail page withholds legality. The counts describe the catalog's cards by format, as the coverage report does; withholding would drop preview cards from every format and make the counts depend on the date.
- **Stale after a refresh.** Under 4a's staleness rule only a change to a card's face count, text, tree, outcome, or records makes it stale; legality changes and withheld legalities do not. A live refresh that rewords cards (errata, new previews) makes those cards `stale` until a seed refresh regenerates the manifest, which matches what playtests grant. Task 7.3 records the stale counts of a refreshed catalog.
- **Recorded reasons can lag a refresh.** A card stays `current` when a refresh changes only facts outside the staleness digests (keywords, type line, power and toughness, mana cost), so its `keyword_facts_mismatch` or `characteristic_not_modeled` reasons may describe the seed's facts. Its badge and grant stay right, because `Decide` compiles live, and a seed refresh regenerates the reasons.
- **Snapshot wait.** The first format request after an import waits for the build, about the budget's 15 seconds at worst. The detail page never waits.
- **A repeatedly failing build.** Backoff bounds the cost to one build per backoff window per import; the page shows an error with retry, and the event names the failure count.
- **A third facts mapping.** Held equal by the existing tests; consolidation is deferred.

## Assumptions

- **A1.** 4a archives before this change is applied, with the surface its design Decision 9 lists, its `Catalog`-owned loader behind `ICatalogSupportManifest` (Decision 11), its `modern-dotnet-platform` deltas letting `Catalog` reference the library, its events 1500 and 1501, and its staleness rule on face count, text, tree, outcome, and records digests.
- **A2.** The seed manifest is `rules-support-manifest-v2` with face reasons in every row, as 4a's delta describes.
- **A3.** Oracle card facts in the database change only through a completed catalog import. Slice C verifies this against the catalog writers.
- **A4.** The thirteen formats of the legality list are the formats to report; restricted counts as legal.
- **A5.** English labels suffice; the app localizes dates and numbers, not prose.
- **A6.** Visible to every signed-in user, with no product-tier or administrator gate (owner decision).

## Migration Plan

None. No data, schema, or stored state changes. Rolling back is reverting the commits.

## Later Changes

- `add-mechanic-glossary` (next), under Decision 10.
- `show-card-rules-overlay` (5a), under Decision 9.
- Tier badges and a tier filter in catalog search results.
- A manifest that covers cards that are not Commander-legal.
- One shared mapping from catalog facts to the library's card facts.

## Plan Review Evidence

**Round 1 (independent plan review, 2026-12-01).** Five material and eight minor findings; all fixed in this revision:

- M1, `Catalog` may not reference the library under "Decks Feature Owns Deck Persistence": 4a now carries that delta; assumption A1 and the proposal name the dependency.
- M2, a failing build looped forever behind "preparing": requests now await the shared build, failures are remembered with backoff, and the `building` reason, `Retry-After`, polling, and the preparing state are gone (Decision 5).
- M3, covered ignored the snapshot's catalog blockers: the read model uses the bundle's per-card decision, `CapabilityBundle.Decide`, which 4a now publishes with its tests (Decision 2).
- M4, which facts feed the decision: both paths named, the legality-invariance library test and the withheld-legality integration test added (Decisions 2 and 11).
- M5, the shared catalog fixture: e2e cards go in an e2e-only supplement, in the write set (Decision 11).
- Minor: catalog size and the legal-somewhere scope with restated budgets (m2); the staleness risk (m3); event ids and the operations table (m4); region placement on release-pending cards (m5); `blocker` cap and its default status (m6); separate capability ranking (m7); display dates and stack route checks (m8).

**Alignment with the revised 4a draft (2026-12-01).** 4a now owns the `Catalog` loader with `Manifest` and `Availability`, warms it at startup, takes events 1500–1509, carries the `modern-dotnet-platform` deltas, and judges staleness without the input digest. This change dropped its loader move and its "Pure Game Rules Library" delta, moved its events to 1510–1519, and adopted 4a's availability names unchanged. A later 4a revision publishes `CapabilityBundle.Decide` with its library tests, lets `Catalog` use the facts record, `Decide`, and the reason sets, and loads the manifest at web host startup; this change's slice A shrank to face reasons, and the widening delta and the `Decide` refactor left the plan.

**Round 2 (independent plan review, 2026-12-01).** Every round 1 material finding verified fixed. One new material and eleven minor findings; all fixed:

- N1, keyword reasons collapsed into `reason:not_lowerable`: a `keyword` blocker kind in the other group, one `capability:` key per capability a table keyword names (Decision 4, wire `kind`, `blocker` parameter).
- m1 stored Commander legality read for `not_assessed_reason` (Decision 2); m2 `reason:` key from the decision's unsupported reason; m3 diagnostics delta built on 4a's and "card identifier"; m4 one build in flight, keyed by the import its transaction read, waiters accept a snapshot at least as new; m5 build exempt from request cancellation in "Catalog Read Feature"; m6 capability and keyword counts internal only; m7 background build at web startup and the rejected options restated; m8 stored legalities in format counts recorded as deliberate; m9 provenance from the manifest header; m10 task 1.2 corrects slice A's path; m11 public-api punctuation.

**Round 3 (independent plan review, 2026-12-01).** No material findings. Eight minor fixes applied: the TL;DR's snapshot start; the label note limited to codes the assessment or tier already conveys; the diagnostics delta's relation to 4a's (not yet present); per-capability and per-keyword counts dropped, keeping only per-card data for `IRulesSupportReads`; card list order and blocker selection in the deltas; a transport-level `snapshot_failed` test; a build that fails before reading its identifier keyed to the starter's observed identifier; the wire note moved below the list.

**Final cross-change review (2026-12-01).** The diagnostics delta now copies 4a's delta text word for word, including its per-process event sentence; the estimate is recorded; the loader has three members; the seed-directory tests replace the default walk-fixture manifest; slice A's write set is 4a's model file, `src/backend/Grimoire.GameRules/Compilation/SupportManifest.cs`, which holds the parsed row and face types.

**Alignment with 4a's diagnostics and read surface (2026-12-01).** The `delivery-and-operability` delta now restates 4a's "Structured Redacted Local Diagnostics" text with only the 1510–1519 sub-block and its scenario added; the loader wording follows 4a's startup load with no first-use path; Decision 1 maps every library member this change uses onto 4a's `Catalog` read surface.

**Closing verification (2026-12-01).** No material findings. Plan review is closed; no further material feedback remains, and the plan awaits the Repository Owner's approval (task 1.5).

**Reconciliation with 4a as built (tasks 1.1 and 1.2, 2026-12-02).** `main` at `18256044` (4a archived at `3e66cc33`, `add-collection-import` archived after it) merged into the change branch. `openspec validate report-engine-coverage --strict` and `pnpm run check:openspec` pass. The four MODIFIED requirements differ from the synced main specs only by their intended additions; every main-spec requirement the deltas cite exists. Two discovery lanes read the library, the `Catalog` wiring, and the e2e stack against this plan. Confirmed unchanged: the loader contract, its availability tokens and events, the startup load before serving, the `Decide` and `CardSupportDecision` surface, the three published reason sets (exactly the label table's 28 codes), the `Catalog` read surface, the thirteen formats, the search cap and page size, and the free 1510–1519 sub-block. Corrected without a behavior change:

- Face reasons are discarded by the parser today, so slice A parses them into a new `SupportManifestFaceReason` (Decision 2, the mtg-rules-capabilities delta, tasks 2.1 and 2.2).
- Spanless reasons sit where the manifest records them, `unsupported_layout` on every face, not on face 0 (Decision 3, the delta).
- A `current` card's recorded reasons can lag a refresh that changes facts outside the staleness digests; the grant stays live (Decision 2, Risks).
- Keyword reasons carry one capability each and never a capability with a `keyword:` detail; characteristic details include `card_shape` and bare tokens; `characteristic:card_shape`, not `supertype:Legendary` (8 cards since `cap.legend-rule`), is the broad key; `capability_not_authored` is never a fallback key (Decision 4, the catalog-management scenario now uses `keyword:devoid`).
- `Catalog` owns the assessment, tier, and outcome tokens, which the library keeps internal or as an enum (Decision 2).
- `manifest_missing` covers any read failure (Decision 1); `DeckCatalogCardFacts.Legalities` and `DeckLegalityRelease.IsWithheld` replace a nonexistent `DeckCatalogCards.Legalities`; the snapshot needs its own any-format query (Context, Decision 2, task 4.2).
- The snapshot starts from `CatalogSupportManifestWarmup` under its existing registration (Decision 5, task 4.4).
- The bearer `errors.reason` needs an optional reason on `PublicApiFailures`; browser problem members, validation problems, and page binding follow the existing catalog transport (Decision 6, task 5.2).
- Internal-type tests live in the integration test project; the facts mapping is held equal from the test side; the registry and boundary tests gain the new sub-block and area; the stack route lists become exported constants (Decision 11, tasks 3.2, 3.6, 4.5, 5.3).
- No e2e supplement: the `available` server already serves current covered, verified, not-supported, and not-assessed cards against the committed manifest, and a supplement would also load on the playtest servers, whose `e2e-seed` fixture manifest must cover every card they serve (Decision 11, task 6.5, the proposal).
- The adapter counts against the initial bundle budget (Decision 8, task 6.6); manifest figures updated to v2 (Context).

**Stop under task 1.2 (2026-12-02).** Provenance `seed_data_as_of` reads the seed's `default_cards_seed_manifest.json` at web time, which 4a's synced catalog-management "Seed Bootstrap And Symbology Refresh" forbids on the browser playtest servers ("reads no other seed file in web mode"), whose fixture seed directory has no such file; the support manifest header carries no date. Sent to the orchestrator for the owner's choice: drop `seed_data_as_of` and its display (recommended), or amend 4a's seed requirement.

**Owner decision under task 1.2 (2026-12-02).** The Repository Owner chose "Drop the seed date" (option A), answering the orchestrator's question directly, as relayed by the orchestrator: `seed_data_as_of` and `seed_data_as_of_display` leave the provenance wire shape, the UI's provenance line, and the public-api delta (Decision 6, Decision 8); provenance keeps `parser_version`, `grammar_digest`, and the catalog data date. The orchestrator confirmed the other reconciliation corrections, and that with this decision recorded and the review clean, the owner's approval for task 1.5 stands.

Decisions 9 and 10 hold against 4a as built and against `add-mechanic-glossary`'s design, which reads `IRulesSupportReads` for per-card keywords, legal formats, decisions, and effective tiers, and the embedded taxonomy, all unchanged here; 5a has no change directory yet.

**Round 4 (independent plan review against 4a as built, 2026-12-02).** Two lanes, backend and library, and contracts, frontend, and e2e, read the reconciled plan against the code and main specs. Nine material and twenty-five minor findings; all fixed in this revision:

- Backend M1, the public path list lives in `PublicOpenApiDocumentTests`, not `PublicApiSurfaceTests` (Decision 11, task 5.4, write set).
- Backend M2, the per-card read cannot read the stored legality in the query's own transaction from outside `CatalogDeckCards`: a new internal entry point there returns it (Decision 2, task 3.5, write set).
- Backend M3, `check:naming` bans the Legacy format name outside listed files: new files join `formatNames.paths`, and backend code reads formats from `LegalityProductRule` (tasks preamble, write set).
- Backend M4 and frontend M1, the frontend classifies the new `503` as unexpected without new `problem.ts` kinds (Decision 7, task 6.1, write set).
- Backend M5, the startup build's readiness and identifier reads move into the background task, `StopAsync` cancels it without a failure, and `Catalog:RulesSupport:BuildAtStartup` lets the integration host opt out (Decision 5, task 4.4, the catalog-management delta, write set).
- Frontend M2, neither OpenAPI document described `reason`: one browser `503` schema with a reason enum, and an optional `reason` on `PublicApiError` (Decisions 6 and 7, task 5.2).
- Frontend M3, the collection detail suites and the admin navigation assertion would fail (Decision 8, task 6.4, write set).
- Frontend M4, a status link could lead to a `400`: canonical URL state, status links drop `blocker`, filter changes drop `page` (Decision 8, the vue delta and a scenario).
- Minor: 1511 carries `errorType` and backoff seconds; the import order is `LatestSuccessful`'s; excerpts index the stored face text by the library's stored-faces rule; `IRulesSupportReads` is internal; well-formed face reasons defined and `Reasons` defaults to empty; face reason memory measured; unknown capability ids show the raw id; the taxonomy's `present` is not read; the fallback-key note corrected; format routes date from the snapshot's import; ordinal name order; "catalog blocker" wording in the delta; the badge focuses the region without a route change; no refetch on focus or reconnect; region placement after the detail grid; a pagination component with a focus rule; the loading copy; blocker parsing, empty and repeated parameters; blocker `cards` only in format results; `faces` empty unless current; scenarios for one format, readiness before parameters, a status change under a blocker, and an unknown format; e2e `not_in_seed` and list `not_commander_legal` cards and catalog-unavailable matrix states; per-route states with their own copy.

**Round 5 (rereview, 2026-12-02).** Every round 4 and reconciliation fix verified against the code, the committed manifest (all 69,329 face reasons well formed under the new rule), and the main specs. One material and twelve minor findings; all fixed:

- M1, the catalog-management snapshot rule now starts the startup build only when configuration allows it and the catalog is `available`.
- Minor: the tasks preamble matches the widened write set; the excerpt stored-faces test is in Decision 11 and task 3.6; 1511 carries the error type token in the delivery delta, which appends two sentences; the start setting is documented and its options class placed; the any-format query and the mapping test are placed inside the write set; route tests extend `CatalogTransportTestHost` (added to the widening); task 5.4's stale enumeration removed; contract assertions for the reason schemas, with the identity-unavailable `503` still conforming; a database test of `not_in_seed` for a withheld card; the modern-dotnet-platform delta names each transport's reason member; ordinal name order and an empty `status` with `blocker` in the deltas; the proposal's Impact names `problem.ts`, the updated suites, and `terms.json`.

**Closing verification (round 6, 2026-12-02).** No material findings: every round 5 fix verified across the design, tasks, proposal, and the six deltas, the two MODIFIED deltas re-diffed against main as additions only, and ten code claims spot-checked. Four minor fixes applied: the snapshot rule requires an available manifest; the tasks preamble names the `@/api` barrel, the catalog fixtures, and the collection feature's product-event test; task 1.5 includes re-claiming the widened write set; task 5.4 reads as a plain list. Plan review is closed with no further material feedback.

**Plan owners' confirmation (task 1.4, 2026-12-02).** The orchestrator owns the plans of 5a (`show-card-rules-overlay`, no change directory yet) and `add-mechanic-glossary`, and confirmed that Decisions 9 and 10 hold; this change's review found no reason they would not: the glossary's design reads `IRulesSupportReads` (per-card keywords, legal formats, decisions, effective tiers) and the embedded taxonomy, all unchanged, and 5a's composition is untouched by the reconciliation.

**Repository Owner approval (task 1.5).** On 2026-12-02 the Repository Owner said "Approve report-engine-coverage, start building it". With the task 1.2 decision above recorded and plan review clean, the orchestrator confirmed that this approval stands for the reconciled plan.

## Implementation Evidence

### Slice A: Face Reasons (Tasks 2.1 To 2.4)

- **Built.**
  - `SupportManifestFaceReason` is a new public record holding the code, the capability or null, the detail or null, and the UTF-16 start and end or null.
  - `SupportManifestFace.Reasons` exposes the reasons in file order.
  - A reason that is not well formed makes the manifest malformed. That covers a missing or empty code, a non-text text field, an offset that is not an integer in `0..int.MaxValue`, a span with one end, and a start after its end.
  - `FromRows` applies the same check.
  - `SupportManifestRows.FromCompilation` and every tier, outcome, digest, version, and grant are unchanged.
  - `SupportManifestFace` has a value `Equals` over its reasons. Its hash uses only the index and reason count, because the library's purity rules ban string hashing.
- **Tests.**
  - `SupportManifestFaceReasonTests` compares every face of the committed manifest with its file text: 69,329 reasons, every code present within `CompilationReasons.All`, and all four shapes of capability, detail, and span.
  - It also checks a two-faced card's spanless `unsupported_layout` on each face, 12 malformed reasons, a reason with every field, and reasons attached with `with` through `FromRows`.
  - `PublicSurface.txt` adds only the record and `SupportManifestFace.Reasons`.
  - The full library project passed: 1,641 total, 1,636 passed, 5 skipped. That includes `SupportManifestTests` and the determinism walks.
- **Review.** An independent implementation review found no material issue.
  - It accepted two nits on purpose: a null capability or detail is allowed, as with the tier-reason detail, and the 69,329 count stays pinned.
  - It deferred one nit, the parsed manifest's memory growth, to task 4.7's measurement.
  - It applied the rest: more malformed cases, plus doc comments on the offset bounds and on the code membership check, which the parser does not make.
  - The library's purity test caught the first hash, which used `System.HashCode`; the fix replaced it.
  - A rereview of the fixes found no material issue.

### Slice B: Labels And Per-Card Read (Tasks 3.1 To 3.8)

- **Built** under `Catalog/Internal/RulesSupport/`:
  - **Availability reasons.** The loader's three manifest reasons, written with the loader's tokens, plus `snapshot_failed`.
  - **Wire tokens** for tier, outcome, and assessment.
  - **Facts mapping.** `RulesSupportFacts`, the third copy of the facts mapping. `PlaytestFactsMappingTests` holds it equal to the `Decks` and `Playtesting` mappings.
  - **Taxonomy.** The embedded taxonomy reader, `CapabilityTaxonomy`.
  - **Labels.** The label table holds 28 codes and 6 characteristic prefixes, plus the keyword, production, and characteristic forms.
  - **Blockers.** `RulesSupportBlockers` derives the keys of Decision 4, deduplicated per card in ordinal key order. That order already puts `capability:` first.
  - **Per-card read.** `CardRulesSupport` and `CardRulesSupportReader` read one card. The reader checks the manifest's availability, then calls `CatalogDeckCards.GetRulesSupportCardAsync`. That new entry point returns the deck facts, the stored Commander legality, and the catalog data time, all from one read-only `REPEATABLE READ` transaction, and `GetAsync` is unchanged. The reader then calls `CapabilityBundle.Decide`.
- **Packaging and layout.**
  - The taxonomy is embedded through a relative `Include` with the fixed `LogicalName` `Grimoire.Server.capability-taxonomy.json`.
  - The Dockerfile copies the file into the publish stage, and `.dockerignore` re-includes it. `stack.test.mjs` asserts both lines.
  - `RulesSupport` joins `ArchitectureBoundaryTests`' Catalog areas.
- **A design table row that cannot occur.** The row "covered card with a catalog blocker" never happens: a blocked card compiles Failed, so a covered row of it is never current (4a's `TheCatalogBlockerComesFirstWhateverTheManifestSays`). The tests cover the two reachable cases instead: a current `not_supported` card with its blocker shown, and a stale covered card that shows no blocker.
- **Tests** in `tests/Grimoire.Server.IntegrationTests/Catalog/RulesSupport/`:
  - **Reference data:** availability mapping; the committed manifest is current for the library; every one of its capabilities is in the embedded taxonomy, which equals the committed file; label totality and the prefix labels; wire tokens equal to the header's keys.
  - **Excerpt rule:** every span reason in the committed manifest falls inside the stored text Catalog's rule picks. The text comes from the seed card mapped through the server's facts path.
  - **Per-card status:** each decision; blocker keys for every kind, deduplicated across faces; `not_assessed_reason` from the stored legality when the facts' legalities are withheld.
  - **Against PostgreSQL:** the entry point; `not_in_seed`; the reader's grant agreement with a playtest bundle built through `PlaytestAdapter.MapFacts`, including a withheld card.
- **Budget (task 3.7).** The limit is 100 ms at p95. The explicit `CardRulesSupportBudgetTests` ran in Release on an Apple M4 Pro with 14 cores, at a load average of about 7 from other sessions.
  - **Decision and support** for every one of the committed seed's 39,412 Oracle cards, through the server's facts path: p50 0.055 ms, p95 0.122 ms, p99 0.234 ms, max 1.157 ms.
  - **One-card catalog transaction** on the deck catalog fixture, 545 reads: p50 2.026 ms, p95 3.159 ms, p99 5.896 ms.
  - The transaction is a key lookup plus a per-card scan of that card's own prints. Task 4.7 measures it again over the full catalog in `grimoire-validate`.
- **Review.** An independent implementation review found no material issue.
  - Applied:
    - the grant-agreement test now covers a withheld card and maps facts through `PlaytestAdapter`;
    - the `not_in_seed` test now explains its coverage;
    - the excerpt test now reads through the server's facts path;
    - a test pins one key per capability and dedup across faces;
    - the blocker order is now plain ordinal.
  - Left: a second payload parse for one card's Commander legality, and loader coverage, which 4a's loader tests own.
  - `GameRulesReferenceBoundaryTests.SignatureRuleReportsExactlyTheProbeViolations` fails only in a Debug build, because of how the async probe compiles. It passes in Release, which validate runs, and the failure predates this change.

### Slice C: Format Snapshot (Tasks 4.1 To 4.8)

- **Assumption A3 holds (task 4.1).** `CatalogImportService` is the only app code that writes `catalog_oracle_cards`. Its oracle upsert and its stale-row delete run in the same transaction as `CatalogImportAudits.CompleteAsync`, and that transaction commits them together. Only test and performance fixtures write the table otherwise. Decision 5 stands unchanged.
- **Budgets (task 4.7).** Measured with the explicit `RulesSupportSnapshotBudgetTests`, in Release, against `grimoire-validate` after `pnpm catalog:bootstrap --profile validate` imported the committed seed (39,412 Oracle cards, 120,184 prints). The machine was an Apple M4 Pro with 14 cores and 48 GB, at a load average of 5 to 9 from other sessions. Every budget holds.

  | Measure | Budget | Result |
  | --- | --- | --- |
  | Snapshot build, 7 builds after a warm-up | 15 s at p95 | p50 5.36 s, p95 5.74 s; the facts stream and decisions are 5.30 s of it |
  | Snapshot memory, 33,383 legal cards | 128 MB | 27.6 MB per snapshot (three held at once, workstation GC) |
  | Aggregate read: the overview's 13 counts, or one format's counts and both blocker groups; 2,800 reads | 50 ms at p95 | p95 under 0.001 ms, max 0.13 ms |
  | List read: each format, status, and top-three blocker filter or none, at the first, middle, and last page of 50; 3,900 reads | 50 ms at p95 | p95 0.62 ms, p99 1.42 ms, max 3.5 ms |
  | One-card read: every 20th legal card through `GetRulesSupportCardAsync`, the decision, and the support; 1,670 reads | 100 ms at p95 | p50 1.93 ms, p95 2.82 ms, max 6.4 ms |
  | Parsed manifest, with and without slice A's face reasons | recorded only | 32.8 MB without, 41.4 MB with its 69,329 reasons: 8.7 MB growth |

  - The reads time the snapshot work only, not JSON serialization, which slice D adds.
  - The Commander row matches the manifest header: 32,643 legal cards, 1,180 covered (1,147 covered plus 33 verified), 33 verified, and 31,463 not supported.
- **Built** under `Catalog/Internal/RulesSupport/`:
  - **Facts stream (task 4.2).** `CatalogRulesSupportCards` uses one read-only `REPEATABLE READ` transaction. It reads the latest completed import first, then the ids of every MTG Oracle card that is `legal` or `restricted` in at least one of the 13 formats. It then reads those cards in batches of 500 through `CatalogDeckCards.Facts(row, legalitiesWithheld: false)`. The seam `IRulesSupportCardSource` also holds the readiness check and the latest-import read, so the lifecycle tests need no database.
  - **Snapshot (task 4.3).** `RulesSupportSnapshotBuilder` produces, for each card, its keywords, legal formats, decision, tier, assessment, and blocker keys. For each format it counts the cards, with verified as a subset of covered. It ranks blockers once, by card count and then by key, and splits them into capability blockers and other blockers. Each status gets a list ordered by invariant-lowercased name and then Oracle id, and each entry carries its first three blockers. Slice D and the glossary read it through `IRulesSupportReads`.
  - **Lifecycle (task 4.4).** `RulesSupportSnapshots` implements Decision 5.
    - **Start.** The web-only warm-up starts a background build after the manifest loads, unless `Catalog:RulesSupport:BuildAtStartup` is false, which `GrimoireWebApplicationFactory` sets.
    - **Stop.** Stopping cancels and awaits every build in flight, whether the startup build or one a request started.
    - **Serving.** There is one build in flight, on the host's stopping token. Waiters accept only a snapshot at least as new as the import they observed. A waiter that joined a build which failed on an older import starts or joins the next build.
    - **Failures.** A failure is remembered against the import its transaction read, with a backoff of 30 seconds doubling up to 15 minutes. A `42501` answers catalog-unavailable and invalidates readiness; any other failure answers `snapshot_failed`.
  - **Events (task 4.5).** 1510 records a built snapshot and 1511 a failed one. Both carry only tokens, numbers, and the import id. The 1510–1519 bounds are in `DiagnosticEvents.Operations.cs` and in both catalog sub-block tests.
- **Tests (task 4.6)** in `tests/Grimoire.Server.IntegrationTests/Catalog/RulesSupport/`:
  - **Builder:** nine aggregation tests for every Decision 11 item.
  - **Lifecycle:** fifteen tests (seventeen cases), using a scripted stream and a manual clock.
  - **Startup:** three tests in a real web host:
    - the setting is off in integration hosts;
    - with it on, the host starts one build and stopping cancels it;
    - with it off, stopping cancels and awaits a build that a request started.
  - **Against PostgreSQL:** the stream reads the decisive import and exactly the cards that are legal somewhere, and the first build runs end to end.
- **Review.** The independent implementation review found two material issues. Both are fixed, and the rereview found none remaining.
  - **M1: shutdown skipped request-started builds.** Shutdown awaited a build only when the startup build had run. A build that a request started could therefore outlive the provider and be recorded as a failure. `StopAsync` now always stops builds, and any failure after cancellation or disposal counts as shutdown. The new host test fails three times out of three without this fix.
  - **Validate after M1: a second stop on a disposed host.** After the M1 fix, the first validate run failed 321 web-host tests with `ObjectDisposedException`. Their hosts run `Program` with `RunAsync`, which stops and disposes the host. `WebApplicationFactory` then stops it a second time. A stop after disposal now does nothing, and a unit test pins that.
  - **M2: a build could hang its waiters.** A throw before the build's `try` would have left waiters hanging. A `finally` now always clears the build and completes it.
  - **Waiter rule:** a waiter that observed a newer import got the failure an older import's build had recorded. It now waits for the next build, and a new test pins this.
  - **Interpretations accepted:**
    - 1511 carries its outcome token in `outcome`;
    - no completed import ranks before every import;
    - a catalog that the build's own read finds absent or incompatible is not a remembered failure.
  - **Documented, not changed:** `IRulesSupportReads` refuses only absent or incompatible catalogs, so callers check readiness first, as the routes do.
  - **Deferred to slice D's route tests:** the observation's `42501` branch, and statement capture showing that the stream only reads.

### Slice D: Routes And Contracts (Tasks 5.1 To 5.5)

- **Built.** `RulesSupportReadService` serves both transports, and `RulesSupportRepresentations` holds the snake_case wire shapes. The eight literal routes live in `CatalogEndpoints`. `CatalogParameterBinder` binds `status`, `blocker`, and the format key, and binds `page` as search does. `PublicApiFailures`' service-unavailable writer gains an optional `errors.reason`, and existing callers are unchanged.
- **Contracts.** Both OpenAPI documents and `schema.ts` were regenerated. The public document lists the four bearer operations under `catalog:read` and no browser operation.
  - The browser 503 is one schema, `CatalogRulesSupportUnavailableProblem`. Its `catalogState`, `catalogReason`, and `reason` members are all optional, and `reason` names the reason enum component.
  - `PublicApiError` gains an optional `reason`.
- **Stack script.** `stack.mjs` moves the anonymous browser catalog checks and the tokenless public catalog checks into exported constants, and adds the eight routes. `stack.test.mjs` checks every listed route against the OpenAPI documents, and the new routes by name.
- **Pipeline and auth boundary.** For review, per AGENTS.md:
  - **Browser routes.** `GET /app-api/catalog/mtg/cards/{id}/rules-support`, `/rules-support/formats`, `/rules-support/formats/{format}`, and `/rules-support/formats/{format}/cards` require the `AuthenticatedUser` session policy.
  - **Bearer routes.** The same four paths under `/api/v1/catalog/mtg` require a bearer token with `catalog:read`.
  - **Order of checks.** Each group refuses the other group's credential with a `401` before readiness. Then come catalog readiness (`503` catalog-unavailable), then the parameters, in this order:
    1. the identifier, `400`;
    2. the format key, `404` `catalog-format-not-found`;
    3. `status` and `blocker`, `400`.

    Then comes manifest availability (`503` with `reason`), then the card (`404`) or the snapshot, which is awaited on the request's token.
  - **Logging and statements.** The routes log nothing beyond request completion, and every statement is a read. All eight routes are literal, so they outrank both fallbacks.
- **Three judgment calls the design left open.** The independent review accepted all three, and the first is now written into Decision 6 and the "Card list" clause of the public-api delta.
  1. The card list's `provenance` sits in `meta`, because `data` is an array.
  2. The card route's catalog-unavailable `503` also carries `catalogReason`, as every other catalog route's does.
  3. The format key is checked before `status` and `blocker`.
- **Tests** in `tests/Grimoire.Server.IntegrationTests/Catalog/RulesSupport/`:
  - **Contract tests** (`RulesSupportRouteContractTests`, with route doubles):
    - both transports serve the same documented representation;
    - `401` and `403` with `required_scopes`;
    - `503` for each catalog state before the parameters, and for each manifest reason after the parameters;
    - `snapshot_failed` on both transports, as `errors.reason` and as the Problem Details `reason`;
    - a `42501` during the build and during the observation;
    - `400` and `404` cases, and literal routes outranking the fallbacks;
    - the ranked blocker groups, the top five, and the format order;
    - every face of a current card, and none for a stale one.
  - **PostgreSQL tests** (`RulesSupportRoutePostgreSqlTests`):
    - agreement with `ICardCapabilitySupport` for verified, covered, not-supported, stale, and not-assessed cards, plus a synthetic catalog-blocked card;
    - the withheld-legality and `not_in_seed` cases;
    - the display date following the saved locale;
    - statement capture showing only reads and an unchanged row digest, which also closes slice C's deferred proof that the facts stream only reads.
  - **Seed-manifest tests** (`RulesSupportSeedManifestRouteTests`): each manifest reason through a misconfigured `Catalog:SeedDirectory`.
  - **Parameter binding** (`RulesSupportParameterBindingTests`).
  - **OpenAPI tests.** `PublicOpenApiDocumentTests`' path list and operation table gain the four operations. `AppOpenApiDocumentTests` covers the reason enum and the problem types.
- **Review.** The independent implementation review found one material gap. The overview and one-format routes' blocker groups and format order were untested: removing the top-five cut, or swapping the groups, still passed. `TheFormatReadsRankBothBlockerGroupsAndListEveryFormatInOrder` closes it, and fails under both mutations. The review also confirmed:
  - the pipeline order and auth boundaries;
  - parameter binding;
  - the wire shapes, problem types, and contracts;
  - that `schema.ts` regenerates byte-identically.

  Nits left as they are:
  - the OpenAPI `status` enum does not list the empty value, which only the description mentions;
  - the card route's own `42501` path has no route test, and Decision 11 does not require one;
  - a blocker-filtered list is materialized per request, which stays within the read budget.

### Slice E: Frontend (Tasks 6.1 To 6.7)

- **Built.**
  - **Adapter.** `api/catalog.ts` gains the card, overview, format, and card-list reads. `api/problem.ts` gains two kinds: `rules-support-unavailable`, whose `reason` is checked against the generated union, and `catalog-format-not-found`. An unknown reason classifies as `unexpected`.
  - **Detail page.** `RulesSupportBadge.vue` sits beside the card name. `RulesSupportRegion.vue` follows the detail grid and comes before Prints, or follows Release Pending on a card with no released gameplay print.
  - **Badge behavior.** Activating the badge focuses the region without a route change. No badge shows while loading or when support is unavailable.
  - **Loading.** On the Oracle route the detail starts the rules support read alongside the card, as Decision 6 asks. On the print route it waits for the print's Oracle id. The badge and region share that one read.
  - **Overview and format pages.** `RulesSupportOverview.vue` and `RulesSupportFormatView.vue` are lazy catalog routes, `rules-support` and `rules-support-format`, with `CardListPagination.vue`. Canonical URL state lives in `urlState.ts`. The "Rules Support" link follows "Catalog" in Primary Navigation.
- **Choices recorded.**
  - **Number format.** Percentages and counts format with `en-US`, as the rest of the client does. The app's two saved locales, `en-US` and `en-GB`, format these numbers identically, so the result is always in the user's locale. A browser locale could disagree with the saved one.
  - **`QueryLink.vue` and `aria-current`.** `QueryLink.vue` marks `aria-current` by the full query. Plain `RouterLink` ignores the query, so it would mark every status link.
  - **Invalid filters.** An invalid `status` or `blocker` stays in the URL, so the server's `400` drives the invalid-filter state. A repeated key keeps its first value.
  - **Where a failure shows.** A failed format read replaces the page. A failed list read stays inside the list.
- **Tests.**
  - **Unit (Vitest).**
    - `app/rulesSupport.test.ts` covers every scenario in the frontend delta.
    - `presentation.test.ts` covers the percentage edges.
    - `urlState.test.ts` covers the canonical form and the link rules.
    - The adapter and problem kinds have tests in `api/catalog.test.ts` and `api/problem.test.ts`.
    - The detail-page tests in `collection.test.ts` and `productEvents.test.ts` gain a rules support handler. `admin.test.ts`'s navigation list gains the link.
  - **End to end (`e2e/rules-support.e2e.ts`).**
    - **Assessments.** A guard confirms that the `available` server's fixture cards assess `current` for each tier against the committed manifest (task 6.5). No fixture was added. `e2e/support/stack.ts` and the `e2e-seed` manifest are untouched.
    - **Detail pages.** Each tier's detail is checked, along with `not_in_seed` (Dawnward Pilgrim) and `not_commander_legal` (Newmoon Herald).
    - **Journey.** From the navigation it opens the Commander format, then Covered, then Not supported, then the Lifelink blocker. It reloads, opens Atraxa, and goes back.
    - **Paging.** Focus moves correctly on a page change, and the Vintage `not_assessed` list holds Black Lotus.
  - **Accessibility matrix.** Six rows, each in three schemes on both projects:
    - the overview;
    - the format page with a blocker;
    - the detail region;
    - `snapshot_failed`, `manifest_version_mismatch`, and catalog `not_ready`, through route interception.
- **Bundle (task 6.6), gzip.** Both stay within budget.

  | Bundle | Before | After | Budget |
  | --- | --- | --- | --- |
  | Catalog route group | 18,962 bytes | 29,246 bytes | 153,600 bytes |
  | Initial | 61,673 bytes | 62,431 bytes | 256,000 bytes |

  The frontend check passes with 1,350 tests. The release end-to-end suite passed 837 of 840 before the review fixes, with 1 skipped. Its 2 failures were an outdated locator in the new spec. After the fix, the rules support spec and matrix rows pass 44 of 44.
- **Review (task 6.7).** The independent review ran keyboard and screen-reader passes with Playwright on the `available` server, at 390 and 1440 pixels. It covered the overview, the format page, and the detail region and badge, checking:
  - axe;
  - landmarks, heading order, and accessible names;
  - `aria-current`;
  - visible focus on every tab stop;
  - focus moves.

  It also deliberately broke three tested behaviors (refetch, `aria-current`, and a status link keeping its blocker) to confirm the tests catch each one.
  - **One material finding, fixed in two rounds.** The region's loading and error states were not announced.
    - **First fix.** A `role="status"` element was added. It announced late failures and failed retries.
    - **Remaining gap.** A failure that came back before the region mounted was still silent. The parallel read made that the usual case for a fast `503`.
    - **Second fix.** The status element now mounts empty and receives its text one task later, so every state change happens inside an existing live region. A unit test fails without this fix.
    - **Final rereview.** At 390 and 1440 pixels, the early fast `503`, an early `500`, loading, a late failure, and a failed retry are all announced. No material findings remain.
  - **Locale, fixed.** The percentage locale moved to `en-US`, as recorded above.
  - **Nits fixed.**
    - A stale focus flag after re-selecting the current blocker.
    - The rules support read now starts alongside the card.
    - The region's nested landmarks are gone.
    - The paging list is now `aria-busy`.
    - The problem heading inside the list is now `h3`.
    - The face heading ids now read `rules-support-title-face-<n>`, so they no longer share the reason ids' `rules-support-face-` prefix that 5a may select on.

### Requirement To Test Map (Task 7.2)

Built by reading each test's assertions; every listed test passes in the final `pnpm validate`. 8 requirements (4 ADDED, 4 MODIFIED) and 61 scenarios. The 38 ADDED scenarios and the 7 changed or new MODIFIED scenarios each have a row. The 16 unchanged MODIFIED scenarios sit in one "unchanged part" row per requirement. Server classes live in `tests/Grimoire.Server.IntegrationTests` unless the row names another project. Vitest and Playwright files are under `src/frontend`.

#### MTG Rules Capabilities

| Requirement | Scenario | Test(s) |
| --- | --- | --- |
| Support Manifest Face Reasons For Callers (ADDED) | A caller reads a face's reasons | `SupportManifestFaceReasonTests.EveryFaceExposesTheReasonsTheCommittedManifestRecords`, `.ATwoFacedCardCarriesItsSpanlessReasonOnEachFace`, `.AWellFormedReasonParsesWithEveryField`, `.AReasonThatIsNotWellFormedMakesTheManifestMalformed` (GameRules.Tests) |
| | Face reasons change no support | Unchanged and still passing: `SupportManifestTests.SeedManifestRegeneratesByteIdentically`, `SupportManifestTests.EverySeedRowOfAWalkCardIsVerifiedAndNoOtherIs`, `RepeatedWalkTests.*`, `PlaytestWalkManifestAgreementTests`. Only `SupportManifestFaceReasonTests` and `PublicSurface.txt` changed in GameRules.Tests. |

#### Catalog Management

| Requirement | Scenario | Test(s) |
| --- | --- | --- |
| Card Rules Support Read Model (ADDED) | A covered card is read | `CardRulesSupportTests.AGrantedCoveredCardShowsItsTierReasons` |
| | A verified card is read | `CardRulesSupportTests.AGrantedVerifiedCardShowsItsOutcomeAndNoBlockers`; `RulesSupportSnapshotBuilderTests.VerifiedCountsAsCoveredAndAsVerifiedAndEveryStatusSumsToLegal` |
| | A card has a catalog blocker | `CardRulesSupportTests.ACatalogBlockedCardIsNotSupportedAndShowsItsBlockerOnlyWhenCurrent`; `RulesSupportSnapshotBuilderTests.ACatalogBlockedCardIsNotCovered`; `RulesSupportRouteContractTests.ACatalogBlockedCardAgreesWithTheCapabilitySupportContract` |
| | A card is blocked by a capability | `CardRulesSupportTests.ANotSupportedCardShowsItsFaceReasonsWithExcerptsAndBlockers` (`cap.trample` → "Trample", `capability:cap.trample`, rules) |
| | The catalog changed after the manifest was generated | `CardRulesSupportTests.AStaleCardShowsNoReasons`; `RulesSupportRouteContractTests.TheCardRouteListsEveryFaceOfACurrentCardAndNoneOfAStaleOne` |
| | A card is not in the manifest | `CardRulesSupportTests.ACardWithNoRowGetsItsNotAssessedReasonFromItsStoredCommanderLegality`; `RulesSupportSnapshotBuilderTests.NotAssessedCardsTakeTheirReasonFromTheStoredCommanderLegality` and `.VerifiedCountsAsCoveredAndAsVerified…` (counted in Vintage, not Historic) |
| | A card has a keyword the engine cannot run | `CardRulesSupportTests.EachFaceReasonGivesItsKey` (`keyword:convoke` → keyword kind); `.ANotSupportedCardShowsItsFaceReasonsWithExcerptsAndBlockers` (`keyword:devoid`) |
| | A preview card has no manifest row | `CardRulesSupportTests.ACardWithNoRowGetsItsNotAssessedReason…` (withheld legalities); `RulesSupportRoutePostgreSqlTests.AWithheldCardFollowsItsPlaytestGrantAndIsNotInSeedWithoutARow`; `CardRulesSupportPostgreSqlTests.ACardWithNoRowIsNotInSeedWhenItsStoredCommanderLegalityIsLegal` |
| | A double-faced card is counted | `RulesSupportSnapshotBuilderTests.ACardLegalNowhereIsNotKeptAndAMultiFaceCardCountsOnce`; `CardRulesSupportTests.ATableKeywordGivesOneKeyPerCapabilityAndACapabilityOnTwoFacesCountsOnce`, `.AReasonEveryFaceRecordsGivesOneBlocker` |
| | A restricted card is counted | `RulesSupportSnapshotBuilderTests.RestrictedIsLegalAndBannedOrOmittedIsNot` |
| | The manifest was built by another grammar | `RulesSupportSeedManifestRouteTests.EveryRouteAnswersTheSeedManifestsReason` (`manifest_version_mismatch`); `CatalogSupportManifestLoaderTests.AVersionMismatchedManifestIsUnavailableWithOneEvent` (bundle decision unsupported) |
| | One loader serves every feature | `RulesSupportSeedManifestRouteTests.OneLoaderServesTheRoutesAndAPlaytestBundleAndReadsTheFileOnce`; `CatalogSupportManifestLoaderTests.ConcurrentCallersShareOneReadAndOneEvent` |
| | Withheld legalities do not change the badge | `RulesSupportRoutePostgreSqlTests.AWithheldCardFollowsItsPlaytestGrantAndIsNotInSeedWithoutARow`; `CardRulesSupportPostgreSqlTests.TheReadCountsACardCoveredExactlyWhenItsPlaytestGrantIs` |
| | The support read agrees with a bundle | `RulesSupportRoutePostgreSqlTests.TheCardRouteAgreesWithTheCapabilitySupportContract`; `RulesSupportRouteContractTests.ACatalogBlockedCardAgreesWithTheCapabilitySupportContract` |
| | A catalog import completes | `RulesSupportSnapshotsTests.ConcurrentReadsShareOneBuildAndALaterReadIsServedFromMemory`, `.AWaiterThatObservedANewerImportWaitsForTheNextBuild`, `.ACancelledReadLeavesTheBuildRunning` |
| | A snapshot build keeps failing | `RulesSupportSnapshotsTests.AFailureIsAnsweredWithoutABuildUntilItsBackoffExpiresThenBacksOffFurtherAndResetsOnANewImport`, `.TheBackoffDoublesFromThirtySecondsToFifteenMinutes` |
| | Reading support changes nothing | `RulesSupportRoutePostgreSqlTests.EveryRulesSupportReadSendsOnlyReadsAndChangesNoRow`; `RulesSupportRouteContractTests.ABundleBuiltAfterARulesSupportReadIsUnchanged` |
| | (body) Labels, Text, Snapshot | `RulesSupportReferenceDataTests.EveryPublishedCodeHasALabelAndNoOtherCodeDoes`, `.TheEmbeddedTaxonomyHoldsEveryCapabilityTheCommittedManifestNames`, `.EverySpanFallsInsideTheStoredTextCatalogPicksForItsFace`; `CatalogRulesSupportCardsPostgreSqlTests.TheStreamReadsTheDecisiveImportThenEveryCardLegalInAFormatAndNoOther`; `RulesSupportStartupBuildTests.WithItOnTheHostStartsOneBackgroundBuildAndStoppingCancelsItWithoutAFailure` |

#### Public API

| Requirement | Scenario | Test(s) |
| --- | --- | --- |
| MTG Card Rules Support Contract (ADDED) | Read one card's rules support | `RulesSupportRouteContractTests.EveryOperationServesTheSameDocumentedRepresentationOnBothTransports` (deep schema conformance, provenance), `.TheCardRouteListsEveryFaceOfACurrentCardAndNoneOfAStaleOne` |
| | Read every format | `RulesSupportRouteContractTests.TheFormatReadsRankBothBlockerGroupsAndListEveryFormatInOrder` (order, top five, group split), `.TheFormatReadsCountAndFilterTheSnapshot` (13 formats, counts) |
| | Read one format | `RulesSupportRouteContractTests.TheFormatReadsRankBothBlockerGroupsAndListEveryFormatInOrder` (Commander, full ranked groups with `cards`) |
| | Check readiness before parameters | `RulesSupportRouteContractTests.EveryRouteAnswersCatalogUnavailableBeforeItsParameters` |
| | List a format's cards by blocker | `RulesSupportRouteContractTests.TheFormatReadsCountAndFilterTheSnapshot` (`catalog:` key), `.TheCardListPagesByTwenty`; `rules-support.e2e.ts › open Rules Support from the navigation…` (`capability:cap.lifelink`) |
| | Request an unknown format | `RulesSupportRouteContractTests.AnUnknownFormatOrCardIsA404` |
| | Send an invalid filter | `RulesSupportRouteContractTests.AMalformedIdentifierStatusOrBlockerIsA400` (asserts no snapshot read); `RulesSupportParameterBindingTests.*` |
| | Read after a failed snapshot build | `RulesSupportRouteContractTests.ASnapshotBuildFailureIsSnapshotFailedOnBothTransports` |
| | Read rules support without the scope | `RulesSupportRouteContractTests.APublicRouteRefusesASessionCookieAndATokenWithoutCatalogReadBeforeReadiness` |
| Bounded Public REST Surface (MODIFIED: four operations) | Enumerate the public REST operations | `PublicOpenApiDocumentTests.DocumentsAreSeparate` (exact path list), `.CatalogOperationsDeclareScopeAndStatuses`; `stack.test.mjs › the probes include the four rules support reads of each transport` |
| | Unchanged part (health, other operations) | `PublicApiSurfaceTests.HealthAnswersTheFixedBody`; `PublicOpenApiDocumentTests.CollectionOperationsDeclareScopeBodyAndStatuses` |
| JSON Envelopes and Error Outcomes (MODIFIED: card list `meta`, filter `400`, rules support `503`) | Return a rules-support-unavailable envelope | `RulesSupportRouteContractTests.AnUnavailableManifestAnswersItsReasonAfterTheParameters`; `PublicOpenApiDocumentTests.ThePublicErrorHasAnOptionalReason` |
| | (changed body) `data` + `meta`, filter `400` | `RulesSupportRouteContractTests.TheCardListPagesByTwenty`, `.AMalformedIdentifierStatusOrBlockerIsA400` |
| | Unchanged part (4 scenarios) | `CollectionContractTests.TheFieldKeyedUnprocessableEntityIsTheErrorsEnvelope`; `CollectionIdorSuite.AMissingCardWrapperOnUpdateIs400BeforeOwnership` |

#### Modern .NET Platform

| Requirement | Scenario | Test(s) |
| --- | --- | --- |
| Catalog Read Feature (MODIFIED: four browser routes, snapshot exemption, rules-support-unavailable outcome) | Serve the same result to both transports (rules support added) | `RulesSupportRouteContractTests.EveryOperationServesTheSameDocumentedRepresentationOnBothTransports`; `RulesSupportRoutePostgreSqlTests.BothTransportsServeTheSameRepresentationWithTheSavedLocalesDate` |
| | Read the catalog without writing (rules support added) | `RulesSupportRoutePostgreSqlTests.EveryRulesSupportReadSendsOnlyReadsAndChangesNoRow` |
| | Cancel a request that waits for a snapshot build (new) | `RulesSupportRouteContractTests.ACancelledFormatRequestLeavesTheBuildRunningForTheNextRequest`; `RulesSupportSnapshotsTests.ACancelledReadLeavesTheBuildRunning` |
| | Read rules support from a misconfigured seed directory (new) | `RulesSupportSeedManifestRouteTests.EveryRouteAnswersTheSeedManifestsReason` (also asserts search answers `200`) |
| | (changed body) browser routes, `401` on the wrong credential, `42501` | `AppOpenApiDocumentTests.AppApiProblemResponsesNameTheirProblemTypes`; `RulesSupportRouteContractTests.ABrowserRouteRefusesNoSessionAndABearerTokenBeforeReadiness`, `.LiteralRoutesOutrankTheFallbacks`; `RulesSupportRoutePostgreSqlTests.APrivilegeDenialDuringTheSnapshotBuildIsCatalogUnavailable` |
| | Unchanged part (5 scenarios) | `CatalogTransportContractTests.BrowserTransportRefusesABearerToken`; `PersistencePostgreSqlTests.ShapeVersionRowGatesTheCatalogUntilMigrateStampsItAgain` |

#### Delivery And Operability

| Requirement | Scenario | Test(s) |
| --- | --- | --- |
| Structured Redacted Local Diagnostics (MODIFIED: 1510–1519 sub-block) | Log a rules support snapshot build (new) | `DiagnosticEventRegistryTests.CatalogRulesSupportEventsAreDeclaredAndReduceHostileValuesToTokens`, `.CatalogSubBlocksAreDisjointAndInsideTheCatalogOperationsBlock`, `.CatalogAndJobEventsCarryOnlyTokensAndNumbers`; `RulesSupportSnapshotsTests.ConcurrentReadsShare…` (1510), `.AFailureIsAnsweredWithoutABuild…` (1511 fields) |
| | Unchanged part (6 scenarios) | `CatalogSupportManifestLoaderTests.AnAvailableManifestLoadsWithOneLoadedEvent`; `CatalogTransportContractTests.EveryCatalogOutcomeLogsOneRedactedEvent` |

#### Vue Frontend Application

| Requirement | Scenario | Test(s) |
| --- | --- | --- |
| Rules Support Experience (ADDED) | Read a covered card's region | `rulesSupport.test.ts › reads a covered card: the badge links to the region…`; `rules-support.e2e.ts › each detail shows its badge and region` |
| | Read a verified card's region | `rulesSupport.test.ts › reads a verified card…`; `rules-support.e2e.ts › each detail shows its badge and region` |
| | Read why a card is not supported | `rulesSupport.test.ts › reads why a card is not supported…` (`rules-support-face-0-reason-<n>`); `rules-support.e2e.ts › each detail shows its badge and region` (Atraxa) |
| | Support is unavailable on a detail page | `rulesSupport.test.ts › renders the detail in full with no badge when support is unavailable…`; `accessibility-matrix.e2e.ts › rules support unavailable, detail region` |
| | Open a format's blocked cards | `rulesSupport.test.ts › opens a format's blocked cards from the navigation, and a refresh reproduces the filter`; `rules-support.e2e.ts › open Rules Support from the navigation, a format, a status, and a blocker; refresh…` |
| | Retry after a failed snapshot build | `rulesSupport.test.ts › explains a failed snapshot build, makes no request on focus or reconnect, and retries on request`; `accessibility-matrix.e2e.ts › rules support unavailable, overview` |
| | Change status while a blocker filter is active | `rulesSupport.test.ts › drops the blocker and the page when the Covered status link is chosen…`; `urlState.test.ts › drops the blocker on a link to any status but not supported…` |
| | Open an unknown format | `rulesSupport.test.ts › renders the format-not-found state with a link to the overview` |
| | Read the region on a release-pending card | `rulesSupport.test.ts › places the region after Release Pending on a card with no released gameplay print` |
| | Check the new routes for accessibility | `accessibility-matrix.e2e.ts` rows: rules support overview, format page, detail region, unavailable (overview and detail), catalog unavailable. Each runs on `mobile-390` and `desktop-1440` in three schemes, with axe and a sideways-scroll check. |

#### Gaps Found And Closed

The first pass of this map found the gaps below. Each was closed before the final validate:

1. **"A covered card has a catalog blocker" could not happen as written.** A blocked card compiles Failed, so its `covered` row is never current. The scenario now reads "A card has a catalog blocker", for a current `not_supported` row whose facts have no type line.
2. **"One loader serves every feature" had no single test.** `OneLoaderServesTheRoutesAndAPlaytestBundleAndReadsTheFileOnce` now runs both callers in one host, and checks that they share one loader and read the file once.
3. **"Reading support changes nothing" lacked its second THEN.** `ABundleBuiltAfterARulesSupportReadIsUnchanged` compares the deck and playtest bundles before and after all four reads. It checks the version, every grant, and the session fingerprint.
4. **The cancelled waiting request had no route test.** `ACancelledFormatRequestLeavesTheBuildRunningForTheNextRequest` now proves it at the route level.
5. **Events 1510 and 1511 lacked field assertions.** `TheSnapshotEventsNameTheImportTheBuildReadAndTheirElapsedTime` checks the decisive import, `elapsedMs`, and the 1511 outcome on a real build against PostgreSQL.
6. **Keyboard retry was unproven.** `rules-support.e2e.ts` now presses Enter on "Try Again" after a `snapshot_failed` overview, then sees the counts.
7. **A capability-key filter had no integration test.** `ACardListFilteredByACapabilityKeyListsExactlyTheCardsItBlocks` covers it on both transports.
8. **No journey kept `page` across a refresh.** The paging journey now reloads page 2 and sees the same page and cards.

Two full validate runs in this stretch failed on one load-sensitive test each, both outside this change. In each, the machine's load average from other sessions was 15 to 20.
- `HealthEndpointTests.ReadinessCapsACatalogProbeThatNeverAnswers` took 8 s against a 4 s cap, then passed 3 of 3 runs on its own. That run is the one slice E's commit was made after.
- `JobRecoveryPostgreSqlTests.Case19AttemptOnAnotherCheckedInInstanceIsNotRescued` timed out waiting for a worker check-in, then passed 19 of 19 on its own.

The next full `pnpm validate` passed, with slice E, the docs, and these gap tests together.

Weaknesses accepted as they are:
- Some tests use equivalent values instead of the scenario's own. They use Vintage or Modern instead of Historic, and `status=supported` instead of `status=unknown`.
- The rules support `42501` tests do not assert a trace identifier.
- A capability on two faces is deduplicated only at card level in the snapshot test. Per-card tests cover the deduplication across faces.
- Long production identifiers wrapping is a layout clause, not a scenario. The slice E keyboard pass checked a production chip of more than 200 characters at 390 pixels without overflow.

### Stack Figures (Task 7.3)

**How they were read.** The pages sit behind a signed-in session, and `grimoire-validate` has no account. Making one means creating an account, which this change did not do without the owner. So the figures were read through `RulesSupportReadService`, the one read both transports serve, by the explicit `RulesSupportStackFiguresTests`. It ran against `grimoire-validate`'s database with the committed seed manifest. The pages render these values as they come; slice E's tests cover that.

**After the seed import.** `pnpm catalog:bootstrap --profile validate` imported the committed seed: 39,412 Oracle cards and 120,184 prints, with data dated Nov 27, 2026. The manifest header's tier counts are 1,147 covered, 33 verified, and 31,463 not supported, over 32,643 cards.

| Format | Legal | Covered (of which verified) | Not Supported | Stale | Not Assessed |
| --- | --- | --- | --- | --- | --- |
| Commander | 32,643 | 1,180 (33) | 31,463 | 0 | 0 |
| Modern | 23,012 | 876 (28) | 22,125 | 0 | 11 |
| Standard | 5,460 | 125 (13) | 5,335 | 0 | 0 |

Commander's row is the header: covered counts verified cards too, so 1,147 plus 33 is 1,180, and not supported is the same 31,463. Every one of the 13 formats sums to its legal count.

| Card | Tier | Outcome | Blockers |
| --- | --- | --- | --- |
| Lightning Bolt | verified | complete | none |
| Llanowar Elves | covered | complete | none |
| Atraxa, Praetors' Voice | not supported | partial | `capability:cap.deathtouch`, `capability:cap.lifelink`, `reason:keyword_facts_mismatch`, `reason:unmapped_span` |

**After a catalog refresh.** `pnpm catalog:sync --profile validate` queued one snapshot refresh, and the worker imported Scryfall's bulk file of Dec 2, 2026: 120,186 prints, 39,412 Oracle cards, 92 skipped. The snapshot rebuilt for that import; its provenance now reads Dec 2, 2026. The stale count is 0 in every one of the 13 formats.

| Format | Legal | Covered (of which verified) | Not Supported | Stale | Not Assessed |
| --- | --- | --- | --- | --- | --- |
| Commander | 32,643 | 1,180 (33) | 31,463 | 0 | 0 |
| Modern | 23,010 | 876 (28) | 22,123 | 0 | 11 |
| Standard | 5,460 | 125 (13) | 5,335 | 0 | 0 |

The five days between the seed and the refresh changed legalities, not card text: Modern lost 2 legal cards and Pioneer 3, and no assessed card's face count, text, tree, outcome, or records moved. Under 4a's staleness rule, legality changes leave a card current (see Risks), so 0 stale is the expected answer. The three card details read the same as before. A live refresh with no rewording does not exercise the stale path; `RulesSupportRoutePostgreSqlTests` (a stale card on both transports), `RulesSupportSnapshotBuilderTests`, and `CardRulesSupportTests.AStaleCardShowsNoReasons` do. Machine load average during both reads: 8 to 10 from other sessions.

`pnpm stop --profile validate` stopped the stack afterwards; its volumes stay disposable.

### Change Evidence

Task 7.4 records here the roadmap's area 15 per-change evidence items 1 to 8 (estimate 8, structural), the actual points, and the commit count, which `add-mechanic-glossary`'s checkpoint 3 reads.

**Per-change evidence (task 7.4), per the coverage README.**
1. **Estimated points:** 8, structural.
2. **Actual effort:** 13 points in hindsight. The 8 did not anticipate three things:
   - the snapshot's lifecycle (one build per import, waiters, remembered failures, backoff, and a stop that hosts call twice), which took a review fix round of its own;
   - the two transports' shared order of checks and their 503 reasons;
   - the frontend's three pages, badge, and region with their accessibility matrix.

   Before the closing commit the branch had 10 commits: two plan commits, one merge of main, slices A to E, the docs, and the gap tests. The closing commit (the stack figures, this evidence, and the review record) makes 11. A merge of main at task 8.1 adds one if main has moved, and the archive adds one more.
3. **Capabilities:** none added, split, merged, or found unneeded. The change reads the taxonomy and adds no capability.
4. **Map corrections:** none. The staple map and the deck map are unchanged.
5. **Staples and milestone decks unlocked:** predicted 0, actual 0. The change reports support and moves no card's tier.
6. **Performance:** the p95 values and machine load of tasks 3.7 and 4.7 above. Every budget holds: snapshot build p95 5.74 s against 15 s, aggregate read under 0.001 ms and list read 0.62 ms against 50 ms, one-card read 2.82 ms against 100 ms (0.122 ms for the decision alone), and 27.6 MB per snapshot against 128 MB. The parsed manifest grows by 8.7 MB with face reasons. The compiler is untouched, so its own performance command has nothing new to measure.
7. **Compiler effects:** no production or template added, and no card moved tier. `src/catalog-seed` is unchanged on the branch, and `SupportManifestTests` passes with the manifest unchanged.
8. **Walk, AI policy, and fingerprint effects:** none. The walks passed unchanged at task 2.3, and the AI policy is untouched. `ABundleBuiltAfterARulesSupportReadIsUnchanged` shows that rules support reads leave the deck and playtest bundles, their grants, and the session fingerprint as they were.

### Validation (Task 7.5)

`pnpm validate` passed every lane on the tree with the stack figures test, the README wording fix, and this evidence: the .NET lane in 10 m 52 s, the frontend lane in 5 m 32 s, and the stack lane in 4 m 03 s, 11 m 50 s in all. `pnpm check:naming` passed. Only wording in this file changed after the run, and `pnpm run check:docs`, strict OpenSpec validation, and `git diff --check` pass on the result.

### Cross-Slice Review (Task 7.6)

One independent reviewer read the whole branch since `main`, the docs, and this file's evidence, with the specs and decisions as the authority.
- **Code.** It found no material defect. It confirmed the order of route checks on both transports, the 503 reasons, the count arithmetic (covered, not supported, stale, and not assessed sum to legal; verified is a subset of covered), the wire shapes from the representations through `schema.ts` to the frontend adapter, and the snapshot lifecycle of Decision 5, including the stop after disposal.
- **Evidence.** Every test the requirement-to-test map names exists in its named class, and the assertions it spot-checked hold. It ran `RulesSupportSnapshotsTests`, `RulesSupportSnapshotBuilderTests`, `CardRulesSupportTests`, and `RulesSupportParameterBindingTests` (93 passed), strict OpenSpec validation, `check:docs`, and `check:naming`.
- **Material findings, both fixed.**
  1. Change Evidence item 2 counted commits that did not exist yet. It now counts the commits there are and names what each later step adds.
  2. Task 7.3 says to open the pages in `grimoire-validate`, and the figures were read through the service instead. The task line now names the substitution and points to the Stack Figures section, which records why.
- **Nits fixed.** The lifecycle test count reads fifteen tests (seventeen cases); the Stack Figures blockers use their wire keys; `scripts/rules-coverage/README.md` ranks blockers by current, not-granted legal cards, as the spec says.
- **Nits accepted.**
  - Percentages always format in `en-US`, as Decision 8 records; the spec's "user's locale" reads the same for these numbers in the locales the app serves.
  - `RulesSupportSnapshots.WarmAsync` does not log a failed startup readiness or import check. The next format read checks again and logs any build failure.
  - If logging a build failure itself throws, waiting requests see a cancellation rather than `snapshot_failed`. Nothing in the logging path is known to throw.

The rereview of the fixes found no further material feedback.
