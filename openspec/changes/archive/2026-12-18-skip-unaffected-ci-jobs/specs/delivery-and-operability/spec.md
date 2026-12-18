## ADDED Requirements

### Requirement: CI Runs The Jobs A Change Can Affect
The `Validate` workflow SHALL classify each push and pull request by the files it changes before its heavy jobs run. A first job SHALL list the changed paths, a push against its `before` commit and a pull request against the first parent of the merge commit CI checks out, with renames listed under both paths, and SHALL set `heavy` to `false` only when the base was read, the list is not empty, and every path is a light path: a file under `openspec/`, or a Markdown file at the repository root or under `docs/`. In every other case, including a new branch, a base that cannot be read, a manual run, and any error, it SHALL set `heavy` to `true`. The heavy jobs (the .NET build and tests, the integration-test shards and their completeness check, the browser-test shards, and the image check) SHALL be skipped only when `heavy` is explicitly `false`. The OpenSpec governance job and the frontend job SHALL run on every push and pull request without waiting for the classification. A run for a push to `main` MUST NOT be cancelled or replaced by a later push, so each push's own changes are classified and, when heavy, tested in its own run. The workflow SHALL accept a manual run, which runs every job. A test run by `pnpm test:scripts` SHALL fail when a heavy job's sources, including its own steps in the workflow, name a light path outside a comment, unless its allow list names the file, the text, and the reason, and SHALL fail when the workflow's heavy jobs lose their dependency on the classification or their skip condition, or when the classification's output comes from anything but the classifier.

#### Scenario: A spec-only push
- **WHEN** a push to `main` changes only files under `openspec/` and Markdown files under `docs/`
- **THEN** the governance and frontend jobs run and the heavy jobs are skipped

#### Scenario: A push with one code file
- **WHEN** a push changes files under `openspec/` and one file under `src/backend/`
- **THEN** every job runs

#### Scenario: A path the light list does not name
- **WHEN** a push changes only a file outside every light path, such as the workflow, a lockfile, a file under `src/ios/`, or a new top-level folder
- **THEN** every job runs

#### Scenario: A file moved out of a light path
- **WHEN** a push renames a Markdown file from `docs/` to `src/frontend/`
- **THEN** every job runs

#### Scenario: A light push follows a code push
- **WHEN** a push that changes only light paths lands while the run for an earlier push that changed code is still going
- **THEN** the earlier run is not cancelled and runs every job

#### Scenario: No readable base
- **WHEN** a push's `before` commit is all zeros or cannot be fetched
- **THEN** every job runs

#### Scenario: The classification fails
- **WHEN** the classifying job fails or ends without setting `heavy`
- **THEN** every heavy job runs

#### Scenario: A manual run
- **WHEN** the owner starts the workflow by hand
- **THEN** every job runs

#### Scenario: A heavy job starts reading a light path
- **WHEN** a file under `tests/` or `src/backend/` names `openspec` as a path or a path segment, or a Markdown file, outside a comment, and the guard's allow list does not name it
- **THEN** `pnpm test:scripts` fails and names the file and the text

## MODIFIED Requirements

### Requirement: Compact Validation Gate
The repository SHALL provide one documented validation command, `pnpm validate`, that runs .NET formatting, build, unit, integration, and architecture tests; frontend lint, typecheck, unit, component, generated-contract, and bundle-budget checks; release-mode Playwright accessibility and responsive smoke checks; image construction; and a clean-volume start and verification of the Compose stack. The stack step and the restart gates SHALL run in the stack script's `validate` profile: Compose project `grimoire-validate`, volumes `grimoire-validate-pgdata` and `grimoire-validate-catalog-cache`, host ports web `4110` and database `55434`, and image `grimoire-validate:local`, which validation builds instead of `grimoire-app:local`. Validation MUST NOT stop, reset, migrate, or read the day-to-day `grimoire-app` project or its data, and in the `validate` profile the destructive guard MUST refuse any volume whose name begins with `grimoire-app-`. On every push and pull request that its classification does not mark light, and on every manual run, CI SHALL run the same logical gate without requiring a hosted service; on every push and pull request it SHALL run the governance and frontend checks (CI Runs The Jobs A Change Can Affect). CI MAY split a test assembly across parallel jobs, and SHALL then fail unless every test of that assembly runs in exactly one of them.

The command SHALL print each step's elapsed time and a closing summary of every step's outcome and time, whether the gate passes or fails, and, whenever the .NET test step ran and wrote its reports, SHALL report each test assembly's test, failure, and skip counts and its slowest collections with their times. After a shared prefix that restores tools, checks formatting, builds, and publishes the release the browser tests use, and within which steps that share no build output MAY run concurrently, the command MAY run groups of steps that share no build output, port, or Compose project concurrently. Each concurrent group SHALL write its own log, and the command SHALL fail when any group fails, naming the failed group and its log. Speeding up a test harness MUST NOT remove, skip, or narrow a check: every test that ran before still runs, with the same assertions, and only scheduling (including the order in which test collections start and which collection a test class belongs to), isolation between tests (such as a separate container, a lock, or raised limits on a test server whose limit no test there checks), how tests connect to disposable test databases (such as connection pooling, or replacing a disposable database container that failed to start or did not answer as PostgreSQL), and the durability of disposable test databases may change.

Every run that starts its first step SHALL append one record to a local run history that lies outside every working tree and is shared by the clone's worktrees, whether the run passes, fails, or is stopped by an interrupt or termination signal; a run killed outright leaves no record. The record SHALL hold the commit, branch, and worktree name; the start time and the load average at start; the outcome; each step's and group's time and the total; each test assembly's counts and time, its slowest collections with when each started and ended, and its failed tests; and the browser tests' counts, slowest specs, retries, and failed tests. Failing to read a report or write the record MUST NOT change the gate's outcome. The repository SHALL provide a command, `pnpm validate:history`, that reports recent runs, the trend of each group and step, regressions against a baseline built only from earlier passing runs that started under normal load, and the tests that failed in one run and passed in a later run of the same unchanged commit. The closing summary SHALL print one line, at most six in all and the largest first, for each group, step, or total that took well above its baseline when the run started under normal load, and SHALL say that the run is not compared when it started under heavy load.

#### Scenario: Validate a correct slice
- **WHEN** `pnpm validate` runs with Docker available
- **THEN** every backend, database, frontend, browser, accessibility, contract, budget, and image check passes using local resources

#### Scenario: Reject generated drift
- **WHEN** source changes make the committed OpenAPI or generated browser contract stale
- **THEN** validation fails and identifies the artifact that must be regenerated

#### Scenario: Verify a clean started stack
- **WHEN** validation starts the `grimoire-validate` project on clean volumes and runs its stack verification
- **THEN** readiness reports catalog state `not_ready`, the worker service is running, and no database inspection mode exists

#### Scenario: Validate while the application is running
- **WHEN** `pnpm validate` runs while the `grimoire-app` project is started and its database holds users
- **THEN** validation completes in `grimoire-validate`, and the `grimoire-app` containers, volumes, and data are unchanged

#### Scenario: Report where the time went
- **WHEN** the validation command finishes, passing or failing
- **THEN** it has printed the elapsed time and outcome of every step that ran
- **AND** when the .NET test step ran and wrote its reports, it has printed each test assembly's test, failure, and skip counts and the slowest collections with their times

#### Scenario: Fail on any concurrent group
- **WHEN** one concurrent group fails while the others pass
- **THEN** the command exits non-zero, names the failed group, and points to that group's log and its last lines

#### Scenario: Keep the proof while speeding up
- **WHEN** a change makes the gate faster by changing test scheduling, the order or collection in which tests run, isolation, connections to disposable test databases, or disposable-database durability
- **THEN** the gate runs every test it ran before, with the same assertions, and no new skips, and the Compose stack's database keeps its durable settings

#### Scenario: Split a test assembly in CI
- **WHEN** CI runs a test assembly as several parallel jobs
- **THEN** a check compares the assembly's full test listing with the jobs' reports, and CI fails if any test ran in no job or in more than one

#### Scenario: Record every run
- **WHEN** a validation run that started its first step passes, fails, or is interrupted
- **THEN** the run history gains one record with the run's commit, branch, worktree name, start time, load at start, outcome, step and group times, test counts, slowest collections with their start and end, failed tests, and browser-test counts, slowest specs, retries, and failed tests
- **AND** the record names no path outside the repository

#### Scenario: Keep the outcome when recording fails
- **WHEN** the run history cannot be written
- **THEN** the command prints why and exits with the gate's own outcome

#### Scenario: Warn about a slow run
- **WHEN** a run that started under normal load has a group or step well above its baseline of earlier normal-load passing runs
- **THEN** the closing summary names that group or step, its time, and its baseline in one line

#### Scenario: Do not compare a loaded run
- **WHEN** a run started under heavy load
- **THEN** the closing summary says that the run is not compared with the baseline, and the run never enters a baseline

#### Scenario: Read the history
- **WHEN** a developer runs `pnpm validate:history`
- **THEN** it lists recent runs with their load at start, outcome, and group times, the baseline and trend of each group and step, the regressions in the latest run, and the tests that failed and then passed on the same unchanged commit
