## ADDED Requirements

### Requirement: Pure Game Rules Library
The target SHALL host its MTG rules kernel in one pure class library, `Grimoire.GameRules`, beside the single ASP.NET Core composition root; the library is the only backend project that is not the composition root, and it SHALL NOT be a feature, a feature module, or an independently deployed service. The library MUST have no package or project references, MUST reference only assemblies of the shared .NET framework, and MUST use only types from an allowlisted set of framework namespaces; it therefore cannot reference ASP.NET Core, EF Core, Npgsql, `Microsoft.Extensions.*`, or `Grimoire.Server`. It MUST NOT read a clock, a random source, the environment, the file system, or the network. It MUST NOT use the current culture: culture-sensitive comparison, formatting, and case-mapping calls SHALL fail the build, and no suppression of those rules is allowed. No hash code SHALL decide an order or an output. It MUST NOT hold mutable static state, and a static array counts as mutable. It MUST NOT use a hash-ordered collection (a hashed dictionary or set, immutable, frozen, concurrent, or mutable), because such collections enumerate in an order that varies by process. Every keyed collection SHALL be a sorted collection whose comparer orders strings by their UTF-8 bytes or terms by an exact total key order that keeps numerically equal integer and float keys distinct, and no string ordering SHALL use culture-sensitive or UTF-16 ordinal comparison. Every sort SHALL be stable and SHALL name its comparer; unstable sorts and sorts that fall back to a default comparer for strings, terms, or byte arrays are forbidden. Its public types and members SHALL be pinned by a checked-in surface list, so that every change to them is reviewed. Only the `Decks` and `Playtesting` features MAY reference the library, through its public surface. Architecture tests SHALL enforce each rule by reading every metadata table that can name a type or member, and each scan SHALL be proven against probe types that it must report exactly.

#### Scenario: The library references a forbidden assembly
- **WHEN** the architecture tests find a package or project reference in the library project, a referenced assembly outside the shared framework, or a referenced type outside the allowlisted namespaces
- **THEN** the tests fail and name the reference

#### Scenario: The library calls an ambient source
- **WHEN** the IL scan finds a member reference to a clock, random source, environment, file, network, thread, culture-sensitive, or randomized-hash API
- **THEN** the tests fail and name the calling type and member

#### Scenario: The library uses a hash-ordered collection or another string order
- **WHEN** the IL scan finds a reference to a hashed dictionary or set type, a sorted collection created without the library's UTF-8 ordinal or exact key-order comparer, an unstable sort, a comparer-less sort or minimum or maximum over strings, terms, or byte arrays, or a culture-sensitive or UTF-16 ordinal string comparison
- **THEN** the tests fail and name the calling type and member

#### Scenario: The public surface changes
- **WHEN** a public type or member of the library is added, removed, or changed without updating the checked-in surface list
- **THEN** the surface test fails until the list is updated in a reviewed change

#### Scenario: Another feature references the library
- **WHEN** a feature other than `Decks` or `Playtesting` references a type from `Grimoire.GameRules`
- **THEN** the architecture tests fail

#### Scenario: A scan misses a probe
- **WHEN** a purity or reference-boundary scan runs over its probe types
- **THEN** it reports exactly the violations the probes contain, or the tests fail
