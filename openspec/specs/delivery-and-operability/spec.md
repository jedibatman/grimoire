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

- **Catalog operations** SHALL use event identifiers in the reserved 1500–1599 block: import prepared, skipped, completed, and failed; bootstrap no-op; pricing; and signal decision.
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

### Requirement: Local Reset and Recovery Boundaries
The repository SHALL document a one-command reset, `pnpm reset`, and a non-destructive stop, `pnpm stop`. Reset automation MUST affect only the selected profile's Compose project (by default `grimoire-app`): its containers, including the worker, and its `-pgdata` and `-catalog-cache` volumes (`grimoire-app-pgdata` and `grimoire-app-catalog-cache` by default). It MUST leave the host import directory unchanged and MUST refuse to delete an externally selected volume or any volume of the owner's `grimoire` Compose project, including `grimoire_postgres-data`. The repository SHALL document the recovery commands `pnpm catalog:bootstrap [--force]`, `pnpm catalog:sync [--force] [--from-file …] [--sets-from-file …]`, and `pnpm jobs list|retry|cancel|run-schedule`. Each MUST run against the selected profile's Compose project (by default `grimoire-app`) and its `grimoire` database only, and MUST NOT touch the owner's `grimoire` Compose project, its database, or its volumes. Rolling back a code change SHALL require only checking out the previous revision and running `pnpm start`; when that revision's shape manifests differ, `migrate` refuses the database rather than alter it, and the owner restores a backup taken under that revision instead (the backups that `pnpm reset --discard-data` writes to `.tmp/backups/`). Every write lands in the `grimoire-app-pgdata` volume, so neither path touches the owner's `grimoire` project.

A database that holds no user is disposable. In the `app` profile, `pnpm reset` and every other command that deletes the `grimoire-app-pgdata` volume MUST first check for users: a missing volume holds none; otherwise the command MUST start only the `db` service on the existing volume, whether or not the stack was running, and count the rows in `users`, where a missing `grimoire` database or `users` table also counts as none. When there is any row, such as after the one-time data import or a local sign-up, the command MUST refuse before deleting anything unless the run passes `--discard-data`. With that flag, the command MUST first write a `pg_dump` custom-format backup of the `grimoire` database to `.tmp/backups/` with a UTC timestamp in its name, confirm that the file is non-empty, and print its path, and MUST refuse without deleting anything when it cannot. The check MUST fail closed: when `db` cannot start or the count query fails for any other reason, the command MUST refuse, and only `--discard-data --no-backup` MAY delete the volume then, without a backup. The `validate` profile, whose data is always disposable, has no users check. The repository SHALL document restoring a backup into a new volume, followed by the identity preflight and the re-stamp run.

#### Scenario: Reset disposable state
- **WHEN** a developer runs `pnpm reset` against the default Compose project while it has no database volume or its database holds no user, whether the stack is started or stopped
- **THEN** only the `grimoire-app` containers, including the worker, the database volume, and the catalog cache volume are removed and recreated

#### Scenario: Stop safely
- **WHEN** a developer runs `pnpm stop`
- **THEN** the web and worker processes stop without dropping a schema or deleting a volume, and the next start resumes from the same data

#### Scenario: Run recovery commands against the application project only
- **WHEN** a developer runs `pnpm catalog:bootstrap`, `pnpm catalog:sync`, or `pnpm jobs` with any documented option
- **THEN** the command runs in the `grimoire-app` Compose project against the `grimoire` database, and the owner's `grimoire` Compose project, database, and volumes are unchanged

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
- **THEN** the stack starts on the existing database, or `migrate` refuses a database whose shape that revision does not match without altering it, and the owner's `grimoire_postgres-data` volume is unchanged

### Requirement: Collection Diagnostics

The application SHALL emit structured collection diagnostics in a reserved event block. The collection shape step SHALL log whether it created, verified, or refused the table, naming a refusal's object class. Each collection mutation SHALL log its kind, outcome, copies added, copies removed, resulting group size, and elapsed time, and a validation refusal SHALL log only the failing field keys. A collection-unavailable outcome SHALL log the collection state. Collection diagnostics MUST NOT contain card names, set codes, collector numbers, notes, card, print, or owner identifiers, submitted values, or request bodies.

#### Scenario: Log a committed update

- **WHEN** an owner's update commits
- **THEN** one event records the update kind, copies added and removed, resulting group size, and elapsed time without any card content or identifier

#### Scenario: Log a validation refusal

- **WHEN** a create fails validation on `finish` and `notes`
- **THEN** the event names the field keys `finish` and `notes` and no submitted value

#### Scenario: Log a shape refusal

- **WHEN** the collection shape step refuses a mismatched table
- **THEN** the event names the differing object class and no row data

### Requirement: Repeatable Local Topology
The repository SHALL provide a Docker Compose topology in `compose.yml`, under the Compose project `grimoire-app`, containing a PostgreSQL 16 service `db`, a one-shot `migrate` service that runs the migration mode as the migration role, a `web` service, and a `worker` service that runs the `worker` mode from the same image as `web`, under the web role's database identity. Its volumes MUST be `grimoire-app-pgdata` for the database and `grimoire-app-catalog-cache` for the catalog cache. The topology MUST NOT reference the owner's existing `grimoire` Compose project or its data volume `grimoire_postgres-data`. The platform, migration, web, and worker connections MUST all use the application database `grimoire`, and the topology MUST configure no second database connection. The worker MUST mount `grimoire-app-catalog-cache` at its configured `Catalog:CacheDirectory`. The web and worker MUST both mount the repository's `./.tmp/catalog-imports` directory read-only at `/imports`, their `Catalog:ImportDirectory`. The worker's health check MUST check its process, and its stop grace period MUST be 30 seconds. `pnpm start` MUST start the worker with the web service. The clean stack SHALL be reachable at `http://localhost:4100`.

The stack script SHALL have two profiles: `app`, the default, with the project, volumes, and ports above, database port `55433`, and image `grimoire-app:local`; and `validate`, described by the Compact Validation Gate. For each profile it SHALL set the Compose project name, volume names, host ports, public origin (including `Identity__Issuer`), and image tag, and `compose.yml` MUST take those values only from required variables with no defaults, so running it any other way fails instead of reaching the `app` profile's volumes or any default project. The stack script MUST set those variables itself, pass them only in the environment of each Compose call it makes, and refuse to run when any of them is already set in its inherited environment, unless it was started by the stack script and the inherited values match its own profile exactly. CI MUST run its Compose log and teardown steps through the stack script and MUST NOT override a profile's image tag or ports. Tools that only need to find the stack's containers, such as the import tool, the performance tools, and the operations evidence, SHALL find them by their Compose labels without running Compose. The `grimoire-app` project holds the owner's data: development tools that write, kill, or reset, such as the performance tools and the operations evidence, and the host-run configuration defaults MUST use the `validate` profile.

#### Scenario: Start the clean stack
- **WHEN** a developer runs `pnpm start` with no `grimoire-app-pgdata` volume present
- **THEN** PostgreSQL becomes healthy, the migrations complete once, `web` becomes ready with catalog state `not_ready`, `worker` is running, and the shell is reachable on port 4100

#### Scenario: Leave the owner's existing data alone
- **WHEN** the Compose topology starts with default configuration
- **THEN** it creates or reuses only the `grimoire-app` volumes and does not attach to, delete, migrate, or reset the owner's `grimoire` Compose project, its database, or its `grimoire_postgres-data` volume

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
The repository `Dockerfile` SHALL build the Vue application and .NET server in separate build stages and produce one runtime image containing only published output. The runtime image MUST run as a non-root user, include no .NET SDK or Node runtime, and support the migration, web, and worker modes and the one-shot `catalog-bootstrap`, `catalog-sync`, and `jobs` command modes from the same immutable image. The image MUST contain a copy of the committed seed bundle from `src/catalog-seed/mtg` at `/app/catalog-seed/mtg`, its default `Catalog:SeedDirectory`. The host-only `catalog-seed-refresh` command is not an image mode. The build context MUST exclude the repository's `.tmp` directory, so server-local import files never enter the image.

#### Scenario: Inspect the runtime image
- **WHEN** validation starts the built image and inspects its user and installed executables
- **THEN** the process is non-root, ASP.NET Core serves the Vue build, and SDK and Node build tools are absent

#### Scenario: Reuse one image for every runtime role
- **WHEN** Compose runs the migration, web, and worker roles and the catalog and job commands for the same source revision
- **THEN** each uses the same image digest with a different explicit command

#### Scenario: Bootstrap from the image's seed copy
- **WHEN** `pnpm catalog:bootstrap` runs from the image with no repository directory mounted
- **THEN** it reads the bundle at `/app/catalog-seed/mtg`, whose files are byte-identical to the committed bundle under `src/catalog-seed/mtg`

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
- **THEN** readiness reports catalog state `not_ready`, the worker service is running, no database inspection mode exists, and the owner's existing data volume `grimoire_postgres-data` is unchanged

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

### Requirement: Canonical Naming Guard
The repository SHALL describe one application in its own terms and SHALL keep that true with a repository text scan that reads one term list.

- **Term list:** `scripts/naming/terms.json` SHALL be the only definition of the banned terms, the banned `target` forms, the allowlist, the files allowed to name the MTG Legacy format, the MTG rules paths, and the temporary exemptions, so the scan's source text names no banned term. Its test cases SHALL live in data files beside it.
- **Text scan:** `pnpm check:naming`, with its own tests run by `pnpm test:naming`, SHALL run offline and deterministically in the CI governance job and SHALL report each hit as `path:line:column` with the matched term. It SHALL read tracked and non-ignored untracked files under `src/backend`, `src/frontend` (excluding dependencies and the generated browser schema), `tests`, and `scripts`, plus `compose.yml`, `Dockerfile`, `.dockerignore`, `.github/workflows`, `package.json`, `README.md`, `AGENTS.md`, `docs`, and `openspec/specs`. It SHALL split identifiers at case changes and separators, so a banned word inside a longer type, member, variable, or file name is found.
- **Not scanned:** active and archived OpenSpec changes, the one-time data import tool, editor and agent configuration, and data files (JSON other than `package.json`, JSON Lines, TSV, SQL, compressed and image files, and any file under a `Fixtures` or `fixtures` directory). For decision records, only the file name, the first heading, and the decision index are scanned; record bodies keep their text.
- **Banned:** the names of the previous web framework, its language, runtime, data mapper, job library, OAuth library, and server-rendered interface library; words that frame the application as a migration, a copy, or a successor of another implementation; and `target` used as a name for the application or its parts, in compound identifiers, package-script names, environment variables, configuration keys, listed file and resource names, and listed prose phrases, where the leading article of a phrase matches in either case. The `target` rules MUST otherwise match case-sensitively and by whole word, so "targets", "targeted", and other hyphenated words such as "single-target" are not hits.
- **Allowed:** MTG targeting vocabulary in any form in the MTG rules assemblies, the MTG rules and playtesting paths, and their main specs, where only the `target` rules are switched off and every other banned term still applies; framework, library, and platform names that contain `Target` (MSBuild properties and elements, EF Core's generated model method, the Npgsql session-attributes setting, IL branch targets, DOM event targets, the Vite proxy option, and ESLint boundary rule names); the name of the frozen retired-planning manifest, which the governance and documentation checks must spell; and the MTG Legacy format, only in the listed files that name formats.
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

### Requirement: One-Time Data Import
The repository SHALL provide a separate, deletable import tool that copies the owner's data from the owner's existing database into the application database, one table group at a time, each group once. No application code, package script, or CI job SHALL depend on the tool, so deleting its directory removes it completely. The tool SHALL run as ordered steps and refuse to run a step out of order:

- **Table groups:** `identity` (users and external identities), `catalog` (the six catalog tables), `collection` (collection copies, whose parents are `identity` and `catalog`), `decks` (decks, deck entries, and deck commanders, whose parents are `identity` and `catalog`), `banlists` (banlist snapshots and entries, whose parent is `catalog`), and `analytics` (collection value snapshots, their positions, and product events, whose parent is `identity`); `decks` and `banlists` both name the deck shape. Further groups are added by the changes that create their application tables, each declaring its parents. A group MUST be imported only when every parent group has been imported and verified into the same database.
- **Backup:** it SHALL take the source container and database names as required arguments and MUST NOT start, stop, or write the source container or its volume. When the source container is stopped, it SHALL copy the container's data volume through a read-only mount into a labelled scratch volume with file ownership and modes preserved, confirm that the container is still stopped and its recorded start and finish times are unchanged afterwards (otherwise delete the copy and refuse), and dump and count from a scratch container started from the source container's own image on the copy. When the source container is running, it SHALL read per-table row counts inside one `REPEATABLE READ READ ONLY` transaction and dump that transaction's exported snapshot. It SHALL write the custom-format dump, its SHA-256, the counts, and the source's OAuth client identifiers and redirect URIs, without secrets, under the ignored `.tmp` directory.
- **Restore test:** it SHALL restore the dump with exit-on-error into a disposable, labelled PostgreSQL 16 scratch container on a labelled named volume with no published port, compare per-table row counts with the backup's, and stop on any difference. The import SHALL read only from this restored copy. After cleanup, the run's kept dump MAY be restored again only with `--destination <app|validate>` naming the database its first groups went to: the step SHALL check the dump's SHA-256 against the backup's, restore it into a fresh labelled scratch container and volume, compare counts again, and record the new restore. It MUST refuse unless that destination's marker holds groups from this run and no other run, and a mapped group is not yet imported there. A rehearsal run SHALL be restored again only as a rehearsal with the same account, and its new copy SHALL get the same test password.
- **Import:** the destination MUST be the `db` service of the `grimoire-app` project, or of the `grimoire-validate` project for a rehearsal. The step SHALL refuse unless the `web` and `worker` services are stopped and `migrate` has completed, the destination's database marker matches, the shape-version rows for the group's own shape and its parent groups' shapes name the manifest versions the tool was written for, every table in the group is empty, every parent group is verified, and the connection's role is the migration role and not a superuser. In one destination session, it SHALL hold the migration lock, refuse with `database_busy` while another session is connected, and, in one transaction, copy exactly the columns a checked-in table map names into temporary staging tables, apply the delete actions below, insert the staged rows into the group's tables in foreign-key order with foreign keys enforced, then advance every identity or serial sequence past the largest copied key. Before copying, it SHALL report, by table, source rows whose parent row is missing from the restored copy; for the `identity`, `catalog`, `collection`, `decks`, `banlists`, and `analytics` groups any such row MUST refuse the import, and each later group's owning change SHALL decide whether such rows refuse the import or are left out and reported. For a staged row whose parent is missing from the destination, the import SHALL apply the delete action that the reference declares, as the application shape does, in foreign-key order: a `cascade` reference drops the row (a deck whose user is gone; a deck entry or commander whose Oracle card or deck is gone), and a `set null` reference nulls the column (a deck entry's or commander's `catalog_print_id`; a banlist entry's `oracle_card_id`). It SHALL record, per table, the dropped and nulled counts and the dropped and nulled primary keys, with no other row data, in the group's import record, and report the counts. When a nulled print makes a staged row collide with a unique constraint, the import MUST refuse with `adjustment_collision`, naming the constraint and the deck identifier, and change nothing. Any failure MUST roll back the group and leave its tables empty, and the stack SHALL stay down until verification passes.
- **Table map:** each entry SHALL name its group, the source table, the application table, each copied column as a source-to-application pair, the source columns deliberately dropped, and its references, each naming the delete action (`cascade` or `set null`) that the application shape declares when the parent may be missing from the destination; source tables that a later group will map SHALL be listed as pending with their owning change. The tool MUST refuse when a source column is neither copied nor dropped, or when a source table that holds rows is neither mapped, pending, nor deliberately skipped. Catalog rows SHALL be copied rather than re-imported, because collection rows reference catalog identifiers. Session, one-time-link, OAuth client, OAuth token, and job-queue tables SHALL NOT be copied: users sign in again, and the application registers its clients from configuration. A source column holding a job-queue identifier MUST be dropped even when its name matches an application column.
- **Verify:** it SHALL run once per group import, before the stack starts, and refuse to run again once its report exists. It SHALL compare, for every table in the group, the row count and a content digest built by hashing each row's copied columns and then hashing those row hashes in primary-key order, between the restored copy and the destination. The source side SHALL apply the import's recorded adjustment first, leaving out the dropped keys and nulling the nulled columns, and verify MUST refuse an import whose adjustment report could not be read. For `identity` it SHALL report any stored external-identity issuer that differs from the configured upstream issuer; for `collection` it SHALL confirm that every imported user's group and copy counts match the source. It SHALL record counts and digests, never row data.
- **Discard:** for a group whose verification failed or never ran, a discard step SHALL delete that group's rows as the migration role, with the stack down, after discarding any child group imported after it, so the import can run again. It MUST refuse for a group with a passing verification.
- **Spot check:** after the owner starts the stack, readiness reports catalog `available`, and an owner-chosen account signs in: an account with a password signs in with its existing password, which is then rehashed; an account without a password, which signs in only by emailed link, signs in by link, and the check MUST find that sign-in recorded. A rehearsal MUST use a test password whose hash replaced that account's hash in the restored copy, never the owner's password.
- **Safety:** source access SHALL be limited to inspecting the source container, the read-only volume copy, and, for a running source, `pg_dump` and read-only row counts. The tool MUST NOT write any container or volume except its own labelled scratch containers and volumes and the destination's group tables, MUST refuse a source container in the `grimoire-app` or `grimoire-validate` project, and MUST refuse any other destination. Cleanup SHALL remove the scratch containers together with their volumes, so no scratch copy of the owner's data remains. The dump SHALL stay in the run's directory under the ignored `.tmp/data-import` directory as the owner's backup of the source.

#### Scenario: Back up a stopped source
- **WHEN** the owner runs the backup and restore-test steps while the source container is stopped
- **THEN** the source container is still stopped, its volume is unchanged, a dump and its hash exist under `.tmp`, and the scratch container's per-table counts equal the copy's

#### Scenario: Back up a running source
- **WHEN** the owner runs the backup step while the source container is running
- **THEN** the counts and the dump come from one read-only snapshot, and the source database and its volume are unchanged

#### Scenario: Refuse a destination that is not quiet or not fresh
- **WHEN** the import step runs while `web` or `worker` is running, another session is connected, a table in the group already holds a row, or the marker does not match
- **THEN** it refuses before copying anything

#### Scenario: Refuse a group before its parents
- **WHEN** the import step runs for `collection` before `identity` and `catalog` are verified into the same database
- **THEN** it refuses and names the missing parent group

#### Scenario: Refuse an unmapped column or table
- **WHEN** a source table has a column the table map neither copies nor drops, or a source table with rows is neither mapped, pending, nor skipped
- **THEN** the import refuses and names the column or table

#### Scenario: Report rows whose parent is missing
- **WHEN** the import step finds a `collection` source row whose user or print is missing from the source
- **THEN** it reports the table and row count and refuses before copying anything

#### Scenario: Discard a group that failed verification
- **WHEN** verification of a group fails and the owner runs the discard step for that group
- **THEN** the group's rows, and those of any child group imported after it, are deleted, and the import can run again for that group

#### Scenario: Roll back a failed copy
- **WHEN** a copy fails partway through a group's import
- **THEN** the transaction rolls back and every table in the group is empty

#### Scenario: Verify an import
- **WHEN** the verify step runs after a successful group import and the owner then starts the stack and runs the spot checks
- **THEN** every table's count and content digest match the restored copy, collection counts per user match, catalog readiness is `available`, and the chosen account signs in, with its existing password (which is then rehashed) or, when it has no password, by emailed link, and the sign-in is recorded

#### Scenario: Rehearse without touching owner data
- **WHEN** the orchestrator rehearses the import into the `grimoire-validate` project
- **THEN** the tool accepts that destination, the sign-in uses a test password, and the `grimoire-app` project and the owner's source are unchanged

#### Scenario: Leave no copy behind
- **WHEN** the cleanup step runs
- **THEN** it removes only the tool's labelled scratch containers and volumes, keeps the dump under `.tmp/data-import` as the owner's backup, and leaves every other container and volume unchanged

#### Scenario: Restore a cleaned run for a later group
- **WHEN** the owner runs `restore-test --run <stamp> --destination app` for a cleaned run whose `identity`, `catalog`, and `collection` groups are verified in `grimoire-app` and whose `decks` group is not yet imported there
- **THEN** the kept dump's hash is checked, it is restored into a fresh labelled scratch container and volume, its counts match the backup's, and `decks` and then `banlists` can be imported from it

#### Scenario: Refuse to restore a cleaned run again
- **WHEN** `restore-test` runs for a cleaned run without `--destination`, for a destination holding a group from another run or no group from this run, for a destination that already holds every mapped group, or when the kept dump's hash differs
- **THEN** it refuses, starts no container, and leaves the run's state unchanged

#### Scenario: Apply delete actions for parents missing from the destination
- **WHEN** the `decks` group is imported and a source deck's user, a source entry's Oracle card, and a source commander's print are missing from the destination
- **THEN** that deck and its entries and commanders are dropped, the entry is dropped, the commander's `catalog_print_id` is null, and the import record lists the dropped and nulled counts and primary keys per table with no other row data

#### Scenario: Refuse a print-null collision
- **WHEN** nulling a missing print makes a staged deck entry collide with another entry under a unique constraint
- **THEN** the import refuses with `adjustment_collision`, names the constraint and the deck identifier, and every table in the group stays empty

#### Scenario: Verify adjusted rows
- **WHEN** verify runs after an import that dropped or nulled rows
- **THEN** the source counts and digests are computed with the same dropped keys left out and the same columns nulled, and they match the destination's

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
