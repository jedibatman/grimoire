## MODIFIED Requirements

### Requirement: Honest Implemented-State And Local-Topology Status
`README.md` and `docs/architecture.md` SHALL describe the applications the repository contains, the web application and the native iPhone app under `src/ios`: each one's runtime, its storage, its local topology or install path, and its implemented scope, in the application's own terms and without describing an earlier implementation. Documents SHALL state the local-only scope: no hosted environment, deployment pipeline, app store distribution, or external users; the iPhone app is installed only from Xcode with the owner's own signing; and CI validates without deploying. Accepted or planned work SHALL NOT be described as implemented; a capability that exists only as an approved or pending OpenSpec change SHALL be described as not implemented. A change that alters implemented behavior, topology, commands, recovery steps, or implemented scope SHALL update the owning current document in the same slice. Current documents SHALL describe host-local download caches as non-authoritative data that is refilled on demand from the provider's current bulk file, never as a bootstrap or recovery input.

#### Scenario: A capability is planned but not implemented
- **WHEN** a capability exists only as an approved or pending OpenSpec change
- **THEN** current documents describe it as not implemented and do not present its intended design as current behavior

#### Scenario: A change alters what the application implements
- **WHEN** an implementing slice changes a runtime surface, a command, the local topology, or the implemented scope
- **THEN** the owning README, architecture, development, or operations section is updated in the same slice

#### Scenario: A current document describes the catalog download cache
- **WHEN** a current document mentions the local Scryfall bulk-download cache
- **THEN** it states that the cache is not authoritative and is refilled on demand from the provider's current bulk file, and it does not present the cache as needed for bootstrap or recovery

#### Scenario: A reader asks what is running locally
- **WHEN** a reader opens `README.md`
- **THEN** it names the application's local origin, database, Compose project, and implemented scope without implying a hosted service

#### Scenario: A reader asks how the iPhone app runs
- **WHEN** a reader opens `README.md` or `docs/architecture.md`
- **THEN** they learn that the iPhone app lives under `src/ios`, is installed from Xcode with the owner's own signing, keeps its data on the phone, and which of its tools are built and which are not
