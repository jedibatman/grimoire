## ADDED Requirements

### Requirement: Analytics Feature And Analytics Tables

The application backend SHALL implement analytics in one `Analytics` feature that owns snapshot capture, the snapshot retry job kind, the dashboard, product events, usage diagnostics, product-access administration, and the `grant-analytics` command. The feature MUST reach collection, catalog, account, and job data only through published contracts: the collection reader and mutation observer, catalog pricing freshness and display formatting, the display-locale resolver, the current-user accessor, the Accounts policies and access service, a read-only Accounts access directory, an Accounts product-tier grant command, and the Operations enqueuer, handler, registration, and reader contracts. It publishes no contract of its own.

- **Access directory:** the Accounts feature SHALL publish a read-only access directory that finds an account by normalized email or by identifier and returns its identifier, email, administrator status, and product tier, whatever its confirmation state. It MUST NOT write and MUST NOT be exposed on a transport by Accounts.
- **Product-tier grant command:** the Accounts feature SHALL publish a one-shot command that verifies the identity shape read-only, then sets a product tier on the account found by normalized email, whatever its confirmation state, and reports granted, unchanged, or not found. It MUST NOT create users or change administrator status.
- **Session status:** the browser session status SHALL report `hasAnalyticsCapability`, always present, computed from the persisted tier with the same rule as the analytics capability policy. The server MUST still authorize every analytics call.
- **Mapping:** the feature SHALL map `public.collection_value_snapshots`, `public.collection_value_snapshot_positions`, and `public.product_events` in its own database context, excluded from EF Core migrations and `EnsureCreated`.
- **Manifest:** an exact analytics shape manifest, version 1, SHALL describe the three tables: every column, type, default, and nullability; the primary keys; the `user_id` keys to `users` and the `snapshot_id` key to the snapshot table, all `ON DELETE CASCADE`; no foreign key on the position's `catalog_print_id`, so catalog replacement never touches snapshot history; and every index with its name, including the unique indexes on owner and snapshot date and on snapshot and position key.
- **Migration step:** an analytics shape step, ordered after the identity and collection shape steps and before grants, SHALL create the version 1 shape when none of the three tables exists, or verify all three exactly when all exist and change nothing. A partial set or a mismatch MUST refuse with the differing object class and change nothing. Its read-only preflight MUST refuse with `ownership` when any existing analytics table is not owned by the migration role, or when the step would create the tables and the migration role neither owns nor holds `REFERENCES` on `users`, before any step writes. The step SHALL record an `analytics` row in `grimoire_platform.shape_versions` with version 1.
- **Gating:** analytics reads and writes (the dashboard, event, and usage routes, post-mutation capture, and the retry handler) MUST require the database marker to match and the `analytics` row to name version 1. The product-access routes and the `grant-analytics` command do not touch analytics tables and are not gated by it. The gate MUST NOT hold application readiness.
- **Worker composition:** every runtime mode that composes feature modules, including the worker, SHALL register the analytics services, the collection reader, and the catalog valuation and pricing services the reader depends on, so the snapshot retry handler runs on the worker.
- **Grants:** the web role SHALL receive `SELECT`, `INSERT`, and `UPDATE` on the snapshot table, `SELECT`, `INSERT`, and `DELETE` on the position table, and `SELECT` and `INSERT` on the product-event table, each registered as an owned table. The privilege fact check MUST fail if the web role owns any of them, holds `TRUNCATE`, `REFERENCES`, or `TRIGGER` on any of them, holds `DELETE` on the snapshot or product-event table, or holds `UPDATE` on the position or product-event table.
- **Runtime mode:** `grant-analytics` SHALL be a one-shot runtime mode that runs as the web role behind the database guard and refuses before writing against a database whose marker is missing or does not match.

#### Scenario: Create the analytics tables

- **WHEN** `migrate` runs on a marked database without any analytics table
- **THEN** the analytics step creates the version 1 shape of all three tables and stamps the `analytics` row with version 1

#### Scenario: Verify existing analytics tables

- **WHEN** `migrate` runs again on a database whose three analytics tables match version 1 and hold rows
- **THEN** the analytics step verifies them, applies no DDL, changes no row, and leaves the `analytics` row naming version 1

#### Scenario: Refuse a partial analytics table set

- **WHEN** `migrate` finds `product_events` but no snapshot tables
- **THEN** the step refuses with object class `table` and changes nothing

#### Scenario: Refuse a mismatched analytics table

- **WHEN** `migrate` finds the position table without its unique index on snapshot and position key
- **THEN** the step refuses with object class `index` and changes nothing

#### Scenario: Refuse analytics tables the migration role does not own

- **WHEN** `migrate` finds the three analytics tables and one of them is owned by another role
- **THEN** the preflight refuses with `ownership` before any step writes, and nothing changes

#### Scenario: Analytics shape not current

- **WHEN** a request reaches the dashboard, event, or usage route while the `analytics` row is missing or names another version
- **THEN** the route answers `503` `analytics-unavailable`, the post-mutation capture is skipped, the product-access routes still answer, and application readiness is unaffected

#### Scenario: Grant the web role an analytics privilege it must not hold

- **WHEN** the web role is granted `DELETE` on `product_events`
- **THEN** the privilege fact check fails, names the table and privilege, and rolls back the grants

#### Scenario: Compose the retry handler on the worker

- **WHEN** a host is built in the worker mode
- **THEN** the snapshot retry handler and its collection reader resolve without a web-only registration

#### Scenario: Reach other features only through contracts

- **WHEN** the architecture tests inspect the `Analytics` feature
- **THEN** it references no other feature's internal types or database contexts, and the access directory and the product-tier grant command are the only new Accounts contracts it uses

## MODIFIED Requirements

### Requirement: Accounts Feature Owns Identity
The application backend SHALL implement identity in one `Accounts` feature that owns users, external identities, browser sessions, one-time tokens, passwords, settings, upstream OpenID Connect, the first-party provider, clients, credentials, and authorization policies. Other features MUST use only the published Accounts contracts: the current-user accessor, policy names, the `/api/v1` failure writer, the account access service, the read-only account access directory, and the product-tier grant command. Architecture tests MUST fail on any other cross-feature reference to Accounts internals. The application SHALL NOT use ASP.NET Core Identity user or sign-in managers or their default tables.

#### Scenario: Reference Accounts internals from another feature
- **WHEN** a non-Accounts feature type references an Accounts internal namespace or persistence type
- **THEN** the architecture test suite fails and names the offending reference

#### Scenario: Read the current user from another feature
- **WHEN** a feature endpoint needs the caller's identifier, administrator status, product tier, or locale
- **THEN** it obtains them through the Accounts current-user contract resolved from the current persisted user

#### Scenario: Grant a product tier from another feature
- **WHEN** the analytics `grant-analytics` mode grants the premium tier
- **THEN** it calls the Accounts product-tier grant command, which verifies the identity shape read-only before writing, and the mode references no Accounts internal type
