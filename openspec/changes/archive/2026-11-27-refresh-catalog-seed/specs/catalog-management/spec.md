## MODIFIED Requirements

### Requirement: Reproducible Local Catalog Seed
The system SHALL provide a committed local MTG bootstrap bundle containing the full valid `default_cards` seed, Scryfall set metadata, symbology metadata, and a manifest containing dataset selection, generation time, source provenance, counts, and set digest. Bootstrap MUST be reproducible without a live Scryfall request and MUST use the committed bundle rather than historical download caches. When the latest completed import is a seed, bootstrap MUST compare the committed card and set source identity and full selection before deciding whether to replace the catalog. When the latest completed import is any `full_default_cards` snapshot, bootstrap SHALL return a no-op without comparing that snapshot's provenance to the committed seed. The committed seed is a dated recovery baseline and MUST NOT be presented as proof that the database matches the latest Scryfall publication. The committed bundle MUST import with no skipped cards and no warning summary, and that import's set, Oracle, print, and standard-family print counts MUST equal the manifest's.

#### Scenario: An empty catalog is bootstrapped offline
- **WHEN** the database is empty and the committed seed bundle is available without network access
- **THEN** the system imports the bundle's valid concepts, prints, and sets and supplies `full_default_cards` selection provenance for catalog readiness

#### Scenario: The same committed seed is applied again
- **WHEN** the latest completed import is a seed whose compared card and set source identity and full selection match the committed bundle
- **THEN** bootstrap returns a no-op without rebuilding catalog rows

#### Scenario: A full snapshot is already completed
- **WHEN** the latest completed import is a snapshot selected as `full_default_cards`
- **THEN** bootstrap returns a no-op without comparing that snapshot's provenance to the committed seed

#### Scenario: The committed seed differs from the latest completed seed
- **WHEN** the latest completed import is a seed and a compared card or set provenance field or the selection differs
- **THEN** the system reimports the committed bundle rather than treating stale metadata as current

#### Scenario: A new committed seed is generated
- **WHEN** an operator refreshes the seed from Scryfall or supplies only a replacement card snapshot file
- **THEN** the system sorts the payloads and independently promotes replacement card, set, symbology, and manifest artifacts; no all-artifact atomicity is guaranteed, and a card-only source refresh still requires current Scryfall set and symbology metadata

#### Scenario: The committed bundle is replaced
- **WHEN** a change replaces the committed bundle
- **THEN** the new bundle imports with no skipped cards and no warning summary, and the import's set, Oracle, print, and standard-family print counts equal its manifest's

#### Scenario: An arbitrary runtime seed file is requested
- **WHEN** a seed import is requested through the supported source-selection interface with an arbitrary card-file override
- **THEN** the system rejects that override, while the bootstrap operation itself always reads the committed bundle

