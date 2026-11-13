# Phoenix Operations

This guide covers only the Phoenix reference app on `http://localhost:4000`, the canonical local runtime and data writer. It does not cover the .NET and Vue target; see [Target Operations](target-operations.md) for that. Starting the app, loading the catalog seed, and running tests are in [Phoenix Development](../development/phoenix-development.md). The normative operator behavior is in the `analytics-and-operations` main spec, especially [Auditable Catalog And Pricing Operations](../../openspec/specs/analytics-and-operations/spec.md#requirement-auditable-catalog-and-pricing-operations) and [Internal-Admin Diagnostics And Recovery](../../openspec/specs/analytics-and-operations/spec.md#requirement-internal-admin-diagnostics-and-recovery).

## Admin Bootstrap And Recovery

The seed script creates no users or admins. To make the first internal admin, sign in once so the account exists, then run:

```bash
mix users.promote_admin user@example.com
```

Once an admin can sign in, `/admin` → Product Access is the normal way to change a user's free or premium tier and internal admin flag. Two Mix tasks remain as compatibility and recovery paths for when the browser workflow is unavailable:

| Command | What It Does |
| --- | --- |
| `mix users.promote_admin EMAIL` | Makes an existing user an internal admin. |
| `mix users.grant_analytics EMAIL` | Sets an existing user to the premium tier, which grants premium analytics. |

Both fail with a clear message when no user has that email.

## Catalog And Pricing Operations

Catalog freshness and pricing freshness are separate persisted paths. Snapshot and pricing runs record an audit row: catalog refreshes in `catalog_imports`, pricing refreshes in `catalog_pricing_refreshes`, each linked to its Oban job.

### Scheduled Jobs

While Phoenix is running, Oban runs three scheduled workers, configured in `src/config/config.exs`:

| Worker | Cadence | Queue | What It Does |
| --- | --- | --- | --- |
| Catalog snapshot refresh | `@weekly` | `catalog_refresh` | Refreshes the catalog from Scryfall's full `default_cards` snapshot. |
| Smart-signal evaluation | `@daily` | `catalog_signal` | Checks Scryfall evidence for catalog changes, then queues, reuses, skips, or fails closed against the snapshot-refresh path. |
| Pricing refresh | `@daily` | `pricing_refresh` | Updates normalized prices, finish availability, and the pricing part of each stored print payload, without rerunning the catalog import. |

The signal rules are in [Conservative Catalog Refresh Signals](../../openspec/specs/analytics-and-operations/spec.md#requirement-conservative-catalog-refresh-signals). Oban prunes finished job rows after seven days; the audit rows stay.

Operator rules that hold for every trigger:

- A request that matches incomplete work of the same kind reuses the existing job instead of stacking new work. Catalog refreshes match by source kind, pricing refreshes by source file, and signal evaluations by any incomplete evaluation.
- When the upstream `default_cards` dataset has not changed, a snapshot or pricing refresh records a `skipped` audit row instead of claiming new data.
- Pricing refresh needs a completed catalog import first, so the `/admin` pricing button stays disabled until local prints exist.

### Operator Console

`/admin` and `/admin/jobs/:id` sit in the browser pipeline, behind sign-in, inside the admin-only `live_session :require_admin_user`. A signed-in user who is not an admin is redirected with an error flash.

`/admin` groups its controls by domain:

- **Refresh health:** one summary across pricing and card data of the latest success, open failures, and queue state.
- **Pricing:** daily price freshness, recent pricing jobs, and a button to queue a pricing-only refresh.
- **Card Data:** weekly snapshot freshness and recent catalog jobs. Three power tools queue work through the same persisted catalog-refresh job: a snapshot refresh, a local snapshot import from file paths that must exist on the server running Phoenix, and an import of the committed seed. The seed import is skipped, with no audit row, when the latest successful import is a full snapshot or already matches the committed seed (the same rule as `mix catalog.bootstrap mtg` without `--force`). A Smart signals subsection lists recent signal evaluations; loading the page never evaluates signals.
- **Product Access:** user lookup, the current tier and capabilities, and updates to the premium tier and the internal admin flag.
- **Usage:** bounded summaries and recent activity from persisted product events and analytics snapshots.

Failed (retryable or discarded) refresh jobs can be retried, and jobs that have not started (available or scheduled) can be cancelled, from `/admin` or the job page. `/admin/jobs/:id` links one refresh job to its audit evidence: import counts, source timestamps, warning summaries, and failure details. Signal evaluations that queued or reused snapshot work link to the same page.

### Command-Line And API Seams

- `mix catalog.sync mtg` queues the same persisted snapshot-refresh job. Its options are in [Phoenix Development](../development/phoenix-development.md#catalog-commands).
- `POST /api/v1/admin/catalog/mtg/import` queues seed or snapshot refresh work for an OAuth client with the `catalog:admin` scope, acting for an admin user. The generated contract at `/api/openapi` defines the request.
- Pricing refresh has no Mix task or API. Its manual control is the `/admin` button.

## Collection Export

`mix collection.export` writes a logical JSON backup of grouped collection data:

```bash
mix collection.export
mix collection.export --user-email user@example.com --path tmp/backups/one-user.json
```

- By default it exports every user to `tmp/backups/collection-export-<timestamp>.json`, relative to where you run it. `tmp/` is ignored by Git.
- `--user-email` limits the export to one user, and `--path` (or `-p`) sets the output file.
- It prints the output path, then each exported user's email with their grouped-entry and total-copy counts.

The file holds user emails and collection data, so keep it out of Git.

## OIDC Signing-Key Audit And Rotation

Grimoire persists one OAuth/OIDC signing pair per client in PostgreSQL. Repository-owned provisioning creates RSA-3,072 keys with exponent 65,537, publishes only the public component through JWKS, and keeps a compliant key stable across seed reruns and clean restarts. Existing RSA keys must be at least 2,048 bits. Ordinary setup keeps a compliant pair and refuses to silently repair a weak, malformed, mismatched, or ambiguous one. The normative rule is [Strong Restart-Durable First-Party Signing Credentials](../../openspec/specs/identity-and-access/spec.md#requirement-strong-restart-durable-first-party-signing-credentials).

### Signing-Key Audit

Application startup audits the persisted signing state right after the repository starts and before Oban, PubSub, or the HTTP endpoint. A noncompliant pair therefore stops normal provider use, with fixed remediation guidance. Keep the application stopped and run the standalone, secret-free audit:

```bash
mix grimoire.oidc.audit_signing_credentials
mix grimoire.oidc.audit_signing_credentials --format json
```

The audit starts application configuration, JOSE, and one temporary repository connection. It does not start Grimoire, Phoenix, Oban, Boruta, or the Boruta cache. An empty provider store passes, so the first seed can create the strong documentation client.

### One-Time Key Rotation

The rotation command is a one-time local remediation for the known weak documentation-client key, not a routine online rollover. Before running it:

1. Stop Phoenix, `app-init`, schedulers, and every other database user.
2. Get a fresh audit that matches the approved inventory: one client, seven scopes, and zero `oauth_tokens`. Any drift needs a new compatibility decision.
3. Create a PostgreSQL custom-format backup outside Git with mode `0600`.
4. Bootstrap a fresh, isolated PostgreSQL 16 cluster (not another database in the source cluster), restore with `pg_restore --exit-on-error --single-transaction`, and verify roles and permissions, schema and migrations, sequences, aggregate counts, client configuration, and secret-bearing record-family fidelity without printing their values.
5. Record the Repository Owner's execution-time acknowledgement that old ID tokens will stop verifying immediately and that serving-state recovery is forward-only.

Only after that evidence exists, run:

```bash
mix grimoire.oidc.rotate_signing_credentials \
  --ack-stopped-writers \
  --ack-fresh-isolated-restore \
  --ack-approved-inventory \
  --ack-old-id-token-invalidation \
  --ack-forward-only-recovery
```

The flags assert that the external steps were completed; they do not create or verify the backup themselves. Rotation opens one temporary connection, refuses to run while other database sessions or an active application or provider cache exist, rechecks the inventory under locks, and changes only the key-associated fields plus the row timestamp in one transaction. After it commits, start the same code normally, so Boruta begins with an empty cache and loads the replacement key.

### Rotation Recovery Boundary

There is no retained-key ring or overlap: the old public key leaves JWKS at commit, so old ID tokens stop verifying immediately. Rotation does not intentionally change client registration, opaque OAuth credentials, browser sessions, users, or external identities.

Create and restore-test a mode-`0600` successor backup before separately approving best-effort deletion of the pre-rotation copy. That deletion is logical retirement, not forensic erasure from database pages, WAL, Docker storage, filesystem snapshots, or unknown backups. If the weak-key backup is ever needed, restore it only in isolation, rotate it forward again, and verify the strong state before provider use. Never restore the weak key to a serving database.

This procedure fits Grimoire's local-only hobby footprint. It provides no hosted secret management, external-consumer compatibility window, multi-instance coordination, graceful rollover, or production deployment protocol. A hosted or externally consumed provider needs a separate key-ring and operations design.

## Local Security Boundary

- The Phoenix Compose project publishes its ports on every host interface, not only loopback: `web` on 4000, `db` on `POSTGRES_PORT` (default 5432), and the Keycloak sidecar on 8081. Inside Compose, Phoenix also binds `0.0.0.0` through `GRIMOIRE_HTTP_IP`.
- Those services use local default credentials: the PostgreSQL defaults in `docker-compose.yml` and `.env.example`, and the Keycloak bootstrap admin defaults in `docker-compose.yml`. Anyone who can reach those ports from another machine can use them, so run the Compose stack only on a trusted network, or set your own values in `.env`.
- The native server binds `127.0.0.1` by default, unless `GRIMOIRE_HTTP_IP` says otherwise.
- The dev environment also mounts the Phoenix LiveDashboard at `/dev/dashboard` and the Swoosh mailbox preview at `/dev/mailbox`, without authentication.
