## ADDED Requirements

### Requirement: Repo-grounded engine assessment
The analysis SHALL assess the rules library at one pinned commit and SHALL cover the state model, stack and priority, turn structure, continuous effects and layers, replacement and prevention, triggered abilities, mana, combat, zones, player choices, the capability and support model, format and variant modeling, determinism, replay and engine versioning, the public surface, and performance. Every factual claim about the library SHALL cite a repository-relative file path with a line or member at the pinned commit. The assessment SHALL measure the performance budgets with the repository's explicit performance command, and SHALL end with a ranked list of strain points, each naming the growth dimension that triggers it and the files a new mechanic, card, or format must touch.

#### Scenario: A claim about the library is made
- **WHEN** the assessment states how the library behaves or where a subsystem lives
- **THEN** the statement cites a file and line or member at the pinned commit, or says plainly that the subsystem is absent

#### Scenario: An input change lands during the analysis
- **WHEN** `close-commander-playtest-gaps` or `surface-card-interactions` merges into the integration branch before the assessment is reviewed
- **THEN** the assessment re-pins to the newer commit for the sections that change touches and records both commits

### Requirement: Open-source engines inform but never supply
The analysis SHALL study open-source Magic engines and public descriptions of closed engines for insight only. It SHALL record each project's license from its own repository, its activity, and the dimensions compared. It SHALL NOT copy, translate, or vendor any code, card script, grammar file, or data file from those projects, SHALL NOT add any third-party package, project reference, submodule, or tool to the repository, and SHALL NOT propose any of them as a runtime, build, or test dependency or as a test oracle. Descriptions SHALL be in the analysis's own words, with any quotation under 15 words and attributed.

#### Scenario: A project's design is compared
- **WHEN** the comparison describes how a project models layers, triggers, replacement effects, card definitions, formats, or coverage tracking
- **THEN** it describes the approach in its own words, cites the project's files or public documents by link, and records the project's license

#### Scenario: The change is checked for borrowed material
- **WHEN** the implementation reviewer inspects the change's diff
- **THEN** it finds no third-party code, card script, or data file, and no change to any package manifest, lockfile, project file, or submodule

### Requirement: Validated staple source
Before the seed's `edhrec_rank` is used to rank capability work, the analysis SHALL compare it with EDHREC's published Commander staple lists using the measures and thresholds in the design, which require both set agreement and rank correlation, and SHALL record the result and when its cutoffs were chosen. The EDHREC sample SHALL be collected from the four public pages the design names (top cards, top commanders, top lands, and top mana rocks), each read once in a browser with page-text extraction, with no script, crawler, direct endpoint call, or reading of background responses, stopping at once if the site blocks the reader, and SHALL be kept outside Git; the repository SHALL hold only the source URLs, the access date, the time window, the sample size, the sample file's digest, the derived statistics, and at most 20 named cards discussed as examples. If no rank variant passes, ranking SHALL stop until the owner decides how to proceed.

#### Scenario: The seed rank passes the gate
- **WHEN** a rank variant meets the design's recall and correlation thresholds against the EDHREC sample
- **THEN** the analysis records every measure and the owner's acknowledgment and uses that variant for the ranked list

#### Scenario: No variant passes the gate
- **WHEN** every rank variant misses a threshold
- **THEN** the analysis records the statistics, presents the owner's options, and produces no ranked list until the owner decides

### Requirement: Reproducible staple coverage ranking
The analysis SHALL define the Commander staple universe, the staple list, a closed taxonomy of engine capabilities with prerequisites, a fixed effort scale, and the ranking procedure, and SHALL publish the first ranked list for the top 300 Commander staples. A script committed with the analysis SHALL compute the staple list and the ranking from pinned inputs: the seed bundle's digest and manifest, the library commit, the accepted rank variant, the coverage report's digest and capability version, a committed support extract for the staples, the capability taxonomy, and the card-to-capability mapping. The script SHALL refuse inputs whose digests differ from the pinned values. Running it twice on the same inputs SHALL produce byte-identical output. Every staple SHALL map to the capabilities it needs or be marked supported today, and a second reviewer SHALL check a sample of the mapping and the final taxonomy.

#### Scenario: The ranked list is regenerated
- **WHEN** the script runs twice on the same pinned inputs
- **THEN** both outputs have the same SHA-256

#### Scenario: An input has changed
- **WHEN** an input's digest differs from its pinned value
- **THEN** the script refuses to rank and names the input

#### Scenario: A capability needs another first
- **WHEN** a capability's prerequisites are not yet in place
- **THEN** the ranking scores it together with its unmet prerequisites, so its effort includes theirs exactly once

### Requirement: Sequenced target architecture
The analysis SHALL recommend a target architecture, including how formats and variants are modeled, and SHALL sequence it as follow-up changes, each small enough to be its own bounded OpenSpec change. Each follow-up SHALL name its scope, prerequisites, the main-spec requirements it would add or modify, its effect on the engine version and on the playtester's seeded walks, the staples it unlocks from the ranked list, its estimated effort, and its relation to `surface-card-interactions` and `close-commander-playtest-gaps`. The recommendation SHALL keep the library pure and deterministic, keep replay bound to the snapshot bundle digest, keep rules failures as closed typed outcomes, and never infer support from Oracle text, a family name, or registry membership alone. The owner SHALL accept or reject decision record 0005 before the change archives; an accepted record is written as `Accepted` and `Not current`.

#### Scenario: A follow-up change is listed
- **WHEN** the roadmap lists a follow-up change
- **THEN** the entry names its scope, prerequisites, affected main-spec requirements, engine-version effect, staples unlocked, effort, and relation to the active changes

#### Scenario: A recommendation would weaken a library invariant
- **WHEN** a recommended design would add a clock, randomness, I/O, an unversioned behavior change, an untyped rules failure, or support inferred from text
- **THEN** the recommendation is revised or records the owner's explicit acceptance of the trade-off

### Requirement: Analysis-only write scope
The change SHALL write only its own directory, `docs/decisions/0005-rules-engine-architecture-direction.md`, and `docs/decisions/decision-index.md`. Its deliverables SHALL reference Comprehensive Rules by rule number only and SHALL contain no verbatim rules text, as decision record 0002 requires. Its data inputs SHALL be only the committed seed, the owner's ignored EDHREC sample, and reports from the disposable `grimoire-validate` Compose project; it SHALL never read or write the `grimoire-app` project.

#### Scenario: The archive is prepared
- **WHEN** the change is ready to archive
- **THEN** its diff against the merge base with `main` touches only the allowed paths, no deliverable contains rules body text, and it archives with `--skip-specs`
