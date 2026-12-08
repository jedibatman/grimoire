## MODIFIED Requirements

### Requirement: Product Event Recording

The application SHALL record product events through `POST /app-api/analytics/events` under the authenticated-user policy and the application request protection, storing each accepted event under the current user and never under an owner named in the body. It SHALL accept only this vocabulary:

| Event | Allowed surfaces | Context |
| --- | --- | --- |
| `collection_add_context_selected` | `collection_index`, `catalog_index` | acquisition context required |
| `pack_set_selected` | `catalog_index` | acquisition context stored as `pack` |
| `collection_card_created` | `card_form`, `catalog_show`, `quick_add` | acquisition context optional |
| `collection_add_undone` | `quick_add`, `catalog_show` | acquisition context optional |
| `repeat_maintenance_saved` | `card_form` | acquisition context optional |
| `value_surface_engaged` | `collection_index`, `card_show` | value intent required; acquisition context optional |

- **Normalization:** device class SHALL normalize to `mobile`, `tablet`, `desktop`, or `unknown`, with any other value stored as `unknown`; acquisition context to `single_card`, `pack`, `manual`, or none; value intent to `collection_overview`, `highest_value_sort`, `card_detail`, or none.
- **Metadata:** only typed metadata members SHALL be stored, under snake_case keys: `from` (`catalog_index`), `setCode` as `set_code` (trimmed, uppercased, 1–32 characters), `cardId` as `card_id`, `catalogPrintId` as `catalog_print_id` (JSON `null` when absent), `quantity` (the whole group's copy count, positive), `saveMode` as `save_mode` (`save`, `save_and_add_another`, or `add_one`, default `save`), and `sort` (`value_desc`). Unknown metadata members MUST be dropped. `collection_add_undone` SHALL store no metadata.
- **Refusal:** an unknown event name, a surface not allowed for the event, a missing required context, or an invalid known metadata value MUST answer `400` validation naming the field and store nothing. A body over 4 KiB MUST answer `413`. While the analytics gate fails the route MUST answer `503` `analytics-unavailable`.
- **Success:** an accepted event MUST answer `204` and record a non-payload diagnostic carrying only its categorical fields.

#### Scenario: Record a pack set selection

- **WHEN** a signed-in user posts `pack_set_selected` on `catalog_index` with `setCode` ` mh3 `
- **THEN** one event is stored under that user with acquisition context `pack` and metadata `set_code` `MH3`, and the response is `204`

#### Scenario: Record a group-sized creation

- **WHEN** a create brings a group to 4 copies and the page posts `collection_card_created` on `card_form` with `quantity` 4 and `saveMode` `save_and_add_another`
- **THEN** the stored metadata records `quantity` 4 and `save_mode` `save_and_add_another`

#### Scenario: Record a creation with its acquisition context

- **WHEN** a user saves a new card from the card form reached in the manual add context, and the page posts `collection_card_created` with `acquisitionContext` `manual`
- **THEN** the stored event has acquisition context `manual`

#### Scenario: Record a quick add and its undo

- **WHEN** a user posts `collection_card_created` on `quick_add` with `saveMode` `add_one` and `quantity` 2, and then `collection_add_undone` on `quick_add`
- **THEN** both events are stored, the first with `save_mode` `add_one` and `quantity` 2, the second with no metadata

#### Scenario: Refuse a surface the event does not allow

- **WHEN** a user posts `pack_set_selected` on `card_show`, or `collection_add_undone` on `card_form`
- **THEN** the response is `400` naming `surface`, and no event is stored

#### Scenario: Ignore a body-supplied owner

- **WHEN** a user posts an accepted event whose metadata carries an unknown `userId` member naming another user
- **THEN** the event is stored under the caller with no `userId` metadata

#### Scenario: Normalize an unknown device class

- **WHEN** a user posts `value_surface_engaged` with device class `watch`
- **THEN** the stored device class is `unknown`
