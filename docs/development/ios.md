# iOS Development

The iPhone app lives under `src/ios` and runs only on a Mac with Xcode. Build its bundled catalog with `pnpm ios:catalog`, run its tests with `pnpm ios:test`, and install it on your own iPhone from Xcode with free Apple signing, after copying `Local.example.xcconfig` to `Local.xcconfig`. The app has the collection with its Add Cards screen, catalog search and card detail, an Import And Export screen for Grimoire backups and ManaBox CSV files, and a Settings screen with the catalog facts, catalog refresh, the image cache, the Usage Log, and About. Scanning is not built yet. `pnpm validate` and CI never run Xcode, so a change to `src/ios` or `scripts/ios` also passes `pnpm ios:test` before it merges.

[Architecture Overview](../architecture.md#iphone-app) describes how the app is built, and decision record [0009](../decisions/0009-native-ios-app.md) why.

## Prerequisites

- A Mac with Xcode and its iOS 27 SDK, selected with `xcode-select`.
- An iPhone simulator on iOS 27.0 or later. Add one in Xcode if `pnpm ios:test` says there is none.
- Node and pnpm, as for the web app ([Development](development.md#prerequisites)). The iOS scripts use only Node's built-in modules.
- To install on a phone: an Apple ID signed in to Xcode, which gives you a free personal team, and an iPhone on iOS 27 or later.

## Where Things Live

| Path | Holds |
| --- | --- |
| `src/ios/Grimoire.xcodeproj` | The project: the app target `Grimoire`, the test targets `GrimoireTests` and `GrimoireUITests`, and the shared scheme `Grimoire` |
| `src/ios/Grimoire.xctestplan` | The test plan `Grimoire`: the app's unit and UI tests and the five package test targets |
| `src/ios/Grimoire` | The app target: `GrimoireApp.swift`, `AppModel.swift`, `Shell/`, `Collection/`, `Search/`, `Portability/` (the Import And Export screen, both import sheets, and opening a backup from another app), `Components/` (the toast and card image views, `PrintThumbnail` for print rows, `FlowLayout`, `SurfacePanel`, and in `Symbols/` the card and set symbol views), `Settings/`, `Design/`, `Resources/Assets.xcassets`, and `Resources/Symbols.xcassets` (see [Symbol Images](#symbol-images)) |
| `src/ios/Packages/` | Five local Swift packages: `GrimoireData`, `GrimoireEvents`, `GrimoireCollection`, `GrimoirePortability`, and `GrimoireRecognition` |
| `src/ios/Config/` | `Shared.xcconfig` (the shared build settings: versions, signing, app identity), `Local.example.xcconfig`, `Grimoire-Info.plist` (the Info.plist keys that declare the backup file type and show the app's Documents folder in Files), and `symbol-images.lock.json`, the symbol images' lock; your `Local.xcconfig` goes here and is ignored |
| `src/ios/Build/` | The built `catalog.sqlite` and `catalog-manifest.json`, and `symbol-images-staging/` while `pnpm ios:symbols` writes, all ignored; only the folder's `.gitignore` is tracked |
| `scripts/ios/` | The catalog build, the symbol images script, the test command, the design token and text case table generators, the usage report, and their Node tests |
| `src/contracts/text/` | `case-v1.json`, the web's letter case table that the app's text case tables are generated from (see [The Shared Case Table](#the-shared-case-table)) |
| `src/contracts/collection-backup/v1/`, `src/contracts/manabox-csv/v1/` | The backup and ManaBox CSV fixtures that the web's tests and the app's both run (see [The Shared Import Fixtures](#the-shared-import-fixtures)) |
| `.tmp/ios/` | Build products and test result bundles from `pnpm ios:test` (ignored) |

The app, unit test, and UI test targets use folder-synchronized groups, so adding, renaming, or deleting a Swift file in them does not change `project.pbxproj`. Each package is in the project twice, as a local package reference and as a folder reference under `Packages`. Keep both: with the package references alone, Xcode skips the package test targets in the test plan. `scripts/ios/xcode-project.test.mjs` checks both are there.

On macOS, which ignores case in file names by default, the root `.gitignore` rule `build/` also matches `src/ios/Build/`. `src/ios/.gitignore` undoes that for `src/ios/Build/` alone with `!/Build/`, so that folder's own `.gitignore` decides what in it is tracked.

## The Bundled Catalog

```bash
pnpm ios:catalog
```

This reads the committed seed bundle in `src/catalog-seed/mtg` and writes `catalog.sqlite` and `catalog-manifest.json` to `src/ios/Build/`. The catalog holds every printing's details, its six prices as of the seed's date, and its image links, but no images, and has a full-text search table. From today's seed it is about 74 MB and takes about 5 seconds.

- **Up to date.** When the manifest already matches the seed files, the schema file, the builder version, and Node's SQLite version, and the catalog's hash matches the manifest, it prints "Catalog is up to date." and writes nothing. `--force` rebuilds anyway.
- **Builder version.** A change to `scripts/ios/build-catalog.mjs` that can change the catalog's or the manifest's bytes bumps its `BUILDER_VERSION` in the same commit, so an older catalog is rebuilt rather than passed as up to date. `build-catalog.test.mjs` pins the script's SHA-256 next to its `BUILDER_VERSION` and fails on any edit until you pin the new pair, bumping the version first when the output can change.
- **Same input, same bytes.** Two builds from the same seed with the same Node give byte-identical files. A different Node may bundle a different SQLite and so write different bytes; the manifest records the SQLite version, and a change rebuilds the catalog.
- **Counts.** The build fails when the printings, Oracle cards, sets, or symbols it keeps differ from the seed manifest's counts, and leaves any existing catalog and manifest unchanged.
- **Options.** `--seed <dir>` reads another seed folder and `--out <dir>` writes elsewhere. Exit codes: 0 built or up to date; 1 a seed or count error; 2 bad arguments.

### The Bundle Catalog Phase

Xcode does not run `pnpm ios:catalog`. The "Bundle Catalog" build phase of the `Grimoire` app checks the files in `src/ios/Build/` and copies them into the app. It fails the build with one of two messages:

| Message | Meaning | What To Do |
| --- | --- | --- |
| `error: Grimoire catalog input not found: <path>. Run pnpm ios:catalog.` | A file the phase reads is missing: the catalog, its manifest, the seed manifest, or the schema file. The path is absolute | Run `pnpm ios:catalog`, then build again. If the path is the seed manifest or the schema file, restore that committed file from Git |
| `error: Grimoire catalog is stale. Run pnpm ios:catalog.` | The seed manifest, the catalog schema, or `catalog.sqlite` no longer matches the hash in `catalog-manifest.json`, as after pulling a new seed | Run `pnpm ios:catalog`, which sees the same mismatch and rebuilds, then build again |

## Symbol Images

```bash
pnpm ios:symbols
```

This writes the mana and set symbol images that the app bundles, so it draws them with no network. It reads each symbol's `svg_uri` in `symbology_seed.json` and each set's `icon_svg_uri` in `sets_seed.json` from `src/catalog-seed/mtg`, and downloads each SVG they name from Scryfall's `svgs.scryfall.io`. It writes them to the asset catalog `src/ios/Grimoire/Resources/Symbols.xcassets`, card symbols as `CardSymbols/<name>` in their own colours and set symbols as `SetIcons/<name>` as template images, and writes the lock `src/ios/Config/symbol-images.lock.json`, which records the seed files' hashes and each image's source link, the hash of the file as served, and the hash of the committed file. A card symbol drawn only in dark colours (every `fill` and `stroke` colour with a relative luminance below 0.2, today `{CHAOS}`, `{D}`, `{H}`, `{L}`, `{P}`, `{PW}`, and `{TK}`) is written as a template image instead, which the app draws in its strong text colour so it shows in dark mode. Sets that share a file share one image. Today's seed gives 84 card symbols and 369 set symbols; the first run, which downloaded all 453, took 73 seconds. Never edit the images or the lock by hand; commit what the script writes.

- **Downloads.** One file at a time, each request at least 100 ms after the one before, with a 30-second timeout, no redirects, and no retry. A file whose lock entry has the same source link and whose committed bytes match the lock is reused without a request. When nothing would change, it prints "Symbol images are up to date." and writes nothing. `--force` downloads every file again.
- **Checks.** A link that is not `https` on `svgs.scryfall.io` under `/card-symbols/` or `/sets/`, an answer other than 2xx, a redirect, a timeout, or an SVG that fails the script's checks (more than 64 KB, not UTF-8, no `<svg>` root with a `viewBox`, or holding a script, an event attribute, an animation, or anything that can load other content) stops the run, naming the file, and writes nothing. So does anything in the asset catalog's root besides `Contents.json`, `CardSymbols`, and `SetIcons`, before any download, because a run replaces only those. The script adds a `width` and `height` to each file's root element so its natural size fits 32 by 32 points; without them Xcode's raster copies of the set symbols take about 40 MB. There is no way to leave one image out, so a seed refresh whose images fail goes back to the owner.
- **When to run it.** After a seed refresh that changes `symbology_seed.json` or `sets_seed.json`. Until you run it and commit its output, `pnpm test:scripts`, and so `pnpm validate` and CI, fails: `symbol-images.test.mjs` checks the committed images and lock against the seed, and its failure lists each difference and ends with "Run pnpm ios:symbols to update the committed symbol images and their lock."
- **`--check`.** Downloads and writes nothing. It prints "Symbol images are up to date." when the seed, the images, and the lock agree; otherwise it prints each difference, such as an image that is missing, an image the seed does not name, bytes that differ from the lock, or a seed file that changed, then the same "Run pnpm ios:symbols …" line. It also re-checks each committed file: without the size the script added, it must pass the same SVG checks and match the lock's hash of the file as served, so an image edited by hand is caught even when its lock entry was edited to match.
- **Exit codes.** 0 written, up to date, or checked clean; 1 a failed run or a difference; 2 bad arguments, such as `--check` with `--force`.

A run builds the new folders in `src/ios/Build/symbol-images-staging/<pid>` (ignored) and writes the new lock beside the old one as `symbol-images.lock.json.partial`. Only then does it move the old `CardSymbols` and `SetIcons` folders out and the new ones in, and rename the lock into place last. A run that fails before the moves has written nothing in the repository, and one that fails during them moves back what it moved, so the committed images and lock stay as they were. A run killed between those renames can leave the asset catalog half replaced. To recover, run `pnpm ios:symbols` again, which downloads what is missing and replaces both folders, or restore the committed state with both of these:

```bash
git restore src/ios/Grimoire/Resources/Symbols.xcassets
git clean -fd src/ios/Grimoire/Resources/Symbols.xcassets
```

`git restore` alone leaves the new image sets the killed run had already moved in, which Git does not track, and `pnpm ios:symbols --check` then reports them as images the seed does not name. A killed run can also leave `symbol-images.lock.json.partial` behind in `src/ios/Config/` as an untracked file: delete it, or leave it for the next run that writes images, which replaces it. A later run that writes images removes the staging folders of runs that are no longer running.

`Shared.xcconfig` sets `ASSETCATALOG_COMPILER_GENERATE_ASSET_SYMBOLS = NO`, beside `ASSETCATALOG_COMPILER_GENERATE_SWIFT_ASSET_SYMBOL_EXTENSIONS = NO`. Otherwise Xcode generates a Swift symbol for each asset, and some asset names, such as `SetIcons/all` (Alliances), are not valid Swift names: the generated file then holds a warning, which `SWIFT_TREAT_WARNINGS_AS_ERRORS = YES` makes a build error. The app uses no generated asset symbols; it names each image by its asset name, such as `CardSymbols/W`.

The repository is built on macOS and checked on Linux, not on Windows. A Windows checkout cannot hold `SetIcons/con.imageset`, Conflux's set symbol, because `CON` is a reserved file name there; the folder keeps Scryfall's name, as every image does.

## Running In Xcode

Open `src/ios/Grimoire.xcodeproj`, pick the `Grimoire` scheme and an iPhone simulator, and run. A simulator build needs no signing team and no local file: `Shared.xcconfig` builds with the placeholder bundle id prefix `org.example`. Run `pnpm ios:catalog` first, or the Bundle Catalog phase stops the build.

## Installing On Your iPhone

### Signing With Local.xcconfig

Copy `src/ios/Config/Local.example.xcconfig` to `Local.xcconfig` in the same folder and fill in:

- `GRIMOIRE_DEVELOPMENT_TEAM`: your personal team's id.
- `GRIMOIRE_BUNDLE_ID_PREFIX`: a reverse-DNS prefix of your own, such as `com.yourname`. The app's bundle id is `<prefix>.grimoire`.
- `GRIMOIRE_RECOGNITION_ASSETS_DIR`: leave it empty; nothing reads it yet.

`Shared.xcconfig` includes `Local.xcconfig` when it exists, and Git ignores it. Never commit a team id, Apple ID, personal bundle prefix, or device id. Then connect the phone, pick it as the run destination in Xcode, and run. The first time a build from your personal team reaches the phone, iOS refuses to open it until you trust the developer: on the phone, open Settings → General → VPN & Device Management, tap your Apple Development entry under Developer App, and tap Trust. Developer Mode (Settings → Privacy & Security) must also be on.

### Free Signing And Your Data

A build signed by a free personal team runs for 7 days. After that, run the app from Xcode again to install a fresh build. The app's data stays across reinstalls as long as the bundle id stays the same, but deleting the app from the phone deletes its data: the collection store, the usage log, and the safety backups. Export a backup and keep it somewhere else first ([Collection Portability](#collection-portability)).

### Only Builds From Main

Install only builds of `main` on the phone that holds your data. Otherwise a migration from an unmerged branch could reach the real database, and a `main` build that does not know it would then refuse the store (see [User Database Migrations](#user-database-migrations)).

## Tests

```bash
pnpm ios:test
```

It runs on macOS only, and in this order:

1. Checks that Xcode is selected (`xcrun --find xcodebuild`).
2. Runs the catalog build, which skips itself when the catalog is up to date. A catalog build failure stops the run with its exit code.
3. Picks a simulator: the one named by `GRIMOIRE_IOS_SIMULATOR` when set (an exact name or a UDID in any case, on any iOS runtime), otherwise the first iPhone by name on the newest iOS runtime at or above 27.0.
4. Runs `xcodebuild test` with the `Grimoire` scheme and test plan, with build products in `.tmp/ios/DerivedData` and the result bundle at `.tmp/ios/results/Grimoire-<UTC time>.xcresult`, and exits with its code.

| Message | Exit | What To Do |
| --- | --- | --- |
| `pnpm ios:test runs only on a Mac with Xcode.` | 2 | Run it on a Mac |
| `Xcode is not installed or not selected; run xcode-select.` | 2 | Install Xcode, or select it with `xcode-select` |
| `No available iPhone simulator runs iOS 27.0 or later; add one in Xcode, or set GRIMOIRE_IOS_SIMULATOR to a simulator name or UDID.` | 2 | Add an iOS 27 iPhone simulator in Xcode, or name one |
| `GRIMOIRE_IOS_SIMULATOR is "<value>", which names no available iOS simulator.` | 2 | Fix the name or UDID; `xcrun simctl list devices available` lists them |
| `Could not start <command line>: <error>` | 2 | The catalog build, the simulator listing, or `xcodebuild` could not start |

### Package Tests With Swift Test

For a faster loop on one package, run `swift test` in its folder, such as `src/ios/Packages/GrimoireData`. The packages also build for macOS so that this works. It writes the package's own `.build/` and `Package.resolved`, both ignored. `pnpm ios:test` is still the check before a merge.

### The UI Test Switch

In a Debug build, the launch environment value `GRIMOIRE_UI_TESTING=1` starts the app with an empty user database and usage log in memory, the real bundled catalog, and the Collection tab selected. Under it, the app also cannot reach Scryfall: the refresher and the image cache share an `OfflineScryfallTransport`, which fails every request as not connected, the network reads as unavailable (`FixedNetworkStatus(available: false)`), so no refresh run starts, and card images and safety backups each go to a new folder in the temporary directory. `ShellTests.swift`, `CollectionTests.swift`, `CollectionToolbarTests.swift`, `QuickAddTests.swift`, `SearchTests.swift`, `CardDetailTests.swift`, `SymbolsAndPrintsTests.swift`, `ImageViewerTests.swift`, `PortabilityUITests.swift`, and `LaunchTests.swift` in `src/ios/GrimoireUITests` launch with it, and name real cards such as Lightning Bolt. `GrimoireApp.swift` reads it once, inside `#if DEBUG`, and passes it to `AppModel` as `uiTesting`, so a Release build does not contain the switch. Later code reads `appModel.uiTesting`, never the environment. Under the switch only, `GRIMOIRE_UI_TESTING_EXPORT_DIRECTORY` names the folder Export Usage Log writes to, and Export Backup writes to an `Exports` folder inside it; the UI tests set it to a path that cannot be a folder to see the export fail.

`ShellTests.swift` expects the usage log to hold 3 events after a cold launch and one tap on Settings. A change that records an event during a cold launch or on a tab selection updates that count.

### No Network In Tests

Tests do not reach Scryfall. Every request goes through a `ScryfallTransport`, and every wait through an injected clock and sleep: the package tests in `Refresh/` and `Images/` pass stub transports that answer from fixtures. In `GrimoireTests`, `Fixture.appModel(...)` builds each `AppModel` with a stub transport that fails the test on any request, a network that reads as unavailable, and a scratch image folder, unless the test passes its own transport or network. Every UI test, `LaunchTests.swift` included, launches under the switch above. Nothing in `src/ios` uses `URLSession.shared`. The app that hosts `GrimoireTests` runs without it and opens the simulator's own stores, but a Debug build that finds `XCTestConfigurationFilePath` in its environment gives it the same offline transport and a network that reads as unavailable, so it sends nothing even when that simulator's collection holds cards. A Release build has neither branch.

### Tests On A Busy Simulator

The unit tests run at once and share one main actor, and the UI tests run on phones of every size. So:

- **Wait with `waitUntil`** (`AppModelTests.swift`), which counts its looks at the condition. A limit in seconds also counts the other tests' work: in a full run, one look can take a second.
- **Take `.keyWindow`** for a test that needs the key window, or shows a window that takes it. If it measures how a list moves, it also keeps the on-screen keyboard down, as `AddCardsScrollTests` does, because that keyboard can come up seconds late and move the list.
- **Scroll by where the rows are** when several must show together. A drag can end in a fling and move much further than the finger, so a loop of equal drags can step past a row. `CardDetailTests` aims its rows at the middle of the screen, with a slow drag, which does not fling.
- **Drag on the list, not the keyboard.** `swipeUp()` starts at a set share of the screen's height, which can be on the keyboard. `QuickAddTests` drags between the title bar and the keyboard.

### What Validate And CI Run

`pnpm validate` and CI run no Xcode build: CI runs on Linux, which has no Xcode. The Node tests under `scripts/ios` (the catalog build, the symbol images, the test command, the design tokens, the text case tables, the usage report, the event contract, the package graph, the project file, the filled button style, and the About notices) need no Xcode and run in `pnpm test:scripts`, so they run in both. A branch that changes `src/ios` or `scripts/ios` passes `pnpm ios:test` on a Mac, with the current `main` merged in, before it merges ([Parallel Changes](parallel-changes.md#the-flow)).

### The Search Speed Gate

`SearchPerformanceTests.swift` holds four catalog searches to 500 ms of processor time each: the work the search does, not the time that passes. The unit tests all run at once, so elapsed time also counts other tests' turns, and a search that works for 0.15 seconds can take 0.65. Each search prints both times (`SearchPerformanceTests: … work …, elapsed …`). The gate does not see a search that waits (a sleep, a lock, a slow disk) or work it hands to a detached task or another queue, so look at the elapsed time on a quiet Mac when a change adds either.

## User Database Migrations

The phone keeps copies in `user.sqlite` and the usage log in `events.sqlite`, both in the app's Application Support folder. Debug builds run on a phone with real data, so the user database follows these rules, which [Append-Only User Database Migrations](../../openspec/specs/ios-application/spec.md#requirement-append-only-user-database-migrations) states as requirements:

- A migration is one file, `Migrations/Migration<NNNN><Name>.swift` in `GrimoireData`, with identifier `<NNNN>_<snake_name>`, and one line in the ordered list in `src/ios/Packages/GrimoireData/Sources/GrimoireData/Migrations/UserDatabaseMigrations.swift`. That list is the one file iPhone changes share to register a migration; each change appends only its own lines.
- Each change takes its own block of ten identifiers, named in its design and in the list's comment, so changes built at the same time never reuse one. This app's first change uses `0001` to `0009`. The collection and catalog change uses `0010` to `0019`: `0010_catalog_print_overlay` (refreshed print values), `0011_catalog_refresh_runs` (refresh run history), and `0012_recent_card_views` (recently viewed cards). A migration registered before ones already applied is still applied, and the others are not run again.
- A migration creates only tables, indexes, and rows its own change owns, and never alters or drops another change's table. A shipped migration never changes; a fix is a new migration. `ShippedMigrationTests.swift`, in the `GrimoireData` and `GrimoireEvents` package tests, pins every shipped migration's resulting schema by its SHA-256 and fails when one is edited.
- The database is never erased on a schema change, in any build configuration.
- A store holding a migration this build does not know, as after installing an older build over a newer one, or a store that cannot be opened or whose pending migrations fail a rehearsal on a copy in memory, is refused and left exactly as found. Each migration is atomic: if one fails while the real file is being migrated, as on a full disk, the migrations before it stay applied, the store is refused for this launch, and the next open continues from there. The Collection tab then shows "Your collection could not be opened. Nothing in it was changed. Install the newest Grimoire build from Xcode." Install a build of the current `main`; do not delete the app, which deletes the store.

`events.sqlite` has its own migration list in `GrimoireEvents`, and only that package adds to it.

## Usage Log

The app records named events in its Usage Log on the phone. Nothing leaves the phone unless you export it. [Local Usage Log](../../openspec/specs/ios-application/spec.md#requirement-local-usage-log), [Usage Event Contract](../../openspec/specs/ios-application/spec.md#requirement-usage-event-contract), and [Usage Log Export And Clear](../../openspec/specs/ios-application/spec.md#requirement-usage-log-export-and-clear) hold the requirements.

- An event's payload holds only whole numbers, finite numbers, booleans, and tokens from a fixed list declared with the event: no card names, searches, notes, or other free text. `EventPayload` has no setter for a string.
- Only the app target records events, always through `AppModel.record(_:)`. No package other than `GrimoireEvents` itself depends on `GrimoireEvents`; `scripts/ios/package-graph.test.mjs` checks that.
- The log keeps at most 50,000 events; past that, the oldest are deleted until 45,000 remain.

### The Event Contract

Each event is a type in `GrimoireEvents` conforming to `UsageEvent`, with one `static let name: EventName = "<name>"` and a `// payload:` comment on the line above it in the same grammar as the event tables in the `ios-application` specs: `` `key` int ``, `` `key` number ``, `` `key` bool ``, or `` `key` token: `a`, `b` ``, separated by `;`, or `none`. Its payload sets each key with a string literal, `payload.set("<key>", value)`, inside the type. `scripts/ios/event-contract.test.mjs` checks:

- Every type under `GrimoireEvents/Sources` that conforms to `UsageEvent` (as a struct, enum, class, or actor, through an extension, a typealias, or a refining protocol, whatever its modifiers or generic parameters) declares one readable name with its comment, and no name is declared outside such a type.
- The keys each event's payload sets equal its comment's keys. Where the value shows its kind (a literal, or a stored property of type `Int`, `Double`, `Bool`, or a token enum declared in the same file), the kind and token values equal the comment's too. A key that is not a string literal, or one set outside an event type, fails, whether the call is `payload.set(` or a bare `set(`. Only `UsageEvent.swift` may extend `EventPayload`, so no helper can set a key the event's type does not show.
- An event in code is in a main spec or an active change, an event in a main spec is in code, and where both list an event they agree on keys, kinds, and token values. An event listed only in an active change may be missing from code, because a change lands as planned before it is built.
- No Swift file under `src/ios` outside `GrimoireEvents` conforms to `UsageEvent` or `EventToken`, refines either, or names either in a typealias. Comments and strings are ignored.

`AppEventsTests.swift` also checks this change's five events' comments against what each struct encodes. To add an event, add its row to your change's own event table and the type with its comment together.

### Reading An Export

In the app, open Settings and choose Export Usage Log, which the Import And Export screen offers too. The app writes `grimoire-usage-events-<UTC time>.jsonl` to its temporary folder, removing earlier exports there, then the share sheet offers it; send it to the Mac. If the file cannot be written, the app says "The usage log could not be exported." and offers nothing. Clear Usage Log also removes the export files. Then, on the Mac:

```bash
pnpm ios:events-report <file>
```

It prints the date range, the number of sessions, each event's count, the events per day, and the median and 90th percentile of each numeric payload field. `--json` prints the same as JSON. It reads only the file it is given, and exits 1 on a usage error, an unreadable file, or a file that is not a usage events export.

## Collection Portability

The Import And Export screen exports the collection as a Grimoire backup, imports a backup, and imports a ManaBox CSV file. It opens from Settings, from the menu at the top left of the Collection tab, and from Import Cards while the collection is empty. Every import shows a preview first and changes nothing until you confirm it. The app does not export ManaBox CSV.

The [`collection-portability` spec](../../openspec/specs/collection-portability/spec.md) has the backup format and the import rules, the archived `add-ios-collection-portability` change has the phone's design, and [Architecture Overview](../architecture.md#iphone-app) describes how it is built.

### Moving A Backup Between The Website And The Phone

The phone and the website do not sync. A backup file that you move yourself is the only link between them, and a change on one side reaches the other only when you import a newer backup there.

- **Website to phone.** Export a Grimoire backup on the website's `/cards/import-export` page. Send the `.grimoirebackup` file to the phone with AirDrop, or put it in iCloud Drive, and open it with Grimoire. You can also choose it with Import Backup.
- **Phone to website.** Choose Export Backup and save the file to Files, or send it to the Mac with Share Backup, which appears after an export. Then import it on the same website page.

Opening a backup from Files, AirDrop, or the share sheet only shows its preview. Nothing is imported until you confirm it there.

### Merge And Replace

- **Merge** adds the copies the phone lacks and updates a copy when the backup's version of it is newer. It never deletes a copy.
- **Replace** makes the collection match the backup exactly, so it deletes every copy that is not in the backup. It always asks first, and it is refused while any copy in the file has an error.

The phone has no account of its own. It follows the website account of the first backup that it imports copies from, and its own backups then name that account, so the website recognizes them. A merge of a different account's backup adds every copy as new, after asking. A replace makes the phone follow the backup's account, or none when the backup names none. The preview says so whenever the followed account would change.

### Safety Backups And Leftover Files

Before a replace, and only then, the app saves the current collection as a safety backup. A merge saves none. Safety backups are in Files under On My iPhone › Grimoire › Safety Backups, and the app keeps the newest five. To undo a replace, import its safety backup with Replace.

iOS sometimes gives Grimoire its own copy of a file you open, in the `Inbox` folder beside Safety Backups. The app never deletes those copies, so delete them in Files when you no longer need them.

### Import Limits

An export has no size limit, but an import does: a backup over 100,000 copies or 64 MiB can be exported, and then neither the phone nor the website can import it. A collection that large cannot be replaced on the phone either, because its safety backup could not be read back. The ManaBox CSV limits are the website's, in [Scanner Export Collection Import](../../openspec/specs/collection-management/spec.md#requirement-scanner-export-collection-import).

### The Shared Import Fixtures

The web's tests and the app's read the same files, so one list of cases holds both to the same outcomes. `collection-backup/v1/` and `manabox-csv/v1/` under `src/contracts/` each hold the files, the catalog facts they assume, and a `cases.json` with every case's platforms and expected outcome. A phone outcome that differs from the web's is under the case's `expect.ios`.

- **Finding them.** The package tests read the files from the repository, not from a bundle: `ContractFixtures.swift` in the `GrimoirePortability` tests walks up from its own source file to `src/contracts/`. A new case therefore needs no change to the Xcode project.
- **Recording the ManaBox outcomes.** The expected outcomes in `cases.json` and the key vectors in `name-keys.json` come from the web's own output. The .NET tests write them when `GRIMOIRE_MANABOX_CONTRACT_WRITE=1` is set; [Collection Import Tests](development.md#collection-import-tests) has the commands. Never edit them to make a Swift test pass.
- **Letter case.** The importers take their case mappings from `TextCase` ([The Shared Case Table](#the-shared-case-table)), never from Foundation. `PortabilityText` in `GrimoirePortability` adds the web's trimming, its case-insensitive compare, and the keys that match a ManaBox row to a print.

### Timing Large Imports

```bash
TEST_RUNNER_GRIMOIRE_IOS_SCALE=1 pnpm ios:test
```

This adds `PortabilityScaleTests` to the run, which is skipped otherwise. It exports, previews, and replaces a 100,000-copy collection and imports 10,000-row ManaBox files, prints each time on a line that starts with `SCALE`, and fails when a step goes over its time or memory budget. `xcodebuild` removes the `TEST_RUNNER_` prefix, so with `swift test` in the package folder, set `GRIMOIRE_IOS_SCALE=1`.

## Design Tokens And Icon

The app's colours and spacing constants are generated from the web's `src/frontend/src/app/styles.css` by `node scripts/ios/design-tokens.mjs`. After a palette or foundation token changes, run it and commit what it writes; `pnpm test:scripts` fails until you do. [iPhone Mapping](../design/design-system.md#iphone-mapping) in the design system guide has the rules, and its App Icon bullet names the icon files.

## The Shared Case Table

The app changes letter case exactly as the web does, whatever Unicode version the phone ships: collection names in the Name and Highest Value orders and set codes as the web's `TextCaseMapping` does, and the collection search as the web's `ToLowerInvariant` does, through the table's simple mappings. The importers use the same table ([The Shared Import Fixtures](#the-shared-import-fixtures)). Three files form the chain:

1. `src/contracts/text/case-v1.json`: every Unicode scalar whose full or simple lower or upper case mapping differs from itself, with the full mapping from `TextCaseMapping.Downcase` or `Upcase` and the simple one from `Rune.ToLowerInvariant` or `ToUpperInvariant`. `tests/Grimoire.Server.Tests/Contracts/TextCaseContractTests.cs` writes it and checks it.
2. `src/ios/Packages/GrimoireData/Sources/GrimoireData/Text/TextCaseTables.generated.swift`, which `node scripts/ios/text-tables.mjs` writes from the JSON. With `--check` it writes nothing and exits 1 when the committed file differs, and 2 when the JSON is not `grimoire-text-case` version 1; `scripts/ios/text-tables.test.mjs` runs that check in `pnpm test:scripts`, so CI holds the chain with no Xcode.
3. `TextCase` in `GrimoireData`, which maps text scalar by scalar from the generated tables; a scalar in no table maps to itself. `lower` and `upper` use the full mappings, and `lowerSimple` and `upperSimple` the simple ones.

After a change to `TextCaseMapping` or a .NET SDK update, rewrite the table, regenerate the Swift file, review both diffs, and commit them:

```bash
dotnet build tests/Grimoire.Server.Tests -c Release
GRIMOIRE_TEXT_CASE_WRITE=1 DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=true dotnet test --project tests/Grimoire.Server.Tests -c Release --no-build --filter-class Grimoire.Server.Tests.Contracts.TextCaseContractTests
node scripts/ios/text-tables.mjs
```

Build first without the variable and run the writer with `--no-build`. If `dotnet test` has to rebuild `Grimoire.Server` with the variable set, the OpenAPI document generated at build time in invariant mode differs from the committed one, and the build fails on OpenAPI drift.

- **Why invariant mode.** `Rune.ToLowerInvariant` and `ToUpperInvariant` follow the host's ICU when one is loaded, so macOS and CI's Ubuntu map some letters differently. Production's `runtime` image installs no `icu-libs`, so it runs in .NET's invariant globalization mode, whose case data ships inside the .NET runtime. Running the writer on your Mac with the SDK pinned in `global.json` and `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=true` uses the same runtime's data, so it reproduces production with no Docker. The writer refuses to write unless the variable is `true` or `1` and invariant mode is in effect. Revisit this if the `runtime` image ever installs `icu-libs`: production would then follow Alpine's ICU, and the writer would have to run in that image.
- **Host skew.** Without the variable, the test parses the file and compares it with the host's own mappings, so it passes on a host whose ICU differs from production's, such as a Mac or CI's Ubuntu, as well as in invariant mode. A scalar that both the file and the host map must have exactly the file's values. A scalar that only one side maps is tolerated, and listed in the test output, at or above U+0250; below U+0250 the only one-sided entries allowed are U+017F (`ſ`) upper-casing to `S`, which every ICU host does and invariant mode does not, and U+019B (`ƛ`) upper-casing to U+A7DC in the table alone: Unicode 16 added U+A7DC, and an older ICU, such as CI's Ubuntu, lacks it. `TextCaseMapping`'s own overrides (U+0130's lower case, its SpecialCasing upper-case entries, and U+0131's upper case) must match exactly on every host.

## Catalog Refresh And Card Images

When online, the app refreshes prices, finishes, and image links for the collection's printings at most once a day, for a card's printings when you open its detail, and for a group's printing when you open the group, from Scryfall's `/cards/collection`; [Architecture Overview](../architecture.md#iphone-app) has the limits and back-off. Settings shows the refresh status under the catalog facts, with Refresh Now, which turns on as soon as a collection printing is due, including one added since the last run. The section is missing when the catalog or the collection store could not be opened.

| Status | Meaning |
| --- | --- |
| "Never refreshed." | No run has completed yet |
| "Refreshed {day} at {time}. {n} cards updated." | The newest completed run, where `{day}` is "today" or its date, and how many printings it updated. Refresh Now is on when a collection printing is due; otherwise "Next refresh after {time}" says when the next one is |
| "Refreshing {done} of {total} cards." | A run is in progress |
| "Waiting for a network." | The network was unavailable at the last look; refresh resumes when it returns |
| "Scryfall asked Grimoire to slow down. Will try again after {time}." | Scryfall answered `429` twice in a row. No refresh starts until then, including Refresh Now and opened cards |
| "Couldn't refresh. Will try again after {time}." | Server errors, timeouts, or connection errors outlasted the retries, or Scryfall sent an unexpected answer. No refresh starts until then |

A time that is not today reads "{date} at {time}". Each run that ends is also recorded in the Usage Log as a `refresh_done` event with its trigger, outcome, and counts. Card images download when viewed, `normal` size on card detail and group detail, `small` in the print rows of card detail and Choose Printing, and `large` in the enlarged viewer, only from `https` links on `cards.scryfall.io`, and stay in the app's `Caches` folder, at most 300 MB; Settings shows the cache's size, and Clear Image Cache deletes the images after asking.

## Messages In The App

| Message | Meaning | What To Do |
| --- | --- | --- |
| "The card catalog could not be opened. Reinstall Grimoire from Xcode." | The bundled catalog is missing, has the wrong schema version, or its counts differ from its manifest | Run `pnpm ios:catalog --force`, then run the app from Xcode again |
| After Export Backup or Import Backup, the screen stays empty and gray | iOS's own file picker probably stopped. The app cannot tell | Wait a few seconds. If nothing appears, close Grimoire in the app switcher, open it, and try again; the collection is unchanged |
| "Your collection could not be opened. Nothing in it was changed. Install the newest Grimoire build from Xcode." | The user database was refused (see [User Database Migrations](#user-database-migrations)). When a migration failed partway through the real file, as on a full disk, no copy changed, but the pending migrations before it may have applied; the next open continues from there | Install a build of the current `main`. A migration that has reached the phone cannot be reverted: a later build that does not register its identifier refuses the store, so fix forward by registering that migration again in the build you install |
| "Nothing Was Replaced" | The safety backup could not be saved or did not read back correctly, so the replace changed nothing | Free some space on the phone and try again. A collection past the [import limits](#import-limits) fails every time; use Merge instead |
| "This File Couldn't Be Downloaded" | The chosen or opened file is not on the phone yet, such as one in iCloud Drive, and did not arrive | Check the connection, then choose Try Again |
| "The usage log could not be opened. Grimoire keeps working without it." | `events.sqlite` could not be opened or was refused; events are dropped | Relaunch once; a passing failure, such as a locked file, clears. A log refused as written by a newer build stays unavailable on every launch until you install that build or a newer one. A damaged log also stays unavailable on every launch: the app has no way to reset it yet, and only deleting the app, which also deletes the collection, removes it |
