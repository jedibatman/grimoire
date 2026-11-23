# delivery-and-operability Specification

## Purpose
TBD - created by archiving change bootstrap-dotnet-platform. Update Purpose after archive.
## Requirements
### Requirement: Repeatable Target Local Topology
The repository SHALL provide a target-specific Docker Compose topology containing PostgreSQL 16, a one-shot platform migration role, the target web role, and a `target-worker` service that runs the `worker` mode from the same image as the web role, under the web role's database identity. The default target database volume MUST be distinct from the preserved Phoenix volume. The platform, migration, web, and worker connections MUST all use the target database, and the topology MUST configure no legacy catalog connection. The worker MUST mount the `target-catalog-cache` volume at its configured `Catalog:CacheDirectory`. The web and worker MUST both mount the repository's `./.tmp/catalog-imports` directory read-only at `/imports`, their `Catalog:ImportDirectory`. The worker's health check MUST check its process, and its stop grace period MUST be 30 seconds. `pnpm target:start` MUST start the worker with the web role. The clean target SHALL be reachable at `http://localhost:4100` without a Phoenix process.

#### Scenario: Start the clean target
- **WHEN** a developer runs the documented target Compose start command with no target volume present
- **THEN** PostgreSQL becomes healthy, platform migrations complete once, target web becomes ready with catalog state `not_ready`, the worker is running, and the shell is reachable on port 4100

#### Scenario: Preserve the Phoenix database by default
- **WHEN** the target Compose topology starts with default configuration
- **THEN** it creates or reuses only the target-specific volumes and does not attach to, delete, migrate, or reset the Phoenix database volume

#### Scenario: Start the worker with the web role
- **WHEN** `pnpm target:start` brings up the target project
- **THEN** `target-worker` runs the `worker` command from the web role's image after the migration role completes, waits for the readiness gate before executing work, and reports healthy through its process check

#### Scenario: Run without a legacy catalog connection
- **WHEN** the target topology starts with default configuration
- **THEN** no service sets a legacy catalog connection, and every platform and migration connection names the target database

#### Scenario: Read a server-local import file
- **WHEN** a developer places a file under `./.tmp/catalog-imports` on the host
- **THEN** the web and worker containers can read it under `/imports` and cannot create, change, or delete anything there

### Requirement: Release-Shaped Target Image
The target Dockerfile SHALL build the Vue application and .NET server in separate build stages and produce one runtime image containing only published output. The runtime image MUST run as a non-root user, include no .NET SDK or Node runtime, and support the migration, web, and worker modes and the one-shot `catalog-bootstrap`, `catalog-sync`, and `jobs` command modes from the same immutable image. The image MUST contain a copy of the committed seed bundle from `src/priv/catalog/mtg` at `/app/catalog-seed/mtg`, its default `Catalog:SeedDirectory`. The host-only `catalog-seed-refresh` command is not an image mode. The build context MUST exclude the repository's `.tmp` directory, so server-local import files never enter the image.

#### Scenario: Inspect the runtime image
- **WHEN** validation starts the built target image and inspects its user and installed executables
- **THEN** the process is non-root, ASP.NET Core serves the Vue build, and SDK and Node build tools are absent

#### Scenario: Reuse one image for every runtime role
- **WHEN** Compose runs the migration, web, and worker roles and the catalog and job commands for the same source revision
- **THEN** each uses the same image digest with a different explicit command

#### Scenario: Bootstrap from the image's seed copy
- **WHEN** `pnpm target:catalog-bootstrap` runs from the image with no repository directory mounted
- **THEN** it reads the bundle at `/app/catalog-seed/mtg`, whose files are byte-identical to the committed bundle

### Requirement: Separate Liveness, Readiness, and Catalog Compatibility
The target SHALL expose `/health/live` for process liveness and `/health/ready` for target platform readiness. Readiness MUST verify target-database reachability and applied target migrations and MUST report catalog state as `available`, `absent`, `incompatible`, or `not_ready`, derived from the target database:

- `absent` MUST mean no `catalog` shape-version row exists, because `migrate` has not run the catalog shape step;
- `incompatible` MUST mean the `catalog` row names a manifest version other than the current one;
- `not_ready` MUST mean the shape is current but the latest completed `mtg`/`scryfall`/`default_cards` import is missing or has no positive set count;
- `available` MUST mean none of the above applies.

A clean target after `migrate` SHALL report `not_ready`. No catalog state SHALL make the target shell unready. Readiness MUST report the catalog state independently of the worker, and the worker's state MUST NOT make the web process unready.

#### Scenario: Report clean target readiness
- **WHEN** the target platform database is reachable and migrated, including the catalog shape step, but no catalog import has completed
- **THEN** liveness and readiness succeed while readiness reports catalog state `not_ready`

#### Scenario: Report target database failure
- **WHEN** the target cannot reach its platform database or required target migrations are missing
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
- **WHEN** `target-worker` is stopped, restarting, or unhealthy while the web process and its database are healthy
- **THEN** web readiness still succeeds and reports the same catalog state it would report with a running worker

### Requirement: Structured Redacted Local Diagnostics
Target request and lifecycle logs SHALL be structured JSON containing UTC time, severity, event identifier, trace identifier, route, outcome, elapsed time, and relevant compatibility state. Logs and Problem Details MUST NOT include request bodies, cookies, tokens, passwords, connection strings, private keys, or catalog payloads.

- **Catalog operations** SHALL use event identifiers in the reserved 1500–1599 block: import prepared, skipped, completed, and failed; bootstrap no-op; pricing; and signal decision.
- **Jobs** SHALL use event identifiers in the reserved 1600–1699 block: enqueued, conflict, claimed, completed, retry scheduled, discarded, cancelled, recovered, reconciled, pruned, and administrator action.
- **Fields:** these events MUST carry, where they apply, the job id, kind, queue, attempt, audit id, counts, and elapsed time.
- **Never logged:** these events MUST NOT include job arguments or other payloads, file contents, a server-local path beyond its base name, set codes beyond the bounded signal summary, or connection details.

#### Scenario: Correlate a failed request
- **WHEN** a target application or `/api/v1` request fails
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

### Requirement: Local Reset and Recovery Boundaries
The repository SHALL document a one-command reset for disposable target state and a non-destructive stop. Reset automation MUST affect only the target Compose project: its containers, including the worker, the target database volume, and the `target-catalog-cache` volume. It MUST leave the host import directory unchanged and MUST refuse to delete an externally selected or preserved Phoenix volume. The repository SHALL document the recovery commands `pnpm target:catalog-bootstrap [--force]`, `pnpm target:catalog-sync [--force] [--from-file …] [--sets-from-file …]`, and `pnpm target:jobs list|retry|cancel|run-schedule`. Each MUST run against the target Compose project and the target database only, and MUST NOT touch the Phoenix Compose project, its database, or its volume. Rolling back a target change SHALL require only checking out the previous revision and running `pnpm target:reset`, because every target write lands in the disposable target database.

#### Scenario: Reset disposable target state
- **WHEN** a developer invokes the documented reset against the default target Compose project
- **THEN** only target containers, including the worker, the target database volume, and the catalog cache volume are removed and recreated

#### Scenario: Stop the target safely
- **WHEN** a developer stops the target
- **THEN** the web and worker processes stop without dropping a schema or deleting a volume, and the next start resumes from the same target data

#### Scenario: Run recovery commands against the target only
- **WHEN** a developer runs `pnpm target:catalog-bootstrap`, `pnpm target:catalog-sync`, or `pnpm target:jobs` with any documented option
- **THEN** the command runs in the target Compose project against the target database, and the Phoenix Compose project, database, and volume are unchanged

#### Scenario: Fire a registered schedule on demand
- **WHEN** a developer runs `pnpm target:jobs run-schedule daily-signal` against a started target
- **THEN** the schedule's job is queued through the same enqueue and partition rules as its cron fire, an incomplete job in the same partition is reused instead of duplicated, the schedule's next cron fire is unchanged, and an unknown schedule name exits `2` without queueing anything

#### Scenario: Run a schedule with no worker or a failing enqueue
- **WHEN** a developer runs `pnpm target:jobs run-schedule daily-signal` while no worker runs the fire within 60 seconds, or while the worker's enqueue fails
- **THEN** the command exits `1` and names the cause, a fire no worker ran is withdrawn so it never runs later, no job is reported as queued, and a reuse is reported only for an incomplete job that held the partition before the fire

#### Scenario: Re-bootstrap after a reset
- **WHEN** a developer runs the documented reset, starts the target, and runs `pnpm target:catalog-bootstrap`
- **THEN** readiness reports catalog state `not_ready` after the start and `available` after the bootstrap

#### Scenario: Roll back a target change
- **WHEN** a developer checks out the previous revision and runs `pnpm target:reset`
- **THEN** the target starts from a clean database without any product-data reversal, and the Phoenix volume is unchanged

### Requirement: Collection Diagnostics

The target application SHALL emit structured collection diagnostics in a reserved event block. The collection shape step SHALL log whether it created, verified, or refused the table, naming a refusal's object class. Each collection mutation SHALL log its kind, outcome, copies added, copies removed, resulting group size, and elapsed time, and a validation refusal SHALL log only the failing field keys. A collection-unavailable outcome SHALL log the collection state. Collection diagnostics MUST NOT contain card names, set codes, collector numbers, notes, card, print, or owner identifiers, submitted values, or request bodies.

#### Scenario: Log a committed update

- **WHEN** an owner's update commits
- **THEN** one event records the update kind, copies added and removed, resulting group size, and elapsed time without any card content or identifier

#### Scenario: Log a validation refusal

- **WHEN** a create fails validation on `finish` and `notes`
- **THEN** the event names the field keys `finish` and `notes` and no submitted value

#### Scenario: Log a shape refusal

- **WHEN** the collection shape step refuses a mismatched table
- **THEN** the event names the differing object class and no row data

