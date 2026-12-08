## Context

Change 4 of the product roadmap. The owner's review on 12/8/2026 found four problems: building a deck is form-filling rather than a loop, nothing adds a card to a deck from the catalog or the collection, deck legality isn't visible while building, and Undo can overwrite newer edits. Export and goldfishing belong to change 5.

What the code does today (checked on `main` at 4f849d8a):

- **Workspace order.** `src/frontend/src/features/decks/DeckWorkspaceView.vue` renders the commander slot, `DeckCanvas.vue`, `DeckSearchPanel.vue`, `DeckImportPanel.vue`, and `DeckReportPanel.vue`, in one column. The search is below the whole deck.
- **Search adds by setting a quantity.** `DeckSearchPanel.vue` searches on submit (`searchCatalogCards`), then Add calls `putDeckEntry` (`src/frontend/src/api/decks.ts`) with a quantity and section. That is `PUT /app-api/decks/{id}/entries`, an absolute upsert (`DeckConstructionService.PutEntryAsync`). A second Add of the same card replaces, not adds.
- **Copies change through a menu.** `DeckCanvas.vue` offers Add one copy, Remove one copy, Set as commander, and Remove from deck in a per-card menu. The copy actions call `PATCH /app-api/decks/{id}/entries/{entryId}` with an absolute quantity computed from the workspace.
- **Undo.** `DeckCanvas.vue` (`runUndo`, `removalSuccess`, `copiesSuccess`) offers Undo for a removal and a copies change. It sends the earlier state back through `PUT` or `PATCH` with no version check. `queries.ts` (`provideDeckWorkspace`) keeps a client-side `knownFingerprint` guard, which protects one tab only.
- **Serialization.** Every construction mutation runs through `DeckMutationRunner.RunAsync` (generic: one transaction and one retry on `40P01`). Each service body locks the deck row `FOR UPDATE` (`DeckConstructionStore.LockOwnedDeckAsync`), calls `ReadContentAsync` itself (which computes `DeckContentFingerprint.Compute`), takes catalog key-share locks, and writes. After commit, `DeckConstructionService.RunAsync` builds the answer by calling `workspaces.ReadAsync` in a new snapshot, so an answer can include a change committed after the mutation. Manual mutations never compare the fingerprint. Only import apply does (`Import/Preview/DeckImportService.cs`), and that is the pattern this change copies.
- **Legality.** `DeckReport` carries each entry's format legality and a `DeckLegalitySummary` of copies per status, shown in `DeckReportPanel.vue`. The Commander validation report (`Contracts/DeckCommanderValidationContracts.cs`, `Validation/DeckCommanderValidator*.cs`) has 20 codes, but only `PlaytestReadinessEvaluator` reads it. The spec says "No browser operation SHALL expose the validation report". No 60-card format has any deck-level check. The singleton check groups by normalized name and exempts only basic lands (`DeckCommanderValidator.Checks.cs`, `CheckSingleton`). Card snapshots carry `IsBasicLand` and normalized `OracleText` (`Grimoire.GameRules/Snapshots`).
- **New deck.** `DeckFormView.vue` asks for name, format, notes, and optional import text.
- **No add-to-deck anywhere.** The catalog and collection features import no deck code. Change 3, "Collection Lookup And Quick Add", adds three array-valued extension slots that features fill through their manifests (its design, Interfaces, Group 5 Produces).
- **Diagnostics.** Deck events use 1800–1899. Construction is 1820–1849, with 1820–1825 in use.
- **Browser storage.** "Bounded Frontend Payload And Browser Storage" allows exactly two storage entries (`grimoire:theme`, `grimoire:playtest`).

## Owner Decisions (12/8/2026)

The owner answered the decisions page `deck-builder-loop-decisions` (version 1) on 12/8/2026, choosing the recommended option for all seven:

1. **Layout:** two columns. Add Cards beside the deck wider than 60rem, with the Deck Check bar above both. Import and the report fold below. One column on a phone.
2. **Add behaviour:** increment. A new atomic add-copies server operation, with search as you type and a "+" per result.
3. **Legality scope:** Commander and constructed. The Commander report, plus constructed checks for the ten 60-card formats (at least 60 main, at most 15 sideboard, at most 4 copies by name with basics and any-number cards exempt, Vintage restricted at most 1). Brawl and Oathbreaker get card legality only.
4. **Surfaces:** catalog search results, catalog card detail (print rows and the featured print), and collection card detail. The collection list is out.
5. **Deck pick:** remembered. The first press asks which deck, and later presses add to it until changed.
6. **Version check:** server fingerprint. Undo sends the deck fingerprint, the server compares it under the lock, a new Problem type answers a mismatch, and Undo extends to adds.
7. **New deck:** quick. Name and format only, then the workspace with the search focused.

### Plan Approval (12/8/2026)

The owner approved the plan on the page `deck-builder-loop-plan` (version 1) on 12/8/2026 and chose the recommended default for each question: D1 for the browser tab, D6 always the mainboard, D8 leave the Commander singleton rule for a separate change, D11 leave capability warnings out of the bar, D12 any format where a card is restricted, and D13 size and copy checks only for Explorer. D2–D5, D7, D9, and D10 were approved with the plan as written. The approval covers building, merging into `main`, and archiving; pushing is a separate ask.

## Goals / Non-Goals

**Goals**
- Adding a card is one press, and the result shows next to the search.
- The deck's legality for its format is always visible while building.
- A card can go into a deck from where the owner finds it.
- Undo never overwrites a change made after the one it reverses.

**Non-Goals**
- Export, goldfishing, and draw simulation (change 5).
- Brawl and Oathbreaker construction rules beyond card legality.
- Companion, sideboard-in-Commander variants, and other format-specific deck-building rules not listed in Global Constraints.
- An Add To Deck on the collection list, and a quantity picker on Add To Deck.
- Version checks on ordinary edits (only Undo sends `If-Match`), on metadata, and on deck deletion.
- Any schema change, and any `/api/v1` change.

## Global Constraints

### Routes

| Route | Body or header | Answers |
| --- | --- | --- |
| `POST /app-api/decks/{id}/entries` (new) | `{ "section", "oracleCardId", "catalogPrintId"?, "quantity"? }`. `quantity` is an integer 1–100, default 1. | `200` workspace with `ETag`; `400` validation on the same fields as `PUT`, plus `quantity` for out of range or a resulting quantity above 2,147,483,647; `404`, `409` `deck-conflict`, `412` `deck-changed`, `503` as other construction routes. |
| `PUT /app-api/decks/{id}/entries`, `PATCH` and `DELETE /app-api/decks/{id}/entries/{entryId}`, `POST /app-api/decks/{id}/commanders`, `DELETE /app-api/decks/{id}/commanders/{commanderId}` | optional `If-Match` | `412` `deck-changed` on mismatch; `400` on `ifMatch` when malformed. |
| `GET`, `PATCH /app-api/decks/{id}`, `POST /app-api/decks`, and every construction mutation | | each workspace answer carries `ETag: "<fingerprint>"` |

- **`If-Match`:** `*`, or exactly one strong entity tag `"<fingerprint>"`. A weak tag, a list, or an unquoted value answers `400` with the validation Problem type and field `ifMatch` ("must be one strong entity tag"). The comparison is ordinal on the fingerprint text.
- **Problem type:** `urn:grimoire:problem:deck-changed`, status `412`, title `DeckFailureText.ChangedTitle` "The deck changed since this change was made, so nothing was written.", a sentence like the other deck titles. It carries no extension members.
- **Order:** a transport-level shape error `400` (missing or wrongly typed member, malformed body identifier such as `oracleCardId` or `catalogPrintId`, or malformed `If-Match`); a malformed deck id in the route still answers `404`, then deck `404`, then `412`, then item `404` and every value check made under the lock `400` (section, quantity, commander card, print mismatch), as today.
- **The answer:** a mutation's workspace answer and `ETag` describe the content read inside its own transaction after the write, before commit (Decision 4). Import apply's answer carries an `ETag` too.
- **Describing it:** `DeckProblemTypes` (in `Internal/Http/DeckTransport.cs`) gains `Changed`; `DeckEndpoints.Answer` maps the outcome. Describe the routes with `.WithProblemTypes(StatusCodes.Status412PreconditionFailed, DeckProblemTypes.Changed)` the way `Conflict` is described, and document the `If-Match` header parameter and the `ETag` response header in the private OpenAPI document. `grimoire-public.json` is unchanged.

### Workspace `check` Member

`DeckWorkspaceResponse` gains `check`, which is null exactly when `report` is null:

```
check: {
  kind: 'commander' | 'constructed' | 'legality_only',
  format: string,               // the format token
  cardLegalityChecked: boolean, // false only for Explorer (D13)
  status: 'legal' | 'not_legal',
  errors: DeckCheckIssue[],
  warnings: DeckCheckIssue[],
  facts: { mainboardQuantity, sideboardQuantity, commanderCount, totalPlayableQuantity }
}
DeckCheckIssue: { code, message, oracleCardId?, name?, section?, quantity?, limit?, format?,
  commanderCount?, roles?, totalPlayableQuantity?, sideboardQuantity?, colors?, legality?,
  banlistSnapshotId?, count?, reasons? }
```

- **Commander:** issues map member for member from `DeckCommanderValidationIssue`, and `facts` from `DeckCommanderValidationFacts`.
- **Constructed and legality-only:** `facts.totalPlayableQuantity` is the mainboard quantity, and `facts.commanderCount` is the number of commander designations.

### Format Kinds

| Kind | Formats |
| --- | --- |
| `commander` | `commander` |
| `constructed` | `standard`, `pioneer`, `modern`, `legacy`, `vintage`, `pauper`, `explorer`, `historic`, `timeless`, `alchemy` |
| `legality_only` | `brawl`, `oathbreaker` |

### Constructed Codes And Sentences

`{Format}` is the format label `DeckReportCalculator.FormatLabel` gives. Card names come from the card snapshot.

| Code | Kind | Members | Sentence |
| --- | --- | --- | --- |
| `mainboard_too_small` | error | `quantity`, `limit` 60 | "The mainboard has {quantity} cards; {Format} needs at least 60." |
| `sideboard_too_large` | error | `quantity`, `limit` 15 | "The sideboard has {quantity} cards; {Format} allows at most 15." |
| `too_many_copies` | error | `oracleCardId`, `name`, `quantity`, `limit` | "{name} has {quantity} copies; {Format} allows at most {limit}." |
| `restricted_over_limit` | error | `oracleCardId`, `name`, `quantity`, `limit` 1 | "{name} is restricted in {Format}, so only one copy is allowed; the deck has {quantity}." |
| `card_banned` | error | `oracleCardId`, `name`, `legality` `banned` | "{name} is banned in {Format}." |
| `card_not_legal` | error | `oracleCardId`, `name`, `legality` `not_legal` | "{name} is not legal in {Format}." |
| `card_legality_unavailable` | warning | `oracleCardId`, `name` | "{name}'s legality in {Format} is not known yet." |

- **Order:** errors follow the table order, and within one code they are in normalized-name order.
- **Copy limit:**
  - 4 by default.
  - No limit when the snapshot `IsBasicLand`, or its normalized Oracle text contains "a deck can have any number of cards named", compared ordinal-ignore-case.
  - 7 when it contains "a deck can have up to seven cards named", compared the same way.
  - Copies count the mainboard and sideboard together, grouped by the normalized name the Commander singleton check uses.
- **Legality:** each card's legality is the legality the deck report gives its entries (so withheld legalities are `unavailable`). An entry with no catalog card is skipped by every per-card check.
- **Legality-only:** reports only `card_banned`, `card_not_legal`, and `card_legality_unavailable`, over the entries and the commander designations.
- **Explorer:** the catalog data has no `explorer` legality key (Scryfall dropped the format), so an Explorer check runs only `mainboard_too_small`, `sideboard_too_large`, and `too_many_copies`, sets `cardLegalityChecked` false, and reports no `restricted_over_limit` or card legality code (D13).
- **Commanders in a constructed deck:** ignored except in `facts.commanderCount`. In a legality-only check, a commander designation's legality is `DeckReportCalculator.LegalityStatus(card.Facts.Legalities, format)` over `Built.Cards`, since the report gives commanders no legality row.
- **Restricted:** in any constructed format whose report legality for a card is `restricted` (Vintage, and Timeless in the seed data), more than 1 copy reports only `restricted_over_limit`, not also `too_many_copies` (D12).
- **Naming:** the constructed format list spells the Legacy token, so `scripts/naming/terms.json` `formatNames` gains the new validator and its test file (task 3.2).

### Diagnostics

`1826` `DeckConstructionPreconditionFailed`, Information: `traceId`, `route` (the `decks` constant other deck events log), `outcome` (`precondition_failed`), `elapsedMs`. It carries no fingerprint, card, or deck name. The add-copies route logs `1823` `DeckEntryChanged` with `change` `add_copies`, added to the `DeckEntryChanges` allowlist. Write-set `eventIds`: `1826-1829`.

### Frontend Strings

Deck Check bar:

| State | Headline | Facts |
| --- | --- | --- |
| Commander | "Legal In Commander", "Legal, With {n} Warning(s)", "Not Legal Yet · {n} Problem(s)" | "{totalPlayable} / 100 cards", "{n} commander(s)", then the first errors' sentences |
| Constructed | "Legal In {Format}" or as above | "{mainboard} main (min 60)", "{sideboard} / 15 sideboard", then the first errors' sentences |
| Explorer | "Size And Copies OK · Card Legality Not Checked" when there is no error, else "Not Legal Yet · {n} Problem(s)" | "{mainboard} main (min 60)", "{sideboard} / 15 sideboard", and "Explorer card legality is not in the catalog data." |
| Legality only | "Card Legality Only" | "{n} card(s) not legal" (banned plus not legal); Brawl: "Brawl deck size and commander rules are not checked."; Oathbreaker: "Oathbreaker deck size, commander, and signature spell rules are not checked." |
| No check | "Deck Check Unavailable" | "The deck check is unavailable while the card catalog cannot be read." |

- **Counting:** the bar's warning count and its Warnings list leave out `unsupported_card_capabilities` (an engine-coverage note for the playtester, not a legality matter, D11); the workspace `check` still carries it.
- **Disclosure:** "Show The Problems" or "Hide The Problems". It lists errors under "Problems" and warnings under "Warnings". At or below `--breakpoint-narrow` the folded control reads "Show".
- **At most four facts.** Error sentences fill the slots left after the count facts.

Add Cards:

| Item | Text |
| --- | --- |
| Heading | "Add Cards" |
| Search label | "Search the catalog" |
| Section control | "Add to", with options "Main", "Side", "Maybe" |
| Hint | "Results update as you type. + adds one copy." |
| Result facts | "In deck: {n}" (copies across every section, only when n > 0) and "Owned: {n}", as change 3 writes it |
| "+" accessible name | "Add one {name} to {Section}" (Mainboard, Sideboard, Maybeboard) |
| Menu | "More actions for {name}": "Set As Commander", "Add To Mainboard", "Add To Sideboard", "Add To Maybeboard" (the current section omitted) |
| Empty | "No cards match “{q}”." |
| Phone link | "Jump To Cards" |

Steppers: "Remove one {name}", "Add one {name}"; the count between them is text.

Notices:

| Moment | Text |
| --- | --- |
| Add from Add Cards | "Added {name} to {Section}." with Undo |
| Canvas "+" or "−" | the existing copies-change or removal notice with Undo |
| Add To Deck | "Added {name} to {deck name} ({Section})." with Undo, its one action |
| Add failed: commander card | "{name} is this deck's commander, so it can't be added to the {Section}." |
| Add failed: conflict or unavailable | "{name} could not be added. Try again." |
| Add failed: unexpected | "{name} could not be added. Try again, or add it from the deck." |
| Undo of an add failed | "The add could not be undone. Remove the card from the deck by hand." |
| Undo of an add | success "Undid adding {name}." |
| Undo answered `412` | failure "The deck changed since, so this was not undone. Change it by hand in the deck." |
| Remembered deck gone | failure "That deck no longer exists. Choose another." and the dialog opens |

Existing Undo texts for removals and copies changes are kept. `{Section}` in a notice is "Mainboard", "Sideboard", or "Maybeboard"; the section control shows "Main", "Side", and "Maybe". "Problem(s)", "Warning(s)", "commander(s)", and "card(s)" use the singular for 1 and the plural otherwise, through `plural` in `features/decks/presentation.ts`.

Add To Deck:

| Item | Text |
| --- | --- |
| Control, nothing remembered | "Add To Deck" (named "Add To Deck: {name}") |
| Control, remembered | "Add To {deck name}" (named "Add To {deck name}: {name}"), with "Change Deck" (named "Change Deck: {name}") beside it; each name starts with its visible text |
| Dialog title | "Add To Which Deck?" |
| Dialog lead | "{name}, one copy to the mainboard." |
| Deck rows | name, then "{Format}", in the deck list's order (`decks.updated_at` moves only on metadata changes, so no date is shown) |
| New deck row | "New Deck", which reveals Name and Format |
| Checkbox | "Keep adding to this deck", checked |
| Buttons | "Cancel" (secondary) and "Add Card" (filled) |

New deck:
- Fields "Name" and "Format".
- The disclosure "Paste A Deck List Instead".
- Buttons "Cancel" and "Create Deck".
- Notes move to Edit Deck only.

### Layout

- **Wide:** above `--breakpoint-wide` (60rem), a two-column grid with Add Cards in the first column (`minmax(18rem, 2fr)`) and the canvas in the second (`3fr`). Add Cards is `position: sticky` below the header with `max-block-size: calc(100dvh - header block size - var(--space-lg))`; its search field and section control stay fixed at its top and its results list scrolls inside it, so a focused result scrolls into view.
- **Narrow:** at or below 60rem, one column.
- **Folded sections:** three `details` elements, closed by default: "Import A Deck List", "Ownership And Value", and "Mana Curve And Colors". Mana curve, colors, and legality tables move into the third. Ownership metrics stay in the second.
- **Tokens:** use foundation tokens only.

## Decisions

### 1. Plan Now, Build After Change 3 Merges

Change 3 adds the three extension slots, the `extensions` manifest member, and `getCollectionOwnedCounts`. It also changes "Deck Card Undo". This change consumes all of them, so it builds on `change/deck-builder-loop/a` from a `main` that holds change 3. Its "Deck Card Undo" delta is written against change 3's text.

Claim only after change 3 archives (`check:openspec` refuses two active changes modifying "Deck Card Undo"). Before claiming, re-read change 3's archived Group 5 seams and its archived "Deck Card Undo", and revise this plan if either moved. The decks feature fills the slots from its own manifest, so this change edits neither `app/features.ts` nor `AppShell.vue`.

### 2. Add Is A New Operation, Not A Client-Side Sum

A client computing "current plus one" and sending `PUT` loses an add when two tabs race. Within one tab, requests run one at a time (D7). `POST` on the entries collection adds under the deck lock, so concurrent adds both land. It reuses `PutEntryAsync`'s validation and catalog locking. Only the write differs: it adds to the existing quantity in SQL, or inserts.

### 3. The Version Check Is HTTP `If-Match`

The fingerprint is already the content version, and import apply already compares it under the lock. `If-Match` and `ETag` carry it without changing any body, and they work on `DELETE`, which has no body. The answer is `412`, the status HTTP defines for a failed precondition, so it can't be confused with `409` `deck-conflict` (an exhausted deadlock).

Only Undo sends it. An ordinary add is additive, and one tab runs its construction requests one at a time (D7), so asking every edit to carry a version would add failures without protecting anything the owner meant to keep.

### 4. The Answer Is Built From The Mutation's Own Content

The check is part of the workspace answer. It is never a separate request, so the bar can't disagree with the list.

- **Workspace refusals.** The queue replaces the "Another change is still saving" refusals in `DeckCanvas.vue` and `DeckCommanderSlot.vue`; `DeckListView.vue` keeps its own.
- **Own content.** Today a mutation's answer is a fresh read after commit. Instead, each manual body re-reads `(deck, content)` inside its attempt, after the write and before commit, and returns it through `ManualAnswer`. After commit, `DeckWorkspaceReader` gains a build-from-content method that computes the report and the check from that content. When an answer carries no content (create, metadata update, and the no-op metadata path), `RunAsync` falls back to `ReadAsync` as today. The construction mapping in `DeckConstructionReader.LoadAsync` is shared to build the `DeckConstruction`. The answer's fingerprint and `ETag` are the mutation's own. `GET` keeps `ReadAsync`, which reads deck and content in one snapshot and then builds the same way.
- **Precondition.** One shared helper compares `If-Match` right after each body's `ReadContentAsync`, so the deadlock retry repeats it. The generic runner is not changed.
- **Commander check.** Map the report's built cards (`DeckReportResult.Built.Cards`) through `Internal/Validation/DeckCatalogCardFactsMapping.cs` into the explicit-input form of `IDeckCommanderValidation`, with one banlist-snapshot read (`IDeckCommanderBanlistReader`, inside Decks) and one readiness read (`ICatalogReadiness`). Do not read the catalog a second time. When the banlist read answers unavailable, validate with no snapshot, which gives the `banlist_snapshot_missing` warning; the reader's diagnostics keep its contract transport label.
- **Constructed check.** Use the new pure validator, from the same built cards and report legalities.

### 5. The Constructed Validator Is Pure

`Features/Decks/Internal/Validation/DeckConstructedValidator.cs` takes the format, the entries with their sections and quantities, each card's snapshot (name, `IsBasicLand`, `OracleText`), and each card's report legality. It returns errors, warnings, and facts. It reads nothing, so it is tested without a database. Name normalization and the snapshot come from `Grimoire.GameRules`, as the Commander checks use them.

### 6. Add To Deck Lives In The Decks Feature

The three providers are small components under `features/decks/addToDeck/`, declared under `extensions` in `features/decks/index.ts` with order 20, after change 3's owned chip (order 10). Each provider is thin: it checks the session and renders nothing for a signed-out visitor, and it loads the dialog and the deck API with `import()` only on first press, so a catalog page loads little deck code.

The remembered deck is a module-level ref in `features/decks/addToDeck/target.ts`, keyed by user id, so every slot on a page shares it. It is held in memory, not in browser storage (Default D1).

### 7. Undo Keeps One Shape For Every Deck Change

Each change records its reverse request and the fingerprint its answer carried:

- **Add that created the entry:** `DELETE` that entry.
- **Add to an existing entry:** `PATCH` to the answered quantity minus the added quantity. An add created the entry when the answered entry's quantity equals the requested quantity.
- **Removal:** `PUT` the entry back.
- **Copies change:** `PATCH` back.

Every Undo sends `If-Match`. A `412` shows the changed notice and refetches the workspace, or, on a catalog or collection page, invalidates the deck's query keys. The workspace keeps its `knownFingerprint` watch, which withdraws Undo when a refetch shows another fingerprint (D10); the server check covers what that watch can't see. Undo for an add from the catalog lives on the catalog page, keyed `deck-undo` like the workspace's, and is withdrawn when that page leaves the screen.

### 8. Quick New Deck Keeps Create-Time Import

The create route is unchanged. The form hides import text behind a disclosure and drops notes, which are still editable on Edit Deck.

## Interfaces

### Group 2 Produces (Backend Add And Precondition)

```csharp
// Internal/Construction/DeckConstructionServices.cs
Task<DeckConstructionOutcome> AddEntryCopiesAsync(Guid ownerId, Guid deckId, DeckEntryAddRequest request,
    DeckVersionPrecondition precondition, CancellationToken ct);
// IDeckConstructionService declares both the five existing manual mutation signatures and an overload of each
//   (…, DeckVersionPrecondition precondition, CancellationToken cancellationToken)
// DeckConstructionService keeps the five old public methods, each forwarding `default` (not default interface
// methods), so PlaytestDeckFreshnessPostgreSqlTests and the DeckServicesTestHost call sites compile unchanged;
// InMemoryDeckServices (Decks/Http/DeckTransportDoubles.cs) implements the overloads and AddEntryCopiesAsync
// IDeckWorkspaceReader gains BuildAsync(deck, content) (the owner comes from DeckRow.UserId), used by manual mutation answers; InMemoryDeckServices
// implements it, and the interface's Answers doc comment drops "a deck deleted between the commit and that read"
internal readonly record struct DeckVersionPrecondition(string? Fingerprint, bool Any) // a bare * sets Any; a quoted "*" is a tag compared as text; neither = none
// DeckConstructionOutcome gains PreconditionFailed
// Internal/Http/DeckTransport.cs
public const string Changed = "urn:grimoire:problem:deck-changed";
```

### Group 3 Produces (Deck Check)

```csharp
// Internal/Validation/DeckConstructedValidator.cs
internal static DeckCheck Validate(string format, IReadOnlyList<DeckCheckEntry> entries, IReadOnlyList<DeckCheckEntry> commanders)
// the format-to-kind map lives in this file, so only it spells the Legacy token
// Internal/Validation: DeckCheck, DeckCheckIssue, DeckCheckFacts, DeckCheckKinds
// Http/DeckRepresentations.cs: DeckWorkspaceResponse.Check (DeckCheckResponse?)
```

### Group 4 Produces (Frontend Contracts)

```ts
// api/decks.ts
addDeckEntryCopies(deckId, { section, oracleCardId, catalogPrintId?, quantity? }, options?: DeckMutationOptions)
// api/decks.ts declares DeckMutationOptions extends RequestOptions { ifMatch?: string }; addDeckEntryCopies,
// putDeckEntry, updateDeckEntry, removeDeckEntry, designateDeckCommander and removeDeckCommander take it,
// remove ifMatch before spreading the rest into the transport call, and send it as headers: { 'If-Match': … }.
// RequestOptions (api/outcome.ts) is not changed.
// api/problem.ts
kind: 'deck-changed'; problemTypes.deckChanged
```

### Groups 5 To 8 Consume

- Change 3's `catalogResultExtrasSlotKey`, `catalogPrintExtrasSlotKey`, `collectionCardActionsSlotKey` and their props.
- `FeatureManifest.extensions`.
- `getCollectionOwnedCounts`.
- `collectionQueryKeys.ownedCounts`.

## Review Focus

- The precondition is compared under the deck lock, after `ReadContentAsync`, and again on the deadlock retry. A `412` writes nothing and logs `1826` without a fingerprint.
- The add-copies route can't lose an add under concurrency. It refuses a commander card, as `PUT` does.
- The deck check reflects the mutation it answers. It matches the contract's default form for a fresh read.
- The constructed counts: main and sideboard combined, maybeboard ignored, the basic, any-number, and seven-copy exemptions, restricted cards in any format (D12), and withheld legalities as warnings.
- Undo sends `If-Match` on every reverse request, including `DELETE`. A `412` shows one notice and the current deck.
- A mutation's answer and `ETag` are its own content, not a later read. The answer order: `400`, deck `404`, `412`, item `404`.
- Existing direct callers of the construction services still compile.
- The catalog and collection features import nothing from decks. A signed-out catalog page sends no deck request.
- No browser storage entry is added.
- The `decks` lazy group stays within 120 KiB gzip, and initial JavaScript within 250 KiB.
- `grimoire-public.json` is unchanged.

## Risks / Trade-offs

- **The deck check adds work to every workspace read.** A Commander deck reads the banlist snapshot and readiness on each read and each mutation answer. Measure the workspace read before and after in group 3 and record it in the Build Record. If a Commander read slows by more than 25%, stop and report.
- **"−" and the menu's copies change still send an absolute quantity.** Within one tab, requests are serialized and computed at start from the latest answer. Across tabs, the last write wins, as today.
- **Oracle-text exemptions are phrase matches.** A wording change by the provider would drop the exemption. That shows as a visible, explainable error, not a silent pass.
- **The answer reads the deck content once more inside each mutation**, plus the banlist and readiness reads for the check. The `entry-change` perf workload has a 200 ms budget (`scripts/perf/decks/workloads.json`); task 3.4 measures it with the workspace read.
- **The two-column layout is a second layout to keep accessible.** The accessibility matrix covers 390 and 1440 pixels in both colour schemes.

## Open Questions

None.

## Defaults For Owner To Confirm

- **D1:** The remembered Add To Deck deck lasts for the browser tab and is forgotten on reload. Storing it would need a third permitted storage entry.
- **D2:** Add To Deck from a catalog search result adds the card with no print preference; from a print row, the featured print, or a collection card, it adds that exact print.
- **D3:** Search as you type starts at 2 characters after 250 ms, and shows at most 20 results.
- **D4:** The Add Cards "+" adds with no print preference. Picking a print stays in the card menu of the deck.
- **D5:** Only Undo sends `If-Match`. Ordinary edits keep last-write-wins (Decision 3).
- **D6:** Add To Deck always adds to the mainboard; there is no section choice.
- **D7:** Within one tab's workspace, every construction request for a deck (Add Cards adds, steppers, card menu actions, commander designation and removal in `DeckCommanderSlot.vue`, import apply in `DeckImportPanel.vue`, and Undo) runs one at a time in press order, each computed from the latest answer when it starts. No press is lost and an older answer never replaces a newer one on screen. Because Decision 4 makes a late answer the older state, parallel requests would show a stale deck. Add To Deck on catalog and collection pages has no workspace, so its adds and their Undo skip the queue: adds are additive and Undo carries `If-Match`, and each answer invalidates the deck's workspace and list queries rather than writing them.
- **D8:** The Commander check keeps today's singleton rule, which exempts only basic lands, so a card like Relentless Rats shows a singleton error in a Commander deck while the constructed check exempts it. Fixing the Commander rule is a separate change.
- **D9:** "In deck: {n}" counts copies across every section.
- **D10:** The workspace still withdraws Undo when a refetch shows the deck changed; the server's `412` covers the rest.
- **D11:** The Deck Check bar's warning count leaves out `unsupported_card_capabilities`, which a Commander deck often has one per card, so a legal deck reads "Legal In Commander".
- **D12:** The restricted-card limit applies in every constructed format whose card legality is `restricted`, not only Vintage, because the catalog marks cards restricted in Timeless too. The owner's Decision 3 named Vintage; this widens it to match the data.
- **D13:** Explorer decks get the size, sideboard, and copy checks only. The catalog data has no Explorer legalities, so the bar says card legality isn't checked rather than calling the deck legal.

### Assumptions

- **Owned counts:** `getCollectionOwnedCounts` in `@/api/collection` may be imported by the decks feature, because it is an app-owned adapter. If lint forbids it, the Add Cards "Owned" fact is dropped and that is reported.
- **Name normalization:** the Commander singleton's normalization is exposed or can be shared without changing its behaviour.
- **Change 3's seams:** they land as its design records them.

## Review Record

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
| 1 (12/8/2026) | Independent plan reviewer (general-purpose subagent) | 9 material, 12 minor, 5 defaults to surface | All applied: the mutation answer is built from its own content (Decision 4); the precondition is checked per body with a stated answer order; the parameter is optional; Add To Deck notices carry Undo only; result legality dropped; `shell.e2e.ts`, `terms.json`, the app-level catalog and collection tests, and `README.md` added to the write set; the `check` fixtures move to group 3; the sticky panel is height-bounded; strings, Undo details, accessible names, and lazy loading filled in; D6–D10 added. |
| 2 (12/8/2026) | Independent plan reviewer (fresh general-purpose subagent) | 2 material, 12 minor | All applied: overloads instead of an optional parameter before the token; one construction request per deck at a time in press order (D7); `RunAsync` falls back to `ReadAsync` for answers without content; a named test gate; transport-level shape errors defined for the answer order; commander legality for legality-only checks; restricted cards not double-counted; capability warnings left out of the bar count (D11); class and file names, strings, accessible names, and change 3's tests in the write set corrected. |
| 3 (12/8/2026) | Independent plan reviewer (fresh general-purpose subagent) | 3 material, 11 minor | All applied: D11 written into the Deck Check Bar requirement with a scenario; the request queue covers commander changes and import apply, and Add To Deck skips it and invalidates instead; the answer-race test gate moved to a workspace-reader decorator that blocks before any read; overload placement, the in-memory double, adapter names, the validator's commander input, the format map's file, the dialog's deck rows (no date), wording, and scenario placement corrected. |
| 4 (12/8/2026) | Independent plan reviewer (fresh general-purpose subagent) | 2 material, 10 minor | All applied: `ifMatch` lives on a deck-only `DeckMutationOptions` sent as a header, leaving `api/outcome.ts` untouched; the restricted limit covers any format with a `restricted` legality (Timeless too, D12, raised for the owner); `BuildAsync` on the interface; DELETE routes described with validation; an explicit any flag for `If-Match: *`; the queue replaces the workspace's busy refusals; the signed-out scenario replaced by a lazy-request one; `ETag` reading dropped from the adapter; wording, shared helpers, perf measurement, and scenario names corrected. |
| 5 (12/8/2026) | Independent plan reviewer (fresh general-purpose subagent) | 1 material, 7 minor | All applied: Explorer has no legality data, so its check runs size, sideboard, and copies only and never reads "Legal In Explorer" (D13, raised for the owner); a queued Undo whose notice is gone is dropped; legality-only counts and folding defined; card menu copy actions kept; accessible names start with their visible text; `BuildAsync` takes the owner from `DeckRow.UserId`; contract wording and default order fixed. |
| 6 (12/8/2026) | Independent plan reviewer (fresh general-purpose subagent) | None: "No further material findings" | 4 minor applied: the deck test host's shared members kept stable and the race gate opt-in; Undo's busy-guard rewrite left to group 7; the commander slot placed above the canvas heading; the legality-only count is the bar's first fact and is announced with the headline. Plan review closed. |

## Build Record

Empty until the build starts.
