## ADDED Requirements

### Requirement: Catalog Search Speed Gate
The app's unit tests SHALL hold each of these catalog searches, over the bundled catalog on a simulator, to under 500 ms of processor time: the first page of the first two-word prefix search after the catalog opens, the first page of a two-word prefix search that matches more cards than one page holds, and the first page and a later page of browsing by one rarity with no text. The time SHALL count the search's transactional reads on the catalog's connection and the work of the search's own task outside them, and MUST NOT count time spent waiting. A test that measures none of its search's reads, or none of its task's work, SHALL fail.

#### Scenario: The Mac is busy
- **WHEN** the whole unit test target runs on several simulators at once and a search waits for its turn
- **THEN** the wait does not count, and the search passes on the work it did

#### Scenario: Search does more work
- **WHEN** a change makes one of these searches use 500 ms of processor time or more, in its reads or in its own task
- **THEN** its test fails

#### Scenario: The measurement stops seeing the search
- **WHEN** search changes so that the test measures none of its reads
- **THEN** the test fails rather than passing on zero
