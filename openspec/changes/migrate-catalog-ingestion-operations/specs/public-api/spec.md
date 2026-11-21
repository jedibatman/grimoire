## ADDED Requirements

### Requirement: Target Administrator Catalog Import
On the target application, the system SHALL map `POST /api/v1/admin/catalog/mtg/import` as a literal route ahead of the `/api/v1` fallback, keeping the baseline administrator import contract. The `catalog:admin` scope check MUST run first and the internal-administrator check second, each with its existing envelope.

- **Request binding.** The body MUST bind loosely as a raw JSON object, so a loosely typed value is normalized rather than rejected by the binder. An empty body, JSON `null`, or a JSON value that is not an object MUST fail with `422` under `errors.source_kind`. Malformed JSON MUST return `400` with string `errors.detail`. A request that carries a non-JSON `Content-Type` MUST return `415` with string `errors.detail`, and a body over 16 KiB MUST return `413` with string `errors.detail`; a request with no `Content-Type` is read as JSON, so an empty one fails with `422` under `errors.source_kind`.
- **Request normalization.** `source` MUST be trimmed and lowercased before it is checked against `seed` and `snapshot`. A missing or unsupported source fails under `errors.source_kind`. `force` MUST be true only for JSON `true`, the string `"true"`, the string `"1"`, or the number `1`; any other value, or omission, is false. `from_file` and `sets_from_file` MUST be trimmed, and a blank or non-string value is treated as absent.
- **Server-local paths.** Each present file path MUST be absolute and MUST canonicalize, with symbolic links resolved, to a regular file inside the directory configured as `Catalog:ImportDirectory`. Otherwise, or when no import directory is configured, the request fails with `422` under the field's own name, `errors.from_file` or `errors.sets_from_file`. Files are accepted only for `snapshot`; a file path on a `seed` request fails with `422` under the field's own name.
- **Accepted response.** An accepted request returns `202` with the complete job summary under `data`. The summary's `id` MUST be the target job identity from `grimoire_operations.jobs`, and `worker` MUST be the job kind, such as `catalog.refresh`. When incomplete work already exists in the request's partition, the response MUST still be `202`, carrying the existing job's summary with `conflict` true and that job's arguments unchanged.
- **Summary values.** `domain` and `domain_label` MUST be `card_data` and `Card Data` for `catalog.refresh`, and `pricing` and `Pricing` for `catalog.pricing_refresh`. `operation` MUST be `catalog_refresh` or `pricing_refresh`. `operation_label` MUST be `Seed refresh`, `Snapshot refresh`, or `Catalog refresh` by source kind, or `Pricing refresh`. `state_label` MUST be `Queued`, `Scheduled`, `Running`, `Retryable`, `Completed`, `Cancelled`, or `Discarded` for the states `available`, `scheduled`, `executing`, `retryable`, `completed`, `cancelled`, and `discarded`.
- **Documented contract.** The public OpenAPI document MUST describe the request body with a `CatalogImportRequest` schema and the `202` response with a `CatalogRefreshJobSummary` schema that lists every job-summary field of the baseline contract with its wire type and nullability. This includes every `import_*` and `pricing_refresh_*` field, and a `domain` enumeration of `card_data` and `pricing`.

#### Scenario: Return the target job identity
- **WHEN** an internal administrator with `catalog:admin` submits `{"source": "snapshot"}` to the target
- **THEN** the target returns `202` with a summary whose `id` is the new `grimoire_operations.jobs` row's id, whose `worker` is `catalog.refresh`, whose `operation_label` is `Snapshot refresh`, whose `state_label` is `Queued`, and whose `conflict` is false

#### Scenario: Reuse incomplete import work on the target
- **WHEN** an administrator submits a snapshot import with `force` true while a snapshot refresh without force is still incomplete
- **THEN** the target returns `202` with the existing job's summary, `conflict` true, and the existing job's `force` argument still false

#### Scenario: Check the scope before administrator status
- **WHEN** a caller who is neither granted `catalog:admin` nor an internal administrator calls the target import
- **THEN** the target returns the `403` `insufficient_scope` envelope with `catalog:admin` in `errors.required_scopes`, not the administrator-required envelope

#### Scenario: Normalize loosely typed request values
- **WHEN** an administrator submits `source` as `" Snapshot "`, `force` as `"yes"`, and `from_file` as a blank string
- **THEN** the target accepts a snapshot import with `force` false and no card file

#### Scenario: Submit an import body that is not an object
- **WHEN** an administrator submits an empty body (with a JSON `Content-Type` or none), JSON `null`, or a JSON array to the target import
- **THEN** the target returns `422` with a message array under `errors.source_kind` and enqueues nothing

#### Scenario: Submit malformed JSON or another media type
- **WHEN** an administrator submits a body that is not valid JSON, or a form-encoded body
- **THEN** the target returns `400` or `415` respectively, each with string `errors.detail`, and enqueues nothing

#### Scenario: Submit an oversized import body
- **WHEN** an administrator submits an import body over 16 KiB
- **THEN** the target returns `413` with string `errors.detail` before validation, and enqueues nothing

#### Scenario: Refuse a path outside the import directory
- **WHEN** an administrator submits a snapshot import whose `sets_from_file` is relative, names a directory, or resolves through a symbolic link to a file outside `Catalog:ImportDirectory`
- **THEN** the target returns `422` with a message array under `errors.sets_from_file` and enqueues nothing

#### Scenario: Refuse a file on a seed request
- **WHEN** an administrator submits `{"source": "seed", "from_file": "/imports/cards.json"}` and that file exists in the import directory
- **THEN** the target returns `422` with a message array under `errors.from_file` and enqueues nothing

#### Scenario: Document the complete job summary
- **WHEN** a client reads the target's public OpenAPI document
- **THEN** the import operation's request body references `CatalogImportRequest`, and its `202` response references `CatalogRefreshJobSummary`, which lists every baseline job-summary field, including the `pricing_refresh_*` fields, and a `domain` enumeration of `card_data` and `pricing`
