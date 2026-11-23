## ADDED Requirements

### Requirement: Pure Game Rules Library
The target SHALL host its MTG rules kernel in one pure class library, `Grimoire.GameRules`, beside the single ASP.NET Core composition root. The library is the only backend project that is not the composition root, and it SHALL NOT be a feature, a feature module, or an independently deployed service.

- **References:** the library MUST have no package or project references, MUST reference only assemblies of the shared .NET framework, and MUST use only allowlisted framework types and members. It therefore cannot reference ASP.NET Core, EF Core, Npgsql, `Microsoft.Extensions.*`, or `Grimoire.Server`.
- **Ambient state:** it MUST NOT read a clock, a random source, the environment, the file system, or the network. It MUST NOT convert to or from local time. It MUST NOT hold mutable static state, and a static array counts as mutable.
- **Culture:** it MUST NOT use the current culture. Culture-sensitive comparison, formatting, and case-mapping calls SHALL fail the build, and no library source, project setting, or applicable analyzer configuration MAY suppress or lower those rules. Numbers SHALL be formatted only with the invariant culture, and case-insensitive regular expressions SHALL NOT be used.
- **Ordering:** no hash code SHALL decide an order or an output. The library MUST NOT use a hash-ordered collection (a hashed dictionary or set, whether immutable, frozen, concurrent, or mutable), because such collections enumerate in an order that varies by process. Every keyed collection SHALL be a sorted collection with ordinal string comparison. Ordinal comparison through the framework's ordinal comparer SHALL be the only string ordering. Every sort SHALL be stable and SHALL name its comparer; unstable sorts, and sorts or minimums or maximums that fall back to a default comparer for strings or generic keys, are forbidden.
- **Vocabulary:** the identifiers and comments of the library's and its tests' sources SHALL NOT name an earlier implementation, its languages or runtimes, or migration-only vocabulary. String literals and test data are exempt, so card and format names stay usable.
- **Public surface:** its public types and members SHALL be pinned by a checked-in surface list, so that every change to them is reviewed.
- **Consumers:** only the `Decks` and `Playtesting` features MAY reference the library, through its public surface. The reference rule SHALL inspect method bodies, including asynchronous methods and top-level statements, as well as signatures.
- **Enforcement:** architecture tests SHALL enforce each rule. The scans SHALL read every metadata table that can name a type or member, include compiler-generated code, and fall back to source scans where compiled metadata cannot show a rule. Each scan SHALL be proven against probe types or files that it must report exactly.

#### Scenario: The library references a forbidden assembly
- **WHEN** the architecture tests find a package or project reference in the library project, a referenced assembly outside the shared framework, or a referenced type or member outside the allowlist
- **THEN** the tests fail and name the reference

#### Scenario: The library calls an ambient source
- **WHEN** the IL scan finds a member reference to a clock, local-time conversion, random source, environment, file, network, thread, current-culture, or hash-code API
- **THEN** the tests fail and name the calling type and member

#### Scenario: The library uses a hash-ordered collection or a non-ordinal string order
- **WHEN** the scans find any of these:
  - a reference to a hashed dictionary or set type;
  - a sorted collection created without the library's ordinal comparer;
  - an unstable sort;
  - a comparer-less sort, minimum, maximum, or binary search over strings or generic keys;
  - a string comparison other than the ordinal comparer;
  - a case-insensitive regular expression.
- **THEN** the tests fail and name the calling type and member or the source file

#### Scenario: A build setting weakens the analyzers
- **WHEN** the library project, a library source file, or an analyzer configuration file that applies to the library suppresses a warning, stops treating warnings as errors, overrides the analysis level or mode, lowers a diagnostic's severity, or sets a code-quality option
- **THEN** the tests fail and name the file and setting

#### Scenario: Sources use replaced-technology vocabulary
- **WHEN** the vocabulary scan finds a banned word in an identifier or comment of a library or library-test source file
- **THEN** the tests fail and name the file, line, and word

#### Scenario: The public surface changes
- **WHEN** a public type or member of the library is added, removed, or changed without updating the checked-in surface list
- **THEN** the surface test fails until the list is updated in a reviewed change

#### Scenario: Another feature references the library
- **WHEN** a feature other than `Decks` or `Playtesting` references a type from `Grimoire.GameRules`, in a signature, a method body, or an asynchronous method
- **THEN** the architecture tests fail

#### Scenario: A scan misses a probe
- **WHEN** a purity, vocabulary, or reference-boundary scan runs over its probes
- **THEN** it reports exactly the violations the probes contain, or the tests fail
