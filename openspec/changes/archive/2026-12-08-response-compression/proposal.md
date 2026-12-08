## Why

Grimoire sends every response uncompressed, and a few of them are large. The main JavaScript bundle is 209 KB on every cold load. Home reads the whole collection list on every visit, about 371 KB for 1,000 copies; the design guide lists that as a known gap. Deck workspaces, catalog search pages, and playtest views are tens of KB each and come back on every edit, search, or action. Brotli at its fastest setting cuts the bundle and the collection list to about 80 KB each.

**Status: drafted 12/8/2026. Plan review closed after three rounds; the Repository Owner then asked to simplify on 12/8/2026, and the redraft's review closed in round 4 with no further material findings (design, Review Record). Approved by the Repository Owner 12/8/2026 (Brotli `Fastest`, playtest session view kept). Built on `change/response-compression/a`, validated, and reviewed at T1 with no material findings; merged into `main` and archived with spec sync 12/8/2026.**

## What Changes

- **Compress a short list.** ASP.NET Core's response compression middleware, Brotli first and gzip second, at `CompressionLevel.Fastest`, with `EnableForHttps = true`, runs only for these path prefixes: `/app-assets/assets` (hashed JavaScript and CSS), `/app-api/collection/cards`, `/app-api/decks`, `/app-api/catalog/mtg/cards`, and `/app-api/playtests/sessions`.
- **Everything else stays as it is.** Every other response, every account, sign-in, and provider route included, is never compressed, because the middleware never runs for it.
- **Docs.** A short Response Compression note in `docs/architecture.md`; the design guide's Home note changes to match.

No route, schema, dependency (the middleware ships with ASP.NET Core), CI, Compose, or frontend change.

## Capabilities

### New Capabilities

<!-- None. -->

### Modified Capabilities

- `modern-dotnet-platform`: gains "Listed Response Compression".

## Impact

- **Backend:** new `src/backend/Grimoire.Server/Http/ResponseCompressionPolicy.cs`; two lines in `src/backend/Grimoire.Server/Program.cs`.
- **Tests:** new `tests/Grimoire.Server.IntegrationTests/Http/ResponseCompressionTests.cs` and `ResponseCompressionPostgreSqlTests.cs`, which use the existing transport hosts and `ProviderTestHost` without editing them.
- **Docs:** `docs/architecture.md` and `docs/design/design-system.md`, both shared.
- **Coordination:** `collection-lookup-quick-add` is asked to drop its `meta.search.query` echo from the collection list, which its session says is cheap; whichever change lands second confirms in its review that the echo is gone, and no code enforces it. That change and `track-and-shorten-validation` also share `docs/architecture.md`, and quick-add shares `docs/design/design-system.md`. If another change claims `Program.cs` first, this change's first slice moves the pipeline setup into its own file and adds that file to the write set before the claim.
- **Unchanged:** HTTP-only serving (HTTPS-only is a later change), `ResponseSecurity`, the identity gate, the OpenAPI documents, `README.md`, the frontend, and the `grimoire-app` project.
