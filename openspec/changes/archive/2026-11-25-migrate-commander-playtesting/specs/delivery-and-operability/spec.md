## ADDED Requirements

### Requirement: Playtest Diagnostics
The application SHALL emit playtest diagnostics as structured events in the reserved block 2100–2199: 2100–2119 for the session store (start, end by reason, capacity refusal, sweep, and live count), 2120–2149 for commands (applied, rejected by reason, state conflict, stale, reused command, replayed, and AI advance with steps and stop reason), 2150–2169 for readiness and start, and 2170–2199 for the rules shape step and the `rules-ingest`, `banlist-ingest`, and `playtest-coverage` modes. Events MAY carry the event identifier, elapsed time, outcome codes, counts, the AI policy and capability versions, and a 12-hexadecimal-character prefix of the session fingerprint. Events and request logs MUST NOT carry session identifiers, deck identifiers or names, seeds, card names or identifiers, action identifiers, choice values, state hashes, read models, rules text, a URL beyond its host, or a file path beyond its base name.

#### Scenario: Play a session with diagnostics captured
- **WHEN** a browser journey starts a session, acts, hits a stale deck, and ends
- **THEN** each step emits its event in the 2100–2199 block, and a scan of all captured output finds no session identifier, deck identifier, seed, card name, or state hash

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

## MODIFIED Requirements

### Requirement: Local Reset and Recovery Boundaries
The repository SHALL document a one-command reset, `pnpm reset`, and a non-destructive stop, `pnpm stop`. Reset automation MUST affect only the selected profile's Compose project (by default `grimoire-app`): its containers, including the worker, and its `-pgdata` and `-catalog-cache` volumes (`grimoire-app-pgdata` and `grimoire-app-catalog-cache` by default). It MUST leave the host import directory unchanged and MUST refuse to delete an externally selected volume or any volume of the owner's `grimoire` Compose project, including `grimoire_postgres-data`. The repository SHALL document the recovery commands `pnpm catalog:bootstrap [--force]`, `pnpm catalog:sync [--force] [--from-file …] [--sets-from-file …]`, and `pnpm jobs list|retry|cancel|run-schedule`. Each MUST run against the selected profile's Compose project (by default `grimoire-app`) and its `grimoire` database only, and MUST NOT touch the owner's `grimoire` Compose project, its database, or its volumes. Rolling back a code change SHALL require only checking out the previous revision and running `pnpm start`; when that revision's shape manifests differ, `migrate` refuses the database rather than alter it, and the owner restores a backup taken under that revision instead (the backups that `pnpm reset --discard-data` writes to `.tmp/backups/`). Every write lands in the `grimoire-app-pgdata` volume, so neither path touches the owner's `grimoire` project.

A database that holds no user is disposable. In the `app` profile, `pnpm reset` and every other command that deletes the `grimoire-app-pgdata` volume MUST first check for users: a missing volume holds none; otherwise the command MUST start only the `db` service on the existing volume, whether or not the stack was running, and count the rows in `users`, where a missing `grimoire` database or `users` table also counts as none. When there is any row, such as the owner's imported data or a local sign-up, the command MUST refuse before deleting anything unless the run passes `--discard-data`. With that flag, the command MUST first write a `pg_dump` custom-format backup of the `grimoire` database to `.tmp/backups/` with a UTC timestamp in its name, confirm that the file is non-empty, and print its path, and MUST refuse without deleting anything when it cannot. The check MUST fail closed: when `db` cannot start or the count query fails for any other reason, the command MUST refuse, and only `--discard-data --no-backup` MAY delete the volume then, without a backup. The `validate` profile, whose data is always disposable, has no users check. The repository SHALL document restoring a backup into a new volume, followed by the identity preflight and the re-stamp run.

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

### Requirement: Repeatable Local Topology
The repository SHALL provide a Docker Compose topology in `compose.yml`, under the Compose project `grimoire-app`, containing a PostgreSQL 16 service `db`, a one-shot `migrate` service that runs the migration mode as the migration role, a `web` service, and a `worker` service that runs the `worker` mode from the same image as `web`, under the web role's database identity. Its volumes MUST be `grimoire-app-pgdata` for the database and `grimoire-app-catalog-cache` for the catalog cache. The topology MUST NOT reference the owner's existing `grimoire` Compose project or its data volume `grimoire_postgres-data`. The platform, migration, web, and worker connections MUST all use the application database `grimoire`, and the topology MUST configure no second database connection. The worker MUST mount `grimoire-app-catalog-cache` at its configured `Catalog:CacheDirectory`. The web and worker MUST both mount the repository's `./.tmp/catalog-imports` directory read-only at `/imports`, their `Catalog:ImportDirectory`. The worker's health check MUST check its process, and its stop grace period MUST be 30 seconds. `pnpm start` MUST start the worker with the web service. The clean stack SHALL be reachable at `http://localhost:4100`.

The stack script SHALL have two profiles: `app`, the default, with the project, volumes, and ports above, database port `55433`, and image `grimoire-app:local`; and `validate`, described by the Compact Validation Gate. For each profile it SHALL set the Compose project name, volume names, host ports, public origin (including `Identity__Issuer`), and image tag, and `compose.yml` MUST take those values only from required variables with no defaults, so running it any other way fails instead of reaching the `app` profile's volumes or any default project. The stack script MUST set those variables itself, pass them only in the environment of each Compose call it makes, and refuse to run when any of them is already set in its inherited environment, unless it was started by the stack script and the inherited values match its own profile exactly. CI MUST run its Compose log and teardown steps through the stack script and MUST NOT override a profile's image tag or ports. Tools that only need to find the stack's containers, such as the performance tools and the operations evidence, SHALL find them by their Compose labels without running Compose. The `grimoire-app` project holds the owner's data: development tools that write, kill, or reset, such as the performance tools and the operations evidence, and the host-run configuration defaults MUST use the `validate` profile.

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

### Requirement: Canonical Naming Guard
The repository SHALL describe one application in its own terms and SHALL keep that true with a repository text scan that reads one term list.

- **Term list:** `scripts/naming/terms.json` SHALL be the only definition of the banned terms, the banned `target` forms, the allowlist, the files allowed to name the MTG Legacy format, the MTG rules paths, and the temporary exemptions, so the scan's source text names no banned term. Its test cases SHALL live in data files beside it.
- **Text scan:** `pnpm check:naming`, with its own tests run by `pnpm test:naming`, SHALL run offline and deterministically in the CI governance job and SHALL report each hit as `path:line:column` with the matched term. It SHALL read tracked and non-ignored untracked files under `src/backend`, `src/frontend` (excluding dependencies and the generated browser schema), `tests`, and `scripts`, plus `compose.yml`, `Dockerfile`, `.dockerignore`, `.github/workflows`, `package.json`, `README.md`, `AGENTS.md`, `docs`, and `openspec/specs`. It SHALL split identifiers at case changes and separators, so a banned word inside a longer type, member, variable, or file name is found.
- **Not scanned:** active and archived OpenSpec changes, editor and agent configuration, and data files (JSON other than `package.json`, JSON Lines, TSV, SQL, compressed and image files, and any file under a `Fixtures` or `fixtures` directory). For decision records, only the file name, the first heading, and the decision index are scanned; record bodies keep their text.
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

## REMOVED Requirements

### Requirement: One-Time Data Import
**Reason**: The tool existed to bring the owner's data in once per table group. Every group is now imported and verified into `grimoire-app`: `identity`, `catalog`, `collection`, `decks`, and `banlists` on 2026-11-24, and `analytics` and `rules` on 2026-11-25. No group is pending and none was skipped, so this change deletes `tools/data-import/`.
**Migration**: None. The app creates and verifies its own schema, and the owner's data now lives in `grimoire-app`; the source's sessions, sign-in links, OAuth tables, job tables, and migration ledger were left out by design. The kept run directories and dumps under `.tmp/data-import/` stay as the owner's backup; restore one with `pg_restore` into a scratch PostgreSQL 16 container if it is ever needed.
