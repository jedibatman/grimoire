## MODIFIED Requirements

### Requirement: Compact Target Validation Gate
The repository SHALL provide one documented validation command that runs .NET formatting, build, unit, integration, and architecture tests; frontend lint, typecheck, unit, component, generated-contract, and bundle-budget checks; release-mode Playwright accessibility and responsive smoke checks; target image construction; and a clean-volume start and verification of the target Compose stack. CI SHALL run the same logical gate without requiring a hosted service.

The command SHALL print each step's elapsed time and a closing summary of every step's outcome and time, whether the gate passes or fails, and, whenever the .NET test step ran and wrote its reports, SHALL report each test assembly's test, failure, and skip counts and its slowest collections with their times. After a shared serial prefix that restores tools, checks formatting, builds, and publishes the release the browser tests use, the command MAY run groups of steps that share no build output, port, or Compose project concurrently. Each concurrent group SHALL write its own log, and the command SHALL fail when any group fails, naming the failed group and its log. Speeding up a test harness MUST NOT remove, skip, or narrow a check: the same tests run with the same assertions, and only scheduling, isolation between tests (such as a separate container, a lock, or raised limits on a test server whose limit no test there checks), how tests connect to disposable test databases (such as connection pooling), and the durability of disposable test databases may change.

#### Scenario: Validate a correct target slice
- **WHEN** the complete target validation command runs with Docker available
- **THEN** every backend, database, frontend, browser, accessibility, contract, budget, and image check passes using local resources

#### Scenario: Reject generated drift
- **WHEN** source changes make the committed OpenAPI or generated browser contract stale
- **THEN** validation fails and identifies the artifact that must be regenerated

#### Scenario: Verify a clean started stack
- **WHEN** validation starts the target stack on a clean volume and runs its stack verification
- **THEN** readiness reports catalog state `not_ready`, the worker service is running, no `inspect-legacy` command exists, and the Phoenix volume is unchanged

#### Scenario: Report where the time went
- **WHEN** the validation command finishes, passing or failing
- **THEN** it has printed the elapsed time and outcome of every step that ran
- **AND** when the .NET test step ran and wrote its reports, it has printed each test assembly's test, failure, and skip counts and the slowest collections with their times

#### Scenario: Fail on any concurrent group
- **WHEN** one concurrent group fails while the others pass
- **THEN** the command exits non-zero, names the failed group, and points to that group's log and its last lines

#### Scenario: Keep the proof while speeding up
- **WHEN** a change makes the gate faster by changing test scheduling, isolation, connections to disposable test databases, or disposable-database durability
- **THEN** the gate runs the same tests with the same assertions as before, with no new skips, and the Compose stack's database keeps its durable settings
