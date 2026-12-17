## Context

The Repository Owner decided on 12/8/2026 that the web app and the planned iPhone app share one lossless Grimoire backup format, that the phone exports and imports it, and that the web gains a matching export and an import that can update copies, not only add them, in this same program (iPhone app decision 4). The copy fields are the web's (decision 8). This change defines the format and builds the web half; changes 3 and 4 build the phone half against the same fixtures.

What the code does today (`main` at `6584973d`):

| Area | Today |
| --- | --- |
| Copies | `public.cards`, one row per physical copy: `id` (uuid), `user_id`, `game`, `name`, `set_code`, `collector_number`, `catalog_print_id` (nullable, `ON DELETE SET NULL`), `finish`, `condition`, `notes`, `quantity` (always 1), `inserted_at`, `updated_at` (`timestamp(0)`, UTC, whole seconds) (`Features/Collection/Internal/Persistence/CollectionShapeDdl.cs`). Reads count rows, never `quantity` (`CollectionSql.cs`). An update rewrites every kept copy with `updated_at = @now` (`CollectionSql.UpdateCopiesSql`). |
| Text bounds | Name, set code, collector number, and notes at most 255 code points (`CollectionChangesetProductRule.CodePoints`); print ids hyphenated UUIDs. |
| Import | ManaBox CSV only, browser only, add-only: `POST /app-api/collection/import/preview` (multipart) and `/apply` (JSON `sourceText` and `previewFingerprint`), 2 MiB, 10,000 rows, 25,000 copies (`Internal/Import/**`, `Internal/Http/CollectionImportEndpoints.cs`). The apply rebuilds the preview inside one collection mutation under the owner's advisory lock, holds every print `FOR KEY SHARE` through `ICatalogImportResolver.LockReferencesAsync`, and answers stale, then incomplete, before it writes. |
| Catalog reads | `ICatalogPrintLookup.ResolveForImportAsync(printIds, keys, transaction)` resolves any number of print ids in a bounded number of set-based queries and answers `CatalogNotSynced` while the catalog is not generally ready. Imports need no Catalog contract change; the ManaBox CSV export adds one read (Decision 18). |
| Export | None, for the collection or decks. |
| Diagnostics | The collection block is `1700`–`1799`; `1730`–`1739` is the CSV import; `collection-lookup-quick-add` holds `1740`–`1749`. |
| Fixtures | `tests/Fixtures/**`, found by `PostgreSqlFixture.FixturePath`, with expected outcomes hard-coded in C# (`CollectionImportFixturePostgreSqlTests.cs`), so no other platform can read them. |
| ManaBox columns (checked 12/16/2026) | The importer finds columns by trimmed, case-insensitive header name (`Internal/Import/ManaBox/ManaBoxHeader.cs`). Required, each once: `Name`, `Set code`, `Collector number`, `Quantity`, `Foil`, `Scryfall ID`. Read when present: `Condition`, `Language`, `Misprint`, `Altered`, `Signed`, `Proxy`. Every other column is ignored. Mapping (`ManaBoxFieldMapping.cs`): `Quantity` 1 to 5,000; `Foil` blank or `normal` to `nonfoil`, `foil`, `etched`; `Condition` `mint`, `near_mint`, `excellent` to `light_played`, `good` to `moderately_played`, `light_played` to `heavily_played`, `played` and `poor` to `damaged`, blank to `near_mint`. Resolution is by `Scryfall ID` first, then set code, collector number, and name (`CollectionImportResolver.cs`). The fixtures' list export header (`tests/Fixtures/collection/manabox/list-export.csv`) is `Name,Set code,Set name,Collector number,Foil,Rarity,Quantity,ManaBox ID,Scryfall ID,Purchase price,Misprint,Altered,Signed,Condition,Language,Proxy,Purchase price currency,Added`, LF line ends, no byte-order mark; the collection export adds `Binder Name,Binder Type` in front. |
| CSV import wire (checked 12/16/2026) | Preview: multipart, one `file` part, body limit 2,162,688 bytes; the answer carries `sourceText`, `sourceHash`, `previewFingerprint`, `complete`, `totals`, `rows`, `issues` (`Internal/Http/CollectionImportRepresentations.cs`). Apply: JSON `{sourceText, previewFingerprint}`, body limit 4,718,592 bytes (`CollectionImportBodies.cs`); `Applied` is `{copiesAdded, groupsTouched, rowsSkipped}`. The source hash is over the newline-normalized bytes (`CollectionImportParser.cs`). Problems `collection-import-stale` (`409`) and `collection-import-incomplete` (`422`, `preview`). Diagnostics `1730` to `1732`, route token `collection_import`; retries log kind token `import`. `CollectionEndpoints.cs` reuses `CollectionImportBodies.ReadAsync` and `CollectionImportEndpoints.PayloadTooLarge` for the undo route. |
| Import page (checked 12/16/2026) | `/cards/import`, route `collection-import`, title "Import Cards", `CollectionImportView.vue`. The list's "Add cards" region ends with an Import tile ("Import", "Bring in a ManaBox export.", "Preview a ManaBox CSV export, then save its MTG copies in one step."); Home's "No Cards Yet" state links "Import Cards" to it (`features/home/SignedInHome.vue`). The page sends no product event: `features/collection/productEvents.ts` is called only by the list, detail, form, catalog list context, and add-one code. |

`collection-lookup-quick-add` owned `src/backend/Grimoire.Server/Features/Collection/**`, the collection tests, the collection frontend feature, and `DiagnosticEvents.Collection.cs` while it was building. It added the invariant that every statement changing a copy sets `updated_at` later than `inserted_at` (its "Exact Add Undo" requirement, guarded by a test over every `UPDATE public.cards`), and it modified "Collection Experience". This change touches the same files and two of the same requirements, so it builds after that change archives (Decision 12). That change archived 12/9/2026 and synced into the main specs, task 1.4 refreshed this change against the synced specs and code, and this change was claimed 12/16/2026.

## Owner Decisions (12/8/2026, Recorded In The iPhone App Brief)

1. One lossless Grimoire backup format for phone and web; the web gains an export and an import that can update copies, in this program.
2. Copy fields are the web's: game, name, set code, collector number, print id, finish, condition, notes, and the two timestamps; quantity is always 1; no language, binders, or tags yet.
3. Import modes are `merge` (create and update by copy id, last writer wins on `updated_at`, never delete) and `replace` (the collection equals the file, after a preview).

## Owner Decisions (12/16/2026, Web Redirect)

The Repository Owner redirected the web side on 12/16/2026:

- **D-A, one page.** "I just want an import / export that accounts for different imports via adapters or providers." One Import And Export page replaces the Import page (`/cards/import`, ManaBox CSV) and the planned Backup And Restore page (`/cards/backup`). The owner picks a file type; "the differences in behavior can be accounted for in options when going through the import / export process".
- **D-B, server providers too.** One import pipeline and one export pipeline that every format implements, with routes parameterized by format, the ManaBox CSV import reworked into a provider and its routes moved. Only the app's own frontend calls today's `/app-api/collection/import/**` routes, so they move with no compatibility route (single-owner app; fix forward).
- **D-C, ManaBox CSV export now,** beside the Grimoire backup export.
- **D-D, revise this change,** not a follow-up. Groups 2 and 3 stand: the format, the fixtures, the reader, the planner, the fingerprint, and the derived ids are unchanged. (Revision 4, 12/17/2026, later replaces the derived ids with an account marker.)
- **D-E, mechanics are the orchestrator's to settle.** Reviewing Open Questions 7 to 18, the owner ruled them small mechanics of import and export: "we could just assume the maximum compatibility on our side while ensuring support for manabox exports". They are settled under that rule (Open Questions, Resolved): every default stands except Open Question 8, where the ManaBox CSV export now fills `Set name` and `Rarity` so the file matches ManaBox's own export.

Settled by the orchestrator from group 2's report, recorded here:

- The fixture member `targetCopyId` is renamed `restoredCopyId` everywhere (`cases.json`, this design, the tests), because `pnpm check:naming` rejects the word; the rename landed with group 2, through `da2de903`.
- Totals when no row is evaluated (a file-level issue of order 1 to 10, through `catalog_not_synced`): `copiesRead` is the `copies` array's length when the document was readable that far, else 0; every other total is 0. Readable that far means the reader got past the format check (order 4, `unsupported_format`) and `copies` is an array.
- An incomplete replace (`row_errors_block_replace`) still counts each row's action in the totals, so the owner sees what the file would do, but reports zero deletions and lists no `delete` change group, because nothing would be deleted.
- Issue `details` keys: `identity_from_catalog` carries `fields`; `print_link_removed` carries `storedPrintId`; `duplicate_copy_id` carries `copyId`. Every other code has empty details.
- `cases.json` rows carry, when any of their issues has details, a `details` object keyed by issue code, each value that issue's details object; a row whose issues have no details carries none. A case's file-level issue details live in `expect.fileIssueDetails` (Revision 1 review), because `duplicate_copy_id` is a file-level issue and belongs to no row.

Settled by the orchestrator from group 3's work, recorded here:

- `duplicate_copy_id`'s `copyId` detail, for the derived-chain half, names the first row in file order whose id sits in another row's derived chain. (Revision 4 removes the derived-chain half; `duplicate_copy_id` is again only ids equal ignoring case.)
- An unpaired surrogate escape in a member name, anywhere in the file and unknown members included, makes the file `malformed_json`; in a member's value it is that member's row error.
- The fingerprint's entry for a skipped row is exactly `[index, copyId if readable else null, "skipped", null, null, null, null, null, null, null]`.
- The file-level issue, when there is one, is listed first in `issues`, ahead of every row issue.
- A leading byte-order mark is stripped after the UTF-8 validity check, so a file with a valid mark and invalid bytes after it is `invalid_encoding`.

## Revision 4 (12/17/2026): An Account Marker Replaces The Derived Ids

At the group 6 approval the Repository Owner kept replace's deletions and the file's timestamps as built and rejected the per-owner derived ids: "the design flaw is serializing the internal id" (Owner Approval). They proposed instead that the file say which account it belongs to, "so it only is applied or looked at if the same account is in play on the export and import". Revision 4 adopts that marker (Decision 6, Global Constraints Account Marker). The web export writes a top-level `account` member, an opaque per-account value; an import into that account uses the file's copy ids as before; an import into any other account ignores them and creates every copy under a new id. The nine-id derived chain, its test vector, the derived half of `duplicate_copy_id`, and the planting analysis are gone. Nothing has shipped, so format version 1 changes in place rather than becoming version 2. Groups 2 to 6 are built, so the rework is a new group, 6R, between groups 6 and 7 (tasks). The phone change `add-ios-collection-portability` is still `planned` and adopts the marker in its own revision (Interfaces, Account Marker Contract For Change 4).

Revision 4 does not meet either of the owner's two statements to the letter. The owner chose on each on the Revision 4 approval page (task 1.9; Open Questions 19 and 20):

1. **The file still carries the internal id.** Each copy's `id` is `public.cards.id`, the stored row's primary key, because that is how your own backup finds your own copies again. The marker stops any other account from using it, but the id is still written into the file. The other choice is a separate per-account portable id column that the file carries instead; it is a schema change on the owner's real database, which the app never alters (`migrate` only creates a missing shape or verifies it), and on the phone's. Recommended: the database ids with the marker.
2. **A file with no marker is used by any account.** A file with no `account`, as an iPhone app that has never imported a web backup writes, has its ids used by whichever account imports it, as if it were that account's own, so the "same account" condition is not checked for it. The other choice treats such a file as another account's: every copy comes in under a new id, so every merge from an unbound phone into the web adds the phone's whole collection again. Recommended: like the same account (as designed).

The Repository Owner approved Revision 4 on 12/17/2026 with the recommended choice on both, and asked that the second be a choice in the import until accounts are supported on both sides (Owner Approval). Global Constraints, No-Account Choice, adds it: a web import of a file that names no account offers "match copies by ID" (the default, as designed) or "add every copy as new".

## Goals / Non-Goals

**Goals:**

- A format a reader can implement from the spec alone, with every member, type, limit, and outcome fixed.
- Fixtures both platforms run, whose expected outcomes live in data, not code.
- A web export that streams and a web import whose preview is exactly what apply writes.
- One import pipeline and one export pipeline on the server, each format a provider, and one Import And Export page in the browser (D-A, D-B).
- A ManaBox CSV export that Grimoire's own ManaBox import reads back to the same Magic copies, counted by print, finish, and condition (D-C).
- A change made while an export runs is saved at once, and the website tells the owner it is not in that export (Owner Approval, group 5; Decision 21).
- Round trips are lossless. Export, then replace into the same account after its collection changed, or into the same account on a restored or moved database (which keeps `users.id`), with the same catalog: a second export is byte-identical apart from `exported_at`. Into another account, the file's ids are not used (Decision 6): that account's export holds the same copies, every member equal apart from `id`, under new ids, with its own `account`.

**Non-Goals:**

- The phone's export and import (change 4), and any phone code.
- Sync, a change cursor, or a bearer import route; a native OAuth client.
- Deck export, binders, language, tags, or value history in the format.
- Product analytics events for import or export (the closed product event vocabulary does not change; the ManaBox import sends none today and still sends none).
- Changing the ManaBox CSV import's file rules, header matching, resolution, field mapping, issue codes, limits, fingerprint formula, diagnostics, or fixtures. Its routes, its apply request, and its preview's wire shape do change (Decision 15).
- A ManaBox CSV import that updates or deletes copies; it stays add-only.
- Exporting decks, or any file type beyond the two formats here.
- Encryption or compression of the file.

## Global Constraints

Every route, member, code, limit, and string the implementation needs is here. An implementer who finds the code differs from Context, or needs a value these tables do not give, stops and reports it.

### Format Version 1

A backup file is one UTF-8 JSON text (RFC 8259). A leading byte-order mark is stripped after the UTF-8 validity check (file-level check 2) and is otherwise ignored. Its top-level value is an object:

| Member | Type | Required | Rule |
| --- | --- | --- | --- |
| `format` | string | yes | exactly `grimoire-collection-backup` |
| `version` | integer | yes | `1`; Integer below |
| `exported_at` | string | yes | the export instant, `YYYY-MM-DDTHH:MM:SSZ` (Timestamp below); informational only |
| `source` | string | yes | the writer: `web` or `ios` from Grimoire's writers; a reader accepts any 1 to 32 characters of `a`–`z`, `0`–`9`, and `-` |
| `account` | string or null | no (absent means null) | the account marker (Account Marker below): a hyphenated UUID (exactly 36 characters, not trimmed, either case, read as lowercase), not the nil UUID; null means the file names no account |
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
- **Text:** a string value that holds U+0000 or an unpaired surrogate escape fails as its member's row error. An unpaired surrogate escape in a member name, anywhere in the file (unknown members included), makes the file `malformed_json`.
- **Duplicate member names** in any object make the file `malformed_json`. Names are compared after unescaping, code point by code point, so `"name"` and `"n\u0061me"` are duplicates and `"name"` and `"Name"` are not.
- **Nesting:** more than 64 nested arrays and objects, counting the top-level object as depth 1, make the file `malformed_json`, wherever the deep value is (an unknown member included).
- **Tokens** (`format`, `game`, `finish`, `condition`, and `source`'s characters) are compared exactly: case-sensitive, never trimmed. `"MTG"`, `" mtg"`, and `"Foil"` are not tokens.
- **Id order:** wherever this design sorts or orders by `id` (the writers' `copies`, the collection digest, the fingerprint's rows), it means ordinal order of the 36-character lowercase hyphenated text. PostgreSQL's `uuid` order equals it. Code sorts the lowercase strings with ordinal comparison, never by `Guid.ToByteArray()` bytes, whose first three fields are little-endian and so order differently.
- **Unknown members** at the top level or in a Copy are ignored, never an error.
- **No `quantity` member.** Each Copy is one physical copy.
- **Writers** (both platforms) write every top-level member, `account` included (null when the writer names no account), and every member of every Copy, nulls explicit, in the order of the tables, top-level members first, and `copies` sorted by `id` ascending in lowercase text order. The web writer's exact bytes are: `{"format":"grimoire-collection-backup","version":1,"exported_at":"…","source":"web","account":"<the owner's account marker>","copies":[` then a line feed, then each Copy as compact JSON with no spaces, separated by `,` and a line feed, then a line feed and `]}` and a final line feed. An empty collection writes `"copies":[` line feed `]}` line feed. Strings are escaped exactly as `Utf8JsonWriter` escapes them with `JavaScriptEncoder.UnsafeRelaxedJsonEscaping`, so most non-ASCII text is written as UTF-8; the golden `states/` files pin the bytes (task 2.4). Readers accept any valid JSON whitespace and order.

### Versioning

- `version` names the whole contract. A reader built for version N refuses a file whose `version` is an Integer above N with `newer_version`, and any other unsupported value (a string, a non-Integer number such as `2.0` or `1e1`, zero, a negative) with `unsupported_version`.
- Within version 1 a writer MAY add a member only when a version 1 reader that ignores it still restores the same copies (informational data). A new copy field that restore depends on, a new `game`, `finish`, or `condition` token, or a changed meaning MUST bump `version`. So a version 1 reader treats an unknown token as the row error, never as something to ignore.
- `account` changes which ids an import writes, so it is not informational, and a reader that ignored it would restore under the wrong ids. It is part of version 1 itself, not an added member: no backup has shipped, so Revision 4 amends version 1 in place, and every version 1 reader reads it.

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
| Issues listed in a preview | the first 1,000: the file-level issue first, then by row index and issue order; `issueCounts` has them all | `issuesTruncated` true |
| Change groups listed in a preview | the first 2,000, in Change Group order | `changesTruncated` true |

### File-Level Issues

Checked in this order; the first one found is the only file-level error reported, listed first in `issues`, and no row is evaluated after any of the first nine.

| Order | Code | When | Message |
| --- | --- | --- | --- |
| 1 | `file_too_large` | more than 67,108,864 bytes | The file is larger than 64 MiB. |
| 2 | `invalid_encoding` | not valid UTF-8 | The file is not UTF-8 text. |
| 3 | `malformed_json` | not one JSON value, trailing content, or a duplicate member name | The file is not valid JSON. |
| 4 | `unsupported_format` | top level not an object, or `format` absent or not `grimoire-collection-backup` | The file is not a Grimoire backup. |
| 5 | `newer_version` | `version` an integer above 1 | This backup was made by a newer version of Grimoire. Update Grimoire, then try again. |
| 6 | `unsupported_version` | `version` absent or any other non-1 value | This backup's version is not supported. |
| 7 | `invalid_document` | `exported_at`, `source`, or `copies` absent or invalid, or `account` present and neither null nor an account marker (a non-string, a string that is not a hyphenated UUID, or the nil UUID) | The backup is damaged: its header is incomplete or invalid. |
| 8 | `too_many_copies` | more than 100,000 copies | The backup has more than 100,000 copies. |
| 9 | `duplicate_copy_id` | two copies with valid ids that are equal ignoring case, whatever the file's account (details: the id of the first row in file order whose id another row shares) | The backup is damaged: two copies share one id. |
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
| `create` | the file is another account's, or names no account and is imported with `noAccountIds` `new` (every valid row), or the owner has no copy with the row's id (Account Marker for the id written) | same |
| `update` | the owner's copy with the row's id has a strictly earlier `updated_at` | the owner's copy with the row's id differs in any member, timestamps included |
| `unchanged` | equal `updated_at` (warning `same_time_differs` when other members differ) | every member equal |
| `kept_newer` | the owner's copy with the row's id has a later `updated_at` | never |
| `skipped` | a row error | never complete (`row_errors_block_replace`) |

A row of another account's file is never matched with a stored copy, so it is never `update`, `unchanged`, or `kept_newer`, and never warns `same_time_differs` or `print_link_removed`. Deletions, replace only: every copy of the owner whose id is not a row's restored copy id; for another account's file no row has one, so that is every copy of the owner. Members compare after normalization and print canonicalization, so the values compared are the values that would be written.

### Preview Fingerprint And Collection Digest

- **Source hash:** lowercase SHA-256 hex of the uploaded file bytes exactly as received (no normalization; the apply re-uploads the same bytes).
- **Collection digest:** lowercase SHA-256 hex of the UTF-8 compact JSON array `["grimoire-collection-digest-v1", [[id, game, name, set_code, collector_number, catalog_print_id, finish, condition, notes, inserted_at, updated_at], …]]` over every copy of the owner ordered by `id` (lowercase text order), timestamps as Timestamp strings, nulls as JSON null.
- **Fingerprint:** lowercase SHA-256 hex of the UTF-8 compact JSON array `["grimoire-collection-backup-preview-v1", mode, account, noAccountIds, sourceHash, collectionDigest, complete, rows, issues]`, where `noAccountIds` is the request's `use` or `new` (No-Account Choice), and `account` is the file's account match (`same`, `none`, or `other`, Account Marker) or null when the header was not read, its `version` is not 1, or its `account` is invalid, and `rows` is, per row in index order, `[index, copyId or null, action, restoredCopyId or null, printId or null, name, setCode, collectorNumber, finish, condition]` with the values that would be written (a `create` row's restored copy id is the row's id, or null for another account's file, whose ids are chosen at apply); a skipped row is exactly `[index, copyId if readable else null, "skipped", null, null, null, null, null, null, null]`. `issues` is every issue (not only the first 1,000) as `[severity, code, index or null]` in issue order: the file-level issue first when there is one, then row issues by row index and, within a row, in table order. Both arrays are written by `Utf8JsonWriter` with `JavaScriptEncoder.UnsafeRelaxedJsonEscaping` (so astral characters, U+2028, U+2029, and U+007F are `\u` escapes); only the web computes them. The fingerprint's label stays `-v1` though Revision 4 adds `account`: a fingerprint lives only from one preview to its apply and is never stored, so a deploy between the two answers stale, as any change does.

### Account Marker

Revision 4 (Decision 6). This replaces the earlier Copy Id Across Owners rule and its derived chain.

| Item | Value |
| --- | --- |
| Account marker of a web account | the UUID version 5 (RFC 9562) with namespace `b18ae0b3-dc1e-415b-9b80-6c821e63f661` and name the UTF-8 text of the account's `users.id`, lowercase hyphenated |
| Test vectors | `users.id` `00000000-0000-4000-8000-0000000000a1` gives `34c20e5a-40f3-57e0-a0e4-35661196b308`; `00000000-0000-4000-8000-0000000000b2` gives `3b1d2b13-2bd2-5ff1-a617-f0965d150e2c` |
| Written by | the web export, always: the exporting owner's marker, both transports alike. The iPhone app writes the marker it is bound to, or null (Interfaces, Account Marker Contract For Change 4) |
| Account match (the importing owner against the file) | `same`: `account` equals the owner's marker. `none`: `account` absent or null. `other`: any other valid marker |
| Ids, `same` and `none` | as before Revision 4, without the chain: a row finds the owner's copy with the row's id; a created row is inserted under the row's id; replace keeps the ids |
| Ids, `other` | the file's ids are neither looked up nor written: every valid row is `create`, its restored copy id null in the preview, and it is inserted under a fresh id. Merge never matches a stored copy, so merging the file again creates every copy again. Replace deletes every copy of the owner and creates every row |
| Fresh id | `Guid.NewGuid()`, a random version 4 UUID, the generator every web create already uses (`CollectionMutations.cs`, `CollectionImportWriter.cs`) |
| An insert that conflicts | every insert is `INSERT … ON CONFLICT (id) DO NOTHING RETURNING id` with the owner as `user_id`; a row the statement did not insert (another account holds that id) is inserted again under a fresh id, at most three times (as built), and a fourth failure is a defect that rolls the apply back. A conflict never fails the apply and never reads, updates, or deletes another account's row |
| What answers show | for the apply in which an insert conflicted, its preview, its apply answer, every Problem, and every log carry the same values as without the conflict, apart from time: the retry is one more insert round trip, so `1753`'s elapsed ms and the answer's latency can grow. A conflict can occur only for a `same` or `none` file, whose `create` row shows the row's id as its restored copy id; the copy is created either way, so `create` is still true, and no preview shows ids. Afterwards the conflict shows in two places: the importer's next export holds the fresh id, and a later preview of the same file plans that row `create` again (merge: instead of `unchanged`; replace: `create`, and the copy under the fresh id is one more `delete`), because the owner's copy is not under the row's id |
| Reported to the page | the preview's `grimoireBackup.document.account`: `same`, `none`, `other`, or null when the file's `version` is not 1 or its `account` is invalid (Preview Body) |
| No-account choice | the request's `noAccountIds`; with `new`, a `none` file's rows are planned and written as an `other` file's (No-Account Choice) |
| A client without accounts | the iPhone app carries the marker of the web account it follows (Interfaces, Account Marker Contract For Change 4) |

- **Never a secret, never in the clear.** The marker is a one-way hash of `users.id`, so a file never carries the account's internal id. It is not an authorization: anyone can write any marker into a file, but an import only ever writes into the importing session's own account, and a file that claims the importer's own marker with ids another account holds goes through the conflict path above. So a guessable marker gains nothing, and no server key is needed (Decision 6, Alternatives).
- **It moves with the account.** A database restored from a `pg_dump` backup, or moved to another server that way, keeps `users.id`, so the marker, and with it every earlier backup's ids, still matches. Signing up again on a fresh server makes a new `users.id`, so an old backup is `other` there: its copies come in under new ids, nothing is lost, and a replace on each side once makes the two match again (Risks). External identities linked to one `User` through any OIDC provider share that user's one marker.

### No-Account Choice

Revision 4, at the owner's approval (Owner Approval, Revision 4 approval): a web import of a file that names no account lets the owner choose how its ids are used.

| Item | Value |
| --- | --- |
| Request part | `noAccountIds` on `POST /app-api/collection/import/grimoire-backup/preview` and `/apply`: `use` (the default when the part is absent) or `new` (Import Requests for its validation answers) |
| Effect | only for a `none` file. With `use`, the file's ids are used, as designed. With `new`, every row is planned and written exactly as an `other` file's: every valid row `create` with a null restored copy id, inserted under a fresh id, merge never matching a stored copy, and replace deleting every copy of the owner. A `same` or `other` file plans the same with either value |
| What it does not change | the file's account match: `document.account`, the fingerprint's `account` element, and the events' `account` field stay `none` |
| Fingerprint | the value is its own element after `account`, for every backup preview, so changing it between preview and apply answers stale |
| Events | `1752` and `1753` gain `ids`: `new` for an `other` file and for a `none` file with `new`; `file` for a `same` file and for a `none` file with `use`; `unknown` on `1752` when `account` is `unknown` |
| Page | the choice shows only while the held preview's `document.account` is `none` (Frontend) |
| Phone | no such choice in change 4: a file with no marker reaches the phone mostly from an unbound phone, its own earlier export or another phone's, and less often as a web export whose marker was removed; the phone keeps its ids, and a held id is the phone's own copy, matched by id (Account Marker Contract For Change 4) |

### Import And Export Formats

Each format is one provider, registered once in the collection module (Decision 14). The pipelines and the routes take the format id from the path.

| Format id | Display name | Import modes (default first) | Files the import accepts | Export media type | Export file name |
| --- | --- | --- | --- | --- | --- |
| `manabox-csv` | ManaBox CSV | `add` | `.csv`, `text/csv` | `text/csv; charset=utf-8` | `grimoire-manabox-YYYY-MM-DD.csv` |
| `grimoire-backup` | Grimoire backup | `merge`, `replace` | `.grimoirebackup`, `.json`, `application/json`, `application/vnd.grimoire.collection-backup+json` | `application/vnd.grimoire.collection-backup+json` | `grimoire-YYYY-MM-DD.grimoirebackup` |

`YYYY-MM-DD` is the export instant's date in UTC. Both formats import and export; the browser's file control accepts exactly the "Files the import accepts" list, and the server decides what a file is from its content alone.

| Limit | `manabox-csv` | `grimoire-backup` |
| --- | --- | --- |
| File (larger answers a preview with `file_too_large`) | 2,097,152 bytes | 67,108,864 bytes |
| Request body, preview and apply alike (larger answers `413`) | 2,162,688 bytes | 67,174,400 bytes |
| Content | 10,000 rows, 25,000 copies (`too_many_rows`, `import_too_large`) | 100,000 copies (`too_many_copies`) |

### Routes

| Route | Auth And Pipeline | Success | Failures |
| --- | --- | --- | --- |
| `GET /api/v1/collection/export/{format}` | bearer, `ApiScope:cards:read`; the template outranks the `/api/v1/{**path}` fallback | `200`, the file streamed | `401`, `403` bearer envelopes; `503` `{"errors":{"detail":"The collection is unavailable. Run the migrate step."}}` |
| `GET /app-api/collection/export/{format}` | session, `AuthenticatedUser`; a safe method, so no request protection | `200`, the same bytes | Problem Details `401` `unauthenticated` (`503` `identity-unavailable` while the identity gate is closed), `503` `collection-unavailable` |
| `GET /app-api/collection/export/{format}/summary` | session, `AuthenticatedUser`; safe | `200` Export Summary | as the browser export |
| `POST /app-api/collection/import/{format}/preview` | session, request protection, collection gate, the format's body limit | `200` Preview (complete or not) | `401`, `409` `principal-changed`, `400` `antiforgery`, `400` `validation`, `413`, `503` |
| `POST /app-api/collection/import/{format}/apply` | session, request protection, collection gate, the format's body limit | `200` Applied | as preview, plus `409` `urn:grimoire:problem:collection-import-stale`, `409` `collection-conflict`, `422` `urn:grimoire:problem:collection-import-incomplete` with `preview` |

- **`{format}`:** a route constraint built from the provider registry (`collectionImportFormat` on the import routes, `collectionExportFormat` on the export routes) matches only a registered id. The constraint runs during routing, before any authorization, and the boundary fallbacks are anonymous (`Http/BoundaryFallbacks.cs`), so an unknown id matches no route and gets the fallback's `404` for any caller, anonymous included, as any unknown path does: the `/app-api/{**path}` Problem, or the `/api/v1/{**path}` envelope. That `404` reveals nothing an anonymous caller cannot already learn from the OpenAPI documents, which list the ids. The OpenAPI documents declare `format` as a path parameter whose schema is a string `enum` of the registered ids, so the generated browser types name them.
- **Removed:** `POST /app-api/collection/import/preview` and `POST /app-api/collection/import/apply`; after the move each answers the `/app-api/{**path}` fallback's `404`. Never built, so dropped from this plan: `GET /api/v1/collection/backup`, `GET /app-api/collection/backup`, and `POST /app-api/collection/backup/preview` and `/apply`.
- **Export headers:** `Content-Type` the format's export media type, `Content-Disposition: attachment; filename="<the format's export file name>"`, `Cache-Control: no-store`. No `ETag`.
- **Order of checks:** the format first, during routing (an unregistered id never reaches the route, so the fallback's `404` answers any caller), then scope or session, then request protection (POST), then the collection gate, then the format's body limit, then the request members, then the pipeline. The route's `RequestSizeLimit` metadata is the largest body limit of any registered format (67,174,400); the handler reads at most the requested format's limit and answers `413` past it.
- **Wire case:** camelCase members, snake_case tokens, as today's CSV import routes.

### Import Requests

Both POST routes take one `multipart/form-data` body:

| Part | Rule | Validation answer (`400`, key, message) |
| --- | --- | --- |
| `file` | exactly one file part; a part with an empty file name is a field, as a browser sends for no chosen file, and is not counted | none: `file` "Choose a ManaBox CSV export file." (`manabox-csv`) or "Choose a Grimoire backup file." (`grimoire-backup`); two or more: `file` "Upload one file at a time." |
| `mode` | exactly one of the format's modes | absent or blank: `mode` "can't be blank"; any other value: `mode` "is invalid" |
| `previewFingerprint` (apply only) | 64 lowercase hex characters | absent or blank: "can't be blank"; any other value: "is invalid" |
| `noAccountIds` (`grimoire-backup` only, preview and apply; Revision 4) | at most one part, `use` or `new`; absent means `use` | two or more parts, a blank part, or any other value: `noAccountIds` "is invalid"; any `noAccountIds` part on a `manabox-csv` request: `noAccountIds` "is invalid" |

The members' errors are collected together under the title "The collection import request is invalid." A file over the format's file limit but within its body limit answers a preview with `file_too_large`. A JSON body, as today's CSV apply sends, has no file part and answers `400` keyed by `file` (and `mode`, `previewFingerprint`).

### Preview Body

Every format answers one envelope. Exactly one format section is an object, the one `format` names; the other is null.

```json
{
  "format": "grimoire-backup",
  "mode": "merge",
  "complete": true,
  "previewFingerprint": "<64 hex>",
  "sourceHash": "<64 hex>",
  "manaBoxCsv": null,
  "grimoireBackup": {
    "document": { "version": 1, "exportedAt": "2026-12-08T12:00:00Z", "source": "ios", "account": "none", "copies": 3 },
    "totals": { "copiesRead": 3, "copiesToCreate": 1, "copiesToUpdate": 1, "copiesUnchanged": 1, "copiesKeptNewer": 0, "copiesSkipped": 0, "copiesToDelete": 0 },
    "issueCounts": [ { "severity": "warning", "code": "print_not_in_catalog", "count": 1 } ],
    "issues": [ { "severity": "warning", "code": "print_not_in_catalog", "index": 2, "copyId": "…", "message": "…", "details": {} } ],
    "issuesTruncated": false,
    "changes": [ { "action": "create", "game": "mtg", "name": "Lightning Bolt", "setCode": "STA", "collectorNumber": "105", "catalogPrintId": "…", "finish": "foil", "condition": "near_mint", "notes": null, "copies": 1 } ],
    "changesTruncated": false
  }
}
```

- **Envelope:** `format`, `mode`, `complete`, `previewFingerprint` (the backup design's former `fingerprint`, renamed to match the apply part), and `sourceHash` (each format's own hash rule: raw bytes for a backup, newline-normalized bytes for ManaBox CSV, as today).
- **`manaBoxCsv`:** `{ "totals": …, "rows": …, "issues": … }`, today's CSV preview members with today's shapes and values. `sourceText` is removed; `sourceHash`, `previewFingerprint`, and `complete` move to the envelope unchanged.
- **`grimoireBackup`:** as shown. `document` is null when a file-level issue of order 1 to 4 stopped the read; its `copies` is the array length when readable. Its `account` is the file's account match for the signed-in owner (Account Marker): `same`, `none`, or `other`; it is null when the file's `version` is not 1 (`newer_version` or `unsupported_version`, which stop the read before `account` is judged) or its `account` member is invalid (the file is then `invalid_document`); it never carries the marker itself, and the No-Account Choice does not change it. The OpenAPI document declares it a nullable string `enum` of the three tokens. `issueCounts` is ordered by severity (`error` first), then code.
- **Change groups** are the `create`, `update`, and `delete` copies grouped by action and the eight grouping fields, with the values written (for `delete`, the stored values); ordered by action (`create`, `update`, `delete`), then the collection's identity order key (`CollectionOrderingProductRule.CompareIdentity`, in memory; not the list's SQL order); groups that tie keep first-appearance order (rows, then deletions by id). Change groups are display-only and not in the fingerprint.
- **Applied body:** the same envelope without `mode`, `complete`, `previewFingerprint`, and `sourceHash`: `{"format": "manabox-csv", "manaBoxCsv": {"copiesAdded": 5, "groupsTouched": 2, "rowsSkipped": 1}, "grimoireBackup": null}`, or `{"format": "grimoire-backup", "manaBoxCsv": null, "grimoireBackup": {"copiesCreated": 1, "copiesUpdated": 1, "copiesDeleted": 0, "copiesUnchanged": 1, "copiesKeptNewer": 0, "copiesSkipped": 0}}`.
- **Observers:** a ManaBox CSV apply notifies once with the `Create` kind, as today. A backup apply that created, updated, or deleted at least one copy notifies the collection mutation observers once with the `Update` kind. A backup apply with nothing to write ends as done without committing (as the undo route does), notifies no observer, still logs `1753`, and answers the Applied body with zero created, updated, and deleted counts.

### Problems

Every format's apply uses the same two Problem types: `urn:grimoire:problem:collection-import-stale` (`409`) and `urn:grimoire:problem:collection-import-incomplete` (`422`, with the rebuilt Preview Body envelope as `preview`). The backup-only types the earlier plan named (`collection-backup-stale`, `collection-backup-incomplete`) are dropped (Decision 17). The stale title becomes "The preview is out of date. Preview the file again.", true for both formats (a ManaBox CSV preview does not cover the owner's collection, a backup preview does); each page shows its own stale message from the Frontend table, so the owner reads the cause that applies; the incomplete title stays "The collection import is incomplete."

### Field Mapping, Export

| Member | From `public.cards` |
| --- | --- |
| `id` | `id`, lowercase hyphenated |
| `game`, `name`, `finish`, `condition` | as stored |
| `set_code`, `collector_number`, `notes` | as stored, null kept |
| `catalog_print_id` | lowercase hyphenated, or null |
| `inserted_at`, `updated_at` | as stored (UTC, whole seconds), formatted as Timestamp |
| not exported | `user_id` (the importer is the owner) and `quantity` (each row is one copy) |

`exported_at` is the read transaction's start, truncated to whole seconds. `account` is the exporting owner's account marker, computed from `user_id` by the one-way rule in Account Marker; the `user_id` itself is never written. Every copy of the owner is exported, every game included, with no cap.

### Field Mapping, Import

| Stored column | Written value |
| --- | --- |
| `id` | the restored copy id (the row's id, which is also the matched stored copy's id), or a fresh random version 4 id for every row of another account's file or of a file naming no account imported with `noAccountIds` `new`, and for a `same` or `none` row whose insert conflicted (Account Marker) |
| `user_id` | the session user |
| `game` | the row's |
| `name`, `set_code`, `collector_number` | the print's canonical values when the print resolves, else the row's normalized values |
| `catalog_print_id` | the resolved print, else null |
| `finish`, `condition` | the row's |
| `notes` | the row's normalized value |
| `quantity` | 1 |
| `inserted_at`, `updated_at` | the row's, exactly |

### ManaBox CSV Export

- **Copies written:** every copy of the owner whose `game` is `mtg`, whose `catalog_print_id` is not null, whose `finish` is `nonfoil`, `foil`, or `etched`, and whose `condition` is one of the six. Every other copy is left out and counted once, under the first of these reasons that applies: `not_magic` (`game` other than `mtg`), `no_print` (no catalog print), `unknown_finish` (finish `unknown`), `unsupported_value` (a stored finish or condition outside the lists; the export never alters data).
- **Rows:** the written copies grouped by `catalog_print_id`, `name`, `set_code`, `collector_number`, `finish`, and `condition`; `Quantity` is the group's copy count. A group of more than 5,000 copies is written as consecutive rows of 5,000 and a last row of the rest, because the ManaBox import reads a quantity of at most 5,000. Notes are not written, so copies that differ only in their notes share a row. Rows are ordered by `name`, `set_code`, and `collector_number` (code-point order, which PostgreSQL's `"C"` collation gives and which equals .NET ordinal order for every character below U+E000, as every catalog value is; a null as the empty string, then, only to break that tie, a null before an empty string), then `catalog_print_id` (lowercase text), `finish`, and `condition` (ordinal tokens).
- **Header:** exactly the list export header the fixtures hold: `Name,Set code,Set name,Collector number,Foil,Rarity,Quantity,ManaBox ID,Scryfall ID,Purchase price,Misprint,Altered,Signed,Condition,Language,Proxy,Purchase price currency,Added`.

| Column | Value |
| --- | --- |
| `Name` | the stored name |
| `Set code` | the stored set code, empty when null |
| `Set name` | the print's catalog set name; empty when the catalog no longer holds the print |
| `Collector number` | the stored collector number, empty when null |
| `Foil` | `normal` for `nonfoil`, `foil`, `etched` |
| `Rarity` | the print's catalog rarity token as stored (`common`, `uncommon`, `rare`, `mythic`, `special`, `bonus`); empty when the print has none or the catalog no longer holds it |
| `Quantity` | the row's copy count in decimal |
| `ManaBox ID` | empty |
| `Scryfall ID` | `catalog_print_id`, lowercase hyphenated |
| `Purchase price` | empty |
| `Misprint`, `Altered`, `Signed` | `false` |
| `Condition` | the import's mapping inverted: `mint` as `mint`, `near_mint` as `near_mint`, `light_played` as `excellent`, `moderately_played` as `good`, `heavily_played` as `light_played`, `damaged` as `played` |
| `Language` | `en` (the catalog holds Scryfall `default_cards` prints) |
| `Proxy` | `false` |
| `Purchase price currency` | empty |
| `Added` | the group's earliest `inserted_at`, as a Timestamp |

- **Bytes:** UTF-8 with no byte-order mark; the header line first; each line ends with a line feed, the last included. A field is written inside double quotes, with each inner quote doubled, only when it holds `,`, `"`, a carriage return, or a line feed; nothing else is escaped, and no spreadsheet-formula prefix is added, because a prefix would change the value the importer reads (Risks). A collection with no written copy exports the header line alone, which Grimoire's ManaBox import answers with `empty_import`.
- **Set name and Rarity:** read through the Catalog contract `ICatalogPrintLookup.GetExportLabelsAsync(printIds, transaction, cancellationToken) → IReadOnlyDictionary<Guid, CatalogPrintExportLabels>`, where `CatalogPrintExportLabels(Guid Id, string SetName, string? Rarity)`. It reads the requested MTG Scryfall prints on the caller's transaction, in a bounded number of set-based queries independent of the count, without locks and without a readiness gate (a print it does not find has no labels, so its cells are empty); an empty request answers an empty map without a query. The export first counts the owner's copies by left-out reason (owner predicate; `1750` logs copies left out, which the stream alone cannot see), then reads the distinct `catalog_print_id` of the written copies (owner predicate), then the labels, then streams, all inside the one snapshot transaction and after the headers are sent (so a failure there aborts and logs `1751` like any other). A non-null `catalog_print_id` always names an existing print (`ON DELETE SET NULL`), so an absent label means a print that is not an MTG Scryfall print.
- **Snapshot and stream:** as the backup export (Decision 11): one read-only `REPEATABLE READ` transaction, one grouped `SELECT` over the owner's copies with the owner predicate read through a data reader in row order, a flush every 1,000 rows, the 60-second flush timeout, and an abort after the headers on any failure.
- **Read back:** importing the file into a collection on the same catalog adds, for every row, its count of copies with the same print, finish, and condition, and nothing else (no notes, timestamps, or copy ids); a copy whose stored finish its print no longer advertises (kept from before a catalog change) is written, and the import skips its row `finish_unavailable`, as for any ManaBox file (Open Question 11). The round trip holds for copies whose print still advertises their finish.

### Export Summary

`GET /app-api/collection/export/{format}/summary` answers from one read-only `REPEATABLE READ` transaction:

```json
{ "format": "manabox-csv", "copies": 120, "copiesIncluded": 100, "leftOut": [ { "reason": "not_magic", "copies": 12 }, { "reason": "no_print", "copies": 8 } ] }
```

`leftOut` lists only reasons with at least one copy, in the order of the ManaBox CSV Export reasons. `grimoire-backup` writes every copy, so its `copiesIncluded` equals `copies` and its `leftOut` is empty. The summary logs no event and carries no card content.

### Diagnostics

| Id | Name | Level | Fields |
| --- | --- | --- | --- |
| `1730`–`1732` | `CollectionImportPreviewed`, `CollectionImportApplied`, `CollectionImportRefused` | as today | unchanged: the ManaBox CSV provider logs exactly today's fields, with route token `collection_import` |
| `1750` | `CollectionExported` | Information | format, transport, copies written, copies left out, elapsed ms |
| `1751` | `CollectionExportAborted` | Warning | format, transport, reason (`database`, `write_timeout`, or `client_disconnected`), copies written, elapsed ms (a failure after the headers were sent) |
| `1752` | `CollectionBackupPreviewed` | Information | mode, account (`same`, `none`, `other`, or `unknown` when the header was not read, its `version` is not 1, or its `account` is invalid), ids (`file`, `new`, or `unknown`, No-Account Choice), complete, copies read, the seven totals, row issue codes with counts, file-level code, elapsed ms |
| `1753` | `CollectionBackupApplied` | Information | mode, account (`same`, `none`, or `other`), ids (`file` or `new`, No-Account Choice), the six applied counts, elapsed ms |
| `1754` | `CollectionBackupRefused` | Information | mode, outcome (`stale` or `incomplete`), reason (`preview_fingerprint` or `catalog_reference` for a stale apply; `incomplete` for an incomplete one) |

`1755`–`1759` stay reserved (Decision 19). Retries and exhausted retries reuse `1713` and `1714` with the kind token `import` (ManaBox CSV, as today) or `backup`. For a ManaBox CSV export, copies written is the sum of the written rows' quantities. The export summary logs nothing. No event carries a name, set code, collector number, note, card, copy, print, or owner id, an account marker, or file content; the account token is the match, never the marker. No event says whether an insert conflicted (Account Marker). No product analytics event is added or changed. The export-in-progress registry and header log nothing.

### Export In Progress Notice

The owner's group 5 decision (Owner Approval, item 4): a change made while an export of the owner's collection runs is saved at once and is not in that export's file, and the website says so in the tab that made the change (Decision 21).

| Item | Value |
| --- | --- |
| A running export | from the start of `CollectionExportPipeline.ExportAsync`, before its transaction begins, until the method returns: after the last flush, or after an abort for any reason, or after a failure before the headers. Per owner, for both transports and both formats. The summary route is not an export |
| Where it is held | `CollectionExportActivity` (`Internal/Portability/CollectionExportActivity.cs`), a singleton in the web process: a count of running exports per owner id under one lock, nothing in the database. `Begin(Guid ownerId) → IDisposable` adds one, and disposing the handle removes it once (a second dispose does nothing; the owner's entry is removed at zero); `IsRunning(Guid ownerId) → bool` |
| Response header | `X-Grimoire-Collection-Export-Running: true` |
| When it is sent | on a browser change route's success answer that changed at least one copy, when `IsRunning(owner)` is true at the moment the answer is built, which is after the change committed |
| When it is never sent | on any `/api/v1/**` answer, any refusal or failure, any `GET`, an import preview, an undo that removed no copy, or an import apply that changed nothing |

| Browser change route | Success answer that carries it |
| --- | --- |
| `POST /app-api/collection/cards` | `201` |
| `PATCH /app-api/collection/cards/{id}` | `200` |
| `DELETE /app-api/collection/cards/{id}` | `204` |
| `POST /app-api/collection/undo-add` | `200` with `removed_copies` above 0 |
| `POST /app-api/collection/import/{format}/apply` | `200` when `CollectionImportApplied.Changed` is true: every committed ManaBox CSV apply, and a backup apply that created, updated, or deleted a copy |

- **Server code:** `CollectionExportEndpoints.ExportRunningHeader` (the header name), `CollectionExportEndpoints.MarkChange(HttpContext context, Guid ownerId)` (adds the header when the owner's export runs), and `DeclaresExportRunningHeader(int status)` (the OpenAPI declaration) live in `Internal/Http/CollectionExportEndpoints.cs`. `CollectionEndpoints.Answer` calls `MarkChange` for the browser transport's created, updated, and deleted outcomes, `UndoAddAsync` when `Removed` is above 0, and `CollectionImportEndpoints.ApplyAsync` for an `Applied` outcome whose `Changed` is true. The pipeline takes `Begin` as its first step after the argument checks and disposes it in every path (`using`).
- **OpenAPI:** the application document declares the header on exactly the five success responses above, not required, its schema a string `enum` of `true`, with the description "Present, with the value true, when an export of the signed-in user's collection was running when this change was saved. The change is not in that export." The public document declares it nowhere.
- **Adapter:** `src/frontend/src/api/collection.ts` exports `collectionExportRunningHeader` (`'X-Grimoire-Collection-Export-Running'`) and `onCollectionExportRunning(listener: () => void): () => void` (the unsubscribe), both also exported through `src/frontend/src/api/index.ts`. `createCollectionCard`, `updateCollectionCard`, `deleteCollectionCard`, `undoCollectionAdd`, and `applyCollectionImport` call every listener once when their answer is `2xx` and its header is exactly `true`, before the outcome resolves; a listener that throws is ignored, as `client.ts` ignores its signal listeners. No other adapter function reads the header.
- **Warning tone:** `NoticeTone` in `src/frontend/src/shared/notices.ts` becomes `'success' | 'warning' | 'failure'`. A warning is never timed, so it stays until dismissed, replaced, or withdrawn, like a failure; the `timed` rule reads `tone === 'success' && action?.kind !== 'undo' && options.stays !== true`, unchanged in effect for the other two tones. `src/frontend/src/app/NoticeStack.vue` adds `.notice-card[data-tone="warning"] { border-inline-start-color: var(--warning); }` beside the failure rule; `--warning` and `--warning-text` already exist in the foundations block of `src/frontend/src/app/styles.css`, and `src/frontend/src/app/palette.test.ts` already checks their contrast in both schemes, so no token is added. The design system guide's Action Notices section names three tones.
- **Notice:** `src/frontend/src/shared/collectionExportNotice.ts` exports `collectionExportRunningKey` (`'collection-export-running'`), `collectionExportRunningText`, and `watchCollectionExportRunning(): () => void`, which subscribes to `onCollectionExportRunning` and, for each signal, waits for the next animation frame (`requestAnimationFrame`) and then for the end of that task (`setTimeout` with delay 0), then calls `notify({ tone: 'warning', key: collectionExportRunningKey, text: collectionExportRunningText })`; a signal while a raise is pending raises once. The returned function unsubscribes and cancels a pending raise (`cancelAnimationFrame`, `clearTimeout`). `src/frontend/src/app/AppShell.vue` calls it on mount and calls the returned function before unmount.
- **Text** (`collectionExportRunningText`): This change was saved, but it won't be in the export of your collection that is running now. Export again after that export finishes to include it.

### Frontend

- **Route:** `/cards/import-export`, name `collection-import-export`, lazy `CollectionImportExportView.vue` in the collection feature, meta `{ title: 'Import And Export', navSection: 'collection', requiresSession: true }`.
- **Old path:** the collection manifest keeps `{ path: '/cards/import', redirect: { name: 'collection-import-export', query: {}, hash: '' } }` (a bare named redirect would carry the old query and hash), with no name and no meta, so a bookmark or history entry lands on the new page; its query and hash are dropped. `/cards/backup` never shipped and gets no record. The page `CollectionImportView.vue` and the route name `collection-import` are removed.
- **Collection list:** the "Add cards" region's last tile, Import, becomes one Import And Export tile to `/cards/import-export`, with the title, lead, and body Open Question 7 settles (default candidate A). The region's link addresses are, in order: `/catalog/mtg/cards?acquisition_context=single_card`, `/catalog/mtg/cards?acquisition_context=pack`, `/cards/new?game=other&acquisition_context=manual`, `/cards/quick-add`, `/cards/import-export`. The empty-collection text becomes "Your collection is empty. Use Single-card add or Pack add to find a print in the MTG catalog, {tile title} to bring in a ManaBox export or a Grimoire backup, or Manual add for other games."
- **Home:** the "No Cards Yet" text becomes "Your collection is empty. Add cards from the catalog, or import a ManaBox export or a Grimoire backup.", and its "Import Cards" link goes to `/cards/import-export`. "Signed-In Home" still holds as written (it links to the import page), so it is not modified.
- **Collection section routes:** the routes whose meta names `navSection: 'collection'` are, sorted: `collection-card`, `collection-edit`, `collection-import-export`, `collection-new`, `collection-quick-add`.
- **Adapter** (`src/frontend/src/api/collection.ts`, exported through `src/frontend/src/api/index.ts`): the types `CollectionImportFormat` and `CollectionExportFormat` (the schema's `format` enums) and `CollectionImportPreview` and `CollectionImportApplied` (the envelopes); `previewCollectionImport(format, file, fileName, mode)` and `applyCollectionImport(format, file, fileName, mode, previewFingerprint)` (generated-client multipart calls); `collectionExportPath(format)` (the schema's path key `/app-api/collection/export/{format}` with the id filled in, rendered as the `href` of a plain `<a download>`, so the browser's own GET with the session cookie downloads the file and the page never holds it); `getCollectionExportSummary(format)`.
- **Problem kinds** (`src/frontend/src/api/problem.ts`, or `collectionProblem.ts` once split): `collection-import-stale` and `collection-import-incomplete` keep their names; the incomplete Problem's `preview` guard accepts the envelope (a known `format` whose section is an object and whose other section is null) and classifies anything else as unexpected.

| Place | String |
| --- | --- |
| Page heading | Import And Export |
| Page lede | Bring cards in from a file, or save your collection to one. |
| Import heading | Import From A File |
| Import text | Nothing changes until you select Save. |
| Import type legend | Import from |
| ManaBox import option, hint | ManaBox CSV; A collection, binder, or list export from ManaBox. Adds Magic copies and never changes the ones you have. |
| Backup import option, hint | Grimoire backup; A backup from Grimoire on the web or the iPhone app. Merges into your collection or replaces it. |
| ManaBox file label, hint | ManaBox CSV export; One .csv file of at most 2 MiB, exported from ManaBox. Choosing a file previews it. (today's) |
| Backup file label, hint | Grimoire backup file; One .grimoirebackup or .json file of at most 64 MiB. Choosing a file previews it. |
| ManaBox preview, refused, and save | today's `CollectionImportView.vue` strings below its lede, unchanged: "File Not Imported", "Import Preview Ready", "Import Needs Attention", "From {file}", the unsaved notes, the five totals, "Issues", the rows table and its pager, "Save", "Discard Preview", today's stale and imported messages |
| Mode legend (backup only) | How to restore |
| No-account choice legend (backup only, shown only while the held preview's `document.account` is `none`) | This backup doesn't name a Grimoire account |
| No-account choice, use (default) | Match copies by ID: copies you already have are matched, so importing it again doesn't duplicate them. Choose this for a backup from your own iPhone. |
| No-account choice, new | Add every copy as new: every copy in the backup is added as a new copy, even ones you already have. |
| Merge option | Merge: add new copies and update changed ones. Nothing is removed, so copies you deleted since the backup come back. |
| Replace option | Replace: make your collection match the backup exactly. Copies not in the backup are deleted. |
| Backup preview heading | Preview |
| Backup totals | `{n} copies in the backup`, `{n} to add`, `{n} to update`, `{n} unchanged`, `{n} newer here, kept`, `{n} skipped`, `{n} to delete` (counts of zero hidden, except the first) |
| Merge save | Merge Into Collection |
| Replace save | Replace Collection |
| Backup discard | Discard Preview |
| Another account's backup, merge (preview note) | This backup came from another Grimoire account, so its copies will be added as new copies. Merging it again will add them again. If it is your own backup from an older account, Replace makes your collection match it instead. |
| Another account's backup, replace (preview note) | This backup came from another Grimoire account, so its copies will be added as new copies`{, and every copy now in your collection will be deleted}`. (The braced clause only when `copiesToDelete` is above zero.) |
| Added as new, merge (preview note, `none` file with "Add every copy as new") | Every copy in this backup will be added as a new copy. Merging it again will add them again. |
| Added as new, replace (preview note) | Every copy in this backup will be added as a new copy`{, and every copy now in your collection will be deleted}`. (The braced clause only when `copiesToDelete` is above zero.) |
| Another account's backup from an iPhone (after either note, when `document.source` is `ios`) | To keep the iPhone in step with this account, replace the iPhone's collection with a backup exported here. |
| Replace dialog title | Replace your collection? |
| Replace dialog text | This deletes {n} copies that are not in the backup. It can't be undone. |
| Replace dialog text, another account's backup | `This deletes all {n} copies in your collection and adds the backup's copies as new copies. It can't be undone.` (`This deletes the 1 copy in your collection and adds the backup's copies as new copies. It can't be undone.`) |
| Replace dialog confirm | Delete {n} Copies And Replace |
| Another-account dialog title | Add copies from another account? |
| Another-account dialog text, merge | `This backup came from another Grimoire account. {n} of its copies will be added as new copies, and merging this backup again will add them again.` (`… 1 of its copies will be added as a new copy, and merging this backup again will add it again.`) |
| Another-account dialog text, replace | `This backup came from another Grimoire account. {n} of its copies will be added as new copies.` (`… 1 of its copies will be added as a new copy.`) |
| Another-account dialog confirm | Add {n} Copies (Add 1 Copy) |
| Backup stale | Your collection or the catalog changed since the preview. Choose the file again to see a fresh preview. |
| Saved (merge) | Backup merged: {created} added, {updated} updated. |
| Saved (replace) | Collection replaced: {created} added, {updated} updated, {deleted} deleted. |
| Backup refused heading | This File Can't Be Restored |
| Backup preview states | The refused state is a preview whose file-level issue is order 1 to 10 (no row was evaluated); it shows the heading above and that issue's `message`. A preview with a row evaluated is a preview, headed "Preview" whether or not it is complete; an incomplete one (`no_importable_copies`, `row_errors_block_replace`, or any `error`) shows no Save |
| Backup oversized file (`413`, or a file over 67,108,864 bytes checked before upload) | The file is larger than 64 MiB. |
| Spoken, preview ready (complete) | `Preview ready: {created} to add, {updated} to update, {deleted} to delete. Nothing has been saved.` (zero parts omitted, except the first; singular forms as the totals) |
| Spoken, preview incomplete | The backup needs attention. Nothing has been saved. |
| Spoken, refused | The file was not restored. Nothing has been saved. |
| Issue counts | one line per `issueCounts` entry, in order, under Issues: `{Error or Warning}: {code}, {n} copies` (`1 copy`) |
| Issue line | `{Error or Warning}: copy {index + 1}: {message}` with `{code}` after it in code style; a file-level issue (no `index`) omits `copy {index + 1}: ` |
| Change groups | a table under Changes, caption "Changes", columns Action, Card, Set, Number, Finish, Condition, Copies; Action is Add, Update, or Delete for `create`, `update`, `delete`; Card is `name`, Set is `setCode`, Number is `collectorNumber` (an empty cell for null); Finish and Condition use the collection's existing display labels; Copies is `copies` |
| Truncated issues | Showing the first 1,000 of {n} issues. |
| Truncated changes | Showing the first 2,000 changes. |
| Changes heading | Changes |
| Changes page | `Showing changes {first} to {last} of {n}.` (`{n}` is the listed groups) |
| Changes pager | Previous Changes, Next Changes (buttons in a group named "Change pages"; shown only when there is more than one page of 100) |
| Backup status, discard, and failures | the ManaBox page's own sentences, reused: "Reading the file…", "Saving the import…", "Preview discarded. Nothing was saved.", and its read-failure and save-failure messages |
| Singular forms not listed above | `1 not Magic card`, `1 copy that is not in the backup`, `Delete 1 Copy And Replace` |
| Issues heading | Issues |
| Export heading | Export To A File |
| Export type legend | Export as |
| Backup export option, hint | Grimoire backup; Every copy in your collection, with notes and dates. Restore it here or in the Grimoire iPhone app. |
| ManaBox export option, hint | ManaBox CSV; Magic copies with a catalog print, counted by print, finish, and condition. Notes are not included. |
| Summary loading | Counting your copies… |
| Summary | `{n} copies go into this file.` (`1 copy goes into this file.`) |
| Left out | `{n} copies are left out: {a} not Magic cards, {b} without a catalog print, {c} with an unknown finish, {d} with a value ManaBox CSV can't hold.` (parts of zero omitted, the rest joined by ", "; `1 copy is left out: …`) |
| Summary failed | The copy count could not be read just now. |
| Backup download | Download Backup |
| ManaBox download | Download ManaBox CSV |
| Back link | Back To Collection |

- **Import behavior:** "Import from" defaults to ManaBox CSV (Open Question 9). Changing it discards any held preview, empties the file control, and resets the mode to the format's default. The mode legend shows only for a format with more than one mode; ManaBox CSV sends `mode` `add`. Choosing a file previews it at once in the chosen mode; changing the mode while a backup preview is held previews the same file again at once. Save sends the held `File`, the mode, and the preview fingerprint. The replace dialog appears only when `copiesToDelete` is above zero. **Another account's backup asks first** (Owner Approval, Group 6R approval): when the held preview is complete and its `document.account` is `other`, Save never sends at once. With Replace and `copiesToDelete` above zero it opens the replace dialog with its another-account text; otherwise it opens the another-account dialog (the mode's text), whose `{n}` is the preview's `totals.copiesToCreate` (the "{n} to add" total). When that total is 0 and nothing would be deleted, nothing is added, so Save sends at once. A `none` file never opens the another-account dialog: with "Add every copy as new" the choice itself is the owner's pick, and only the replace dialog's own rule applies. The dialog is modal, named by its title, and Escape or Cancel closes it, returns focus to Save, and sends nothing; its confirm sends the apply. When the held preview is complete and its `grimoireBackup.document.account` is `other`, the preview shows the mode's another-account note as a plain paragraph above the totals (Replace's with its deletion clause only when `copiesToDelete` is above zero), followed in the same paragraph by the iPhone sentence when `document.source` is exactly `ios`, and the replace dialog uses its another-account text; `same`, `none`, and null show no another-account note, and neither does the file-refused state or an incomplete preview, which cannot be saved. **No-account choice:** while the held preview's `document.account` is `none`, a fieldset with the choice's legend and its two radio options sits directly below the mode fieldset ("How to restore"), "Match copies by ID" selected by default; changing it previews the same file again at once, as changing the mode does; choosing another file or changing Import from resets it to "Match copies by ID", and changing the mode keeps it. Every backup preview and apply sends `noAccountIds` (`use` unless the owner chose "Add every copy as new"). With "Add every copy as new" chosen and a complete preview, the preview shows the mode's added-as-new note in the same place as the another-account note, and the replace dialog uses the another-account text. A held preview registers unsaved work; choosing another file discards it. Success notifies and returns to `/cards`.
- **Export behavior:** "Export as" defaults to Grimoire backup. Choosing a format fetches its summary and points the download link at that format; the link works while the summary loads or fails. A collection-unavailable answer renders the collection-unavailable state for the page.
- **Export in progress notice:** on every page, not only this one, a change whose answer carries the export-running header raises one warning action notice with the text in Global Constraints, Export In Progress Notice, after the change's own outcome; the change's own notice, announcement, refetch, and navigation do not change (Decision 21).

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

### 6. An Account Marker Decides Whether A File's Copy Ids Are Used (Revision 4)

This Decision replaces the earlier "Another Owner's Copy Id Gets A Per-Owner Derived Id", which the Repository Owner rejected at the group 6 approval on 12/17/2026 (Owner Approval). Exact values are in Global Constraints, Account Marker.

**The problem.** A copy id is the stored row's primary key, and the file carries it so that importing your own backup again finds the same copies: merge updates them, replace keeps them, and nothing duplicates. But ids are unique across every account, so another account's file can name ids that account still holds. The derived ids answered that by rewriting the id per importing owner, which then needed a nine-id chain, a planting analysis, and a test vector both platforms compute, all to keep an id meaningful in an account it never belonged to. The owner named the flaw: the internal id was being serialized and then reused outside its own account.

**The rule.** An id means something only inside the account that wrote it, so the file says which account that is, and an import uses the ids only there. The web export writes the exporting account's marker. Importing into that account (`same`) uses the ids exactly as before, without any chain. Importing into another account (`other`) ignores them: every copy is created under a fresh id, so the importing account gets every copy and never needs to know which ids exist elsewhere. A file with no marker (`none`) is one the iPhone app wrote while it followed no account. Its ids are usually ids the phone made, but an unbound phone can also hold ids from another phone's file or from a web export whose marker was removed, which a web account may hold; it is treated as `same`, and such an id takes the conflict path below.

**Where this falls short of the owner's words.** Two relaxations, each an owner choice on the Revision 4 approval page (Revision 4; Open Questions 19 and 20). First, the file still serializes the internal id: every copy's `id` is `public.cards.id`, and the marker only decides who may use it; carrying a separate per-account portable id instead needs a schema change on the owner's real database and the phone's (Alternatives). Second, a `none` file's ids are used by whichever account imports it, so for it the "same account" condition is assumed, not checked; treating it as `other` instead would make every merge from an unbound phone duplicate (Alternatives). The design recommends both as written.

**Merge and replace of another account's file.** Merge adds every copy as a new copy, so merging the same file twice adds them twice. That is the honest outcome when nothing in the file identifies the importer's copies, and the preview says so before Save (Frontend, the another-account notes), and Save asks first (Frontend, the another-account dialog). Replace makes the collection equal the file in every member but `id`: it deletes every copy of the owner and creates every copy of the file. Matching an `other` file's rows to stored copies by content instead would guess, and two equal copies (same print, finish, condition, notes, and dates) cannot be told apart.

**A conflict on insert.** A `same` or `none` file can still name an id another account holds: a hand-made file that claims the importer's marker, the same phone file imported into two accounts, or a phone bound to one account that merged a file with no marker which another account had already imported. The insert's `ON CONFLICT (id) DO NOTHING` skips that row and the write inserts it again under a fresh id. The apply never fails on it, never touches another account's row, and answers exactly as if no id were held; the preview's `create` is still true, because a copy is created, and no preview names the id. Two things show it afterwards: the importer's next export holds the copy under a new id, which tells someone who already holds the old id (they imported it from the file) that some account holds it too; and a later preview of the same file plans that row `create` again, not `unchanged` (with replace, also one more `delete`). Copy ids are random version 4 UUIDs, so nobody learns an id they did not have. Such a copy is created again by each later merge of the same file. Time also differs slightly: the retry is one more insert round trip. This is the derived chain's residual disclosure without the chain; it is part of group 6R's human approval.

**A choice for a file with no marker.** At the approval the owner kept `none` as the same account and asked that the other treatment be a choice in the import until accounts are supported on both sides. The web import page offers it for a `none` file only (No-Account Choice): "match copies by ID" by default, or "add every copy as new", which plans the file as `other` without changing its reported match. The phone does not offer it.

**The marker is a hint, not a key.** Anyone can type any marker into a file, and that is harmless: an import writes only into the importing session's own account, a claim of another account's marker makes the file `other` (fresh ids), and a claim of the importer's own marker makes it `same`, where a held id takes the conflict path. So the marker can be a plain UUID version 5 of `users.id`: it does not show the internal id, it needs no secret, it is the same for every OIDC identity linked to the user, and it survives a database restore or a move to another server, which keep `users.id`.

**The iPhone app has no account.** It keeps the marker of the web backup it last restored or first merged, writes it on export, and gives a merged file from a different account fresh ids, so a phone export carries only ids its account can use. Its preview says before Save when an apply will bind it to an account, move it to another, or unbind it (Interfaces, Account Marker Contract For Change 4).

**Removed by this Decision:** `CollectionBackupIds` and its nine-id chain, the `derivedChain` test vector in `cases.json`, the derived half of `duplicate_copy_id` and its planner check, the derived-chain lookup in merge, and the planting precondition (that owner ids never reach another account), which nothing now depends on.

**Alternatives:**

- *Per-owner derived ids* (the built group 6): rejected by the owner; they reuse an internal id outside its account and needed the chain and planting analysis to stay safe.
- *A keyed marker* (an HMAC of `users.id` under a server secret): hides nothing more that matters, since the marker is no secret (above), and a database restored onto a server with a new secret, or a server whose secret was lost, would make every earlier backup `other`. It also adds a secret to keep.
- *A portable copy id column* (a second, file-only id on `public.cards` and on the phone's `copies`; the owner's choice in Open Question 19): it stops serializing the internal id, which meets the owner's first statement to the letter. But it is a table and shape change on both platforms, on a database the app never alters (`migrate` creates or verifies a shape, so the owner's real database would need a hand-run change), a second identity to keep in step through every create, edit, and import, and another account importing the file would still collide on it and need this same marker or a rewrite rule. Recommended against: the marker keeps the internal id from being used outside its account with no schema change.
- *Always fresh ids*, even for your own file: every repeat merge duplicates, and replace could never report `unchanged`, so restoring your own backup would churn every id.
- *Refusing another account's file:* the approved plan keeps a round trip into another account (Goals), an owner who signs up again could not bring their copies over, and refusing would say nothing the page's note cannot say better.
- *The marker inside `source`* (`web:<marker>`): `source` is informational and free-form for other writers; mixing a rule-bearing value into it would make readers parse it. A member of its own is clearer.
- *Treating a file with no marker as another account's* (the owner's choice in Open Question 20): it checks the "same account" condition for every file, but every merge from an unbound phone into the web would add the phone's whole collection again, and phone-to-web is the common direction. Not the default; the owner chose (a) and asked for it as a choice per import, which the No-Account Choice gives.

### 7. Merge Is Last-Writer-Wins On `updated_at`; Ties Keep The Stored Copy

Strictly later wins. On a tie the stored copy stays, because the two sides cannot both be "the" latest edit and keeping what is there writes nothing. A tie with different fields warns `same_time_differs`, so the owner can see it. Merge never deletes, and a skipped row in merge mode is only skipped.

### 8. Replace Requires A Fully Valid File And Writes Exactly

Replace deletes what the file lacks, so a skipped row would turn into a deleted copy. Any row error therefore blocks replace (`row_errors_block_replace`). An empty file is a valid replace: it deletes every copy, after the confirmation dialog names how many. Replace compares every member, timestamps included, so replacing twice with the same file answers all `unchanged` the second time, with two exceptions (Decision 6): a row whose insert conflicted was written under a fresh id, so the second replace creates it again and deletes the first; and another account's file never matches stored copies, so each replace with it deletes every copy and creates every row again.

### 9. The Preview Covers The Owner's Collection Too

The CSV fingerprint covers the file and the catalog, because the CSV import only adds. A backup's actions depend on the stored copies, so the fingerprint adds a digest of every copy of the owner. Any change between preview and apply, an edit in another tab or a quick add included, makes the apply stale, and the owner previews again. Rebuilding is cheap and the apply already rebuilds under the owner's lock.

**Alternatives:** digest only the matched copies (misses a new copy that replace would delete); no digest (the owner could approve one set of deletions and get another).

### 10. The Apply Re-Uploads The File; The Preview Lists Groups, Not Rows

Today's CSV apply sends the decoded text back as a JSON string, which would nearly double a 64 MiB backup once escaped. Every apply now sends the same file again as a multipart part, so one format's preview and apply share one body limit (Decision 15 moves the CSV apply onto this shape). The backup preview lists change groups (capped at 2,000) and the first 1,000 issues instead of every row, because 100,000 rows of JSON would be tens of megabytes in the browser; the fingerprint still covers every row. The ManaBox preview keeps listing every row, as today; its 10,000-row limit keeps that small.

### 11. The Export Streams From One Snapshot

The export pipeline reads in one read-only `REPEATABLE READ` transaction, in the format's order, through a data reader, writing to the response body and flushing every 1,000 copies (backup) or rows (ManaBox CSV), so memory stays flat apart from the ManaBox CSV export's map of set names and rarities, one small entry per distinct print (at most 100,000). Every check (the format during routing, then scope or session, then the gate) runs before the headers are sent. A failure after that aborts the connection and logs `1751`; the client gets a truncated file, which every backup reader refuses as `malformed_json`, never a short but valid backup. A truncated CSV can end on a whole line and so read as a shorter file; the aborted connection is the only signal, and the browser reports the download as failed (Risks). Both transports call one pipeline and send identical bytes.

**Write timeout.** The export holds a pooled connection and a `REPEATABLE READ` snapshot for the whole download, so a stalled client must not hold them. Each flush to the response has a 60-second timeout (a linked cancellation token over the request's abort token). When it fires, or when the client disconnects, the export stops reading, the transaction is rolled back, the connection returns to the pool, the response is aborted, and `1751` logs reason `write_timeout` or `client_disconnected`. A 100,000-copy backup is about 32 MB, so a client that reads at all finishes long before any flush waits a minute.

The program's brief lists change 2's export as "web export (API and UI)", and the coordinator's brief for this change asked for a versioned, scope-guarded route. My own reason for a bearer route: the documented `/api/v1` surface is the way a script or the API documentation page reads the collection, and a whole-collection read there costs one route on a pipeline the browser needs anyway. The owner kept it (Open Question 5) and, on 12/16/2026, asked for it per format (D-B), so it is `GET /api/v1/collection/export/{format}` and serves ManaBox CSV too. No client uses it yet. A bearer import is not added; it belongs to later sync work.

**Alternatives:** buffer then send (64 MiB per request); a background job and a download link (more moving parts for a local app).

### 12. Build After `collection-lookup-quick-add`, On One Branch

That change owns the Collection feature, its tests, and the collection frontend while `building`, and this change edits all three. This change is claimed only after that one archives. Two deltas here are written against that change's text: the MODIFIED "Collection Experience" starts from its MODIFIED text, and the MODIFIED "Exact Add Undo" modifies its ADDED requirement. Task 1.4 refreshed both from the synced main specs before the claim. Groups 2 to 12 are built in order on `change/add-collection-backup-format/a`. The planned `clone-migrated-test-databases` change owns `tests/Grimoire.Server.IntegrationTests/Accounts/BearerPolicyTests.cs`, which task 5.4 edits: if that change is `building` when this change's revised write set is applied, this change waits for it to archive (or for it to release the path), because `pnpm change:claim` refuses a path another building change owns. The planned `add-ios-collection-portability` change owns `tests/Fixtures/collection/manabox/**` and three test files under `tests/Grimoire.Server.IntegrationTests/Collection/Import/`, which this change owns from Revision 1; it already builds after this change archives, so the claim never sees both building.

### 13. Where The Code Goes

| Path (under `src/backend/Grimoire.Server/Features/Collection/`) | Holds |
| --- | --- |
| `Internal/Portability/CollectionFormatProviders.cs` | the provider contracts (`ICollectionImportProvider`, `ICollectionExportProvider`), the records they pass, and the registry that lists them by format id |
| `Internal/Portability/CollectionFormatRouteConstraints.cs` | the `collectionImportFormat` and `collectionExportFormat` route constraints, built from the registry |
| `Internal/Portability/CollectionImportPipeline.cs` | preview and apply for every format: the read-only preview transaction, the collection mutation, the print hold, stale before incomplete, the provider's write, commit or done |
| `Internal/Portability/CollectionExportPipeline.cs` | export and summary for every format: the snapshot, the stream, the flush timeout, abort, and `1750`/`1751` |
| `Internal/Import/**` | today's ManaBox CSV parser, resolver, preview builder, fingerprint, writer, and records, unchanged in behavior; `CollectionImportService.cs` is replaced by `ManaBoxCsvImportProvider.cs` and the pipeline, and the parser's source-text overload is removed |
| `Internal/Import/ManaBoxCsvImportProvider.cs` | the ManaBox CSV import provider over the code above |
| `Internal/Portability/ManaBoxCsv/ManaBoxCsvExportProvider.cs` | the ManaBox CSV export provider: the grouped read, row splitting, left-out reasons, and the summary |
| `Internal/Portability/ManaBoxCsv/ManaBoxCsvWriter.cs` | the CSV bytes: header, quoting, the inverted condition mapping |
| `Internal/Backup/CollectionBackupFormat.cs` | the format constants, tokens, limits, codes, messages, and the Timestamp parser and formatter |
| `Internal/Backup/CollectionBackupReader.cs` | bytes to a read document: file-level checks 1 to 9 (the `account` member as read, absent, null, a marker, or invalid) and row validation and normalization; pure |
| `Internal/Backup/CollectionBackupPlanner.cs` | a read document, the resolved prints, the owner's copies, the owner id, the mode, and the clock to a plan: the account match, actions, restored copy ids, warnings, deletions, totals, change groups, checks 10 to 12; pure |
| `Internal/Backup/CollectionBackupAccount.cs` | the account marker (UUID version 5 of `users.id`) and the account match (Revision 4; replaces `CollectionBackupIds.cs`, the derived ids) |
| `Internal/Backup/CollectionBackupFingerprint.cs` | source hash, collection digest, fingerprint |
| `Internal/Backup/CollectionBackupRecords.cs` | the records the above pass |
| `Internal/Backup/CollectionBackupExportWriter.cs` | the streaming writer and its exact bytes |
| `Internal/Backup/CollectionBackupStore.cs` | the owner's copy read (for the digest, planning, and export) and the apply's set-based delete, update, and insert statements in batches of 1,000 |
| `Internal/Backup/GrimoireBackupImportProvider.cs` and `GrimoireBackupExportProvider.cs` | the two providers over the code above |
| `Internal/Http/CollectionImportEndpoints.cs` | the two import routes, for every format |
| `Internal/Http/CollectionImportBodies.cs` | the multipart reader for `file`, `mode`, and `previewFingerprint`, at the format's limit; `ReadAsync` stays for the undo route |
| `Internal/Http/CollectionImportRepresentations.cs` | the preview and applied envelopes and the `manaBoxCsv` section |
| `Internal/Http/CollectionBackupRepresentations.cs` | the `grimoireBackup` section |
| `Internal/Http/CollectionExportEndpoints.cs` | the bearer export, the browser export, and the summary |
| `Internal/Http/CollectionExportRepresentations.cs` | the summary body |

`Backup` and `Portability` are the collection's internal areas in `tests/Grimoire.Server.Tests/ArchitectureBoundaryTests.cs` (`Backup` landed with group 2). The reader and planner are pure so the `cases.json` runner can drive them without a database, then the same cases run again through PostgreSQL.

### 14. One Pipeline Per Direction, A Provider Per Format

The owner asked for import and export "via adapters or providers" on the server too (D-B). Everything that must be the same for every format lives in two pipelines, and each format supplies only what differs.

**The import provider contract:**

| Member | `manabox-csv` | `grimoire-backup` |
| --- | --- | --- |
| Format id, display name | `manabox-csv`, ManaBox CSV | `grimoire-backup`, Grimoire backup |
| Accepted file types (extensions and media types) | Import And Export Formats | Import And Export Formats |
| File limit, body limit | 2,097,152; 2,162,688 | 67,108,864; 67,174,400 |
| Modes, default | `add`; `add` | `merge`, `replace`; `merge` |
| Mutation kind and retry kind token | `Create`, `import` | `Update`, `backup` |
| Plan (bytes, mode, owner, clock, transaction) | today's parse, resolve, and preview build | read, resolve, owner copies, plan, fingerprint |
| Plan result | complete, fingerprint, source hash, the print ids to hold, the wire section | the same |
| Write (plan, context, owner, clock) | today's insert of the importable rows' copies | delete, update, insert under the row's id (`same`, `none`) or a fresh id (`other`), a conflicting insert again under a fresh id; nothing to write answers done |
| Applied section and observer rule | `copiesAdded`, `groupsTouched`, `rowsSkipped`; always notify `Create` | the six counts; notify `Update` only when a copy changed |
| Diagnostics | `1730`–`1732`, as today | `1752`–`1754` |

**Shared by the import pipeline:** the format route constraint, matched during routing; the session policy and request protection; the collection gate; the format's body limit and the `413`; one multipart reader and the validation of `file`, `mode`, and `previewFingerprint`; the preview's read-only `REPEATABLE READ` transaction; the apply as one collection mutation through `CollectionMutationRunner` under the owner's lock, with the provider's mutation kind and kind token; the rebuild, the hold of every planned print through `ICatalogImportResolver.LockReferencesAsync` in ascending id order (a missing print answers stale with reason `catalog_reference`), the fingerprint compare (stale, reason `preview_fingerprint`), then completeness (incomplete), all before any write; the deadlock retry and conflict; the Problem types; and the envelope.

**The export provider contract:** format id, display name, media type, file name pattern, the snapshot read (given the snapshot transaction; it may run reads before the first row, as the ManaBox CSV export's label read does, and then yields rows in the format's order through a data reader), the writer (header, each item, trailer), the flush unit, and the summary (copies, included, left out by reason). **Shared by the export pipeline:** the bearer scope or session, the format route constraint, the gate before any byte, the read-only `REPEATABLE READ` snapshot, the headers, the flush cadence and 60-second flush timeout, the abort with `1751`, and `1750`.

**Alternatives:** a separate service and route set per format, as the earlier plan had (two copies of the gate, limit, stale, and stream logic, and a third copy for the ManaBox export); one generic file sniffer with no format in the path (the owner asked to pick a format, and a backup renamed `.csv` would surprise the importer).

### 15. The ManaBox CSV Import Moves Onto The Pipeline

The CSV import becomes the `manabox-csv` import provider. What it reads, resolves, maps, refuses, warns, counts, fingerprints, writes, and logs stays exactly as today. What changes, all on the wire:

- **Routes:** `POST /app-api/collection/import/manabox-csv/preview` and `/apply` replace `POST /app-api/collection/import/preview` and `/apply`, which answer the fallback's `404` afterwards. No compatibility route: the app's own frontend is the only caller and moves in the same group (D-B).
- **Apply request:** multipart `file`, `mode` (`add`), and `previewFingerprint`, replacing JSON `{sourceText, previewFingerprint}`. The apply re-uploads the same bytes, so the newline-normalized source hash and the fingerprint are the same values a preview gave. Its body limit falls from 4,718,592 to 2,162,688 bytes, the preview's, because nothing is escaped any more. A JSON apply body answers `400` keyed by `file`.
- **Preview body:** the envelope, with today's `totals`, `rows`, and `issues` under `manaBoxCsv`; `sourceText` is gone (the page holds the `File` instead), and `sourceHash`, `previewFingerprint`, and `complete` move to the envelope.
- **Applied body:** today's three counts under `manaBoxCsv` in the envelope.
- **Stale title:** "The preview is out of date. Preview the file again." (Decision 17). The ManaBox page keeps showing today's own stale message.

The move is one group (4), with the old page switched to the new adapter in the same group so `pnpm validate` stays green, and a human approval before it merges, because it moves authenticated routes and changes a request shape.

**Alternatives:** keep the CSV import's own routes beside the pipeline (two shapes for one job, which D-B rejects); keep a JSON apply for CSV only (two apply shapes in one pipeline).

### 16. Format Ids In The Path, Constrained By The Registry

The routes carry the format as a path segment, as the owner asked (D-B). A route constraint built from the registry matches only registered ids, so an unknown id is an unknown path and gets the same fallback `404` as any other, with no new not-found code path, and a format appears in the routes the moment its provider is registered. The OpenAPI documents describe `format` as a string `enum`, so the generated browser types and the API documentation page name the ids. The ids are the file types' plain names, kebab case like every other path segment: `manabox-csv` and `grimoire-backup`.

**Alternatives:** a literal route per format (twice the OpenAPI operations and probes for the same handler); a `format` query parameter (the owner's example used the path; a query value is easier to drop by accident); an in-handler `404` (a second not-found answer to keep consistent).

### 17. One Pair Of Problem Types For Every Import

The pipeline judges stale and incomplete the same way for every format, so one pair of types serves all: today's `collection-import-stale` and `collection-import-incomplete`. Keeping today's names means the CSV import's Problems, the browser's Problem kinds, and the OpenAPI Problem keys keep their names, and the backup adds none. The incomplete Problem's `preview` is the envelope, so the page reads `format` to render it. The stale title names no cause, because the causes differ by format: a backup preview also covers the owner's collection (Decision 9), a ManaBox CSV preview does not; each page's own stale message names its causes (Open Question 13).

**Alternatives:** a pair per format (`collection-backup-stale` and `-incomplete`, as the earlier plan had: more Problem kinds for one outcome); generic new names such as `collection-transfer-stale` (renames today's types for no gain).

### 18. ManaBox CSV Export: What It Holds And Leaves Out

ManaBox CSV describes Magic prints by Scryfall id, finish, and condition, with a quantity, so only copies it can describe are written: Magic copies with a catalog print and a finish and condition the import maps back. Writing a non-Magic copy or a print-less copy would give the import a row it skips, and writing an `unknown` finish as `normal` would change the copy on the way back. The page shows how many copies are left out and why before the download, from the summary route, so nothing disappears silently; the Grimoire backup is the lossless choice and the page says so.

The columns are the list export header the fixtures hold, so the file has ManaBox's shape as far as this repository knows it, and Grimoire's importer reads every column it needs. The condition is the import's mapping inverted, so each of the six conditions comes back as itself; `light_played` is written as ManaBox's `excellent`, because ManaBox's grades are Cardmarket's (as `ManaBoxFieldMapping.cs` records). Quantities split at 5,000 because the import refuses more on one row. `Added` is the group's earliest add, which is what ManaBox's own column means for a group. Set name and Rarity come from the catalog through one added Catalog contract read, so the file matches ManaBox's own export as closely as Grimoire's data allows (owner decision D-E); columns Grimoire has no value for are empty.

**Alternatives:** write every copy and let the import skip the rest (silent loss on the way back); a Grimoire-only CSV shape (ManaBox could not read it); leave Set name and Rarity empty (no Catalog contract change, but a file less like ManaBox's own, which the owner's maximum-compatibility rule rejects).

### 19. Export Events Are Pipeline Events

`1750` and `1751` were planned as backup export events. The export is now one pipeline, so they become `CollectionExported` and `CollectionExportAborted` with a `format` field and a copies-left-out count, and the ManaBox CSV export needs no event of its own. The ManaBox CSV import keeps `1730`–`1732` unchanged, so its events and the operations guide's rows stay true. The backup import keeps `1752`–`1754`. `1755`–`1759` stay reserved for a later provider's import events.

**Alternatives:** `1755` and `1756` for a ManaBox CSV export copy of `1750` and `1751` (two events for one outcome); generic import events replacing `1730`–`1732` (renames shipped events for no gain).

### 20. One Page At `/cards/import-export`

The page lives at `/cards/import-export`, named `collection-import-export`, titled Import And Export, because it does both and its address should say so. `/cards/import` redirects there, which costs one route record and keeps bookmarks, history, and any old link working; `/cards/backup` never shipped, so it gets nothing. The page has two sections, Import From A File and Export To A File, each with a file type choice; the format's differences are options inside its section (D-A): ManaBox CSV import has no mode choice, the backup import offers Merge and Replace, and each export shows what its file will hold. The ManaBox preview, rows table, and strings move from today's page unchanged, so the owner sees the same import they know once ManaBox CSV is chosen. The list's Import tile becomes the one Import And Export tile; the planned Backup And Restore tile is not added.

**Alternatives:** keep `/cards/import` as the page's address (no redirect, but the address names half the page); two pages (what D-A replaces); tabs per direction (hides one direction behind a click for no saving on a short page).

### 21. Changes During An Export Go Through, And The Website Says They Are Not In It

The owner decided on 12/16/2026 (Owner Approval, group 5) that an export holds the collection as of its snapshot, that changes made meanwhile are saved at once and never blocked, and that the website warns when a change is made while an export runs. The owner left the mechanics to us (D-E); this Decision settles them, biased to the smallest mechanism that misses no change. Exact names and strings are in Global Constraints, Export In Progress Notice.

**The server knows; the page does not.** A browser export is a plain download link, so no page learns when it ends. The export pipeline does: it registers the owner's export in `CollectionExportActivity` before it begins its transaction and removes it when `ExportAsync` returns, however it ends. Every change goes through `CollectionMutationRunner` behind one of five browser change routes; each route checks the registry after the change committed and, when the owner has a running export and the change changed at least one copy, adds one response header. The adapter sees the header and the shell shows one notice, in whichever tab made the change. That includes the tab that started the download: the server cannot tell tabs apart (one session cookie), and the warning is as true there.

**Registered before the snapshot, so no change is missed.** A `REPEATABLE READ` snapshot is taken at the transaction's first query, which runs after the headers are sent. Registering before the transaction begins means every change whose commit the snapshot does not hold, answered while the export runs, carries the header. The cost is a short window, from the registration to that first query (beginning the transaction, `SET TRANSACTION READ ONLY`, sending the headers), in which a change can be warned about and still be in the file; the notice errs toward warning. Registering at the first row instead would let a change committed between the snapshot and the registration go unwarned, the case the owner asked us to cover.

**It ends when the file is fixed.** The export stops counting once its last bytes are flushed or it aborts. A later change is not in that file either, but no export is running then, and the notice speaks of a running export.

**One process.** The registry lives in memory in the web process. The web runs as exactly one instance (`docs/architecture.md`, Local Topology: every stack command refuses a `web` that declares more than one replica, because playtest sessions live in its memory, and only `web` hosts that store), and every owner change (through the browser and bearer routes) and every export runs in it. The worker never changes a copy on an owner's behalf; its catalog replacement can clear `cards.catalog_print_id` through `ON DELETE SET NULL`, which is not an owner change and which no browser answer reports (Risks). If the web ever runs more than one instance, the registry has to move into the database (Risks).

**Every export counts; only browser changes are told.** A bearer export by a script holds a snapshot exactly as a browser one does, so it counts. The summary route is not an export. Only browser change answers carry the header: scripts changing cards through `/api/v1/cards` need nothing (owner decision 1), and the public contract does not change.

**One notice for every change.** Adding (the card form, Add One, Quick Add, and the add-print dialog all create through `POST /app-api/collection/cards`), editing, deleting, Undo, and an import apply of either format answer through the five routes, so one header and one notice cover all of them. An import apply during an export gets the same notice, not a second wording: it is a change like any other, and the import page's own saved message already says what it did. A change that changed nothing (an Undo that removed no copy, a backup apply with nothing to write) gets no notice. The change's own outcome, notice, announcement, refetch, and navigation stay as they are.

**Where, how long, and how it is heard.** The notice is an action notice in the shell's stack (design system, Action Notices), because the change that raises it may redirect (the card form returns to `/cards`) and the stack outlives the view. It uses a new third notice tone, `warning`, because the owner asked for a warning: the change did save, so `failure` would be wrong, and a plain `success` would not read as a warning. The palette already has `--warning` (the re-identification banner uses it, and the palette test checks its contrast), so the tone adds a stripe rule and no token; the `frontend-design-system` delta lets a notice have three tones and makes a warning stay until dismissed, like a failure, so it cannot fade before it is read. It carries the key `collection-export-running`, so further changes during the export replace it instead of stacking copies. `notify()` speaks it once through the shell's polite live region. A call site that raises its own notice in the same task as the answer (Add One does) would overwrite the warning in the live region before it renders, and a browser can merge live region changes made within one frame, so the notice module raises it no sooner than the next animation frame and then after that task: the change's own notice is rendered and painted first, and the warning, which begins "This change was saved", follows. A call site that refetches before its notice speaks after the warning. Both notices stay visible either way.

**A header, not a body member.** The delete answers `204` with no body, and the create, update, and undo bodies are typed schemas the frontend already guards; one optional header covers the five answers alike and changes no body. The application document declares it, so the generated contract stays complete.

**Tests.** The registry's timing runs through the real pipeline against PostgreSQL with a recording, stallable response stream, which also proves that a change commits during an export without waiting and is absent from that export's bytes (owner decision 2). Each route's header runs through the in-memory host (cards and undo) and through the whole host over PostgreSQL (both import formats). The registry's timing runs for both transport tokens, and the export transport tests pin that both export routes call the one registered pipeline, so a bearer export counts as a browser one does. The adapter, the warning tone, the notice module, and the shell run in Vitest. No browser journey holds a real export open: that would need either a test-only stall hook in the release build or a collection large enough to fill the socket buffers, and both are worse than the deterministic server and Vitest tests. The accessibility matrix instead adds one fresh-user test, since its stored-session rows are read-only and share a fixture owner: a new user deletes their own card, and `page.route` adds the header to that real delete answer, so axe and the keyboard checks cover the warning notice.

**Write set.** Revision 3 needs these paths the claimed write set does not hold, which task 1.8 claims on `main` before group 9 starts (group 6's part touches only claimed paths). Shared, as existing files other changes may also edit: `docs/design/design-system.md`, `src/frontend/src/app/AppShell.vue`, `src/frontend/src/app/NoticeStack.test.ts`, `src/frontend/src/app/NoticeStack.vue`, `src/frontend/src/shared/notices.test.ts`, and `src/frontend/src/shared/notices.ts`. Owned and new: `src/frontend/src/app/collectionExportNotice.test.ts`, `src/frontend/src/shared/collectionExportNotice.ts`, and `src/frontend/src/shared/collectionExportNotice.test.ts`. Every other file the work touches is already claimed: `Internal/Portability/**` (the registry and the pipeline), `Internal/Http/CollectionExportEndpoints.cs` and `CollectionImportEndpoints.cs` (owned), `Internal/Http/CollectionEndpoints.cs` and `Internal/CollectionModule.cs` (shared), `tests/Grimoire.Server.IntegrationTests/Collection/Portability/**` and `Collection/Backup/**` (owned; the backup export tests construct the pipeline), `tests/Grimoire.Server.IntegrationTests/Collection/CollectionTransportTestHost.cs` and `CollectionTransportDoubles.cs`, the two OpenAPI documents and `src/frontend/src/api/generated/schema.ts`, `src/frontend/src/api/collection.ts`, `collection.test.ts`, and `index.ts`, `src/frontend/e2e/accessibility-matrix.e2e.ts`, and `docs/architecture.md` (shared).

**Alternatives:** block changes while an export runs, or make them wait on the owner's lock (the owner chose not to block); a registry in the database, such as a shared advisory lock or a `pg_stat_activity` lookup on every change (it would work across processes, but adds a query to every change of a one-process app); an export status route every page polls (traffic on every page, and still a race); a body member (the delete has no body); a `BroadcastChannel` from the exporting tab (that tab never learns when the download ends, and a script's export never reaches it); warning only tabs other than the exporting one (the server cannot tell tabs apart); a `success` notice raised with `stays` (the owner asked for a warning, and the palette's warning color already exists); the warning appended to each call site's own notice (six call sites to keep in step, easy to miss Undo or an import).

## Interfaces

### Produced For Changes 3 And 4

- **The format:** "Format Version 1", "Versioning", "File Identity", and "Limits" above, and the `collection-portability` spec, which is normative.
- **Import rules the phone applies:** the row errors and warnings, the row actions, merge and replace, the field mapping, and the account marker rule for a client without accounts (below). The phone does not apply the web's insert-conflict path (it has one owner, so no other account holds an id), the fingerprint, or `catalog_not_synced` (its catalog always ships); the `cases.json` `platforms` field marks those cases `web` only.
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
        "fileIssueDetails": null,
        "rows": [ { "index": 0, "action": "create", "restoredCopyId": "…", "issues": [] } ],
        "totals": { "copiesRead": 1, "copiesToCreate": 1, "copiesToUpdate": 0, "copiesUnchanged": 0, "copiesKeptNewer": 0, "copiesSkipped": 0, "copiesToDelete": 0 },
        "after": "states/minimal.grimoirebackup",
        "otherOwnerAfter": null
      }
    }
  ]
}
```

- `catalog` is `catalog.json` or `none` (an unready catalog, `web` only).
- `expect.ios`, when present, is an object whose members replace the same-named members of `expect` on the phone (`rows`, `totals`, `after`, or any other); a phone runner reads `expect` with those members replaced, and the web ignores it. Every `print_not_in_catalog` case carries it, and any other `ios` case may (Revision 4's account cases do, `after` optional there): the phone keeps the unresolved id (Interfaces, keep unresolved print links), so its `after` names a phone state file, `states/<case>.ios.grimoirebackup`, holding the copy with the id as written; the merge case over a stored linked copy also replaces `rows`, because the phone keeps the id and so raises no `print_link_removed`. Phone state files are written with `source` `ios` and are not web golden files.
- `accountMarkers` (header member, beside `owner`; Revision 4 removes `derivedChain`): `{"owner": "34c20e5a-40f3-57e0-a0e4-35661196b308", "otherOwner": "3b1d2b13-2bd2-5ff1-a617-f0965d150e2c"}`, the account markers of `owner` and `otherOwner` (Account Marker's test vectors), checked by the web's `CollectionBackupAccount` test. The phone never computes a marker; its runner binds the phone as the case's `iosBoundBefore` says before each `ios` case.
- `iosBoundBefore` (case member, optional, phone only): the phone's binding before the case, the token `"unbound"`, `"owner"`, or `"otherOwner"` (the `accountMarkers` member of that name), never JSON null; absent means `"owner"`. `expect.ios.boundAfter` (optional, phone only): the binding after the apply, in the same tokens; absent means unchanged. `boundAfter` is the one `expect.ios` member with no `expect` counterpart. The web ignores both and checks only that each is absent or one of the three tokens. A case whose `platforms` is `["ios"]` alone is a phone-only case; its `expect` is the phone's outcome, and the web's runners skip it.
- Markers in the fixture files: every web `states/` file carries `account` `accountMarkers.owner`, except `states/other-owner-holds.grimoirebackup` and `states/cross-account-export.grimoirebackup`, which are the other owner's collection and export and carry `accountMarkers.otherOwner`; phone state files carry `accountMarkers.owner`. `valid/merge-actions.grimoirebackup`, `valid/replace-actions.grimoirebackup`, and `valid/conflicting-id-same-account.grimoirebackup` carry `accountMarkers.owner` and `valid/other-account.grimoirebackup` `accountMarkers.otherOwner`; `valid/account-uppercase.grimoirebackup` carries `accountMarkers.owner` in upper case; every other `valid/` and `invalid/` file has no `account` member, except the `invalid/account-*` files.
- `noAccountIds` (case member, optional, web only, Revision 4): `"use"` or `"new"`, sent as the request's `noAccountIds`; absent means `"use"`. A case marked `ios` never carries it.
- `expect.freshIds` (optional, default false): true when the apply writes some copies under fresh ids (another account's file, or an insert conflict). The runner then compares the owner's copies after apply with `after` this way: a stored copy whose id is in `after` equals that copy, every member; the other stored copies, without `id`, equal the rest of `after`, without `id`, as multisets; and each of their ids is a version 4 UUID that is neither a row id of the file nor an id in `before`. `after` files list such copies under ids that no copy of the owner holds after the apply: the file's own when the apply leaves none of the owner's copies under them (as in `states/other-account-replaced.grimoirebackup`), else placeholder ids (as in `states/other-account-merged.grimoirebackup`).
- `rows[].issues` lists codes in issue order; `rows[].details`, present when any of the row's issues has details, maps an issue code to that issue's details object (`identity_from_catalog` `fields`, `print_link_removed` `storedPrintId`); `duplicate_copy_id` is a file-level issue, so its `copyId` is in `fileIssueDetails`, never in a row; `fileIssue` is a code or null; `fileIssueDetails` is the file-level issue's details object or null (`{"copyId": "…"}` for `duplicate_copy_id`, which every `duplicate_copy_id` case carries; null for every other code and when there is no file-level issue).
- `rows[].restoredCopyId` is the planner's restored copy id: for `create` it is the row's id for a `same` or `none` file, because the preview never sees another owner's copies, and null for every row of an `other` file. On the phone the same holds with the phone's own match: a `create` row's restored copy id is null when the file names an account other than the one `iosBoundBefore` binds the phone to, so `ios-unbound-merge-binds` keeps the row ids. The id actually written (a fresh id after a conflict, or for an `other` file) shows only through `after` and `expect.freshIds`.
- `after` is compared copy by copy, every member, ignoring `exported_at`, `source`, and `account` (with `expect.freshIds`, as that item says); it is null when the case is incomplete (nothing is written).
- `file` may instead be `{"generate": "<rule>"}` for the two cases too large to commit: `too-many-copies` (100,001 copies of the minimal copy, ids `00000000-0000-4000-8000-` followed by the 12-digit zero-padded index plus one) and `file-too-large` (the minimal file followed by spaces to 67,108,865 bytes).

`states/escapes.grimoirebackup` is a web golden file with one copy whose `name` and `notes` hold every class the writer escapes or must not escape: the control characters U+0001–U+001F (U+0000 is invalid in a backup), which take the short forms `\b`, `\t`, `\n`, `\f`, and `\r` or a `\u00XX` escape, then U+007F, `"`, `\`, `<`, `>`, `&`, `'`, `+`, `` ` ``, U+2028, U+2029, a non-ASCII BMP character, and an astral character (as the writer emits it, a surrogate-pair escape or UTF-8). U+0009–U+000D, U+2028, and U+2029 sit inside the text, never at either end, because the reader trims them there. Its bytes are whatever `Utf8JsonWriter` with `UnsafeRelaxedJsonEscaping` writes, pinned by task 2.4; a merge-into-empty case restores it.

The committed case list, at least: merge into empty; every finish and condition; the null print and non-MTG copies; notes with 255 code points including a line feed, a quote, a backslash, and a character outside the Basic Multilingual Plane; the stored-only `unknown` finish; an empty backup in merge (`no_importable_copies`) and replace (deletes all); unknown members ignored; absent nullable members; uppercase ids normalized; `print_not_in_catalog`; `identity_from_catalog`; `finish_not_offered`; `future_timestamp`; every row error in one file (merge skips them; replace refuses); merge `update`, `unchanged`, `kept_newer`, and `same_time_differs`; replace with update, unchanged, and deletions; replace twice is all unchanged; `catalog_not_synced` (`web`); and one case per file-level code. Revision 4 replaces the derived-id cases (`other-owner-id`, `other-owner-repeat-merge`, `duplicate-copy-id-derived`) with these, and adds two phone-only cases; each `ios` run binds the phone as `iosBoundBefore` says (`owner` unless the case states otherwise):

| Case | Platforms | File, mode, before | Expect |
| --- | --- | --- | --- |
| `conflicting-id` | `web` | `valid/conflicting-id.grimoirebackup` (renamed from `valid/other-owner.grimoirebackup`; no marker; one copy, id `11111111-1111-4111-8111-111111111111`), merge, empty; `otherOwnerBefore` `states/other-owner-holds.grimoirebackup` (that id) | `create`, restored copy id the row's id; `after` `states/conflicting-id-after.grimoirebackup` (the copy as restored, under the row's id), `freshIds` true; the other owner unchanged |
| `conflicting-id-repeat-merge` | `web` | the same file, merge, `states/conflicting-id-reassigned.grimoirebackup` (that copy under `22222222-2222-4222-8222-222222222222`); the other owner as above | `create` again; `after` `states/conflicting-id-twice.grimoirebackup` (both copies), `freshIds` true |
| `same-account-conflicting-id` | `web` | `valid/conflicting-id-same-account.grimoirebackup` (the same copy with the owner's marker), merge, empty; the other owner as above | as `conflicting-id` |
| `account-uppercase` | `web`, `ios` | `valid/account-uppercase.grimoirebackup` (the minimal copy, `account` the owner's marker in upper case), merge, empty | as `merge-into-empty`: `same` |
| `account-other-merge` | `web`, `ios` | `valid/other-account.grimoirebackup` (other owner's marker; row 0 has id `0a7e0001-0000-4000-8000-000000000001`, which the owner also holds with different notes; row 1 id `0a7e0001-0000-4000-8000-000000000002`, which nobody holds), merge, `states/other-account-before.grimoirebackup` (the owner's `0a7e0001…0001` copy and one more, `0a7e0001-0000-4000-8000-000000000003`) | both rows `create`, restored copy ids null; the owner's two copies untouched; `after` `states/other-account-merged.grimoirebackup`: the owner's two copies under their ids, and the file's two under the placeholders `0a7e0001-0000-4000-8000-0000000000f1` and `0a7e0001-0000-4000-8000-0000000000f2`, which no copy holds; `freshIds` true. `expect.ios.boundAfter` `"owner"` |
| `account-other-replace` | `web`, `ios` | the same file, replace, the same before | web: both rows `create` (null ids), 2 to delete; `after` `states/other-account-replaced.grimoirebackup` (the file's two copies under the file's ids), `freshIds` true. `expect.ios`: the phone replaces by id, so row 0 `update` (restored id `0a7e0001…0001`), row 1 `create` (its id), 1 to delete, the same `after` with `freshIds` false, `boundAfter` `"otherOwner"` (a replace moves the phone) |
| `ios-unbound-merge-binds` | `ios` | `valid/other-account.grimoirebackup`, merge, empty, `iosBoundBefore` `"unbound"` | both rows `create` under their own ids (an unbound phone's `same`); `after` `states/other-account-replaced.grimoirebackup`; `expect.ios.boundAfter` `"otherOwner"` |
| `ios-replace-no-account-unbinds` | `ios` | `valid/minimal.grimoirebackup` (no marker), replace, empty, `iosBoundBefore` `"owner"` | as `merge-into-empty`; `after` `states/minimal.grimoirebackup`; `expect.ios.boundAfter` `"unbound"` |
| `cross-account-round-trip` | `web` | as built, with `states/cross-account-export.grimoirebackup` now carrying the other owner's marker | every row `create` with a null restored id, 1 to delete; `after` `states/cross-account-export.grimoirebackup`, `freshIds` true; `states/cross-account-after.grimoirebackup` is deleted |
| `no-account-as-new` | `web` | `valid/minimal.grimoirebackup` (no marker), merge, `states/minimal.grimoirebackup` (the owner holds that copy), `noAccountIds` `"new"` | row 0 `create` with a null restored copy id; `after` `states/minimal-added-as-new.grimoirebackup` (the copy under its id and again under the placeholder `00000000-0000-4000-8000-0000000000f1`, which no copy holds), `freshIds` true |
| `account-not-uuid`, `account-nil`, `account-number` | `web`, `ios` | `invalid/account-not-uuid.grimoirebackup` (`"account":"34c20e5a"`), `invalid/account-nil.grimoirebackup` (the nil UUID), `invalid/account-number.grimoirebackup` (`"account":1`), merge, empty | `invalid_document` |

`valid/duplicate-copy-id-derived.grimoirebackup` and `states/other-owner-derived.grimoirebackup` are deleted. Every other case keeps its expected outcome: a file with the owner's marker or none plans exactly as before Revision 4.

- **The API:** `GET /api/v1/collection/export/grimoire-backup` (bearer, `cards:read`) for future sync and API clients. The phone does not call the web in its first version.
- **Unaffected by the 12/16/2026 revision:** the format, the fixtures, the import rules, and everything above. The web's provider pipeline, routes, and page are web-only; whether the phone offers ManaBox CSV import or export is change 4's decision.

### Account Marker Contract For Change 4

Revision 4 (Decision 6). The phone has no account, so it carries the marker of the web account it follows. This change builds no phone code, so its `collection-portability` delta holds only the web's half of the marker, and these rules become normative for the phone through an `ios-application` requirement, "Phone Backup Account Binding", that change 4 adds to its own delta, the way "Phone Backup Keeps Unresolved Print Links" carries the phone's print-link rule that the Restore Rules point to:

| Item | Rule |
| --- | --- |
| Bound marker | at most one, in `user.sqlite`'s `app_state` table (migration `0002_app_state`, already built) under the key `backup_account`, the lowercase marker text; no row means the phone is unbound. No migration is needed |
| Export | writes `"account":"<bound marker>"` after `source`, or `"account":null` while unbound |
| Safety backup | a replace's safety backup (change 4 Decision 8) carries the binding as it stood before the apply, `null` while unbound. The binding row is written after the safety backup is verified, in the same write transaction, so restoring the safety backup with a replace returns the phone to the earlier account, or unbinds it if it was unbound |
| Account match | `same`: the file's marker equals the bound marker, or the phone is unbound and the file has a marker. `none`: the file has no marker. `other`: the file has a marker and the phone is bound to a different one |
| Merge | `same` and `none`: by id, as today's phone plan. `other`: every valid row is `create` under a fresh random version 4 id, its target id null in the plan; the binding does not change |
| Replace | by id, whatever the marker: the phone's collection becomes the file, ids included |
| Binding after a committed apply | a committed merge of a marked file into an unbound phone binds it to that marker. A committed replace sets the binding to the file's marker, or unbinds the phone when the file has none, even when no copy changed. Nothing else changes it. A merge that would add or update nothing is never applied, because change 4's Merge action is disabled then, so it binds nothing. The binding is written in the apply's own write transaction, so a stale or failed apply changes nothing |
| Stale check | the plan includes the account match, so a binding change between preview and apply makes the rebuilt plan differ and the apply stale |
| No-account choice | none on the phone: the web's No-Account Choice is web-only, and a file with no marker keeps its ids on the phone, whether it is the phone's own earlier export, another phone's, or a web export whose marker was removed |
| Preview | before Save, the preview MUST say when the apply will bind an unbound phone to the file's account (from then on the phone's exports carry that account's marker, and a merge from any other account adds its copies as new), when a replace will move the phone to a different account, and when a replace with a file naming no account will unbind it; it also says when a merge adds every copy as new (`other`). The replace confirmation states the move or unbind again. The strings are change 4's |

Why replace rebinds and merge does not: a replace makes the phone a copy of that account's collection, so its ids are that account's from then on (an owner who moves to a new account replaces the phone once). A merge from a second account only adds copies, and fresh ids keep them usable by the account the phone already follows, so a phone export never carries ids that its account cannot use.

What change 4 must adopt, in its own revision before its claim (it is `planned`, 1 of 51 tasks, so nothing is built):

- **Proposal:** its backup bullet.
- **Design:** Decision 4 (the writer writes `account` after `source`; a round trip matches byte for byte apart from `exported_at`, `source`, and, while the phone is unbound, `account`); Decision 6 (the account match in the plan); Decision 7 ("there is no derived id" becomes the rules above); Decision 8 (the safety backup carries the binding before the apply, and the binding row is written after the safety backup is verified); Decision 13 (still no migration, but the change now keeps one `app_state` key, `backup_account`); the Context sentence on what the phone does not apply; the file-level order (`duplicate_copy_id` is ids equal ignoring case; `invalid_document` includes an invalid `account`, with the message "The backup is damaged: its header is incomplete or invalid."); and the Screens strings for the Preview row, the replace confirmation included.
- **`ios-application` delta:** a new requirement "Phone Backup Account Binding" holding the rows of this table, with scenarios: an export carries the bound marker, or null while unbound; an unbound phone's first merge of a marked file binds it, and its preview said so before Save; a merge from a second account adds its copies under new ids and keeps the binding; a replace follows the file's account, and its confirmation said so; a replace with a file naming no account unbinds the phone; a replace that moves the phone to another account, followed by a replace with its safety backup, returns the phone to the earlier account. Also "Phone Backup Import Preview" ("SHALL NOT apply derived copy ids" becomes this rule), the export requirement (the marker), and "Safety Backup Before Replace" (the safety backup's `account` is the binding before the apply).
- **Tasks:** 4.1 (`derivedChain` is gone; the loader reads `iosBoundBefore` and `expect.ios.boundAfter` as the tokens `"unbound"`, `"owner"`, and `"otherOwner"`, absent meaning `"owner"` before and unchanged after; the runner binds the phone as `iosBoundBefore` says before each `ios` case, honors `expect.freshIds`, and checks `boundAfter`); 4.3 (the target id is the row id for `same` and `none` files and null for every row of an `other` file); 5.1 (the writer test binds the phone to each state file's own `account` before writing it, so the bytes compare); 6.4 (the safety backup's `account` equals the binding before the apply, and a failed safety backup leaves the binding as it was); 12.2 (the web export used on the owner's iPhone comes from the owner's own account on the `grimoire-app` stack, never the disposable `grimoire-validate` stack, because merging or replacing with it binds the owner's real phone to that account); 12.3 (its closing sentence: a different web account's file would be `other`, so its copies would come in under new ids, and replacing the simulator with it would move the simulator to that account); and tests for each binding transition and each Preview string.

Until it adopts them, change 4's planned text contradicts this change, and the cross-change review of change 4's revision checks the list.

### Group 2 Produces

The fixture folder above, complete, and `CollectionBackupContractTests` proving `schema.json`'s member lists, enums, and limits equal `CollectionBackupFormat`'s constants.

### Group 3 Produces

`CollectionBackupReader.Read(ReadOnlySpan<byte>) → CollectionBackupDocument` (file-level checks 1 to 9, the case-insensitive half of 9 only; it takes no owner), `CollectionBackupPlanner.Plan(document, mode, catalogReady, prints, ownerCopies, ownerId, now) → CollectionBackupPlan` (the derived-chain half of check 9, then checks 10 to 12, then rows), `CollectionBackupFingerprint`, and `CollectionBackupIds.Derive(ownerId, copyId)` and `DeriveChain(ownerId, copyId)` (nine ids), driven by `cases.json`. (Built; group 6R replaces the derived ids and the planner's derived half.)

### Group 4 Produces

The provider registry, the route constraints, `CollectionImportPipeline` (preview and apply for any import provider), `ManaBoxCsvImportProvider`, the import routes `POST /app-api/collection/import/{format}/preview` and `/apply` with `manabox-csv` registered, the envelope, and today's import page switched to them.

### Group 5 Produces

`CollectionExportPipeline` (export and summary), `GrimoireBackupExportProvider` with the writer and the owner copy read, `GET /api/v1/collection/export/{format}`, `GET /app-api/collection/export/{format}`, and `GET /app-api/collection/export/{format}/summary` with `grimoire-backup` registered, and diagnostics `1750` and `1751`.

### Group 6 Produces

`GrimoireBackupImportProvider` with the store's apply statements, `grimoire-backup` registered on the import routes, and diagnostics `1752`–`1754`. Also (Revision 3, Decision 21): `CollectionExportActivity` and its registration in `CollectionExportPipeline.ExportAsync`; the header `X-Grimoire-Collection-Export-Running: true` on the five browser change answers while an export of the owner runs; and its declaration in the application document.

### Group 6R Produces

Revision 4 (Decision 6), on the built groups 2, 3, 3.0, 5, and 6:

- `Internal/Backup/CollectionBackupAccount.cs`: `NamespaceId`, `Marker(Guid ownerId) → Guid`, and `Match(CollectionBackupHeader? header, Guid ownerId) → CollectionBackupAccountMatch?` (`Same`, `None`, `Other`; null when the header was not read, its `version` is not 1, or its `account` is invalid), with the tokens `same`, `none`, and `other` in `CollectionBackupTokens`. `CollectionBackupIds.cs` and `CollectionBackupIdsTests.cs` are deleted.
- `CollectionBackupFormat`: the member `account` in `DocumentMembers` (after `source`) and not in `RequiredDocumentMembers`; the marker's parse (the copy id rule); the `invalid_document` message "The backup is damaged: its header is incomplete or invalid." (was "…its header is incomplete.").
- `CollectionBackupReader` and `CollectionBackupRecords`: the header's account as read (absent or null, a marker, or invalid, which is `invalid_document`); no other reader change.
- `CollectionBackupPlanner`: the plan's `Account` match; `other` rows `create` with a null restored copy id and no lookup; lookup by the row's id only; `FirstIdInAnotherChain` and the chains removed.
- `CollectionBackupFingerprint`: `account` after `mode`.
- `CollectionBackupExportWriter`: `WriteHeader(output, exportedAt, account)` and `Write(exportedAt, account, copies)` with `Guid? account` (null writes `"account":null`, for tests); `GrimoireBackupExportProvider` passes `CollectionBackupAccount.Marker(input.OwnerId)`.
- `GrimoireBackupImportProvider`: each created row's first candidate is its row id (`same`, `none`) or a fresh id (`other`), and a row an insert skipped tries a fresh id, at most three times; `PendingCopy`'s chain is removed. `CollectionBackupStore`'s statements do not change.
- `Internal/Http/CollectionBackupRepresentations.cs`: `document.account`. The two generated contracts regenerated.
- `DiagnosticEvents.Collection.cs`: the `account` and `ids` fields on `1752` and `1753`.
- The No-Account Choice: `noAccountIds` read and validated in `Internal/Http/CollectionImportBodies.cs` and declared in `Internal/Http/CollectionImportEndpoints.cs`; `AcceptsNoAccountIds` on the import provider contract in `Internal/Portability/CollectionFormatProviders.cs` (true only for `GrimoireBackupImportProvider`), the value on `CollectionImportRequest` and `CollectionImportPlanInput`, passed by `Internal/Portability/CollectionImportPipeline.cs`; the planner's and fingerprint's use of it.
- The fixtures and cases of "Produced For Changes 3 And 4" as revised.

### Group 7 Produces

`ICatalogPrintLookup.GetExportLabelsAsync` and `CatalogPrintExportLabels`, `ManaBoxCsvExportProvider` and `ManaBoxCsvWriter`, `manabox-csv` registered on the export routes, and the golden file `tests/Fixtures/collection/manabox/grimoire-export.csv`.

### Group 9 Produces

The Import And Export page (Frontend), with the another-account notes, the another-account dialog, and the replace dialog text (Revision 4), and the export-in-progress notice (Decision 21): the `warning` notice tone in `notices.ts` and `NoticeStack.vue`, `collectionExportRunningHeader` and `onCollectionExportRunning` in the adapter, `src/frontend/src/shared/collectionExportNotice.ts`, and the shell's subscription in `AppShell.vue`.

## Risks / Trade-offs

- **A catalog gap unlinks copies on the web.** A phone backup naming a print the web catalog lacks restores that copy on the web with no print (`print_not_in_catalog`), because `cards` has a foreign key. Because timestamps are kept, a later merge back to the phone leaves the phone's link alone unless the web copy is edited first. Accepted; the warning names each such copy.
- **A file that lost a link clears it on update.** A file whose copy has no print, written over a stored copy that has one, clears the link (merge when the file is newer, replace always). The phone must not cause this (Interfaces, keep unresolved print links), and `print_link_removed` shows every case in the preview before Save.
- **Another account's backup duplicates on a repeat merge** (Decision 6). Its ids are never used, so each merge adds every copy again, and each replace deletes and recreates every copy. The preview's another-account note says so before Save, and Save asks first in the another-account dialog. An owner who restores their own backup is unaffected.
- **Moving to a new account.** Any new `users.id` gives a new marker: signing up on a fresh server, opening a second account, or deleting the account and signing up again with the same identity. So the old account's backups are `other` there and import as new copies, and the phone, still bound to the old account, sends `other` files to the new one. A replace of the new account with the old backup, then a replace of the phone with the new account's export, makes both match again. A database restore or move keeps `users.id`, so it needs none of this.
- **A conflicting id gets a fresh id, and the next export shows it** (Decision 6). Only a `same` or `none` file can conflict: a hand-made file claiming the importer's marker, one phone file imported into two accounts, or a phone bound to one account that merged a file with no marker which another account had already imported. The copy is created under a fresh id, the answer is the same as without the conflict, and the importer's next export shows the new id, which tells someone who already held the old id that another account holds it too. A later preview of the same file shows that row as `create` again (replace: also one more `delete`), and a later merge creates that copy again. The retry adds one insert round trip to that apply. Accepted, for group 6R's human approval.
- **The marker links a person's files.** Every backup of one account carries the same marker, so two files shared with someone else can be told to come from one account. It is a pseudonym: it does not show `users.id`, an email, or anything else, and the files already hold that account's whole collection.
- **A phone bound to the wrong account.** A phone follows the account of the last web backup it replaced from (or first merged while unbound). A phone used with two web accounts follows one of them; its exports into the other are `other`, which adds copies rather than matching them. Change 4's preview names the phone's account relation.
- **An unbound phone binds to the first marked file it merges.** Merging a friend's web backup into a phone that follows no account binds the phone to the friend's account, after which every phone export into the owner's own account is `other` and adds copies. Change 4's preview says before Save that the merge will bind the phone, naming the effect (Account Marker Contract For Change 4, Preview), and a replace from the owner's own export moves the phone back.
- **An unbound phone's export into two accounts.** An unbound phone's file (no marker) merged into accounts A and B is `none` for both: A keeps its ids, and B takes the conflict path, so B's copies get fresh ids. If the phone then merges B's export, it is unbound, so that file is `same`: its fresh-id copies come in as new copies, duplicating the phone's own, and the phone binds to B. The preview says it will bind, but not that it duplicates, because the phone cannot know which ids B rewrote. Accepted: it needs two accounts and an unbound phone, and the duplicates are visible and removable.
- **The no-account choice is interim.** `noAccountIds` exists because a file with no marker cannot say whose ids it holds (Owner Approval, Revision 4 approval). The change that gives the phone accounts, or otherwise ends files that name no account, revisits `noAccountIds` and removes it if nothing then writes such a file; until then the route keeps accepting it.
- **Merge has no tombstones.** A copy deleted on one device and still present in a backup from another comes back on merge. The Merge option's text says so; Replace is the way to make a collection match one backup exactly.
- **The export can write copies its own import refuses.** `public.cards` has no `CHECK` constraints (`CollectionShapeDdl.cs`), so a stored copy could hold an off-list token, `updated_at` earlier than `inserted_at`, untrimmed or over-long text. The backup export writes every copy as stored (it never alters data); the import reports such a copy's row error, so merge skips it and replace refuses the file. Task 5.1 pins this with seeded off-rule rows; the ManaBox CSV export leaves such a copy out as `unsupported_value` (task 7.2). Whether any exist in the owner's data is Open Question 6.
- **Clock skew wins merges.** A device clock set far ahead makes its copies win every merge until that time. The `future_timestamp` warning shows it; nothing clamps it, because clamping is lossy.
- **Large files.** 64 MiB in memory per request, parsed once on preview and once on apply. Local-only app; measured in task 6.7.
- **Collections over 100,000 copies** export a backup the import refuses. Far above any known collection; raising the limit is a version 1 change to this spec, not a format change.
- **Replace is destructive.** Mitigated by the preview, the fingerprint over the owner's collection, a fully valid file, and the confirmation that names the count.
- **The type identifier's domain** is not owned (Decision 3).
- **Coupling to `collection-lookup-quick-add`.** Two deltas started from its text; task 1.4 refreshed them.
- **The CSV import's wire changes under the owner's feet.** Moving the routes and the apply shape breaks any caller but the app's own page, and an open import tab from before the deploy gets a `404` on Save. Single owner, local app: the page reloads, and the move is one group with a human approval (Decision 15).
- **ManaBox CSV loses detail by design.** Notes, timestamps, copy ids, non-Magic copies, print-less copies, and `unknown` finishes do not survive a ManaBox CSV; the page counts what is left out before the download and names the Grimoire backup as the lossless choice (Decision 18).
- **ManaBox's own importer is unverified.** The file matches the list export header the fixtures hold and Grimoire's importer reads it back (task 7.2), but no test runs ManaBox itself, and ManaBox ID and the purchase columns are empty. Set name and Rarity are filled from the catalog to keep the file as close to ManaBox's own as Grimoire's data allows.
- **A ManaBox export can exceed what Grimoire's ManaBox import reads.** The import reads at most 2 MiB, 10,000 rows, and 25,000 copies; a larger collection's CSV imports back only after being split. The backup has no such limit below 100,000 copies.
- **A truncated CSV can look whole.** CSV has no closing token, so a download cut on a line boundary reads as a shorter file. The server aborts the connection on every failure after the headers, so the browser marks the download failed; the backup's closing `]}` keeps that format safe (Decision 11).
- **Spreadsheet formulas.** No cell is prefixed against formula injection, because a prefix changes the value the importer reads. Written names, set codes, and collector numbers of linked prints are the catalog's canonical values, not free text.
- **The export registry assumes one web process** (Decision 21). A second `web` instance would hold its own registry, so a change answered by one instance would miss an export running on the other. The stack commands refuse that today; scaling the web out means moving the registry into the database first.
- **The notice can warn about a change the file does hold.** Between an export's registration and its snapshot (beginning the transaction, sending the headers), or between a change's commit and its answer, a change can be in the file and still be warned about. Both windows are milliseconds, and the notice errs toward warning rather than missing a change.
- **An export that ends between a change's commit and its answer is not named.** That export did not include the change, but it had already finished, and the notice speaks only of a running export.
- **A script's export raises the notice in the website.** Every export counts, so an owner whose script exports through the bearer route sees the notice for changes made meanwhile. It is true, and the text does not say which client exported.
- **Two notices at once.** A change's own notice and the warning can both appear. The warning waits for the next animation frame and then the end of that task, so a notice raised in the same task as the answer is rendered and painted before it. The limit: a call site whose own notice comes later (after a refetch) and lands less than one frame after the warning can still have the two live region changes merged by a browser or screen reader, so one of them may not be spoken. Both stay in the Notices region, and the warning stays until dismissed.
- **A hidden tab shows the warning late.** The warning waits for the next animation frame, which a hidden tab does not run, so a change whose answer lands after the owner switched tabs shows its warning when they return to that tab.
- **The count ends before the browser has every byte.** The registry stops counting when `ExportAsync` returns, after the last flush to the response, while the browser may still be receiving buffered bytes. The file's content is fixed by then, so a change made in that moment is not in it either, and it is not warned about.
- **A catalog replacement during an export is not reported.** The worker's catalog replacement can clear `cards.catalog_print_id` (`ON DELETE SET NULL`) after an export's snapshot; the file keeps the old link, and no notice says so, because no owner change raised it.

## Review Focus

- Decision 5's exceptions: that each MODIFIED `collection-management` requirement names exactly the restore, and that the Undo invariant's single exception cannot be reached by any other statement.
- Decision 6 (Revision 4): that an import uses a file's ids only for `same` and `none` files and never for `other`; that no statement reads, updates, or deletes another account's row and a conflicting insert never fails the apply; that the apply in which an insert conflicts answers, refuses, and logs the same values as without the conflict, its only difference being one more insert round trip (so `1753`'s elapsed ms and the answer's latency); that the residual disclosure, through the next export and a later preview of the same file, is acceptable (human approval); that the two relaxations of the owner's statements (Revision 4) are stated where the owner decided them; that Save on a complete `other` preview never sends without the owner confirming in a dialog; that the No-Account Choice changes only a `none` file's ids, is in the fingerprint, and is refused on `manabox-csv`; that the marker cannot be reversed to `users.id` and survives a database restore; that the phone contract keeps a phone export usable by the account it follows, says before Save when an apply will bind, move, or unbind the phone, and keeps a safety backup restorable to the earlier account; and that every case whose outcome Revision 4 does not mean to change keeps it.
- The fingerprint and digest: that every input of every action is covered, so an apply can never write something the preview did not show.
- Replace: that no path deletes a copy the preview did not count, and that a row error can never reach deletion.
- That `cases.json` alone, with the spec, lets a Swift implementer reproduce every outcome.
- The streaming export: that no failure after the headers yields a valid but short backup, and that the CSV's abort is visible.
- The pipeline split (Decision 14): that every stale, incomplete, hold, gate, and limit rule lives in the pipeline once, and that a provider cannot write before the pipeline's checks pass.
- The CSV move (Decision 15): that the ManaBox import's outcomes, fingerprints, and diagnostics are byte-for-byte unchanged, and only the wire moves.
- The format constraint (Decision 16): that an unknown or unregistered format reaches no handler and no collection data, on both transports.
- The ManaBox CSV export (Decision 18): that every written row reads back to the same print, finish, condition, and count, and that every left-out copy is counted under exactly one reason.
- The export-in-progress notice (Decision 21): that the registry counts an export before its snapshot and in every ending, that no change committed after a snapshot is answered without the header while that export runs, that only the owner's own exports count, that no bearer answer, refusal, read, or change that changed nothing carries it, and that no change waits for an export.

## Open Questions

1. **Type identifier domain.** `app.grimoire.collection-backup` is fine for a free-signed personal build. Before any public release, should it move under a domain the owner controls? (Default: keep it until then.)
2. **Limits.** 100,000 copies and 64 MiB (Default: keep.)
3. **Replace confirmation.** A dialog naming the copies to delete, shown only when deletions exist. (Default: keep.)
4. **Product events.** None for import or export now. (Default: none.)
5. **Bearer export.** Kept by the owner on 12/8/2026 and made per format on 12/16/2026 (D-B): `GET /api/v1/collection/export/{format}`, serving both formats under `cards:read`. (Settled.)
6. **Off-rule stored copies.** The owner may run a read-only count of their own copies that break the import's row rules (off-list tokens, `updated_at` before `inserted_at`, untrimmed or over-long text), to learn whether a backup of today's data would restore whole. This is an owner choice, not a task; no agent queries the database. (Default: not run; the import's row errors show any such copy.)
7. **The list's tile text.** The "Add cards" region's last tile, which replaces Import. Candidates (title; lead; body):
   - A: "Import And Export"; "Move cards in and out with files."; "Bring in a ManaBox CSV or a Grimoire backup, or download your collection as either."
   - B: "Import Or Back Up"; "Bring in a file, or save one."; "Add cards from ManaBox, restore a Grimoire backup, or download your whole collection."
   - C: "Files"; "ManaBox CSV and Grimoire backups."; "Preview a file before anything is saved, or download your collection to keep or move."
   (Default: A, which matches the page's title.)
8. **ManaBox Set name and Rarity.** The export leaves `Set name` and `Rarity` empty, because filling them needs a Catalog contract read this change otherwise avoids. Fill them now, or only if ManaBox refuses the file? (Default: leave empty; revisit if ManaBox refuses it.)
9. **Default import file type.** "Import from" starts on ManaBox CSV, so the page behaves like today's Import page until the owner picks Grimoire backup. Start on Grimoire backup instead? (Default: ManaBox CSV.)
10. **ManaBox export of print-less Magic copies.** A Magic copy with no catalog print could be written with an empty `Scryfall ID`, letting the import try set code, collector number, and name; this change leaves it out as `no_print`, because the import would most likely skip it. Write it anyway? (Default: leave it out.)
11. **ManaBox export of copies whose finish their print no longer advertises.** A copy can keep a finish its print stopped advertising after a catalog change. Write it anyway (the file says what the owner holds; Grimoire's import skips that row `finish_unavailable`, so the round trip holds only for the rest), or leave it out under a fifth reason, `finish_unavailable`, counted on the page? (Default: write it anyway.)
12. **Page address and the old routes.** The page lives at `/cards/import-export`, and `/cards/import` redirects there; the old CSV API routes `POST /app-api/collection/import/preview` and `/apply` answer `404` with no compatibility route, because the app's own page is their only caller (Decisions 15 and 20). (Default: as designed.)
13. **One Problem pair for both formats.** Both formats share `collection-import-stale` and `collection-import-incomplete`; the stale title becomes the cause-free "The preview is out of date. Preview the file again.", because a ManaBox CSV preview does not cover the collection and a backup preview does, and each page shows its own stale message naming its causes (Decision 17). (Default: as designed.)
14. **Export picker default.** "Export as" starts on Grimoire backup, the lossless file. Start on ManaBox CSV instead? (Default: Grimoire backup.)
15. **ManaBox export content.** Left out and counted: non-Magic copies, print-less copies, `unknown` finishes, and off-list values. Notes are dropped so copies that differ only in notes merge into one row; `Added` is the group's earliest add; `Language` is `en` (the catalog is English-only); `Misprint`, `Altered`, `Signed`, and `Proxy` are `false`, because Grimoire stores none of them (Decision 18). (Default: as designed.)
16. **No spreadsheet-formula guard in the CSV.** No cell gets a `'` or similar prefix against formula injection, because ManaBox and Grimoire's import would read the prefix as part of the value, so a re-import would change the card's name; names, set codes, and collector numbers of written copies are the catalog's canonical values for their print, not free text. (Default: no prefix.)
17. **Export summary before each download.** The page reads a summary for the chosen format (one read-only query) so it can say what the file holds and leaves out before the download. (Default: keep.)
18. **Format clarifications from building groups 2 and 3** (Owner Decisions, the settled lists): a leading byte-order mark is stripped after the UTF-8 validity check; an unpaired surrogate escape in a member name makes the file `malformed_json`; the file-level issue is listed first; a skipped row's fingerprint entry is fixed; an incomplete replace counts each row's action but no deletion; `duplicate_copy_id`'s `copyId` names the first row in file order. These narrow the approved format without changing any approved outcome. (Default: accept.)
19. **Copy ids in the file** (Revision 4). The owner said "the design flaw is serializing the internal id". Revision 4 still writes each copy's `public.cards.id` and uses it only inside the account the marker names. Choices: (a) database ids with the account marker: no schema change, and your own backup finds your own copies by id; another account's import never uses them; or (b) a separate per-account portable id column that the file carries instead: the internal id never leaves the database, but it is a schema change on both platforms, including the owner's real database, which the app never alters, and every create, edit, and import keeps a second id in step. (Default: a.)
20. **A backup that names no account** (Revision 4). The owner said ids should be used "only … if the same account is in play". A file with no marker, which an iPhone app writes before it follows any account, cannot say. Choices: (a) treat it like the same account: its ids are used, so merging an unbound phone's backup into the web twice changes nothing the second time; or (b) treat it like another account's: its ids are never used, so every merge from an unbound phone adds the phone's whole collection again. (Default: a.)

**Resolved 12/16/2026** under the owner's ruling D-E (Owner Decisions 12/16/2026): 7 A; 9 ManaBox CSV; 10 leave out as `no_print`; 11 write anyway; 12 as designed; 13 as designed; 14 Grimoire backup; 15 as designed, with `Added` the group's earliest add; 16 no prefix; 17 keep; 18 accept. 8 changes from its default: the export fills `Set name` and `Rarity` from the catalog through `ICatalogPrintLookup.GetExportLabelsAsync` (ManaBox CSV Export).

Revision 3 adds no open question: the owner's group 5 approval decided what an export holds and asked for the notice, and left its mechanics to us under D-E; Decision 21 settles them.

Revision 4 adds Open Questions 19 and 20, the two places where it relaxes the owner's statements (Revision 4). **Resolved 12/17/2026** on the Revision 4 approval page: 19 (a), database ids with the account marker; 20 (a), a backup that names no account counts as the importer's own, offered as a choice in the import (No-Account Choice; Owner Approval). The other mechanics the owner left to us (D-E); Decision 6, Global Constraints Account Marker, and the Account Marker Contract For Change 4 settle them, and the approval page shows them.

## Evidence

Tasks 6.7, 12.1, and the acceptance commands record theirs here.

### Task 6.7: Backup At 100,000 Copies (12/16/2026)

Measured on the `grimoire-validate` stack (Docker 29.10.2) with `web` and `db` limited to 2 CPUs and 2 GiB, as `scripts/perf/README.md` sets them, after importing the committed seed (120,276 prints). One user held 100,000 copies of 100,000 distinct seed prints. A second, empty user previewed and applied `replace` with the first user's export, so another account held every row id and every insert took the derived-id fallback. `web` restarted before each step and served one collection read before the timed request. Memory is the `web` container's cgroup `memory.peak`.

| Step | Wall Time | Web Peak Memory (Before) | Result |
| --- | --- | --- | --- |
| Export | 0.25 s | 457 MiB (365 MiB) | 31,516,349 bytes |
| Preview, `replace` | 2.6 s | 650 MiB (203 MiB) | complete, 100,000 to create, no issues |
| Apply, `replace` | 9.2 s | 745 MiB (198 MiB) | 100,000 created |

Preview is under 15 s and apply under 60 s, so neither is material. A one-off client (not committed) held the validate-profile lock for the whole run and stopped the stack afterwards.

Revision 4 (12/17/2026): under the account marker the measured scenario is an `other` file, which no longer conflicts: each copy is inserted once under a fresh id, instead of failing once and being inserted again under its derived id, and the planner no longer derives nine ids per row. The new path does strictly less work than the one measured, and the conflict path, now reached only by a `same` or `none` file, retries a conflicting row once under a fresh id, the same work as the measured retry under a derived id. So the measurement stands and group 6R does not repeat it.

## Owner Approval

The Repository Owner approved the plan on 12/8/2026 on the plan approval page (version 2), with no changes. Open Questions 1 to 6 keep their defaults: the type identifier stays until a public release; the 100,000-copy and 64 MiB limits stay; the replace confirmation names the copies to delete; no backup events; the bearer export stays (Decision 11); the off-rule count is not run.

Revision 1 (12/16/2026) applies the owner's web redirect (D-A to D-D). The owner settled Open Questions 7 to 18 by ruling D-E; Revision 2 records that and fills `Set name` and `Rarity`. The Repository Owner approved Revision 2 on 12/16/2026 on the plan approval page (version 3), with no changes; Open Questions 7 to 18 stand as Resolved records them. The revised write set was claimed on `main` the same day (`40b3e214`, 28 owned).

**Group 5 human approval (12/16/2026).** The Repository Owner approved group 5 on the group 5 approval page, deciding:

1. **Who can export:** the website, and scripts with a `cards:read` token through `GET /api/v1/collection/export/{format}`, as built, for both formats (Decision 11).
2. **What an export holds:** the collection as of the export's snapshot, as built. Changes made during an export go through right away; nothing blocks them.
3. **Stall limit:** one minute per 1,000-item chunk, as built (the 60-second flush timeout, Decision 11).
4. **A warning for changes during an export**, in the owner's words: "I am fine with the recommended approach, but pair that with a warning that is made visible if (for whatever reason) a user is using another tab to make edits at the same time as exporting that indicates the change will not be included in the export that is running." The owner left the mechanics to us (D-E); Revision 3 settles them in Decision 21 and Global Constraints, Export In Progress Notice.

**Group 6 human approval (12/17/2026).** The Repository Owner reviewed group 6 on the group 6 approval page and in chat, deciding:

1. **Replace deletes** the copies the file doesn't have, after the preview shows them, as built (Decision 8).
2. **Imported copies keep the file's added and edited dates**, the one exception to the shared `updated_at` rule, as built (Decision 5).
3. **The derived-id design is rejected.** In the owner's words: "the design flaw is serializing the internal id", and then: "you could also include in the backup file something that indicates it is specific to an account, so it only is applied or looked at if the same account is in play on the export and import". Then: "revise the plan and peer review it to make sure we arent missing something". Revision 4 replaces the derived ids with an account marker (Decision 6); the owner left its mechanics to us under D-E, apart from the two places where it relaxes the owner's statements, which the owner decides (Open Questions 19 and 20). Group 6 is not approved as a whole until group 6R lands: the owner approves Revision 4 (task 1.9) and then group 6R as built (tasks, Human approval).

**Revision 4 approval (12/17/2026).** The Repository Owner approved Revision 4 on the Revision 4 approval page, answering Open Question 19 (a), database ids with the account marker, and Open Question 20 (a), a backup that names no account counts as the importer's own. With it, in the owner's words: "this isnt the end-state regardless of the decision, so we should just make this an option in the process until this is actually supported later on". Under D-E, and the owner's earlier direction that behavior differences become options in the import, the web import page offers a file that names no account the choice "match copies by ID" (default) or "add every copy as new" (Global Constraints, No-Account Choice; tasks 6R.11, 9.1 to 9.4). Only a `none` file shows it; `same` and `other` files offer nothing.

**Group 6R approval (12/17/2026).** The Repository Owner approved group 6R as built (the account marker, another account's file imported under new ids, a conflicting id's fresh id, and the no-account choice) and declined to decide cross-account behavior up front: "the user should get to pick _IF_ they even get someone else's backup", which they called rare. So the importing owner picks: Save on another account's backup always asks first, in a confirmation dialog, before any of its copies are added (Frontend, the another-account dialog; tasks 9.3, 9.4, and 10.1). Cancel writes nothing. The pick is to add the copies as new or cancel, not to match by id, because Decision 6 never uses another account's ids. In chat, after the group 6R approval page was withdrawn unanswered, the owner answered "Yes, go ahead" to keeping 6R as built with that confirmation and starting group 7; that message told them a copy whose id another account holds quietly gets a new id, kept as built. The residual disclosure through the next export and a later preview (Risks) was on the withdrawn page, which the owner declined to answer question by question; it is accepted under their direction not to decide cross-account behavior up front, and the whole change's approval (group 12) names it again. This closes the human approval before group 7 (tasks).

## Review Record

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
| Plan 1 (12/8/2026) | Independent reviewer, via the coordinator | 6: the round trip into a fresh account on the same server contradicts derived ids (M1); derived ids reveal a collision through the written id, and the "SHA-1 collision" claim ignores planting (M2); trim set, case mapping, length-after-normalization, timestamp ranges, and the lexical integer were not exact enough for Swift (M3); the write set missed the stack probe check and its test, `features.test.ts`, `api/index.ts`, and `collection.test.ts` (M4); tiers for groups 4, 6, and 9 too low (M5); replace silently drops print links after a pass through the phone (M6). Minor (8): two rows can resolve to one target; the bearer export's justification misquoted the brief; six scenarios had no proving task; the adapter wording missed the plain download link; `pnpm exec openspec` fails in the planning worktree; "backup" collides with the database backups in operations; a no-op apply notified observers; the export had no write timeout | Goals, portability "Round trip" scenario, and new task 5.8 (automated round trips into the same owner and another database; the cross-account case keeps derived ids); Decision 6, Copy Id Across Owners, Risks, Review Focus, and the portability requirement narrow the MUST to answers, record the written-id disclosure for human approval, and fall back to a random id when a derived id was planted (task 5.2 case); Format Version 1 names the 25 trim code points, Unicode 17.0 full uppercasing with SpecialCasing, lengths after normalization, timestamp ranges, and `-?[0-9]+`, with fixture rows (task 2.3); five files added to `shared` and steps in tasks 4.3, 5.5, 7.1, and 7.2; tiers now group 4 T3 with human approval, group 6 T2, group 9 T1; `print_link_removed` warning and the change 4 requirement to keep unresolved print ids (Interfaces). Minor: `duplicate_copy_id` covers derived-id overlap; Decision 11 quotes both briefs and gives its own reason, Open Question 5; proving steps added to tasks 4.3, 5.1, 5.2, and 5.5; "Collection Experience" names both paths and the plain link; pinned CLI path in 1.1 and Acceptance; task 9.3 tells the two kinds of backup apart; observers notified only when a copy changed; 60-second flush timeout with reason in `1751` |
| Plan 2 (12/8/2026) | Independent reviewer, via the coordinator; naming finding from change 1's reviewer | 2: the cross-account round trip could not be byte-identical, because writers sort by id and derived ids reorder (material 1); group 6's header still said T1 (material 2). Naming: "legacy" and "the target" in the deltas would fail `check:naming` once synced. Minor: planting needed the owner-id precondition, a derived chain, and a carve-out from "merge the same file twice"; format details (escaped duplicate names, nesting depth, exact tokens, ordinal id order, `identity_from_catalog` field order, the trim set's class); the shared cases had no phone outcome (`expect.ios`); the reader had no owner for check 9's derived half; merge has no tombstones; the export can write copies its import refuses; row error and warning messages were missing; probe counts, the `1713`/`1714` kind, the `collection.test.ts` split, and split paths in the write set; the change-group pager had no strings or test, and apply's hold was not counted; group 2 tier | Goals, the portability scenario, and task 5.8(c) compare after replacing ids with derived ids and sorting again; group 6 header T2. "Stored-only `unknown`" and "the restored copy id" replace the flagged words, and a simulated sync of all six deltas passes `check_naming`. Decision 6 states the precondition (owner ids reach only their user and administrators); a nine-id derived chain is walked by insert and lookup, so repeat merges stay idempotent unless all nine are planted, with two spec scenarios and task 5.2 cases. Format Version 1 adds escaped duplicate names, depth 64, exact tokens, and ordinal lowercase id order, with fixtures (task 2.3) and spec scenarios; `identity_from_catalog` names fields in table order; the trim set cites `CollectionNormalizationProductRule.Trim`. `cases.json` defines `expect.ios`, phone state files `states/<case>.ios.grimoirebackup`, and the `derivedChain` vectors; task 2.1 checks `expect.ios` and task 3.2 checks the `derivedChain` header. The reader does checks 1 to 9 without an owner; the planner does the derived-chain half of 9, then 10 to 12. Risks gain no tombstones (Merge option text says deleted copies come back) and off-rule stored copies (task 4.1 test; Open Question 6 offers the owner an optional read-only count). Row error and warning tables gain messages. Tasks use "+1"/"+3" probe counts, add `backup` to the `1713`/`1714` row (9.3), name the `collection.test.ts` split, and the write set lists the four split files. Pager strings and a task 7.2 test; task 5.5 counts the apply's `LockReferencesAsync` commands. Group 2 is T3 |
| Plan 3 (12/8/2026) | Independent reviewer, via the coordinator; two cross-change items from change 4's review | 3: groups 4 and 5 could not pass their `pnpm validate` gate because contract regeneration sat in group 6 (material 1); Merge Mode looked up by the derived id only, not the chain (material 2); the claim that `Guid.CompareTo` differs from ordinal text order is false on the pinned SDK, so its fixture could not exist (material 3). Minor: "replace twice" lacked the all-nine-planted carve-out; task 2.4 would treat phone states as web goldens; task 7.2 missed `collection-quick-add`; Decision 6 did not name the OIDC `sub` exit; the Plan 2 row credited task 2.1 with the `derivedChain` check. Cross-change: Restore Rules' "else no print" contradicted the phone's print-link rule; no golden pinned every escape class | New tasks 4.6 and 5.9 update `CollectionOpenApiExpectations.cs` and regenerate and commit the contracts inside their groups; the browser export probe moves to task 4.3 (+1), the import probes stay in 5.5 (+2); group 6 is now a drift check. Merge Mode walks the derived chain in order. Design drops the `CompareTo` claim and names `Guid.ToByteArray()` byte order as the ordering to avoid; the task 2.3 fixture targets that. The replace-twice scenario and Decision 8 carry the carve-out; task 2.4 excludes `states/*.ios.grimoirebackup`; task 7.2 lists `collection-quick-add` and task 1.4 confirms the region's link order on synced code; Decision 6 names `sub` in `ProviderPrincipals.cs`. The Plan 2 row now says task 2.1 checks `expect.ios` and task 3.2 the `derivedChain` header. Restore Rules scope "no print" to the web and cite `ios-application` "Phone Backup Keeps Unresolved Print Links"; new golden `states/escapes.grimoirebackup` (fixtures list, design, tasks 2.3 and 2.4) |
| Plan 4 (12/8/2026) | Independent reviewer, via the coordinator | None. Minor (6): task 4.4 missed the trace-id response count; tasks 4.6 and 5.9 did not name the `ProblemTypes` keys; task 4.1 previewed through a service that arrives in group 5; the escapes golden could put trimmed characters at a text's ends; the `create` action ignored the derived chain; task 6.1 fixed drift in an earlier group | Task 4.4 raises `EveryResponseDeclaresTheTraceIdHeader` from 96 to 100 with its comment; tasks 4.6 and 5.9 list the `Paths` and `ProblemTypes` keys; task 4.1 uses `CollectionBackupReader` and `CollectionBackupPlanner` directly; the escapes golden keeps U+0009–U+000D, U+2028, and U+2029 inside the text; `create` requires no copy under the row id or any derived-chain id; task 6.1 fixes drift forward in a new commit; status lines updated. No further material findings |
| Plan 5 (12/8/2026) | Program zoom-out reviewer across changes 1 to 5 and the lab plan, via the coordinator | None for this change. Minor (1): `BearerPolicyTests.cs` is owned by the planned `clone-migrated-test-databases` change | Decision 12 now says to claim after that change archives or releases the path. No further material findings |
| Revision 1 (12/16/2026) | Independent reviewer, via the coordinator | 2 material: the order of checks put the session before the format, but the route constraint runs during routing and the fallbacks are anonymous, so an unknown format answers `404` to any caller (M1); `duplicate_copy_id`'s `copyId` had no place in `cases.json`, being a file-level issue (M2). 8 minor: fixtures and tests for the group 3 clarifications; the ManaBox round trip over a finish the print no longer advertises; a `manabox-csv` abort test; the quoted name read back through the import's reader; task 5.3's `manabox-csv` `404` superseded by 7.3; task 4.1's fixture list; stale `docs/architecture.md` lines; the bearer approval's coverage of group 7. Also: owner-facing Open Questions for the page address, the export default, the shared Problem pair, the ManaBox content rules, the formula guard, the summary, and the old routes | Order of checks, Routes, and Decisions 11 and 14 put the format first; anonymous unknown-format `404` asserted in tasks 4.3 and 5.3; `expect.fileIssueDetails` added to `cases.json` and the fixtures requirement, tasks 3.0 and 3.3 reworded; stale title made cause-free; Open Questions 11 to 18 added; tasks 1.7, 3.0, 3.1, 4.1, 5.3, 7.1 to 7.3, and 11.2 and the approval list revised. Confirmation pass on `92420b73` (same reviewer): every fix landed, no new contradiction. No further material findings |
| Group 2 build review (12/16/2026) | Independent reviewer | None. Minor (4): `print_link_removed` details unpinned; the totals rule for checks 5 to 7 unobservable; tests could pass with limits, code order, or `restoredCopyId` wrong; `FileName` accepted local time | Fixed in `da2de903`: details pinned, two fixtures gain a copy, literal code lists and limit asserts, `restoredCopyId` checked, local time refused. No further material findings |
| Group 3 build review (12/16/2026) | Independent reviewer | None. Minor (4): change groups sort by the identity order key, not the list's SQL order; the test's in-memory apply forgave a delete-then-update; the fingerprint's escaping was unstated; `now` accepted local time | Preview Body and the fingerprint now state the identity order key and the escaping; test names, a stricter in-memory apply, and a local-time guard follow in the build branch. No further material findings |
| Revision 2 (12/16/2026) | Independent reviewer | None. Minor (3): the spec's empty-when clause read as applying the no-rarity case to Set name; the export provider contract and Decision 11 did not place the label read or its memory; small leftovers (Open Question 8's wording, the unreachable missing-print case) | Spec clause split per column; the provider contract's snapshot read takes the transaction and may read before rows; Decision 11 names the label map; the label read sits after the headers and notes `ON DELETE SET NULL`. No further material findings |
| Group 3.0 build review (12/16/2026) | Independent reviewer | None. Minor (4): the no-row totals rule named orders 1 to 9 and left "readable that far" unwritten; the spec paraphrased `duplicate_copy_id`'s `copyId`; two case-insensitive pairs in one file were unpinned; the byte-order-mark case's description overstated what it proves | Fixed in `80b6b9d4`: orders 1 to 10 with "readable that far" defined, the spec states the first-shared-row rule for both halves, new case `duplicate-copy-id-two-pairs`, description reworded; confirmed by the orchestrator. No further material findings |
| Group 4 build review (12/16/2026) | Independent reviewer | None. Minor (3): the apply hands `PlanAsync` the mutation's read-write transaction, so "a provider cannot write before the checks" holds by convention; the duplicate-provider host test asserts any exception (a control host isolates the cause); the envelope's `format` member is a plain string in OpenAPI | Group 6's review must confirm the backup provider's `PlanAsync` only reads; the other two accepted as built. No further material findings |
| Group 5 build review (12/16/2026) | Independent reviewer | None. Minor (7): `CollectionProblemTypes.FallbackNotFound` copies the private fallback 404 type with no test tying them; an unexpected writer fault logs reason `database` and a cancellation from neither the request nor the flush timeout logs `client_disconnected`; no test pins the snapshot's `REPEATABLE READ` and `READ ONLY`; both transports are never compared through the real pipeline for one owner; the mixed-collection fixture folds the unlinked and `unknown`-finish copies into one; the abort is not exercised through a real HTTP host; `exported_at` comes from the app clock read right after `BEGIN` | Group 7's tests assert the snapshot's isolation and read-only mode, since its label read must share the snapshot; group 12's scenario-to-test list names the folded fixture copy; the rest accepted as built. No further material findings |
| Group 6 build review (12/16/2026) | Independent reviewer | None. Minor (6): the "plan only reads" tests saw only the collection context's commands, not the catalog's raw ones; the 100,000-copy apply's catalog-command bound could pass with nothing counted; the Undo-exception guard caught the SQL constant but not a call to `UpdateCopiesAsync` or a `using static` import; inserts ran in file order, so two accounts importing shared ids at once could deadlock; event `1754`'s reason `incomplete` was missing from the design; the 100,000-copy measurement covers only the create path | Fixed in `cfc68f33`: Npgsql tracing records every command and the tests assert only reads, the apply asserts catalog commands were seen, the guard covers every use of the method and static imports, each insert batch is sorted by id (test `EachInsertBatchGoesInIdOrder`), the diagnostics row lists `incomplete`; the measurement's margins are large and it stands. No further material findings |
| Revision 3 (12/16/2026) | Independent reviewer, via the coordinator | 2 material: the notice's tone rested on a false premise, that a warning tone needed a new token, when `--warning` and `--warning-text` exist, are contrast-checked, and the owner asked for a warning, while the design system allowed only two tones (M1); the revision renumbered group 6's contracts task while group 6 was being built from the earlier numbering (M2). 7 minor: one task's delay could still let a browser merge the two announcements within a frame; task 6.10 did not name the pipeline's existing constructor callers; the stall test did not stall mid-stream; the design said the worker runs no collection change, but its catalog replacement clears print links; nothing pinned that the bearer export counts; Risks missed that the count ends while the browser may still be receiving bytes; no accessibility check of the notice | A `warning` notice tone (stripe `--warning`, always stays) with a MODIFIED `frontend-design-system` delta for "Action Notice Placement And Look" and "Action Notice Timing And Dismissal", Global Constraints, Decision 21 and its Alternatives, the design system guide (task 9.6), and five more write-set paths; group 6 keeps 6.9 as written and appends the registry as 6.10 and the header as 6.11, which regenerates and commits the contracts again; tasks 1.8, `tasks.md`'s status, and the proposal's status say the revision merges while group 6 is in flight and the write set is claimed before group 9. Minor: the warning waits for the next animation frame, then the task, stated in the requirement, with the remaining limit in Risks; 6.10 updates `CollectionBackupExportPostgreSqlTests.cs`'s pipeline construction and group 7's tests use the new constructor; the stall test seeds 1,001 copies with the changed groups after the first chunk; Decision 21 says every owner change and adds a catalog replacement risk; the registry test runs both transport tokens and the transport test pins one pipeline for both export routes; a Risks line for the bytes still in flight; task 10.3 adds the notice to the accessibility matrix through `page.route`. Confirmation (same reviewer): 1 material, 10.3 sent a real delete from the read-only matrix's shared fixture owner; 3 minor (merge mechanics for the dirty `tasks.md`, a task number slip in this row, hidden tabs). 10.3 is now a fresh-user test whose user deletes their own card, with merged headers and the matrix's three schemes; 1.8 states the merge resolution; the row names 6.10; Risks gains the hidden-tab line. No further material findings |
| Revision 4 (12/17/2026) | Two independent reviewers, via the coordinator: a correctness lens and a phone-and-use lens | 4 material: the owner's two conditions were relaxed without saying so (every file still carries `public.cards.id`, and a file with no marker is used by any account), while the text claimed Revision 4 "does that" (C-M1); an unbound phone bound silently on its first merge of any marked file, after which its exports to the owner's account duplicate (C-M2); the phone requirement sat in this change's `collection-portability` delta with only phone scenarios, so task 12.1 could not close (C-M3); the phone's safety backup had no rule for its `account` (P-M1). Minor (20, one folded into C-M3): the conflict also shows in a later preview of the same file, and the retry adds a round trip (Review Focus said "including its timing"); `states/other-account-merged` could not list a file copy under an id the owner keeps; 6R.2 and 6R.3 were in the wrong order and deleted `CollectionBackupIds.cs` while still used; 6R.6 did not name the pinned fingerprint texts; `document.account` for refused versions and the note in refused and incomplete states were unstated; 6R.1's null restored id rule read across `expect.ios`; the adoption list missed change 4's tasks 4.3, 5.1, 6.4, 12.2, and 12.3 and Decisions 8 and 13; the another-account dialog had no singular form and replace no scenario; Risks did not name account deletion and re-sign-up; task 10.1 did not state the fixture's marker or check the download's `account`; Decision 6 overstated who can hold a `none` file's ids; the `invalid_document` message did not cover a damaged header; the shared cases had no phone binding members or phone-only cases; "binds even when no copy changed" disagreed with change 4's disabled Merge; the web note gave no way forward for the owner's own older backup or an iPhone; the note's tense and an unconditional deletion clause; the unbound phone exporting into two accounts was an unstated risk | Revision 4 section and Decision 6 state both relaxations plainly, and new Open Questions 19 and 20 put them to the owner as two choices each with effects and the current design recommended; task 1.9's approval page presents them. The phone rules become change 4's `ios-application` requirement "Phone Backup Account Binding"; this delta drops its phone requirement and points to it as the Restore Rules point to the print-link rule; the Account Marker Contract (moved after the fixtures list) gains Safety backup and Preview rows, the binding rule for replace and the disabled Merge, and an adoption list with change 4's Decisions 4, 6, 7, 8, and 13, the new requirement and its scenarios (the safety backup restore among them), "Safety Backup Before Replace", and tasks 4.1, 4.3, 5.1, 6.4, 12.2, and 12.3. Minor: the conflict rule covers only that apply, apart from elapsed time, with the later preview named in Account Marker, Decision 6, Risks, Review Focus, the spec, and the proposal; placeholder ids `…00f1` and `…00f2` in `states/other-account-merged`; reader now 6R.2, account 6R.3, deletion in 6R.7; 6R.6 names the two literals; `document.account` and `1752` are null or `unknown` unless `version` is 1, and the note shows only on a complete preview; "in `expect`"; singular dialog text and the vue scenario "Replace with another account's backup"; Risks name deletion and re-sign-up, an unbound phone binding to a friend's file, and the two-account unbound phone (accepted); 10.1 uses `accountMarkers.otherOwner` and checks `account`; Decision 6's `none` sentence softened; message "The backup is damaged: its header is incomplete or invalid." in the design, 6R.2, and the adoption list; `iosBoundBefore`, `expect.ios.boundAfter`, and cases `ios-unbound-merge-binds` and `ios-replace-no-account-unbinds`; the notes in the future tense, Replace's deletion clause only with deletions, an older-backup line on Merge, and an iPhone sentence for `source` `ios`. Confirmation on `d0c27469` (same two reviewers): phone lens no material, 3 minor; correctness lens 1 material, 1 minor. Material: 6R.1 did not widen task 2.1's built checks, which reject a null `restoredCopyId` and an `expect.ios` outside `print_not_in_catalog` cases. Minor: JSON null overloaded with absent for the phone binding; the spec's pointer did not name the change that adds "Phone Backup Account Binding" (the coordinator forwarded these two). 6R.1 now names `EveryCaseNamesAKnownModePlatformCatalogActionAndCode` and `EveryPhoneOutcomeReplacesAnExpectMemberAndNamesAPhoneState` with their new rules (null for a `create` row on a platform that reads the file as another account's; `expect.ios` required for `print_not_in_catalog`, allowed otherwise, `after` optional) and limits its own null rule to cases on `web`; the binding uses the token `"unbound"` in the design, the two phone-only cases, 6R.1, and change 4's task 4.1 item; the spec names `add-ios-collection-portability`; the fixture notes state the phone's null restored id rule and that `ios-unbound-merge-binds` keeps row ids. Second confirmation on `4a6d4880` (correctness lens): no material; one wording nit (an unbound phone under the widened restored-id rule), already settled by the fixture note. No further material findings |
| Revision 4 no-account choice (12/17/2026) | Independent reviewer, correctness lens, via the coordinator, on `3e337599` | None. Minor (8): the Merge Mode requirement, Row Actions `create`, Field Mapping Import `id`, and the Replace Mode sentence did not name a no-account file imported as new; 6R.11 missed the test double `StubImportProvider`, the already-parsed form path in `CollectionImportBodies.cs`, and the request builders; a blank part was `use` while OpenAPI declares an enum; the page strings spoke of merging though the choice is mode-neutral; the group 6R human approval did not name the choice; task 10.1 did not cover the choice; nothing said the choice is interim; the Phone row understated how a file with no marker reaches the phone | Those four places name a no-account file imported with `noAccountIds` `new`; 6R.11 gives the interface member no default and names `StubImportProvider`, the `FromFormAsync` path, and `CollectionImportRequests` and `CollectionBackupImportRequests`; a blank part answers `400` "is invalid" in the design, the spec, and 6R.11; the options read "Match copies by ID: copies you already have are matched, so importing it again doesn't duplicate them. Choose this for a backup from your own iPhone." and "Add every copy as new: every copy in the backup is added as a new copy, even ones you already have." in the design, the vue delta, and 9.3; the group 6R approval names the choice; 10.1 runs a no-marker fixture through the choice with axe and keyboard checks; a Risks line says the choice is interim and the change that ends no-account files revisits or removes `noAccountIds`; the Phone row and contract row name the phone's own earlier export, another phone's, and a web export with the marker removed. No further material findings |
| Group 6R build review (12/17/2026) | Independent reviewer, T3 group gate, on `33c7a562`; the approval page's two fact-check rounds | None. Minor (4): no HTTP apply sent `noAccountIds` `use`, and an apply with `new` went only through the parsed form; `expect.freshIds` skips the fresh-id check for a copy whose id appears in `after`, so `account-other-replace` alone would not catch an `other` file written under its own ids (other tests do); no test pinned the bound of three fresh ids; the review checkout's global CLI is not the pinned 1.4.1. The page fact-check found the Risks line on conflicting ids named two of Decision 6's three cases | `43cf5edd` adds `AnApplyWithUseKeepsTheFilesIdsAndOneWithNewWritesFreshIds` (both values through the hand-read body) and `ARowSkippedUnderItsIdAndThreeFreshIdsFailsTheApplyAndWritesNothing` (a test-only trigger in the disposable database skips the row's inserts; four insert batches, then the apply fails and writes nothing); `pnpm validate` passed on it (.NET 8,000 tests, 0 failed). The Risks line names the third case. The `freshIds` rule stays as designed, since the planner's null restored ids and `ReplacingWithAnotherAccountsFileDeletesTheOwnersCopyUnderARowsId` cover it. No further material findings |
| Group 6R approval and another-account dialog (12/17/2026) | Independent reviewer, plan lens, on `cb6c81b1` and `58e91d06` | None. Minor (10): a total of zero copies to add was unspecified; "Its {n} copies" overstated a merge that skips rows; a `none` file's lack of a dialog was unstated; task 9.3 had no tests for saves without a dialog and named no file, 9.2 missed the new strings, and 10.1 described the merge twice; the gate line before group 7 still read as open; Decision 6, Risks, Review Focus, and Group 9 Produces did not name the dialog; the approval record did not say where the answer came from or how the residual disclosure was covered; a pronoun, a split spec sentence, a scenario that leaned on the one before it, and British "labelled" | `{n}` is `totals.copiesToCreate`, worded "{n} of its copies", and a zero total saves at once; a `none` file never opens the dialog; 9.3 names `collectionBackupImport.test.ts` and tests saves without a dialog, 9.2 lists the dialog's strings, and 10.1 runs the merge through the dialog once; the gate line and Status record the approval; those four places name the dialog; the record says the answer came in chat, why the pick is add-as-new or cancel, and that the residual disclosure is accepted under the owner's direction and named again at group 12; the wording is fixed and "labelled" is "labeled". No further material findings |
| Group 7 build review (12/17/2026) | Independent reviewer, T3 group gate, on `924d38a1` | None. Minor (3): the design named two reads before the stream, while the code also counts left-out copies first; "ordinal" row order is SQL code-point order, which differs from .NET ordinal only between characters above U+FFFF and those from U+E000 to U+FFFF; no export-level test shows that a catalog change committed after the snapshot stays out of the file. The reviewer accepted the reported departures: 7.2 committed with 7.3 and 7.4, `manabox-csv` first in the format enum (the format table's order), the summary test on the recording pipeline, and mixed-case unregistered ids | The design names the count read and states the code-point order with its null-before-empty tie-break. The third is left as is: the provider passes the snapshot's transaction, and 7.0's tests prove the labels read uses its caller's transaction. No further material findings |
| Group 9 builder's stop (12/17/2026) | Group 9's builder, on `f0dd4ab5`, before the page | The page lacked values: the change-group table, the issue line and count formats, the backup's spoken messages, the backup's oversized-file text, and which states are refused or a preview; and the page commit could not pass `pnpm validate` while three existing journeys still expected `/cards/import` | The Frontend table now gives each (the refused state is file-level issues 1 to 10; issue indexes are shown from one; the oversized text is `file_too_large`'s message); task 10.2 lands with the page commit; task 9.4 updates the design guide's dialog count. Implementation details within the approved design, so no owner decision. Reviewed with group 9 |
| Group 9 build review (12/17/2026) | Independent reviewer, group gate, on `5f77c6df`; confirmation on `d94f0a2d` and `8ffc10e7` | 1 material: a mode change during the first upload was lost, so the preview, the Save label, and the apply used the old mode while the radio showed the new one. Minor (9): the file controls' `accept` lacked the media types; the changes range line hid at one page; Cancel and Escape worked during an apply; the backup's 422, conflict, and unavailable paths had no tests; the design's bare redirect record kept the query and hash; supplied strings were unrecorded; "warning colour"; uploads cannot be aborted. Confirmation, minor (4): a second Escape can close the dialog mid-save in Chromium; the shell notice test's order check held by construction; the mid-upload test did not pin the guard; mixed spellings in one guide sentence | `d94f0a2d` disables the mode and no-account fieldsets during a preview upload and drops an answer whose choices changed, previewing again; widens `accept`; always shows the range line; makes Cancel and Escape inert during an apply; adds the four backup path tests; fixes the spelling. `8ffc10e7` corrects the redirect record and records the strings. The confirmation minors are fixed in the next commit. Aborting an upload is deferred: an answer that arrives late is dropped. No further material findings |
| Group 11 docs review (12/17/2026) | Independent reviewer, T1, on `8191650b`; confirmation on `749daeb4` | 3 material: the docs said the ManaBox CSV export writes no dates (it writes `Added`); the architecture doc named `src/contracts/collection-backup/v1/` as the format's authority (the spec governs); the development guide's import tests section listed only ManaBox suites and a removed service. Minor (9): wording on buffering, headers, cut-off files, the `Internal/Backup` list, the single web instance, two README phrases, and two operations sentences; confirmation, minor (1): the README grouped `Added` by print, finish, and condition only | `749daeb4` fixes each, and also points the Vitest row at `collectionProblem.test.ts`; `b8dca14f` words `Added` by row. 11.5 was already true. No further material findings |
