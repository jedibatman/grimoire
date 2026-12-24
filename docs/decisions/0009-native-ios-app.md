# 0009. Native iOS App

- Status: Accepted
- Current state: Current
- Date: 2026-12-08
- Current since: 2026-12-14
- Related: [decision record 0001](0001-scryfall-current-catalog-source.md), [decision record 0003](0003-vue-frontend.md), [decision record 0006](0006-local-rule-text-in-the-app.md), [Per-Copy Persistence And Exact Grouping](../../openspec/specs/collection-management/spec.md#requirement-per-copy-persistence-and-exact-grouping), [Full Default-Cards Dataset Selection](../../openspec/specs/catalog-management/spec.md#requirement-full-default-cards-dataset-selection), [add-app-icons archive](../../openspec/changes/archive/2026-12-08-add-app-icons/design.md)

## Context

On 2026-12-08 the Repository Owner made nine decisions for an iPhone app:

- **Code home.** This repository, under `src/ios`, governed by OpenSpec.
- **Install.** Free Apple signing from Xcode, so builds expire after 7 days. No TestFlight, iCloud, or Apple-hosted asset packs.
- **Scope.** Catalog search and card detail; the collection with the web's per-copy model, owned counts, quick add, undo, and value; ManaBox CSV import.
- **Backup.** One lossless Grimoire backup format that the phone and the web both export and import. The web gains an export and an import that can update copies.
- **Catalog.** The phone ships a full base catalog with build-day prices and no images. Images load on view and are cached. Online, details and prices refresh for the collection's cards and any card looked up or scanned. Each new build brings a fresh base.
- **Offline scanning.** The phone names the card with no network. It decides the printing online from a few card scans fetched from Scryfall's image servers; offline, the owner picks it from a short list.
- **Learning loop.** Each scan keeps its frames, its answer, and any fix, exportable for the recognition lab, under a storage cap the owner can clear. The lab decides what is learned.
- **Copy fields.** The web's; quantity is always 1.
- **Usage insight.** A local log of named events from the start, with no card names or free text. Nothing leaves the phone unless the owner exports it, and a small Mac report reads the export.

The standing scan rules also hold: no confirmation prompt on a confident answer; every answer visible with a one-tap fix; the answer stays on screen after the card leaves; answers scoring under 0.9 are never shown; capture is automatic, with a live box that shows progress; ManaBox's capture-first flow and continuous scan list are the model; unsleeved cards only.

At the time of this decision the repository had no place for such an app. `AGENTS.md` named homes only for the .NET and Vue source, the seed bundle, and the .NET tests, and none for Swift; the README listed mobile-native clients as a known gap, and no command built or tested Swift. The card recognizer lives in the recognition lab, a separate local repository.

## Decision

Grimoire gets a native iPhone app in this repository.

- **Native SwiftUI in `src/ios`.** Swift 6 language mode, iOS 27 minimum, iPhone only.
- **GRDB, with a read-only bundled catalog and a writable user database.** The catalog is built from the committed seed bundle and bundled with the app. The user database holds the collection and takes append-only migrations.
- **A local usage log whose event list is a contract.** Each change that adds events lists them in its specs, and a test holds the specs and the app's event types together.
- **Free signing and local-only validation.** The owner installs from Xcode, and the Swift tests run on a Mac with `pnpm ios:test`.
- **One lossless backup format shared with the web.** The phone and the web read and write the same file.
- **Recognition from the lab's exported artifacts.** The app runs the recognizer packs the lab exports. The lab's reusable Swift is copied in with its provenance noted. The app takes no dependency on the lab's repository.

**Alternatives considered.**
- *A separate repository.* The owner chose this one: one governance, one backup format, and fixtures shared between the .NET and Swift tests.
- *A web wrapper (Capacitor), or the web app installed to the home screen.* Neither gives offline recognition with Core ML and Vision, a camera pipeline at 10 frames a second, or a 120,000-print offline catalog. iOS already opens the web app in a web app window, as the archived `add-app-icons` change showed, and that stays as is.
- *React Native or Flutter.* A second interface stack to learn and govern for one platform, with the recognizer still in Swift.

## Program

The app arrives in five changes, in this order:

| # | Change | Depends On |
| --- | --- | --- |
| 1 | `add-ios-app-foundation`: the Xcode project, the data stores, the bundled catalog, the usage log, the shell, and the repository rules | None |
| 2 | `add-collection-backup-format`: the backup format and the web's export and import | None |
| 3 | `add-ios-catalog-and-collection`: search, card detail, catalog refresh, and the collection | 1 |
| 4 | `add-ios-collection-portability`: backup export and import and ManaBox CSV import on the phone | 2, 3 |
| 5 | `add-ios-card-scanning`: the Scan tab, recognition, and scan records | 1, 3, 4 (for its export only), and the recognition lab's G-pack, G-device, and G-intake-format gates |

The recognition lab's phone recognizer work lives in the lab's own repository, not in these changes.

## Not Covered

This decision does not cover decks on the phone, entries for games other than Magic: The Gathering, value history, a full catalog refresh inside the app, cloud sync, the Apple Developer Program or TestFlight, or a public release of the app. Any of them would need its own decision and OpenSpec change.

## Consequences

- The repository's layout and stack rules grow: Swift source lives under `src/ios`, with SwiftUI, Swift 6, iOS 27, GRDB as the only third-party dependency, local packages under `src/ios/Packages/`, and usage events recorded only from the app target.
- iOS stays outside CI and `pnpm validate`. Linux runners have no Xcode, and CI minutes are metered. The Node tests under `scripts/ios/` need no Xcode, so they still run in `pnpm test:scripts`. A branch that changes `src/ios` or `scripts/ios` passes `pnpm ios:test` before it merges.
- The owner runs Debug builds on a phone that holds real data, so the app protects that data: a schema change never erases the database; migrations are append-only, in reserved blocks per change; a store written by a newer build is refused and left exactly as found; and only builds from `main` go on the phone. Deleting the app deletes its data. Only a backup that the owner exported and saved outside the app survives that.

## Became Current

[`add-ios-app-foundation`](../../openspec/changes/archive/2026-12-14-add-ios-app-foundation/design.md) was merged and archived on 2026-12-14, so the app shell, its stores, and the repository rules exist on `main`; the [`ios-application` spec](../../openspec/specs/ios-application/spec.md) holds its requirements.

## Reassessment Trigger

Revisit this decision before any public release of the app, before joining the Apple Developer Program, or before adding sync.
