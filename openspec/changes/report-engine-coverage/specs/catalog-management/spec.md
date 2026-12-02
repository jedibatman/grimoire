## ADDED Requirements

### Requirement: Card Rules Support Read Model
The `Catalog` feature SHALL report each stored Oracle card's rules support from the committed support manifest of `mtg-rules-capabilities` "Card Support Tiers From Parser And Engine Coverage", read from the seed bundle in `Catalog:SeedDirectory`, and SHALL aggregate it by format.

- **One loader.** The read model SHALL obtain the parsed manifest only through the `Catalog` contract that holds the server's one parsed copy, the same one the capability bundle builder of `mtg-rules-capabilities` "Validated Compiled Capability Grants" uses, and SHALL NOT read the file itself. Rules support SHALL be unavailable, with a fixed reason, when that contract reports the file missing (`manifest_missing`), unparseable or in a format the library does not read (`manifest_malformed`), or built by another parser version or grammar digest (`manifest_version_mismatch`). While it is unavailable, every rules support read SHALL return the rules-support-unavailable outcome with that reason.
- **Per card.** A card's status SHALL come from the rules library's published per-card support decision, the one its capability bundle builder applies: the `SupportManifest.Assess` result together with the catalog blocker the library's card snapshot normalizer reports. A card SHALL count as covered exactly when that decision grants it; its tier is then the row's tier, `covered` or `verified`. Every other card has the tier `not_supported`, including a `current` card whose row records `covered` or `verified` but whose card facts have a catalog blocker. A `not_assessed` card's reason is `not_commander_legal` when its stored Commander legality is not `legal`, and otherwise `not_in_seed`, read from the stored legality even when the card's facts withhold legalities. Tier reasons and face reasons SHALL be reported only for a `current` card, and the catalog blocker and blockers only for a `current` card that is not granted. The per-card read SHALL pass the library the same card facts the playtest adapter passes, withheld legalities included.
- **Counting.** Every count SHALL count Oracle cards, never faces. A card's reasons SHALL be the union of its faces' reasons. A manifest row whose Oracle ID is not stored SHALL be ignored.
- **Formats.** The formats SHALL be the thirteen of the catalog's legality list, in its order. A card is legal in a format when its stored status there is `legal` or `restricted`; a card legal in no format SHALL appear in no count. For each format the model SHALL report the legal cards and, among them, the covered, current not-supported, stale, and not-assessed cards, which together equal the legal cards, and the verified cards, which are a subset of the covered cards.
- **Blockers.** Each current card that is not granted SHALL have the distinct blocker keys its reasons produce: one `capability:<id>` for each capability a face reason names; `keyword:<name>` for a face reason whose detail is `keyword:<name>`, which then gives no `reason:` key; `production:<id>` for a `template_untested` tier reason; `characteristic:<detail>` for a `characteristic_not_modeled` face reason without a capability; `catalog:<code>` for its catalog blocker; `reason:<code>` for any other face reason or a tier reason other than `not_complete`, which is never a key; and, when none of these applies, `reason:<code>` for the decision's unsupported reason, so every such card has at least one key. Capability keys and all other keys SHALL be ranked as two separate groups; within each, a format's blockers SHALL rank by the number of its current, not-granted legal cards that have the key, descending, then by key in ordinal order.
- **Per-card data.** The snapshot SHALL keep, for internal callers in `Catalog` and not on any route, each read card's stored keywords, legal formats, decision, and effective tier.
- **Card lists.** For each format and status the model SHALL list the cards ordered by invariant-lowercased name compared ordinally, then Oracle ID, and each entry SHALL carry its first three blocker keys in ordinal key order.
- **Labels.** Every tier reason code, compilation reason code, and capability unsupported reason code in the rules library's published sets SHALL have one plain-language label, and every capability named by the manifest SHALL have its name from the committed capability taxonomy compiled into the server. A test SHALL fail when a code lacks a label or a named capability lacks a taxonomy entry.
- **Text.** The model SHALL return Oracle text only as the excerpt of a current card's span reason, cut from the stored Oracle text of that face, and SHALL return capability rules only as rule numbers.
- **Snapshot.** The per-format figures SHALL come from one immutable snapshot built from one consistent read of every stored Oracle card legal in at least one format, keyed by the latest completed catalog import identifier that same read observed. At most one build SHALL run at a time. In the web host, unless startup builds are turned off by configuration, a build SHALL start in the background once the manifest has loaded at startup and is available and the catalog is `available`, without delaying startup or readiness; no other role SHALL build one. A read that observes a newer import than the snapshot's SHALL wait for the build in flight, starting one if none runs, and SHALL accept a snapshot whose import completed no earlier than the one it observed; cancelling the read SHALL NOT cancel the build, a host shutdown SHALL cancel it without recording a failure, and a snapshot of an older import than the one observed SHALL NOT be served. A failed build SHALL be remembered against the import identifier its read observed, or, when it fails before that read, against the identifier observed by the request or startup service that started it: until a backoff that starts at 30 seconds and doubles with each further failure, up to 15 minutes, reads for that identifier SHALL return the remembered outcome without starting a build. A permission failure SHALL return the catalog-unavailable outcome as any catalog read does, and any other failure the rules-support-unavailable outcome with reason `snapshot_failed`. A card's own support read SHALL NOT wait for a snapshot.
- **Diagnostic only.** Reading the manifest and building the snapshot MUST NOT write any row and MUST NOT change any card's support, tier, catalog data, deck, or rules state.

#### Scenario: A covered card is read
- **WHEN** a stored card's manifest row records `covered`, the support check reports it `current`, and the per-card decision grants it
- **THEN** the card's support is `covered` and `current`, with no blockers

#### Scenario: A verified card is read
- **WHEN** a stored card's manifest row records `verified`, the support check reports it `current`, and the per-card decision grants it
- **THEN** the card's support is `verified` and `current`, and every format where it is legal counts it as covered and as verified

#### Scenario: A card has a catalog blocker
- **WHEN** a current card's stored facts have no type line, so its row records `not_supported` with outcome `failed`
- **THEN** the card's support is `not_supported` with the catalog blocker `missing_type_line` and the blocker `catalog:missing_type_line`, and no format counts it as covered

#### Scenario: A card is blocked by a capability
- **WHEN** a current card's row records `not_supported` with a `not_lowerable` face reason naming `cap.trample`
- **THEN** the card's support lists that reason with the capability's taxonomy name and the blocker `capability:cap.trample`

#### Scenario: The catalog changed after the manifest was generated
- **WHEN** a refresh changed a fact the compiler reads for a card, so the support check reports it `stale`
- **THEN** the card is `stale` and `not_supported`, and no reasons or blockers are reported for it

#### Scenario: A card is not in the manifest
- **WHEN** a stored card that is legal in Historic but not in Commander has no manifest row
- **THEN** the card is `not_assessed` with reason `not_commander_legal`, and Historic counts it as legal and not assessed

#### Scenario: A card has a keyword the engine cannot run
- **WHEN** a current card's face reason is `not_lowerable` with detail `keyword:devoid` and no capability
- **THEN** the card's blockers include `keyword:devoid` and not `reason:not_lowerable`

#### Scenario: A preview card has no manifest row
- **WHEN** a card whose legalities the deck facts withhold has no manifest row and its stored Commander legality is `legal`
- **THEN** the card is `not_assessed` with reason `not_in_seed`

#### Scenario: A double-faced card is counted
- **WHEN** a current, not-supported card's two faces both carry a reason naming the same capability
- **THEN** every format count includes the card once, and the capability's blocker count includes it once

#### Scenario: A restricted card is counted
- **WHEN** a card's stored Vintage status is `restricted`
- **THEN** Vintage counts the card as legal

#### Scenario: The manifest was built by another grammar
- **WHEN** the manifest header names a parser version or grammar digest other than the running library's
- **THEN** every rules support read returns the rules-support-unavailable outcome with reason `manifest_version_mismatch`, and no capability bundle grants support to any card

#### Scenario: One loader serves every feature
- **WHEN** the card support route and a playtest bundle build both need the manifest in one process
- **THEN** both use the one parsed manifest `Catalog` holds, and the file is read once

#### Scenario: Withheld legalities do not change the badge
- **WHEN** a card's legalities are withheld because its release is unsettled
- **THEN** its rules support equals its grant in a playtest bundle built from the same facts

#### Scenario: The support read agrees with a bundle
- **WHEN** a card's support is read and a capability bundle is built from the same facts and manifest
- **THEN** the card is reported covered or verified exactly when the bundle grants it support

#### Scenario: A catalog import completes
- **WHEN** concurrent format reads observe a latest completed import identifier other than the snapshot's
- **THEN** one build starts, every read waits for it and is answered from the new snapshot, and a read cancelled while waiting leaves the build running

#### Scenario: A snapshot build keeps failing
- **WHEN** the build for an import identifier fails, and a read for the same identifier arrives before the backoff expires
- **THEN** the read returns rules-support-unavailable with reason `snapshot_failed` at once and starts no build, and the next build after the backoff, if it fails again, doubles the backoff

#### Scenario: Reading support changes nothing
- **WHEN** the manifest is loaded and a snapshot is built
- **THEN** no row is written, and every card's support in a later capability bundle is unchanged
