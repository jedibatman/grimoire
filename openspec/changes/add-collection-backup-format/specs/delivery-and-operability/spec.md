## ADDED Requirements

### Requirement: Collection Export And Backup Import Diagnostics

The application SHALL emit collection export and backup import diagnostics in the collection event block, as events `1750` to `1754`, with `1755` to `1759` reserved; the ManaBox CSV import SHALL keep logging the events "Collection Diagnostics" names. Each completed export of any format SHALL log its format, transport, copies written, copies left out, and elapsed time (`1750`); an export that ends after its headers were sent without completing SHALL log its format, transport, a reason (`database`, `write_timeout`, or `client_disconnected`), copies written, and elapsed time at warning level (`1751`). Each backup preview SHALL log its mode, the file's account classification (`same`, `none`, `other`, or `unknown` when the header was not read, its `version` is not 1, or its account marker is invalid), whether the file's copy ids are used (`file`, `new`, or `unknown` when the classification is), completeness, the seven totals (copies read among them), the row issue codes with their counts, its file-level issue code if any, and elapsed time (`1752`). Each successful backup apply, including one that had nothing to write, SHALL log its mode, the file's account classification, whether the file's copy ids were used (`file` or `new`), the six applied counts, and elapsed time (`1753`), and each stale or incomplete backup apply its mode, outcome, and reason token (`1754`). A backup apply's retry and exhausted retry SHALL use the collection mutation retry events with the kind token `backup`. The export summary SHALL log no event. These diagnostics MUST NOT contain card names, set codes, collector numbers, notes, card, copy, print, or owner identifiers, account markers, file content, or request bodies, and MUST NOT say whether an insert's copy id was already held.

#### Scenario: Log a committed replace

- **WHEN** an owner's replace apply commits 10 created, 2 updated, and 3 deleted copies
- **THEN** one `1753` event records mode `replace`, the account classification, whether the file's copy ids were used, those counts with the unchanged, kept-newer, and skipped counts, and the elapsed time, without any card content, file content, or identifier

#### Scenario: Log an aborted export

- **WHEN** a ManaBox CSV export's database read fails after 2,000 rows holding 2,400 copies were sent
- **THEN** one `1751` warning records format `manabox-csv`, the transport, reason `database`, 2,400 copies written, and the elapsed time

#### Scenario: Log a ManaBox CSV export that leaves copies out

- **WHEN** an owner downloads a ManaBox CSV export that writes 100 copies and leaves 20 out
- **THEN** one `1750` event records format `manabox-csv`, the transport, 100 copies written, 20 copies left out, and the elapsed time

#### Scenario: ManaBox CSV import events are unchanged

- **WHEN** an owner previews and applies a ManaBox CSV through the moved routes
- **THEN** the application logs the same CSV import events and fields as before the move, and no `1752` to `1754` event
