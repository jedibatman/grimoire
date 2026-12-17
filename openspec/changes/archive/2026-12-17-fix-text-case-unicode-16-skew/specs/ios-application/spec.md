## MODIFIED Requirements

### Requirement: Web Text Case Table For The Phone
The repository SHALL keep, in `src/contracts/text/case-v1.json`, every Unicode scalar value whose full or simple lower case (the web's `TextCaseMapping.Downcase` and `Rune.ToLowerInvariant`) or full or simple upper case (`TextCaseMapping.Upcase` and `Rune.ToUpperInvariant`) differs from itself, with those mappings. The table SHALL be written by the web's code in .NET's invariant globalization mode, as production runs, since production loads no ICU. A .NET test SHALL fail, on any host, when a scalar that both the file and the host map has a different mapping, or when any of `TextCaseMapping`'s own overrides (U+0130's lower case, its SpecialCasing upper-case entries, and U+0131's upper case) differs; a scalar that only one side maps SHALL be tolerated when it is at or above U+0250, or when it is U+017F's upper case, or U+019B's upper case in the table alone, because a host that loads ICU can map letters that invariant mode does not, and an ICU older than the runtime's Unicode data can miss letters that invariant mode maps (U+019B gained its upper case, U+A7DC, in Unicode 16); any other one-sided scalar below U+0250 SHALL fail the test. The phone's collection, catalog, and import code (name order, search, set codes, ManaBox keys) SHALL lower-case and upper-case text from this table, generated into its Swift source with a drift check that runs without Xcode, and MUST NOT use its system's Unicode case data. Code that mirrors the recognition lab's own casing is outside this rule.

#### Scenario: The web's mapping changes
- **WHEN** a change alters `TextCaseMapping.Downcase` for U+0130, or the mapping of a code point that both the table and the host map, without rewriting the table
- **THEN** the .NET table test fails

#### Scenario: A newer host ICU
- **WHEN** the test runs on a host whose ICU maps a letter, such as U+A7CE (added in Unicode 17), or upper-cases U+017F to `S`, that the table, written in invariant mode, does not
- **THEN** the test passes and reports the tolerated code points, while a one-sided entry for any other code point below U+0250, apart from U+019B's upper case in the table alone, fails it

#### Scenario: A host ICU older than the runtime's Unicode data
- **WHEN** the test runs on a host whose ICU predates Unicode 16, so it does not upper-case U+019B, while the table, written in invariant mode, does
- **THEN** the test passes and reports U+019B's upper case as tolerated, while a host that upper-cases U+019B when the table does not still fails it

#### Scenario: The generated Swift drifts
- **WHEN** the table changes and the generated Swift table is not regenerated
- **THEN** the script check in `pnpm test:scripts` fails

#### Scenario: Name order lower-cases as the web does
- **WHEN** the phone orders a group whose name holds `İ` (U+0130)
- **THEN** it compares `i̇`, as the web's `Downcase` gives, whatever Unicode version the phone's system has
