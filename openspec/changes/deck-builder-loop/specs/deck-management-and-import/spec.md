## ADDED Requirements

### Requirement: Add Copies To A Deck Entry
The system SHALL let the owner add copies to a deck in one atomic step, identified by section, Oracle card, and optional exact print. Under the deck lock ("Deck Construction Serialization"), the step SHALL add the requested quantity to the entry with that section, Oracle card, and exact print preference when one exists, and otherwise SHALL create that entry with the requested quantity. The requested quantity MUST be an integer from 1 to 100 and SHALL default to 1. The step SHALL apply the same validation as setting an entry's quantity: a print whose Oracle card differs, an unknown section, a nonexistent Oracle card or print, and a card designated as a commander in that deck MUST be rejected without a write. A resulting quantity above 2,147,483,647 MUST answer `400` on `quantity`.

#### Scenario: Add one copy of a card the deck already holds
- **WHEN** the deck's mainboard holds three Lightning Bolt with no print preference and the owner adds one copy of Lightning Bolt to the mainboard with no print
- **THEN** that entry holds four copies and no second entry exists

#### Scenario: Add a copy with a different print
- **WHEN** the mainboard holds Lightning Bolt with no print preference and the owner adds one copy of Lightning Bolt with an exact print
- **THEN** a second mainboard entry with that print and one copy exists, and the first entry is unchanged

#### Scenario: Two adds race
- **WHEN** two connections each add one copy of the same card to the same section of a deck that holds two, at the same time
- **THEN** both commit in turn and the entry holds four copies

#### Scenario: Add a card designated as the commander
- **WHEN** the owner adds a copy of the deck's commander to its mainboard
- **THEN** the application answers `400` and the deck is unchanged

#### Scenario: Add more than the bound
- **WHEN** the owner requests 101 copies
- **THEN** the application answers `400` on `quantity` and the deck is unchanged

### Requirement: Deck Version Precondition
Every manual construction mutation (setting an entry, adding copies, changing an entry's quantity, removing an entry, designating a commander, and removing a commander) SHALL accept an optional `If-Match` request header holding one strong entity tag whose value is a deck content fingerprint. When the header is present, the mutation SHALL compare it with the fingerprint of the content it read under the deck lock, before it writes, and on every deadlock retry. A different fingerprint MUST answer `412` with the Problem type `urn:grimoire:problem:deck-changed` and write nothing. `If-Match: *` SHALL match any existing owned deck. A header that is not `*` and not exactly one strong entity tag MUST answer `400` on `ifMatch` and write nothing. A mutation SHALL answer in this order: a transport-level shape error in the body or header (a missing or wrongly typed member, a malformed identifier, or a malformed `If-Match`) `400`, then deck not found `404`, then a failed precondition `412`, then item not found `404` and every value validation done under the deck lock `400`. Without the header, a mutation SHALL behave as before. Every workspace answer, from a read, a mutation, or an import apply, SHALL carry an `ETag` header holding its deck content fingerprint as a strong entity tag. A manual construction mutation's workspace answer SHALL describe the content its own transaction committed, read inside that transaction before commit, so its fingerprint never includes a change committed after it. Metadata updates, deck deletion, import apply, and create SHALL NOT read `If-Match`; import apply keeps its own fingerprint check.

#### Scenario: Undo after another tab changed the deck
- **WHEN** the owner removes a card in one tab, adds a card to the same deck in a second tab, and then sends the first tab's reversing request with `If-Match` set to the fingerprint the removal answered
- **THEN** the application answers `412` `deck-changed`, and the deck still holds exactly what the second tab left

#### Scenario: Undo with the current fingerprint
- **WHEN** the owner sends a reversing request with `If-Match` set to the fingerprint of the deck's current content
- **THEN** the mutation commits and the answer's `ETag` holds the new fingerprint

#### Scenario: A precondition races a concurrent add
- **WHEN** a request with a matching `If-Match` and a second add to the same deck are sent together, and the add takes the deck lock first
- **THEN** the conditional request answers `412` and writes nothing

#### Scenario: A change lands between a mutation's commit and its answer
- **WHEN** a removal commits and another connection adds a card to the same deck before the removal's answer is built
- **THEN** the removal's answer and `ETag` describe the deck as the removal left it, and an Undo sent with that `ETag` answers `412`

#### Scenario: Undo a change to an entry another tab removed
- **WHEN** a reversing `PATCH` with a fingerprint the deck no longer has addresses an entry that was removed since
- **THEN** the application answers `412` `deck-changed`, not `404`

#### Scenario: Send a malformed precondition
- **WHEN** a mutation carries `If-Match: W/"abc"` or two entity tags
- **THEN** the application answers `400` on `ifMatch` and the deck is unchanged

### Requirement: Deck Check
The deck workspace SHALL carry a deck check for its format, computed from the same construction the workspace describes (for a read, the current construction; for a manual construction mutation's answer, the content that mutation committed), whenever the deck report is computed, and absent whenever the report is absent. A deck check SHALL have a kind, the format token, whether card legality was checked, a status (`legal` or `not_legal`), its errors and its warnings in check order, each with a code, a sentence, and the detail members its code sets, and the facts mainboard quantity, sideboard quantity, commander count, and total playable quantity. The status SHALL be `not_legal` exactly when there is at least one error.

- **`commander`** (Commander decks): the errors, warnings, codes, and facts of the Commander validation report ("Commander Validation Contract") for the same construction at the same moment.
- **`constructed`** (Standard, Pioneer, Modern, Legacy, Vintage, Pauper, Explorer, Historic, Timeless, and Alchemy): the checks of "Constructed Deck Check".
- **`legality_only`** (Brawl and Oathbreaker): only the card legality checks of "Constructed Deck Check", over the entries and the commander designations; deck size, sideboard, copy, commander, and signature spell rules are not checked.

A constructed check SHALL ignore commander designations except to count them in the facts.

Explorer has no card legalities in the catalog data, so an Explorer check SHALL run only the size, sideboard, and copy checks, SHALL report card legality as not checked, and SHALL report no card legality code. The deck check MUST use the same card legalities as the deck report, including the legalities withheld by "Deck Legality Waits For Current Catalog Data". Maybeboard cards MUST NOT count toward any check.

#### Scenario: Read the check of a legal Commander deck
- **WHEN** the owner reads a Commander deck with one eligible commander and 99 legal singleton cards within its color identity
- **THEN** the workspace's deck check has kind `commander`, status `legal`, no errors, and total playable quantity 100

#### Scenario: Read the check while the catalog is unavailable
- **WHEN** the workspace is read while the catalog cannot be read
- **THEN** the workspace has no report and no deck check, and still has its entries and fingerprint

#### Scenario: Read an Explorer deck's check
- **WHEN** the owner reads a 60-card Explorer deck within the copy limits
- **THEN** the deck check has kind `constructed`, status `legal`, card legality not checked, and no `card_legality_unavailable` warning

#### Scenario: Read a Brawl deck's check
- **WHEN** the owner reads a 40-card Brawl deck with one card not legal in Brawl
- **THEN** the deck check has kind `legality_only`, status `not_legal`, and one `card_not_legal` error naming that card, and no size error

### Requirement: Constructed Deck Check
For a constructed deck check, the system SHALL report these errors, in this order:

- `mainboard_too_small` when the mainboard holds fewer than 60 cards, with the mainboard quantity;
- `sideboard_too_large` when the sideboard holds more than 15 cards, with the sideboard quantity;
- `too_many_copies` for each card name whose mainboard and sideboard copies together exceed its limit, with the name and the quantity, where the limit is 4, no limit for a basic land or a card whose Oracle text says a deck can have any number of cards with its name, and seven for a card whose Oracle text says a deck can have up to seven cards with its name, matched without regard to case;
- `restricted_over_limit`, in any constructed format, for each card name whose legality in that format is `restricted` and whose copies together exceed 1, with the name and the quantity; such a card is not also reported as `too_many_copies`;
- `card_banned` for each card name whose legality in the format is `banned`, and `card_not_legal` for each whose legality is `not_legal`, with the name.

It SHALL report the warning `card_legality_unavailable` for each card name whose legality is unavailable, with the name. Cards SHALL be grouped by the same normalized name the Commander singleton check groups by. A legality-only check reports only `card_banned`, `card_not_legal`, and `card_legality_unavailable`.

#### Scenario: Check a 58-card Modern deck
- **WHEN** a Modern deck holds 58 mainboard cards and no sideboard
- **THEN** the deck check is `not_legal` with one `mainboard_too_small` error carrying 58

#### Scenario: Count copies across mainboard and sideboard
- **WHEN** a Modern deck holds three Lightning Bolt in the mainboard and two in the sideboard
- **THEN** the deck check has a `too_many_copies` error for Lightning Bolt with quantity 5

#### Scenario: Allow any number of a card that says so
- **WHEN** a Standard deck holds 20 basic Mountains and 12 copies of a card whose Oracle text says a deck can have any number of cards with its name
- **THEN** neither card has a `too_many_copies` error

#### Scenario: Restricted card in Vintage
- **WHEN** a Vintage deck holds two copies of a card restricted in Vintage
- **THEN** the deck check has a `restricted_over_limit` error with quantity 2, and one copy has no error

#### Scenario: Restricted card in Timeless
- **WHEN** a Timeless deck holds four copies of a card whose Timeless legality is `restricted`
- **THEN** the deck check has a `restricted_over_limit` error with quantity 4 and no `too_many_copies` error for it

#### Scenario: Ignore the maybeboard
- **WHEN** a 60-card Pauper deck's maybeboard holds a fifth copy of a mainboard card and a banned card
- **THEN** the deck check is `legal`

#### Scenario: Card legality not known yet
- **WHEN** a Standard deck holds a card whose legalities are withheld because it was released on or after the catalog data date
- **THEN** the deck check has a `card_legality_unavailable` warning for it and no error for it

## MODIFIED Requirements

### Requirement: Deck Construction Serialization
Every mutation of a deck's metadata, entries, or commander designations, including manual entry and commander changes, import apply, create-with-import, and deck deletion, SHALL first lock that deck's row with `SELECT … FOR UPDATE`, scoped to the authenticated owner, inside the mutation's transaction, and SHALL read the current entries and commanders only after the lock is held. Mutations of one deck MUST therefore serialize, while mutations of different decks MUST NOT block one another. Import apply, and a manual mutation that carries a version precondition ("Deck Version Precondition"), MUST compare the deck content fingerprint only under that lock. The application MUST NOT take table-level locks on `deck_entries` or `deck_commanders`.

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

#### Scenario: A conditional manual mutation waits behind another change
- **WHEN** a manual mutation with a version precondition waits on the deck lock held by an entry change on the same deck, and the precondition held when it was sent
- **THEN** it compares the fingerprint after the lock is granted, finds it changed, answers `412`, and writes nothing

#### Scenario: Mutations of different decks proceed independently
- **WHEN** an apply on one deck holds its deck lock
- **THEN** an entry change on another deck owned by the same or another user commits without waiting for that lock

### Requirement: Deck Browser Transport
Deck behavior SHALL be served only through session-protected `/app-api/decks/**` operations under the authenticated-user policy, with antiforgery protection on unsafe methods and Problem Details failures. Because no public `/api/v1` resource mirrors them, every field name, request member, Problem extension member, and validation field key MUST be camelCase; enumerated values stay lowercase snake_case tokens.

| Operation | Purpose |
| --- | --- |
| `GET /app-api/decks` | the owner's decks, ordered by last update descending, then creation descending, then case-folded name |
| `POST /app-api/decks` | create a deck, optionally with create-time import text |
| `GET`, `PATCH`, `DELETE /app-api/decks/{id}` | read the workspace, update metadata, delete the deck |
| `PUT /app-api/decks/{id}/entries` | add or replace the quantity of the entry identified by section, Oracle card, and exact print |
| `POST /app-api/decks/{id}/entries` | add copies to the entry identified by section, Oracle card, and exact print, creating it when absent ("Add Copies To A Deck Entry") |
| `PATCH`, `DELETE /app-api/decks/{id}/entries/{entryId}` | change an entry's quantity, where zero removes it, or remove it |
| `POST /app-api/decks/{id}/commanders` and `DELETE /app-api/decks/{id}/commanders/{commanderId}` | designate or remove a commander |
| `POST /app-api/decks/{id}/import/preview` and `/import/preview-file` | preview pasted JSON text, or one multipart file upload |
| `POST /app-api/decks/{id}/import/apply` | apply a client-held preview |

Every query MUST be scoped to the authenticated owner. A missing deck, another user's deck, and a malformed identifier MUST all answer `404` with the Problem type `urn:grimoire:problem:deck-not-found`, indistinguishably, and an entry or commander identifier that does not belong to the addressed owned deck MUST answer `404` with `urn:grimoire:problem:deck-item-not-found`. Field validation MUST answer `400` with the existing validation Problem type and camelCase field keys. A stale apply MUST answer `409` with `urn:grimoire:problem:deck-import-stale`. An incomplete apply, or a create whose import text yields an incomplete preview, MUST answer `422` with `urn:grimoire:problem:deck-import-incomplete` carrying the preview as an extension member, and the create MUST roll back. A request body over 512 KiB MUST answer `413` with the existing payload-too-large Problem type; pasted text or an uploaded file over the 128,000-byte import limit but within the body limit MUST instead produce an incomplete preview with the `input_too_large` issue. A manual mutation whose deadlock retry is exhausted MUST answer `409` with `urn:grimoire:problem:deck-conflict`. A manual mutation whose version precondition fails MUST answer `412` with `urn:grimoire:problem:deck-changed` ("Deck Version Precondition"). When the deck feature is unavailable, every operation MUST answer `503` with `urn:grimoire:problem:decks-unavailable` carrying `decksState`. Construction mutations and metadata updates MUST answer `200` with the refreshed workspace, including its deck content fingerprint and its deck check ("Deck Check"), every workspace answer MUST carry the fingerprint as its `ETag`, a create MUST answer `201` with the new workspace, and a deck deletion MUST answer `204`.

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

#### Scenario: Add copies with a stale precondition
- **WHEN** the owner adds copies with an `If-Match` fingerprint the deck no longer has
- **THEN** the application answers `412` `deck-changed` and the deck is unchanged

#### Scenario: Enumerate the public operations with decks in place
- **WHEN** the committed public OpenAPI document and the `/api/v1` route table are examined
- **THEN** they contain no deck, deck import, or banlist operation, and the bounded public REST surface is unchanged

### Requirement: Commander Validation Contract
The `Decks` feature SHALL publish an in-process, owner-scoped Commander validation contract that returns the Commander validation report that "Commander Construction, Command-Zone Separation, And Banlist Readiness" describes (status, errors, warnings, and facts) for one deck, and a deck construction reader. The browser SHALL see the validation report only as a Commander deck's deck check in the workspace ("Deck Check"); no other browser operation SHALL expose it.

The construction reader SHALL return, for one owned deck, the deck's identifier, name, format, `inserted_at`, and `updated_at` at second precision, and its content fingerprint; each entry's identifier, section, Oracle card identifier, exact print identifier or none, and quantity; and each commander's identifier, position, role, designation identifier, Oracle card identifier, exact print identifier or none, and `inserted_at`. These are the fields the Commander playtester hashes and sorts on. Every `inserted_at` and `updated_at` the application writes to a deck, entry, or commander row MUST be truncated to whole seconds before it is written and MUST NOT be left to the second-precision column, which rounds. The reader SHALL also list the caller's Commander-format decks as summaries (identifier, name, format, `inserted_at`, and `updated_at`), ordered by PostgreSQL `lower(name)` and then `inserted_at`, both ascending. Both reads MUST be scoped to the caller, and another user's or a missing deck MUST answer not found.

The default validation form MUST read the latest completed Commander banlist snapshot and the Commander catalog readiness contract at call time. An explicit-input form MUST compute the same report from caller-supplied inputs and read nothing: a construction returned by the reader or built by the `Decks` feature from content it read in one snapshot or under the deck lock, the `Grimoire.GameRules` card facts for its Oracle cards, an optional banlist snapshot with its entries, and the Commander-ready flag. With no snapshot it MUST record the banlist-snapshot warning and no card-specific ban.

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


#### Scenario: See the Commander report in the workspace
- **WHEN** the owner reads a Commander deck whose mainboard holds 97 cards
- **THEN** the workspace's deck check carries the report's `invalid_deck_size` error with total playable quantity 98, exactly as the contract's default form reports it
