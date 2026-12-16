## Context

The Repository Owner decided on 12/8/2026 that the web app and the planned iPhone app share one lossless Grimoire backup format, that the phone exports and imports it, and that the web gains a matching export and an import that can update copies, not only add them, in this same program (iPhone app decision 4). The copy fields are the web's (decision 8). This change defines the format and builds the web half; changes 3 and 4 build the phone half against the same fixtures.

What the code does today (`main` at `6584973d`):

| Area | Today |
| --- | --- |
| Copies | `public.cards`, one row per physical copy: `id` (uuid), `user_id`, `game`, `name`, `set_code`, `collector_number`, `catalog_print_id` (nullable, `ON DELETE SET NULL`), `finish`, `condition`, `notes`, `quantity` (always 1), `inserted_at`, `updated_at` (`timestamp(0)`, UTC, whole seconds) (`Features/Collection/Internal/Persistence/CollectionShapeDdl.cs`). Reads count rows, never `quantity` (`CollectionSql.cs`). An update rewrites every kept copy with `updated_at = @now` (`CollectionSql.UpdateCopiesSql`). |
| Text bounds | Name, set code, collector number, and notes at most 255 code points (`CollectionChangesetProductRule.CodePoints`); print ids hyphenated UUIDs. |
| Import | ManaBox CSV only, browser only, add-only: `POST /app-api/collection/import/preview` (multipart) and `/apply` (JSON `sourceText` and `previewFingerprint`), 2 MiB, 10,000 rows, 25,000 copies (`Internal/Import/**`, `Internal/Http/CollectionImportEndpoints.cs`). The apply rebuilds the preview inside one collection mutation under the owner's advisory lock, holds every print `FOR KEY SHARE` through `ICatalogImportResolver.LockReferencesAsync`, and answers stale, then incomplete, before it writes. |
| Catalog reads | `ICatalogPrintLookup.ResolveForImportAsync(printIds, keys, transaction)` resolves any number of print ids in a bounded number of set-based queries and answers `CatalogNotSynced` while the catalog is not generally ready. No Catalog contract change is needed. |
| Export | None, for the collection or decks. |
| Diagnostics | The collection block is `1700`–`1799`; `1730`–`1739` is the CSV import; `collection-lookup-quick-add` holds `1740`–`1749`. |
| Fixtures | `tests/Fixtures/**`, found by `PostgreSqlFixture.FixturePath`, with expected outcomes hard-coded in C# (`CollectionImportFixturePostgreSqlTests.cs`), so no other platform can read them. |

`collection-lookup-quick-add` owned `src/backend/Grimoire.Server/Features/Collection/**`, the collection tests, the collection frontend feature, and `DiagnosticEvents.Collection.cs` while it was building. It added the invariant that every statement changing a copy sets `updated_at` later than `inserted_at` (its "Exact Add Undo" requirement, guarded by a test over every `UPDATE public.cards`), and it modified "Collection Experience". This change touches the same files and two of the same requirements, so it builds after that change archives (Decision 12). That change archived 12/9/2026 and synced into the main specs, task 1.4 refreshed this change against the synced specs and code, and this change was claimed 12/16/2026.

## Owner Decisions (12/8/2026, Recorded In The iPhone App Brief)

1. One lossless Grimoire backup format for phone and web; the web gains an export and an import that can update copies, in this program.
2. Copy fields are the web's: game, name, set code, collector number, print id, finish, condition, notes, and the two timestamps; quantity is always 1; no language, binders, or tags yet.
3. Import modes are `merge` (create and update by copy id, last writer wins on `updated_at`, never delete) and `replace` (the target equals the file, after a preview).

## Goals / Non-Goals

**Goals:**

- A format a reader can implement from the spec alone, with every member, type, limit, and outcome fixed.
- Fixtures both platforms run, whose expected outcomes live in data, not code.
- A web export that streams and a web import whose preview is exactly what apply writes.
- Round trips are lossless. Export, then replace into the same owner after their collection changed, or into an owner on another database, with the same catalog: a second export is byte-identical apart from `exported_at`. Into another account on the same database, ids the first account holds are written under derived ids (Decision 6), and since writers sort by `id`, that export equals the first after replacing each id with its derived id and sorting the copies again by the new ids, apart from `exported_at`.

**Non-Goals:**

- The phone's export and import (change 4), and any phone code.
- Sync, a change cursor, or a bearer import route; a native OAuth client.
- Deck export, binders, language, tags, or value history in the format.
- Product analytics events for backup (the closed product event vocabulary does not change).
- Changing the ManaBox CSV import, its routes, or its fixtures.
- Encryption or compression of the file.

## Global Constraints

Every route, member, code, limit, and string the implementation needs is here. An implementer who finds the code differs from Context, or needs a value these tables do not give, stops and reports it.

### Format Version 1

A backup file is one UTF-8 JSON text (RFC 8259). A leading byte-order mark is ignored. Its top-level value is an object:

| Member | Type | Required | Rule |
| --- | --- | --- | --- |
| `format` | string | yes | exactly `grimoire-collection-backup` |
| `version` | integer | yes | `1`; Integer below |
| `exported_at` | string | yes | the export instant, `YYYY-MM-DDTHH:MM:SSZ` (Timestamp below); informational only |
| `source` | string | yes | the writer: `web` or `ios` from Grimoire's writers; a reader accepts any 1 to 32 characters of `a`–`z`, `0`–`9`, and `-` |
| `copies` | array of Copy | yes | 0 to 100,000 elements |

Each Copy is an object:

| Member | Type | Required | Rule |
| --- | --- | --- | --- |
| `id` | string | yes | the copy id: a hyphenated UUID (exactly 36 characters, not trimmed, either case, read as lowercase), not the nil UUID; unique in the file |
| `game` | string | yes | `mtg`, `pokemon`, `lorcana`, `yugioh`, or `other` |
| `name` | string | yes | Trimmed; then 1 to 255 code points |
| `set_code` | string or null | no (absent means null) | Trimmed, blank means null, then Upper-cased; at most 255 code points after that |
| `collector_number` | string or null | no | Trimmed; blank means null; at most 255 code points after trimming |
| `catalog_print_id` | string or null | no | Trimmed; blank means null; else a hyphenated UUID, read as lowercase; non-null only when `game` is `mtg` |
| `finish` | string | yes | `nonfoil`, `foil`, `etched`, or `unknown` (the stored-only value, which the create rules no longer accept) |
| `condition` | string | yes | `mint`, `near_mint`, `light_played`, `moderately_played`, `heavily_played`, or `damaged` |
| `notes` | string or null | no | Trimmed; blank means null; at most 255 code points after trimming; inner line breaks kept |
| `inserted_at` | string | yes | Timestamp |
| `updated_at` | string | yes | Timestamp, not earlier than `inserted_at` |

- **Timestamp:** exactly `YYYY-MM-DDTHH:MM:SSZ` with ASCII digits: year `0001`–`9999`, month `01`–`12`, a day that exists in that month of the proleptic Gregorian calendar (so `2025-02-29` fails and `2024-02-29` passes), hour `00`–`23`, minute and second `00`–`59` (no leap second `60`); no fraction, no offset other than `Z`.
- **Integer:** the `version` member is an integer only when its JSON number token matches `-?[0-9]+` exactly; the reader compares that text and never parses it into a float. So `2.0`, `1e1`, and `1.0` are not integers and fail with `unsupported_version`, never `newer_version`, and `99999999999999999999` is `newer_version`.
- **Trimmed:** leading and trailing code points removed while they are in the Unicode `White_Space` set, exactly these 25: U+0009–U+000D, U+0020, U+0085, U+00A0, U+1680, U+2000–U+200A, U+2028, U+2029, U+202F, U+205F, and U+3000. Nothing else is trimmed: U+001C–U+001F, U+180E, U+200B, and U+FEFF stay. This is the web's trim set (`CollectionNormalizationProductRule.Trim`, in `Internal/Rules/CollectionCastingProductRule.cs`).
- **Upper-cased:** the full Unicode 17.0 uppercase mapping of each code point, with the unconditional multi-character SpecialCasing mappings and no language-specific or context-dependent ones: `ß` becomes `SS`, `ﬁ` becomes `FI`, `ŉ` becomes `ʼN`, `ı` becomes `I`, and `İ` stays `İ`. This is the web's `TextCaseMapping.Upcase`. A Swift reader must apply these tables itself rather than rely on the device's own Unicode version; the fixtures pin each named case.
- **Lengths** are counted in Unicode code points after normalization (trimming, then upper-casing), so a set code of 128 `ß` (256 code points once upper-cased) fails.
- **Text:** a string that holds U+0000 or an unpaired surrogate escape fails as its member's row error.
- **Duplicate member names** in any object make the file `malformed_json`. Names are compared after unescaping, code point by code point, so `"name"` and `"n\u0061me"` are duplicates and `"name"` and `"Name"` are not.
- **Nesting:** more than 64 nested arrays and objects, counting the top-level object as depth 1, make the file `malformed_json`, wherever the deep value is (an unknown member included).
- **Tokens** (`format`, `game`, `finish`, `condition`, and `source`'s characters) are compared exactly: case-sensitive, never trimmed. `"MTG"`, `" mtg"`, and `"Foil"` are not tokens.
- **Id order:** wherever this design sorts or orders by `id` (the writers' `copies`, the collection digest, the fingerprint's rows), it means ordinal order of the 36-character lowercase hyphenated text. PostgreSQL's `uuid` order equals it. Code sorts the lowercase strings with ordinal comparison, never by `Guid.ToByteArray()` bytes, whose first three fields are little-endian and so order differently.
- **Unknown members** at the top level or in a Copy are ignored, never an error.
- **No `quantity` member.** Each Copy is one physical copy.
- **Writers** (both platforms) write every member of every Copy, nulls explicit, in the order of the tables, top-level members first, and `copies` sorted by `id` ascending in lowercase text order. The web writer's exact bytes are: `{"format":"grimoire-collection-backup","version":1,"exported_at":"…","source":"web","copies":[` then a line feed, then each Copy as compact JSON with no spaces, separated by `,` and a line feed, then a line feed and `]}` and a final line feed. An empty collection writes `"copies":[` line feed `]}` line feed. Strings are escaped exactly as `Utf8JsonWriter` escapes them with `JavaScriptEncoder.UnsafeRelaxedJsonEscaping`, so most non-ASCII text is written as UTF-8; the golden `states/` files pin the bytes (task 2.4). Readers accept any valid JSON whitespace and order.

### Versioning

- `version` names the whole contract. A reader built for version N refuses a file whose `version` is an Integer above N with `newer_version`, and any other unsupported value (a string, a non-Integer number such as `2.0` or `1e1`, zero, a negative) with `unsupported_version`.
- Within version 1 a writer MAY add a member only when a version 1 reader that ignores it still restores the same copies (informational data). A new copy field that restore depends on, a new `game`, `finish`, or `condition` token, or a changed meaning MUST bump `version`. So a version 1 reader treats an unknown token as the row error, never as something to ignore.

### File Identity

| Item | Value |
| --- | --- |
| File name the writers use | `grimoire-YYYY-MM-DD.grimoirebackup`, the date of `exported_at` in UTC |
| Extension | `grimoirebackup` (one extension, Decision 3); importers also accept `.json` |
| Media type | `application/vnd.grimoire.collection-backup+json` |
| Exported type identifier (iPhone app, change 4 declares it) | `app.grimoire.collection-backup`, conforming to `public.json`, with the extension and media type above as its tags |

### Limits

| Limit | Value | Outcome |
| --- | --- | --- |
| File size | 67,108,864 bytes (64 MiB) | `file_too_large` |
| Copies | 100,000 | `too_many_copies` |
| Text members | 255 code points | the member's row error |
| Preview request body | 67,174,400 bytes (64 MiB + 64 KiB) | `413` `payload-too-large` |
| Apply request body | 67,174,400 bytes | `413` `payload-too-large` |
| Issues listed in a preview | the first 1,000, by row index then issue order; `issueCounts` has them all | `issuesTruncated` true |
| Change groups listed in a preview | the first 2,000, in Change Group order | `changesTruncated` true |

### File-Level Issues

Checked in this order; the first one found is the only file-level error reported, and no row is evaluated after any of the first nine.

| Order | Code | When | Message |
| --- | --- | --- | --- |
| 1 | `file_too_large` | more than 67,108,864 bytes | The file is larger than 64 MiB. |
| 2 | `invalid_encoding` | not valid UTF-8 | The file is not UTF-8 text. |
| 3 | `malformed_json` | not one JSON value, trailing content, or a duplicate member name | The file is not valid JSON. |
| 4 | `unsupported_format` | top level not an object, or `format` absent or not `grimoire-collection-backup` | The file is not a Grimoire backup. |
| 5 | `newer_version` | `version` an integer above 1 | This backup was made by a newer version of Grimoire. Update Grimoire, then try again. |
| 6 | `unsupported_version` | `version` absent or any other non-1 value | This backup's version is not supported. |
| 7 | `invalid_document` | `exported_at`, `source`, or `copies` absent or invalid | The backup is damaged: its header is incomplete. |
| 8 | `too_many_copies` | more than 100,000 copies | The backup has more than 100,000 copies. |
| 9 | `duplicate_copy_id` | two copies with valid ids that are equal ignoring case (the reader checks this), or (web) one copy's id equals an id in another copy's derived chain for the importing owner, so both could resolve to one stored copy (the planner checks this half, before check 10) (details: the first such id) | The backup is damaged: two copies share one id. |
| 10 | `catalog_not_synced` | the catalog is not generally ready (the CSV import's observation) | The card catalog is not ready yet. Try again after the catalog import finishes. |
| 11 | `no_importable_copies` | merge mode, and the file has no copies or every copy has a row error | Nothing in this backup can be imported. |
| 12 | `row_errors_block_replace` | replace mode, and any copy has a row error | Replace needs every copy in the backup to be valid. Fix or remove the copies with errors, or use Merge. |

### Row Errors

A row is one element of `copies`, identified by its zero-based `index` and, when readable, its `copyId`. Checked in this order; the first is the only error reported, and the row is `skipped`.

| Order | Code | When | Message |
| --- | --- | --- | --- |
| 1 | `invalid_copy` | the element is not an object | This copy is not a JSON object. |
| 2 | `invalid_id` | `id` absent, not a string, not a hyphenated UUID, or the nil UUID | This copy's id is missing or is not a valid id. |
| 3 | `invalid_game` | `game` absent or not one of the five tokens | This copy's game is missing or not supported. |
| 4 | `invalid_name` | `name` absent, not a string, blank after trimming, over 255 code points, or holding U+0000 or an unpaired surrogate | This copy's name is missing, longer than 255 characters, or holds a character that isn't allowed. |
| 5 | `invalid_set_code` | `set_code` not a string or null, or over the text rule | This copy's set code is longer than 255 characters or isn't text. |
| 6 | `invalid_collector_number` | as for set code | This copy's collector number is longer than 255 characters or isn't text. |
| 7 | `invalid_print_id` | `catalog_print_id` neither null, blank, nor a hyphenated UUID | This copy's catalog print id is not a valid id. |
| 8 | `print_game_mismatch` | a non-null `catalog_print_id` with `game` other than `mtg` | Only Magic copies can name a catalog print. |
| 9 | `invalid_finish` | `finish` absent or not one of the four tokens | This copy's finish is missing or not supported. |
| 10 | `invalid_condition` | `condition` absent or not one of the six tokens | This copy's condition is missing or not supported. |
| 11 | `invalid_notes` | `notes` not a string or null, or over the text rule | This copy's notes are longer than 255 characters or aren't text. |
| 12 | `invalid_timestamp` | either timestamp absent or not a Timestamp, or `updated_at` earlier than `inserted_at` | This copy's dates are missing, not valid, or out of order. |

### Row Warnings

A warning never skips a row; a row may carry several, in this order. Every issue's `message` is exactly the table's text, with no placeholders; `details` carries the variable parts.

| Code | When | Effect | Message |
| --- | --- | --- | --- |
| `print_not_in_catalog` | `catalog_print_id` names no MTG Scryfall print in the catalog | stored with no print, the file's name, set code, and collector number kept | This print isn't in the card catalog. The copy is restored without a print and has no price. |
| `identity_from_catalog` | the print resolves and its canonical name, set code, or collector number differs from the file's (details: `fields`, the differing member names in the order `name`, `set_code`, `collector_number`, joined by `,` with no spaces) | stored with the print's canonical values | The card details differ from the catalog. The catalog's details are used. |
| `finish_not_offered` | the print resolves, advertises at least one finish, and not this one (a concrete finish); never for `unknown` | stored as written | The catalog doesn't list this finish for this print. The copy keeps it. |
| `future_timestamp` | `updated_at` more than 24 hours after the server's clock at preview | stored as written | This copy was changed more than a day in the future. Check the clock of the device that made the backup. |
| `same_time_differs` | merge mode, an existing copy with the same `updated_at` whose fields differ | the existing copy kept | This copy changed at the same time here and in the backup. The copy here is kept. |
| `print_link_removed` | an `update` would write no print over a stored copy that has one (details: the stored print id) | written as the row says; the warning makes the lost link visible before Save | Saving removes this copy's link to its catalog print. |

### Row Actions

| Action | Merge | Replace |
| --- | --- | --- |
| `create` | the owner has no copy with the row's id or any id of its derived chain (Decision 6 for the id written) | same |
| `update` | the owner's copy has a strictly earlier `updated_at` | the owner's copy differs in any member, timestamps included |
| `unchanged` | equal `updated_at` (warning `same_time_differs` when other members differ) | every member equal |
| `kept_newer` | the owner's copy has a later `updated_at` | never |
| `skipped` | a row error | never complete (`row_errors_block_replace`) |

Deletions, replace only: every copy of the owner whose id is not a row's target id. Members compare after normalization and print canonicalization, so the values compared are the values that would be written.

### Preview Fingerprint And Collection Digest

- **Source hash:** lowercase SHA-256 hex of the uploaded file bytes exactly as received (no normalization; the apply re-uploads the same bytes).
- **Collection digest:** lowercase SHA-256 hex of the UTF-8 compact JSON array `["grimoire-collection-digest-v1", [[id, game, name, set_code, collector_number, catalog_print_id, finish, condition, notes, inserted_at, updated_at], …]]` over every copy of the owner ordered by `id` (lowercase text order), timestamps as Timestamp strings, nulls as JSON null.
- **Fingerprint:** lowercase SHA-256 hex of the UTF-8 compact JSON array `["grimoire-collection-backup-preview-v1", mode, sourceHash, collectionDigest, complete, rows, issues]`, where `rows` is, per row in index order, `[index, copyId or null, action, targetCopyId or null, printId or null, name, setCode, collectorNumber, finish, condition]` with the values that would be written (null for a skipped row's unread members), and `issues` is every issue (not only the first 1,000) as `[severity, code, index or null]` in Issue order.

### Copy Id Across Owners

When the row's `id` names no copy of the owner, the id written is the row's id if no copy of any owner holds it, else an id of the derived chain below. The derived id is the UUID version 5 (RFC 9562) with namespace `7960c602-fd6f-4abf-b58b-19c373d9f467` and name the UTF-8 text `<owner id>/<row id>`, both lowercase hyphenated. Test vector: owner `00000000-0000-4000-8000-0000000000a1`, row id `11111111-1111-4111-8111-111111111111` gives `50e1f4f7-8b08-5442-86a5-dcf9b8917fcc`. The **derived chain** of a row is the derived id followed by `derived(owner, row, n)` for n = 1 to 8: the same UUID version 5 with name `<owner id>/<row id>/<n>`, `n` in decimal. Lookup order for a row: the owner's copy with the row id, then the owner's copy with each chain id in order, then `create`. Every read and update keeps the owner predicate; whether another owner holds an id is learned only from the insert's conflict. A created row is inserted under the row id, else the first chain id no copy holds; only when all nine chain ids are held (another account planted them) is it inserted under a new random version 4 id (Decision 6). No preview, apply answer, or Problem says which id was written or that a conflict happened; the written id does show in the importer's next export.

### Routes

| Route | Auth And Pipeline | Success | Failures |
| --- | --- | --- | --- |
| `GET /api/v1/collection/backup` | bearer, `ApiScope:cards:read`; literal route ahead of the `/api/v1` fallback | `200`, the file streamed | `401`, `403` bearer envelopes; `503` `{"errors":{"detail":"The collection is unavailable. Run the migrate step."}}` |
| `GET /app-api/collection/backup` | session, `AuthenticatedUser`; a safe method, so no request protection | `200`, the same bytes | Problem Details `401` `unauthenticated` (`503` `identity-unavailable` while the identity gate is closed), `503` `collection-unavailable` |
| `POST /app-api/collection/backup/preview` | session, request protection, collection gate, body limit | `200` Preview (complete or not) | `401`, `409` `principal-changed`, `400` `antiforgery`, `400` `validation`, `413`, `503` |
| `POST /app-api/collection/backup/apply` | session, request protection, collection gate, body limit | `200` Applied | as preview, plus `409` `urn:grimoire:problem:collection-backup-stale`, `409` `collection-conflict`, `422` `urn:grimoire:problem:collection-backup-incomplete` with `preview` |

- **Export headers:** `Content-Type: application/vnd.grimoire.collection-backup+json`, `Content-Disposition: attachment; filename="grimoire-YYYY-MM-DD.grimoirebackup"`, `Cache-Control: no-store`. No `ETag`.
- **Order of checks:** scope or session, then request protection (POST), then the collection gate, then the body limit, then the request members, then the service.
- **Request members** (multipart, both POST routes): exactly one `file` part; `mode`, exactly one of `merge` or `replace`; on apply, `previewFingerprint`, 64 lowercase hex characters. Validation keys are `file`, `mode`, and `previewFingerprint`, with the CSV import's messages for `file` and "is invalid" for the other two. A file over 64 MiB but within the body limit answers a preview with `file_too_large`, as the CSV import does.
- **Wire case:** camelCase members, snake_case tokens, as the CSV import routes.

### Preview Body

```json
{
  "mode": "merge",
  "complete": true,
  "fingerprint": "<64 hex>",
  "sourceHash": "<64 hex>",
  "document": { "version": 1, "exportedAt": "2026-12-08T12:00:00Z", "source": "ios", "copies": 3 },
  "totals": { "copiesRead": 3, "copiesToCreate": 1, "copiesToUpdate": 1, "copiesUnchanged": 1, "copiesKeptNewer": 0, "copiesSkipped": 0, "copiesToDelete": 0 },
  "issueCounts": [ { "severity": "warning", "code": "print_not_in_catalog", "count": 1 } ],
  "issues": [ { "severity": "warning", "code": "print_not_in_catalog", "index": 2, "copyId": "…", "message": "…", "details": {} } ],
  "issuesTruncated": false,
  "changes": [ { "action": "create", "game": "mtg", "name": "Lightning Bolt", "setCode": "STA", "collectorNumber": "105", "catalogPrintId": "…", "finish": "foil", "condition": "near_mint", "notes": null, "copies": 1 } ],
  "changesTruncated": false
}
```

- `document` is null when a file-level issue of order 1 to 4 stopped the read; `copies` is the array length when readable.
- `issueCounts` is ordered by severity (`error` first), then code.
- **Change groups** are the `create`, `update`, and `delete` copies grouped by action and the eight grouping fields, with the values written (for `delete`, the stored values); ordered by action (`create`, `update`, `delete`), then the collection's default order key.
- **Applied body:** `{"copiesCreated": 1, "copiesUpdated": 1, "copiesDeleted": 0, "copiesUnchanged": 1, "copiesKeptNewer": 0, "copiesSkipped": 0}`.
- **Observers:** an apply that created, updated, or deleted at least one copy notifies the collection mutation observers once with the `Update` kind. An apply with nothing to write ends as done without committing (as the undo route does), notifies no observer, still logs `1753`, and answers the Applied body with zero created, updated, and deleted counts.

### Field Mapping, Export

| Member | From `public.cards` |
| --- | --- |
| `id` | `id`, lowercase hyphenated |
| `game`, `name`, `finish`, `condition` | as stored |
| `set_code`, `collector_number`, `notes` | as stored, null kept |
| `catalog_print_id` | lowercase hyphenated, or null |
| `inserted_at`, `updated_at` | as stored (UTC, whole seconds), formatted as Timestamp |
| not exported | `user_id` (the importer is the owner) and `quantity` (each row is one copy) |

`exported_at` is the read transaction's start, truncated to whole seconds. Every copy of the owner is exported, every game included, with no cap.

### Field Mapping, Import

| Stored column | Written value |
| --- | --- |
| `id` | the target id (the row id, the owner's existing id, or the derived id) |
| `user_id` | the session user |
| `game` | the row's |
| `name`, `set_code`, `collector_number` | the print's canonical values when the print resolves, else the row's normalized values |
| `catalog_print_id` | the resolved print, else null |
| `finish`, `condition` | the row's |
| `notes` | the row's normalized value |
| `quantity` | 1 |
| `inserted_at`, `updated_at` | the row's, exactly |

### Diagnostics

| Id | Name | Level | Fields |
| --- | --- | --- | --- |
| `1750` | `CollectionBackupExported` | Information | transport, copies, elapsed ms |
| `1751` | `CollectionBackupExportAborted` | Warning | transport, reason (`database`, `write_timeout`, or `client_disconnected`), copies written, elapsed ms (a failure after the headers were sent) |
| `1752` | `CollectionBackupPreviewed` | Information | mode, complete, copies read, the seven totals, row issue codes with counts, file-level code, elapsed ms |
| `1753` | `CollectionBackupApplied` | Information | mode, the six applied counts, elapsed ms |
| `1754` | `CollectionBackupRefused` | Information | mode, outcome (`stale` or `incomplete`), reason (`preview_fingerprint` or `catalog_reference`) |

`1755`–`1759` are reserved. Retries and exhausted retries reuse `1713` and `1714` with the kind token `backup`. No event carries a name, set code, collector number, note, card, copy, print, or owner id, or file content.

### Frontend

- **Route:** `/cards/backup`, name `collection-backup`, lazy in the collection feature, meta `{ title: 'Backup And Restore', navSection: 'collection', requiresSession: true }`.
- **Collection list:** the "Add cards" region gains a last link, "Backup And Restore", to `/cards/backup`, after the Import link, so the region's link addresses are, in order: `/catalog/mtg/cards?acquisition_context=single_card`, `/catalog/mtg/cards?acquisition_context=pack`, `/cards/new?game=other&acquisition_context=manual`, `/cards/quick-add`, `/cards/import`, `/cards/backup`.
- **Collection section routes:** with `collection-backup`, the routes whose meta names `navSection: 'collection'` are, sorted: `collection-backup`, `collection-card`, `collection-edit`, `collection-import`, `collection-new`, `collection-quick-add` (the list route `collection` carries no `navSection`).
- **Adapter** (`src/frontend/src/api/collection.ts`, exported through `src/frontend/src/api/index.ts`): `collectionBackupDownloadPath` (the typed path string `/app-api/collection/backup`, taken from the generated schema's path keys; the page renders it as the `href` of a plain `<a download>` link, so the browser's own GET with the session cookie downloads the file and no generated-client call or page memory is involved), `previewCollectionBackup(file, mode)` and `applyCollectionBackup(file, mode, previewFingerprint)` (generated-client calls to `/app-api/collection/backup/preview` and `/apply`).
- **Problem kinds** (`src/frontend/src/api/problem.ts`): `collection-backup-stale` and `collection-backup-incomplete` (with `preview`).

| Place | String |
| --- | --- |
| Page heading | Backup And Restore |
| Export heading | Download A Backup |
| Export text | Saves every copy in your collection to one file. You can restore it here or in the Grimoire iPhone app. |
| Export action | Download Backup |
| Restore heading | Restore From A Backup |
| Restore text | Nothing changes until you select Save. |
| File label | Grimoire backup file |
| Mode legend | How to restore |
| Merge option | Merge: add new copies and update changed ones. Nothing is removed, so copies you deleted since the backup come back. |
| Replace option | Replace: make your collection match the backup exactly. Copies not in the backup are deleted. |
| Preview heading | Preview |
| Totals | `{n} copies in the backup`, `{n} to add`, `{n} to update`, `{n} unchanged`, `{n} newer here, kept`, `{n} skipped`, `{n} to delete` (counts of zero hidden, except the first) |
| Merge save | Merge Into Collection |
| Replace save | Replace Collection |
| Replace dialog title | Replace your collection? |
| Replace dialog text | This deletes {n} copies that are not in the backup. It can't be undone. |
| Replace dialog confirm | Delete {n} Copies And Replace |
| Stale | Your collection or the catalog changed since the preview. Choose the file again to see a fresh preview. |
| Saved (merge) | Backup merged: {created} added, {updated} updated. |
| Saved (replace) | Collection replaced: {created} added, {updated} updated, {deleted} deleted. |
| Refused heading | This File Can't Be Restored |
| Truncated issues | Showing the first 1,000 of {n} issues. |
| Truncated changes | Showing the first 2,000 changes. |
| Changes heading | Changes |
| Changes page | `Showing changes {first} to {last} of {n}.` (`{n}` is the listed groups) |
| Changes pager | Previous Changes, Next Changes (buttons; shown only when there is more than one page of 100) |
| Issues heading | Issues |

The file control accepts `.grimoirebackup,.json,application/json,application/vnd.grimoire.collection-backup+json`. Changing the mode while a preview is held re-previews the same file at once. The replace dialog appears only when `copiesToDelete` is above zero.

## Decisions

### 1. JSON, One Document, Snake Case Members

The file is one JSON object whose copy members are the `public.cards` column names, so the export is a straight mapping and the phone's GRDB columns can use the same names.

**Alternatives:** CSV (no nesting for the header, and an ambiguous null); JSON Lines (streams well, but a damaged file can look complete, and the header needs its own line rule); camelCase members (the browser wire is camelCase, but the file is a storage format the phone also reads, and snake case matches the public API and the columns).

### 2. Version Names The Contract; New Tokens Bump It

A reader that silently ignored an unknown finish or condition would restore a different collection, which breaks losslessness. So only informational members may be added inside version 1, and a newer version is refused with a message that says to update. The phone and the web may run different builds; refusing is safer than guessing.

**Alternatives:** semantic `major.minor` versions (more to explain for one integer's worth of rules); ignoring unknown tokens (silent loss).

### 3. Extension `grimoirebackup`, Not `.grimoire-backup.json`

iOS and macOS type a file by its last extension only, so `x.grimoire-backup.json` is typed `public.json`, and an exported type with that compound extension never matches it; Files, AirDrop, and Share would not offer Grimoire. One custom extension makes the exported type work, and the type conforms to `public.json`, so the system still knows it is JSON text. The content names itself (`format`), so both importers also accept a renamed `.json`.

**Alternatives:** `.json` only (the phone would have to claim all JSON files, which Apple discourages); `.grimoire` (too broad once the lab's scan-record export and the event log export exist).

The identifier `app.grimoire.collection-backup` follows the reverse-DNS shape without naming the owner. The repository does not own `grimoire.app`; for a personal, free-signed app the risk is another installed app declaring the same identifier. Before any public release, it moves under a domain the owner controls (Open Questions).

### 4. Shared Fixtures Live In `src/contracts/collection-backup/v1/`

The fixtures are the format's normative examples, read by .NET tests now and Swift package tests later, so they belong to neither platform's test tree. `src/contracts/` is a new top-level source folder for files more than one platform reads; `AGENTS.md` and the architecture's Repository Layout name it. `v1` in the path lets a version 2 keep its own files beside version 1, because a version 2 reader must still read version 1 files.

The Swift tests read them through a path built from `#filePath`, because SwiftPM resources must sit inside the package; change 4 owns that helper. The .NET tests find the folder by walking up from the test assembly, as `PostgreSqlFixture.FixturePath` does for `tests/Fixtures`.

Expected outcomes live in `cases.json`, never in code, so both platforms check the same truths. Outcomes that depend on the catalog depend only on `catalog.json`, a list of print facts each test seeds, so they hold against any platform's catalog store.

**Alternatives:** `tests/Fixtures/collection/backup/` (reads as .NET test data, and its outcomes would drift into C# as the ManaBox ones did); a copy inside the Swift package (two copies drift).

### 5. Restore Is Not Create: Rows Keep What The Backup Says

A lossless restore must write copies the create rules refuse: an MTG copy with no print (left by a catalog replacement), the stored-only `unknown` finish, a finish the print no longer advertises, and the file's own timestamps. The backup import is therefore a restore, with its own rules in `collection-portability`, and the `collection-management` create rules each name it as their one exception. Where the catalog knows the print, its canonical identity text wins, as for every MTG copy on the web, with a warning.

Timestamps are written verbatim. Last-writer-wins only converges if the receiver keeps the winner's `updated_at`: if each side stamped "now" on import, every merge would make the receiver newer and the next merge back would update again, forever. Verbatim timestamps are also why a restored copy may have `updated_at` equal to `inserted_at`; `collection-lookup-quick-add`'s Undo then treats it as unedited, which is right, because the backup says it is the copy as it was added. The invariant test over every `UPDATE public.cards` gains one named exception, the backup update statement.

**Alternatives:** skip such rows (not lossless); write "now" (no convergence).

### 6. Another Owner's Copy Id Gets A Per-Owner Derived Id

Copy ids are random UUIDs, so a collision means one account is importing a backup made by another (a friend's file, or a second account). Refusing the row would say that some account holds that id, which the owner boundary forbids, and would block the import. Using the derived id (Global Constraints) imports the copy and stays idempotent: merging the same file again finds the derived id and answers `unchanged`, so no duplicates appear. The derived id is namespaced by owner, so it cannot collide with another account's.

The preview never learns about the collision: it looks only at the owner's copies, and for a copy the owner lacks it says `create` either way. At apply, the insert uses `ON CONFLICT (id) DO NOTHING RETURNING id`; rows it did not insert are inserted again under the next id of their derived chain, with the same `ON CONFLICT` clause, up to nine times.

**Planting.** Ids from a file are written as they are, so an account that knew another owner's id and a copy id in that owner's backup could first create copies under that owner's derived ids. The precondition is that owner ids never reach another account: a user id leaves the server only to its own user (`AccountSignIn` in `Features/Accounts/Internal/Http` answers the signing-in user alone) and to administrators (the product-access admin routes under `/app-api/admin/product-access` list users by id, in `Features/Analytics/Internal/Http/Admin`), who are already trusted with every account; the OIDC `sub` claim (`Features/Accounts/Internal/Provider/ProviderPrincipals.cs`) carries it only to a client the user authorized, in that user's own tokens; backups carry no owner id. Task 1.2's reviewer confirms no other route shows a user id. Even so, a conflict on a derived id never fails the apply, which would let a planter block that file forever. The insert walks the derived chain (the derived id, then eight numbered ids, Global Constraints), and lookup walks the same chain, so a repeat merge still finds the copy and stays idempotent unless all nine are planted. Only then is the copy inserted under a new random version 4 id; that copy is created again by each later merge of the same file, which the preview shows as `create`.

**What is revealed.** The preview, the apply answer, and every Problem are the same whether or not another account holds an id. The written id is not: the importer's next export shows a derived or random id where the file had another one. That tells the importer that some account holds that id, but only an importer who already holds the id (in the file they imported) can learn it, and copy ids are random version 4 UUIDs. This residual disclosure is accepted, for the human approval at group 5 (tasks).

**Alternatives:** a row error (leaks existence in the answer, blocks the import); always a fresh random id (duplicates on every repeat merge); failing the apply on the second conflict (lets a planter block the file).

### 7. Merge Is Last-Writer-Wins On `updated_at`; Ties Keep The Stored Copy

Strictly later wins. On a tie the stored copy stays, because the two sides cannot both be "the" latest edit and keeping what is there writes nothing. A tie with different fields warns `same_time_differs`, so the owner can see it. Merge never deletes, and a skipped row in merge mode is only skipped.

### 8. Replace Requires A Fully Valid File And Writes Exactly

Replace deletes what the file lacks, so a skipped row would turn into a deleted copy. Any row error therefore blocks replace (`row_errors_block_replace`). An empty file is a valid replace: it deletes every copy, after the confirmation dialog names how many. Replace compares every member, timestamps included, so replacing twice with the same file answers all `unchanged` the second time, except a row whose nine derived-chain ids another account all holds (Decision 6): its copy was written under a random id, so the second replace creates it again and deletes the first.

### 9. The Preview Covers The Owner's Collection Too

The CSV fingerprint covers the file and the catalog, because the CSV import only adds. A backup's actions depend on the stored copies, so the fingerprint adds a digest of every copy of the owner. Any change between preview and apply, an edit in another tab or a quick add included, makes the apply stale, and the owner previews again. Rebuilding is cheap and the apply already rebuilds under the owner's lock.

**Alternatives:** digest only the matched copies (misses a new copy that replace would delete); no digest (the owner could approve one set of deletions and get another).

### 10. The Apply Re-Uploads The File; The Preview Lists Groups, Not Rows

The CSV apply sends the decoded text back as a JSON string, which nearly doubles a 64 MiB file once escaped. The backup apply sends the same file again as a multipart part, so both bodies have one limit. The preview lists change groups (capped at 2,000) and the first 1,000 issues instead of every row, because 100,000 rows of JSON would be tens of megabytes in the browser; the fingerprint still covers every row.

### 11. The Export Streams From One Snapshot

The export reads in one read-only `REPEATABLE READ` transaction, ordered by `id`, through a data reader, writing with `Utf8JsonWriter` to the response body and flushing every 1,000 copies, so memory stays flat. Every check (scope or session, then the gate) runs before the headers are sent. A failure after that aborts the connection and logs `1751`; the client gets a truncated file, which every reader refuses as `malformed_json`, never a short but valid backup. Both transports call one service and send identical bytes.

**Write timeout.** The export holds a pooled connection and a `REPEATABLE READ` snapshot for the whole download, so a stalled client must not hold them. Each flush to the response has a 60-second timeout (a linked cancellation token over the request's abort token). When it fires, or when the client disconnects, the export stops reading, the transaction is rolled back, the connection returns to the pool, the response is aborted, and `1751` logs reason `write_timeout` or `client_disconnected`. A 100,000-copy export is about 32 MB, so a client that reads at all finishes long before any flush waits a minute.

The program's brief lists change 2's export as "web export (API and UI)", and the coordinator's brief for this change asked for a versioned, scope-guarded route. My own reason for a bearer route now: the documented `/api/v1` surface is the way a script or the API documentation page reads the collection, and a whole-collection read there costs one route on a service the browser needs anyway. No client uses it yet. Whether to keep it is Open Question 5. A bearer import is not added; it belongs to later sync work.

**Alternatives:** buffer then send (64 MiB per request); a background job and a download link (more moving parts for a local app).

### 12. Build After `collection-lookup-quick-add`, On One Branch

That change owns the Collection feature, its tests, and the collection frontend while `building`, and this change edits all three. This change is claimed only after that one archives. Two deltas here are written against that change's text: the MODIFIED "Collection Experience" starts from its MODIFIED text, and the MODIFIED "Exact Add Undo" modifies its ADDED requirement. Task 1.4 refreshes both from the synced main specs before the claim. Groups 2 to 8 are built in order on `change/add-collection-backup-format/a`. The planned `clone-migrated-test-databases` change owns `tests/Grimoire.Server.IntegrationTests/Accounts/BearerPolicyTests.cs`, which task 4.4 edits: if that change is `building` at claim time, this change waits for it to archive (or for it to release the path), because `pnpm change:claim` refuses a path another building change owns.

### 13. Where The Code Goes

| Path (under `src/backend/Grimoire.Server/Features/Collection/`) | Holds |
| --- | --- |
| `Internal/Backup/CollectionBackupFormat.cs` | the format constants, tokens, limits, codes, messages, and the Timestamp parser and formatter |
| `Internal/Backup/CollectionBackupReader.cs` | bytes to a read document: file-level checks 1 to 9 and row validation and normalization; pure |
| `Internal/Backup/CollectionBackupPlanner.cs` | a read document, the resolved prints, the owner's copies, the mode, and the clock to a plan: actions, target ids, warnings, deletions, totals, change groups, checks 10 to 12; pure |
| `Internal/Backup/CollectionBackupIds.cs` | the UUID version 5 derivation |
| `Internal/Backup/CollectionBackupFingerprint.cs` | source hash, collection digest, fingerprint |
| `Internal/Backup/CollectionBackupRecords.cs` | the records the above pass |
| `Internal/Backup/CollectionBackupExportWriter.cs` | the streaming writer and its exact bytes |
| `Internal/Backup/CollectionBackupStore.cs` | the owner's copy read (for the digest, planning, and export) and the apply's set-based delete, update, and insert statements in batches of 1,000 |
| `Internal/Backup/CollectionBackupService.cs` | export, preview, and apply transactions over the mutation runner |
| `Internal/Http/CollectionBackupEndpoints.cs` | the four routes |
| `Internal/Http/CollectionBackupRepresentations.cs` | the wire records |

`Backup` joins the collection's internal areas in `tests/Grimoire.Server.Tests/ArchitectureBoundaryTests.cs`. The reader and planner are pure so the `cases.json` runner can drive them without a database, then the same cases run again through PostgreSQL.

## Interfaces

### Produced For Changes 3 And 4

- **The format:** "Format Version 1", "Versioning", "File Identity", and "Limits" above, and the `collection-portability` spec, which is normative.
- **Import rules the phone applies:** the row errors and warnings, the row actions, merge and replace, and the field mapping. The phone does not apply the copy-id-across-owners rule or the derived-id part of `duplicate_copy_id` (one owner), the fingerprint, or `catalog_not_synced` (its catalog always ships); the `cases.json` `platforms` field marks those cases `web` only.
- **Requirement change 4 must meet: keep unresolved print links.** The phone's user database has no foreign key to its catalog. When a backup row names a `catalog_print_id` the phone's catalog does not hold, the phone MUST store that id as written (warning `print_not_in_catalog`, copy valued as missing a price) and MUST export it unchanged. Otherwise a web copy linked to a print newer than the phone's catalog would come back from a phone export with no print, and a web replace would clear the link. The web's `print_link_removed` warning is the second guard, for files that already lost a link.
- **The fixtures:** `src/contracts/collection-backup/v1/`:

```
schema.json                   JSON Schema 2020-12 of format version 1 (informative; the spec governs)
catalog.json                  the print facts every case assumes
cases.json                    every case and its expected outcome
valid/*.grimoirebackup        files that read without a file-level issue
invalid/*.grimoirebackup      files with a file-level issue (invalid-utf8 holds raw bytes)
states/*.grimoirebackup       owner collections before and after a case, in format version 1 (web golden bytes,
                              except states/*.ios.grimoirebackup); states/escapes.grimoirebackup holds one
                              copy whose text members cover every escape class
```

`catalog.json`:

```json
{
  "prints": [
    { "id": "b14fae63-2e82-49c1-8e62-d84a65f27479", "oracle_card_id": "…", "name": "Lightning Bolt", "set_code": "STA", "collector_number": "105", "finishes": ["nonfoil", "foil", "etched"] }
  ]
}
```

`finishes` lists the advertised finishes; an empty list means all three flags false.

`cases.json`:

```json
{
  "fixtures": "grimoire-collection-backup-cases",
  "version": 1,
  "owner": "00000000-0000-4000-8000-0000000000a1",
  "otherOwner": "00000000-0000-4000-8000-0000000000b2",
  "now": "2026-12-08T12:00:00Z",
  "cases": [
    {
      "name": "merge-into-empty",
      "description": "One copy into an empty collection.",
      "platforms": ["web", "ios"],
      "catalog": "catalog.json",
      "file": "valid/minimal.grimoirebackup",
      "mode": "merge",
      "before": "states/empty.grimoirebackup",
      "otherOwnerBefore": null,
      "expect": {
        "complete": true,
        "fileIssue": null,
        "rows": [ { "index": 0, "action": "create", "targetCopyId": "…", "issues": [] } ],
        "totals": { "copiesRead": 1, "copiesToCreate": 1, "copiesToUpdate": 0, "copiesUnchanged": 0, "copiesKeptNewer": 0, "copiesSkipped": 0, "copiesToDelete": 0 },
        "after": "states/minimal.grimoirebackup",
        "otherOwnerAfter": null
      }
    }
  ]
}
```

- `catalog` is `catalog.json` or `none` (an unready catalog, `web` only).
- `expect.ios`, when present, is an object whose members replace the same-named members of `expect` on the phone (`rows`, `totals`, `after`, or any other); a phone runner reads `expect` with those members replaced, and the web ignores it. The `print_not_in_catalog` cases carry it: the phone keeps the unresolved id (Interfaces, keep unresolved print links), so its `after` names a phone state file, `states/<case>.ios.grimoirebackup`, holding the copy with the id as written; the merge case over a stored linked copy also replaces `rows`, because the phone keeps the id and so raises no `print_link_removed`. Phone state files are written with `source` `ios` and are not web golden files.
- `derivedChain` (header member, beside `owner`): `{"rowId": "11111111-1111-4111-8111-111111111111", "ids": [nine ids]}`, the test vector's derived chain for `owner`, computed once by the web's `CollectionBackupIds` and checked by both platforms.
- `rows[].issues` lists codes in issue order; `fileIssue` is a code or null.
- `rows[].targetCopyId` is the planner's target: for `create` it is always the row's id, because the preview never sees another owner's copies; the id actually written (the derived id after a conflict) shows in `after`.
- `after` is compared copy by copy, every member, ignoring `exported_at` and `source`; it is null when the case is incomplete (nothing is written).
- `file` may instead be `{"generate": "<rule>"}` for the two cases too large to commit: `too-many-copies` (100,001 copies of the minimal copy, ids `00000000-0000-4000-8000-` followed by the 12-digit zero-padded index plus one) and `file-too-large` (the minimal file followed by spaces to 67,108,865 bytes).

`states/escapes.grimoirebackup` is a web golden file with one copy whose `name` and `notes` hold every class the writer escapes or must not escape: the control characters U+0001–U+001F (U+0000 is invalid in a backup), which take the short forms `\b`, `\t`, `\n`, `\f`, and `\r` or a `\u00XX` escape, then U+007F, `"`, `\`, `<`, `>`, `&`, `'`, `+`, `` ` ``, U+2028, U+2029, a non-ASCII BMP character, and an astral character (as the writer emits it, a surrogate-pair escape or UTF-8). U+0009–U+000D, U+2028, and U+2029 sit inside the text, never at either end, because the reader trims them there. Its bytes are whatever `Utf8JsonWriter` with `UnsafeRelaxedJsonEscaping` writes, pinned by task 2.4; a merge-into-empty case restores it.

The committed case list, at least: merge into empty; every finish and condition; the null print and non-MTG copies; notes with 255 code points including a line feed, a quote, a backslash, and a character outside the Basic Multilingual Plane; the stored-only `unknown` finish; an empty backup in merge (`no_importable_copies`) and replace (deletes all); unknown members ignored; absent nullable members; uppercase ids normalized; `print_not_in_catalog`; `identity_from_catalog`; `finish_not_offered`; `future_timestamp`; every row error in one file (merge skips them; replace refuses); merge `update`, `unchanged`, `kept_newer`, and `same_time_differs`; replace with update, unchanged, and deletions; replace twice is all unchanged; the other-owner id (`web`, with the derived id from the test vector); a repeat merge of the other-owner file is unchanged (`web`); `catalog_not_synced` (`web`); and one case per file-level code.

- **The API:** `GET /api/v1/collection/backup` (bearer, `cards:read`) for future sync and API clients. The phone does not call the web in its first version.

### Group 2 Produces

The fixture folder above, complete, and `CollectionBackupContractTests` proving `schema.json`'s member lists, enums, and limits equal `CollectionBackupFormat`'s constants.

### Group 3 Produces

`CollectionBackupReader.Read(ReadOnlySpan<byte>) → CollectionBackupDocument` (file-level checks 1 to 9, the case-insensitive half of 9 only; it takes no owner), `CollectionBackupPlanner.Plan(document, mode, catalogReady, prints, ownerCopies, ownerId, now) → CollectionBackupPlan` (the derived-chain half of check 9, then checks 10 to 12, then rows), `CollectionBackupFingerprint`, and `CollectionBackupIds.Derive(ownerId, copyId)` and `DeriveChain(ownerId, copyId)` (nine ids), driven by `cases.json`.

### Group 4 Produces

`CollectionBackupService.ExportAsync(ownerId, transport, Stream, ct)` and the two export routes.

### Group 5 Produces

`CollectionBackupService.PreviewAsync` and `ApplyAsync`, the two import routes, and diagnostics `1750`–`1754`.

## Risks / Trade-offs

- **A catalog gap unlinks copies on the web.** A phone backup naming a print the web catalog lacks restores that copy on the web with no print (`print_not_in_catalog`), because `cards` has a foreign key. Because timestamps are kept, a later merge back to the phone leaves the phone's link alone unless the web copy is edited first. Accepted; the warning names each such copy.
- **A file that lost a link clears it on update.** A file whose copy has no print, written over a stored copy that has one, clears the link (merge when the file is newer, replace always). The phone must not cause this (Interfaces, keep unresolved print links), and `print_link_removed` shows every case in the preview before Save.
- **Collision disclosure and planting** (Decision 6). The written id tells an importer who already holds an id that another account holds it too. Planting needs the victim's owner id, which only the victim and administrators see; even then the derived chain keeps repeat merges idempotent unless all nine ids are planted, and planting never fails the import.
- **Merge has no tombstones.** A copy deleted on one device and still present in a backup from another comes back on merge. The Merge option's text says so; Replace is the way to make a collection match one backup exactly.
- **The export can write copies its own import refuses.** `public.cards` has no `CHECK` constraints (`CollectionShapeDdl.cs`), so a stored copy could hold an off-list token, `updated_at` earlier than `inserted_at`, untrimmed or over-long text. The export writes every copy as stored (it never alters data); the import reports such a copy's row error, so merge skips it and replace refuses the file. Task 4.1 pins this with seeded off-rule rows. Whether any exist in the owner's data is Open Question 6.
- **Clock skew wins merges.** A device clock set far ahead makes its copies win every merge until that time. The `future_timestamp` warning shows it; nothing clamps it, because clamping is lossy.
- **Large files.** 64 MiB in memory per request, parsed once on preview and once on apply. Local-only app; measured in task 5.7.
- **Collections over 100,000 copies** export a file the import refuses. Far above any known collection; raising the limit is a version 1 change to this spec, not a format change.
- **Replace is destructive.** Mitigated by the preview, the fingerprint over the owner's collection, a fully valid file, and the confirmation that names the count.
- **The type identifier's domain** is not owned (Decision 3).
- **Coupling to `collection-lookup-quick-add`.** Two deltas start from its text; task 1.4 refreshes them.

## Review Focus

- Decision 5's exceptions: that each MODIFIED `collection-management` requirement names exactly the restore, and that the Undo invariant's single exception cannot be reached by any other statement.
- Decision 6: that no preview, apply answer, or Problem reveals another owner's copy, including the timing of the conflict path; that the residual disclosure through the written id is acceptable (human approval); and that planting cannot fail an apply.
- The fingerprint and digest: that every input of every action is covered, so an apply can never write something the preview did not show.
- Replace: that no path deletes a copy the preview did not count, and that a row error can never reach deletion.
- That `cases.json` alone, with the spec, lets a Swift implementer reproduce every outcome.
- The streaming export: that no failure after the headers yields a valid but short file.

## Open Questions

1. **Type identifier domain.** `app.grimoire.collection-backup` is fine for a free-signed personal build. Before any public release, should it move under a domain the owner controls? (Default: keep it until then.)
2. **Limits.** 100,000 copies and 64 MiB (Default: keep.)
3. **Replace confirmation.** A dialog naming the copies to delete, shown only when deletions exist. (Default: keep.)
4. **Product events.** None for backup now. (Default: none.)
5. **Bearer export.** Keep `GET /api/v1/collection/backup` now, or leave the public surface unchanged until sync work needs it? (Default: keep, Decision 11.)
6. **Off-rule stored copies.** The owner may run a read-only count of their own copies that break the import's row rules (off-list tokens, `updated_at` before `inserted_at`, untrimmed or over-long text), to learn whether a backup of today's data would restore whole. This is an owner choice, not a task; no agent queries the database. (Default: not run; the import's row errors show any such copy.)

## Evidence

None yet; tasks 5.7, 10.1, and the acceptance commands record theirs here.

## Owner Approval

The Repository Owner approved the plan on 12/8/2026 on the plan approval page (version 2), with no changes. Open Questions 1 to 6 keep their defaults: the type identifier stays until a public release; the 100,000-copy and 64 MiB limits stay; the replace confirmation names the copies to delete; no backup events; the bearer export stays (Decision 11); the off-rule count is not run.

## Review Record

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
| Plan 1 (12/8/2026) | Independent reviewer, via the coordinator | 6: the round trip into a fresh account on the same server contradicts derived ids (M1); derived ids reveal a collision through the written id, and the "SHA-1 collision" claim ignores planting (M2); trim set, case mapping, length-after-normalization, timestamp ranges, and the lexical integer were not exact enough for Swift (M3); the write set missed the stack probe check and its test, `features.test.ts`, `api/index.ts`, and `collection.test.ts` (M4); tiers for groups 4, 6, and 9 too low (M5); replace silently drops print links after a pass through the phone (M6). Minor (8): two rows can resolve to one target; the bearer export's justification misquoted the brief; six scenarios had no proving task; the adapter wording missed the plain download link; `pnpm exec openspec` fails in the planning worktree; "backup" collides with the database backups in operations; a no-op apply notified observers; the export had no write timeout | Goals, portability "Round trip" scenario, and new task 5.8 (automated round trips into the same owner and another database; the cross-account case keeps derived ids); Decision 6, Copy Id Across Owners, Risks, Review Focus, and the portability requirement narrow the MUST to answers, record the written-id disclosure for human approval, and fall back to a random id when a derived id was planted (task 5.2 case); Format Version 1 names the 25 trim code points, Unicode 17.0 full uppercasing with SpecialCasing, lengths after normalization, timestamp ranges, and `-?[0-9]+`, with fixture rows (task 2.3); five files added to `shared` and steps in tasks 4.3, 5.5, 7.1, and 7.2; tiers now group 4 T3 with human approval, group 6 T2, group 9 T1; `print_link_removed` warning and the change 4 requirement to keep unresolved print ids (Interfaces). Minor: `duplicate_copy_id` covers derived-id overlap; Decision 11 quotes both briefs and gives its own reason, Open Question 5; proving steps added to tasks 4.3, 5.1, 5.2, and 5.5; "Collection Experience" names both paths and the plain link; pinned CLI path in 1.1 and Acceptance; task 9.3 tells the two kinds of backup apart; observers notified only when a copy changed; 60-second flush timeout with reason in `1751` |
| Plan 2 (12/8/2026) | Independent reviewer, via the coordinator; naming finding from change 1's reviewer | 2: the cross-account round trip could not be byte-identical, because writers sort by id and derived ids reorder (material 1); group 6's header still said T1 (material 2). Naming: "legacy" and "the target" in the deltas would fail `check:naming` once synced. Minor: planting needed the owner-id precondition, a derived chain, and a carve-out from "merge the same file twice"; format details (escaped duplicate names, nesting depth, exact tokens, ordinal id order, `identity_from_catalog` field order, the trim set's class); the shared cases had no phone outcome (`expect.ios`); the reader had no owner for check 9's derived half; merge has no tombstones; the export can write copies its import refuses; row error and warning messages were missing; probe counts, the `1713`/`1714` kind, the `collection.test.ts` split, and split paths in the write set; the change-group pager had no strings or test, and apply's hold was not counted; group 2 tier | Goals, the portability scenario, and task 5.8(c) compare after replacing ids with derived ids and sorting again; group 6 header T2. "Stored-only `unknown`" and "the restored copy id" replace the flagged words, and a simulated sync of all six deltas passes `check_naming`. Decision 6 states the precondition (owner ids reach only their user and administrators); a nine-id derived chain is walked by insert and lookup, so repeat merges stay idempotent unless all nine are planted, with two spec scenarios and task 5.2 cases. Format Version 1 adds escaped duplicate names, depth 64, exact tokens, and ordinal lowercase id order, with fixtures (task 2.3) and spec scenarios; `identity_from_catalog` names fields in table order; the trim set cites `CollectionNormalizationProductRule.Trim`. `cases.json` defines `expect.ios`, phone state files `states/<case>.ios.grimoirebackup`, and the `derivedChain` vectors; task 2.1 checks `expect.ios` and task 3.2 checks the `derivedChain` header. The reader does checks 1 to 9 without an owner; the planner does the derived-chain half of 9, then 10 to 12. Risks gain no tombstones (Merge option text says deleted copies come back) and off-rule stored copies (task 4.1 test; Open Question 6 offers the owner an optional read-only count). Row error and warning tables gain messages. Tasks use "+1"/"+3" probe counts, add `backup` to the `1713`/`1714` row (9.3), name the `collection.test.ts` split, and the write set lists the four split files. Pager strings and a task 7.2 test; task 5.5 counts the apply's `LockReferencesAsync` commands. Group 2 is T3 |
| Plan 3 (12/8/2026) | Independent reviewer, via the coordinator; two cross-change items from change 4's review | 3: groups 4 and 5 could not pass their `pnpm validate` gate because contract regeneration sat in group 6 (material 1); Merge Mode looked up by the derived id only, not the chain (material 2); the claim that `Guid.CompareTo` differs from ordinal text order is false on the pinned SDK, so its fixture could not exist (material 3). Minor: "replace twice" lacked the all-nine-planted carve-out; task 2.4 would treat phone states as web goldens; task 7.2 missed `collection-quick-add`; Decision 6 did not name the OIDC `sub` exit; the Plan 2 row credited task 2.1 with the `derivedChain` check. Cross-change: Restore Rules' "else no print" contradicted the phone's print-link rule; no golden pinned every escape class | New tasks 4.6 and 5.9 update `CollectionOpenApiExpectations.cs` and regenerate and commit the contracts inside their groups; the browser export probe moves to task 4.3 (+1), the import probes stay in 5.5 (+2); group 6 is now a drift check. Merge Mode walks the derived chain in order. Design drops the `CompareTo` claim and names `Guid.ToByteArray()` byte order as the ordering to avoid; the task 2.3 fixture targets that. The replace-twice scenario and Decision 8 carry the carve-out; task 2.4 excludes `states/*.ios.grimoirebackup`; task 7.2 lists `collection-quick-add` and task 1.4 confirms the region's link order on synced code; Decision 6 names `sub` in `ProviderPrincipals.cs`. The Plan 2 row now says task 2.1 checks `expect.ios` and task 3.2 the `derivedChain` header. Restore Rules scope "no print" to the web and cite `ios-application` "Phone Backup Keeps Unresolved Print Links"; new golden `states/escapes.grimoirebackup` (fixtures list, design, tasks 2.3 and 2.4) |
| Plan 4 (12/8/2026) | Independent reviewer, via the coordinator | None. Minor (6): task 4.4 missed the trace-id response count; tasks 4.6 and 5.9 did not name the `ProblemTypes` keys; task 4.1 previewed through a service that arrives in group 5; the escapes golden could put trimmed characters at a text's ends; the `create` action ignored the derived chain; task 6.1 fixed drift in an earlier group | Task 4.4 raises `EveryResponseDeclaresTheTraceIdHeader` from 96 to 100 with its comment; tasks 4.6 and 5.9 list the `Paths` and `ProblemTypes` keys; task 4.1 uses `CollectionBackupReader` and `CollectionBackupPlanner` directly; the escapes golden keeps U+0009–U+000D, U+2028, and U+2029 inside the text; `create` requires no copy under the row id or any derived-chain id; task 6.1 fixes drift forward in a new commit; status lines updated. No further material findings |
| Plan 5 (12/8/2026) | Program zoom-out reviewer across changes 1 to 5 and the lab plan, via the coordinator | None for this change. Minor (1): `BearerPolicyTests.cs` is owned by the planned `clone-migrated-test-databases` change | Decision 12 now says to claim after that change archives or releases the path. No further material findings |
