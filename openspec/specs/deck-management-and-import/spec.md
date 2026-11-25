# deck-management-and-import Specification

## Purpose
TBD - created by archiving change baseline-grimoire-current-capabilities. Update Purpose after archive.
## Requirements
### Requirement: Deck lifecycle and metadata are owner-scoped
The system SHALL let an authenticated user create, list, view, update, and delete only that user's decks. Each deck MUST have a trimmed name of at most 120 characters, one supported format, and optional trimmed notes of at most 1,000 characters. The supported formats SHALL be Commander, Standard, Pioneer, Modern, Legacy, Vintage, Pauper, Explorer, Historic, Timeless, Alchemy, Brawl, and Oathbreaker, with Commander used when no format is supplied.

#### Scenario: Owner creates and updates a deck
- **WHEN** an authenticated user supplies a nonblank valid name, a supported format, and valid optional notes
- **THEN** the system persists the deck under that user's identity and permits that user to view and update its metadata

#### Scenario: Invalid deck metadata is rejected
- **WHEN** a user supplies a blank name, an unsupported format, a name longer than 120 characters, or notes longer than 1,000 characters
- **THEN** the system rejects the mutation and returns field-level validation errors without persisting the invalid values

#### Scenario: Deck access is isolated by owner
- **WHEN** an authenticated user lists decks or addresses a deck owned by another user
- **THEN** the system omits the other user's deck from the list and treats direct view, update, delete, entry, commander, preview, and apply operations as not found

#### Scenario: Owner deletes a deck
- **WHEN** the owning user deletes a deck
- **THEN** the system removes the deck together with its entry and commander construction records

### Requirement: Deck Entries Preserve Section And Print Identity
The system SHALL represent normal deck cards as positive-quantity Oracle-card entries in exactly one of `mainboard`, `sideboard`, or `maybeboard`, with an optional exact-print preference.

#### Scenario: Owner adds or updates a normal deck entry
- **WHEN** the owner saves a positive quantity for an Oracle card, section, and optional exact print
- **THEN** the system stores one entry for that deck-section-card-print key, replaces the quantity on a repeated manual save of the same key, and permits the same Oracle card in another section or with a distinct exact-print preference

#### Scenario: Invalid normal entry is rejected
- **WHEN** an entry has a nonpositive quantity, an unknown section, a nonexistent Oracle card, or a card already designated as a commander in that deck
- **THEN** the system rejects the entry without changing the deck construction

#### Scenario: Zero quantity removes a normal entry
- **WHEN** the owner updates an existing entry quantity to zero
- **THEN** the system removes that entry instead of storing a zero quantity

### Requirement: Commander Construction, Command-Zone Separation, And Banlist Readiness
The system SHALL store commander designations separately from normal deck entries, with a stable designation identity, a nonnegative ordered position, and one of the stored roles `commander`, `partner`, `background`, or `special`; the command zone MUST NOT be modeled as an entry section. For an owner-scoped validation report, the system SHALL treat a deck as valid only when no implemented Commander construction, legality, color, or resolved card-specific banlist error is present; catalog, banlist, or capability warnings alone MUST NOT make the report invalid.

#### Scenario: Card moves into the construction command zone
- **WHEN** the owner designates an Oracle card as a commander
- **THEN** the system creates the separate ordered commander designation and atomically removes every normal entry for that Oracle card from the same deck

#### Scenario: Commander designation is removed
- **WHEN** the owner removes a commander designation
- **THEN** the system removes the designation without implicitly creating a normal deck entry

#### Scenario: Commander format and count are validated
- **WHEN** validation runs for a non-Commander-format deck, a deck with no commander, or a deck with more than two commanders
- **THEN** the report is invalid with a format, missing-commander, or too-many-commanders error respectively

#### Scenario: Two commanders use the implemented generic Partner rule
- **WHEN** a deck designates exactly two commanders
- **THEN** the pair passes the pairing check only when both stored roles are `partner` and each card has an Oracle-text line beginning with generic `Partner` followed by end-of-line or reminder text in parentheses; Background, Special, and named `Partner with` pairings remain unsupported

#### Scenario: Playable count and zones are validated
- **WHEN** Commander validation calculates deck size
- **THEN** it requires exactly 100 playable cards counted as mainboard quantity plus one per commander, requires sideboard quantity to be zero, and excludes maybeboard quantity from playable construction

#### Scenario: Commander is duplicated as a normal entry
- **WHEN** a designated commander's Oracle card also appears in any normal deck-entry section
- **THEN** the report is invalid with a command-zone separation error

#### Scenario: Commander eligibility is validated
- **WHEN** a designated commander is neither a Legendary Creature nor a card whose Oracle text says it can be the commander, or its catalog snapshot is missing
- **THEN** the report is invalid with a commander-eligibility or missing-catalog error

#### Scenario: Singleton rule permits only basic-land repetition
- **WHEN** playable rows grouped by normalized card name total more than one copy
- **THEN** the report is invalid unless every grouped row is identified by the catalog snapshot as a Basic Land

#### Scenario: Color identity is validated
- **WHEN** a playable card has a white, blue, black, red, or green color outside the combined commander color identity, or a Basic Land can produce such an outside color
- **THEN** the report is invalid with a card color-identity or basic-land production error

#### Scenario: Commander legality is validated
- **WHEN** a playable card has a nonempty legality map whose Commander status is absent or other than `legal`
- **THEN** the report is invalid with `not_legal` or the reported status; an empty legality map produces an availability warning instead of an error

#### Scenario: Resolved card-specific ban is enforced
- **WHEN** the latest Commander banlist snapshot has a resolved `banned` entry whose Oracle card appears in the playable mainboard or command zone
- **THEN** the report is invalid with the matching card and banlist snapshot identity

#### Scenario: Category and conditional banlist limits remain explicit
- **WHEN** a banlist entry is category-only, `companion_only`, `restricted`, `unsupported_mechanic`, unresolved, or ambiguous rather than a resolved card-specific `banned` entry
- **THEN** the validator does not generalize that entry into a playable-card ban; unresolved or ambiguous entries produce a warning, while category and conditional restrictions are not otherwise evaluated by the current report

#### Scenario: Readiness source is unavailable
- **WHEN** no Commander banlist snapshot exists or Commander validation is not backed by a full local catalog selection
- **THEN** the report records a banlist-snapshot or catalog-readiness warning without treating that warning alone as a construction error

### Requirement: Bounded Text Decklist Grammar And Explicit Unsupported Formats
The system SHALL accept pasted UTF-8 text and one uploaded line-oriented file with a `.txt`, `.dec`, `.deck`, or `.list` extension. Input MUST be no larger than 128,000 bytes and, after newline normalization, no more than 1,000 lines. For input that passes the unsupported-source guards, a card row MUST contain an optional `-` or `*` bullet, a positive decimal quantity, an optional `x`, whitespace, and a nonblank card name. The parser SHALL recognize either `(SET) COLLECTOR`, where the alphanumeric set code has no fixed length and the collector number is optional, or `[SET] COLLECTOR`, where the alphanumeric set code is two to six characters and the collector number is required; recognized collector numbers contain alphanumerics, `★`, `☆`, or `-`. Foil and caret-delimited adornments are removed before print-hint extraction and MAY compose with a print hint; a print hint followed by a later trailing bracketed category is outside the supported compositional grammar. The system MUST NOT fetch a deck from a URL or silently guess or convert CSV-shaped or structured MTGO `.dek` input.

#### Scenario: Common text deck list is parsed
- **WHEN** input contains a leading UTF-8 BOM, quantity-and-name rows, optional bullets or `x` quantity markers, set/collector hints, `*F*` foil markers, caret-delimited adornments, or trailing bracketed categories
- **THEN** the system strips each independently supported adornment, preserves the card name and quantity, and records a complete set-and-collector hint for exact-print resolution when that hint is the trailing recognized shape

#### Scenario: Print hint is followed by another trailing adornment
- **WHEN** one card row combines a set-and-collector print hint with a later trailing bracketed category
- **THEN** the combined shape is outside the supported compositional grammar and the system does not promise to preserve that print hint

#### Scenario: Section headers route parsed rows
- **WHEN** case-insensitive headers, optionally followed by `:` or prefixed by `#`, `//`, or `;`, identify `Deck`, `Main`, `Main Deck`, `Maindeck`, or `Mainboard`; `Sideboard`, `Side Board`, or `SB`; `Maybeboard`, `Maybe`, or `Considering`; `Commander` or `Commanders`; or `Companion`
- **THEN** subsequent rows enter mainboard, sideboard, maybeboard, commander, or sideboard respectively, and a Companion row carries a warning that companion rules are not modeled

#### Scenario: Non-card export lines are ignored
- **WHEN** text contains blank lines; `#`, `//`, or `;` comments that are not recognized section headers; `name`, `format`, `author`, `about`, `description`, or `companion` metadata followed by `:` and a value; or sections for tokens, attractions, stickers, planes, or schemes
- **THEN** the system excludes those lines from imported card rows and retains an ignored-line disposition for the nonblank comments, metadata, headers, and ignored-section rows

#### Scenario: Blank line ends a temporary section
- **WHEN** a blank line follows a Commander, Companion, or ignored section
- **THEN** subsequent card rows return to mainboard until another recognized section header appears

#### Scenario: Invalid or excessive text is rejected
- **WHEN** input is not valid UTF-8, exceeds the byte or line limit, contains no card rows, or contains a nonignored line that does not match the quantity-and-name grammar
- **THEN** the system returns an incomplete parse with an explicit input or line issue and does not make the input eligible to apply

#### Scenario: CSV input is submitted
- **WHEN** the first nonblank line contains a comma and case-insensitively contains `quantity`, `card`, or `name`, or a `.csv` file is uploaded
- **THEN** pasted content reports that CSV import is unsupported, an uploaded file reports the accepted text extensions, and neither input produces an applyable preview

#### Scenario: Structured DEK input is submitted
- **WHEN** pasted text contains XML or structured deck markers, or a `.dek` file is uploaded
- **THEN** pasted content reports that MTGO `.dek` import is unsupported, an uploaded file reports the accepted text extensions, and neither input produces an applyable preview

#### Scenario: Deck URL is submitted
- **WHEN** a user submits a deck-site URL instead of exported quantity-and-name text
- **THEN** the system does not make a network request and returns a line issue requiring quantity-and-name text, so the URL-only input cannot produce an applyable preview

### Requirement: Exact Local Catalog Resolution Without Fuzzy Guessing
The system SHALL resolve each parsed row against a synchronized local MTG catalog by exact Oracle-card name, exact face name, or an exact set-and-collector print hint whose Oracle card also matches the imported name. Matching SHALL be case-insensitive and whitespace-normalized, with spaced single- or double-slash card-name separators normalized equivalently; the resolver MUST NOT use fuzzy or first-result matching.

#### Scenario: Exact Oracle or face name resolves
- **WHEN** the normalized imported name matches exactly one nonspecial local Oracle-card name or face name and no complete print hint is present
- **THEN** the system resolves the row to that Oracle-card concept without inventing an exact-print preference

#### Scenario: Complete print hint resolves
- **WHEN** both set code and collector number match a nonspecial local print and that print's Oracle-card name or face name exactly matches the imported name
- **THEN** the system resolves both the Oracle-card concept and the deterministic matching print preference

#### Scenario: Set code lacks a collector number
- **WHEN** a parsed row contains a set code without a collector number
- **THEN** the system warns that the set code is ignored and performs exact concept-level name resolution

#### Scenario: Resolution is missing or ambiguous
- **WHEN** no exact nonspecial catalog card matches, a complete print hint does not match the imported name, or multiple Oracle-card concepts match exactly
- **THEN** the system leaves the row unresolved or ambiguous, returns candidate summaries for ambiguity, and blocks the preview from application

#### Scenario: Duplicate physical prints represent one concept
- **WHEN** multiple matching local print rows share the same Oracle-card concept and complete print hint
- **THEN** the system resolves the concept, chooses a print deterministically, and records a warning instead of treating the row as a different card or silently choosing across concepts

#### Scenario: Catalog is not synchronized
- **WHEN** import resolution runs before the local MTG catalog is ready
- **THEN** the system reports that the catalog is not synchronized and produces no applyable resolved rows

### Requirement: Non-Mutating Complete Import Preview
The system SHALL build an owner-scoped preview before changing an existing deck. The preview MUST preserve parsed and resolved rows, line-level errors and warnings, source identity, the selected mode, the current entry-and-commander content fingerprint, a preview fingerprint, and an insert/update/delete summary. A preview SHALL be complete only when it has at least one row and no error-severity issue; warnings alone MUST NOT block completion. Apply eligibility SHALL use ownership, preview completeness, mode equality, the content fingerprint, and the preview fingerprint.

#### Scenario: Complete preview is generated
- **WHEN** supported text contains at least one exactly resolved row and has no parsing, resolution, ownership, or construction-integrity error
- **THEN** the system returns a complete preview and mutation summary while the persisted deck remains unchanged

#### Scenario: Preview has blocking issues
- **WHEN** parsing or resolution fails, the deck is not owned, a Commander header targets a non-Commander-format deck, or an Oracle card appears as both a resolved normal entry and a resolved commander
- **THEN** the system returns not found or an incomplete preview with explicit issues and refuses application

#### Scenario: Direct replacement across the command-zone boundary is unsupported
- **WHEN** replace-all or replace-touched-sections would delete a current normal entry and import that Oracle card as a commander, or delete a current commander and import that Oracle card as a normal entry
- **THEN** direct cross-store replacement is unsupported and the preview is not applyable

#### Scenario: Another preview is submitted
- **WHEN** the user submits changed text, an uploaded file, or another mode for preview
- **THEN** the system returns a newly parsed and resolved preview for the submitted inputs, the browser discards the earlier preview, and only the newest preview's fingerprints can be applied

### Requirement: Transactional Stale-Safe Bulk Apply Modes
The system SHALL support exactly three save modes: `merge_add`, `replace_touched_sections`, and `replace_all`. Duplicate resolved normal rows with the same section, Oracle card, and exact-print preference MUST be grouped and quantity-summed before application; duplicate commander rows for the same Oracle card MUST produce at most one commander designation. A complete owner-scoped preview SHALL apply in one transaction only when its mode, the current entry-and-commander content fingerprint, and the preview fingerprint of a preview rebuilt at apply time still match; a detected content change or persistence failure SHALL leave the pre-apply construction unchanged.

#### Scenario: Merge-add import applies
- **WHEN** a complete merge-add preview is applied
- **THEN** the system adds imported quantities to matching existing entry keys, inserts new entry keys, appends only commanders not already designated, and preserves every unmentioned entry and commander

#### Scenario: Replace-touched-sections import applies
- **WHEN** a complete replace-touched-sections preview is applied
- **THEN** the system deletes and recreates only entry sections containing resolved imported rows, preserves all untouched entry sections, and replaces the commander list only when resolved commander rows are present

#### Scenario: Empty header does not clear a touched section
- **WHEN** replace-touched-sections input names a section but contains no resolved row in that section
- **THEN** the system does not treat that header alone as permission to delete the section's existing contents

#### Scenario: Replace-all import applies
- **WHEN** a complete replace-all preview is applied
- **THEN** the system removes all existing normal entries and commander designations and inserts only the resolved import construction

#### Scenario: Current construction still matches preview
- **WHEN** the owner applies a complete preview in its previewed mode and the deck's entries and commanders still match the preview fingerprint
- **THEN** the system commits the selected mode as one transaction and returns the refreshed deck plus the previewed mutation summary

#### Scenario: Entry or commander content changed after preview
- **WHEN** a sequential entry or commander mutation completes after preview so that entry quantity, entry presence, commander presence, commander designation identity, commander role, commander order, or print preference differs from the captured fingerprint
- **THEN** the system rejects the apply as stale before destructive work and requires the user to preview again

#### Scenario: Preview is incomplete or the mode differs at apply
- **WHEN** a caller attempts to apply an incomplete preview, or requests a mode other than the previewed mode
- **THEN** the system rejects the apply without mutating the deck

#### Scenario: Deck creation includes valid import text
- **WHEN** a user creates a deck with nonblank supported import text whose preview is complete
- **THEN** the system creates the deck and applies the import in one transaction

#### Scenario: Deck creation import is incomplete
- **WHEN** create-time import text has a parsing, catalog, resolution, or construction-integrity error
- **THEN** the system rolls back the deck creation and returns the incomplete preview for correction

### Requirement: Authenticated Paste And File Bulk-Edit Workflow
The system SHALL provide authenticated browser journeys to list and create decks, edit metadata, delete a deck, search the local catalog, add/update/remove section entries, set/remove commanders, and preview pasted or uploaded deck text. Existing-deck imports MUST remain pending until the owner explicitly saves a complete preview.

#### Scenario: Owner manages construction in the browser
- **WHEN** an authenticated owner opens a deck and uses catalog search or the section and commander controls
- **THEN** the browser shows the owner-scoped mainboard, sideboard, maybeboard, and separate commander construction and reflects successful mutations without exposing another user's deck

#### Scenario: Owner previews then saves an existing-deck import
- **WHEN** the owner previews supported pasted text or an accepted uploaded file
- **THEN** the browser shows matches, issues, warnings, and the mutation summary while stating that nothing has been saved, and persistence occurs only after the owner selects Save Changes

#### Scenario: Browser apply finds a stale preview
- **WHEN** the deck construction changes after preview and the owner selects Save Changes
- **THEN** the browser discards the stale preview, leaves current construction intact, and tells the owner to import the deck list again

### Requirement: Deck Construction Serialization
Every mutation of a deck's metadata, entries, or commander designations, including manual entry and commander changes, import apply, create-with-import, and deck deletion, SHALL first lock that deck's row with `SELECT … FOR UPDATE`, scoped to the authenticated owner, inside the mutation's transaction, and SHALL read the current entries and commanders only after the lock is held. Mutations of one deck MUST therefore serialize, while mutations of different decks MUST NOT block one another. Import apply MUST compare the deck content fingerprint only under that lock. The application MUST NOT take table-level locks on `deck_entries` or `deck_commanders`.

The deck content fingerprint SHALL be a SHA-256 over a canonical text of the sorted entry tuples (section, Oracle card, exact print, quantity) and the sorted commander tuples (position, role, Oracle card, exact print, designation identity). It is an opaque token.

A construction mutation that writes a row referencing a catalog Oracle card or print SHALL lock in one order: the deck row first, then `FOR KEY SHARE` on every referenced Oracle card and print row in ascending identifier order, through a published Catalog contract on the mutation's own transaction, and only then delete, insert, or update deck child rows. A PostgreSQL deadlock (`40P01`) in a construction mutation MUST roll back and retry the whole mutation once in a new transaction. If the retry is exhausted by a second deadlock, the mutation MUST write nothing and answer `409`: stale for an import apply or create-with-import, and a deck conflict for a manual mutation.

#### Scenario: An import apply deadlocks with a catalog replacement
- **WHEN** an apply and a catalog replacement that deletes an Oracle card the deck references deadlock, and PostgreSQL aborts the apply
- **THEN** the apply retries once from the deck lock with a rebuilt preview, and either commits its whole mode or answers stale, and the deck is never partially applied

#### Scenario: The retried apply deadlocks again
- **WHEN** the single retry of an apply also fails with a deadlock
- **THEN** the application answers stale, writes no entry or commander row, and retries no further

#### Scenario: A retried manual mutation deadlocks again
- **WHEN** the single retry of a manual entry or commander mutation also fails with a deadlock
- **THEN** the application answers `409` deck conflict, writes no entry or commander row, and retries no further

#### Scenario: A manual entry change races an import apply
- **WHEN** one connection applies a complete import preview while a second connection adds an entry to the same deck, and the add commits first
- **THEN** the apply waits for the deck lock, observes a changed fingerprint, rejects the apply as stale, and leaves the deck exactly as the add left it

#### Scenario: An import apply commits before a manual change
- **WHEN** the apply holds the deck lock first and a concurrent commander removal on the same deck waits behind it
- **THEN** the apply commits its whole mode, the removal then runs against the applied construction, and no partial apply is ever visible

#### Scenario: The same preview is applied twice concurrently
- **WHEN** two connections apply the same complete preview to the same deck at the same time
- **THEN** exactly one apply commits, and the other is rejected as stale without mutating the deck

#### Scenario: A deck is deleted during an apply
- **WHEN** the owner deletes a deck while an apply for it waits on the deck lock, or applies to a deck whose deletion has committed
- **THEN** the apply answers deck not found and writes no entry or commander row

#### Scenario: Mutations of different decks proceed independently
- **WHEN** an apply on one deck holds its deck lock
- **THEN** an entry change on another deck owned by the same or another user commits without waiting for that lock

### Requirement: Client-Held Import Preview And Verified Apply
The server SHALL hold no import preview between requests. A preview MUST run in one read-only `REPEATABLE READ` transaction, so its deck read, deck content fingerprint, and catalog resolution observe one snapshot. A preview response MUST carry the mode, the decoded source text, the source hash, the deck content fingerprint, a preview fingerprint, the resolved rows (none when the parse has an error), the issues, the mutation summary, and completeness. The preview fingerprint SHALL be a SHA-256 over a canonical text of the mode, the source hash, the deck content fingerprint, completeness, every row's line number, section, quantity, name, status, resolved Oracle card, and resolved print, and every issue's severity, code, line number, and message.

An apply request MUST carry the mode, the source text from the preview, the deck content fingerprint, and the preview fingerprint. Inside the apply transaction, after taking the deck lock, the application MUST compare the current deck content fingerprint, then re-parse and re-resolve the source text against the current catalog, rebuild the preview, and compare its fingerprint. A mismatch of either fingerprint MUST reject the apply as stale before any destructive statement. A rebuilt preview that is incomplete MUST reject the apply as incomplete. A foreign-key violation raised by a catalog row removed after resolution MUST roll the apply back and answer stale. Client-supplied Oracle card or print identifiers MUST NOT be trusted for an import.

The mode MUST be exactly one of `merge_add`, `replace_touched_sections`, or `replace_all` on both preview and apply. An absent, unknown, or aliased value, such as `merge` or `replace-all`, MUST be rejected as a validation failure on `mode` and MUST NOT fall back to another mode. Create-time import uses `replace_all`. Direct replacement across the command-zone boundary MUST remain unsupported.

Catalog resolution for one preview MUST use set-based lookups whose results equal resolving each row alone, and MUST NOT issue one catalog query per row. Ambiguity candidates SHALL be ordered by Oracle name and then identifier. Resolution MUST gate on general catalog readiness, a completed import with at least one set, and MUST NOT require the full Commander catalog selection.

#### Scenario: Apply a fresh preview
- **WHEN** the owner applies a complete preview whose deck and preview fingerprints still match the current deck and a rebuilt preview
- **THEN** the selected mode commits in one transaction, and the response returns the refreshed deck and the previewed mutation summary

#### Scenario: The catalog changes between preview and apply
- **WHEN** a catalog import replaces the catalog after a complete preview so that a row now resolves to another Oracle card or print, or no longer resolves
- **THEN** the rebuilt preview fingerprint differs, the apply is rejected as stale, and the deck is unchanged

#### Scenario: A forged apply changes the resolved rows
- **WHEN** an apply request carries a preview fingerprint that does not match the preview rebuilt from its source text, mode, and the current deck
- **THEN** the apply is rejected as stale and the deck is unchanged

#### Scenario: Submit an unknown or aliased mode
- **WHEN** a preview or apply request names the mode `merge`, `replace-all`, an empty value, or any value outside the three tokens
- **THEN** the application answers a validation failure on `mode` and builds no preview and applies nothing

#### Scenario: Preview an upload that is not UTF-8
- **WHEN** the owner previews an upload with an accepted extension whose bytes are not valid UTF-8
- **THEN** the application returns an incomplete preview with the `invalid_encoding` issue and a null source text, not a transport failure

#### Scenario: Preview a quantity beyond the stored range
- **WHEN** an entry row's quantity, a grouped entry quantity, or a merge-add sum with an existing entry exceeds 2,147,483,647, while commander-row quantities are ignored
- **THEN** the parse still accepts the row, preview assembly adds a `quantity_too_large` error after the resolution issues on the first line contributing to that quantity, the preview is incomplete, and no apply can write it

#### Scenario: Preview a list with a parse error
- **WHEN** the text has at least one parse error and other valid rows
- **THEN** the preview resolves no row, lists each parse error once, and is incomplete

#### Scenario: Preview against a partial catalog selection
- **WHEN** the latest completed catalog import has at least one set but is not the full Commander selection
- **THEN** the preview resolves rows against it and reports no catalog-not-synchronized issue

#### Scenario: Resolve a maximum-size list
- **WHEN** a 1,000-line list is previewed against an available catalog
- **THEN** resolution issues a bounded number of catalog queries independent of the row count, and each row's outcome equals the outcome of resolving that row alone

### Requirement: Deck Browser Transport
Deck behavior SHALL be served only through session-protected `/app-api/decks/**` operations under the authenticated-user policy, with antiforgery protection on unsafe methods and Problem Details failures. Because no public `/api/v1` resource mirrors them, every field name, request member, Problem extension member, and validation field key MUST be camelCase; enumerated values stay lowercase snake_case tokens.

| Operation | Purpose |
| --- | --- |
| `GET /app-api/decks` | the owner's decks, ordered by last update descending, then creation descending, then case-folded name |
| `POST /app-api/decks` | create a deck, optionally with create-time import text |
| `GET`, `PATCH`, `DELETE /app-api/decks/{id}` | read the workspace, update metadata, delete the deck |
| `PUT /app-api/decks/{id}/entries` | add or replace the quantity of the entry identified by section, Oracle card, and exact print |
| `PATCH`, `DELETE /app-api/decks/{id}/entries/{entryId}` | change an entry's quantity, where zero removes it, or remove it |
| `POST /app-api/decks/{id}/commanders` and `DELETE /app-api/decks/{id}/commanders/{commanderId}` | designate or remove a commander |
| `POST /app-api/decks/{id}/import/preview` and `/import/preview-file` | preview pasted JSON text, or one multipart file upload |
| `POST /app-api/decks/{id}/import/apply` | apply a client-held preview |

Every query MUST be scoped to the authenticated owner. A missing deck, another user's deck, and a malformed identifier MUST all answer `404` with the Problem type `urn:grimoire:problem:deck-not-found`, indistinguishably, and an entry or commander identifier that does not belong to the addressed owned deck MUST answer `404` with `urn:grimoire:problem:deck-item-not-found`. Field validation MUST answer `400` with the existing validation Problem type and camelCase field keys. A stale apply MUST answer `409` with `urn:grimoire:problem:deck-import-stale`. An incomplete apply, or a create whose import text yields an incomplete preview, MUST answer `422` with `urn:grimoire:problem:deck-import-incomplete` carrying the preview as an extension member, and the create MUST roll back. A request body over 512 KiB MUST answer `413` with the existing payload-too-large Problem type; pasted text or an uploaded file over the 128,000-byte import limit but within the body limit MUST instead produce an incomplete preview with the `input_too_large` issue. A manual mutation whose deadlock retry is exhausted MUST answer `409` with `urn:grimoire:problem:deck-conflict`. When the deck feature is unavailable, every operation MUST answer `503` with `urn:grimoire:problem:decks-unavailable` carrying `decksState`. Construction mutations and metadata updates MUST answer `200` with the refreshed workspace, including its deck content fingerprint, a create MUST answer `201` with the new workspace, and a deck deletion MUST answer `204`.

The public `/api/v1` surface MUST gain no deck, deck import, or banlist operation without a separately approved versioned product and API change.

#### Scenario: Address another user's deck
- **WHEN** a signed-in user reads, updates, deletes, edits entries or commanders of, previews into, or applies into a deck owned by another user
- **THEN** the application answers `404` `deck-not-found` exactly as it does for a nonexistent or malformed identifier, and nothing changes

#### Scenario: Address another deck's entry
- **WHEN** the owner updates or removes an entry or commander identifier that belongs to a different deck, including another deck the same owner holds
- **THEN** the application answers `404` `deck-item-not-found` and neither deck changes

#### Scenario: Add an entry whose print belongs to another Oracle card
- **WHEN** the owner puts an entry whose exact print's Oracle card differs from its Oracle card identifier
- **THEN** the application answers `400` on `catalogPrintId` and the deck is unchanged

#### Scenario: Call the deck transport with a bearer token
- **WHEN** a caller with a valid bearer token and no browser session calls any `/app-api/decks/**` operation
- **THEN** the application answers `401` Problem Details without reading or writing deck data

#### Scenario: Create a deck with incomplete import text
- **WHEN** the owner creates a deck whose create-time import text has a parsing, catalog, resolution, or construction-integrity error
- **THEN** the application answers `422` `deck-import-incomplete` with the incomplete preview, and no deck row exists afterwards

#### Scenario: Upload an oversized file within the body limit
- **WHEN** the owner uploads a 200,000-byte `.txt` file for preview
- **THEN** the application returns an incomplete preview with the size input issue instead of `413`

#### Scenario: Enumerate the public operations with decks in place
- **WHEN** the committed public OpenAPI document and the `/api/v1` route table are examined
- **THEN** they contain no deck, deck import, or banlist operation, and the bounded public REST surface is unchanged

### Requirement: Commander Validation Contract
The `Decks` feature SHALL publish an in-process, owner-scoped Commander validation contract that returns the Commander validation report that "Commander Construction, Command-Zone Separation, And Banlist Readiness" describes (status, errors, warnings, and facts) for one deck, and a deck construction reader. No browser operation SHALL expose the validation report.

The construction reader SHALL return, for one owned deck, the deck's identifier, name, format, `inserted_at`, and `updated_at` at second precision, and its content fingerprint; each entry's identifier, section, Oracle card identifier, exact print identifier or none, and quantity; and each commander's identifier, position, role, designation identifier, Oracle card identifier, exact print identifier or none, and `inserted_at`. These are the fields the Commander playtester hashes and sorts on. Every `inserted_at` and `updated_at` the application writes to a deck, entry, or commander row MUST be truncated to whole seconds before it is written and MUST NOT be left to the second-precision column, which rounds. The reader SHALL also list the caller's Commander-format decks as summaries (identifier, name, format, `inserted_at`, and `updated_at`), ordered by PostgreSQL `lower(name)` and then `inserted_at`, both ascending. Both reads MUST be scoped to the caller, and another user's or a missing deck MUST answer not found.

The default validation form MUST read the latest completed Commander banlist snapshot and the Commander catalog readiness contract at call time. An explicit-input form MUST compute the same report from caller-supplied inputs and read nothing: a construction returned by the reader, the `Grimoire.GameRules` card facts for its Oracle cards, an optional banlist snapshot with its entries, and the Commander-ready flag. With no snapshot it MUST record the banlist-snapshot warning and no card-specific ban.

The report MUST build each card's snapshot with the card-snapshot normalizer in `Grimoire.GameRules`, from the card facts the Catalog feature publishes, and MUST take its capability-support warnings and capability bundle version from that library's capability bundle. The `Decks` feature MUST NOT reimplement either. Both forms MUST produce the same checks, error and warning codes, card targets, and facts for the same construction, card facts, banlist snapshot, and readiness flag.

#### Scenario: Report unsupported card capabilities
- **WHEN** a valid Commander deck contains a card the current capability bundle does not support
- **THEN** the report stays valid and carries an unsupported-capability warning for that card with the bundle's version

#### Scenario: Validate an owned deck through the contract
- **WHEN** another feature requests the Commander validation report for a deck the caller owns
- **THEN** it receives the Commander validation report computed from the current construction, the latest completed Commander banlist snapshot, and Commander catalog readiness

#### Scenario: Validate with explicit inputs
- **WHEN** another feature passes a construction it read through the reader, its card facts, no banlist snapshot, and a Commander-ready flag
- **THEN** the report equals the default form's report for that construction with no banlist snapshot and that flag, carries the banlist-snapshot warning and no card-specific ban, and no table is read

#### Scenario: Validate another user's deck through the contract
- **WHEN** the contract is called for a deck the caller does not own
- **THEN** it answers not found and computes nothing

#### Scenario: Read constructions and Commander deck summaries
- **WHEN** another feature reads an owned deck's construction and lists the caller's Commander decks
- **THEN** the construction carries every listed field with `updated_at` at second precision, and the summaries list only the caller's Commander decks in `lower(name)` then `inserted_at` order

#### Scenario: Write a deck timestamp late in a second
- **WHEN** a deck's metadata update commits while the injected clock reads 12:00:00.700 UTC
- **THEN** `decks.updated_at` stores 12:00:00, not 12:00:01, and the construction reader returns 12:00:00

### Requirement: Commander Banlist Read Access
The `Decks` feature SHALL read the `mtg_banlist_snapshots` and `mtg_banlist_entries` tables through a reader that selects the latest completed snapshot for a format, preferring the latest effective date over an undated snapshot and ordering undated snapshots by second-truncated ingestion time, and Commander validation SHALL use that reader. The `Decks` feature SHALL publish that reader as an in-process contract that returns the snapshot (identifier, format, source kind, source URI, source version, source SHA-256, effective date, status, ingestion time, entry count, and unresolved entry count) with its entries (Oracle card identifier, source name, normalized name, restriction kind, condition text, category, resolution status, and resolution notes) ordered by normalized name and then source name. The web role MUST hold only `SELECT` on both tables, granted by the deck shape step, until the Commander playtesting rules shape step at order 900 is registered; from that step onward the web role MUST hold exactly `SELECT` and `INSERT` on both, the `INSERT` granted by that rules shape step in its own grant list for its banlist writer, never by the `Decks` feature, and no code MAY update or delete a banlist row. The `Decks` feature MUST NOT write either table and MUST NOT provide a banlist ingestion service, browser operation, public API operation, or command-line seam; banlist writing and ingestion belong to the `Playtesting` feature's `banlist-ingest` runtime mode, the only runtime mode that inserts into either table, and no browser or public API operation ingests or lists banlist snapshots.

#### Scenario: Select the latest snapshot
- **WHEN** completed dated and undated Commander snapshots exist
- **THEN** the reader prefers the latest effective date, then the latest second-truncated ingestion time, as "Versioned Rules And Banlist Provenance Without Verbatim Redistribution" specifies

#### Scenario: Read the published banlist contract
- **WHEN** another feature reads the latest Commander snapshot through the published reader
- **THEN** it receives the snapshot's listed fields and its entries in normalized-name then source-name order, and nothing is written

#### Scenario: Validate without a banlist snapshot
- **WHEN** no completed Commander banlist snapshot exists
- **THEN** Commander validation records the banlist-snapshot warning and the reader writes nothing

#### Scenario: Attempt a banlist write as the web role
- **WHEN** application code running as the web role inserts, updates, or deletes a banlist snapshot or entry before the playtesting rules shape step is registered, or updates or deletes one after it
- **THEN** PostgreSQL refuses the statement for lack of privilege and no banlist row changes

#### Scenario: Reach the banlist from outside the process
- **WHEN** the route table, the public document, and the runtime modes are examined
- **THEN** no operation or mode of the `Decks` feature ingests or lists banlist snapshots, and `banlist-ingest` is the only runtime mode that inserts them

### Requirement: Deck Rows Across Catalog Replacement
The deck and banlist foreign keys into the catalog SHALL use these delete actions: `deck_entries.oracle_card_id` and `deck_commanders.oracle_card_id` cascade, while `deck_entries.catalog_print_id`, `deck_commanders.catalog_print_id`, and `mtg_banlist_entries.oracle_card_id` set null. A catalog replacement that removes a referenced Oracle card or print MUST apply exactly those actions inside the replacement transaction and MUST leave every other deck and banlist row unchanged.

When setting an entry's exact print to null would duplicate an existing entry with no exact print for the same deck, section, and Oracle card, the replacement MUST fail and roll back, its audit MUST be marked failed with a bounded error that names the deck entry uniqueness constraint, and no deck row may change.

#### Scenario: Replace a catalog that drops a referenced print
- **WHEN** a catalog import removes a print that a deck entry, a commander, and nothing else reference as their exact print
- **THEN** the import completes, both exact-print preferences become null, and their quantities, sections, and Oracle cards are unchanged

#### Scenario: Replace a catalog that drops a referenced Oracle card
- **WHEN** a catalog import removes an Oracle card that a deck entry, a commander, and a resolved banlist entry reference
- **THEN** the import completes, the deck entry and the commander are deleted, and the banlist entry remains with a null Oracle card

#### Scenario: Replace a catalog that collides a deck entry
- **WHEN** a catalog import removes print X while one deck has both an entry with exact print X and an entry with no exact print for the same section and Oracle card
- **THEN** the import rolls back, its audit is failed with an error naming the deck entry uniqueness constraint, and the catalog and deck rows are unchanged

### Requirement: Deck Ownership, Value, And Composition Report
The system SHALL compute an owner-scoped deck report at read time from the deck's normal entries, excluding commanders. Entries SHALL be grouped by Oracle card. The owned quantity of an Oracle card SHALL be the number of the owner's collection copies whose catalog print belongs to that Oracle card, and it SHALL be allocated to that card's entries in mainboard, sideboard, then maybeboard order, and within a section by entry creation time and then entry identifier, so no copy counts twice. Each entry SHALL report its required, owned, and missing quantities; its display print, which is its exact print preference when it has one or else the Oracle card's featured print; that print's USD price anchor, or none; its owned and missing value; its mana value and curve bucket; its color identity; and its legality status in the deck's format. The report SHALL total the required, owned, and missing quantities, the owned and missing value, the quantities and entry count without a price anchor, the curve buckets `0` through `5` and `6+` with an unavailable count, the color totals for white, blue, black, red, green, and colorless with an unavailable count, and the legality counts for `legal`, `not_legal`, `restricted`, `banned`, and `unavailable`. Owned quantities SHALL come from the Collection feature's owned-copy count contract; while that contract reports the collection unavailable, every owned and missing quantity and value MUST be reported as unknown rather than zero, and the rest of the report MUST still be computed.

#### Scenario: Price an entry from its exact print preference
- **WHEN** an entry has an exact print preference whose USD price differs from the price of its Oracle card's featured print
- **THEN** the entry's display print is the preferred print and its price anchor is that print's USD price

#### Scenario: Price an entry without a print preference
- **WHEN** an entry has no exact print preference
- **THEN** its display print is the Oracle card's featured print, and an Oracle card without a featured print yields no price anchor

#### Scenario: Report while ownership is unavailable
- **WHEN** the application computes a report while the Collection owned-copy count contract reports the collection unavailable
- **THEN** every owned and missing quantity and value is unknown, and the price anchors, curve, color, and legality totals are still reported

#### Scenario: Allocate owned copies across sections
- **WHEN** a deck has three mainboard and two sideboard copies of one Oracle card and the owner's collection holds four copies of its prints
- **THEN** the mainboard entry reports three owned and zero missing, and the sideboard entry reports one owned and one missing

#### Scenario: Allocate owned copies within a section
- **WHEN** one section holds two entries of the same Oracle card with different exact prints, created at different times, and the owner holds fewer copies than they require together
- **THEN** the earlier-created entry is filled first, and entries created in the same second are filled in identifier order

#### Scenario: Count only the owner's copies
- **WHEN** another user owns copies of an Oracle card in the deck
- **THEN** those copies never contribute to the owned quantity

#### Scenario: Report an entry without a price anchor
- **WHEN** an entry's display print has no USD price
- **THEN** the entry contributes no value, and its owned and missing quantities and the entry itself are counted as without a price anchor

#### Scenario: Report composition and legality
- **WHEN** a deck contains cards across mana values, colors, and legality statuses for its format
- **THEN** the curve, color, and legality totals sum the required quantities in their fixed orders; a card whose `color_identity` key is absent or holds an empty list counts as colorless, a card whose `color_identity` is null or holds no known color counts as color-unavailable, and cards without a mana value or a legality for the format count as unavailable

### Requirement: Deck Legality Waits For Current Catalog Data
The system SHALL withhold a card's stored legalities from the card facts it supplies for a deck's report and Commander validation when those legalities may still be the provider's pre-release placeholders. A card's gameplay prints SHALL be its base prints and variations, not special prints; a print is released by the catalog's release rule. The legalities SHALL be withheld when either holds:

- the card has no released gameplay print; or
- the catalog data date (catalog-management "Catalog Data Date") is known, at least one released gameplay print has a stored release date, and the earliest such stored date is on or after the catalog data date's UTC calendar date.

Otherwise the stored legalities SHALL be used, including when the catalog data date is unknown or no released gameplay print has a stored release date. A withheld card SHALL be treated as having an empty legality map, so the report counts its required quantity as `unavailable` legality, and Commander validation reports the `commander_legality_unavailable` warning instead of a legality error.

#### Scenario: Report a card released after the catalog data
- **WHEN** a Commander deck holds a card whose earliest released gameplay print was released on 2026-11-20, the catalog data is dated 2026-11-19, and the stored Commander legality is `not_legal`
- **THEN** the entry's legality is `unavailable` and its required quantity counts toward the `unavailable` total, not `not_legal`

#### Scenario: Catalog data dated on the release day
- **WHEN** the catalog data is dated on the same UTC day as the card's earliest release
- **THEN** the card's legalities are withheld

#### Scenario: Catalog data dated after the release
- **WHEN** the catalog data is dated the day after the card's earliest release
- **THEN** the stored legality is reported

#### Scenario: A recent reprint of an older card
- **WHEN** a card was first released years before the catalog data date and its newest print was released after it
- **THEN** the stored legality is reported

#### Scenario: A card that has not been released
- **WHEN** a deck holds a card none of whose gameplay prints is released yet, whatever the catalog data date
- **THEN** the card's legalities are withheld

#### Scenario: Unknown catalog data date
- **WHEN** the latest completed import recorded no source update time and the card has a released gameplay print
- **THEN** the stored legality is reported

#### Scenario: Validate a Commander deck with a withheld legality
- **WHEN** a Commander deck's validation includes a card whose legalities are withheld and whose stored Commander legality is `not_legal`
- **THEN** the report carries the `commander_legality_unavailable` warning for that card and no legality error, so the card alone does not make the deck invalid
