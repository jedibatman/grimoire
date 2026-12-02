## MODIFIED Requirements

### Requirement: Collection Diagnostics

The application SHALL emit structured collection diagnostics in a reserved event block. The collection shape step SHALL log whether it created, verified, or refused the table, naming a refusal's object class. Each collection create, update, and delete SHALL log its kind, outcome, copies added, copies removed, resulting group size, and elapsed time, and a validation refusal SHALL log only the failing field keys. Each collection import preview and apply SHALL log its outcome, rows read, importable rows, skipped rows, the skipped-row issue codes with their counts, copies added on a committed apply, and elapsed time, and the file-level issue codes of a preview or apply that has any. A collection-unavailable outcome SHALL log the collection state. Collection diagnostics MUST NOT contain card names, set codes, collector numbers, notes, card, print, or owner identifiers, submitted values, or request bodies.

#### Scenario: Log a committed update

- **WHEN** an owner's update commits
- **THEN** one event records the update kind, copies added and removed, resulting group size, and elapsed time without any card content or identifier

#### Scenario: Log a validation refusal

- **WHEN** a create fails validation on `finish` and `notes`
- **THEN** the event names the field keys `finish` and `notes` and no submitted value

#### Scenario: Log a shape refusal

- **WHEN** the collection shape step refuses a mismatched table
- **THEN** the event names the differing object class and no row data

#### Scenario: Log a committed import

- **WHEN** an owner's import apply commits 120 copies from 80 importable rows and skips 3 rows
- **THEN** one event records the apply outcome, the row and skip counts, the skipped issue codes with their counts, 120 copies added, and the elapsed time, without any card content, file content, or identifier
