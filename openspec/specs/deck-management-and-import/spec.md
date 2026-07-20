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
The system SHALL build an owner-scoped preview before changing an existing deck. The preview MUST preserve parsed and resolved rows, line-level errors and warnings, source identity, the normalized selected mode, the current entry-and-commander content fingerprint, and an insert/update/delete summary. A preview SHALL be complete only when it has at least one row and no error-severity issue; warnings alone MUST NOT block completion. Apply eligibility SHALL use ownership, preview completeness, normalized mode equality, and the content fingerprint.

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
- **THEN** the system replaces the server-held preview with a newly parsed and resolved preview for the submitted inputs

### Requirement: Transactional Stale-Safe Bulk Apply Modes
The system SHALL support exactly three normalized save behaviors: merge-add, replace-touched-sections, and replace-all. Duplicate resolved normal rows with the same section, Oracle card, and exact-print preference MUST be grouped and quantity-summed before application; duplicate commander rows for the same Oracle card MUST produce at most one commander designation. A complete owner-scoped preview SHALL apply in one transaction only when its normalized mode and current entry-and-commander fingerprint still match; a detected sequential content change or persistence failure SHALL leave the pre-apply construction unchanged.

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

#### Scenario: Preview is incomplete or normalized mode differs at apply
- **WHEN** a caller attempts to apply an incomplete preview or a requested mode normalizes to a mode other than the previewed mode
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
