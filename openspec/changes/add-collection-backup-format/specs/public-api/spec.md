## MODIFIED Requirements

### Requirement: Bounded Public REST Surface
The system SHALL expose the public REST capability through `GET /api/health` and the following versioned operations only:

- `GET /api/v1/catalog/mtg/cards`
- `GET /api/v1/catalog/mtg/cards/{id}`
- `GET /api/v1/catalog/mtg/cards/{id}/prints`
- `GET /api/v1/catalog/mtg/cards/{id}/rules-support`
- `GET /api/v1/catalog/mtg/prints/{id}`
- `GET /api/v1/catalog/mtg/rules-support/formats`
- `GET /api/v1/catalog/mtg/rules-support/formats/{format}`
- `GET /api/v1/catalog/mtg/rules-support/formats/{format}/cards`
- `GET /api/v1/cards`
- `POST /api/v1/cards`
- `GET /api/v1/cards/{id}`
- `PATCH /api/v1/cards/{id}`
- `PUT /api/v1/cards/{id}`
- `DELETE /api/v1/cards/{id}`
- `GET /api/v1/collection/export/{format}`
- `POST /api/v1/admin/catalog/mtg/import`

The interactive documentation page and its public OpenAPI document are governed by the `Interactive API Documentation` requirement of this capability and are not REST operations. Interactive browser and session routes, other documentation, OAuth/OIDC protocol, development, and non-REST transport routes MUST remain outside this capability specification.

#### Scenario: Enumerate the public REST operations
- **WHEN** a client discovers the complete supported public REST surface
- **THEN** it contains every method and path listed by this requirement, including both `PATCH` and `PUT` for card updates, the four rules support operations, and the collection export

#### Scenario: Read lightweight health
- **WHEN** any caller sends `GET /api/health`
- **THEN** the system returns `200` with `{"status":"ok","service":"grimoire"}` without requiring authentication

### Requirement: JSON Envelopes and Error Outcomes
The system SHALL return JSON resource results under a top-level `data` member, except that catalog search and the rules support card list MUST return both `data` and `meta`, the health response MUST use its direct lightweight object, and the collection export MUST return the exported file itself, unwrapped, as "Collection Export Contract" defines. A card create or update request that omits the required top-level `card` object MUST return `400` with string `errors.detail`. A catalog read with a malformed identifier or overlong search text, as defined by the catalog contracts, or a rules support read with an invalid filter, as defined by "MTG Card Rules Support Contract", MUST return `400` with string `errors.detail`. A present top-level `card` object whose values fail collection validation MUST return `422` with a top-level `errors` object whose field entries are arrays of strings. Missing or hidden resources MUST return `404` with string `errors.detail`, and unavailable catalog reads, including rules support reads while rules support is unavailable, MUST return `503` with string `errors.detail`.

#### Scenario: Return a validation error envelope
- **WHEN** an authenticated card mutation contains a top-level `card` object whose values fail collection validation
- **THEN** the system returns `422` with field-specific message arrays under `errors`

#### Scenario: Reject a missing card wrapper
- **WHEN** an authenticated card create or update request omits the required top-level `card` object
- **THEN** the system returns `400` with string `errors.detail`

#### Scenario: Return a missing-resource envelope
- **WHEN** an authenticated caller requests a resource that is absent or not visible to that caller
- **THEN** the system returns `404` with `errors.detail` and does not reveal a different response for another owner's resource

#### Scenario: Return a catalog-readiness envelope
- **WHEN** an authenticated caller invokes a catalog read before the local MTG catalog is ready
- **THEN** the system returns `503` with `errors.detail` instead of an empty successful catalog result

#### Scenario: Return a rules-support-unavailable envelope
- **WHEN** an authenticated caller invokes a rules support read while the manifest is unavailable
- **THEN** the system returns `503` with `errors.detail` and `errors.reason` instead of a result that reports every card as not supported

#### Scenario: Return an unwrapped backup
- **WHEN** a caller with `cards:read` exports their collection as `grimoire-backup`
- **THEN** the body's top-level object is the backup document, with `format` and `copies` members and no `data` member

## ADDED Requirements

### Requirement: Collection Export Contract
The system SHALL expose `GET /api/v1/collection/export/{format}` ahead of the versioned not-found fallback, under the shared bearer policy for `cards:read`, with `{format}` matching only the export formats the `collection-portability` capability registers (`grimoire-backup` and `manabox-csv`); any other value MUST fall to the versioned not-found fallback's `404` envelope during routing, for any caller, before the bearer policy runs. It SHALL pass the authenticated internal user to that capability's export pipeline and SHALL answer `200` with that owner's collection as the named format's file, with the format's `Content-Type`, `Content-Disposition: attachment` and the format's file name, and `Cache-Control: no-store`, streamed without buffering the whole file: for `grimoire-backup`, one Grimoire collection backup, version 1, as `application/vnd.grimoire.collection-backup+json` named `grimoire-YYYY-MM-DD.grimoirebackup`; for `manabox-csv`, the ManaBox CSV export as `text/csv; charset=utf-8` named `grimoire-manabox-YYYY-MM-DD.csv`. It SHALL check the scope first and collection availability second, both before any byte of the body is sent: a missing or invalid token MUST answer the `401` `invalid_token` envelope, a token without `cards:read` the `403` `insufficient_scope` envelope naming it, and an unavailable collection `503` with string `errors.detail`. It SHALL take no query parameters and SHALL ignore any it receives. The public OpenAPI document SHALL describe the operation with the `format` path parameter as an enumeration of the registered ids, the `cards:read` scope, a `200` response of both media types, and the `401`, `403`, `404`, and `503` outcomes.

#### Scenario: Export with a bearer token
- **WHEN** a caller with `cards:read` sends `GET /api/v1/collection/export/grimoire-backup`
- **THEN** the system answers `200` with a version 1 backup holding exactly that caller's copies and the attachment headers

#### Scenario: Export ManaBox CSV with a bearer token
- **WHEN** a caller with `cards:read` sends `GET /api/v1/collection/export/manabox-csv`
- **THEN** the system answers `200` with `text/csv; charset=utf-8`, the file name `grimoire-manabox-YYYY-MM-DD.csv`, and the ManaBox CSV header as the first line

#### Scenario: Export an unknown format
- **WHEN** a caller with `cards:read`, or a caller with no token, sends `GET /api/v1/collection/export/zip`
- **THEN** the system answers the versioned `404` envelope and reads no collection data

#### Scenario: Export without the scope
- **WHEN** a caller whose token has `cards:write` but not `cards:read` sends the export
- **THEN** the system answers `403` with `errors.required_scopes` holding `cards:read`, and sends no file

#### Scenario: Export with a browser session only
- **WHEN** a browser with a valid application session cookie and no bearer token sends the export
- **THEN** the system answers the `401` `invalid_token` envelope

#### Scenario: Export while the collection is unavailable
- **WHEN** a caller with `cards:read` sends the export while the collection shape is not current
- **THEN** the system answers `503` with `errors.detail` and no file byte
