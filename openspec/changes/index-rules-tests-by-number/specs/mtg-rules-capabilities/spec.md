## ADDED Requirements

### Requirement: Rule-Indexed Behavior Tests And Local Rules Anchor Check
The rules library's engine behavior tests SHALL be indexed by Comprehensive Rules number. A test SHALL declare a rule by number only, through a test-only rule attribute on the test method. The attribute SHALL expose the declared number and each of its ancestors in the rule hierarchy as a test trait, so that filtering on a number, such as 704, selects every test that declares it or a rule beneath it, such as 704.5g. A declared number MUST have the form of a rule number: three digits, optionally followed by a period and a numbered subrule, and optionally one lowercase letter after that. Every test method in the `Grimoire.GameRules.Tests.Engine` namespace or a namespace beneath it SHALL declare either one or more rule numbers or that it checks a library contract rather than a game rule, and MUST NOT declare both. Tests in other namespaces MAY declare rule numbers.

An anchor coverage test in the default run SHALL read the rule anchors and the present flag of every capability in the committed capability taxonomy that the coverage tracking tool maintains. An anchor is covered when some test declares the anchor or a rule beneath it. The test SHALL fail, naming the anchor and its capability, when an anchor of a capability marked present is not covered, and SHALL report the uncovered anchors of capabilities marked absent without failing. A change that marks a capability present therefore tags tests for its anchors in the same change.

An explicit test, which the default test run and the repository validation run skip, SHALL check a local Comprehensive Rules text file that the owner downloaded by hand. It SHALL accept only a regular file inside the ignored catalog import directory, SHALL parse it with the library's ruleset structure parser, and SHALL fail, naming each number, when a taxonomy anchor or a declared test rule number is not an entry of that edition. It SHALL report the file's SHA-256, the edition date the owner gives, the parser version, and the entry count. Given a second local edition, it SHALL report, for each taxonomy anchor and declared number, whether its own line changed, whether a line beneath it changed, or whether it was added or removed, by comparing per-entry digests. With no file it SHALL report itself skipped and never passed. The check MUST NOT print any text taken from the rules file other than rule numbers, and never rule text or headings; its output is limited to rule numbers, statuses, counts, digests, dates, the parser version, capability ids, test names, environment variable names, and fixed status messages. It MUST NOT fetch any source.

#### Scenario: An engine behavior test is unclassified
- **WHEN** a test method in or beneath the `Grimoire.GameRules.Tests.Engine` namespace declares no rule number and no library contract, or declares both
- **THEN** the default-run index test fails and names the test method

#### Scenario: A malformed rule number is declared
- **WHEN** a test declares a rule number that does not have the form of a rule number
- **THEN** the default-run index test fails and names the test method and the value

#### Scenario: Tests are filtered by a rule
- **WHEN** the tests are run with a filter on the rule trait for 704
- **THEN** every test that declares 704 or a rule beneath it, such as 704.5g, is selected

#### Scenario: A present capability's anchor has no test
- **WHEN** a capability marked present in the committed taxonomy has an anchor that no test declares, either itself or through a rule beneath it
- **THEN** the anchor coverage test fails and names the anchor and the capability

#### Scenario: An absent capability's anchor has no test
- **WHEN** a capability marked absent has an anchor that no test covers
- **THEN** the anchor coverage test passes and reports that anchor and its capability as uncovered

#### Scenario: No local rules file is supplied
- **WHEN** the explicit anchor check runs without a local rules file
- **THEN** it reports itself skipped, not passed

#### Scenario: The local edition lacks an anchor
- **WHEN** the explicit anchor check reads a local edition that has no entry for a taxonomy anchor or a declared test rule number
- **THEN** it fails, names each missing number, and prints no rules text

#### Scenario: The rules file is outside the import directory
- **WHEN** the explicit anchor check is given a path that resolves outside the ignored catalog import directory, or that is not a regular file
- **THEN** it fails without reading the file

#### Scenario: Two local editions are compared
- **WHEN** the explicit anchor check is given a current and a previous local edition
- **THEN** it lists each anchored number whose own line changed, whose subtree changed, or that was added or removed, printing no text from either file other than rule numbers
