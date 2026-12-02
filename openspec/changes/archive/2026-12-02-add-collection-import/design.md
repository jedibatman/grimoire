## TL;DR

Import a ManaBox CSV export into the collection. Read it by header name, resolve each row to a catalog print by its `Scryfall ID` (which is Grimoire's print identifier) or else by set code, collector number, and name, map finish and condition, and show a client-held preview. Saving re-parses and re-resolves the file in one serialized collection transaction, compares the preview fingerprint, and inserts per-copy rows. No schema change, no new dependency, no `/api/v1` route. The owner approved the defaults on 2026-12-01: Cardmarket-to-US condition mapping by scale (Decision 5), skip-and-confirm for bad rows (Decision 7), and, revised the same day, running at the same time as the rules-engine changes under a file-level ownership split (Decision 15).

## Context

- **Where this comes from.** The card-recognition exploration (2026-12-01) concluded that Grimoire should first accept the output of a scanner app that already identifies exact printings ("Option Zero"), and that any later recognition work must beat that import. The owner chose to do this first.
- **What scanner apps export.** Research on 2026-12-01 found that ManaBox's documented collection, binder, and list export is CSV only, and that its header has drifted over time:
  - older: `Name,Set code,Set name,Collector number,Foil,Rarity,Quantity,ManaBox ID,Scryfall ID,Purchase price,Misprint,Altered,Condition,Language,Purchase price currency`
  - current: the same plus `Signed`, `Proxy`, `Added`, and, for a whole-collection export, leading `Binder Name,Binder Type`.

  `Foil` is `normal`, `foil`, or `etched` (blank seen for normal). `Condition` uses Cardmarket's grades in snake_case (`mint`, `near_mint`, `excellent`, `good`, `light_played`, `played`, `poor`). `Language` uses Scryfall-style codes, with `zh_CN` and `zh_TW` for Chinese. Set codes are uppercase. Sources: the ManaBox import/export guide, and the open-source parsers MtgCsvHelper, MtgDesktopCompanion, and listing-assistant-for-cardmarket. No scanner app was found that exports a collection as a text list; text export is a deck feature. Delver Lens can add a `Scryfall ID` column only when the user configures it, and Dragon Shield and TCGplayer exports have no Scryfall identifier.
- **Catalog identity.** `catalog_prints.id` is the Scryfall card identifier (`docs/decisions/0001-scryfall-current-catalog-source.md`; `ICatalogPrintLookup.ResolveForReferenceAsync` "resolves an MTG Scryfall print"). The catalog is `default_cards`: about 120,000 printings, almost all English. A non-English ManaBox row's `Scryfall ID` usually names a print the catalog does not have.
- **Collection rules this must keep.** Per-copy records of quantity one, grouping on eight fields, catalog-backed identity, finish availability, the condition vocabulary (`mint`, `near_mint`, `light_played`, `moderately_played`, `heavily_played`, `damaged`), the 5,000 quantity bound, and owner-serialized mutations that hold referenced prints before writing (`openspec/specs/collection-management/spec.md`). The collection table has no language column.
- **Precedent.** Deck import already does client-held preview and verified apply with fingerprints (`openspec/specs/deck-management-and-import/spec.md`, "Client-Held Import Preview And Verified Apply"; `Features/Decks/Internal/Import/**`). Its parser is a deck-list grammar with sections and commanders and refuses CSV, so the collection import reuses its pattern, not its parser.
- **Feature boundary.** Collection reaches the catalog only through `Features/Catalog/Contracts`. `ICatalogPrintLookup` today resolves one print at a time.

## Goals / Non-Goals

**Goals:**
- One upload of a ManaBox export adds the right prints, finishes, conditions, and copy counts, after a preview the owner confirms.
- Exact identity: no fuzzy matching and no guessed prints.
- Safe saving: stale-safe against catalog replacement and forged requests, serialized with the owner's other mutations, all or nothing.
- Bounded cost: a 10,000-row file previews and applies with a fixed number of catalog queries.

**Non-Goals:**
- Image recognition, text lists, and other apps' CSV formats.
- Recording language, misprint, altered, signed, proxy, purchase price, or binder.
- Replace or sync modes, duplicate-import detection, and a bearer `/api/v1` import route.

## Decisions

### Decision 1: Accept ManaBox CSV Only, Read By Header Name

The import accepts one file shape, a ManaBox export, identified by its header. Required columns: `Name`, `Set code`, `Collector number`, `Quantity`, `Foil`, `Scryfall ID`, each exactly once (trimmed, case-insensitive). Recognized optional columns: `Condition`, `Language`, `Misprint`, `Altered`, `Signed`, `Proxy`. Everything else is ignored, so header drift that adds columns does not break the import.

*Why not a generic CSV with column mapping:* it needs a mapping UI and per-app vocabularies the owner does not use yet. *Why not text lists:* no scanner exports a collection as text, and decks already own that grammar. Other formats can each be a later change that adds a header recognizer and value map beside this one.

### Decision 2: A Small RFC 4180 Reader In The Feature

`Features/Collection/Internal/Import/Csv/CollectionCsvReader.cs` reads comma-delimited RFC 4180: quoted fields, doubled quotes, quoted line breaks, `\r\n`/`\n`/`\r` record ends, a leading BOM ignored, blank records ignored. It reports each record's starting line number. An unterminated quote is the file-level `malformed_csv`; a record whose field count differs from the header's is the row error `malformed_row`. It is a single forward pass with no regular expressions and no backtracking, so input size bounds its time.

*Why not CsvHelper or another package:* the dialect is fixed and small, and the repository adds dependencies only when an approved feature shows the need. The reader is about a hundred lines with exhaustive unit tests.

### Decision 3: Bounds

- File: at most 2,097,152 bytes, checked on the raw upload before decoding; strict UTF-8; no control character other than tab, carriage return, or line feed (`invalid_encoding`). That last rule keeps the JSON size of the source text bounded: `JSON.stringify` writes C0 characters as six-byte escapes.
- Records: at most 10,000 data records.
- Quantity: 1 to 5,000 per record, the existing collection bound.
- Total: at most 25,000 copies across importable records (`import_too_large`), which keeps one apply transaction's inserts bounded.
- Request bodies: the multipart preview body is capped at 2,162,688 bytes (2 MiB plus 64 KiB of multipart framing). The apply JSON body carries the source text. With C0 characters refused, the browser's JSON escaping can at most double it (quotes, backslashes, tab, CR, LF), so it is capped at 4,718,592 bytes (4.5 MiB), and the decoded source text is checked against the 2,097,152-byte bound again.

A large collection exports binder by binder; a 10,000-row cap covers a typical whole-collection export (ManaBox writes one row per distinct print, finish, condition, and binder).

### Decision 4: Resolution Order And Name Check

For each record:
1. Parse `Scryfall ID`. When it is a hyphenated UUID and the catalog holds that print, resolve to it. The ID is authoritative, so the row's `Name` is not compared (ManaBox may write a localized or face name).
2. Otherwise resolve by `Set code` and `Collector number` under the deck print-hint normalization: both trimmed, the set code uppercased, the collector number lowercased with leading `#` characters removed. Exactly one local print must have the pair, and its card name or a face name must equal `Name` under the deck resolver's normalization (case-insensitive, whitespace collapsed, spaced `/` and `//` alike). The catalog performs that comparison (Decision 9), so the normalization stays in one place. Checked in this order: zero prints is `print_not_found`, several is `ambiguous_print`, and one print whose names differ is `print_name_mismatch`. Only `mtg` prints from `scryfall` are candidates, the same filter the single-print lookup uses. A row that had a `Scryfall ID` the catalog lacks and resolves here carries `scryfall_id_not_in_catalog`.

This is how a German or Japanese copy lands on its English printing: same set and number, English name in ManaBox's `Name`. The `language_not_recorded` warning tells the owner.

Resolution uses a new set-based method on the catalog contract (Decision 9), so the whole file costs two lookups.

### Decision 5: Field Mapping, Including The Condition Scale (Owner Choice)

- `Foil`: `normal` or blank → `nonfoil`; `foil` → `foil`; `etched` → `etched`; anything else → `invalid_finish`. The finish must pass the existing finish-availability rule (`finish_unavailable`).
- `Condition` (**owner choice**). ManaBox writes Cardmarket's seven grades; Grimoire stores six US grades. In both options an absent column or a blank value maps to `near_mint`, any other value is `invalid_condition`, and the preview shows the mapped condition on every row.

  | ManaBox Value | Option A: By Scale (Drafted Default) | Option B: By Name |
  |---|---|---|
  | `mint` | `mint` | `mint` |
  | `near_mint` | `near_mint` | `near_mint` |
  | `excellent` | `light_played` | `near_mint` |
  | `good` | `moderately_played` | `light_played` |
  | `light_played` | `heavily_played` | `light_played` |
  | `played` | `damaged` | `heavily_played` |
  | `poor` | `damaged` | `damaged` |

  - Option A follows the converter convention found in research (MythicHub): Cardmarket grades are stricter than their US namesakes. It stores a lower grade than the word in the file, and it merges `played` and `poor`.
  - Option B keeps each word's nearest US namesake and moves grades without one up a step. It stores the word the owner chose in ManaBox, but may overstate condition by US standards.

  The default stays unless the owner picks B, which changes only the spec's mapping list and the tests.
- `Quantity`: a decimal integer of ASCII digits from 1 to 5,000, else `invalid_quantity`.
- `Language` other than blank or `en` → warning `language_not_recorded`. `Misprint`, `Altered`, `Signed`, `Proxy` equal to `true` (case-insensitive) → one warning `attribute_not_recorded` whose details name the attributes.
- Notes: none. Putting language or flags into notes would split groups and is not asked for.

### Decision 6: Client-Held Preview And Verified Apply

Mirrors the deck import:
- **Preview** (`POST /app-api/collection/import/preview`, multipart, one `file` part): one read-only `REPEATABLE READ` transaction reads the collection gate, checks general catalog readiness (`catalog_not_synced` otherwise, as the deck resolver does), and resolves every record. The response carries the source text, source hash, records, issues, totals, completeness, and the preview fingerprint (the canonical text in the spec requirement, SHA-256, lowercase hex).
- **Apply** (`POST /app-api/collection/import/apply`, JSON `{ sourceText, previewFingerprint }`): one collection mutation through the mutation runner in `CollectionMutations`, which opens a `READ COMMITTED` transaction, takes the owner's advisory lock (`CollectionLocks.AcquireOwnerAsync`), and owns the deadlock retry and conflict outcome.

  Today the runner is private to `CollectionMutationService` (`RunAsync`). Each attempt commits one group (`Attempt.Commit`), logs event 1710 with a group size, returns one card summary, and maps a print foreign-key violation to `Invalid(catalog_print_id)` with event 1716. Slice C generalizes it to `RunAsync<TResult>` with a per-kind commit handler:
  - The handler produces the result and the commit event.
  - The handler says how a print foreign-key violation maps: create, update, and delete keep today's mapping, and the import maps it to stale.
  - The import's commit event is 1731, not 1710.
  - Existing kinds keep identical behavior and events. The existing failure-injection and serialization suites run unchanged to prove it.

  Inside the import's body:
  1. Re-parse and re-resolve the source text.
  2. Hold every resolved print `FOR KEY SHARE`, in ascending identifier order, in one statement (Decision 9), before touching any collection row. A resolved print the hold no longer finds answers stale. This is the deck apply's resolve-then-lock order.
  3. Rebuild the preview and compare fingerprints; a mismatch is stale and, otherwise, an incomplete rebuild is incomplete, both before any write.
  4. Insert the copies with one multi-row `INSERT` per batch of at most 1,000 rows, each copy quantity one, notes null.
  5. Commit, then notify observers once with `Create`.

  A foreign-key violation from a print removed between resolution and hold rolls back and answers stale. A deadlock retries the whole transaction once, then answers the existing `409` collection conflict.

  Wire contract (spec requirement "Collection Import Browser Transport", mirroring the deck browser transport):
  - Members are camelCase.
  - Stale is `409` `urn:grimoire:problem:collection-import-stale`, judged before completeness.
  - Incomplete is `422` `urn:grimoire:problem:collection-import-incomplete`, with the rebuilt preview as the `preview` extension member.
  - Malformed request members are `400` `urn:grimoire:problem:validation`.
  - Over-limit bodies are `413` `urn:grimoire:problem:payload-too-large`, while a file over the 2 MiB import limit but within the body limit gets a `file_too_large` preview.
  - Collection-unavailable and conflict reuse the existing collection Problems.

The fingerprint includes each resolved print's canonical name, set code, and collector number: a catalog upsert can rewrite them in place, and a `FOR KEY SHARE` hold does not block that. The client holds the preview; the server never trusts a client-supplied print. Because the import only adds, there is no collection content fingerprint: the owner's other edits between preview and apply cannot make the additions wrong.

### Decision 7: What A Bad Row Does (Owner Choice)

- **Option A: skip and confirm (drafted default).** A record with an error is `skipped`. The preview is complete when the file has no file-level problem and at least one importable record. If every record is skipped, the file-level `no_importable_rows` applies. The fingerprint covers every record's status, so the owner confirms the exact skipped set, and the view names the skip count beside Save. One odd promo in a long export doesn't block the rest, but the owner must add each skipped card by hand afterward.
- **Option B: all or nothing (the deck import's rule).** Any row error makes the preview incomplete, and Save is unavailable until the file is fixed. Nothing is ever partially imported, but the owner must edit the export or delete the problem rows in ManaBox before importing.

Picking B changes the completeness sentence of the spec's preview requirement, removes `no_importable_rows` and the skipped-count text in the view, and changes the matching tests. The default stays unless the owner picks B.

### Decision 8: Additive Only, No Duplicate Detection

The import never updates or deletes. Copies join existing groups through the grouping rule, because the inserted rows' eight grouping fields equal those of matching existing copies. Re-importing a file adds its copies again; the view states this beside Save. Detecting repeats would need a new table of import receipts, which is a schema change for a rare mistake the owner can undo by editing the groups.

### Decision 9: Set-Based Catalog Print Contract

`ICatalogPrintLookup` gains one method, which filters `game = 'mtg' AND provider = 'scryfall'` as `ResolveForReferenceAsync` does:
- `ResolveForImportAsync(IReadOnlyCollection<Guid> printIds, IReadOnlyList<CatalogImportPrintKey> keys, DbTransaction transaction, CancellationToken)`, where `CatalogImportPrintKey` is `(SetCode, CollectorNumber, Name)` → for each requested identifier its `CatalogPrintReference`, and for each key, in request order, every print with that set code and collector number, ordered by identifier, each flagged with whether its card name or a face name equals the key's `Name` under the deck resolver's normalization, reused inside Catalog rather than copied. Two queries using `= ANY(@array)` and `unnest` joins; no locks; runs on the caller's transaction at its isolation level.
- The hold reuses the existing `ICatalogImportResolver.LockReferencesAsync` with an empty Oracle-card set. It already takes `FOR KEY SHARE` on many prints in ascending identifier order and reports the missing ones. No new lock method is needed.

`CatalogPrintReference` is unchanged. Collection keeps never joining catalog tables and never normalizing card names itself.

### Decision 10: Where The Code Lives

`Features/Collection/Internal/Import/`:
- `Csv/CollectionCsvReader.cs`: Decision 2.
- `ManaBox/ManaBoxHeader.cs`, `ManaBox/ManaBoxFieldMapping.cs`: Decisions 1 and 5.
- `CollectionImportResolver.cs`: Decision 4 over the catalog contract.
- `CollectionImportPreviewBuilder.cs`, `CollectionImportFingerprint.cs`, `CollectionImportRecords.cs`: Decision 6 shapes.
- `CollectionImportService.cs`: preview and apply transactions.
- `CollectionImportWriter.cs`: batched inserts.

`Internal/Http/CollectionImportEndpoints.cs` maps the two routes on a new `/app-api/collection/import` group (the existing group is `/app-api/collection/cards`) with the authenticated-user policy, request protection, and per-route body limits; `CollectionModule` registers the services. The browser OpenAPI document gains the two operations. The `/api/v1` document does not change.

### Decision 11: Vue

- Route `/cards/import` in the lazy collection group, `requiresSession`.
- `CollectionImportView.vue`: a labelled file input (`accept=".csv"`), the "nothing is saved until you select Save" note, and the uploading, file-refused, and preview states.
- The preview shows a totals summary, an issues list (line, code label, message), and a paged rows table of 100 per page with prev/next buttons that announce the page. Each row shows the canonical card name, set, number, finish, condition, copies, and status.
- Save sends `{ sourceText, previewFingerprint }`. A stale answer discards the preview with a message, and success announces the copies added and routes to `/cards`.
- The held preview registers with the unsaved-work registry. Adapter functions go in `src/frontend/src/api/collection.ts`, with types from the regenerated `src/frontend/src/api/generated/schema.ts`.
- The view stays within the 60 KiB gzip collection budget. It adds no dependency, and the rows table is plain markup.

### Decision 12: Diagnostics

A new import sub-block `1730`–`1739` inside the collection block `1700`–`1799` (unused today; mutations are `1710`–`1719` and unavailable outcomes `1720`–`1729`):
- `1730` import previewed;
- `1731` import applied;
- `1732` import refused, stale or incomplete.

Each event carries the counts the spec names and the elapsed milliseconds, with no names, set codes, numbers, identifiers, or file text. Retry and conflict reuse the existing `1713` and `1714`. `DiagnosticEvents.Collection.cs` gains the sub-block constants and its summary, and `tests/Grimoire.Server.IntegrationTests/Diagnostics/DiagnosticEventRegistryTests.cs` gains the new range.

### Decision 13: Tests

- **Unit** (`tests/Grimoire.Server.Tests`):
  - The CSV reader: quoting, doubled quotes, quoted newlines, the three line endings, BOM, blank records, an unterminated quote, field-count mismatch, and a 2 MiB adversarial input that finishes in linear time.
  - Header recognition: both ManaBox headers, a binder export, missing and duplicate columns, and a Dragon Shield header.
  - Every field-mapping row, including each condition, each finish, blank values, and invalid values.
  - Error ordering, and fingerprint canonical text stability.
- **Integration** (`tests/Grimoire.Server.IntegrationTests`, against the disposable validation database with the committed catalog fixture):
  - Resolve by Scryfall ID; the foreign-language fallback; name mismatch; ambiguous pair; finish unavailable.
  - Preview leaves the collection unchanged; apply joins existing groups; apply twice doubles.
  - Stale after a catalog replacement; a forged fingerprint; an incomplete apply.
  - A print removed between resolve and hold answers stale; a deadlock retry.
  - A 10,000-row file with a query-count assertion; the collection-unavailable gate; anonymous and missing-protection requests refused.
  - Observer notified once.
  - Bearer-token calls to both routes answer `401`.
  - `catalog_not_synced` before any catalog import, while the collection list still reads.
  - `no_importable_rows`; a C0 control character answers `invalid_encoding`.
  - A rename of a resolved print between preview and apply answers stale.
  - Event redaction: the 1730–1732 events carry no card content or identifiers.
  - The existing collection failure-injection and serialization suites pass unchanged after the runner refactor.
- **Fixtures** under `tests/Fixtures/collection/manabox/`: a current collection export, an older list export, foreign rows, flagged rows, and malformed files. All are built from catalog-fixture prints, not real exports.
- **Frontend:**
  - Vitest for the adapter and the view's state machine.
  - A Playwright journey: upload, preview, save, and see the groups on `/cards`.
  - An accessibility matrix entry for `/cards/import` in its preview state.
  - The bundle budget check.
- **Stack script:** the two routes join the anonymous refusal checks in `scripts/stack/stack.mjs` and its test.

### Decision 14: Slices

One contributor writes at a time; the orchestrator commits each slice with its evidence and ticked tasks after `pnpm validate` and `pnpm check:naming`.

| Slice | Contents |
|---|---|
| A | Catalog contract and its integration tests (Decision 9) |
| B | CSV reader, ManaBox mapping, resolver, preview builder, and fingerprint, with unit tests |
| C | Preview and apply services, routes, OpenAPI, diagnostics, stack script, and integration tests |
| D | Vue view, adapter, generated schema, Vitest, Playwright, accessibility, and budget |
| E | Documentation |

Each slice gets an independent implementation review before its commit.

### Decision 15: Sequencing With The Active Changes

The active changes `switch-bundles-to-compiled-cards` (4a), `report-engine-coverage`, and `add-mechanic-glossary` overlap this one's write set:
- `Features/Catalog/**`, `tests/**`, `src/frontend/**`, `src/backend/Grimoire.Server/openapi/**`, and the generated schema;
- `scripts/stack/stack.mjs` and its test;
- `README.md`, `docs/architecture.md`, and `docs/development/development.md`.

AGENTS.md requires disjoint ownership while contributors are active.

The drafted order put this change first. When slice A started, it turned out 4a was already being built. The Repository Owner then approved (2026-12-01) running the two changes at the same time, on separate branches and worktrees, with ownership split **by file** instead of by directory:

- **This change owns:**
  - `Features/Catalog/Contracts/ICatalogPrintLookup.cs` and a new `Features/Catalog/Contracts/CatalogImportPrints.cs`;
  - `Features/Catalog/Internal/Reading/CatalogPrintLookup.cs`;
  - every new file it adds under `tests/**` and `tests/Fixtures/collection/manabox/**`;
  - `Features/Collection/**`;
  - the 1730 sub-block lines in `DiagnosticEvents.Collection.cs`;
  - the import's lines in `scripts/stack/stack.mjs` and its test;
  - the collection files under `src/frontend/src/features/collection/**` and `src/frontend/src/api/collection*.ts`.
- **This change reads without editing:** `Features/Catalog/Internal/DeckSupport/DeckImportKeys.cs`, `Features/Catalog/Internal/DeckSupport/CatalogImportResolver.cs` (its `HintKey` record and `LockReferencesAsync`, which must stay reachable inside Catalog), and `tests/Grimoire.Server.IntegrationTests/Catalog/DeckSupport/DeckCatalogTestHost.cs`.
- **4a and the later rules-engine changes own:** every other file in their write sets.
- **Files both must touch.** Each change adds only its own lines, entries, or sections and edits nothing else in them:
  - `tests/Grimoire.Server.IntegrationTests/OpenApi/AppOpenApiDocumentTests.cs`, the app route and problem-type lists (slice C);
  - `tests/Grimoire.Server.IntegrationTests/Diagnostics/DiagnosticEventRegistryTests.cs`, which `add-mechanic-glossary` also extends; each change adds only its own event ranges (slice C);
  - `tests/Grimoire.Server.Tests/ArchitectureBoundaryTests.cs`, where this change adds only `Import` to the Collection internal areas (slice B);
  - `src/frontend/src/app/router.ts`, `src/frontend/src/app/AppShell.vue`, `src/frontend/src/app/collection.test.ts`, `src/frontend/src/app/collectionFixtures.ts`, `src/frontend/src/api/index.ts`, `src/frontend/e2e/collection-journeys.e2e.ts`, and `src/frontend/e2e/accessibility-matrix.e2e.ts` (slice D);
  - `scripts/stack/stack.mjs` and its test, and `README.md`, `docs/architecture.md`, and `docs/development/development.md`, each in separate sections. The second merge resolves any conflicts in them.
  - The generated OpenAPI documents and `schema.ts` are never merged by hand. Whichever change merges second regenerates them from the merged tree.
- A file a later slice finds it must edit, and which is not listed here, is added to this list before it is edited.
- **Widened as the slices landed.** Since the [Parallel Changes](../../../../docs/development/parallel-changes.md) convention, the claimed `write-set.json` on `main` is the authoritative list, and this decision follows it. Slice D owns all of `src/frontend/**` for this change's files, including `src/frontend/src/api/problem.ts`, `src/frontend/src/api/problem.test.ts`, and `src/frontend/e2e/support/collection.ts`. Slice E adds `docs/operations/operations.md` to the shared files, for the import's own event row and state lines only (claim widened at `6986a617`).

The work happens on `feat/collection-import`, in the worktree `.claude/worktrees/collection-import`, and merges into `main`, the one trunk, before the change archives there.

## Risks / Trade-offs

- **ManaBox changes its header again.** → Reading by name absorbs added columns. A renamed required column fails loudly as `unsupported_csv_header` naming it, not silently.
- **The condition mapping surprises the owner.** → It is an explicit owner choice, and the preview shows the mapped value on every row.
- **Foreign copies are recorded as their English printing.** → This is unavoidable without a language column. It is warned per row and listed as a non-goal; a later change can add language.
- **Skipped rows are missed.** → Totals and the Save text name the skipped count, and the issues list gives each line and reason.
- **Duplicate imports.** → The view states the additive behavior beside Save. Undo is a manual group edit.
- **A racing catalog replacement may lose a deadlock.** The apply holds many prints in one statement, so a concurrent catalog replacement can deadlock with it, and PostgreSQL may pick the replacement as the victim. The deck apply already carries this exposure. The import side retries once; a failed catalog import is retried by its own job.
- **A large apply holds the owner's lock for the length of a 25,000-copy insert.** → Inserts are batched multi-row statements. Slice C measures apply time for the maximum file and stops for the owner if it exceeds 10 seconds on the validation stack.

## Assumptions

- A1: `catalog_prints.id` equals the Scryfall card `id` for every print. Slice A verifies this against the seed and records it.
- A2: ManaBox writes the English card name in `Name` for non-English copies. If not, those rows fall to `print_name_mismatch` and are skipped visibly. Slice B adds a fixture for both cases.
- A3: The deck resolver's name normalization inside `Features/Catalog/Internal` can be called from the new contract method without changing deck behavior. Slice A confirms this by running the deck resolver's tests unchanged.
- A4: ~~The three active rules-engine changes have not started.~~ Found false at the start of slice A (2026-12-01): 4a is being built in the worktree `switch-bundles-to-compiled-cards-build-9c8a57`, with slices A to C committed. Decision 15 was revised to a file-level split.

## Migration Plan

None. No schema, data, or configuration changes. Rollback is removing the routes and view.

## Later Changes

- Delver Lens CSV with its `Scryfall ID` column, Dragon Shield, and TCGplayer, each as a header recognizer and value map beside ManaBox's.
- A collection language column, then recording `Language` on import.
- Card recognition (the exploration's Roles A and B), which must beat this import on exact-printing accuracy and seconds per card.

## Plan Review Evidence

### Round 1 (2026-12-01, independent general-purpose reviewer, read-only against code and main specs)

**Verdict:** not ready, with four material findings and eight minor ones. All four MODIFIED blocks match their main-spec blocks word for word apart from the intended additions.

**Material findings and what changed:**

- **Mutation runner.** The private mutation runner commits one group, logs 1710, and maps a print foreign-key violation to `Invalid(catalog_print_id)`. → Decision 6 now specifies a `RunAsync<TResult>` refactor with per-kind commit and foreign-key mapping and no 1710 for imports, and the existing suites must pass unchanged. The diagnostics delta scopes the per-mutation sentence to create, update, and delete.
- **`catalog_not_synced`.** It was undefined and clashed with "Catalog readiness MUST NOT gate the collection". → It is now defined as the deck import's general-readiness check, the platform delta carves it out of the gate, and there is a scenario and a test.
- **Wire contract.** It was unspecified and differed from the deck precedent. → A new spec requirement, "Collection Import Browser Transport", covers camelCase, `409` stale before `422` incomplete with the preview extension, `400` validation, and `413` versus a `file_too_large` preview, with scenarios.
- **Overlap with the active changes.** The claim of no overlap was false. → Decision 15 records the overlap, a sequence, and the rule for regenerating generated files.

**Minor findings and what changed:**

- The hold now reuses `LockReferencesAsync`.
- Prints are filtered to `mtg`/`scryfall`.
- The fingerprint includes the canonical name, set code, and collector number.
- C0 control characters are refused, which bounds the JSON size.
- The error order is now zero prints, then several, then a name mismatch.
- `no_importable_rows` is added.
- Tests are added for the bearer `401`, event redaction, and the registry range.
- The route group, step numbering, and platform sentence are corrected.
- The owner choices now have full neutral tables.
- The catalog-deadlock risk is recorded.

### Round 2 (2026-12-01, same reviewer, rereview of the revision)

All twelve round-1 findings are addressed, and there are no new or remaining material findings. The reviewer confirmed that the cited Problem types exist in the generated OpenAPI output, and that `/app-api/**` reads only the session user (`AccountsPolicies.cs`), so the bearer `401` scenario holds.

One minor note: when the owner approves Decision 15's order, add a one-line pointer to this change in `report-engine-coverage` and `add-mechanic-glossary`. Task 1.3 now carries it.

**Closeout:** plan review is closed with no further material feedback.

### Owner Approval (2026-12-01)

The Repository Owner approved the plan with the default for each choice: Decision 5, Option A (condition mapping by scale); Decision 7, Option A (skip and confirm); Decision 15, this change first (superseded the same day; see the revision below). Pointers were added to the status lines of `report-engine-coverage` and `add-mechanic-glossary`.

**Revision, same day.** At the start of slice A it turned out 4a was already being built. The Repository Owner approved running both changes at once under a file-level ownership split, "if splitting by file is the preferred approach then I approve". Decision 15 now records that split, including the shared files where each change adds only its own lines. The pointers in the two proposals now refer to Decision 15. 4a's owner gets the same pointer directly, rather than through an edit to 4a's files.

## Implementation Evidence

### Slice A (2026-12-01)

- **A1 holds.** The ingestion normalizer sets each print's identifier from the Scryfall payload's `id` (`Features/Catalog/Internal/Ingestion/CatalogPrintNormalizer.cs:99`), and `TheFixturePrintIdentifiersAreTheirScryfallIdentifiers` checks every print in the catalog and deck fixtures, and finds that each payload carries an `id` equal to the print's id.
- **A3 holds.** `ResolveForImportAsync` calls the deck normalization (`DeckImportKeys`) and reuses the deck resolver's `HintKey` without editing that file. The deck resolver and reference-lock suites pass unchanged.
- **Tests.** `tests/Grimoire.Server.IntegrationTests/Catalog/Reading/CatalogImportPrintsPostgreSqlTests.cs` passes 33 of 33, and `CatalogImportResolverPostgreSqlTests` passes 67 of 67 unchanged. `pnpm validate` passed: the dotnet, frontend, and stack lanes. The A1 test's final tightening (all prints, not only those whose payload has an `id`) and the round 2 plan-text fixes came after that run. They were checked by the targeted test class and by `openspec validate --strict`, `check:openspec`, `check:docs`, and `check:naming`.
- **Review round 1** (independent code reviewer). Material:
  - Decision 15 left out files both changes must touch, and the ledger's write set disagreed with it.
  - Plan text still said the rules-engine changes had not started and that this change goes first.

  Minor:
  - Decision 9's key type and the order of its matches.
  - The collector-number normalization in Decision 4 and the spec delta.
  - A nested match expression; a duplicate `HintKey`; a needless `?? string.Empty`.
  - Missing tests for game/provider row exclusion, the removed-print hold, and A1.

  All were fixed.
- **Review round 2** (independent code reviewer). Every round 1 item was confirmed fixed except two plan-text gaps, both material:
  - Three spots still read "this change first".
  - `DiagnosticEventRegistryTests.cs` was listed as owned here although `add-mechanic-glossary` also extends it.

  Minor: list the read-only files apart from the owned ones; mark the original approval clause as superseded; make the A1 test cover every print. All were fixed.
- **Review round 3** (independent finding reviewer). It confirmed the round 2 fixes and found no further material findings.

### Slice B (2026-12-01)

- **Code.** `Features/Collection/Internal/Import/`: `Csv/CollectionCsvReader.cs`, `ManaBox/ManaBoxHeader.cs`, `ManaBox/ManaBoxFieldMapping.cs`, `CollectionImportParser.cs` (decoding and the file-level checks before resolution), `CollectionImportResolver.cs`, `CollectionImportPreviewBuilder.cs`, `CollectionImportFingerprint.cs`, and `CollectionImportRecords.cs`. Collection passes raw keys to `ICatalogPrintLookup.ResolveForImportAsync` and never normalizes card names itself. `ArchitectureBoundaryTests` gains `Import` among the Collection areas, recorded as a shared file in Decision 15.
- **Test location.** The unit tests are in `tests/Grimoire.Server.IntegrationTests/Collection/Import/`, not `tests/Grimoire.Server.Tests` as Decision 13 says. Only the integration project can see the feature's internal types, and the deck parser's unit tests already live there. These tests use no database.
- **Choices where the spec was silent**:
  - An entirely empty file reports `empty_import`. The spec delta now reads "no header or no data record".
  - Warnings attach only to importable records, and the spec delta now says so. A skipped record carries only its error.
  - A repeated optional column uses its first occurrence.
  - A stray quote inside an unquoted field, or text after a closing quote, is kept as literal text.
  - DEL and C1 count as refused control characters, as well as C0. The spec says "a control character", which covers them.
  - A `finish_unavailable` row keeps its resolved print.
  - File-level problems found before resolution list no rows. `import_too_large` and `no_importable_rows` keep the rows listed.
- **Assumption A2.** `tests/Fixtures/collection/manabox/foreign-rows.csv` has a German row with the English name, which resolves with `scryfall_id_not_in_catalog` and `language_not_recorded`. It also has the same row under its German name, which is skipped with `print_name_mismatch`. Here these run against a stand-in catalog. Slice C repeats them against the catalog fixture.
- **Tests.** 110 tests in three classes pass:
  - `CollectionCsvReaderTests`, 20 tests: quoting, doubled quotes, quoted line breaks under each record end, the byte-order mark, blank records, an unterminated quote, field counts, and five 2 MiB adversarial inputs, each within a time bound.
  - `CollectionImportParserTests`, 70 tests: every fixture header, a Dragon Shield export, missing and repeated columns, the file-level code order, size and row limits, encoding and control characters, newline normalization and the source-text round trip, and every finish, condition, quantity, language, and flag value.
  - `CollectionImportPreviewBuilderTests`, 20 tests: resolution by Scryfall ID and by key, the A2 rows, the row-error order, `catalog_not_synced`, `no_importable_rows`, `import_too_large` at and over 25,000 copies, import groups, fingerprint stability (including a byte-order-mark round trip), and sensitivity to each canonical field.

  `ArchitectureBoundaryTests` passes 74 of 74. `pnpm validate` passed: the dotnet, frontend, and stack lanes. The review round's minor fixes landed after that run and were checked by the three test classes, `dotnet format --verify-no-changes`, and the fast OpenSpec, docs, and naming checks.
- **Review round 1** (independent code reviewer). No material findings. Minor findings, all fixed:
  - Record the two spec-wording choices above.
  - A comment on the source fields was inaccurate.
  - Too-large source text with a lone surrogate now reports `file_too_large` first.
  - Add byte-order-mark parser and fingerprint round-trip tests.
  - Use `SearchValues` for the control-character scan and stop copying the normalized bytes twice.
  - Record the test location.

  Deferred to slice C:
  - Repeat the A2 rows against the catalog fixture.
  - The apply's check for a blank `sourceText` must not trim, because trimming would drop a leading byte-order mark.
  - A preview of 2 MiB of control characters returns about 12 MiB of JSON, and sending it back answers `413`.

### Slice C (2026-12-01)

- **Runner.** `Mutation/CollectionMutationRunner.cs` holds the shared transaction: owner lock, attempt body, deadlock retry (1713, then 1714 and a conflict), foreign-key and gate mapping through a per-kind `ICollectionMutationAnswers<TResult>`, and the commit handler before one observer notification. `CollectionMutationService` builds it with its own logger, so create, update, and delete keep their events (1710–1716), order, and log category. The 326 existing collection tests passed unchanged after the refactor.
- **Service and writer.** `Import/CollectionImportService.cs`:
  - The preview is one `REPEATABLE READ` transaction made read-only; it logs 1730.
  - The apply runs through the runner in this order: re-parse, rebuild the preview, hold every resolved print with `LockReferencesAsync([], printIds)` (a missing print is stale), compare the fingerprint (stale), check completeness (incomplete), insert, commit, then notify `Create` once and log 1731.
  - A print foreign-key failure is stale. 1732 logs stale and incomplete refusals with a reason token (`preview_fingerprint` or `catalog_reference`).
  - The retry events log the kind token `import`.
  - `Import/CollectionImportWriter.cs` inserts each batch of 1,000 copies with one `INSERT … SELECT … FROM ROWS FROM (pg_catalog.unnest(…), …)`. A schema-qualified multi-argument `unnest` does not exist.
- **Routes.** `Http/CollectionImportEndpoints.cs` maps `POST /app-api/collection/import/preview` and `/apply`:
  - Both routes sit under the authenticated-user policy and request protection, with per-route `RequestSizeLimit` metadata.
  - `Http/CollectionImportBodies.cs` reads bodies by hand: 413 over 2,162,688 or 4,718,592 bytes, exactly one `file` part, and JSON members that are not trimmed.
  - `Http/CollectionImportRepresentations.cs` holds the camelCase shapes.
  - `CollectionEndpoints` widens its gate, owner, and OpenAPI helpers from private to internal so both route files share them.
  - The browser OpenAPI document and `schema.ts` are regenerated, and `grimoire-public.json` is unchanged.
- **Diagnostics.** Events 1730–1732 are in the sub-block 1730–1739. They carry counts, `code:count` lists that pass `SafeToken`, and the elapsed time.
- **Shared files** (Decision 15):
  - `AppOpenApiDocumentTests.cs` gains only lines.
  - In `DiagnosticEventRegistryTests.cs`, a few existing collection-only lines changed: the sub-block count, the method count, the token-name list, and the range condition. A new import redaction test was also added.
  - `stack.mjs` gains the two probes. `stack.test.mjs` widens the documented prefix to `/app-api/collection` and the probe count to 7.
- **A2 against the catalog fixture.** `CollectionImportFixturePostgreSqlTests` previews every fixture file on the real catalog fixture and deck supplement:
  - The English-named German row resolves with `scryfall_id_not_in_catalog` and `language_not_recorded`.
  - The German-named row is skipped with `print_name_mismatch`.
  - Every row error resolves as Decision 4 orders it.
- **Task 4.7 timings.** A 10,000-record, 25,000-copy file took 75–80 ms to preview and 557–565 ms to apply, on the disposable PostgreSQL 16 test database through the service. That is under the 10-second stop, so the owner gate was not triggered. The HTTP stack was not timed. The apply ran 26 collection statements: the owner lock and 25 inserts.
- **Tests.** 46 new integration tests:
  - `CollectionImportPostgreSqlTests`, 14 tests:
    - preview without writes;
    - apply joins an existing group and notifies once;
    - applying twice doubles the copies;
    - stale for a forged fingerprint, a catalog replacement, a rename, a print removed before the hold, and a print foreign-key failure;
    - stale before incomplete;
    - incomplete with its preview;
    - deadlock retry, and a second deadlock is a conflict;
    - the largest import in batches;
    - redaction of 1730–1732.
  - `CollectionImportFixturePostgreSqlTests`, 4 tests.
  - `CollectionImportTransportTests`, 22 tests: anonymous, bearer, missing antiforgery, and principal-changed callers; the gate; both 413 limits; the file-part count; malformed apply members; the media type.
  - `CollectionImportHttpPostgreSqlTests`, 6 tests: `catalog_not_synced` while the list still reads; a complete preview and apply through the routes; `file_too_large` within the body limit; `invalid_encoding`; a 422 with its preview; a forged incomplete apply answers 409.

  The Collection namespace passed 479 of 479 before the review fixes. After them, the import namespace passed 156 of 156 and the registry 24 of 24. `pnpm validate` passed: dotnet, frontend, and stack. The review fixes landed after that run and were checked by the targeted tests, `dotnet format --verify-no-changes`, and `check:naming`.
- **Review round 1** (independent general-purpose reviewer, read-only). No material findings. Recommended items, all fixed:
  - 1732 now carries the skipped-row codes, as the diagnostics requirement asks.
  - A successful apply is now tested through HTTP, with camelCase member checks.
  - The largest-import test asserts the exact collection statement count.
  - A principal-changed test was added.
  - Preview timing uses `TimeProvider`.

  Accepted as is:
  - An owner removed mid-apply answers a conflict with no event. Nothing was written, and there is no import resource to report not-found.
  - `CollectionMutations` keeps its private attempt records, which keeps the body diff small.
  - The already-read-form branch mirrors the deck transport.
  - The hold covers every resolved print, as the spec says.
  - A canonical name over 255 characters would fail the insert. No card name comes close.
- **Review round 2** (the same reviewer rereading the fixes). Each fix is correct and there are no further material findings. The one minor point was a 5-second polling ceiling in the HTTP happy-path test, which could make it flaky on a slow runner; the ceiling is now 30 seconds.

### Slice D (2026-12-01)

- **Adapter.** `src/frontend/src/api/collection.ts`:
  - `previewCollectionImport(file, fileName)` sends one multipart `file` part.
  - `applyCollectionImport({ sourceText, previewFingerprint })` sends JSON.
  - Each function checks the shape of its answer and treats a malformed one as unexpected.

  `schema.ts` was already regenerated in slice C, so task 5.1 had nothing more to regenerate. The shared classifier in `problem.ts` gains `collection-import-stale` and `collection-import-incomplete`. The incomplete kind carries its `preview`, and a body without a readable preview is unexpected, as for the deck import.
- **Route and list.** `/cards/import` is `collection-import` in the lazy collection group, with `requiresSession` and the title "Import Cards". The collection list's "Add cards" region gains an Import tile, and the empty state mentions Import.
- **View.** `CollectionImportView.vue`:
  - **File control:** a labelled file control with `accept=".csv"`, under the note that nothing is saved until Save. Choosing a file previews it at once.
  - **Uploading:** the status region reads "Reading the file…".
  - **File refused:** "File Not Imported" lists every file-level issue with its details, such as the missing columns.
  - **Preview:** "Import Preview Ready" or "Import Needs Attention" shows:
    - the five totals;
    - the skip notice "Save will skip N rows.";
    - every issue, each with its line or "File", a label for its code, and the message;
    - the rows, 100 per page, with Previous Rows and Next Rows buttons that announce the range shown.
  - **Save:** sends only the held preview's source text and fingerprint.
    - A stale answer discards the preview and focuses a notice asking for the file again.
    - An incomplete answer shows the rebuilt preview.
    - A conflict keeps the preview and shows the retry message.
    - An unavailable collection replaces the view, and focus moves to the page heading.
    - Success announces "Imported N copies into G groups and skipped R rows." and goes to `/cards`.
  - **Held preview:**
    - It registers with the unsaved-work registry until a save commits.
    - Choosing another file discards it.
    - The file control is emptied after each choice, so choosing the same, perhaps edited, file again previews it again.
    - An answer for a file that was since replaced, or that arrives after the view has gone, is dropped.
  - A wide rows table scrolls inside its own labelled region instead of widening the page. The issues list scrolls in a focusable labelled region.
- **Tests.**
  - **Vitest:**
    - 3 adapter tests in `api/collection.test.ts`: the multipart part, malformed and problem answers, and apply with its stale and incomplete answers.
    - 1 classifier test in `api/problem.test.ts`.
    - 15 view tests in `app/collectionImport.test.ts`:
      - preview, save, and return to the list;
      - the Import action on the list;
      - the refused header;
      - an incomplete preview;
      - discarding the preview;
      - paging;
      - stale, incomplete, conflict, and unavailable answers to Save;
      - an oversized file;
      - an unavailable collection on preview;
      - the same file chosen twice;
      - the upload race;
      - a network failure.
    - `app/collection.test.ts` adds the Import link to its expected add links.
  - **Playwright:**
    - A fresh-user journey in `collection-journeys.e2e.ts`: from the list's Import action, upload a ManaBox export of STA #105 and UMA #225 from the catalog read fixture plus one unmatched row. Preview it, check that the list in another tab is still empty, save, and see the two groups with their copies.
    - Two accessibility matrix rows for the fixture owner, who only previews and so writes nothing: the preview state and the file-refused state.
- **Task 5.4 bundle budget.** The collection group is 28,524 of 61,440 bytes gzip, and the `CollectionImportView` chunk is 3,405 of those bytes. The initial bundle is 61,683 of 256,000 bytes; it gains only the route record. No dependency was added.
- **Browser run.**
  - The first targeted Playwright run failed all four mobile-390 runs. The rows table widened the document to 662 px, which failed the matrix overflow check and pushed the journey's Save button out of reach.
  - After the page and result sections were given `min-width: 0`, the same run passed 795 tests on both projects.
- **Review round 1** (independent general-purpose reviewer, read-only). It found two material findings, both fixed:
  1. Choosing the same file again fired no `change` event, so an edited file could be saved from its old preview. The control is now emptied after each choice, and the result names the file.
  2. The unavailable state dropped focus to the body. `useFocusRecovery` now moves focus to the page heading, and the status region names the state.

  Minor items, all fixed:
  - The issues list scrolls in a focusable labelled region.
  - A `saved` flag keeps Save focused until the list loads.
  - An upload answer after unmount is dropped.
  - The refused copy now fits a no-row incomplete apply.
  - The h1 wraps.
  - Tests were added for the race, the network failure, unavailable on save, and the same file.
- **Review round 2** (the same reviewer). Every fix checks out, and there are no further material findings. The one nit was that Discard Preview and the file control stayed active between a committed save and the route change. Both are now locked while a save is in flight or has committed.
- **Validation.** `pnpm validate` passed on the round 1 fixes:
  - .NET: 4,457 integration, 437 unit, and 1,287 rules tests.
  - Frontend: 1,280 Vitest tests and the full Playwright suite.
  - Stack: the stack checks.

  The round 2 lock landed while that run was going. It was checked by the 15 view tests and lint.

### Slice E (2026-12-01)

- **Task 6.1 documentation.**
  - `README.md`: the Collection status row names the browser-only import at `/cards/import`, and Known Gaps lists its limits. Those are ManaBox CSV only, 2 MiB, 10,000 rows, 25,000 copies, add-only, no language or flags recorded, and no `/api/v1` or text-list import.
  - `docs/architecture.md`: the Collection layout names the mutation runner and `Internal/Import`, and the Catalog contracts line names the set-based print resolution. The collection routes table gains the two import routes. An **Import** bullet gives the pipeline and auth boundary (session policy, antiforgery, expected user, collection gate, body limits, then the service), and the browser app list gains `/cards/import`. "Collection Mutations And Concurrency" now covers the import's apply.
  - `docs/development/development.md`: a "Collection Import Tests" section lists the targeted commands, describes the fixtures, and gives steps to try an import by hand on the validation stack.
  - `docs/operations/operations.md`: covers events 1730 to 1732, the import routes in Collection States, and held import previews across catalog replacement. The write-set claim on `main` was widened at `6986a617` to share this file.
- **Task 1.1 evidence, recorded late.** `pnpm exec openspec validate add-collection-import --strict` passes, and `openspec show add-collection-import --json --deltas-only` lists 7 deltas.
- **Task 6.2 validation.**
  - `pnpm validate` passed (exit 0, 11m41s) on the round 1 documentation tree:
    - .NET: 6,186 tests across the integration, unit, and rules projects.
    - Frontend: Vitest and the full Playwright suite (795 tests).
    - Stack: a clean volume, start, verify, restart gates, and stop.
  - The round 1 fixes came after that run and touched only docs, specs, one view sentence, and two tests. They were checked by `CollectionImportTransportTests` (25 passed), the import Vitest file (15 passed), ESLint, `dotnet format --verify-no-changes`, `check:docs`, `check:openspec`, `check:naming`, `openspec validate --strict`, and `check:write-set`.
- **Task 6.3 review, round 1** (independent general-purpose reviewer, read-only, whole change). It found three material findings, all fixed:
  1. The architecture concurrency steps described only card mutations. A paragraph now gives the apply's order: rebuild, hold every print `FOR KEY SHARE` through the Catalog import resolver's reference lock, compare. It also gives the failure mapping.
  2. The Catalog contracts line credited the print lookup with the print hold. The hold belongs to the deck import resolver's reference lock.
  3. The `modern-dotnet-platform` delta gave the hold to the print lookup contract. It now names the import resolver's reference lock.

  Minor findings, all fixed:
  - Operations routes and event placement, and the file codes limited to 1730 and 1732.
  - The `collection-management` apply order, now rebuild before hold.
  - The `delivery-and-operability` file-code wording.
  - A transport theory showing that `/api/v1` import paths answer `404` with a bearer token and never reach the service.
  - The re-import warning promised by Decision 8, now in the view and asserted.
  - Decision 15, the proposal Impact list, and task 6.1, widened to the claimed write set (`api/problem.ts`, `api/problem.test.ts`, `e2e/support/collection.ts`, `docs/operations/operations.md`).
  - The development guide's Vitest row.
  - This task 1.1 record.

  Accepted without change: event 1714 stays conflict-only, and owner removal logs no import event, as the collection runner does for card mutations.
- **Task 6.3 review, round 2** (the same reviewer). Every finding is closed, and there are no further material findings. Its one nit, the retry text naming only the form or delete dialog, is fixed.
