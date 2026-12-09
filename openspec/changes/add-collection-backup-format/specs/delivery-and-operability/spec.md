## ADDED Requirements

### Requirement: Collection Backup Diagnostics

The application SHALL emit collection backup diagnostics in the collection event block, as events `1750` to `1754`, with `1755` to `1759` reserved. Each completed export SHALL log its transport, copies written, and elapsed time (`1750`); an export that ends after its headers were sent without completing SHALL log its transport, a reason (`database`, `write_timeout`, or `client_disconnected`), copies written, and elapsed time at warning level (`1751`). Each backup preview SHALL log its mode, completeness, copies read, the seven totals, the row issue codes with their counts, its file-level issue code if any, and elapsed time (`1752`). Each successful backup apply, including one that had nothing to write, SHALL log its mode, the six applied counts, and elapsed time (`1753`), and each stale or incomplete apply its mode, outcome, and reason token (`1754`). A backup apply's retry and exhausted retry SHALL use the collection mutation retry events with the kind token `backup`. Backup diagnostics MUST NOT contain card names, set codes, collector numbers, notes, card, copy, print, or owner identifiers, file content, or request bodies.

#### Scenario: Log a committed replace

- **WHEN** an owner's replace apply commits 10 created, 2 updated, and 3 deleted copies
- **THEN** one `1753` event records mode `replace`, those counts with the unchanged, kept-newer, and skipped counts, and the elapsed time, without any card content, file content, or identifier

#### Scenario: Log an aborted export

- **WHEN** an export's database read fails after 2,000 copies were sent
- **THEN** one `1751` warning records the transport, reason `database`, 2,000 copies written, and the elapsed time
