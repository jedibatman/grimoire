# delivery-and-operability Specification

## Purpose
TBD - created by archiving change bootstrap-dotnet-platform. Update Purpose after archive.
## Requirements
### Requirement: Separate Liveness, Readiness, and Catalog Compatibility
The application SHALL expose `/health/live` for process liveness and `/health/ready` for platform readiness. Readiness MUST verify database reachability and applied migrations and MUST report catalog state as `available`, `absent`, `incompatible`, or `not_ready`, derived from the application database:

- `absent` MUST mean no `catalog` shape-version row exists, because `migrate` has not run the catalog shape step;
- `incompatible` MUST mean the `catalog` row names a manifest version other than the current one;
- `not_ready` MUST mean the shape is current but the latest completed `mtg`/`scryfall`/`default_cards` import is missing or has no positive set count;
- `available` MUST mean none of the above applies.

A clean database after `migrate` SHALL report `not_ready`. No catalog state SHALL make the shell unready. Readiness MUST report the catalog state independently of the worker, and the worker's state MUST NOT make the web process unready.

#### Scenario: Report clean readiness
- **WHEN** the platform database is reachable and migrated, including the catalog shape step, but no catalog import has completed
- **THEN** liveness and readiness succeed while readiness reports catalog state `not_ready`

#### Scenario: Report database failure
- **WHEN** the application cannot reach its platform database or required migrations are missing
- **THEN** liveness continues to report the process while readiness fails with a redacted reason

#### Scenario: Report an absent catalog shape
- **WHEN** platform readiness succeeds but no `catalog` shape-version row exists
- **THEN** readiness reports catalog state `absent` and the catalog endpoints remain unavailable

#### Scenario: Report an incompatible catalog shape
- **WHEN** platform readiness succeeds but the `catalog` shape-version row names another manifest version
- **THEN** readiness reports catalog state `incompatible` and the catalog endpoints remain unavailable

#### Scenario: Report a bootstrapped catalog
- **WHEN** the catalog shape is current and the latest completed `mtg`/`scryfall`/`default_cards` import has a positive set count
- **THEN** readiness reports catalog state `available` and the catalog endpoints serve reads

#### Scenario: Keep web ready while the worker is down
- **WHEN** `worker` is stopped, restarting, or unhealthy while the web process and its database are healthy
- **THEN** web readiness still succeeds and reports the same catalog state it would report with a running worker

### Requirement: Structured Redacted Local Diagnostics
Request and lifecycle logs SHALL be structured JSON containing UTC time, severity, event identifier, trace identifier, route, outcome, elapsed time, and relevant compatibility state. Logs and Problem Details MUST NOT include request bodies, cookies, tokens, passwords, connection strings, private keys, or catalog payloads.

- **Catalog operations** SHALL use event identifiers in the reserved 1500–1599 block: import prepared, skipped, completed, and failed; bootstrap no-op; pricing; signal decision; and the rules support manifest's load (1500) and unavailability (1501), in a support sub-block of 1500–1509. Each process that loads the manifest SHALL write exactly one of the two; a process that never loads it writes neither. The load event SHALL carry the manifest format, parser version, and card and row counts; the unavailability event SHALL carry its reason (`manifest_missing`, `manifest_malformed`, or `manifest_version_mismatch`) and the header's parser version and grammar digest when the file has them. Neither SHALL carry card data. Rules support snapshot builds SHALL use a sub-block of 1510–1519: built (1510), carrying the import id, card count, and elapsed time, and failed (1511), carrying the import id, failure count, backoff in seconds, outcome token, error type token, and elapsed time. Neither SHALL carry a card name, card identifier, filter value, or Oracle text.
- **Jobs** SHALL use event identifiers in the reserved 1600–1699 block: enqueued, conflict, claimed, completed, retry scheduled, discarded, cancelled, recovered, reconciled, pruned, and administrator action.
- **Fields:** these events MUST carry, where they apply, the job id, kind, queue, attempt, audit id, counts, and elapsed time.
- **Never logged:** these events MUST NOT include job arguments or other payloads, file contents, a server-local path beyond its base name, set codes beyond the bounded signal summary, or connection details.

#### Scenario: Correlate a failed request
- **WHEN** an application or `/api/v1` request fails
- **THEN** the response and structured log share a trace identifier while the log contains no prohibited value

#### Scenario: Diagnose a catalog shape refusal
- **WHEN** the catalog shape step refuses a partial or mismatched catalog table set
- **THEN** structured diagnostics identify the differing schema-object class and the expected manifest version without emitting row data or credentials

#### Scenario: Log a catalog read
- **WHEN** a catalog read completes or is refused on either transport
- **THEN** one structured event records the route template, outcome, elapsed time, and, once readiness has been consulted, the catalog state, without the search text, filter values, identifiers, or any catalog payload

#### Scenario: Log a job through its lifecycle
- **WHEN** a job is enqueued, claimed, scheduled for retry after a failed attempt, and finally discarded
- **THEN** each of those steps writes one 1600-range event with the job id, kind, queue, and attempt, and none of them contains the job arguments or connection details

#### Scenario: Log a local file import
- **WHEN** a snapshot import from a server-local file completes
- **THEN** the 1500-range completion event carries the audit id, job id, counts, and elapsed time and names the file only by its base name, without its directory or contents

#### Scenario: Log the support manifest load
- **WHEN** a process loads the committed rules support manifest, or finds it missing, malformed, or for another parser version or grammar digest
- **THEN** it writes exactly one event, 1500 with the format, parser version, and counts, or 1501 with the reason, naming the file only by its base name and carrying no card data

#### Scenario: Log a rules support snapshot build
- **WHEN** a rules support snapshot build completes or fails
- **THEN** it writes one event, 1510 with the import id, card count, and elapsed time, or 1511 with the import id, failure count, backoff in seconds, outcome token, error type token, and elapsed time, without any card name, card identifier, filter value, Oracle text, or catalog payload

### Requirement: Local Reset and Recovery Boundaries
The repository SHALL document a one-command reset, `pnpm reset`, and a non-destructive stop, `pnpm stop`. Reset automation MUST affect only the selected profile's Compose project (by default `grimoire-app`): its containers, including the worker, and its `-pgdata` and `-catalog-cache` volumes (`grimoire-app-pgdata` and `grimoire-app-catalog-cache` by default). It MUST leave the host import directory unchanged and MUST refuse to delete an externally selected volume or any volume other than the selected profile's own. The repository SHALL document the recovery commands `pnpm catalog:bootstrap [--force]`, `pnpm catalog:sync [--force] [--from-file …] [--sets-from-file …]`, and `pnpm jobs list|retry|cancel|run-schedule`. Each MUST run against the selected profile's Compose project (by default `grimoire-app`) and its `grimoire` database only. Rolling back a code change SHALL require only checking out the previous revision and running `pnpm start`; when that revision's shape manifests differ, `migrate` refuses the database rather than alter it, and the owner restores a backup taken under that revision instead (the backups that `pnpm reset --discard-data` writes to `.tmp/backups/`). Every write lands in the `grimoire-app-pgdata` volume, so neither path touches another Compose project.

A database that holds no user is disposable. In the `app` profile, `pnpm reset` and every other command that deletes the `grimoire-app-pgdata` volume MUST first check for users: a missing volume holds none; otherwise the command MUST start only the `db` service on the existing volume, whether or not the stack was running, and count the rows in `users`, where a missing `grimoire` database or `users` table also counts as none. When there is any row, such as the owner's imported data or a local sign-up, the command MUST refuse before deleting anything unless the run passes `--discard-data`. With that flag, the command MUST first write a `pg_dump` custom-format backup of the `grimoire` database to `.tmp/backups/` with a UTC timestamp in its name, confirm that the file is non-empty, and print its path, and MUST refuse without deleting anything when it cannot. The check MUST fail closed: when `db` cannot start or the count query fails for any other reason, the command MUST refuse, and only `--discard-data --no-backup` MAY delete the volume then, without a backup. The `validate` profile, whose data is always disposable, has no users check. The repository SHALL document restoring a backup into a new volume, followed by the identity preflight and the re-stamp run.

#### Scenario: Reset disposable state
- **WHEN** a developer runs `pnpm reset` against the default Compose project while it has no database volume or its database holds no user, whether the stack is started or stopped
- **THEN** only the `grimoire-app` containers, including the worker, the database volume, and the catalog cache volume are removed and recreated

#### Scenario: Stop safely
- **WHEN** a developer runs `pnpm stop`
- **THEN** the web and worker processes stop without dropping a schema or deleting a volume, and the next start resumes from the same data

#### Scenario: Run recovery commands against the application project only
- **WHEN** a developer runs `pnpm catalog:bootstrap`, `pnpm catalog:sync`, or `pnpm jobs` with any documented option
- **THEN** the command runs in the `grimoire-app` Compose project against the `grimoire` database, and no other Compose project's containers or volumes change

#### Scenario: Fire a registered schedule on demand
- **WHEN** a developer runs `pnpm jobs run-schedule daily-signal` against a started stack
- **THEN** the schedule's job is queued through the same enqueue and partition rules as its cron fire, an incomplete job in the same partition is reused instead of duplicated, the schedule's next cron fire is unchanged, and an unknown schedule name exits `2` without queueing anything

#### Scenario: Run a schedule with no worker or a failing enqueue
- **WHEN** a developer runs `pnpm jobs run-schedule daily-signal` while no worker runs the fire within 60 seconds, or while the worker's enqueue fails
- **THEN** the command exits `1` and names the cause, a fire no worker ran is withdrawn so it never runs later, no job is reported as queued, and a reuse is reported only for an incomplete job that held the partition before the fire

#### Scenario: Re-bootstrap after a reset
- **WHEN** a developer runs `pnpm reset` (with `--discard-data` if the database holds users), starts the stack, and runs `pnpm catalog:bootstrap`
- **THEN** readiness reports catalog state `not_ready` after the start and `available` after the bootstrap

#### Scenario: Refuse to reset a database that holds users
- **WHEN** a developer runs `pnpm reset` while the database has at least one row in `users` and the run does not pass `--discard-data`
- **THEN** the command refuses, names the flag, and deletes no container or volume

#### Scenario: Reset a database that holds users on purpose
- **WHEN** a developer runs `pnpm reset --discard-data` while the database has rows in `users`
- **THEN** the command writes a non-empty backup under `.tmp/backups/`, prints its path, and only then removes and recreates the volumes

#### Scenario: Refuse when users cannot be counted
- **WHEN** a developer runs `pnpm reset`, with or without `--discard-data`, and the `db` service cannot start on the existing volume or the `users` count cannot be read
- **THEN** the command refuses, names `--discard-data --no-backup`, and deletes no container or volume

#### Scenario: Discard an unreadable database on purpose
- **WHEN** a developer runs `pnpm reset --discard-data --no-backup` and the database cannot start
- **THEN** the command removes and recreates the `grimoire-app` volumes without writing a backup

#### Scenario: Reset the validation project
- **WHEN** the validation gate or a developer runs `pnpm reset --profile validate` while the `grimoire-validate` database holds users
- **THEN** only the `grimoire-validate` containers and volumes are removed and recreated, without a users check, and the `grimoire-app` project is unchanged

#### Scenario: Roll back a code change
- **WHEN** a developer checks out the previous revision and runs `pnpm start`
- **THEN** the stack starts on the existing database, or `migrate` refuses a database whose shape that revision does not match without altering it, and no volume outside the `grimoire-app` project is used

### Requirement: Collection Diagnostics

The application SHALL emit structured collection diagnostics in a reserved event block. The collection shape step SHALL log whether it created, verified, or refused the table, naming a refusal's object class. Each collection create, update, and delete SHALL log its kind, outcome, copies added, copies removed, resulting group size, and elapsed time, and a validation refusal SHALL log only the failing field keys. Each exact add undo SHALL log the copies requested, removed, changed, and missing, and its elapsed time. A validation refusal on the collection search, owned count, or undo route SHALL log the route and only the failing field keys. Each collection import preview and apply SHALL log its outcome, rows read, importable rows, skipped rows, the skipped-row issue codes with their counts, copies added on a committed apply, and elapsed time, and the file-level issue codes of a preview or apply that has any. A collection-unavailable outcome SHALL log the collection state. Collection diagnostics MUST NOT contain card names, set codes, collector numbers, notes, card, print, or owner identifiers, search text, submitted values, or request bodies.

#### Scenario: Log a committed update

- **WHEN** an owner's update commits
- **THEN** one event records the update kind, copies added and removed, resulting group size, and elapsed time without any card content or identifier

#### Scenario: Log a validation refusal

- **WHEN** a create fails validation on `finish` and `notes`
- **THEN** the event names the field keys `finish` and `notes` and no submitted value

#### Scenario: Log a shape refusal

- **WHEN** the collection shape step refuses a mismatched table
- **THEN** the event names the differing object class and no row data

#### Scenario: Log a committed import

- **WHEN** an owner's import apply commits 120 copies from 80 importable rows and skips 3 rows
- **THEN** one event records the apply outcome, the row and skip counts, the skipped issue codes with their counts, 120 copies added, and the elapsed time, without any card content, file content, or identifier

#### Scenario: Log an undo

- **WHEN** an owner's undo of three copies removes two and keeps one that was edited
- **THEN** one event records 3 requested, 2 removed, 1 changed, 0 missing, and the elapsed time, without any identifier

#### Scenario: Log a refused search

- **WHEN** a collection list request carries a `q` over 200 code points
- **THEN** the event names the route `list` and the field key `q`, and no search text

### Requirement: Repeatable Local Topology
The repository SHALL provide a Docker Compose topology in `compose.yml`, under the Compose project `grimoire-app`, containing a PostgreSQL 16 service `db`, a one-shot `migrate` service that runs the migration mode as the migration role, a `web` service, and a `worker` service that runs the `worker` mode from the same image as `web`, under the web role's database identity. Its volumes MUST be `grimoire-app-pgdata` for the database and `grimoire-app-catalog-cache` for the catalog cache. The topology MUST NOT reference an external volume or a volume of any other Compose project. The platform, migration, web, and worker connections MUST all use the application database `grimoire`, and the topology MUST configure no second database connection. The worker MUST mount `grimoire-app-catalog-cache` at its configured `Catalog:CacheDirectory`. The web and worker MUST both mount the repository's `./.tmp/catalog-imports` directory read-only at `/imports`, their `Catalog:ImportDirectory`. The worker's health check MUST check its process, and its stop grace period MUST be 30 seconds. `pnpm start` MUST start the worker with the web service. The clean stack SHALL be reachable at `http://localhost:4100`.

The stack script SHALL have two profiles: `app`, the default, with the project, volumes, and ports above, database port `55433`, and image `grimoire-app:local`; and `validate`, described by the Compact Validation Gate. For each profile it SHALL set the Compose project name, volume names, host ports, public origin (including `Identity__Issuer`), and image tag, and `compose.yml` MUST take those values only from required variables with no defaults, so running it any other way fails instead of reaching the `app` profile's volumes or any default project. The stack script MUST set those variables itself, pass them only in the environment of each Compose call it makes, and refuse to run when any of them is already set in its inherited environment, unless it was started by the stack script and the inherited values match its own profile exactly. CI MUST run its Compose log and teardown steps through the stack script and MUST NOT override a profile's image tag or ports. Tools that only need to find the stack's containers, such as the performance tools and the operations evidence, SHALL find them by their Compose labels without running Compose. The `grimoire-app` project holds the owner's data: development tools that write, kill, or reset, such as the performance tools and the operations evidence, and the host-run configuration defaults MUST use the `validate` profile.

#### Scenario: Start the clean stack
- **WHEN** a developer runs `pnpm start` with no `grimoire-app-pgdata` volume present
- **THEN** PostgreSQL becomes healthy, the migrations complete once, `web` becomes ready with catalog state `not_ready`, `worker` is running, and the shell is reachable on port 4100

#### Scenario: Use only the project's own volumes
- **WHEN** the Compose topology starts with default configuration
- **THEN** it creates or reuses only the `grimoire-app` volumes and attaches to no external volume or volume of another Compose project

#### Scenario: Start the worker with the web service
- **WHEN** `pnpm start` brings up the `grimoire-app` project
- **THEN** `worker` runs the `worker` command from the web service's image after the `migrate` service completes, waits for the readiness gate before executing work, and reports healthy through its process check

#### Scenario: Run with one database
- **WHEN** the topology starts with default configuration
- **THEN** no service sets a second database connection, and every platform and migration connection names the `grimoire` database on `db`

#### Scenario: Resolve each profile's own resources
- **WHEN** the stack script's configuration check resolves the Compose configuration for each profile
- **THEN** the `app` configuration names only `grimoire-app-*` volumes, the `validate` configuration names only `grimoire-validate-*` volumes, ports `4110` and `55434`, and the image `grimoire-validate:local`, and resolving the configuration with none of the variables set fails

#### Scenario: Read a server-local import file
- **WHEN** a developer places a file under `./.tmp/catalog-imports` on the host
- **THEN** the web and worker containers can read it under `/imports` and cannot create, change, or delete anything there

### Requirement: Release-Shaped Image
The repository `Dockerfile` SHALL build the Vue application and .NET server in separate build stages and produce one runtime image containing only published output. The runtime image MUST run as a non-root user, include no .NET SDK or Node runtime, and support the migration, web, and worker modes and the one-shot `promote-admin`, `grant-analytics`, `catalog-bootstrap`, `catalog-sync`, `jobs`, `rules-ingest`, `banlist-ingest`, and `playtest-coverage` command modes from the same immutable image. The image MUST contain a copy of the committed seed bundle from `src/catalog-seed/mtg` at `/app/catalog-seed/mtg`, its default `Catalog:SeedDirectory`. The host-only `catalog-seed-refresh` command is not an image mode. The build context MUST exclude the repository's `.tmp` directory, so server-local import files never enter the image.

#### Scenario: Inspect the runtime image
- **WHEN** validation starts the built image and inspects its user and installed executables
- **THEN** the process is non-root, ASP.NET Core serves the Vue build, and SDK and Node build tools are absent

#### Scenario: Reuse one image for every runtime role
- **WHEN** Compose runs the migration, web, and worker roles and the catalog, job, and playtest commands for the same source revision
- **THEN** each uses the same image digest with a different explicit command

#### Scenario: Bootstrap from the image's seed copy
- **WHEN** `pnpm catalog:bootstrap` runs from the image with no repository directory mounted
- **THEN** it reads the bundle at `/app/catalog-seed/mtg`, whose files are byte-identical to the committed bundle under `src/catalog-seed/mtg`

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

### Requirement: Canonical Naming Guard
The repository SHALL describe its two applications, the web application and the iPhone app, in their own terms and SHALL keep that true with a repository text scan that reads one term list.

- **Term list:** `scripts/naming/terms.json` SHALL be the only definition of the banned terms, the banned `target` forms, the allowlist, the files allowed to name the MTG Legacy format, the MTG rules paths, and the temporary exemptions, so the scan's source text names no banned term. Its test cases SHALL live in data files beside it.
- **Text scan:** `pnpm check:naming`, with its own tests run by `pnpm test:naming`, SHALL run offline and deterministically in the CI governance job and SHALL report each hit as `path:line:column` with the matched term. It SHALL read tracked and non-ignored untracked files under `src/backend`, `src/frontend` (excluding dependencies and the generated browser schema), `src/ios` (excluding the Xcode-written `src/ios/Grimoire.xcodeproj` and the Xcode-written test plan `src/ios/*.xctestplan`), `tests`, and `scripts`, plus `compose.yml`, `Dockerfile`, `.dockerignore`, `.github/workflows`, `package.json`, `README.md`, `AGENTS.md`, `docs`, and `openspec/specs`. It SHALL split identifiers at case changes and separators, so a banned word inside a longer type, member, variable, or file name is found.
- **Not scanned:** active and archived OpenSpec changes, editor and agent configuration, and data files (JSON other than `package.json`, JSON Lines, TSV, SQL, compressed and image files, and any file under a `Fixtures` or `fixtures` directory). For decision records, only the file name, the first heading, and the decision index are scanned; record bodies keep their text.
- **Banned:** the names of the previous web framework, its language, runtime, data mapper, job library, OAuth library, and server-rendered interface library; words that frame the application as a migration, a copy, or a successor of another implementation; and `target` used as a name for the application or its parts, in compound identifiers, package-script names, environment variables, configuration keys, listed file and resource names, and listed prose phrases, where the leading article of a phrase matches in either case. The `target` rules MUST otherwise match case-sensitively and by whole word, so "targets", "targeted", and other hyphenated words such as "single-target" are not hits.
- **Allowed:** MTG targeting vocabulary in any form in the MTG rules assemblies, the MTG rules and playtesting paths, and their main specs, where only the `target` rules are switched off and every other banned term still applies; framework, library, and platform names that contain `Target` (MSBuild properties and elements, EF Core's generated model method, the Npgsql session-attributes setting, IL branch targets, DOM event targets, the Vite proxy option, ESLint boundary rule names, and Xcode build settings and Swift Package Manager manifest names that contain `Target`); the name of the frozen retired-planning manifest, which the governance and documentation checks must spell; and the MTG Legacy format, only in the listed files that name formats.
- **Temporary exemptions:** each exemption SHALL name its paths and one active OpenSpec change, and the scan MUST fail once that change is no longer active, so no exemption outlives the work that needs it.

#### Scenario: A banned type name returns
- **WHEN** a commit adds a type or member to `src/backend` whose name, split at case changes, contains a banned term or uses `target` as a name for the application
- **THEN** `pnpm check:naming` fails and reports the file, line, column, and term

#### Scenario: A banned term returns in a comment
- **WHEN** a code comment under `src/backend` describes a rule by comparison with a previous implementation, using a banned term
- **THEN** `pnpm check:naming` fails and reports the file, line, column, and term

#### Scenario: A banned term returns in a document or main spec
- **WHEN** `README.md`, a guide under `docs`, or a main spec under `openspec/specs` uses a banned term or a banned `target` form
- **THEN** `pnpm check:naming` fails and reports the location

#### Scenario: Ordinary English and MTG vocabulary stay allowed
- **WHEN** a document says a job "targets" a set, a rules spec says "target creature" or "single-target", and the catalog format list names `Legacy` in a file on the format allowlist
- **THEN** `pnpm check:naming` reports nothing for them

#### Scenario: An active change is still in flight
- **WHEN** a path covered by a temporary exemption carries a banned term and its named change is active
- **THEN** the scan reports nothing for that path

#### Scenario: An exemption outlives its change
- **WHEN** the change named by a temporary exemption has been archived or deleted
- **THEN** `pnpm check:naming` fails and names the stale exemption

#### Scenario: Data and history stay untouched
- **WHEN** a fixture, an archived change, or a decision record body names a banned term
- **THEN** the scan reports nothing for it

#### Scenario: A banned term appears in iPhone app source
- **WHEN** a Swift file or configuration file under `src/ios`, outside `src/ios/Grimoire.xcodeproj` and the Xcode-written test plan `src/ios/*.xctestplan`, uses a banned term or a banned `target` form
- **THEN** `pnpm check:naming` fails and reports the file, line, column, and term

#### Scenario: Apple build names stay allowed
- **WHEN** `src/ios/Config/Shared.xcconfig` sets `IPHONEOS_DEPLOYMENT_TARGET`, a document names `TARGET_BUILD_DIR`, and a package manifest declares a `.testTarget`
- **THEN** `pnpm check:naming` reports nothing for them

### Requirement: Deck Diagnostics
The application SHALL emit structured deck events in the reserved block 1800–1899: deck created, updated, and deleted; entry and commander changed; import previewed, with its mode, completeness, row count, and issue counts by severity; import applied, with its mode and mutation summary counts; import rejected as stale or incomplete, with which fingerprint or condition failed; construction deadlock retried, with its outcome; deck feature unavailable, with its state and object class; and deck shape created, verified, or refused, with the object class. Each event MUST carry the trace identifier, the outcome, and the elapsed time. Deck events MUST NOT contain import source text, uploaded file names or contents, card names, deck names or notes, Oracle card or print identifiers, or fingerprints.

#### Scenario: Diagnose a stale apply
- **WHEN** an import apply is rejected as stale
- **THEN** one structured event records the mode, which fingerprint differed, and the trace identifier that the `409` response also carries, without the source text, deck name, or any card identifier

#### Scenario: Diagnose a refused deck shape
- **WHEN** the deck shape step refuses a database
- **THEN** a structured event identifies the object class and the expected manifest version without row data or credentials

#### Scenario: Prove deck event redaction
- **WHEN** the redaction suite drives every deck event with source text, file names, deck names, notes, and card names containing sentinel values
- **THEN** no sentinel appears in any emitted event

### Requirement: Analytics Diagnostics

The application SHALL emit structured analytics diagnostics in a reserved event block. The analytics shape step SHALL log whether it created, verified, or refused the tables, naming a refusal's object class. Each snapshot capture SHALL log its source, outcome, snapshot date, group count, and elapsed time, and a failed capture SHALL log its stage (`lock`, `read`, `collection-unavailable`, `write`, or `cancelled`). The retry job SHALL log enqueue, enqueue failure, expiry, and a missing user. A dashboard load SHALL log its snapshot status and history length, or its failure stage. An accepted product event SHALL log only its event name, surface, device class, acquisition context, and value intent; a refused event SHALL log only the failing field keys. A product-access update SHALL log the actor's and the affected user's internal identifiers, the resulting tier and administrator status, and the outcome. A usage source failure or timeout SHALL log the source name. The `grant-analytics` command SHALL log its outcome with the internal identifier when one exists.

Analytics diagnostics MUST NOT contain emails, card names, set codes, collector numbers, notes, card, print, or owner identifiers other than the product-access identifiers above, monetary amounts, product-event metadata values, request bodies, or connection details.

#### Scenario: Log a deduplicated capture

- **WHEN** a capture refreshes an existing snapshot for today
- **THEN** one event records the source, outcome `deduplicated`, snapshot date, group count, and elapsed time, without any owner identifier, card content, or amount

#### Scenario: Log a refused product event

- **WHEN** a product event is refused for its `surface` and `setCode`
- **THEN** the event names the field keys `surface` and `setCode` and no submitted value

#### Scenario: Log a product-access update

- **WHEN** an administrator changes a user's tier
- **THEN** the event records both internal identifiers, the resulting tier and administrator status, and the outcome, and no email

#### Scenario: Log an analytics shape refusal

- **WHEN** the analytics shape step refuses a mismatched table
- **THEN** the event names the differing object class and no row data

### Requirement: Playtest Diagnostics
The application SHALL emit playtest diagnostics as structured events in the reserved block 2100–2199: 2100–2119 for the session store (start, end by reason, capacity refusal, sweep, and live count), 2120–2149 for commands (applied, rejected by reason, state conflict, stale, reused command, replayed, and AI advance with steps and stop reason), 2150–2169 for readiness and start, and 2170–2199 for the rules shape step and the rules text shape step (2170–2179) and the `rules-ingest`, `banlist-ingest`, and `playtest-coverage` modes (2180–2199). Events MAY carry the event identifier, elapsed time, outcome codes, counts, the AI policy and capability versions, and a 12-hexadecimal-character prefix of the session fingerprint. Events and request logs MUST NOT carry session identifiers, deck identifiers or names, seeds, card names or identifiers, action identifiers, choice values, state hashes, read models, rules text, a URL beyond its host, or a file path beyond its base name.

#### Scenario: Play a session with diagnostics captured
- **WHEN** a browser journey starts a session, acts, hits a stale deck, and ends
- **THEN** each step emits its event in the 2100–2199 block, and a scan of all captured output finds no session identifier, deck identifier, seed, card name, or state hash

#### Scenario: Migrate and ingest with rule text diagnostics captured
- **WHEN** `migrate` creates the rules text shape and `rules-ingest --file` then stores a synthetic edition with text while diagnostics are captured
- **THEN** the rules text shape step's events fall in 2170–2179, the ingest's completion event carries counts and outcome codes only, and no event carries a rule body, an example, or a file path beyond its base name

### Requirement: Single Web Process And Playtest Commands
The Compose topology SHALL run exactly one `web` instance, because playtest sessions live in that process's memory, and the stack script's configuration check MUST fail when `web` declares `replicas` or `scale` other than one or when `worker` runs a mode that hosts the session store. The stack script MUST expose `rules-ingest`, `banlist-ingest`, and `playtest-coverage` through the package scripts `pnpm rules:ingest`, `pnpm banlist:ingest`, and `pnpm playtest:coverage`, each as a one-shot, removed `web` container that uses the web role and the writer or read-only guard policy of its mode. The two ingest commands MUST read files only from the server-local import directory `/imports`. The operations guide MUST state that a restart of `web` ends every playtest session.

#### Scenario: Scale the web service
- **WHEN** the Compose configuration declares more than one `web` instance
- **THEN** the configuration check fails and names the service

#### Scenario: Restart the web container mid-session
- **WHEN** `web` is restarted while a browser holds a playtest
- **THEN** the next playtest request answers `404` `playtest-session-not-found` and a new start succeeds

#### Scenario: Run a coverage report through the wrapper
- **WHEN** the operator runs `pnpm playtest:coverage --commander-catalog --json <path>`
- **THEN** the wrapper writes the report to the host path, and the container writes no file and no database row

### Requirement: Feature-Owned Stack Verification Checks
The stack script's verification SHALL keep its platform checks (image, shell, response headers, documentation, health, worker, mounts, and migration) in `scripts/stack/stack.mjs` and SHALL load each feature's checks (its anonymous and tokenless route probes and its shape-version gates) from the modules `scripts/stack/checks/<feature>.mjs`, excluding `*.test.mjs` files, in ordinal file-name order, so that a change adding a feature's probes edits only that feature's module and its test. Each check module SHALL export a `checks` function that receives the verification context and returns named checks; verification SHALL fail when a module exports no such function or when two checks share a name. The script tests SHALL be selected by file pattern rather than by a list in `package.json`.

#### Scenario: Add a feature's route probes
- **WHEN** a change adds anonymous and tokenless probes for new collection routes
- **THEN** it edits only `scripts/stack/checks/collection.mjs` and its test, and stack verification runs the new probes

#### Scenario: A check module is malformed
- **WHEN** a module under `scripts/stack/checks/` that is not a test file exports no `checks` function or repeats a check name
- **THEN** verification fails and names the module

### Requirement: npm Dependency Security Fixes
Every npm dependency in the repository's `package.json` files SHALL be pinned to an exact version and resolved through the committed `pnpm-lock.yaml`. A fix for a security advisory against an npm package SHALL take the first of these routes that reaches a fixed version: upgrade a direct dependency within its current major version; refresh a transitive dependency within the ranges its parents declare; or add an `overrides` entry to `pnpm-workspace.yaml` that is scoped to the parent holding the vulnerable version, stays within the overridden package's current major version, and carries a comment naming the advisories and when the entry can be removed. A transitive package MAY move to a new major version when one of the first two routes brings it. A new major version of a direct dependency, or an override outside the overridden package's current major version, SHALL come through its own OpenSpec change. An override MAY instead remove a transitive package, scoped to the parent that declares it, when none of the three routes above reaches a fixed version and that parent never loads the package; a removal SHALL come through its own OpenSpec change, SHALL carry a comment naming the advisories and when the entry can be removed, and SHALL be recorded with evidence that the parent's published files do not load the package and that the parent works without it. No such fix SHALL change the pinned pnpm or OpenSpec CLI versions.

#### Scenario: Fix through a direct upgrade
- **WHEN** an advisory's fixed version is reached by a release in the current major version of a direct dependency, directly or through what that release pulls in
- **THEN** the fix raises that dependency's exact pin and the lockfile, and adds no override

#### Scenario: Fix through a lockfile refresh
- **WHEN** a fixed version of a transitive package lies within the ranges its parents already declare
- **THEN** the fix re-resolves that package in the lockfile, changes no `package.json`, and adds no override

#### Scenario: A pinned parent blocks the fix
- **WHEN** a parent pins a transitive package to a vulnerable version exactly, and no release in the parent's current major version moves it
- **THEN** the fix adds an override scoped to that parent, within the transitive package's current major version, with a comment naming the advisories and the removal condition, and the frozen install resolves the fixed version

#### Scenario: Only a new major version fixes it
- **WHEN** reaching a fixed version needs a new major version of a direct dependency, or an override across the transitive package's major version
- **THEN** the advisory stays open and is recorded in the change that found it, until an OpenSpec change takes that major upgrade or removes the package

#### Scenario: A parent never loads the vulnerable package
- **WHEN** no upgrade, refresh, or override within the current major version reaches a fixed version, and the parent declares the package, or the package that brings it, but never loads it
- **THEN** an OpenSpec change MAY remove it with an override scoped to that parent, and the frozen install holds no copy under that parent, the tests that load the parent pass, and the design records the evidence

#### Scenario: Governance pins hold
- **WHEN** a security fix changes the lockfile
- **THEN** a frozen install still resolves pnpm 10.17.1 and OpenSpec 1.4.1, and governance validation passes

### Requirement: NuGet Dependency Security Fixes
Every NuGet package version that a .NET project or test project names SHALL be set centrally in `src/backend/Directory.Packages.props`, with transitive pinning on, and no project file SHALL set its own `Version` or `VersionOverride`; the local tool manifest `.config/dotnet-tools.json` is outside this requirement. NuGet's vulnerability audit SHALL stay on for direct and transitive packages and SHALL fail the restore on a reported advisory. No MSBuild file, NuGet configuration, script, or CI step SHALL turn the audit off, narrow it to direct packages, raise its level, exclude an audit warning from errors, or suppress an advisory, except a `NuGetAuditSuppress` entry for one advisory that an owner-approved OpenSpec change records with the reason no fix route exists and the entry's removal condition. A fix for an advisory against a NuGet package SHALL take the first of these routes that reaches a fixed version: raise a direct package, or an existing central pin of the parent package family, within its current major version, when that release brings the fixed version; or add a central `PackageVersion` pin for the transitive package within its current major version, with a comment naming the advisory and when the entry can be removed. A new major version of a package, or a move that would take EF Core or Npgsql off the line decision record 0004 holds, SHALL come through its own OpenSpec change. The restore audit does not see the .NET shared frameworks: when an advisory names a version of `Microsoft.NETCore.App` or `Microsoft.AspNetCore.App` that the release image or the SDK pinned in `global.json` carries, a fix SHALL move `global.json` and the release image's SDK and runtime stages to the servicing release that fixes it.

#### Scenario: Fix through a direct or parent upgrade
- **WHEN** a release in the current major version of a direct package, or of a centrally pinned parent family, brings an advisory's fixed version
- **THEN** the fix raises that central version and adds no transitive pin

#### Scenario: Fix through a central transitive pin
- **WHEN** no release of the parent package moves a transitive package to a fixed version
- **THEN** the fix adds a central pin for that package within its current major version, with a comment naming the advisory and the removal condition, and the restore reports no advisory

#### Scenario: No route fixes it
- **WHEN** a restore reports an advisory that no route in the package's current major version fixes
- **THEN** an OpenSpec change records the advisory and either takes the major upgrade or, with the owner's approval, adds a `NuGetAuditSuppress` entry for that one advisory with its removal condition; nothing else silences the audit

#### Scenario: An advisory names a shared framework
- **WHEN** an advisory names the `Microsoft.NETCore.App` or `Microsoft.AspNetCore.App` version that the release image or the pinned SDK carries
- **THEN** the fix moves `global.json`, the image's SDK stage, and its runtime stage to the fixed servicing release, and the image build and stack gates pass on it

### Requirement: Local-Only iOS Test Command
The repository SHALL provide `pnpm ios:test`, which runs the iPhone app's test plan with `xcodebuild test` on an iOS simulator. It SHALL run only on macOS with Xcode and SHALL exit nonzero with a message saying so anywhere else. Before testing it SHALL build the bundled catalog when that is missing or stale. It SHALL choose the simulator named by `GRIMOIRE_IOS_SIMULATOR` when set, and otherwise the first iPhone by name on the newest installed iOS runtime at or above 27.0, and SHALL keep its build products and result bundles under the repository's Git-ignored `.tmp/ios/`. `pnpm validate` and CI SHALL NOT run Xcode; the Node tests under `scripts/ios/` SHALL run in `pnpm test:scripts` like the repository's other script tests.

#### Scenario: Run on a Mac
- **WHEN** a contributor runs `pnpm ios:test` on a Mac with Xcode and an iOS 27 iPhone simulator
- **THEN** it builds the catalog if needed, runs the test plan on that simulator, and exits with the test result

#### Scenario: Run without Xcode
- **WHEN** `pnpm ios:test` runs on Linux, or on a Mac without Xcode selected
- **THEN** it exits nonzero and says that it needs a Mac with Xcode, without running any build

#### Scenario: Run the gate
- **WHEN** `pnpm validate` runs, locally or in CI
- **THEN** it runs no Xcode build, and the `scripts/ios` Node tests run within `pnpm test:scripts`

### Requirement: Collection Export And Backup Import Diagnostics

The application SHALL emit collection export and backup import diagnostics in the collection event block, as events `1750` to `1754`, with `1755` to `1759` reserved; the ManaBox CSV import SHALL keep logging the events "Collection Diagnostics" names. Each completed export of any format SHALL log its format, transport, copies written, copies left out, and elapsed time (`1750`); an export that ends after its headers were sent without completing SHALL log its format, transport, a reason (`database`, `write_timeout`, or `client_disconnected`), copies written, and elapsed time at warning level (`1751`). Each backup preview SHALL log its mode, the file's account classification (`same`, `none`, `other`, or `unknown` when the header was not read, its `version` is not 1, or its account marker is invalid), whether the file's copy ids are used (`file`, `new`, or `unknown` when the classification is), completeness, the seven totals (copies read among them), the row issue codes with their counts, its file-level issue code if any, and elapsed time (`1752`). Each successful backup apply, including one that had nothing to write, SHALL log its mode, the file's account classification, whether the file's copy ids were used (`file` or `new`), the six applied counts, and elapsed time (`1753`), and each stale or incomplete backup apply its mode, outcome, and reason token (`1754`). A backup apply's retry and exhausted retry SHALL use the collection mutation retry events with the kind token `backup`. The export summary SHALL log no event. These diagnostics MUST NOT contain card names, set codes, collector numbers, notes, card, copy, print, or owner identifiers, account markers, file content, or request bodies, and MUST NOT say whether an insert's copy id was already held.

#### Scenario: Log a committed replace

- **WHEN** an owner's replace apply commits 10 created, 2 updated, and 3 deleted copies
- **THEN** one `1753` event records mode `replace`, the account classification, whether the file's copy ids were used, those counts with the unchanged, kept-newer, and skipped counts, and the elapsed time, without any card content, file content, or identifier

#### Scenario: Log an aborted export

- **WHEN** a ManaBox CSV export's database read fails after 2,000 rows holding 2,400 copies were sent
- **THEN** one `1751` warning records format `manabox-csv`, the transport, reason `database`, 2,400 copies written, and the elapsed time

#### Scenario: Log a ManaBox CSV export that leaves copies out

- **WHEN** an owner downloads a ManaBox CSV export that writes 100 copies and leaves 20 out
- **THEN** one `1750` event records format `manabox-csv`, the transport, 100 copies written, 20 copies left out, and the elapsed time

#### Scenario: ManaBox CSV import events are unchanged

- **WHEN** an owner previews and applies a ManaBox CSV through the moved routes
- **THEN** the application logs the same CSV import events and fields as before the move, and no `1752` to `1754` event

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
