# Target Operations

This guide covers only the .NET 11 and Vue 3 target on `http://localhost:4100`. It does not cover the Phoenix reference app; see [Phoenix Operations](phoenix-operations.md) for that. Start, stop, and validation commands are in [Target Development](../development/target-development.md). The normative behavior is in the `delivery-and-operability` main spec, especially [Separate Liveness, Readiness, and Catalog Compatibility](../../openspec/specs/delivery-and-operability/spec.md#requirement-separate-liveness-readiness-and-catalog-compatibility).

## Health Endpoints

- `/health/live` reports process liveness only.
- `/health/ready` returns `200` when the target database is reachable and has no pending migrations. Otherwise it returns `503` with one of these `reasonCode` values:

| Reason Code | Meaning |
| --- | --- |
| `target_database_unreachable` | The platform database cannot be reached. |
| `target_migrations_out_of_date` | The platform database has pending migrations. |
| `target_readiness_probe_failed` | The readiness probe failed for another reason. |

The readiness body also carries `status`, `platform` (database and migration state), `catalog.state`, and `traceId`. `pnpm target:status` prints it.

Catalog state never makes readiness fail, so a clean target is ready with catalog `absent`. Readiness waits at most 2 seconds for the catalog check and reports `incompatible` if it has not answered, so a slow or unreachable legacy host cannot hold up the health check.

## Catalog States

Catalog state is probed on each request. Until it is `available`, the catalog endpoints answer `503` Problem Details with a `catalogState` member.

| State | Meaning | Remedy |
| --- | --- | --- |
| `available` | The legacy connection has the expected catalog shape, a completed card import, and a recorded inspection that matches this connection. | None. The catalog page shows results. |
| `absent` | No legacy connection is configured, or the database it names has none of the three catalog tables. This is the normal clean-start state. | Nothing, unless you want catalog data. Then [connect a legacy catalog](../development/target-development.md#connecting-a-legacy-catalog). |
| `incompatible` | The connection is configured but cannot be trusted for reads: the connection failed, the session is not read-only, some tables are missing, the shape differs from the checked-in manifest, or no matching inspection is recorded. A matching inspection has the same manifest version, fingerprint, and connection identity (host, port, database, and username). | Run `pnpm target:inspect-legacy` with the exact connection `target-web` uses, then read the [inspection outcome](#inspection-outcomes). Do not alter the database to fit. |
| `not_ready` | The shape matches, but there is no completed `mtg`/`scryfall`/`default_cards` import with sets recorded. | Point at a database whose Phoenix catalog import has completed. The target only reads, so it cannot fix this itself. |

### Inspection Outcomes

`inspect-legacy` is the only way to record a verification, and it never runs automatically. When the shape is compatible (`available` or `not_ready`), it writes the verification row to the target database and exits `0`. Otherwise it deletes any verification for that connection identity, logs a refusal, and exits `2`. It never writes to the legacy database.

A refusal names an object class and a reason:

| Object Class | Reasons | What It Means |
| --- | --- | --- |
| `connection` | `legacy_catalog_not_configured`, `legacy_catalog_probe_failed` | The connection is missing, unreachable, rejects the login, or is not a read-only session. |
| `table` | `required_table_absent`, `required_table_incompatible` | None of the catalog tables exist, or only some do. |
| `column`, `primary_key`, `index`, `foreign_key` | `required_column_incompatible`, `required_primary_key_incompatible`, `required_index_incompatible`, `required_foreign_key_incompatible` | The shape differs from what the bootstrap reads. |

When the shape and import are fine but no matching inspection is recorded, the catalog reports `incompatible` with reason `legacy_catalog_verification_required` and object class `verification`. Running the inspection again fixes it.

## Diagnostics

Logs are single-line JSON on the console with UTC timestamps and fixed event IDs. Spec: [Structured Redacted Local Diagnostics](../../openspec/specs/delivery-and-operability/spec.md#requirement-structured-redacted-local-diagnostics).

| Event ID | Event |
| --- | --- |
| `1000` | Request completed |
| `1001` | Request failed |
| `1100`, `1101` | Target started, target stopping |
| `1200` | Platform migration completed |
| `1201` | Platform readiness probe failed |
| `1202`, `1203` | Web-role privileges granted, or skipped because `Target:Platform:WebRole` is unset |
| `1300`, `1301` | Legacy inspection recorded, legacy inspection refused |
| `1900` | Process failure, written to standard error |

- Request events carry `traceId`, the route template, an outcome (`success`, `client_error`, `server_error`, or `cancelled`), `elapsedMs`, and `catalogState`.
- A process failure (`1900`) carries a fixed reason: `target_migration_connection_missing`, `target_migration_failed`, `target_inspection_failed`, `target_configuration_invalid`, or `target_startup_failed`.
- EF Core, Npgsql, static-file, and exception-middleware logging is silenced. Logs never include request bodies, cookies, tokens, connection strings, or catalog rows; the legacy connection appears only as its identity hash (a SHA-256 of host, port, database, and username).
- Every target failure response is RFC 9457 Problem Details with a `traceId` that matches the log, a fixed `type`, and a fixed `instance` URN. Unhandled exceptions become a redacted `500`. The writer falls back to `application/problem+json` even for an `Accept: text/html` request. The generated OpenAPI document, `src/backend/Grimoire.Server/openapi/grimoire-target.json`, is the wire authority for these responses.

## Reset And Rollback

Spec: [Local Reset and Recovery Boundaries](../../openspec/specs/delivery-and-operability/spec.md#requirement-local-reset-and-recovery-boundaries).

- The target volume `grimoire-target-pgdata` is disposable. `pnpm target:reset` and `pnpm target:validate` delete it; no other target command does.
- `pnpm target:stop` never deletes a volume, with or without a legacy connection.
- No target command touches the Phoenix volume, and the target never writes to a connected legacy database. Its only record of a legacy catalog lives in the target database.
- To leave no local trace of the target, run `pnpm target:stop`, then `docker volume rm grimoire-target-pgdata` and `docker image rm grimoire-target:local`. No Phoenix or product data needs reversing.

## Local Security Boundary

- Every target port binds to loopback: Compose publishes `target-db` on `127.0.0.1:55433` and `target-web` on `127.0.0.1:4100`. The native `http` profile listens on `localhost:4100`, and Vite on `127.0.0.1:5173`.
- The default database passwords in `compose.target.yml` are local-only and protect nothing beyond this machine. Override them with the `GRIMOIRE_TARGET_*_PASSWORD` variables; the stack script never reads the repository `.env`.
- Compose runs the target in the Development environment, where a fixed local principal is enabled. Anyone who can reach port 4100 acts as that user, which is why the ports stay on loopback.
- The legacy connection opens read-only sessions, and its context refuses writes. A read-only session is a default, not a permission: for a database-enforced guarantee, connect with a role that has only `SELECT` on the three catalog tables.
