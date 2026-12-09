## ADDED Requirements

### Requirement: Collection Backup Routes

The `Collection` feature SHALL also serve the collection backup routes of the `collection-portability` capability, through one backup service shared by every transport: `GET /api/v1/collection/backup` for bearer clients under the `cards:read` scope policy and the public `errors` envelope, and `GET /app-api/collection/backup`, `POST /app-api/collection/backup/preview`, and `POST /app-api/collection/backup/apply` for the Vue application under the authenticated-user policy, the application request protection on unsafe methods, and Problem Details. The backup import has no bearer transport. Both export transports MUST take the owner only from the current-user contract and MUST send identical bytes for the same collection and instant. The backup import MUST reach catalog data only through the published Catalog contracts: the print lookup contract SHALL resolve every requested print identifier, and the import resolver's reference lock SHALL hold every referenced print, each with a bounded number of queries independent of the copy count. Every backup statement on `public.cards` MUST carry the owner predicate, except that an insert may conflict on another owner's copy identifier. The backup code SHALL live in the feature's own `Internal/Backup` area.

#### Scenario: Same export on both transports

- **WHEN** the same owner exports through `/api/v1/collection/backup` and `/app-api/collection/backup` at the same instant
- **THEN** the two bodies are byte-identical

#### Scenario: Backup import has no bearer transport

- **WHEN** a bearer client calls `POST /api/v1/collection/backup/preview`
- **THEN** no backup import route answers it, and the import is reachable only under `/app-api/collection/backup/` with an authenticated session

#### Scenario: Resolve a maximum-size backup with bounded catalog queries

- **WHEN** a 100,000-copy backup is previewed or applied against an available catalog
- **THEN** print resolution and the reference hold issue a bounded number of catalog queries independent of the copy count
