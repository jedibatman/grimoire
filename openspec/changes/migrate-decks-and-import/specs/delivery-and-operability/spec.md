## ADDED Requirements

### Requirement: Target Deck Diagnostics
The target SHALL emit structured deck events in the reserved block 1800–1899: deck created, updated, and deleted; entry and commander changed; import previewed, with its mode, completeness, row count, and issue counts by severity; import applied, with its mode and mutation summary counts; import rejected as stale or incomplete, with which fingerprint or condition failed; construction deadlock retried, with its outcome; deck feature unavailable, with its state and object class; and deck shape created, adopted, verified, or refused, with the object class. Each event MUST carry the trace identifier, the outcome, and the elapsed time. Deck events MUST NOT contain import source text, uploaded file names or contents, card names, deck names or notes, Oracle card or print identifiers, or fingerprints.

#### Scenario: Diagnose a stale apply
- **WHEN** an import apply is rejected as stale
- **THEN** one structured event records the mode, which fingerprint differed, and the trace identifier that the `409` response also carries, without the source text, deck name, or any card identifier

#### Scenario: Diagnose a refused deck shape
- **WHEN** the deck shape step refuses an adopted database
- **THEN** a structured event identifies the object class and the expected manifest version without row data or credentials

#### Scenario: Prove deck event redaction
- **WHEN** the redaction suite drives every deck event with source text, file names, deck names, notes, and card names containing sentinel values
- **THEN** no sentinel appears in any emitted event
