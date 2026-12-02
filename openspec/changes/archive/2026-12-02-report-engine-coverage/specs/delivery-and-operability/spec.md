## MODIFIED Requirements

### Requirement: Structured Redacted Local Diagnostics
Request and lifecycle logs SHALL be structured JSON containing UTC time, severity, event identifier, trace identifier, route, outcome, elapsed time, and relevant compatibility state. Logs and Problem Details MUST NOT include request bodies, cookies, tokens, passwords, connection strings, private keys, or catalog payloads.

- **Catalog operations** SHALL use event identifiers in the reserved 1500–1599 block: import prepared, skipped, completed, and failed; bootstrap no-op; pricing; signal decision; and the rules support manifest's load (1500) and unavailability (1501), in a support sub-block of 1500–1509. Each process that loads the manifest SHALL write exactly one of the two; a process that never loads it writes neither. The load event SHALL carry the manifest format, parser version, and card and row counts; the unavailability event SHALL carry its reason (`manifest_missing`, `manifest_malformed`, or `manifest_version_mismatch`) and the header's parser version and grammar digest when the file has them. Neither SHALL carry card data. Rules support snapshot builds SHALL use a sub-block of 1510–1519: built (1510), carrying the import id, card count, and elapsed time, and failed (1511), carrying the import id, failure count, backoff in seconds, outcome token, error type token, and elapsed time. Neither SHALL carry a card name, card identifier, filter value, or Oracle text.
- **Jobs** SHALL use event identifiers in the reserved 1600–1699 block: enqueued, conflict, claimed, completed, retry scheduled, discarded, cancelled, recovered, reconciled, pruned, and administrator action.
- **Fields:** these events MUST carry, where they apply, the job id, kind, queue, attempt, audit id, counts, and elapsed time.
- **Never logged:** these events MUST NOT include job arguments or other payloads, file contents, a server-local path beyond its base name, set codes beyond the bounded signal summary, or connection details.

#### Scenario: Correlate a failed request
- **WHEN** an application or `/api/v1` request fails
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

#### Scenario: Log the support manifest load
- **WHEN** a process loads the committed rules support manifest, or finds it missing, malformed, or for another parser version or grammar digest
- **THEN** it writes exactly one event, 1500 with the format, parser version, and counts, or 1501 with the reason, naming the file only by its base name and carrying no card data

#### Scenario: Log a rules support snapshot build
- **WHEN** a rules support snapshot build completes or fails
- **THEN** it writes one event, 1510 with the import id, card count, and elapsed time, or 1511 with the import id, failure count, backoff in seconds, outcome token, error type token, and elapsed time, without any card name, card identifier, filter value, Oracle text, or catalog payload
