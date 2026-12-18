## ADDED Requirements

### Requirement: Collection Import And Export Routes

The `Collection` feature SHALL serve the collection import and export routes of the `collection-portability` capability through one import pipeline and one export pipeline shared by every format and transport, with each format a provider registered once in the feature's composition: `GET /api/v1/collection/export/{format}` for bearer clients under the `cards:read` scope policy and the public `errors` envelope, and `GET /app-api/collection/export/{format}`, `GET /app-api/collection/export/{format}/summary`, `POST /app-api/collection/import/{format}/preview`, and `POST /app-api/collection/import/{format}/apply` for the Vue application under the authenticated-user policy, the application request protection on unsafe methods, and Problem Details. Each `{format}` segment SHALL be bound by a route constraint built from the registered providers of that direction, so an unregistered id matches no route. Imports have no bearer transport. Every route MUST take the owner only from the current-user contract, and both export transports MUST send identical bytes for the same format, collection, and instant. Imports and exports MUST reach catalog data only through the published Catalog contracts: the print lookup contract SHALL resolve every requested print identifier and read the ManaBox CSV export's set names and rarities on the caller's transaction, and the import resolver's reference lock SHALL hold every referenced print, each with a bounded number of queries independent of the copy count. Every import or export statement on `public.cards` MUST carry the owner predicate, except that a backup insert may conflict on another owner's copy identifier. The pipelines, provider contracts, registry, and the ManaBox CSV export SHALL live in the feature's own `Internal/Portability` area, the ManaBox CSV import in `Internal/Import`, and the Grimoire backup in `Internal/Backup`.

#### Scenario: Same export on both transports

- **WHEN** the same owner exports `grimoire-backup` through `/api/v1/collection/export/grimoire-backup` and `/app-api/collection/export/grimoire-backup` at the same instant
- **THEN** the two bodies are byte-identical

#### Scenario: Imports have no bearer transport

- **WHEN** a bearer client calls `POST /api/v1/collection/import/grimoire-backup/preview`
- **THEN** no import route answers it, and the import is reachable only under `/app-api/collection/import/` with an authenticated session

#### Scenario: Unregistered format on the public export

- **WHEN** a caller with `cards:read` sends `GET /api/v1/collection/export/zip`
- **THEN** the `/api/v1` fallback answers `404` with the `errors` envelope and no collection data is read

#### Scenario: Resolve a maximum-size backup with bounded catalog queries

- **WHEN** a 100,000-copy backup is previewed or applied against an available catalog
- **THEN** print resolution and the reference hold issue a bounded number of catalog queries independent of the copy count
