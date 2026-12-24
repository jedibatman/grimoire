## ADDED Requirements

### Requirement: Shared ManaBox CSV Contract Fixtures

The repository SHALL keep the ManaBox CSV import's fixtures in `src/contracts/manabox-csv/v1/`, outside every platform's test tree, so that every Grimoire client that imports ManaBox CSV reads the same files. The folder SHALL hold the CSV files, `catalog.json` (the print facts the cases assume: id, Oracle card id, name, face names, set code, collector number, and advertised finishes), `messages.json` (the message of every file-level code, row error, and warning), `name-keys.json` (input and expected key vectors for the name, set code, and collector number keys the import resolves by), and `cases.json` (every case and its expected outcome). Each case SHALL name its file (or a generation rule for a file too large to commit), its platforms, and its catalog, and SHALL state the expected completeness, file-level issue, each row's line, status, resolved print, set code, collector number, finish, condition, and copies, every issue with its severity, code, line, and details, and the totals. Expected outcomes SHALL live only in `cases.json` and `name-keys.json`, never only in test code, and SHALL be recorded from the web's own output. The .NET tests SHALL run every case marked for the web against PostgreSQL, and SHALL fail when the web's messages differ from `messages.json` or its keys differ from `name-keys.json`. A change to a ManaBox import rule SHALL change or add a case in the same change.

#### Scenario: Run the shared cases on the web

- **WHEN** the .NET test suite runs
- **THEN** every `cases.json` case marked for `web` previews with exactly its expected outcome, and the outcomes are the ones the web produced before the fixtures moved

#### Scenario: A message drifts

- **WHEN** a change rewords the web's `finish_unavailable` message without changing `messages.json`
- **THEN** the messages drift test fails

### Requirement: Shared ManaBox Text Rules

When a Grimoire client that is not built on .NET reads or writes a backup file or reads a ManaBox CSV file, it SHALL apply the web's text rules to that file's text exactly, never its platform's own Unicode data or locale rules: the backup's trim set and upper case as "Grimoire Collection Backup Format Version 1" states them; for ManaBox fields, trimming by the same 25-code-point trim set; for ManaBox header names and field values the web compares ignoring case, comparison of each scalar's simple invariant upper case from the shared case table, except that U+017F is left as it is (the web's `OrdinalIgnoreCase` in production's invariant globalization mode); and for print resolution, the web's name, set code, and collector number keys (trim, full lower or upper case per scalar with no final-sigma or locale rule, the spaced `/` and `//` separator rewrite, and ASCII whitespace collapsed). The case mappings SHALL come from the repository's shared case table. A .NET test SHALL fail when the web's `OrdinalIgnoreCase` folds a scalar below U+0250 differently from that rule (a difference at or above U+0250, where the web's own hosts' Unicode data differ, is tolerated and counted, and so is U+019B when only the shared case table folds it, because an ICU older than Unicode 16 lacks its upper case), or when the web's field trimming stops equalling the trim set over the characters its ManaBox parser admits. This requirement covers only reading and writing those files.

#### Scenario: A header uses the long s

- **WHEN** a ManaBox file's header names `Set code` with its `s` written as U+017F
- **THEN** no client matches the column, as the web's `OrdinalIgnoreCase` does not, and the file fails with `unsupported_csv_header`

#### Scenario: A name uses the Kelvin sign

- **WHEN** a ManaBox row resolved by set code and collector number names the card with a Kelvin sign (U+212A) for `K`
- **THEN** every client's name key lower-cases it to `k`, and the name check passes as it does on the web

#### Scenario: The web's compare drifts from the table

- **WHEN** a .NET runtime update changes how `OrdinalIgnoreCase` folds one scalar below U+0250, other than U+019B on a host whose ICU lacks its upper case
- **THEN** the .NET text rules test fails
