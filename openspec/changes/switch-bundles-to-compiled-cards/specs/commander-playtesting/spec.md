## MODIFIED Requirements

### Requirement: Playtest Readiness Inputs And Snapshot Adapter
Starting a session SHALL load the four constructions, their card facts, the latest completed ruleset, the latest completed Commander banlist snapshot with its entries, and the Commander catalog readiness flag once each, and readiness and the snapshot bundle MUST both be built from those values. Card facts MUST come from the Catalog deck card facts contract, so a card whose legalities that contract withholds is validated without them. The latest completed ruleset MUST be chosen by `ingested_at` and then `inserted_at`, both descending. Each deck MUST be validated through the explicit-input form of the published Decks Commander validation contract with its loaded construction and card facts, no banlist snapshot, and the loaded readiness flag, and the banlist violation blockers MUST come from the loaded banlist entries, so a ban is reported once. The readiness preview MUST evaluate the same inputs and reserve nothing. The adapter MUST map `p1` to the human deck and `p2` to `p4` to the opponents in request order, start every seat at 40 life, place commanders in their deck's commander order, build each library from positive-quantity mainboard copies only, sort the catalog snapshots by case-folded name and then identifier, build the capability bundle from the loaded card facts and the process's support manifest through the rules library's compiled grants at the Unix epoch, so the bundle's capability version is its digest version and no fixed version is named, and carry the ruleset and banlist manifests, including an absent manifest, with the AI policy version `playtester-ai-policy-v2` and the catalog version `deck-playtest-catalog-v1`. The seed of a started session MUST be 128 random bits from a cryptographic random source, and no request field MAY choose it.

#### Scenario: Start a ready table
- **WHEN** the owner starts with three valid opponents and a ready table
- **THEN** each input is loaded once, readiness and the bundle use the same values, and the response is `201` with the `p1` view

#### Scenario: Start a blocked table
- **WHEN** a start's readiness reports any table or deck blocker
- **THEN** it answers `422` `playtest-not-ready` with the grouped readiness report and creates no session

#### Scenario: Edit only a sideboard
- **WHEN** the owner changes only the sideboard or maybeboard of a selected deck mid-session
- **THEN** the deck fingerprint is unchanged and the next action is not stale

#### Scenario: Validate a card with withheld legality
- **WHEN** a selected deck holds a card whose legalities the Catalog deck card facts contract withholds
- **THEN** its validation reports that card's Commander legality as unavailable, as Commander validation does for an empty legality map, and does not report a legality error for it

#### Scenario: Start with a card the manifest no longer matches
- **WHEN** a selected deck holds a card whose current catalog facts differ from its support manifest row
- **THEN** the bundle marks that card unsupported with the stale-manifest reason, and readiness reports it as it reports any unsupported card
