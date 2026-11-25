## MODIFIED Requirements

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

### Requirement: Compact Validation Gate
The repository SHALL provide one documented validation command, `pnpm validate`, that runs .NET formatting, build, unit, integration, and architecture tests; frontend lint, typecheck, unit, component, generated-contract, and bundle-budget checks; release-mode Playwright accessibility and responsive smoke checks; image construction; and a clean-volume start and verification of the Compose stack. The stack step and the restart gates SHALL run in the stack script's `validate` profile: Compose project `grimoire-validate`, volumes `grimoire-validate-pgdata` and `grimoire-validate-catalog-cache`, host ports web `4110` and database `55434`, and image `grimoire-validate:local`, which validation builds instead of `grimoire-app:local`. Validation MUST NOT stop, reset, migrate, or read the day-to-day `grimoire-app` project or its data, and in the `validate` profile the destructive guard MUST refuse any volume whose name begins with `grimoire-app-`. CI SHALL run the same logical gate without requiring a hosted service.

The command SHALL print each step's elapsed time and a closing summary of every step's outcome and time, whether the gate passes or fails, and, whenever the .NET test step ran and wrote its reports, SHALL report each test assembly's test, failure, and skip counts and its slowest collections with their times. After a shared serial prefix that restores tools, checks formatting, builds, and publishes the release the browser tests use, the command MAY run groups of steps that share no build output, port, or Compose project concurrently. Each concurrent group SHALL write its own log, and the command SHALL fail when any group fails, naming the failed group and its log. Speeding up a test harness MUST NOT remove, skip, or narrow a check: the same tests run with the same assertions, and only scheduling, isolation between tests (such as a separate container, a lock, or raised limits on a test server whose limit no test there checks), how tests connect to disposable test databases (such as connection pooling), and the durability of disposable test databases may change.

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
- **WHEN** a change makes the gate faster by changing test scheduling, isolation, connections to disposable test databases, or disposable-database durability
- **THEN** the gate runs the same tests with the same assertions as before, with no new skips, and the Compose stack's database keeps its durable settings
