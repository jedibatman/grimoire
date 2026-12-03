## ADDED Requirements

### Requirement: Feature-Owned Frontend Registration
Each frontend feature SHALL declare its routes and its primary-navigation entries in its own `src/features/<name>/index.ts`, through one exported `feature` manifest, and the app layer SHALL collect every manifest by pattern with Vite's `import.meta.glob`, so that adding, removing, or changing a feature's routes or navigation entries edits no file outside that feature. Every route component in a manifest SHALL be an `import()` loader. Navigation entries SHALL carry a label, a named route, a visibility (`always`, `signedIn`, `analytics`, or `administrator`), and a numeric order; the shell SHALL render them by order, then by route name, around the shell-owned API documentation link. The collector SHALL sort manifests by feature directory name, and the frontend unit tests SHALL fail when two features declare the same route name or route path, when a navigation entry names no declared route, when a manifest is missing or malformed, or when a feature directory has no `index.ts`.

Each feature with its own lazy route group SHALL declare its gzip budget group in `src/features/<name>/budget.json`, which the bundle budget check SHALL read by pattern; the default route's feature (`home`), which the check counts with the initial JavaScript, has no group. The budget values themselves remain governed by "Bounded Frontend Payload And Browser Storage".

Feature code SHALL reach the server through app-owned API adapter modules under `src/api/`, imported either as `@/api` or as `@/api/<module>`, and SHALL NOT import `src/api/generated/**` or the transport client module. Every `src/features/*/index.ts`, selected by pattern rather than by a list of named files, SHALL contain only type imports, `import()` loaders, and static value imports from an allowlist, kept in the lint configuration, of modules the application already loads initially; any other static value import or re-export SHALL fail lint, and a frontend test SHALL fail when an allowlisted module is not reachable by static imports from `src/main.ts`. Vue Router SHALL still own navigation and TanStack Query server state.

#### Scenario: Add a feature without touching the app layer
- **WHEN** a change adds `src/features/imports/` with an `index.ts` exporting a `feature` manifest with one route and one navigation entry, and a `budget.json`
- **THEN** the route resolves, the entry appears for its visibility, and the budget check covers its chunks, without any edit to `router.ts`, `AppShell.vue`, `src/api/index.ts`, or the budget script

#### Scenario: Two features claim the same route
- **WHEN** two manifests declare the same route name or the same path
- **THEN** the frontend unit tests fail and name both features

#### Scenario: Keep the navigation order stable
- **WHEN** two navigation entries share an order value
- **THEN** the shell renders them by route name, and the rendered order is the same on every build

#### Scenario: An entrypoint pulls its own feature into the initial bundle
- **WHEN** any `src/features/*/index.ts`, including one added by a new feature, statically imports or re-exports a value from its own feature or from a module outside the allowlist, such as `@/shared/cards`
- **THEN** lint fails with the entrypoint message

#### Scenario: A feature imports the generated schema
- **WHEN** a feature module imports `@/api/generated/schema` or the transport client module
- **THEN** lint fails with the API boundary message

## MODIFIED Requirements

### Requirement: Collection Experience

The Vue application SHALL provide a lazily loaded `collection` feature at `/cards`, `/cards/new`, `/cards/import`, `/cards/:id`, and `/cards/:id/edit`, each carrying `requiresSession` route meta, and SHALL read and write collection data only through the generated-client adapter for `/app-api/collection/cards/**` and `/app-api/collection/import/**`.

- **States:** the list MUST render loading, results, empty, value-sorted, and unexpected-error states, and the detail and form MUST render a not-found state in place for a missing or foreign card, including when a save or delete answers not found. A collection-unavailable answer MUST render an unavailable state, and a collection-conflict answer MUST keep the user's input and show a retry message. The shared Problem classifier MUST classify the collection-unavailable Problem with its collection state and the collection-conflict Problem as their own kinds.
- **Forms:** the form and the add-print dialog MUST mark invalid fields with `aria-invalid` and `aria-describedby`, MUST show a form-level error summary that lists every error, including errors with no visible field, and MUST register with the shared unsaved-work registry while they hold unsaved changes, so that a session or user change reports unsaved work. The sort and add-context controls MUST expose their current state.
- **Dialogs:** delete confirmation and the add-print dialog MUST be modal dialogs with an accessible name, close on Escape or Cancel, and return focus to the control that opened them. After a confirmed delete removes that control, focus MUST move to the next row, else the previous row, else the list heading, and the outcome MUST be announced.
- **URL state:** collection URL parameters MUST be normalized: `acquisition_context` to `single_card` or `pack` (and `manual` on `/cards/new`), `return_to` to `show` or `index`, `return_to_card_id` and `catalog_print_id` to hyphenated UUIDs, `add_print` to `true` or `1`, `game` to `pokemon`, `lorcana`, `yugioh`, or `other`, and `sort` to `value_desc`. Any other value MUST be dropped. `catalog_print_id` MUST also name a print shown on the current catalog detail page. The catalog's canonical-URL handling and its links MUST preserve the normalized collection context parameters, links MUST NOT carry `add_print` or `catalog_print_id`, so following a link never reopens the add-print dialog, and the catalog list MUST make no search request in the pack context until an opened set is chosen.
- **Catalog composition:** the collection controls embedded in catalog pages (the add contexts, the opened-set selector, the re-identification banner, and the print action with its add-print dialog) MUST reach the catalog views through typed extension slots declared in shared code and filled by the application layer. The catalog feature MUST NOT import the collection feature, and the catalog views MUST render no collection control when no slot is filled. Slot components MUST load lazily: the collection feature's `index.ts`, holding only route records, loader functions, and its feature manifest, is the only collection module in the initial JavaScript. The pure collection URL-context functions the catalog needs synchronously MUST live in shared code, not in the collection feature.
- **Import:** the collection list MUST offer an Import action that opens `/cards/import`. The import view MUST accept one `.csv` file chosen through a labelled file control, MUST state that nothing is saved until the owner selects Save, and MUST render uploading, file-refused (listing every file-level issue), and preview states. The preview MUST show the totals (rows read, rows to import, rows skipped, copies to add, groups), every issue with its line number, and the rows in pages of 100 with each row's resolved print, finish, condition, copies, and status. A preview with skipped rows MUST name how many rows Save will skip. A held preview MUST register with the shared unsaved-work registry. Choosing another file MUST discard the held preview. Save MUST send only the held preview's source text and preview fingerprint; a stale answer MUST discard the preview and ask the owner to upload the file again; success MUST announce the copies added and return to `/cards`.
- **Updates:** the views MUST NOT receive push updates. They refetch after the user's own mutations and when the window regains focus.

#### Scenario: Open the collection signed out

- **WHEN** an anonymous visitor opens `/cards`
- **THEN** the application sends the visitor to sign-in with the return path kept

#### Scenario: Open an empty collection

- **WHEN** a signed-in owner with no collection groups opens `/cards`
- **THEN** the list renders an empty state offering the add actions

#### Scenario: Open another owner's card

- **WHEN** a signed-in owner opens `/cards/:id` for a card they do not own
- **THEN** the view renders the not-found state in place

#### Scenario: Unsupported collection URL value

- **WHEN** a catalog list URL carries `acquisition_context=PACK`
- **THEN** the application drops the parameter and shows the single-card context

#### Scenario: Keep the re-identification context on the catalog

- **WHEN** an owner arrives at the catalog list with `return_to_card_id`, `acquisition_context=pack`, and an opened set, and then opens a card's detail page
- **THEN** the list shows the re-identification banner, the detail page's URL keeps both parameters, and its print action returns to the edit form for that group

#### Scenario: Confirm a delete

- **WHEN** an owner confirms deleting a group from the collection list
- **THEN** the dialog closes before the list refreshes, focus moves to the next row, or else the previous row, or else the list heading, and the deletion is announced

#### Scenario: Close the add-print dialog

- **WHEN** an owner presses Escape in the add-print dialog
- **THEN** the dialog closes, the `add_print` and `catalog_print_id` parameters leave the URL, and focus returns to the print action

#### Scenario: Preview an import before saving

- **WHEN** a signed-in owner chooses a supported ManaBox CSV on `/cards/import`
- **THEN** the view shows the totals, the issues, and the first page of rows, states that nothing has been saved, and saves nothing until the owner selects Save

#### Scenario: Save a stale import preview

- **WHEN** the owner selects Save and the server answers that the preview is stale
- **THEN** the view discards the preview, leaves the collection unchanged, and asks the owner to upload the file again

#### Scenario: Refused import file

- **WHEN** the owner chooses a CSV whose header is not a ManaBox export
- **THEN** the view renders the file-refused state naming the missing columns and offers to choose another file
