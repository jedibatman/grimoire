## MODIFIED Requirements

### Requirement: Phone Owned Counts And Add One
The phone SHALL show the owner's copies of each Oracle card on search results and the Add Cards screen's options, and of each print on card detail, as "Owned: {n}" or "Not Owned", counting only copies whose print is in this catalog, as `collection-management` "Owned Count Lookup" counts on the web. While a count is not yet known it MUST show nothing. Each print row of card detail SHALL offer an Add button, whose accessible name is "Add {SET} #{number}", which adds one copy of that print in its default finish, Near Mint, with no notes, and SHALL show "Added 1 {name} ({SET} #{number}). You now own {n}." with Undo, replacing any earlier notice from a print row's Add. Group detail SHALL offer Add One More, which adds one copy with the group's exact identity and offers Undo the same way.

#### Scenario: Add one copy from card detail
- **WHEN** the reader holding 4 copies of Lightning Bolt M10 #146 presses its Add
- **THEN** the notice reads "Added 1 Lightning Bolt (M10 #146). You now own 5." and the row shows "Owned: 5"

#### Scenario: Only the last print row add can be undone from a notice
- **WHEN** the reader presses Add on two print rows in turn
- **THEN** one notice shows, and its Undo removes the second print's copy

#### Scenario: The row's button
- **WHEN** the reader looks at Lightning Bolt's M10 #146 print row with VoiceOver on
- **THEN** its button shows "Add" and VoiceOver reads it as "Add M10 #146"

### Requirement: Phone Quick Add
The phone SHALL offer an Add Cards screen, titled "Add Cards" and opened by the Collection toolbar's Add button, mirroring the web's "Quick Add Page": Finish (Print Default or Foil), Condition (Near Mint by default), and Set (Any Set) settings that stay until changed; a Card Name field that from 2 code points lists up to 8 cards limited to the set, each with a print, its print count, and the owner's copies; Return or the screen's Add button adds one copy of the option's print with the settings and keeps the field focused with its text selected; Other Prints lists the card's prints in the set, each with an Add button, whose accessible name is "Add {SET} #{number}", that adds one copy of that print with the settings; and Full Form opens the full add form for the print. Return while results for the current text are pending SHALL wait for them and add their first option, and MUST NEVER add an option from earlier text. A Foil setting on a print without a foil finish MUST add nothing and SHALL say "{SET} #{number} has no foil finish. Choose another print, or set Finish to Print Default." Each add SHALL appear at the top of an Added This Visit list with Undo, and a successful add MUST NOT raise a notice.

#### Scenario: Add cards in a loop
- **WHEN** the reader types `counter` and presses Return, then types `bolt` and presses Return
- **THEN** one copy of each card's shown print is saved in Near Mint with its default finish, and the list shows the Lightning Bolt add above the Counterspell add

#### Scenario: Return before results arrive
- **WHEN** the reader types `bolt` after `counter` and presses Return while the `bolt` results are pending
- **THEN** the first `bolt` option is added and no Counterspell copy is added

#### Scenario: Refuse foil
- **WHEN** Finish is Foil and the reader adds a print with only a nonfoil finish
- **THEN** nothing is saved and the screen says the print has no foil finish

#### Scenario: Open the Add Cards screen
- **WHEN** the collection and the catalog are open and the reader taps Add in the Collection toolbar
- **THEN** a screen titled "Add Cards" opens with its Card Name field, and its main action reads "Add"

### Requirement: Phone Exact Add Undo
Undo after a print row's Add, Add One More, or an add on the Add Cards screen SHALL remove exactly the copies that add inserted, as `collection-management` "Exact Add Undo" does on the web: in one transaction it SHALL delete each listed copy whose `updated_at` equals its `inserted_at`, keep and count as changed each listed copy edited since, and count as missing each listed identifier that names no copy. It MUST NOT remove any other copy. A copy whose print is not in this catalog SHALL still be removed when untouched. The app SHALL report the outcome as "Removed", "Kept: changed since it was added", or "Already removed" on the Add Cards screen, and with the web's notice sentences elsewhere. The full Add To Collection form SHALL NOT offer Undo.

#### Scenario: Undo an add
- **WHEN** the reader adds one copy to a three-copy group with Add One More and presses Undo
- **THEN** only the added copy is removed and the group holds three copies

#### Scenario: Keep a copy edited after the add
- **WHEN** the reader adds a copy, changes its condition, and presses Undo on the add
- **THEN** the copy stays with the new condition and the app says it was changed after it was added, so it was kept

#### Scenario: Undo twice
- **WHEN** the reader presses Undo on an Added This Visit row whose copy was already deleted
- **THEN** nothing is deleted and the row reads "Already removed"

### Requirement: Collection And Search Tabs
The Collection tab SHALL replace its placeholder with the collection: value, copy, and unique-card tiles, search, sort, filters, one row per group with no image, group detail, edit and delete, the Add Cards screen, and loading, empty, no-match, and error states. In the Collection toolbar, Add SHALL be a plus icon whose accessible name is "Add", and SHALL be drawn as its own button, apart from Filters, never merged with it into one control. The Search tab SHALL replace its placeholder with catalog search, recently viewed cards when idle, card detail, the full Add To Collection form, and an enlarged image viewer. When the catalog cannot be opened, the Collection tab SHALL keep listing, editing, deleting, and undoing with every group unpriced and SHALL say the catalog could not be opened, and the Search tab SHALL say the same; when the collection store cannot be opened, the Collection tab SHALL say so and the Search tab SHALL keep searching. Both SHALL work with no network, support Dynamic Type and VoiceOver, keep touch targets of at least 44 points, name the card in each swipe action's accessible name, and offer one filled action per screen. An action notice SHALL appear above the tab bar with at most one action; a notice with Undo SHALL stay until dismissed, replaced, or its screen is left, and others SHALL leave after 5 seconds.

#### Scenario: Open an empty collection
- **WHEN** the reader with no copies opens the Collection tab
- **THEN** it says there are no cards yet and offers a way to add them

#### Scenario: The catalog cannot be opened
- **WHEN** the bundled catalog fails to open
- **THEN** the Collection tab lists every group with no price and says the catalog could not be opened, and adds are refused

#### Scenario: Use the app without a network
- **WHEN** the phone has no network
- **THEN** the collection, search, card detail, adds, edits, deletes, and Undo all work, and only images not yet cached and refresh wait

#### Scenario: Filters and Add stand apart
- **WHEN** the reader with copies opens the Collection tab
- **THEN** the toolbar shows Filters and Add as two separately drawn buttons, and VoiceOver reads the plus icon as "Add"

### Requirement: Collection Usage Events
The app SHALL record these events, with no card name, search text, set code, note, or identifier in any payload:

| Event | Recorded When | Payload |
| --- | --- | --- |
| `catalog_search` | Results for a settled search text or filter change are shown | `surface` token: `search`, `quick_add`; `result_count` int; `query_length` int; `filter_count` int; `substring_matches` int; `duration_ms` int |
| `card_viewed` | Card detail opens | `source` token: `search`, `collection`, `quick_add`, `scan`; `print_count` int; `online` bool |
| `copy_added` | An add commits | `source` token: `search`, `quick_add`, `collection`, `scan`, `import`; `count` int; `finish` token: `nonfoil`, `foil`, `etched`; `condition` token: `mint`, `near_mint`, `light_played`, `moderately_played`, `heavily_played`, `damaged`; `finish_fell_back` bool |
| `copy_edited` | A group or copy edit commits | `scope` token: `group`, `copy`; `source` token: `collection`, `scan`; `copy_count` int; `quantity_delta` int; `print_changed` bool; `finish_changed` bool; `condition_changed` bool; `notes_changed` bool |
| `copy_deleted` | A group or copy delete commits | `scope` token: `group`, `copy`; `source` token: `collection`, `scan`; `copy_count` int |
| `undo` | An Undo answers | `source` token: `search`, `quick_add`, `collection`, `scan`; `removed` int; `changed` int; `missing` int |
| `collection_view_changed` | The collection's sort or filters change, or its search settles | `sort` token: `name`, `value`, `recent`; `filter_count` int; `searching` bool; `group_count` int |
| `refresh_done` | A refresh run ends | `trigger` token: `schedule`, `manual`, `view`; `outcome` token: `completed`, `offline`, `rate_limited`, `failed`, `interrupted`; `requested` int; `updated` int; `not_found` int; `batches` int; `duration_ms` int |
| `image_cache_cleared` | The reader clears the image cache | `removed_mb` int |

Search and collection events SHALL be recorded once per settled result, never per keystroke.

#### Scenario: Add one copy from card detail
- **WHEN** the reader presses Add on a print row
- **THEN** one `copy_added` event is stored with `source` `search`, `count` 1, the print's default finish, `condition` `near_mint`, and `finish_fell_back` false

#### Scenario: Type a search
- **WHEN** the reader types `bolt` one letter at a time and the results settle
- **THEN** one `catalog_search` event is stored with `query_length` 4 and no search text

#### Scenario: A refresh run ends
- **WHEN** a schedule run requests 150 prints in 2 batches and completes
- **THEN** one `refresh_done` event is stored with `trigger` `schedule`, `outcome` `completed`, `requested` 150, and `batches` 2

### Requirement: Print Images In Print Lists
Each print row on card detail and in the Choose Printing sheet SHALL show the print's front-face image at Scryfall's `small` size, aspect-fit and never cropped, and its set symbol. The image SHALL load through the card image cache only when the row is shown, under that cache's rules. Tapping the image SHALL open that print's `large` image in the enlarged viewer; tapping elsewhere in a Choose Printing row SHALL still choose the print, and a card detail row's Add SHALL still add one copy. A print with no image, or whose image is not cached while the phone is offline, SHALL show a blank card-shaped placeholder in the row and MUST NOT show an error.

#### Scenario: Compare prints
- **WHEN** the reader opens Lightning Bolt online and scrolls its prints
- **THEN** each row on screen displays its print's small image and set symbol, and rows far below the screen download nothing

#### Scenario: Enlarge one print
- **WHEN** the reader taps the image of one print row
- **THEN** the enlarged viewer opens with that print's large image

#### Scenario: Choose a print by its image
- **WHEN** the reader opens Choose Printing for a group and taps a row outside its image
- **THEN** the row's print is chosen, as before this change

#### Scenario: Offline without cached images
- **WHEN** the reader opens a card's prints with no network and nothing cached
- **THEN** each row shows a blank placeholder and its text, prices, and Add
