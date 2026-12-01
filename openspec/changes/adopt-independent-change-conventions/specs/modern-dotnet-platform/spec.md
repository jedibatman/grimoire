## ADDED Requirements

### Requirement: Feature-Owned Contract And Diagnostic Expectations
The application OpenAPI contract tests SHALL read their per-area expectations from one expectations type per API area, each in its own file and discovered by reflection over the test assembly, so that a change adding or changing an area's operations edits only that area's file. Each expectations type SHALL declare its area's path prefixes, its operation tag, its expected paths, its per-operation problem types, and any area-specific operation rule (such as having no `security` or always declaring a `503` response). The tests SHALL fail when the union of the declared paths, in ordinal order, differs from the document's paths; when two areas declare the same path, overlapping prefixes, or the same operation-status key; when a document path matches no area's prefixes; when an operation's tags differ from its area's tag or break its area's rule; when the declared problem types differ from the document's; or when fewer areas are discovered than the test's stated minimum. The diagnostic event registry tests SHALL be one partial test class with the cross-feature checks (id and name uniqueness) in its main file and each feature's block checks in a file named for that feature.

#### Scenario: Add an area's operations
- **WHEN** a change adds collection import operations and their problem types
- **THEN** it edits only the collection area's expectations file, and the contract tests pass

#### Scenario: Add a new area
- **WHEN** a change adds a `/app-api/rules/` area with its own tag
- **THEN** it adds one expectations file for that area and edits no other contract test file

#### Scenario: Two areas claim the same path
- **WHEN** two expectations types both declare the same path or overlapping prefixes
- **THEN** the contract tests fail and name both types

#### Scenario: An operation is undeclared
- **WHEN** the document contains a path no expectations type declares or covers by prefix
- **THEN** the contract tests fail and name the path

### Requirement: Per-Consumer Catalog Contracts
A feature that newly consumes Catalog SHALL reach it through a contract declared in its own file under `Features/Catalog/Contracts/`, named for the consumer, and implemented under a Catalog internal area named `<Consumer>Support`. That area SHALL register its services through its own type implementing the Catalog-internal registration interface in the `Composition` area, which `CatalogModule` discovers by reflection in ordinal type-name order, so that the feature keeps exactly one `IFeatureModule` and a new consumer adds no line to `CatalogModule.cs`. The architecture tests SHALL accept any Catalog internal area whose name ends in `Support` in addition to their named areas. A change SHALL NOT widen another consumer's contract to serve a new consumer. Existing contracts and registrations MAY stay as they are until a change needs to edit them.

#### Scenario: A new feature needs catalog prints
- **WHEN** a change adds a consumer that needs a catalog read no existing contract offers it
- **THEN** it adds a consumer-named contract file, an implementation and a registration type under that consumer's support area, and edits neither another consumer's contract, `CatalogModule.cs`, nor the architecture tests

#### Scenario: The support registration is discovered
- **WHEN** the host composes feature modules
- **THEN** the support area's registrations are present, Catalog still has exactly one `IFeatureModule`, and the architecture tests still prove that no feature references Catalog internals
