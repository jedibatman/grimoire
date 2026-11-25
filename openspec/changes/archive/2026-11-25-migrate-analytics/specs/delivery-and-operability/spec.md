## ADDED Requirements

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

## MODIFIED Requirements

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
