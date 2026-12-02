## MODIFIED Requirements

### Requirement: Seed Bootstrap And Symbology Refresh
The system SHALL always bootstrap from the committed seed bundle. `Catalog:SeedDirectory` only selects where the copy of that bundle lives: on the host it defaults to the repository's `src/catalog-seed/mtg`, and in the image it defaults to `/app/catalog-seed/mtg`, which the image copies from that directory. The application MUST only read the bundle at runtime and MUST NOT write it. The browser playtest test servers alone MAY set `Catalog:SeedDirectory` to a test fixture directory that holds only a rules support manifest ("Card Support Tiers From Parser And Engine Coverage"). They never bootstrap or refresh from it, and the build's symbology check still compares the embedded copy with the committed bundle. The image and production configuration MUST NOT name such a directory.

- **Bootstrap.** The `catalog-bootstrap` mode MUST import the bundle inline through the catalog ingestion path, under the catalog write lock and as the web role, and MUST write no job row. It returns a no-op when the latest completed import is any `full_default_cards` snapshot, or when it is a seed whose compared card and set provenance and selection match the bundle. `--force` MUST reimport in either case. The mode exits `0` after an import or a no-op and `1` on failure.
- **Seed refresh as a job.** A seed refresh requested from the operator console MUST enqueue `catalog.refresh` with `source_kind` `seed`, which the worker runs through the same path with the same no-op rules. A seed request that carries a card or set file override MUST be rejected.
- **Seed regeneration.** The `catalog-seed-refresh` host command MUST run without a database. It requires `--output <dir>` and accepts `--from-file`. It fetches Scryfall `default_cards` (unless a card file is given), `/sets`, and `/symbology`. It sorts cards in descending order of the seed sort key (release date, set type, set code, collector number, name, then print identifier, with fixed defaults for missing values, compared ordinally). It writes the gzipped card seed, `sets_seed.json`, `symbology_seed.json`, and the manifest, each to a temporary file that is then renamed, with the manifest last. Each artifact is promoted on its own, and no all-artifact atomicity is promised. The generation time, and the set update time when the response carries none, MUST come from the application clock. For the same clock and the same response bodies and headers, the output MUST be byte-for-byte identical across runs.
- **Symbology copy.** With `--update-symbology-copy`, the command MUST also rewrite the embedded `symbology.v1.json` from the new bundle's symbology. The build MUST fail unless the embedded copy is byte-equal to the `symbology_seed.json` of the bundle the application reads, so a refreshed copy travels with its bundle.

#### Scenario: An empty catalog is bootstrapped
- **WHEN** an operator runs `catalog-bootstrap` against a database with no completed import and no network access
- **THEN** the application imports the configured bundle inline, records a completed seed import with `full_default_cards` selection, creates no job row, and exits `0`

#### Scenario: Bootstrap finds a completed snapshot
- **WHEN** an operator runs `catalog-bootstrap` without `--force` and the latest completed import is a `full_default_cards` snapshot
- **THEN** the application returns a no-op without comparing provenance, records no audit, and exits `0`

#### Scenario: Bootstrap is forced over a matching seed
- **WHEN** an operator runs `catalog-bootstrap --force` and the latest completed import is a seed matching the bundle
- **THEN** the application reimports the bundle instead of returning a no-op

#### Scenario: An administrator queues a seed refresh
- **WHEN** an administrator queues a seed refresh from the operator console
- **THEN** the application persists a `catalog.refresh` job with `source_kind` `seed`, and the worker, not the web process, runs the seed import with the bootstrap no-op rules

#### Scenario: A seed is regenerated twice from the same input
- **WHEN** an operator runs `catalog-seed-refresh --output <dir>` twice with the same clock against the same Scryfall responses and headers
- **THEN** both runs write byte-identical card seed, set, symbology, and manifest files, with cards in descending seed sort-key order and the manifest written last

#### Scenario: A browser playtest test server reads a fixture support manifest
- **WHEN** a browser playtest test server starts with `Catalog:SeedDirectory` set to the fixture directory that holds only a support manifest
- **THEN** it reads that support manifest, reads no other seed file in web mode, and serves its playtest routes; no image or production configuration names that directory

#### Scenario: Seed regeneration updates the symbology copy
- **WHEN** an operator runs `catalog-seed-refresh` with `--update-symbology-copy`
- **THEN** the embedded `symbology.v1.json` is rewritten from the new bundle's `symbology_seed.json`, and the build check compares the embedded copy with the bundle the application reads
