## ADDED Requirements

### Requirement: Target Collection Card Wire Contract

On the target application, the six `/api/v1/cards` operations SHALL be literal routes that take precedence over the versioned not-found fallback, and SHALL apply their checks in this order: OAuth scope; then the collection availability check; then, for create and update, the request media type and the body envelope (valid JSON, a top-level object, and a present `card` member); then the card identifier; then ownership; then, for update, the type of the `card` member; then field validation. The reference application has no availability or media-type check and parses the request body before the OAuth scope check, so a malformed body with a missing, invalid, or under-scoped token answers `400` there and `401` or `403` on the target.

- **Body:** a body that is not valid JSON, a top-level value that is not an object, and a missing `card` member MUST answer `400` with `errors.detail` `Bad Request`. A present `card` member that is `null` or not an object MUST answer the same `400` on create, and on update only after the identifier and ownership checks, so an absent or another owner's card answers `404`. A request whose `Content-Type` is present and is not JSON MUST answer `415` with an `errors.detail` message. A request without a `Content-Type` SHALL be read as JSON.
- **Identifier:** only the 36-character hyphenated UUID form, in either letter case, SHALL identify a card. Any other identifier MUST answer `400` with `errors.detail` `Bad Request`. An absent card and another owner's card MUST answer the same `404` body and headers.
- **Casting:** members of `card` other than the collection fields, including `id`, `user_id`, and `copy_count`, SHALL be ignored. An empty string SHALL cast to the field's default: `game` `mtg`, `finish` `unknown`, `condition` `near_mint`, and no value for every other field. `quantity` SHALL accept a JSON integer or a string holding a base-10 integer, which casts to that integer before the positive-integer rule applies; other values fail with `is invalid`. Text fields SHALL accept JSON strings or `null`; other values fail with `is invalid`.
- **Validation:** field failures MUST answer `422` with `errors` mapping each field to its messages.
- **Conflict:** a create, update, or delete whose deadlock retry is exhausted MUST answer `409` with `errors.detail` `Conflict` and write nothing.
- **Availability:** when the target collection or catalog shape is not current, every operation MUST answer `503` with an `errors.detail` message and write nothing.
- **Documentation:** the public OpenAPI document SHALL describe PATCH and PUT as two operations with distinct operation identifiers sharing one update request schema whose fields are all optional, SHALL describe create with a separate request schema requiring `quantity` and `finish`, and SHALL declare the `400`, `401`, `403`, `404`, `409`, `415`, `422`, and `503` outcomes the operations can return.

#### Scenario: Missing card wrapper on update

- **WHEN** a client with `cards:write` sends PATCH for another owner's card with a body lacking `card`
- **THEN** the API answers `400` before reading the card

#### Scenario: Null card member on update of an absent card

- **WHEN** a client with `cards:write` sends PATCH with `card` set to `null` for a card identifier that names no card of the actor
- **THEN** the API answers `404`, the same as for another owner's card

#### Scenario: Null card member on update of an owned card

- **WHEN** a client with `cards:write` sends PATCH with `card` set to `null` for one of the actor's cards
- **THEN** the API answers `400` with `errors.detail` `Bad Request` and writes nothing

#### Scenario: Malformed card identifier

- **WHEN** a client with `cards:read` requests a card whose identifier is not a hyphenated UUID
- **THEN** the API answers `400` with `errors.detail` `Bad Request`

#### Scenario: Missing scope before ownership

- **WHEN** a client without `cards:write` deletes any card identifier
- **THEN** the API answers `403` before reading any card

#### Scenario: Form-encoded body

- **WHEN** a client sends a create with a form-encoded `Content-Type`
- **THEN** the API answers `415` and writes nothing

#### Scenario: Owner field in the body

- **WHEN** a client creates a card with a `user_id` naming another user
- **THEN** the card belongs to the authenticated actor

#### Scenario: String quantity

- **WHEN** a client creates a card with quantity `"3"`
- **THEN** the API creates three copies

#### Scenario: Collection shape not current

- **WHEN** a client calls a collection operation while the target collection shape is absent or incompatible
- **THEN** the API answers `503` and writes nothing

#### Scenario: Inspect the documented update operations

- **WHEN** the generated public OpenAPI document is inspected
- **THEN** PATCH and PUT on `/api/v1/cards/{id}` have distinct operation identifiers, share an update schema with all fields optional, and create uses a separate schema requiring `quantity` and `finish`
