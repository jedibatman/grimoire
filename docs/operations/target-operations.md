# Target Operations

This guide covers only the .NET 11 and Vue 3 target on `http://localhost:4100`. It does not cover the Phoenix reference app; see [Phoenix Operations](phoenix-operations.md) for that. Start, stop, and validation commands are in [Target Development](../development/target-development.md). The normative behavior is in the `delivery-and-operability` main spec, especially [Separate Liveness, Readiness, and Catalog Compatibility](../../openspec/specs/delivery-and-operability/spec.md#requirement-separate-liveness-readiness-and-catalog-compatibility).

## Health Endpoints

- `/health/live` reports process liveness only.
- `/health/ready` returns `200` once the readiness gate is open: the target database is reachable, migrated, and accepted by the target-database guard, the adopted identity shape matches, and both credentials exist and pass their audit. Otherwise it returns `503` with one of these `reasonCode` values:

| Reason Code | Meaning |
| --- | --- |
| `target_database_unreachable` | The platform database cannot be reached. |
| `target_migrations_out_of_date` | The database is reachable but pending: migrations not applied, no target-database marker, a missing credential, or `migrate` holding its lock. Run `migrate`, or let a running one finish; readiness recovers without a restart. |
| `target_readiness_probe_failed` | The readiness probe failed for another reason. |
| `target_database_refused` | The target-database guard, the adopted identity shape, or the credential audit refused a reachable database. The `1205` event names the reason. |

The readiness body also carries `status`, `platform` (database and migration state), `catalog.state`, and `traceId`. `pnpm target:status` prints it.

Catalog state never makes readiness fail, so a clean target is ready with catalog `absent`. Readiness waits at most 2 seconds for the catalog check and reports `incompatible` if it has not answered, so a slow or unreachable legacy host cannot hold up the health check.

`/api/health` is the public lightweight check for API clients: anonymous, always `200` `{"status":"ok","service":"grimoire"}`, and it reports nothing about the database or the catalog. Use `/health/ready` to diagnose the target.

## Catalog States

Catalog reads reuse one probe result for up to 5 seconds, so a fixed grant or a new inspection can take that long to show. The caller's credentials are checked before the catalog state:

- **Browser routes** (`/app-api/catalog/mtg/**`): an anonymous request gets `401` `urn:grimoire:problem:unauthenticated` with no catalog state. For a signed-in user, the routes answer `503` Problem Details (`urn:grimoire:problem:catalog-unavailable`) with `catalogState` and `catalogReason` members until the state is `available`.
- **Public routes** (`/api/v1/catalog/mtg/**`): a missing or invalid token gets `401` and a token without `catalog:read` gets `403`, both in the `errors` envelope. A valid token gets `503` `{"errors":{"detail":"The MTG catalog is unavailable. Run the target catalog inspection after the legacy catalog is ready."}}` until the state is `available`. The envelope carries no state or reason. `/health/ready` and the request log (found through the `X-Trace-Id` header) carry the state; the browser route's `503` `catalogReason` member or `pnpm target:inspect-legacy` gives the reason.

| State | Meaning | Remedy |
| --- | --- | --- |
| `available` | The legacy connection has the expected catalog shape, a completed card import, and a recorded inspection that matches this connection. | None. Once you sign in, the catalog page shows results. |
| `absent` | No legacy connection is configured, or the database it names has none of the four catalog tables. This is the normal clean-start state. | Nothing, unless you want catalog data. Then [connect a legacy catalog](../development/target-development.md#connecting-a-legacy-catalog). |
| `incompatible` | The connection is configured but cannot be trusted for reads: the connection failed, the session is not read-only, some tables are missing, the shape differs from the checked-in manifest, or no matching inspection is recorded. A matching inspection has the same manifest version, fingerprint, and connection identity (host, port, database, and username). | Run `pnpm target:inspect-legacy` with the exact connection `target-web` uses, then read the [inspection outcome](#inspection-outcomes). Do not alter the database to fit. |
| `not_ready` | The shape matches, but there is no completed `mtg`/`scryfall`/`default_cards` import with sets recorded. | Point at a database whose Phoenix catalog import has completed. The target only reads, so it cannot fix this itself. |

### Inspection Outcomes

`inspect-legacy` is the only way to record a verification, and it never runs automatically. When the shape is compatible (`available` or `not_ready`), it writes the verification row to the target database and exits `0`. Otherwise it deletes any verification for that connection identity, logs a refusal, and exits `2`. It never writes to the legacy database.

A refusal names an object class and a reason:

| Object Class | Reasons | What It Means |
| --- | --- | --- |
| `connection` | `legacy_catalog_not_configured`, `legacy_catalog_probe_failed` | The connection is missing, unreachable, rejects the login, or is not a read-only session. |
| `table` | `required_table_absent`, `required_table_incompatible` | None of the catalog tables exist, or only some do. |
| `column`, `primary_key`, `index`, `foreign_key` | `required_column_incompatible`, `required_primary_key_incompatible`, `required_index_incompatible`, `required_foreign_key_incompatible` | The shape differs from the checked-in manifest (`LegacyCatalogShape.v2.json`). |
| `extension` | `required_extension_incompatible`, `required_extension_function_absent` | `pg_trgm` or `fuzzystrmatch` is missing, is installed outside `public`, or lacks a function the search calls. |
| `privilege` | `required_privilege_missing` | The legacy reader lacks `USAGE` on `public`, `SELECT` on a catalog table, or `EXECUTE` on a search function. |

When the shape and import are fine but no matching inspection is recorded, the catalog reports `incompatible` with reason `legacy_catalog_verification_required` and object class `verification`. Running the inspection again fixes it. The manifest is now `v2`. A verification recorded against an earlier version, such as `v1`, counts as missing, so an existing connection stays `incompatible` until you run `pnpm target:inspect-legacy` again after upgrading the target.

The v2 manifest also checks the reader's privileges, including `SELECT` on `catalog_sets` and `EXECUTE` on the extension functions the search calls, which a v1 reader role may lack. The legacy reader needs these grants on the preserved database (replace `legacy_reader` with your role):

```sql
GRANT USAGE ON SCHEMA public TO legacy_reader;
GRANT SELECT ON public.catalog_imports, public.catalog_sets, public.catalog_oracle_cards, public.catalog_prints TO legacy_reader;
GRANT EXECUTE ON FUNCTION public.similarity(text, text), public.word_similarity(text, text), public.levenshtein_less_equal(text, text, integer) TO legacy_reader;
```

If the reader loses a privilege after inspection, catalog reads return the catalog-unavailable outcome with reason `legacy_catalog_privilege_denied` until the grant is restored.

## Diagnostics

Logs are single-line JSON on the console with UTC timestamps and fixed event IDs. Spec: [Structured Redacted Local Diagnostics](../../openspec/specs/delivery-and-operability/spec.md#requirement-structured-redacted-local-diagnostics).

| Event ID | Event |
| --- | --- |
| `1000` | Request completed |
| `1001` | Request failed |
| `1100`, `1101` | Target started, target stopping |
| `1200` | Platform migration completed |
| `1201` | Platform readiness probe failed |
| `1202` | Web-role privileges granted and the post-grant fact check passed |
| `1204` | Target database guard warning: a legacy connection's server identity was unreadable, so host, port, and database name were compared instead |
| `1205` | Target database refused, with a fixed `reason` and `objectClass` |
| `1206` | Readiness gate opened |
| `1207` | Readiness pending, with a fixed `reason` (logged when the reason changes) |
| `1208` | Target-database marker stamped (`created`, `adopted`, or `restamped`) |
| `1209` | Credentials provisioned, with the number created by this run |
| `1300`, `1301` | Legacy inspection recorded, legacy inspection refused |
| `1310` | Legacy identity inspected by `inspect-legacy-identity`: shape match or the mismatched object class, with aggregate counts only on a match |
| `1400` | `AccountAccessRequested`: an access request was accepted, with outcome `sent` or `suppressed` (the per-email mail cap) |
| `1401` | `AccountMagicLinkConsumed`: outcome `signed_in`, `confirmed`, `invalid`, or `refused_mixed_state` (an unconfirmed user with a stored password) |
| `1402` | `AccountSessionIssued`: a browser session was created, with its authentication method |
| `1403` | `AccountSessionReissued`: a session at least 7 days old was reissued under a new key |
| `1404` | `AccountSessionEnded`: a logout request (`DELETE /app-api/account/session`) |
| `1405` | `IdentityRateLimited` (warning): an identity limit refused a request; the route names it (`identity_access_requests`, `identity_password_sessions`, `identity_password_failures`, `identity_email_change_requests`, `identity_external_starts`, `identity_external_approval_previews`, or `accounts_oauth_token`) |
| `1406` | `AccountMailUndelivered` (warning): account mail was dropped because no mail adapter is configured outside the Development preview |
| `1407` | `AccountSessionsPruned`: expired sessions and one-time tokens were deleted, with both counts; a failed run logs a warning with outcome `failed` and zero counts |
| `1408` | `AccountPasswordSignIn`: outcome `signed_in`, `signed_in_rehashed`, or `invalid` |
| `1409` | `AccountPasswordReplaced`: a password was replaced and the user's other sessions and links revoked |
| `1410` | `AccountEmailChange`: outcome `requested`, `confirmed`, `invalid`, or `session_gone` |
| `1411` | `AccountLocaleChanged`: a locale preference was saved |
| `1412` | `AccountAdministratorPromoted`: a `promote-admin` outcome, `promoted` or `already_administrator`, or `user_not_found` as a warning |
| `1413` | `AccountAccessUpdated`: an administrator-status or product-tier update (no route or runtime mode makes one yet), with the user ID and outcome `updated`, `unchanged`, `user_not_found`, `final_administrator`, or `unknown_product_tier` |
| `1414` | `AccountExternalStart`: an external sign-in or link start, with the provider slug, the intent (`login` or `link`), and an outcome such as `redirected`, `unknown_provider`, `antiforgery`, `reauthentication_required`, or `provider_unreachable` |
| `1415` | `AccountExternalCallbackFailed` (warning): a provider callback or discovery document was refused, with a fixed reason: `failed`, `issuer_mismatch` (the discovery issuer is not the configured `Authority`), `response_invalid` (not a GET with only a `code` or `error`), `state_replayed`, `state_expired`, `state_unconsumed`, `state_store_full`, `claims_too_large`, `ticket_invalid`, or `ticket_store_full`. The underlying error is never logged. |
| `1416` | `AccountExternalCompleted`: a completed external ceremony, with an outcome such as `signed_in`, `provisioned`, `approval_sent`, `approval_suppressed` (the approval mail cap), `linked`, or a refusal such as `email_unverified`, `owned_elsewhere`, or `provider_mismatch` (an identity stored under another provider) |
| `1417` | `AccountExternalApproval`: an approval preview or consumption, such as `previewed`, `approved`, `invalid`, or `provider_mismatch` |
| `1418` | `AccountExternalIdentityUnlinked`: outcome `unlinked`, `not_found`, `last_sign_in_method`, or `session_gone` |
| `1419` | `ProviderClientsReconciled`: `migrate` reconciled the client manifest, with outcome `reconciled` or `unchanged` and the counts created, updated, rotated, and unchanged; never a client ID or secret |
| `1420` | `ProviderEntriesPruned`: the hourly pruning removed provider tokens and authorizations, with both counts; a failed run logs a warning with outcome `failed` and zero counts |
| `1430` | `AuthorizationGranted`: a signed-in browser got an authorization code, with the client ID and user ID |
| `1431` | `AuthorizationContinuationStored`: an authorization request was kept and the browser sent to sign-in, with outcome `sign_in_required`, `prompt_login`, or `max_age_expired` (the last two also signed the session out) |
| `1432` | `AuthorizationLoginRequired`: a `prompt=none` request got `login_required` |
| `1433` | `AuthorizationResumed`: `/openid/authorize/continue` sent the browser back to its stored request |
| `1434` | `AuthorizationRefused` (warning): an authorization request was refused. The local error page logs a fixed refusal (`request_too_large`, `repeated_parameter`, `continuation_missing`, `continuation_invalid`, or `continuation_expired`) or the OAuth error code, such as `invalid_request` for an unknown client or redirect URI; `invalid_max_age` is a malformed `max_age` returned to the client as `invalid_request` |
| `1900` | Process failure, written to standard error |

- Identity events (`1400`–`1420` and `1430`–`1434`) log under the `Grimoire.Server.Identity` category at information level unless marked as warnings; `1419` is written by `migrate` under its client step's own category. They never carry an email, token, code, cookie, key material, or request parameter apart from the validated client ID. The OpenID Connect handler's own log category is silenced, because its errors carry upstream exception text, and the `OpenIddict` and `Microsoft.IdentityModel` categories log only warnings and errors.
- Request events carry `traceId`, the route template, an outcome (`success`, `client_error`, `server_error`, or `cancelled`), `elapsedMs`, and `catalogState`. A catalog read on either transport, refused or not, logs only this one event, with the catalog state it saw; nothing logs the search text, filter values, identifiers, or catalog payloads.
- Every `/api/v1/**` and `/api/health` response carries an `X-Trace-Id` header holding the request event's `traceId`, so a public client can quote it while the `errors` envelope stays free of diagnostics.
- A process failure (`1900`) carries a fixed reason: `target_migration_connection_missing`, `target_migration_web_role_missing` (`migrate` without `Target:Platform:WebRole`), `target_database_refused` (the target-database guard, the adopted identity shape, or the credential audit refused the database, at startup or after it), `target_migration_failed`, `target_inspection_failed`, `target_promotion_failed` (any other `promote-admin` failure, such as an unreachable database), `target_configuration_invalid` (including a `migrate` flag such as `--adopt-existing-identity` passed to another mode), `target_client_manifest_invalid` (`migrate` found no usable `Identity:Issuer`, a malformed client, or an unset secret variable, before any change, or a stored confidential client declared public, before writing any client), or `target_startup_failed`.
- A credential-audit refusal (`1205` with reason `target_credential_audit_failed`) names the failed check as its object class, for example `signing_unprotect`, `encryption_key_size`, or `jwks_key_id`, never key material.
- EF Core, Npgsql, static-file, and exception-middleware logging is silenced. When the Data Protection key ring cannot load (for example before the first `migrate`), its warning carries only a fixed message and SQLSTATE, not the Npgsql exception. Logs never include request bodies, cookies, tokens, connection strings, or catalog rows; the legacy connection appears only as its identity hash (a SHA-256 of host, port, database, and username).
- Every target failure response outside `/api/v1`, except the OAuth and OpenID Connect protocol errors and the local authorization error page, is RFC 9457 Problem Details with a `traceId` that matches the log, a fixed `type`, and a fixed `instance` URN. Unhandled exceptions become a redacted `500`. The writer falls back to `application/problem+json` even for an `Accept: text/html` request.
- `/api/v1` failures use the `errors` envelope. An unhandled exception there returns `500` `{"errors":{"detail":"Internal Server Error"}}`, still logged as `1001` with the `traceId` from `X-Trace-Id`.
- The generated OpenAPI documents are the wire authority for these responses: `src/backend/Grimoire.Server/openapi/grimoire-target.json` for the application routes and `src/backend/Grimoire.Server/openapi/grimoire-public.json` for `/api/health` and `/api/v1`.

## Reset And Rollback

Spec: [Local Reset and Recovery Boundaries](../../openspec/specs/delivery-and-operability/spec.md#requirement-local-reset-and-recovery-boundaries).

- The target volume `grimoire-target-pgdata` is disposable. `pnpm target:reset` and `pnpm target:validate` delete it, and so does a direct `node scripts/target/stack.mjs restart-gates` run, whose last phase resets it; no other target command does.
- `pnpm target:stop` never deletes a volume, with or without a legacy connection.
- If a re-stamp (`--restamp-target-marker`) fails its post-grant fact check, the marker stays re-stamped and web stays pending until you fix the offending grant and rerun `migrate`.
- Dropping and recreating the target database while web runs with its readiness gate open needs a web restart; web checks the database again only while the gate is closed.
- No target command touches the Phoenix volume, and the target never writes to a connected legacy database. Its only record of a legacy catalog lives in the target database.
- To leave no local trace of the target, run `pnpm target:stop`, then `docker volume rm grimoire-target-pgdata` and `docker image rm grimoire-target:local`. No Phoenix or product data needs reversing.

## Target Identity Credentials

The provider ([Target Identity Provider](../architecture.md#target-identity-provider)) signs with one RSA-3072 key using RS512 and encrypts codes and refresh tokens with one AES-256 key. Both live in `grimoire_identity.credentials`, with their private material protected by the Data Protection key ring in `grimoire_platform.data_protection_keys`, so a dump of the target database alone can forge cookies and tokens. `migrate` creates each key only when none exists, and web never creates one. Web audits both before its readiness gate opens and refuses the database if the audit fails ([Health Endpoints](#health-endpoints)). Because the keys live in the database, key identifiers and refresh tokens survive web restarts; sessions do too. Web reads the keys once, when its gate opens, so changing the rows needs a web restart.

No rotation command ships. To replace both keys, which rejects every access and refresh token issued before, run these from the repository root:

1. Stop web: `pnpm target:stop`, or stop the `http` profile in the native loop. Deleting the rows under a running web is not enough, because it keeps the keys it read.
2. With only `target-db` up, delete the rows as the database administrator:

   ```bash
   docker compose --project-name grimoire-target --file compose.target.yml \
     --env-file scripts/target/compose.env up --detach --wait target-db
   docker compose --project-name grimoire-target --file compose.target.yml \
     --env-file scripts/target/compose.env exec target-db \
     psql -U postgres -d grimoire_target -c 'DELETE FROM grimoire_identity.credentials;'
   ```

3. Run `migrate`, then start web: `pnpm target:start` does both (add `--no-build` to reuse the existing image), or run the `migrate` and then the `http` launch profile.

Browser sessions survive the reset. `pnpm target:reset` also produces new keys, along with everything else in the volume.

- **Client secrets.** A confidential client names the environment variable that holds its secret ([Configuring Local Clients](../development/target-development.md#configuring-local-clients)), and the client store keeps only a hash. To rotate it, stop web, change the variable, rerun `migrate`, and start web again. A web left running can issue a token under the old secret while `migrate`'s transaction is open, and that token survives. In one transaction, `migrate` revokes that client's authorizations and tokens first and replaces the hash last, so the old secret and everything issued under it stop working at once; a failed rotation leaves that client unchanged, and the next run repeats it. `migrate` fails with `target_client_manifest_invalid` while the variable is unset, and Compose passes no such variable to `target-migrate`.
- **Issuer.** Registered redirect URIs resolve against the `Identity:Issuer` that `migrate` reads, so after changing the issuer, rerun `migrate` with the value web uses. Compose sets `Identity__Issuer` to `http://localhost:4100` on both `target-migrate` and `target-web`.
- **Expired key ring.** Web reads the credentials before its readiness gate opens, while nothing may write. If Data Protection wants a new key at that moment (there is no usable default key, or the default key has about 72 hours or less left with no successor), the write is refused, and web refuses the database with `1205` `target_credential_audit_failed` (object class `signing_unprotect` or `encryption_unprotect`) and exits. A web that uses Data Protection in that period adds the successor itself, so this follows a long stop or an idle web, about 87 days after the newest key was created. To recover, stop web, run `migrate`, which loads the key ring with write access so Data Protection adds the key it wants, then start web soon after. `pnpm target:start` runs `migrate` before web; in the native loop, run the `migrate` and then the `http` launch profile. Nothing is deleted, and the credentials and their key identifiers stay the same.

### Target Database Identity

Every runtime mode that writes to the target database runs the target-database guard first; the read-only preflight below does not. The guard identifies a database by the server's `system_identifier` and the database name so another host alias for the same database does not hide it, and compares it with the identity stamped on the `grimoire_platform.target_database_marker` row ([Target Persistence And Database Roles](../architecture.md#target-persistence-and-database-roles)). Each refusal logs `1205` with a fixed reason, then `1900` `target_database_refused`, and changes nothing. Two `migrate` flags change the marker, and both need the exact value that the read-only preflight prints for that database, so a clone with the same database name does not match.

- **Preflight.** `migrate --print-target-identity` opens a read-only session on the migration connection, runs no migration or guard rule, writes nothing, and prints `<server-identity>:<database>`. It works on any database, marked or not.
- **Session check.** A run with either flag takes the `migrate` lock, then refuses with `target_database_busy` while any other client session is connected to the database. Stop web first. An autovacuum worker can cause the same refusal; retry.

#### Re-Stamping A Restored Database

A target database restored from a dump onto another server, or under another database name, no longer matches its marker: web and `migrate` refuse it with `target_marker_mismatch`. The dump also carries the key ring and credentials, so handle it as a secret. To accept the restored database under Compose, from the repository root:

1. Stop web and start only the database:

   ```bash
   pnpm target:stop
   docker compose --project-name grimoire-target --file compose.target.yml \
     --env-file scripts/target/compose.env up --detach --wait target-db
   ```

2. Print its identity, then re-stamp with exactly that value:

   ```bash
   docker compose --project-name grimoire-target --file compose.target.yml \
     --env-file scripts/target/compose.env run --rm --no-deps target-migrate migrate --print-target-identity
   docker compose --project-name grimoire-target --file compose.target.yml \
     --env-file scripts/target/compose.env run --rm --no-deps target-migrate \
     migrate --restamp-target-marker <server-identity>:<database>
   ```

3. Start web: `pnpm target:start --no-build`.

The re-stamp keeps the marker's origin, records the previous identity, verifies the adopted identity shape, and logs `1208` `restamped`. It then runs the remaining `migrate` steps, including the grants and the post-grant fact check, which a restore onto another server needs. It refuses with `target_restamp_marker_missing` when there is no marker, `target_opt_in_mismatch` when the value differs from the printed identity, `target_phoenix_markers_present` when a `created` marker sits on a database with Phoenix tables, and `target_identity_shape_mismatch` when the adopted tables differ from the manifest. [Reset And Rollback](#reset-and-rollback) covers a re-stamp whose fact check fails. If you started the stack with `GRIMOIRE_TARGET_*_PASSWORD` or `GRIMOIRE_TARGET_IMAGE` overrides, set the same values for these commands.

#### Adopting Existing Identity Tables

`migrate --adopt-existing-identity <server-identity>:<database>` takes over a database that already holds `public.users` and `public.external_identities` but has no marker, such as the canonical Phoenix database. It verifies both tables against the manifest by exact equality, changes nothing in them, stamps the marker `adopted`, and runs the remaining `migrate` steps. After that, the guard accepts the database's Phoenix tables. Run it with the migration connection pointing at that database: stop every other client of the database, run the preflight, then pass its output to the flag. It refuses with `target_opt_in_marker_present` when a marker exists, `target_opt_in_nothing_to_adopt` when neither table exists, `target_opt_in_mismatch` when the value differs from the printed identity, and `target_identity_shape_mismatch` when the tables differ from the manifest.

Adoption is the cutover path: the `cut-over-and-retire-phoenix` change will run it against the canonical database, and the integration tests run it on disposable fixtures. Until then the target writes only to its own database, so never point it at the Phoenix database. Without the flag, the guard refuses that database (`target_phoenix_markers_present` or `target_adopted_tables_unmarked`).

## Target Identity Administration

`promote-admin` grants internal-administrator status to an existing confirmed user; it is how a clean target gets its first administrator. It runs as the web role behind the target-database guard, then checks the marker's manifest version and the adopted identity shape before it writes. With the stack running (`pnpm target:start`):

```bash
docker compose --project-name grimoire-target --file compose.target.yml \
  --env-file scripts/target/compose.env run --rm --no-deps target-web promote-admin --email <address>
```

If you started the stack with `GRIMOIRE_TARGET_*_PASSWORD` or `GRIMOIRE_TARGET_IMAGE` overrides, set the same values for this command. In the native loop, with `target-db` up and `migrate` run, use the `http` launch profile instead:

```bash
dotnet run --project src/backend/Grimoire.Server --launch-profile http -- promote-admin --email <address>
```

| Exit Code | Meaning |
| --- | --- |
| `0` | The user was promoted or was already an administrator (event `1412`). |
| `2` | No confirmed user has that email; nothing changed. Sign in once with a magic link to confirm the account, then rerun. |
| `1` | A process failure (`1900`): `target_configuration_invalid` for a missing or repeated `--email`, `target_database_refused` when the guard, marker version, or identity shape refuses the database, or `target_promotion_failed` otherwise. Nothing changed. |

Logs never include the email. There is no demotion command.

## Local Security Boundary

- Every target port binds to loopback: Compose publishes `target-db` on `127.0.0.1:55433` and `target-web` on `127.0.0.1:4100`. The native `http` profile listens on `localhost:4100`, and Vite on `127.0.0.1:5173`.
- The default database passwords in `compose.target.yml` are local-only and protect nothing beyond this machine. Override them with the `GRIMOIRE_TARGET_*_PASSWORD` variables; the stack script never reads the repository `.env`.
- Compose runs the target in the Development environment, which turns on the `/dev/mailbox` mail preview. The preview shows every sign-in link, so anyone who can reach port 4100 can sign in as any account; that is why the ports stay on loopback. Host filtering accepts only `localhost`, `127.0.0.1`, and the `Identity:Issuer` host, so a DNS-rebinding page in your browser gets `400` instead of reaching `/dev/mailbox` or `/app-api/**`. Startup refuses the preview in any other environment.
- The legacy connection opens read-only sessions, and its context refuses writes. A read-only session is a default, not a permission: for a database-enforced guarantee, connect with a role that has only the grants listed under [Inspection Outcomes](#inspection-outcomes).
