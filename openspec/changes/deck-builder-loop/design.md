## Context

Change 4 of the product roadmap. The owner's review on 12/8/2026 found four problems: building a deck is form-filling rather than a loop, nothing adds a card to a deck from the catalog or the collection, deck legality isn't visible while building, and Undo can overwrite newer edits. Export and goldfishing belong to change 5.

What the code does today (checked on `main` at 4f849d8a):

- **Workspace order.** `src/frontend/src/features/decks/DeckWorkspaceView.vue` renders the commander slot, `DeckCanvas.vue`, `DeckSearchPanel.vue`, `DeckImportPanel.vue`, and `DeckReportPanel.vue`, in one column. The search is below the whole deck.
- **Search adds by setting a quantity.** `DeckSearchPanel.vue` searches on submit (`searchCatalogCards`), then Add calls `putDeckEntry` (`src/frontend/src/api/decks.ts`) with a quantity and section. That is `PUT /app-api/decks/{id}/entries`, an absolute upsert (`DeckConstructionService.PutEntryAsync`). A second Add of the same card replaces, not adds.
- **Copies change through a menu.** `DeckCanvas.vue` offers Add one copy, Remove one copy, Set as commander, and Remove from deck in a per-card menu. The copy actions call `PATCH /app-api/decks/{id}/entries/{entryId}` with an absolute quantity computed from the workspace.
- **Undo.** `DeckCanvas.vue` (`runUndo`, `removalSuccess`, `copiesSuccess`) offers Undo for a removal and a copies change. It sends the earlier state back through `PUT` or `PATCH` with no version check. `queries.ts` (`provideDeckWorkspace`) keeps a client-side `knownFingerprint` guard, which protects one tab only.
- **Serialization.** Every construction mutation runs through `DeckMutationRunner.RunAsync`: one transaction, deck row `FOR UPDATE` (`DeckConstructionStore.LockOwnedDeckAsync`), `ReadContentAsync` (which computes `DeckContentFingerprint.Compute`), catalog key-share locks, the write, one retry on `40P01`, and a re-read of the workspace (`DeckConstructionService`, `RunAsync`). Manual mutations never compare the fingerprint. Only import apply does (`Import/Preview/DeckImportService.cs`), and that is the pattern this change copies.
- **Legality.** `DeckReport` carries each entry's format legality and a `DeckLegalitySummary` of copies per status, shown in `DeckReportPanel.vue`. The Commander validation report (`Contracts/DeckCommanderValidationContracts.cs`, `Validation/DeckCommanderValidator*.cs`) has 20 codes, but only `PlaytestReadinessEvaluator` reads it. The spec says "No browser operation SHALL expose the validation report". No 60-card format has any deck-level check. The singleton check groups by normalized name and exempts only basic lands (`DeckCommanderValidator.Checks.cs`, `CheckSingleton`). Card snapshots carry `IsBasicLand` and normalized `OracleText` (`Grimoire.GameRules/Snapshots`).
- **New deck.** `DeckFormView.vue` asks for name, format, notes, and optional import text.
- **No add-to-deck anywhere.** The catalog and collection features import no deck code. Change 3, "Collection Lookup And Quick Add", adds three array-valued extension slots that features fill through their manifests (its design, Interfaces, Group 5 Produces).
- **Diagnostics.** Deck events use 1800–1899. Construction is 1820–1849, with 1820–1825 in use.
- **Browser storage.** "Bounded Frontend Payload And Browser Storage" allows exactly two storage entries (`grimoire:theme`, `grimoire:playtest`).

## Owner Decisions (12/8/2026)

The owner answered the decisions page `deck-builder-loop-decisions` (version 1) on 12/8/2026, choosing the recommended option for all seven:

1. **Layout:** two columns. Add Cards beside the deck from 60rem, with the Deck Check bar above both. Import and the report fold below. One column on a phone.
2. **Add behaviour:** increment. A new atomic add-copies server operation, with search as you type and a "+" per result.
3. **Legality scope:** Commander and constructed. The Commander report, plus constructed checks for the ten 60-card formats (at least 60 main, at most 15 sideboard, at most 4 copies by name with basics and any-number cards exempt, Vintage restricted at most 1). Brawl and Oathbreaker get card legality only.
4. **Surfaces:** catalog search results, catalog card detail (print rows and the featured print), and collection card detail. The collection list is out.
5. **Deck pick:** remembered. The first press asks which deck, and later presses add to it until changed.
6. **Version check:** server fingerprint. Undo sends the deck fingerprint, the server compares it under the lock, a new Problem type answers a mismatch, and Undo extends to adds.
7. **New deck:** quick. Name and format only, then the workspace with the search focused.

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
- **Problem type:** `urn:grimoire:problem:deck-changed`, status `412`, title "Deck changed", detail "The deck changed since this change was made, so nothing was written." It carries no extension members.
- **Describing it:** `DeckTransport` gains `Changed`. Describe the routes with `.WithProblemTypes(StatusCodes.Status412PreconditionFailed, DeckProblemTypes.Changed)` the way `Conflict` is described, and document the `If-Match` header parameter and the `ETag` response header in the private OpenAPI document. `grimoire-public.json` is unchanged.

### Workspace `check` Member

`DeckWorkspaceResponse` gains `check`, which is null exactly when `report` is null:

```
check: {
  kind: 'commander' | 'constructed' | 'legality_only',
  format: string,               // the format token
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
| `restricted_over_limit` | error | `oracleCardId`, `name`, `quantity`, `limit` 1 | "{name} is restricted in Vintage, so only one copy is allowed; the deck has {quantity}." |
| `card_banned` | error | `oracleCardId`, `name`, `legality` `banned` | "{name} is banned in {Format}." |
| `card_not_legal` | error | `oracleCardId`, `name`, `legality` `not_legal` | "{name} is not legal in {Format}." |
| `card_legality_unavailable` | warning | `oracleCardId`, `name` | "{name}'s legality in {Format} is not known yet." |

- **Order:** errors follow the table order, and within one code they are in normalized-name order.
- **Copy limit:**
  - 4 by default.
  - No limit when the snapshot `IsBasicLand`, or its normalized Oracle text contains "a deck can have any number of cards named".
  - 7 when it contains "a deck can have up to seven cards named".
  - Copies count the mainboard and sideboard together, grouped by the normalized name the Commander singleton check uses.
- **Legality:** each card's legality is the legality the deck report gives its entries (so withheld legalities are `unavailable`). An entry with no catalog card is skipped by every per-card check.
- **Legality-only:** reports only `card_banned`, `card_not_legal`, and `card_legality_unavailable`.

### Diagnostics

`1826` `DeckConstructionPreconditionFailed`, Information: `traceId`, `route`, `outcome` (`precondition_failed`), `elapsedMs`. It carries no fingerprint, card, or deck name. The add-copies route logs `1823` `DeckEntryChanged` with `change` `add_copies`. Write-set `eventIds`: `1826-1829`.

### Frontend Strings

Deck Check bar:

| State | Headline | Facts |
| --- | --- | --- |
| Commander | "Legal In Commander", "Legal, With {n} Warning(s)", "Not Legal Yet · {n} Problem(s)" | "{totalPlayable} / 100 cards", "{n} commander(s)", then the first errors' sentences |
| Constructed | "Legal In {Format}" or as above | "{mainboard} main (min 60)", "{sideboard} / 15 sideboard", then the first errors' sentences |
| Legality only | "Card Legality Only" | "{n} card(s) not legal"; Brawl: "Brawl deck size and commander rules are not checked."; Oathbreaker: "Oathbreaker deck size, commander, and signature spell rules are not checked." |
| No check | "Deck Check Unavailable" | "The deck check is unavailable while the card catalog cannot be read." |

- **Disclosure:** "Show The Problems" or "Hide The Problems". It lists errors under "Problems" and warnings under "Warnings". At or below `--breakpoint-narrow` the folded control reads "Show".
- **At most four facts.** Error sentences fill the slots left after the count facts.

Add Cards:

| Item | Text |
| --- | --- |
| Heading | "Add Cards" |
| Search label | "Search the catalog" |
| Section control | "Add to", with options "Main", "Side", "Maybe" |
| Hint | "Results update as you type. + adds one copy." |
| Result facts | "In deck: {n}" (only when n > 0), "Owned {n}", and the legality label when not `legal` |
| "+" accessible name | "Add one {name} to {Section}" |
| Menu | "More actions for {name}": "Set As Commander", "Add To Mainboard", "Add To Sideboard", "Add To Maybeboard" (the current section omitted) |
| Empty | "No cards match “{q}”." |
| Phone link | "Jump To Cards" |

Steppers: "Remove one {name}", "Add one {name}"; the count between them is text.

Notices:

| Moment | Text |
| --- | --- |
| Add in the workspace | "Added {name} to {Section}." with Undo |
| Add To Deck | "Added {name} to {deck name} ({Section})." with Undo; the link "View Deck" moves to the workspace when Undo is withdrawn |
| Undo of an add | success "Undid adding {name}." |
| Undo answered `412` | failure "The deck changed since, so this was not undone. Change it by hand in the deck." |
| Remembered deck gone | failure "That deck no longer exists. Choose another." and the dialog opens |

Existing Undo texts for removals and copies changes are kept.

Add To Deck:

| Item | Text |
| --- | --- |
| Control, nothing remembered | "Add To Deck" |
| Control, remembered | "Add To {deck name}", with "Change Deck" beside it |
| Dialog title | "Add To Which Deck?" |
| Dialog lead | "{name}, one copy to the mainboard." |
| Deck rows | name, then "{Format} · {last update}", where today reads "edited today" and other days are m/d/yyyy |
| New deck row | "New Deck", which reveals Name and Format |
| Checkbox | "Keep adding to this deck", checked |
| Buttons | "Cancel" (secondary) and "Add Card" (filled) |

New deck:
- Fields "Name" and "Format".
- The disclosure "Paste A Deck List Instead".
- Buttons "Cancel" and "Create Deck".
- Notes move to Edit Deck only.

### Layout

- **Wide:** above `--breakpoint-wide` (60rem), a two-column grid with Add Cards in the first column (`minmax(18rem, 2fr)`) and the canvas in the second (`3fr`). Add Cards is `position: sticky` below the header, so it stays in view while the deck scrolls.
- **Narrow:** at or below 60rem, one column.
- **Folded sections:** three `details` elements, closed by default: "Import A Deck List", "Ownership And Value", and "Mana Curve And Colors". Mana curve, colors, and legality tables move into the third. Ownership metrics stay in the second.
- **Tokens:** use foundation tokens only.

## Decisions

### 1. Plan Now, Build After Change 3 Merges

Change 3 adds the three extension slots, the `extensions` manifest member, and `getCollectionOwnedCounts`. It also changes "Deck Card Undo". This change consumes all of them, so it builds on `change/deck-builder-loop/a` from a `main` that holds change 3. Its "Deck Card Undo" delta is written against change 3's text.

Before claiming, re-read change 3's archived Group 5 seams and its archived "Deck Card Undo", and revise this plan if either moved. The decks feature fills the slots from its own manifest, so this change edits neither `app/features.ts` nor `AppShell.vue`.

### 2. Add Is A New Operation, Not A Client-Side Sum

A client computing "current plus one" and sending `PUT` loses an add when two tabs, or two quick presses, race. `POST` on the entries collection adds under the deck lock, so concurrent adds both land. It reuses `PutEntryAsync`'s validation and catalog locking. Only the write differs: it adds to the existing quantity in SQL, or inserts.

### 3. The Version Check Is HTTP `If-Match`

The fingerprint is already the content version, and import apply already compares it under the lock. `If-Match` and `ETag` carry it without changing any body, and they work on `DELETE`, which has no body. The answer is `412`, the status HTTP defines for a failed precondition, so it can't be confused with `409` `deck-conflict` (an exhausted deadlock).

Only Undo sends it. An ordinary add is additive, and a stepper press is disabled while it is in flight, so asking every edit to carry a version would add failures without protecting anything the owner meant to keep.

### 4. The Deck Check Is Computed With The Workspace

The check is part of the workspace answer. It is never a separate request, so the bar can't disagree with the list.

- **Same construction.** The check MUST see the same construction the workspace returns, including inside a mutation's re-read.
- **Commander.** It uses the explicit-input form of `IDeckCommanderValidation`, with the construction read under the mutation's transaction, card facts read through the catalog contract the validation service already uses, the latest banlist snapshot, and Commander readiness.
- **Constructed.** It uses the new pure validator.
- **Check first.** Group 3 starts by confirming the explicit form can be fed this way. If it can't, it stops and reports rather than calling the default form outside the transaction.

### 5. The Constructed Validator Is Pure

`Features/Decks/Internal/Validation/DeckConstructedValidator.cs` takes the format, the entries with their sections and quantities, each card's snapshot (name, `IsBasicLand`, `OracleText`), and each card's report legality. It returns errors, warnings, and facts. It reads nothing, so it is tested without a database. Name normalization and the snapshot come from `Grimoire.GameRules`, as the Commander checks use them.

### 6. Add To Deck Lives In The Decks Feature

The three providers are small components under `features/decks/addToDeck/`, declared under `extensions` in `features/decks/index.ts` with order 20, after change 3's owned chip (order 10). They load lazily, so a catalog page loads the decks code only when the slot renders for a signed-in user.

The remembered deck is a module-level ref in `features/decks/addToDeck/target.ts`, keyed by user id, so every slot on a page shares it. It is held in memory, not in browser storage (Default D1).

### 7. Undo Keeps One Shape For Every Deck Change

Each change records its reverse request and the fingerprint its answer carried:

- **Add that created the entry:** `DELETE` that entry.
- **Add to an existing entry:** `PATCH` back to the earlier quantity.
- **Removal:** `PUT` the entry back.
- **Copies change:** `PATCH` back.

Every Undo sends `If-Match`, and a `412` refetches the workspace and shows the changed notice. Undo for an add from the catalog lives on the catalog page, keyed `deck-undo` like the workspace's, and is withdrawn when that page leaves the screen.

### 8. Quick New Deck Keeps Create-Time Import

The create route is unchanged. The form hides import text behind a disclosure and drops notes, which are still editable on Edit Deck.

## Interfaces

### Group 2 Produces (Backend Add And Precondition)

```csharp
// Internal/Construction/DeckConstructionServices.cs
Task<DeckConstructionOutcome> AddEntryCopiesAsync(Guid ownerId, Guid deckId, DeckEntryAddRequest request,
    DeckVersionPrecondition precondition, CancellationToken ct);
// every existing manual mutation gains the same DeckVersionPrecondition parameter
internal readonly record struct DeckVersionPrecondition(string? Fingerprint) // null = none, "*" = any
// DeckConstructionOutcome gains PreconditionFailed
// Internal/Http/DeckTransport.cs
public const string Changed = "urn:grimoire:problem:deck-changed";
```

### Group 3 Produces (Deck Check)

```csharp
// Internal/Validation/DeckConstructedValidator.cs
internal static DeckCheck Validate(string format, IReadOnlyList<DeckCheckEntry> entries, int commanderCount)
// Internal/Validation: DeckCheck, DeckCheckIssue, DeckCheckFacts, DeckCheckKinds
// Http/DeckRepresentations.cs: DeckWorkspaceResponse.Check (DeckCheckResponse?)
```

### Group 4 Produces (Frontend Contracts)

```ts
// api/decks.ts
addDeckEntryCopies(deckId, { section, oracleCardId, catalogPrintId?, quantity? }, opts?: { ifMatch?: string })
putDeckEntry / updateDeckEntry / removeDeckEntry / designateCommander / removeCommander gain opts.ifMatch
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
- The deck check reflects the mutation it answers, inside the same transaction. It matches the contract's default form for a fresh read.
- The constructed counts: main and sideboard combined, maybeboard ignored, the basic and any-number exemptions, Vintage restricted, and withheld legalities as warnings.
- Undo sends `If-Match` on every reverse request, including `DELETE`. A `412` shows one notice and the current deck.
- The catalog and collection features import nothing from decks. A signed-out catalog page sends no deck request.
- No browser storage entry is added.
- The `decks` lazy group stays within 120 KiB gzip, and initial JavaScript within 250 KiB.
- `grimoire-public.json` is unchanged.

## Risks / Trade-offs

- **The deck check adds work to every workspace read.** A Commander deck reads the banlist snapshot and readiness on each read and each mutation answer. Measure the workspace read before and after in group 3 and record it in the Build Record. If a Commander read slows by more than 25%, stop and report.
- **"−" and the menu's copies change still send an absolute quantity.** Within one tab the control is disabled in flight. Across tabs, the last write wins, as today.
- **Oracle-text exemptions are phrase matches.** A wording change by the provider would drop the exemption. That shows as a visible, explainable error, not a silent pass.
- **The two-column layout is a second layout to keep accessible.** The accessibility matrix covers 390 and 1440 pixels in both colour schemes.

## Open Questions

None.

## Defaults For Owner To Confirm

- **D1:** The remembered Add To Deck deck lasts for the browser tab and is forgotten on reload. Storing it would need a third permitted storage entry.
- **D2:** Add To Deck from a catalog search result adds the card with no print preference; from a print row, the featured print, or a collection card, it adds that exact print.
- **D3:** Search as you type starts at 2 characters after 250 ms, and shows at most 20 results.
- **D4:** The Add Cards "+" adds with no print preference. Picking a print stays in the card menu of the deck.
- **D5:** Only Undo sends `If-Match`. Ordinary edits keep last-write-wins (Decision 3).

### Assumptions

- **Owned counts:** `getCollectionOwnedCounts` in `@/api/collection` may be imported by the decks feature, because it is an app-owned adapter. If lint forbids it, the Add Cards "Owned" fact is dropped and that is reported.
- **Name normalization:** the Commander singleton's normalization is exposed or can be shared without changing its behaviour.
- **Change 3's seams:** they land as its design records them.

## Review Record

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |

## Build Record

Empty until the build starts.
