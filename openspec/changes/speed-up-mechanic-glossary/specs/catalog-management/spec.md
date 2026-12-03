## ADDED Requirements

### Requirement: Keyword Browse Index
The `Catalog` feature SHALL answer the keyword browse that serves the mechanic glossary's example cards from an immutable in-memory index, and SHALL keep the catalog list routes on their SQL browse.

- **Key and contents.** The index SHALL be keyed by the latest completed catalog import, ordered as the rules support snapshot orders imports, and the UTC browse date. It SHALL hold every Oracle card that passes the catalog browse's base filter, in the catalog browse order for that date, together with the keyword-equality keys of each card's stored keywords. One read-only consistent read SHALL build it, and that read SHALL use the same filter and order expressions as the catalog list's SQL browse, so the database decides the order.
- **Same results.** For any keyword set, the total and the first cards the index answers SHALL equal the total and the first cards of the catalog list's keyword-filtered browse with that keyword set, on the same import and date.
- **Freshness.** Each read SHALL observe the latest completed import and the current UTC date first. It SHALL use the held index only when that index's import completed no earlier than the observed one and its date is the read's date; otherwise it SHALL wait for the build in flight, starting one if none runs, and SHALL use the index that build produced when it fits the read's import and date, checking again only when it does not. An index of an older import or of another date SHALL NOT be served.
- **Builds.** At most one index build SHALL run at a time. A completed build SHALL replace the held index unless the held index's import is newer, or is the same import with a later date. Cancelling a read SHALL NOT cancel the build, and a host shutdown SHALL cancel it. A failed build SHALL NOT be kept: its failure SHALL reach the waiting reads as a failure of the SQL browse would, a lost privilege as the catalog-unavailable outcome, and the next read SHALL start a new build.
- **Startup.** In the web host, the startup service that starts the rules support snapshot's background build SHALL also start an index build in the background once the catalog is `available`, under the same configuration switch, whether or not the support manifest is available, without delaying startup or readiness; no other role SHALL build one.
- **Memory.** The index SHALL hold only card identifiers, positions, keyword keys, its import, and its date, and the process SHALL keep at most the current index and one being built, apart from an index that a read in progress still holds. Stopping the host SHALL cancel and await every index build in flight, whichever started it.
- **Read only.** Building or reading the index MUST NOT write any row.

#### Scenario: Examples equal the catalog browse
- **WHEN** the glossary asks for example cards of a keyword set while the catalog is `available`
- **THEN** the total and the first cards equal those of the catalog list's keyword-filtered browse for the same keyword set

#### Scenario: Spellings that differ only by case
- **WHEN** stored keywords include `Flying` on one card and `flying` on another, and the glossary asks for `FLYING`
- **THEN** both cards are counted, in catalog browse order

#### Scenario: A newer import completes
- **WHEN** an index exists for one import and a newer import completes
- **THEN** the next read builds and uses an index of the newer import, and the older index is not served

#### Scenario: The UTC date changes
- **WHEN** a card's release date is the new UTC date and the first read of that date arrives
- **THEN** the read uses an index built for the new date, where that card sorts among released cards

#### Scenario: Concurrent reads share one build
- **WHEN** several reads of one import and date arrive while no index exists
- **THEN** one build runs and every read uses its index

#### Scenario: A build fails
- **WHEN** an index build fails for a reason other than a lost privilege
- **THEN** the waiting reads fail as the SQL browse would, no index is kept, and the next read starts a new build

#### Scenario: Startup builds the index
- **WHEN** the web host starts with startup builds on and the catalog `available`
- **THEN** an index build starts in the background, and readiness does not wait for it

#### Scenario: A read is cancelled during a build
- **WHEN** a read waiting for an index build is cancelled
- **THEN** the read ends, the build continues, and a later read uses the built index

#### Scenario: The host stops during a build
- **WHEN** the web host stops while an index build that a read started is running
- **THEN** the build is cancelled and awaited before the host's services are disposed

#### Scenario: A privilege is lost during a build
- **WHEN** the web role loses `SELECT` on a catalog table and an index build runs
- **THEN** catalog readiness is invalidated and the glossary detail reports the catalog-unavailable state instead of failing

#### Scenario: Startup builds are turned off
- **WHEN** the web host starts with startup builds turned off
- **THEN** no index build starts until the first read that needs one
