## ADDED Requirements

### Requirement: Feature-Owned Stack Verification Checks
The stack script's verification SHALL keep its platform checks (image, shell, response headers, documentation, health, worker, mounts, and migration) in `scripts/stack/stack.mjs` and SHALL load each feature's checks (its anonymous and tokenless route probes and its shape-version gates) from the modules `scripts/stack/checks/<feature>.mjs`, excluding `*.test.mjs` files, in ordinal file-name order, so that a change adding a feature's probes edits only that feature's module and its test. Each check module SHALL export a `checks` function that receives the verification context and returns named checks; verification SHALL fail when a module exports no such function or when two checks share a name. The script tests SHALL be selected by file pattern rather than by a list in `package.json`.

#### Scenario: Add a feature's route probes
- **WHEN** a change adds anonymous and tokenless probes for new collection routes
- **THEN** it edits only `scripts/stack/checks/collection.mjs` and its test, and stack verification runs the new probes

#### Scenario: A check module is malformed
- **WHEN** a module under `scripts/stack/checks/` that is not a test file exports no `checks` function or repeats a check name
- **THEN** verification fails and names the module
