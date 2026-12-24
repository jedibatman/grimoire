# Grimoire

TL;DR: Grimoire is a personal trading-card collection manager, with Magic: The Gathering first. Its web app is ASP.NET Core and Vue 3 on PostgreSQL 16 and runs locally through Docker Compose, and a native iPhone app under `src/ios` is installed from Xcode. Run `pnpm install`, `pnpm start`, and `pnpm catalog:bootstrap`, then open `http://localhost:4100`.

## Status

| Area | Implemented |
| --- | --- |
| Accounts | Magic-link, password (JSON endpoint only), and external OIDC sign-in; account settings for email, locale, and linked identities; administrator promotion and the premium product-tier grant |
| API access | Grimoire's own OAuth2/OIDC provider, the versioned `/api/v1` catalog reads, collection operations, and collection export, and the interactive API docs at `/api/docs` |
| Catalog | Search and detail in the browser and over `/api/v1`, including a `keywords[]` filter that matches a card's catalog keywords without regard to letter case, with the catalog data date on card detail and a notice when legality may predate a card's release; import from the committed seed, Scryfall, or a server-local file; weekly snapshot, daily pricing, and daily refresh-signal jobs run by the worker |
| Rules support | Which cards the rules engine can play, from the committed rules support manifest: an "Engine: Verified", "Engine: Covered", or "Engine: Not Supported" badge and an Engine Coverage region with the reasons on card detail, and an Engine Coverage page at `/catalog/mtg/rules-support` with each format's counts, top blockers, and card lists filtered by status and blocker. Over `/api/v1` with `catalog:read`: `GET /api/v1/catalog/mtg/cards/{id}/rules-support`, `/rules-support/formats`, `/rules-support/formats/{format}`, and `/rules-support/formats/{format}/cards` |
| Glossary | Magic's keyword abilities and keyword actions at `/glossary` and `/glossary/:id`, derived from the latest ingested rules edition: each mechanic's rule number, rules text and examples, engine status, card parser recognition, Commander coverage counts, and example cards, with a link that browses the catalog by its keywords. The rules text comes only from a rules file the owner downloads by hand and loads with `pnpm rules:ingest --file`, and only signed-in users see it, in the browser. Browser routes only; there is no `/api/v1` glossary API |
| Collection | The collection in the browser at `/cards`, searchable by card name, set code, or notes, and over `/api/v1/cards`; the add, pack, and re-identification controls, owned counts, and Add One with an exact Undo on the catalog pages, a keyboard-driven Quick Add page at `/cards/quick-add`, and an Import And Export page at `/cards/import-export` (`/cards/import` redirects there) that imports a ManaBox CSV export, restores a Grimoire backup by merging it into the collection or replacing the collection with it, each after a preview (there is no `/api/v1` import), and exports the collection as a Grimoire backup or a ManaBox CSV file, in the browser and over `/api/v1` |
| Decks | Decks in the browser at `/decks`: sections and commanders, a pasted or uploaded deck list previewed before it is saved in one of three modes, and a report of owned copies, value, mana curve, colors, and legality. Browser routes only; there is no `/api/v1` deck API |
| Analytics | A daily collection value snapshot captured after every collection change, the premium dashboard at `/analytics` (value history, movers, losers, and concentration), the analytics panel on `/cards`, and product events from the collection and catalog pages. Browser routes only; there is no `/api/v1` analytics API |
| Playtesting | The Commander playtester at `/decks/:id/playtest`: a deck and three opponent decks at a four-seat table, three seats played by a deterministic AI that attacks and blocks, after a readiness check of the ruleset, banlist, catalog, and decks. Sessions live in the one `web` process's memory: a browser reload resumes one, and a `web` restart ends them all. The `pnpm rules:ingest`, `pnpm banlist:ingest`, and `pnpm playtest:coverage` commands load rulesets and banlists and report card capability coverage. Browser routes only; there is no `/api/v1` playtest API |
| Operations | The administrator import API and the operator console at `/admin`: catalog and pricing, product access, and usage |
| iPhone | A native app under `src/ios`, installed from Xcode with the owner's own signing, that keeps its data on the phone: four tabs (Collection, Search, Scan, Settings); a read-only catalog built from the committed seed bundle and bundled with the app, whose data date and counts Settings shows; catalog search by card name, with set, rarity, color, and card type filters and recently viewed cards, and card detail with the card's legality and every printing, its prices, and owned counts, where tapping a printing shows it; the collection with the web's per-copy rules, its value, copy, and unique card tiles, search, sorts, filters, group detail, edits, and deletes; a print row's Add and Add To Collection with an exact Undo, and an Add Cards screen (the web's Quick Add); an Import And Export screen that exports the collection as a Grimoire backup, restores a backup by merging it in or replacing the collection with it, and imports a ManaBox CSV export, each import after a preview; card images downloaded when viewed and cached on the phone; prices, finishes, and image links refreshed from Scryfall while the app is open; a Usage Log of named events, with no card names or free text, that Settings exports and clears and `pnpm ios:events-report` reads on a Mac; and an About screen with the notices below. Scanning is not built: the Scan tab says so. [iOS Development](docs/development/ios.md) has the commands |

Grimoire is local-only: there is no hosted environment, deployment pipeline, app store distribution, or external user, and CI validates without deploying anything. The iPhone app is installed only from Xcode with the owner's own free Apple signing. New work starts as a bounded change under [`openspec/changes/`](openspec/changes/); the move to .NET and Vue finished with the archived [`modernize-grimoire-platform`](openspec/changes/archive/2026-11-25-modernize-grimoire-platform/) program.

## Stack

- **Backend:** .NET 11 (SDK pinned in `global.json`), ASP.NET Core Minimal APIs, EF Core with Npgsql on the 10.x line, and PostgreSQL 16, as a feature-first modular monolith ([decision record 0004](docs/decisions/0004-dotnet-feature-first-modular-monolith.md)).
- **Frontend:** Vue 3, Vite, strict TypeScript, Vue Router, and TanStack Query, with a generated `openapi-typescript` and `openapi-fetch` contract ([decision record 0003](docs/decisions/0003-vue-frontend.md)).
- **iPhone:** SwiftUI in Swift 6 language mode for iOS 27, with GRDB over SQLite as the only third-party dependency, as one app target and five local Swift packages, tested with Swift Testing and XCTest ([decision record 0009](docs/decisions/0009-native-ios-app.md)).
- **Tests:** xUnit, Vitest, Testing Library, MSW, Playwright, and axe.
- **Tooling:** Docker Compose for local runs and GitHub Actions for CI.

## Quick Start

```bash
pnpm install
pnpm start
pnpm catalog:bootstrap
```

`pnpm start` builds the image, migrates the database, starts `web` and `worker` (the job runner), and serves the app on `http://localhost:4100`, ready with catalog state `not_ready`. `pnpm catalog:bootstrap` then imports the committed seed bundle, and the catalog becomes `available`. The collection at `/cards` works as soon as `migrate` has run, though adding an MTG card needs the imported catalog to pick its print. After that, `pnpm catalog:sync` queues a Scryfall snapshot refresh for the worker, and `pnpm jobs` lists, retries, and cancels jobs or runs a schedule now. You need Docker with Compose, Node 24.11 or later, and pnpm 10.17.1.

This day-to-day stack is the `grimoire-app` Compose project, and it holds your real data: `pnpm reset` refuses to delete a database with users unless you pass `--discard-data`, which writes a backup first. Validation and tests use a separate, disposable `grimoire-validate` project on `http://localhost:4110`, so `pnpm validate` never touches your data. [Development](docs/development/development.md) covers both profiles, the native loop, catalog data, and validation. [Operations](docs/operations/operations.md) covers health, the catalog, collection, deck, analytics, and playtest states, the rules support manifest and format snapshot, playtest sessions and their restart loss, the worker, diagnostics, reset, backups and restore, identity credentials, administrator promotion, the analytics grant, and the ruleset, banlist, and coverage commands, and the glossary's rules states.

## Identity

Users sign in with emailed magic links from `/users/log-in`, or with a configured external OpenID Connect provider (none is configured by default). A JSON endpoint also accepts passwords, with no browser form. Browser sessions live server-side in the database. Signed-in users manage their email, locale, and linked identities at `/users/settings`, and the one-shot `promote-admin` mode grants administrator status, which opens the operator console at `/admin`. The premium product tier opens the analytics dashboard at `/analytics`; an administrator grants it in the console's product-access section, or the one-shot `grant-analytics` mode grants it from the command line. Administrator status and the premium tier are independent: neither implies the other.

`User` is the canonical principal, and an external identity is never linked to an existing account by email alone. Authorization stays internal: scopes, ownership, and administrator status decide access, never upstream provider roles.

Grimoire is also its own OAuth2/OIDC provider. `migrate` registers its clients, today only the API documentation client, from a checked-in manifest. Access tokens with `catalog:read` call the `/api/v1` catalog and rules support reads, and those with `cards:read` or `cards:write` the `/api/v1/cards` collection operations, including from the `/api/docs` page. A token with `cards:read` also downloads the collection as one file through `GET /api/v1/collection/export/{format}`, where `{format}` is `grimoire-backup` or `manabox-csv`. A token with `catalog:admin`, for an administrator, starts a catalog import through `POST /api/v1/admin/catalog/mtg/import`.

No mail adapter ships: in Development, account mail goes to an in-memory preview at `/dev/mailbox`. [Identity](docs/architecture.md#identity) and [Identity Provider](docs/architecture.md#identity-provider) have the model, and the [`identity-and-access`](openspec/specs/identity-and-access/spec.md) main spec has the rules.

## Documentation

Each kind of information has one owner:

| Information | Owner |
| --- | --- |
| Normative current behavior | [`openspec/specs/`](openspec/specs/) (synced main specs) |
| Active scope, design, tasks, status | [`openspec/changes/`](openspec/changes/) |
| Wire syntax | [`grimoire.json`](src/backend/Grimoire.Server/openapi/grimoire.json) for the application routes and [`grimoire-public.json`](src/backend/Grimoire.Server/openapi/grimoire-public.json), served at `/api/openapi`, for `/api/health` and `/api/v1` |
| Index of current documents | [`docs/README.md`](docs/README.md) |
| Implemented architecture and local topology | [Architecture Overview](docs/architecture.md) |
| Local development and validation | [Development](docs/development/development.md) |
| Building, testing, and installing the iPhone app | [iOS Development](docs/development/ios.md) |
| Health, diagnostics, operator tasks, reset, recovery | [Operations](docs/operations/operations.md) |
| Interface design conventions and the documented foundation tokens | [Design System](docs/design/design-system.md) |
| Accepted costly rationale | [Decision records](docs/decisions/decision-index.md) |
| Contributor and agent working rules | [AGENTS.md](AGENTS.md) |
| Third-party data sources and trademarks | [Data And Trademarks](#data-and-trademarks) |
| Vulnerability reporting | [SECURITY.md](SECURITY.md) |
| History | Git and [`openspec/changes/archive/`](openspec/changes/archive/) |

When a current document conflicts with a synced main spec or a generated OpenAPI document, the spec or generated contract governs and the document is a defect. A mechanical correction with no requirement or task effect is a trivial fix; any other correction goes through an OpenSpec change. A current document never introduces, widens, or relaxes a requirement. Documents summarize a capability and link its spec rather than restating it.

## Data And Trademarks

The MIT license in [`LICENSE`](LICENSE) covers Grimoire's own code and documentation only.

- **Scryfall data.** The card, set, and symbol files of the catalog seed bundle in `src/catalog-seed/mtg` (not Grimoire's own `rules_support_manifest.jsonl`), the bundled symbology file `src/backend/Grimoire.Server/Features/Catalog/Internal/Symbology/symbology.v1.json`, the iPhone app's mana and set symbol images in `src/ios/Grimoire/Resources/Symbols.xcassets` and their lock `src/ios/Config/symbol-images.lock.json`, and the Scryfall-derived test fixtures under `tests/Fixtures/catalog` and `tests/Fixtures/decks` come from [Scryfall](https://scryfall.com). The MIT license does not cover them. Grimoire is not produced by or endorsed by Scryfall.
- **Wizards of the Coast content.** Magic: The Gathering card names, card text, mana symbols, set symbols, and other game content belong to Wizards of the Coast.
- **Fan Content Policy.** Grimoire is unofficial Fan Content permitted under the [Fan Content Policy](https://company.wizards.com/en/legal/fancontentpolicy). Not approved/endorsed by Wizards. Portions of the materials used are property of Wizards of the Coast. ©Wizards of the Coast LLC.

The iPhone app bundles a catalog built from the seed bundle's card, set, and symbol files. It also bundles Scryfall's mana and set symbol images, and its About Grimoire screen shows these notices. When online, it also downloads card images from Scryfall as cards are viewed and refreshes prices from Scryfall.

## Known Gaps

- Collection import reads two file types, in the browser and in the iPhone app. A ManaBox CSV export is one file of at most 2 MiB, 10,000 rows, and 25,000 copies; its import only adds MTG copies, never updates or removes them, and does not record a copy's language, misprint, altered, signed, or proxy flags. A Grimoire backup is one file of at most 64 MiB and 100,000 copies. There is no `/api/v1` import, text-list import, or import from another scanner app. The ManaBox CSV export, which the iPhone app does not have, holds only Magic copies with a catalog print and a finish and condition ManaBox CSV can hold, and leaves out notes, `updated_at`, and copy ids; its `Added` column is the earliest `inserted_at` of the copies on that row.
- Playtest sessions are never saved: a `web` restart ends every game, and only one `web` process may run. There are no saved games, replay browser, remote players, other seat counts, or owner-chosen seeds.
- There is no mail delivery outside the Development preview ([OD-7](openspec/changes/archive/2026-11-17-establish-dotnet-identity/design.md#open-decisions) in the archived identity design).
- Scryfall is the only catalog source for metadata, prices, and images; there are no provider-specific boundaries ([decision record 0001](docs/decisions/0001-scryfall-current-catalog-source.md)). Pricing covers the daily refresh and freshness reporting only, with no wider market intelligence and no public pricing API.
- There is no billing-backed plan catalog, self-serve plan change, checkout, or subscription synchronization.
- There are no marketplace integrations, organizations or team-level authorization, or dynamic OAuth client registration.
- The iPhone app has no scanning and does not sync with the web app: a Grimoire backup file, moved by hand, is the only link between them. Its catalog search matches card names only, with no typo tolerance or keyword filter. It refreshes prices, finishes, and image links only while it is open, and only for printings its bundled catalog holds, so new cards, new printings, and Oracle text arrive only with a new build. It installs only from Xcode, and a build signed by a free team runs for 7 days.
