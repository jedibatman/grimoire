## MODIFIED Requirements

### Requirement: Collection Feature And Collection Table

The application backend SHALL implement the collection in one `Collection` feature with one collection service serving two transports: `/api/v1/cards/**` for bearer clients, under the `cards:read` and `cards:write` scope policies and the public `errors` envelope, `/app-api/collection/cards/**` for the Vue application, under the authenticated-user policy, the application request protection on unsafe methods, and Problem Details. The same feature SHALL serve the browser-only import routes `/app-api/collection/import/**`, the owned count route `GET /app-api/collection/owned-counts`, and the exact add undo route `POST /app-api/collection/undo-add`, which have no bearer transport, under the authenticated-user policy, the application request protection on unsafe methods, and Problem Details. Both card transports MUST take the owner only from the current-user contract and MUST return identical representations of one group; the browser create MAY carry the inserted copy identifiers and the print's copy count beside its representation, the browser item MAY carry its print and the owner's other groups of the same card, and the browser list answers entries made from groups ("Collection List Entries") where the public list answers groups. The feature MUST reach catalog data only through published Catalog contracts; for an import, the print lookup contract SHALL resolve every requested print identifier and every requested set-code-and-collector-number pair, and the import resolver's reference lock SHALL hold every referenced print against concurrent removal, each with a bounded number of queries independent of the row count. For the owned count route, a catalog contract named for the collection SHALL answer every print of the requested Oracle cards in one query. For the browser list, a catalog contract named for the collection SHALL answer the pictures, rarities, and sets of the owner's prints in one query, and which Oracle cards fit chosen colors and types in at most one more. The feature SHALL publish a collection reader contract, a post-commit mutation observer contract whose failures never undo a committed mutation, and an owned-copy count contract for the deck report.

- **Mapping:** the feature SHALL map `public.cards` in its own database context, excluded from EF Core migrations.
- **Manifest:** an exact collection shape manifest, version 1, SHALL describe `public.cards`: every column, type, default, and nullability; the `user_id` key to `users` with `ON DELETE CASCADE`; the `catalog_print_id` key to `catalog_prints` with `ON DELETE SET NULL`; and the exact `cards_*` constraint and index names.
- **Migration step:** a collection shape step, ordered after the catalog shape step, SHALL create the version 1 shape when the table is absent, or verify an existing table exactly. A mismatch MUST refuse with the differing object class and change nothing. Its read-only preflight MUST refuse with `ownership` when an existing table is not owned by the migration role, or when the step would create the table and the migration role neither owns nor holds `REFERENCES` on `users` and `catalog_prints`, before any step writes. The catalog shape step's preflight, which runs first, already refuses a migration role that does not own `catalog_prints`, so in practice that case refuses there. The step SHALL record a `collection` row in the shape-version table.
- **Gating:** collection reads and writes MUST require the database marker to match, the `collection` row to name version 1, and the `catalog` row to name the version the running code expects. Catalog readiness MUST NOT gate the collection; an import's resolution alone reports `catalog_not_synced` when the catalog is not generally ready, without gating any other collection read or write.
- **Owned-copy counts:** the owned-copy count contract SHALL return, for an owner and a set of Oracle card identifiers, the number of the owner's copies whose catalog print belongs to each Oracle card, counting every finish and condition and no print-less copy, and zero for an identifier with no copies. While the collection gate fails it MUST answer unavailable rather than fail, so that a consumer shows ownership as unknown rather than zero.
- **Grants:** the web role SHALL receive `SELECT`, `INSERT`, `UPDATE`, and `DELETE` on `public.cards`, registered as an owned table, and the privilege fact check MUST fail if the web role owns it or holds `TRUNCATE`, `REFERENCES`, or `TRIGGER` on it.

#### Scenario: Create the collection table

- **WHEN** `migrate` runs on a marked database without `public.cards`
- **THEN** the collection step creates the version 1 shape with both foreign keys and stamps the `collection` row with version 1

#### Scenario: Verify an existing collection table

- **WHEN** `migrate` runs again on a database whose `public.cards` matches version 1
- **THEN** the collection step verifies the shape, changes nothing, and leaves the `collection` row naming version 1

#### Scenario: Refuse a mismatched collection table

- **WHEN** `migrate` finds `public.cards` with a catalog reference that does not set null on delete
- **THEN** the step refuses with object class `constraint` and changes nothing

#### Scenario: Refuse creation without a reference privilege

- **WHEN** `migrate` would create `public.cards` and the migration role neither owns nor holds `REFERENCES` on `users`
- **THEN** the preflight refuses with `ownership` before any step writes

#### Scenario: Collection shape not current

- **WHEN** a collection request arrives while the `collection` row is missing or names another version
- **THEN** both transports answer with the collection-unavailable outcome and nothing is written

#### Scenario: Same representation on both transports

- **WHEN** the same owner reads the same group through `/api/v1/cards/{id}` and `/app-api/collection/cards/{id}`
- **THEN** the card representations are identical

#### Scenario: Count owned copies for a deck

- **WHEN** the deck report asks for an owner's copies of two Oracle cards, one held as a foil copy and an `unknown`-finish copy of different prints, the other not held
- **THEN** the contract answers two for the first and zero for the second

#### Scenario: Count owned copies while the collection is unavailable

- **WHEN** the deck report asks for owned copies while the `collection` shape row is missing
- **THEN** the contract answers unavailable without an error, so a consumer can show ownership as unknown rather than zero

#### Scenario: Observer failure after commit

- **WHEN** a registered mutation observer throws after a collection mutation commits
- **THEN** the mutation stays committed and the request succeeds

#### Scenario: Import routes have no bearer transport

- **WHEN** a bearer client calls `POST /api/v1/cards/import/preview`
- **THEN** no import route answers it, and the import is reachable only through `/app-api/collection/import/**` with an authenticated session

#### Scenario: Lookup and undo routes have no bearer transport

- **WHEN** a bearer client calls `GET /api/v1/cards/owned-counts` or `POST /api/v1/cards/undo-add`
- **THEN** no owned count or undo route answers it, and both are reachable only under `/app-api/collection/` with an authenticated session

#### Scenario: Count owned prints with one catalog query

- **WHEN** the owned count route is asked for 50 Oracle cards
- **THEN** the collection's catalog contract answers their prints with one catalog query, and the owner's copies are counted with one more

#### Scenario: Resolve a maximum-size import with bounded catalog queries

- **WHEN** a 10,000-row import is previewed or applied against an available catalog
- **THEN** print resolution and the reference hold issue a bounded number of catalog queries independent of the row count, and each row resolves as it would alone
