## ADDED Requirements

### Requirement: Analytics Feature And Target-Owned Analytics Tables

The target backend SHALL implement analytics in one `Analytics` feature that owns snapshot capture, the snapshot retry job kind, the dashboard, product events, usage diagnostics, product-access administration, and the `grant-analytics` command. The feature MUST reach collection, catalog, account, and job data only through published contracts: the collection reader and mutation observer, catalog pricing freshness and display formatting, the display-locale resolver, the current-user accessor, the Accounts policies and access service, a read-only Accounts access directory, and the Operations enqueuer, handler, registration, and reader contracts. It publishes no contract of its own.

- **Access directory:** the Accounts feature SHALL publish a read-only access directory that finds an account by normalized email or by identifier and returns its identifier, email, administrator status, and product tier, whatever its confirmation state. It MUST NOT write and MUST NOT be exposed on a transport by Accounts.
- **Session status:** the browser session status SHALL report `hasAnalyticsCapability`, computed from the persisted tier with the same rule as the analytics capability policy. The server MUST still authorize every analytics call.
- **Mapping:** the feature SHALL map `public.collection_value_snapshots`, `public.collection_value_snapshot_positions`, and `public.product_events` in its own database context, excluded from target-owned migrations.
- **Manifest:** an exact analytics shape manifest, version 1, SHALL describe the three tables exactly as the reference application's migrations leave them: every column, type, default, and nullability; the `user_id` keys to `users` and the `snapshot_id` key to the snapshot table, all `ON DELETE CASCADE`; no foreign key on `catalog_print_id`; and every index, including the unique indexes on owner and snapshot date and on snapshot and position key.
- **Migration step:** an analytics shape step at migration order 850 SHALL create the version 1 shape when none of the three tables exists and stamp origin `created`, or verify all three exactly and stamp origin `adopted`. A partial set or a mismatch MUST refuse with the differing object class and change nothing. Its read-only preflight MUST refuse with `ownership` when any existing analytics table is not owned by the migration role, or when the step would create the tables and the migration role neither owns nor holds `REFERENCES` on `users`, before any adoption stamp. The step SHALL record an `analytics` row in the target shape-version table.
- **Gating:** analytics reads and writes (the dashboard, event, and usage routes, post-mutation capture, and the retry handler) MUST require the target-database marker to match and the `analytics` row to name version 1. The product-access routes and the `grant-analytics` command do not touch analytics tables and are not gated by it. The gate MUST NOT hold application readiness.
- **Worker composition:** every runtime mode that composes feature modules, including the worker, SHALL register the analytics services, the collection reader, and the catalog valuation and pricing services the reader depends on, so the snapshot retry handler runs on the worker.
- **Grants:** the web role SHALL receive `SELECT`, `INSERT`, and `UPDATE` on the snapshot table, `SELECT`, `INSERT`, and `DELETE` on the position table, and `SELECT` and `INSERT` on the product-event table, each registered as an adopted table. The privilege fact check MUST fail if the web role owns any of them, holds `TRUNCATE`, `REFERENCES`, or `TRIGGER` on any of them, holds `DELETE` on the snapshot or product-event table, or holds `UPDATE` on the position or product-event table.
- **Runtime mode:** `grant-analytics` SHALL be a one-shot runtime mode with a writer guard, refusing before writing against a database whose marker is missing or does not match.

#### Scenario: Create the analytics tables

- **WHEN** `migrate` runs on a target database without any analytics table
- **THEN** the analytics step creates the version 1 shape of all three tables and stamps the `analytics` row with origin `created`

#### Scenario: Adopt Phoenix-migrated analytics tables

- **WHEN** `migrate` runs on a database whose three analytics tables were built by the reference application's migrations and are owned by the migration role
- **THEN** the analytics step verifies them, changes nothing, and stamps the `analytics` row with origin `adopted`

#### Scenario: Refuse a partial analytics table set

- **WHEN** `migrate` finds `product_events` but no snapshot tables
- **THEN** the step refuses with object class `table` and changes nothing

#### Scenario: Refuse a mismatched analytics table

- **WHEN** `migrate` finds the position table without its unique index on snapshot and position key
- **THEN** the step refuses with object class `index` and changes nothing

#### Scenario: Refuse analytics tables the migration role does not own

- **WHEN** an existing analytics table is owned by another role during an adoption run
- **THEN** the preflight refuses with `ownership` before the identity marker is stamped

#### Scenario: Analytics shape not current

- **WHEN** a request reaches the dashboard, event, or usage route while the `analytics` row is missing or names another version
- **THEN** the route answers `503` `analytics-unavailable`, the post-mutation capture is skipped, the product-access routes still answer, and application readiness is unaffected

#### Scenario: Grant the web role an analytics privilege it must not hold

- **WHEN** the web role is granted `DELETE` on `product_events`
- **THEN** the privilege fact check fails and names the table and privilege

#### Scenario: Compose the retry handler on the worker

- **WHEN** a host is built in the worker mode
- **THEN** the snapshot retry handler and its collection reader resolve without a web-only registration

#### Scenario: Reach other features only through contracts

- **WHEN** the architecture tests inspect the `Analytics` feature
- **THEN** it references no other feature's internal types or database contexts, and the access directory is the only new Accounts contract it uses
