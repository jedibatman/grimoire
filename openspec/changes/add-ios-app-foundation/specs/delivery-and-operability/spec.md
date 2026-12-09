## ADDED Requirements

### Requirement: Local-Only iOS Test Command
The repository SHALL provide `pnpm ios:test`, which runs the iPhone app's test plan with `xcodebuild test` on an iOS simulator. It SHALL run only on macOS with Xcode and SHALL exit nonzero with a message saying so anywhere else. Before testing it SHALL build the bundled catalog when that is missing or stale. It SHALL choose the simulator named by `GRIMOIRE_IOS_SIMULATOR` when set, and otherwise the first iPhone by name on the newest installed iOS runtime at or above 27.0, and SHALL keep its build products and result bundles under the repository's Git-ignored `.tmp/ios/`. `pnpm validate` and CI SHALL NOT run Xcode; the Node tests under `scripts/ios/` SHALL run in `pnpm test:scripts` like the repository's other script tests.

#### Scenario: Run on a Mac
- **WHEN** a contributor runs `pnpm ios:test` on a Mac with Xcode and an iOS 27 iPhone simulator
- **THEN** it builds the catalog if needed, runs the test plan on that simulator, and exits with the test result

#### Scenario: Run without Xcode
- **WHEN** `pnpm ios:test` runs on Linux, or on a Mac without Xcode selected
- **THEN** it exits nonzero and says that it needs a Mac with Xcode, without running any build

#### Scenario: Run the gate
- **WHEN** `pnpm validate` runs, locally or in CI
- **THEN** it runs no Xcode build, and the `scripts/ios` Node tests run within `pnpm test:scripts`

## MODIFIED Requirements

### Requirement: Canonical Naming Guard
The repository SHALL describe its two applications, the web application and the iPhone app, in their own terms and SHALL keep that true with a repository text scan that reads one term list.

- **Term list:** `scripts/naming/terms.json` SHALL be the only definition of the banned terms, the banned `target` forms, the allowlist, the files allowed to name the MTG Legacy format, the MTG rules paths, and the temporary exemptions, so the scan's source text names no banned term. Its test cases SHALL live in data files beside it.
- **Text scan:** `pnpm check:naming`, with its own tests run by `pnpm test:naming`, SHALL run offline and deterministically in the CI governance job and SHALL report each hit as `path:line:column` with the matched term. It SHALL read tracked and non-ignored untracked files under `src/backend`, `src/frontend` (excluding dependencies and the generated browser schema), `src/ios` (excluding the Xcode-written `src/ios/Grimoire.xcodeproj` and the Xcode-written test plan `src/ios/*.xctestplan`), `tests`, and `scripts`, plus `compose.yml`, `Dockerfile`, `.dockerignore`, `.github/workflows`, `package.json`, `README.md`, `AGENTS.md`, `docs`, and `openspec/specs`. It SHALL split identifiers at case changes and separators, so a banned word inside a longer type, member, variable, or file name is found.
- **Not scanned:** active and archived OpenSpec changes, editor and agent configuration, and data files (JSON other than `package.json`, JSON Lines, TSV, SQL, compressed and image files, and any file under a `Fixtures` or `fixtures` directory). For decision records, only the file name, the first heading, and the decision index are scanned; record bodies keep their text.
- **Banned:** the names of the previous web framework, its language, runtime, data mapper, job library, OAuth library, and server-rendered interface library; words that frame the application as a migration, a copy, or a successor of another implementation; and `target` used as a name for the application or its parts, in compound identifiers, package-script names, environment variables, configuration keys, listed file and resource names, and listed prose phrases, where the leading article of a phrase matches in either case. The `target` rules MUST otherwise match case-sensitively and by whole word, so "targets", "targeted", and other hyphenated words such as "single-target" are not hits.
- **Allowed:** MTG targeting vocabulary in any form in the MTG rules assemblies, the MTG rules and playtesting paths, and their main specs, where only the `target` rules are switched off and every other banned term still applies; framework, library, and platform names that contain `Target` (MSBuild properties and elements, EF Core's generated model method, the Npgsql session-attributes setting, IL branch targets, DOM event targets, the Vite proxy option, ESLint boundary rule names, and Xcode build settings and Swift Package Manager manifest names that contain `Target`); the name of the frozen retired-planning manifest, which the governance and documentation checks must spell; and the MTG Legacy format, only in the listed files that name formats.
- **Temporary exemptions:** each exemption SHALL name its paths and one active OpenSpec change, and the scan MUST fail once that change is no longer active, so no exemption outlives the work that needs it.

#### Scenario: A banned type name returns
- **WHEN** a commit adds a type or member to `src/backend` whose name, split at case changes, contains a banned term or uses `target` as a name for the application
- **THEN** `pnpm check:naming` fails and reports the file, line, column, and term

#### Scenario: A banned term returns in a comment
- **WHEN** a code comment under `src/backend` describes a rule by comparison with a previous implementation, using a banned term
- **THEN** `pnpm check:naming` fails and reports the file, line, column, and term

#### Scenario: A banned term returns in a document or main spec
- **WHEN** `README.md`, a guide under `docs`, or a main spec under `openspec/specs` uses a banned term or a banned `target` form
- **THEN** `pnpm check:naming` fails and reports the location

#### Scenario: Ordinary English and MTG vocabulary stay allowed
- **WHEN** a document says a job "targets" a set, a rules spec says "target creature" or "single-target", and the catalog format list names `Legacy` in a file on the format allowlist
- **THEN** `pnpm check:naming` reports nothing for them

#### Scenario: An active change is still in flight
- **WHEN** a path covered by a temporary exemption carries a banned term and its named change is active
- **THEN** the scan reports nothing for that path

#### Scenario: An exemption outlives its change
- **WHEN** the change named by a temporary exemption has been archived or deleted
- **THEN** `pnpm check:naming` fails and names the stale exemption

#### Scenario: Data and history stay untouched
- **WHEN** a fixture, an archived change, or a decision record body names a banned term
- **THEN** the scan reports nothing for it

#### Scenario: A banned term appears in iPhone app source
- **WHEN** a Swift file or configuration file under `src/ios`, outside `src/ios/Grimoire.xcodeproj` and the Xcode-written test plan `src/ios/*.xctestplan`, uses a banned term or a banned `target` form
- **THEN** `pnpm check:naming` fails and reports the file, line, column, and term

#### Scenario: Apple build names stay allowed
- **WHEN** `src/ios/Config/Shared.xcconfig` sets `IPHONEOS_DEPLOYMENT_TARGET`, a document names `TARGET_BUILD_DIR`, and a package manifest declares a `.testTarget`
- **THEN** `pnpm check:naming` reports nothing for them
