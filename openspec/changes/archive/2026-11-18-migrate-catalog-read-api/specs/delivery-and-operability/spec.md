## MODIFIED Requirements

### Requirement: Structured Redacted Local Diagnostics
Target request and lifecycle logs SHALL be structured JSON containing UTC time, severity, event identifier, trace identifier, route, outcome, elapsed time, and relevant compatibility state. Logs and Problem Details MUST NOT include request bodies, cookies, tokens, passwords, connection strings, private keys, or catalog payloads.

#### Scenario: Correlate a failed request
- **WHEN** a target application or `/api/v1` request fails
- **THEN** the response and structured log share a trace identifier while the log contains no prohibited value

#### Scenario: Diagnose inspection refusal
- **WHEN** legacy catalog inspection refuses an incompatible database
- **THEN** structured diagnostics identify the incompatible schema-object class and expected fingerprint version without emitting row data or credentials

#### Scenario: Log a catalog read
- **WHEN** a catalog read completes or is refused on either transport
- **THEN** one structured event records the route template, outcome, elapsed time, and, once readiness has been consulted, the catalog state, without the search text, filter values, identifiers, or any catalog payload

### Requirement: Local Reset and Recovery Boundaries
The repository SHALL document a one-command reset for the disposable target database and a non-destructive stop when a legacy catalog connection is configured. Reset automation MUST affect only the target Compose project and MUST refuse to delete an externally selected or preserved Phoenix volume. Rolling back a target change that only reads legacy catalog data SHALL require no product-data reversal, because target code performs no legacy product DML.

#### Scenario: Reset disposable target state
- **WHEN** a developer invokes the documented reset against the default target Compose project
- **THEN** only target containers and the target-specific volume are recreated

#### Scenario: Stop a legacy-connected target safely
- **WHEN** a developer stops a target configured with a separate legacy catalog connection
- **THEN** target processes stop without dropping a schema, deleting a volume, or changing a legacy product row
