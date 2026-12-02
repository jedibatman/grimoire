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

- **Tiers.** `not_supported`, `covered`, and `verified`. A card is `verified` when it is `covered` and its hand-written Verified case passes with matching pins; the 48 walk-fixture cards, which include Command Tower, Arcane Signet, and the five basic lands, are `verified`.
- **Manifest v2.** Format `rules-support-manifest-v2`, with a `source` object in the header, counts by outcome and tier, and per row the card-level Oracle ID, name, outcome, tier, tier reasons, and records digest, and per face the face index, text digest, tree digest, and reasons. A second manifest for the walk fixture lives under `tests/Fixtures/playtest/walks/`; the app never reads it.
- **Published library surface.** `OracleCompilation.ParserVersion` and `GrammarDigest`; `SupportManifest`, which parses lines passed in and exposes the header and per-row fields; `SupportManifest.Assess(CatalogCardFacts)`, which compiles the card live and returns `unavailable` (parser version or grammar digest differs, or no readable manifest), `not_assessed` (no row), `stale` (the face count, a face's text or tree digest, the outcome, or the row's records digest differs from the live compile; the input digest, which covers legalities, is not compared), or `current` with the row's tier and tier reasons; `CapabilityBundle.Decide(CatalogCardFacts, SupportManifest)`, returning a `CardSupportDecision` (the assessment, the snapshot's catalog blocker or none, whether the card is granted, and its one unsupported reason), which `CapabilityBundle.Compile` calls for each card, so it keeps the snapshot's catalog blockers (`missing_type_line`, `basic_land_mana_unknown`) and grants only a `current` card of tier `covered` or `verified` with no such blocker; 4a's library tests cover `Decide`, including stored versus empty legalities; `SupportManifestRows.FromCompilation`; and `SupportTierReasons.All`, `CompilationReasons.All`, and `CapabilityUnsupportedReasons.All` as read-only sets. Staleness does not read legalities, so a legality change or a withheld legality never makes a card stale. The one thing 4a does not publish is face reasons, which this change's slice A adds.
- **Server wiring.** `Catalog` owns the manifest loader behind `ICatalogSupportManifest` (`Features/Catalog/Contracts/CatalogSupportManifest.cs`), with three members: `Manifest`, `Availability` (`available`, `manifest_missing`, `manifest_malformed`, `manifest_version_mismatch`), and `EnsureLoadedAsync`, which performs or returns the single-flight load; the first two throw until it completes. It reads the seed directory's manifest once per process: in web mode a Catalog hosted service, `CatalogSupportManifestWarmup`, awaits `EnsureLoadedAsync` before the host serves requests, `playtest-coverage` awaits it before its work, and nothing loads it on first use. Each process that loads it logs event 1500 or 1501 in a new 1500–1509 sub-block, and hands out `SupportManifest.Unavailable` when the file is missing or unusable. `Decks`' `ICardCapabilitySupport` builds bundles from it for the deck validator, `PlaytestAdapter`, and `PlaytestCoverageReports`. 4a's `modern-dotnet-platform` deltas to "Pure Game Rules Library" and "Decks Feature Owns Deck Persistence" let `Catalog` use a read surface: `SupportManifest` and `SupportManifestParse` (but not `SupportManifest.Assess` or `SupportManifest.FromRows`), the constructible `CatalogCardFacts` and `CatalogCardFace` records, `CapabilityBundle.Decide` and `CardSupportDecision`, the published reason sets, and, read-only, the public types reachable from those members' signatures.
- **What 4a does not expose.** Face reasons (unmapped spans, capabilities, characteristic details), which blockers need.

**Today's figures** (manifest v1, before 4a regenerates it): 32,643 cards in 33,489 rows; 593 `covered`. Face reasons: `unmapped_span` 49,299, `keyword_facts_mismatch` 10,415, `characteristic_not_modeled` 6,712 (details such as `supertype:Legendary`), `not_lowerable` 3,773 (capabilities such as `cap.trample`), `unsupported_layout` 2,032. 4a changes these numbers; the design does not depend on them.

**Catalog size.** The committed seed holds 39,412 Oracle cards (`default_cards_seed_manifest.json` `oracle_count`). 33,383 of them are legal or restricted in at least one of the thirteen formats, and 32,643 in Commander. The remaining 6,029 are legal nowhere (tokens, art cards, un-sets, and the like) and appear in no format count.

**Seed versus catalog.** The image copies `src/catalog-seed/mtg`, manifest included, to `/app/catalog-seed/mtg` (`Catalog:SeedDirectory`). Snapshot imports and the refresh job replace the catalog with newer Scryfall data, so the stored text of a few cards drifts from the manifest's; `Assess` reports that as `stale`.

**Card facts paths.** `Catalog` has two ways to produce the library's facts, both through `CatalogDeckCards.Facts`: `ICatalogDeckCards`, which the deck validator and `PlaytestAdapter` use and which withholds legalities while a card's release is unsettled (`DeckCatalogCards.Legalities`), and the `ICatalogCommanderLegalCards` stream, which the coverage report uses with stored legalities.

**Formats.** The catalog lists exactly thirteen formats in a fixed order (catalog-management "Catalog Card Presentation Semantics", `LegalityProductRule`). Cards legal in another format but not in Commander are few: 713 to 716 in each of Historic, Brawl, and Timeless, 256 in Alchemy, and 39 or fewer in every other format. The manifest has no rows for them.

**Other constraints.** Catalog reads run on two transports with identical representations (modern-dotnet-platform "Catalog Read Feature"). The public REST surface is an exact list (public-api "Bounded Public REST Surface"). Catalog diagnostic events use the 1500–1599 block, whose 1500–1519 sub-block is unassigned today; 4a takes 1500–1509 (delivery-and-operability "Structured Redacted Local Diagnostics", `DiagnosticEvents.Operations.cs`). Decision record 0002: rule numbers and top-level headings only, never Comprehensive Rules text. The capability taxonomy (`scripts/rules-coverage/data/capability-taxonomy.json`) is outside the Docker build context.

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
| `manifest_missing` | The file does not exist |
| `manifest_malformed` | The library reports a parse failure, including a format other than v2 |
| `manifest_version_mismatch` | The header's parser version or grammar digest differs from the library's |

4a's loader logs the one manifest event (1500 or 1501); this change adds none for loading.

**The library reference.** 4a's `modern-dotnet-platform` deltas already let `Catalog` use every library member this change needs, so this change adds no library-reference delta. Checked against that read surface:

| This change uses | Covered by |
| --- | --- |
| The parsed manifest's header (`parser_version`, `grammar_digest`) and rows | `SupportManifest` |
| Face reasons (slice A) | a read-only public type reachable from `SupportManifest`'s row members, added to the support manifest model |
| Building `CatalogCardFacts` and its faces from `DeckCatalogCardFacts` | the constructible `CatalogCardFacts` and `CatalogCardFace` |
| The per-card decision, its assessment, tier, tier reasons, catalog blocker, and unsupported reason | `CapabilityBundle.Decide`, `CardSupportDecision`, and the reachable `SupportAssessment`, read-only |
| Label totality over `SupportTierReasons.All`, `CompilationReasons.All`, and `CapabilityUnsupportedReasons.All` | the published reason sets |

This change never calls `Assess` directly, never uses `FromRows` or `SupportManifestRows` outside test assemblies, and builds no bundle. Task 1.2 confirms that 4a's "published reason sets" include `CapabilityUnsupportedReasons.All`; if not, the label table covers only the codes `Decide` can return as a catalog blocker or unsupported reason, and nothing else changes.

**Load timing.** The web host loads the manifest at startup (4a), before the snapshot build starts and before any rules support request reads `Manifest`, so no request performs the read or meets the not-yet-loaded exception. Task 1.2 confirms that 4a's startup load completes before the web host serves requests.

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

**Which facts.** Both paths map facts through `CatalogDeckCards.Facts` and then member for member onto `CatalogCardFacts`, as `Decks` and `Playtesting` already do (the integration mapping tests hold the third copy equal):

- The per-card route reads the card through the same internal query `ICatalogDeckCards` uses, so its facts, withheld legalities included, are exactly the ones `PlaytestAdapter` and the deck validator pass. In the same read-only transaction it also reads the card's stored Commander legality, which it uses only for `not_assessed_reason`: that query returns empty legalities for a card whose release is unsettled, which would otherwise make every such card `not_commander_legal`. A withheld card therefore shows the same badge and region as any other card with its decision; when it has no manifest row, which is usual for a preview card, it shows `not_in_seed` if its stored Commander legality is `legal`, and `not_commander_legal` otherwise.
- The snapshot streams every card with stored legalities, which it needs for format membership.

The two differ only in legalities, and the decision does not read legalities (4a's staleness rule; the snapshot normalizer reads type line and mana). 4a's library tests prove `Decide` returns the same decision for a card with stored and with empty legalities; this change's integration test proves a withheld-legality card's badge equals its playtest grant.

**Face reasons (slice A).** The library adds, read-only, each face's reasons to the parsed row: code, capability or null, detail or null, and UTF-16 start and end or null, in file order. For a current card the live compile matches the row's tree, so these are the card's reasons now.

### Decision 3: Count Cards, Not Faces

- A card is an Oracle ID. Every count counts cards.
- A card's tier, assessment, and outcome are card-level.
- A card's reasons are the union of its faces' reasons. Blockers derive from that union and are deduplicated per card.
- The detail region lists reasons per face, under the face's name. A card-level reason with no span is on face 0, as the manifest records it.
- A manifest row whose Oracle ID is not in the stored catalog is ignored. A catalog card absent from the manifest is `not_assessed`.

### Decision 4: Blockers, Their Two Groups, And Labels

A blocker is a `kind` and a `code`, written as the key `kind:code`. Each current, not-granted card gets the distinct keys its reasons produce:

| Source | Key | Group | Label |
| --- | --- | --- | --- |
| A face reason that names capabilities (`not_lowerable`, or `characteristic_not_modeled` with a capability) | one `capability:<capability id>` per named capability | capability | the capability's taxonomy name, such as "Trample" |
| A face reason whose detail is `keyword:<name>` (4a's not-lowerable keyword node) | `keyword:<name>` | other | "Keyword the engine cannot run yet: " plus the keyword in title case, such as "Flashback" |
| A `template_untested` tier reason | `production:<production id>` | other | "Pattern without engine tests: <production id>" |
| A `characteristic_not_modeled` face reason without a capability | `characteristic:<detail>` | other | "Not modeled yet: " plus the detail's prefix label and value, such as "Supertype Legendary"; an unknown prefix shows the raw detail |
| The snapshot's catalog blocker | `catalog:<code>` | other | the code's label |
| Any other face reason, or a tier reason other than `not_complete` | `reason:<code>` | other | the code's label |
| The decision's unsupported reason, when a current, not-granted card has no other key (for example `invalid_capability_schema`) | `reason:<code>` | other | the code's label |

`not_complete` is never a key: the face reasons say why the card is not Complete. A granted, stale, or not-assessed card has no blockers. Every current, not-granted card has at least one key.

**Keywords (4a's Decision 3).** 4a turns a keyword its table does not hold into a recognized, not-lowerable keyword node with detail `keyword:<lowercased name>` and no capability, so Flashback, Kicker, and Ward would otherwise all collapse into `reason:not_lowerable`. A reason with a `keyword:` detail gives the `keyword:` key and no `reason:not_lowerable` key. A table keyword that is not lowerable names its entry's capabilities, since `KeywordEntry` holds a capability list; each named capability gives its own `capability:` key, and when the reason also has a `keyword:` detail it gives the `keyword:` key too. Task 1.2 confirms how 4a's reasons carry several capabilities (one reason per capability, or a list on one reason) and adjusts the mapping, not the keys.

**Two rankings (orchestrator decision).** Capability blockers and other blockers rank separately, so broad keys such as `reason:unmapped_span` or `characteristic:supertype:Legendary` do not push every capability off the overview. Within each group, a format's blockers rank by the number of its current, not-granted legal cards that have the key, descending, then by key in ordinal order. The overview shows the top five of each group; the format page lists both groups in full.

**Labels.** One English label per code in the library's published `SupportTierReasons.All`, `CompilationReasons.All`, and `CapabilityUnsupportedReasons.All`, in one table in `Catalog`. A unit test fails when a published code has no label or the table labels a code in none of the sets. Starting labels, which task 1.2 corrects if 4a's final sets differ:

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

The remaining `CapabilityUnsupportedReasons` codes (`capability_not_covered`, `capability_not_assessed`, `support_manifest_stale`, `support_manifest_unavailable`, `capability_not_authored`, `invalid_capability_schema`) get labels too, for totality. The region never shows the four that only restate the assessment or tier (`capability_not_covered`, `capability_not_assessed`, `support_manifest_stale`, `support_manifest_unavailable`); any of these codes can still appear as the decision's fallback `reason:` key (Decision 4), which is why each needs a label.

Characteristic prefixes: `supertype` "Supertype", `card_type` "Card type", `subtype` "Subtype", `power_toughness` "Power and toughness", `mana_cost` "Mana cost".

**Capability names.** `Grimoire.Server.csproj` embeds the committed `scripts/rules-coverage/data/capability-taxonomy.json`; the `Dockerfile` copies that one file into the publish stage before `dotnet publish`, and `.dockerignore` re-includes it. `Catalog` reads each capability's id, name, kind, rule numbers, and present flag, not its definition text. A unit test fails when a capability named in the committed manifest is missing from the taxonomy. Rejected: a hand-kept copy of the names, or a runtime file path to configure.

**Excerpts.** A span reason of a current card carries `excerpt`, the substring `[start, end)` of that face's stored Oracle text, which the catalog detail already returns. No other text is returned, and capability rules are rule numbers only (decision record 0002).

### Decision 5: One Snapshot Per Catalog Import, Awaited By Requests

The per-format figures come from one immutable snapshot:

1. Require an available manifest (Decision 1).
2. In one read-only `REPEATABLE READ` transaction, read the latest completed catalog import's identifier, which becomes the snapshot's key, and stream the facts and stored legalities of every Magic Scryfall Oracle card that is `legal` or `restricted` in at least one of the thirteen formats (33,383 cards on the committed seed). Cards legal nowhere are not read.
3. For each card: its legal formats (`banned`, `not_legal`, and an omitted format are not legal), its stored keywords, its `Decide` result, effective tier, and blocker keys. The snapshot keeps these per card for `IRulesSupportReads`.
4. Aggregate per format: the counts and both ranked blocker groups. Precompute, per format and status, the card list ordered by invariant-lowercased name then Oracle ID.
5. Publish by swapping one reference.

**Lifecycle (orchestrator decision).**

- **Start.** In the web host, the Catalog hosted service that loads 4a's manifest at startup then starts a snapshot build in the background, without blocking startup or readiness, when the manifest is available and the catalog is `available`. Other roles and one-shot commands never build one; in the web host, a request builds it on demand if the startup build did not run.
- **Serve.** An aggregate request reads the latest completed import's identifier and its completion order (one indexed read). If the snapshot's import is that one, or completed later, the request is served from memory.
- **Wait.** Otherwise the request waits for the one build in flight, starting it if none runs; at most one build runs at a time. When the build finishes, a waiter accepts its snapshot if the snapshot's import completed no earlier than the one the waiter observed, and otherwise waits for the next build. The build runs on the host's stopping token; a cancelled request stops waiting and leaves the build running. A previous snapshot is never served for an older import than the one observed, so the figures always agree with the per-card badge.
- **Fail.** A failed build is logged and remembered against the import identifier its transaction read. Every build starts with an observed identifier, the starting request's or, for the startup build, the one the hosted service reads before starting it; a build that fails before its transaction reads an identifier is remembered against that observed identifier. No sentinel is used. Until its backoff expires, requests for that identifier get the remembered outcome at once and start no build. The backoff starts at 30 seconds and doubles after each further failure for the same identifier, up to 15 minutes; a new identifier starts fresh.
- The remembered outcome: a permission failure (`42501`) answers catalog-unavailable as every catalog read does (state `incompatible`, the existing privilege-denied reason, readiness invalidated); any other failure answers rules-support-unavailable with reason `snapshot_failed`. The catalog-unavailable problem carries the catalog state, which is still `available` after a non-permission failure, so that case gets its own reason rather than a false catalog state.
- Oracle card facts change only through a completed import (assumption A3).

The per-card route does not use the snapshot: it reads one card's facts and calls `Decide`, so the detail page never waits for a build.

**Budgets**, measured over the full committed catalog and recorded in Implementation Evidence: snapshot build at most 15 seconds at p95 (the compile-cards archive measured a whole-seed compile at 4.1 seconds; the rest is the facts stream); per-card read at most 100 ms at p95 once the manifest is loaded; aggregate and list reads at most 50 ms at p95 from a built snapshot; managed memory growth for the snapshot at most 128 MB beyond 4a's parsed manifest. A miss stops the slice for the owner.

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
- `status`: `covered` (covered or verified), `verified`, `not_supported`, `stale`, or `not_assessed`; absent means `not_supported`; anything else is `400`.
- `blocker`: at most 200 code points, the cap catalog search puts on its text; a `kind:code` key whose kind is `capability`, `keyword`, `production`, `characteristic`, `catalog`, or `reason` and whose code is not empty. It applies only to not-supported cards, so it is allowed when `status` is absent or `not_supported` and is `400` with any other `status`. A well-formed key no card has returns an empty page.
- `page`: bound as catalog search binds it; twenty cards per page.

Problem types: the existing `catalog-unavailable` and `catalog-card-not-found`, plus `urn:grimoire:problem:rules-support-unavailable` (`503`, extension `reason`: `manifest_missing`, `manifest_malformed`, `manifest_version_mismatch`, or `snapshot_failed`) and `urn:grimoire:problem:catalog-format-not-found` (`404`). The bearer transport carries the reason as `errors.reason`.

Wire shapes (snake_case):

- **Provenance**, on every success: `parser_version` and `grammar_digest` from the manifest header (equal to the library's whenever support is available), `seed_data_as_of` (the seed manifest's `source_updated_at`, or null) with `seed_data_as_of_display`, and `catalog_data_as_of` (the catalog data date, or null) with `catalog_data_as_of_display`. The display strings are localized dates under public-api "Locale-Aware Additive Presentation Fields", as the Oracle detail's `catalog_data_as_of_display` is.
- **Blocker:** `key`, `kind` (`capability`, `keyword`, `production`, `characteristic`, `catalog`, `reason`), `code`, `label`, `rules` (the capability's rule numbers for a capability blocker, otherwise empty); in aggregates also integer `cards`.
- **Card support** `data`: `oracle_card_id`, `name`, `tier` (`verified`, `covered`, or `not_supported`), `assessment`, `not_assessed_reason`, `outcome` (null unless `current`), `catalog_blocker` (`code` and `label`, or null), `tier_reasons` (`code`, `label`, `detail`), `blockers`, `faces` (`index`, `name`, `reasons` of `code`, `label`, `capability`, `capability_label`, `detail`, `start`, `end`, `excerpt`), `provenance`.
- **Format counts:** `key`, `label`, `legal_cards`, `covered_cards` (granted: covered or verified), `verified_cards` (a subset of `covered_cards`), `not_supported_cards` (current, not granted), `stale_cards`, `not_assessed_cards`. Covered, not supported, stale, and not assessed sum to `legal_cards`.
- **Overview** `data`: `provenance`, `formats` in legality-list order, each the counts plus `top_capability_blockers` and `top_other_blockers` (at most five each).
- **One format** `data`: `provenance`, `format` (counts), `capability_blockers` and `other_blockers` (each in full, ranked).
- **Card list:** `data` of `oracle_card_id`, `name`, `tier`, `assessment`, `blockers` (the first three in key order); `meta` of `page`, `page_size`, `total_entries`, `total_pages`, `has_more`, `next_page`, as catalog search names them.

Per-capability and per-keyword counts are not computed or returned (orchestrator decision, Decision 10).

Percentages are not on the wire; clients compute them.

**Scope (orchestrator decision).** Bearer routes reuse `catalog:read`: the data is derived from catalog cards, is not personal, and has the same audience.

**Separate route, not a detail field.** The detail contract stays as it is, the detail page renders when support is unavailable, and the two load in parallel.

**Drill-down here, not in catalog search.** A tier filter in catalog search would need tiers in the database or a 33,000-identifier parameter in the search SQL. The format card list is served from the snapshot and links each card to its detail page.

### Decision 7: Generated Contracts

Endpoints declare their response types, problem types, and parameters as the catalog endpoints do. The application document (`src/backend/Grimoire.Server/openapi/grimoire.json`) gains the browser operations; the committed public document (`grimoire-public.json`) gains the bearer operations under `catalog:read`. `pnpm --filter @grimoire/frontend contract:generate` regenerates `src/frontend/src/api/generated/schema.ts`. `src/frontend/src/api/catalog.ts` adds typed functions and type aliases; feature code imports only the adapter.

### Decision 8: Vue Routes, Components, Accessibility, And Mobile

Everything lives in the lazy catalog route group (`src/frontend/src/features/catalog/`) and its 150 KiB budget.

- **Navigation.** `AppShell.vue` adds "Rules Support" after "Catalog" in Primary Navigation, for every signed-in user.
- **Badge.** On the Oracle and print detail routes, beside the card name, a link to `#rules-support` reading "Rules: Verified", "Rules: Covered", or "Rules: Not supported". The words carry the meaning; color only reinforces it. No badge while loading or when support is unavailable. Search results get no badge (non-goal).
- **Region.** `RulesSupportRegion.vue`, a `section` with `id="rules-support"` and an `h2` "Rules Support". It follows the Legality section; on a card with no released gameplay print, which has no Legality section, it follows the Release Pending section. It shows the tier, the assessment as a sentence, the outcome, the catalog blocker, tier reasons, blockers, the per-face reasons (face name as `h3` on multi-face cards) with each excerpt quoted, and the parser version. A verified card's sentence says a hand-written check also confirms it. Each reason item has the stable id `rules-support-face-<face>-reason-<n>`, `n` its zero-based position in that face's list. Stale and not-assessed cards get a fixed explanation and no reasons. The region has its own loading (`aria-busy`), unavailable, and error-with-retry states, and a failure never hides the rest of the detail page.
- **Overview.** Route `/catalog/mtg/rules-support`, name `rules-support`. An `h1`, the provenance line using the display dates, and one `article` per format with an `h2` name, the covered percentage as text, the verified count, a stacked bar (`aria-hidden`; the counts are text beside it), a description list of the counts linking to the matching card list, and two short ordered lists, "Top missing capabilities" and "Other top blockers", each linking to the filtered list. One column below 768 pixels, three at 1440.
- **Format page.** Route `/catalog/mtg/rules-support/:format`, name `rules-support-format`. The counts, the two blocker groups (capability blockers with their rule numbers), a `nav` "Card status" whose links set `status` and mark the current one with `aria-current`, a removable blocker chip, the card list (names link to the detail route; verified cards are labelled), and the catalog's pagination control. `status`, `blocker`, and `page` are router URL state.
- **Percentages.** `Intl.NumberFormat` in the user's locale, one decimal place; "<0.1%" for a nonzero share that rounds to 0.0; ">99.9%" for a share short of all cards that rounds to 100.0; a dash for a format with no legal cards.
- **States.** Loading (while the request waits for a build, the loading text says the counts are being prepared), results, empty, not found, invalid filter (a `400` shows a message with a link that clears the filter), the three catalog states through `CatalogProblem`, rules support unavailable (a fixed message per reason: rebuild the image for `manifest_version_mismatch`; check `Catalog:SeedDirectory` for `manifest_missing` and `manifest_malformed`; try again later for `snapshot_failed`, with a retry button), and an unexpected error with retry.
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

- the read model's internal interface, `IRulesSupportReads`, which exposes the snapshot's per-card keywords, legal formats, decisions, and effective tiers, awaiting the same shared build;
- the label table and the embedded taxonomy reader, both in `Catalog`.

This change computes no per-capability or per-keyword counts (orchestrator decision); the glossary derives what it needs from the per-card data and publishes it through its own contract.

The glossary decides whether to expose capability definitions or rule text; this change does neither.

### Decision 11: Tests

- **Library (slice A):**
  - the parsed row's face reasons equal the committed manifest's for a sample covering every reason code present, a multi-face card, and a card-level reason on face 0;
  - `PublicSurface.txt`; `SupportManifestTests` and the walks pass unchanged.
- **Server unit (`tests/Grimoire.Server.Tests/Catalog/**`):**
  - availability mapping for each of 4a's loader states;
  - the committed manifest loads as `available`, and every capability it names is in the embedded taxonomy;
  - label totality over the three published sets, and the characteristic-prefix labels;
  - per-card status for each decision of Decision 2, with cards built through `SupportManifestRows.FromCompilation`, including a verified card, a covered card with `verified_pin_mismatch`, and a covered card with a catalog blocker; `not_assessed_reason` from the stored Commander legality when the facts' legalities are withheld; blockers of Decision 4, deduplicated across faces, in their two groups, including a `keyword:` key for an unknown keyword, one `capability:` key per capability a table keyword names, and a `reason:` key from the decision's unsupported reason when no other key applies;
  - snapshot aggregation over fixture cards: a multi-face card counted once, `restricted` legal, `banned` and an omitted format not legal, a card legal nowhere not read, verified counted as covered and as verified, a catalog-blocked card not covered, ranking ties within each group, list order, and each list entry's first three blockers in key order;
  - snapshot lifecycle: the web host starts one background build after the manifest loads without delaying readiness, and other roles start none; concurrent requests share the one build in flight; a waiter that observed a newer import than the finished build's waits for the next build; the snapshot and any remembered failure are keyed by the import identifier the build's transaction read; a cancelled request leaves the build running; a failed build is remembered, answers without a new build until its backoff expires, backs off further on a second failure, and resets on a new identifier; a `42501` failure answers catalog-unavailable and a different failure `snapshot_failed`;
  - parameter binding: `blocker` length cap, each known kind including `keyword`, unknown kind, empty code, with and without `status`.
- **Agreement:** for fixture cards that are verified, covered, covered with a catalog blocker, not supported, stale, and not assessed, the card support route reports covered or verified exactly when `ICardCapabilitySupport` grants the card in a bundle built from the same facts.
- **Integration (`tests/Grimoire.Server.IntegrationTests`):**
  - the `Catalog` facts mapping held equal to `DeckCatalogCardFactsMapping`;
  - a card whose legalities `ICatalogDeckCards` withholds gets the same badge from the route as its grant in a playtest bundle built through `PlaytestAdapter`'s facts;
  - for each operation, identical representations on both transports, with the display dates following the saved locale;
  - `403` with `required_scopes` without `catalog:read`; `401` for a session cookie on a bearer route and a bearer token on a browser route;
  - `503` catalog-unavailable for `absent`, `incompatible`, and `not_ready`, and for a `42501` during a snapshot build; `503` for each manifest reason through a misconfigured seed directory, in a test host that replaces the integration host's default in-memory walk-fixture manifest with the real `Catalog` loader; `503` with `snapshot_failed` after an injected non-permission build failure, as `errors.reason` on the bearer transport and the Problem Details `reason` member on the browser transport;
  - `400` for malformed identifier, status, and blocker; `404` for unknown format and card;
  - literal routes beat the fallback; statement capture shows only reads.
- **Contract:** both OpenAPI documents and the generated schema regenerate byte-identically; the public document lists the four bearer operations under `catalog:read` and no browser operation; the public-surface enumeration matches "Bounded Public REST Surface".
- **Stack script (`scripts/stack/stack.mjs`):** the anonymous browser-route check and the tokenless public-route check gain the four new routes of each transport; `scripts/stack/stack.test.mjs` covers the added paths.
- **Frontend unit (Vitest):** adapter outcomes; percentage edges; the badge's three texts; the region's states, placement on a release-pending card, and reason ids; the overview and format views' states, the two blocker lists, links, and URL state; the navigation link.
- **End to end (Playwright, release mode):** cards with each tier. The deck catalog supplement already holds walk-fixture cards (Command Tower, Arcane Signet, the basic lands), which 4a makes `verified`, and commanders that are `not_supported`. Task 6.5 checks which of them the committed manifest reports `current`; a new e2e-only supplement, `tests/Fixtures/catalog/rules-support.supplement.sql`, loaded by `src/frontend/e2e/support/stack.ts` after the deck catalog supplement, adds byte-for-byte seed copies only for a `covered` card and for any tier with no current card. It leaves `tests/Fixtures/catalog/catalog.v1.data.sql`, which the .NET PostgreSQL tests share, untouched. Journeys: open each detail and read the badge and region; open Rules Support from the navigation, open a format, filter by status and blocker, open a card, refresh, go back. The accessibility matrix adds the overview, the format page, and the detail region at 390 and 1440 pixels in light and dark schemes, plus the unavailable state through route interception.

### Decision 12: Slices And Review Gates

One contributor writes at a time and the orchestrator commits. Slice E may start once slice D's contract is committed. Because this change grants no support, the owner may run it beside 4b with disjoint ownership (4a's Decision 13); the orchestrator then owns the shared ledgers and commits.

| Slice | Content | Gate |
| --- | --- | --- |
| A | Face reasons on the parsed manifest row | implementation review |
| B | Availability mapping, taxonomy embedding, labels, per-card read, facts mapping | implementation review |
| C | Snapshot builder, lifecycle, failure backoff, diagnostic events, budgets measured | implementation review |
| D | Routes on both transports, problem types, OpenAPI documents, generated schema, stack checks, integration and contract tests | implementation review |
| E | Vue region, badge, navigation, overview, format page, e2e supplement, unit and end-to-end tests | implementation review |
| F | Documentation, evidence, `pnpm validate` | implementation and evidence review |

Each slice is independently valid; the app shows nothing new until slice D.

### Decision 13: Diagnostics And Documentation

**Events**, in a new catalog sub-block 1510–1519, after 4a's support sub-block 1500–1509, declared in a new `DiagnosticEvents.CatalogRulesSupport.cs` with its sub-block bounds in `DiagnosticEvents.Operations.cs`:

| Id | Name | Level | Fields |
| --- | --- | --- | --- |
| 1510 | `CatalogRulesSupportSnapshotBuilt` | Information | import id, card count, elapsed time |
| 1511 | `CatalogRulesSupportSnapshotFailed` | Error | import id, failure count, backoff, outcome token, elapsed time |

No card data, card identifier, filter, or Oracle text. 4a's loader owns the manifest events 1500 and 1501, and 4a's `delivery-and-operability` delta adds them to "Structured Redacted Local Diagnostics". This change archives after 4a, so its delta copies 4a's delta text of that requirement word for word and appends only one sentence, for the 1510–1519 snapshot sub-block, to the catalog bullet, and one scenario at the end. Task 1.2 re-diffs it against 4a's synced text.

**Documents:**

- `README.md`: the Rules Support page and badge in the feature list, and the four bearer operations in the API list.
- `docs/architecture.md`: the Catalog paragraph (the support read model, routes, snapshot), and the image paragraph (the embedded taxonomy).
- `docs/development/development.md`: regenerating the manifest changes what the app shows; how to see the page locally; the support-unavailable reasons.
- `docs/operations/operations.md`: what each support-unavailable reason means and its fix, and the two events in the catalog event table.
- `scripts/rules-coverage/README.md`: a taxonomy edit reaches the app on the next image build.

## Risks / Trade-offs

- **A confident wrong reading.** A covered card can still have been misread by the parser (roadmap area 10). The region shows the outcome and parser version; 5a will show what was read.
- **Not-assessed share outside Commander.** About 700 cards in each of three formats; shown as its own count.
- **Stored legalities in format counts (deliberate).** Format membership uses stored legalities, including for release-pending cards whose detail page withholds legality. The counts describe the catalog's cards by format, as the coverage report does; withholding would drop preview cards from every format and make the counts depend on the date.
- **Stale after a refresh.** Under 4a's staleness rule only a change to a card's face count, text, tree, outcome, or records makes it stale; legality changes and withheld legalities do not. A live refresh that rewords cards (errata, new previews) makes those cards `stale` until a seed refresh regenerates the manifest, which matches what playtests grant. Task 7.3 records the stale counts of a refreshed catalog.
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

## Implementation Evidence

Not started. Task 7.4 records here the roadmap's area 15 per-change evidence items 1 to 8 (estimate 8, structural), the actual points, and the commit count, which `add-mechanic-glossary`'s checkpoint 3 reads.
