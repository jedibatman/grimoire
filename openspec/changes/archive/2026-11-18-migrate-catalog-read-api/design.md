## Context

`migrate-catalog-read-api` is umbrella child 5.1 (`openspec/changes/modernize-grimoire-platform/`, Decision 2 and task 5.1). It builds on the archived `bootstrap-dotnet-platform` and `establish-dotnet-identity` children.

**What exists today:**
- **Target catalog:** only the bootstrap probe. `Features/Catalog` maps `GET /app-api/bootstrap/catalog/cards` and `/cards/{id:guid}` under the `AuthenticatedUser` policy.
  - It reads three legacy tables through the hardened read-only legacy catalog connection, with escaped `ILIKE` name matching and 21-row look-ahead paging.
  - The state tokens are `available`, `absent`, `incompatible`, and `not_ready`. `CatalogStateProbe` already refuses a recorded verification whose manifest version differs, with `legacy_catalog_verification_required`.
  - `LegacyCatalogShape.v1.json` fingerprints 23 columns, and the version string `v1` is hard-coded in `LegacyCatalogShape.cs`.
- **Vue:** shows `/catalog` and `/catalog/cards/:id` with a "Bootstrap Probe" label.
- **`/api/v1`:** has the seven scope policies, the `401` and `403` envelopes, and an anonymous `/api/v1/{**path}` `404` fallback, but no catalog operation. The deny-all default and fallback authorization policies from identity Task 8.1 apply.
- **Not served:** `/api/health`, `/api/openapi`, and `/api/docs`. They fall through to the Vue shell, and nothing calls `MapOpenApi`.
- **OpenAPI:** the one application document is generated at build time in Production (`Grimoire.Server.csproj`) and drift-checked against the committed copy.
- **Phoenix reference:** catalog search, filtering, ranking, display-print choice, and grouping live in `src/lib/grimoire/catalog.ex`; presentation in `src/lib/grimoire/catalog/card_presentation.ex` and `src/lib/grimoire_web/controllers/catalog_json.ex`; locale in `src/lib/grimoire/localization.ex`; and the browser views in `src/lib/grimoire_web/live/catalog_live/`.
  - Search calls `pg_trgm` `similarity` and `word_similarity` (strong 0.72, weak 0.6) and `fuzzystrmatch` `levenshtein_less_equal`, unqualified, through the connection's `search_path`. The edit distance is 1 for query tokens of four or fewer characters, otherwise 2, with the same first letter. A stop-word list and token-coverage thresholds also apply.
  - Symbology comes from the committed `src/priv/catalog/mtg/symbology_seed.json`.
- **Identity handoffs owned here** (umbrella task 5.1):
  - host `/api/docs` with the registered documentation client and its `{issuer}/api/docs/oauth2-redirect`;
  - generalize accessibility to every application route;
  - own the browser-local theme control and its storage key, and prove the two deferred `identity-and-access` theme scenarios;
  - add the documentation page's PKCE requirement to `public-api`;
  - map `/api/v1` operations as literal routes ahead of the fallback.
- **Baseline known gaps owned here:** `public-api-filter-encoding`, `public-api-pagination-prefix-parsing`, and the catalog halves of `public-api-serializer-schema-drift` and `catalog-image-provider-boundary`.

**Discovery.** Three read-only lanes inventoried the Phoenix reference, the target seams, and the contract on 2026-11-17. Their reports drive the decisions below and were not committed.

## Goals / Non-Goals

**Goals:**

- Complete target catalog reads, in the browser and over `/api/v1`, matching the normative specs and Phoenix's observed behavior, with every intentional difference named.
- Make catalog presentation normative where `public-api` already defers to `catalog-management`.
- Close the identity handoffs and the owned baseline gaps, and remove every bootstrap catalog seam.
- Produce the umbrella's read-only evidence classes: fixtures, a representative read-only comparison against canonical data, and contract, query, diagnostic, accessibility, and performance evidence.

**Non-Goals:**

- Catalog import, seed, refresh, pricing, the administrator import operation, jobs, standard-family derivation, and adopting catalog tables into the target database. These belong to `migrate-catalog-ingestion-operations`.
- Collection controls embedded in catalog pages (the add buttons, the add-print modal, the opened-set selector, the re-identification banner, and the `return_to`, `acquisition_context`, `add_print`, and `catalog_print_id` URL parameters). These belong to `migrate-collection`.
- Catalog instrumentation events, which belong to `migrate-analytics`.
- Writing any legacy or catalog table, or adding indexes to the preserved database.
- Pointer-only hover previews of prints. The keyboard-accessible image dialog covers that need.

## Decisions

### 1. Capabilities, handoffs, and runtime scope

This child modifies the four capabilities the umbrella assigns, `catalog-management`, `public-api`, `modern-dotnet-platform`, and `vue-frontend-application`, and also `delivery-and-operability`:

- **Why `delivery-and-operability`:** the catalog read logging scenario is new behavior, and the two scenarios that name the bootstrap request and bootstrap rollback are reworded to target-true language at the same time.
- **Umbrella edits:** the Decision 2 row and task 5.1 gain the capability in this change's planning commit (orchestrator decision, 2026-11-17).
- **Scenarios unchanged:** read-owned `catalog-management` and `public-api` scenarios are already stack-neutral and stay as written. Scenarios that ingestion produces (seed, import, standard-family derivation, featured-print choice) are proved here from fixture rows on the read side only.
- **Scoped to the target:** the stricter target-only wire behavior (whole-integer pages, plain repeated keys, the search-text bound, the hyphenated-UUID rule, and the documentation page) is scoped "on the target application" in `public-api`. The frozen Phoenix reference therefore stays conformant.
- **Identity scenarios:** the deferred "Expect theme preference to roam with the account" and "Apply the browser-local theme choice" scenarios stay unchanged in `identity-and-access`. This child proves them, they appear in the scenario map, and archive Task 5.1 lists them.

`catalog-image-provider-boundary` closes for reads. Images stay optional remote Scryfall links that never gate search, detail, or readiness, and the shell CSP admits only the Scryfall image hosts. A provider-role split remains an ADR consequence, not current work.

Handoffs, appended to the umbrella in the planning commit:

| To | Handoff |
| --- | --- |
| `migrate-catalog-ingestion-operations` (5.2) | Adopt or create the catalog tables in the target database using the v2 shape manifest. Switch the read source from the legacy connection, add any catalog indexes the performance evidence calls for, and own the target symbology copy's refresh. |
| `migrate-collection` (5.3) | The catalog detail collection controls and their URL parameters listed in Non-Goals, and reuse of the Catalog display-locale contract for collection display fields. |
| `migrate-analytics` (5.4) | The Phoenix catalog instrumentation events. |

### 2. Read through the legacy connection with a v2 shape manifest

Reads keep using the hardened read-only legacy catalog connection, with no change tracking. `LegacyCatalogShape.v2.json` replaces v1:

- **Tables:** every column the reads use from `catalog_imports`, `catalog_oracle_cards`, and `catalog_prints`. This covers concept and print `payload`, counts, prices, availability flags, variation links, set fields copied onto prints, `standard_release_root_code`, `scryfall_uri`, `image_uri`, `released_at`, `selection`, and `source_kind`. From `catalog_sets` it takes only `code`, `name`, `released_at`, and `icon_svg_uri`, which the filter options read. Task 2.1 captures the exact list from the Phoenix migrations.
- **Extensions:** `pg_trgm` and `fuzzystrmatch`, by name, with their schema pinned to `public`. Versions are not fingerprinted. Every search SQL call is schema-qualified (`public.similarity`, `public.word_similarity`, `public.levenshtein_less_equal`), so the reader's `search_path` does not matter.
- **Privileges:** a new probe object class, checked at inspection and by the state probe:
  - `has_table_privilege(..., 'SELECT')` on each manifest table;
  - `has_schema_privilege(..., 'USAGE')` on the extension schema;
  - `has_function_privilege(..., 'EXECUTE')` on the three functions, named by exact `regprocedure` signatures.

  Extensions are checked before privileges, so a missing extension reports the `extension` class instead of a probe failure from an unresolvable signature.

  A failure leaves the state `incompatible` with object class `privilege`. A `42501` raised during a read maps to the catalog-unavailable outcome, never to a `500`.

The manifest version is read from the resource, replacing the hard-coded `v1`. The existing version comparison then makes every v1 verification `incompatible` with `legacy_catalog_verification_required` until `inspect-legacy` runs again.

Reader grants live in the test harnesses, not Compose. Compose has no legacy database or reader role. The plan updates each grant site:

- `src/frontend/e2e/fixtures/cluster.sql`, and the role grants that move out of `legacy-catalog.sql` into the per-harness setup;
- `PostgreSqlFixture.cs`: its `readableTables`, the `DigestTableRows` row digest, and `EffectivePrivilegeSnapshotSql`, all gaining `catalog_sets`.

The operations guide gives the exact `GRANT` statements for a developer's own reader role.

**SQL shape:**
- Search uses parameterized raw SQL through the legacy context (`SqlQuery`/`FromSql`). Statements are SELECT-only: no `WITH` and no `INTO`, which the `ReadOnlyCommandInterceptor` refuses. Subqueries and `EXISTS` are used as Phoenix does.
- Optional predicates are assembled from constant SQL fragments; every value is a parameter. A test runs every query shape through `ReadOnlyCommandPolicy.IsRead`.
- Detail and grouping use no-tracking LINQ where that expresses the query.
- No Dapper, repository layer, or mapper is added.

The state probe result is cached for five seconds, keyed by the legacy connection identity and the verification row, so each read does not repeat the catalog introspection queries. Every state is cached, refusals included. Expiry uses the injected `TimeProvider`, so tests that change readiness advance the fake clock past the window.

### 3. Catalog feature structure and published contracts

`Features/Catalog` keeps one internal feature module, `CatalogModule.cs`, organized as follows:

- **`Contracts`:**
  - `ICatalogReadiness`, returning the state token plus general and Commander readiness, with a `CatalogReadinessSnapshot` record;
  - `IDisplayLocaleResolver`, for collection display fields later.
- **`Internal/Persistence`:** the v2 legacy context and entities, the state probe, and the search SQL.
- **`Internal/Rules`:** the product rules, each named `*ProductRule`, covering:
  - search matching and ranking, display print, print families, and special prints;
  - release status, treatment labels, legalities, finishes and prices;
  - price and date display, display locale, image fallbacks, Oracle text and symbols;
  - filter options.
- **`Internal/Reading`:** the one read service that both transports call, plus the representation records.
- **`Internal/Http`:** the two endpoint groups and the parameter binder.

**Display locale.** A Catalog rule mirrors `Localization` in Phoenix:

- The saved locale comes from the Accounts current-user contract (`CurrentUser.Locale`), which already exists.
- Otherwise `Accept-Language` is parsed as Phoenix does: comma split, `;q=` weights with a default of 1.0, sorted by weight. The first mappable tag wins: an exact supported tag; `en-<region>`, which gives `en-GB` for GB, IE, AU, NZ, and ZA and `en-US` otherwise; or a bare `en`, which gives `en-US`.
- The final fallback is `en-US`.

Accounts is not changed, so identity's sign-in locale seeding stays exactly as archived, and no new Accounts contract is published.

**Clock and readiness ordering.** Presentation that depends on the date uses an injected `TimeProvider` and UTC dates. The readiness probe orders completed imports by `finished_at DESC NULLS FIRST, inserted_at DESC`, which matches Phoenix's PostgreSQL default; a fixture pins it.

### 4. Search, filters, and ordering port Phoenix exactly, with six named fixes

The C# port reproduces Phoenix, including the following parity hazards, each pinned by a named rule and a fixture row:

- **Query normalization:** the query is trimmed and lowercased as Elixir's `String.downcase/1` default mode does, which maps every capital and final sigma to `σ`, so a typed `ς` does not match a stored `σ`. Blank and `*` mean browse.
- **Tokenization:** query tokens are Unicode alphanumeric runs minus the stop words. SQL-side name tokens split on `[^a-z0-9]+` of `lower()` text. The two sides differ for accented names exactly as Phoenix does.
- **Filter normalization:** sets and colors are upper-cased, and rarities and types lower-cased, with Elixir's default-mode `String.upcase/1` and `String.downcase/1` mappings rather than .NET invariant casing. Values are trimmed, blanks are dropped, and duplicates are removed after the case transform, keeping first occurrence.
- **Predicates and ranking:**
  - The coverage threshold: a query of two or fewer tokens needs every token to match; a longer query needs at least the larger of n−1 and 2.
  - Ranking buckets 0–7 and their tie-break keys.
  - The browse order: released first, by comparing the payload's ISO `released_at` text with the current UTC date as text rather than casting it, then newest, then name.
  - Special products are left out of ordinary results.
- **Filters:** set and rarity must be satisfied by the same print. All selected colors must be present; `C` alone means an empty identity, and `C` with a color means no results. Type values match as any-of, case-insensitive substrings.
- **Display-print key:** the Erlang term-order tuple. It compares the print `id` as its lowercase hyphenated string, ordinally, not as a `Guid`. Collector numbers sort naturally, with digit runs compared as arbitrary-size integers before text runs, element by element. The stored featured print is preferred unless set or rarity filters are active.
- **Paging:** twenty results per page, with `count(*)` totals and a 64-bit offset.

Six Phoenix defects are fixed and listed as sanctioned differences in the differential evidence:

1. **Wildcard escaping:** `%`, `_`, and `\` are escaped in substring matching, so substring means contiguous substring, as the spec says.
2. **Tie-breaking:** every ordering ends with the concept `id`, so equal keys are deterministic, as the spec says.
3. **Special-print flag:** `is_special_print` uses the full special-print rule that grouping uses.
4. **Page parsing:** on the target, `page` accepts only digits with a value from 1 to 2,147,483,647, and anything else selects page 1. `2junk` therefore selects page 1, which closes `public-api-pagination-prefix-parsing`. The Vue parser uses the same bound.
5. **Tokenless search:** a non-blank query with no tokens after stop-word removal, such as `the` or `%`, makes Phoenix order by a literal constant, which PostgreSQL rejects with `42P10`, so Phoenix answers with a server error. The target leaves out the constant sort keys and answers normally.
6. **NUL characters:** PostgreSQL text rejects U+0000, so Phoenix answers a search or filter value containing one, or an unpaired surrogate, with a `400` error response, because the endpoint maps PostgreSQL's `22021` rejection to Bad Request. On the target such search text or color matches nothing and sends no statement; an unusable set, rarity, or type value is dropped as an alternative that cannot match.

Other target-only differences, all specified in `public-api`:

- **Repeated keys:** plain repeated keys bind like the bracket form, which closes `public-api-filter-encoding` together with the bracket regression fixtures.
- **Search text bound:** search text longer than 200 Unicode code points after trimming returns `400`, after the scope and readiness checks. Contract tests cover exactly 200 and 201 code points, including astral characters. The browser field's `maxlength` counts UTF-16 code units, so it can never exceed the server bound.
- **Malformed identifiers:** only the 36-character hyphenated UUID form is accepted. Phoenix also accepts a raw 16-byte string and then returns `404`.
- **Purchase links:** `purchase_links` is `{}` where Phoenix passes a stored JSON `null` through, matching the spec's object type.
- **Unknown parameters:** keys such as `limit` are ignored.

The filter options come from `GET /app-api/catalog/mtg/filter-options`:

- **Sets:** only sets with metadata that have prints, ordered newest release first with undated sets first (PostgreSQL's default for a descending sort, as Phoenix's `desc: s.released_at` intends), then by code. This is the evident intent of the Phoenix code; its effective order is set code because of `DISTINCT ON`. The difference is browser-only and recorded.
- **Rarities:** common, uncommon, rare, mythic, special, then the rest alphabetically.
- **Types:** capitalized words before the em dash of non-special type lines, sorted.

### 5. Presentation and wire representation

The ADDED `catalog-management` requirement fixes the presentation rules, and the representations follow `catalog_json.ex` field by field. Wire mechanics:

- **Field names:** every representation member carries `[JsonPropertyName]` in snake_case, including the literal `blank?`. The global camelCase policy stays untouched, so the generated schemas and the wire cannot disagree.
- **Wire types:** `prices` values are decimal strings that keep the database scale, through a converter plus a matching schema transformer. `cmc` is a number or `null`. `payload` is raw JSON (`JsonElement`). `prices_display` holds only the chosen currency's non-null keys.
- **Symbol tokens:** a typed record with the five required fields plus the seed's other keys as optional and nullable members. An unknown symbol gets the five-field default from the requirement.
- **Schema test:** each document's schemas are compared against serialized fixture responses. This closes `public-api-serializer-schema-drift` for the catalog.

The symbology source is a target-owned embedded copy, `Features/Catalog/Internal/Symbology/symbology.v1.json`. A test keeps it byte-equal to `src/priv/catalog/mtg/symbology_seed.json` until cutover, and 5.2 owns refreshing it.

The shell CSP in `TargetSpaHosting.cs` gains `img-src 'self' data: https://cards.scryfall.io https://svgs.scryfall.io`, and its tests change with it. The v2 fixture uses image URLs on those two hosts, and the e2e `fixtureImageHosts` routes them so no network request leaves the test.

### 6. Two transports, one read service

| Transport | Routes | Policy | Success | Failure |
| --- | --- | --- | --- | --- |
| Public | `GET /api/v1/catalog/mtg/cards`, `/cards/{id}`, `/cards/{id}/prints`, `/prints/{id}` | `ApiScope:catalog:read` | `data` (search adds `meta`) | `errors` envelope: `401`/`403` from the bearer policies; `503` readiness; `400` malformed id or overlong `q`; `404` absent |
| Browser | `GET /app-api/catalog/mtg/cards`, `/cards/{id}`, `/cards/{id}/prints`, `/prints/{id}`, `/filter-options` | `AuthenticatedUser` | same representations and `meta` | Problem Details: `urn:grimoire:problem:catalog-unavailable` with `catalogState` and reason, `…:catalog-card-not-found`, `…:catalog-print-not-found`, `…:validation` |

- **Order of checks:** scope, then readiness, then the search-text bound or identifier, on both transports. Identifiers are bound as strings, so a malformed value never falls through to the `/api/v1` fallback.
- **Error envelopes:** `PublicApiFailures` (Accounts contracts) gains generic `400`, `404`, and `503` envelope writers. The catalog `503` detail text lives in Catalog and names the target action ("Run the target catalog inspection after the legacy catalog is ready"), not Phoenix commands.
- **Unexpected failures:** an unhandled exception on an `/api/v1/**` request returns a `500` `errors` envelope, as Phoenix does, never Problem Details. Every other target path keeps the Problem Details `500`.
- **Trace identifier:** every `/api/v1/**` and `/api/health` response carries an `X-Trace-Id` header holding the trace identifier the request log records, so a public client can correlate a failure while the envelope stays Phoenix-exact. The public document declares the header.
- **Health:** `GET /api/health` is added, anonymous, with exactly `{"status":"ok","service":"grimoire"}`.
- **API fallback:** an anonymous `/api/{**path}` route returns a Problem Details `404` for every other `/api` path. `/api/v1/{**path}` outranks it, and literal routes and the documentation middleware outrank both.
- **Bootstrap removal:** `CatalogBootstrapEndpoints`, `CatalogReader`, `CatalogListRequest`, the `Bootstrap` tag, and the `x-grimoire-bootstrap` extension are removed by the orchestrator at integration (Task 3.4). Probe consumers move as follows:
  - **Backend and scripts:** `AccountHttpBoundaryTests` and `AccountSessionPostgreSqlTests` use `GET /app-api/catalog/mtg/cards`, because their checks need a route that refuses anonymous callers and `GET /app-api/account/session` allows them. `stack.mjs verify` checks the anonymous `401` on every catalog route.
  - **Vitest suites:** `api/catalog`, `api/client`, `app/antiforgeryRotation`, `app/catalog`, `app/identities`, `app/session`, `app/settings`, and `features/catalog/urlState`. The `session.test.ts` assertions that no catalog call happens move to the new catalog route.
  - **e2e:** `fixtures.ts` `catalogListPath` and its four e2e users, `accounts.e2e`, `authorize-continue.e2e`, and `shell.e2e`.
  - **Scripts:** `check-boundaries.mjs` uses `@/features/home` as its live fixture, and `check-bundle-budgets.mjs` uses `src/features/home/` as the initial closure.
- **Diagnostics:** catalog endpoints set the catalog state on `TargetDiagnosticContext`, so the existing `TargetRequestCompletionMiddleware` event carries the route template, outcome, elapsed time, and, once readiness has been consulted, the catalog state as the single event. A session or scope refusal happens before readiness, so its event has no catalog state. Nothing logs `q`, filter values, identifiers, or payloads.

### 7. Two OpenAPI documents

`Microsoft.AspNetCore.OpenApi` generates two documents:

| Document | Contents | Purpose |
| --- | --- | --- |
| Application (current name kept, version label no longer `bootstrap`) | `/app-api/**`, `/health/live`, `/health/ready` | source of `src/frontend/src/api/generated/schema.ts` |
| Public (`public`) | `GET /api/health` and the implemented `/api/v1/**` operations | served at `/api/openapi` |

- **Grouping:** the public endpoints use `.WithGroupName("public")`, and both documents override `ShouldInclude`, so no endpoint lands in both.
- **Generation and drift:** generation stays build-time in Production, which keeps out Development-only routes such as `/dev/mailbox`. `GrimoireCheckOpenApiDocument` in `Grimoire.Server.csproj` compares and updates both files.
- **Serving:** `/api/openapi` serves the committed public JSON as an embedded resource, anonymously. No runtime `MapOpenApi` is mapped, so no query parameter can reach another document. The resource is embedded before generation runs, so updating the public document takes a rebuild after `-p:UpdateOpenApiDocument=true`; a test compares the served bytes with the committed file. The `/api/openapi` and `/api/docs` endpoints are excluded from both documents.
- **Public document content:**
  - an `oauth2` authorization-code scheme (`/openid/authorize` and `/oauth/token`) with the seven public scopes;
  - a `catalog:read` requirement on each catalog operation;
  - bracket-array parameters (`sets[]` and the others, `style: form`, `explode: true`; the generated browser client sends the bracket keys);
  - the `400`, `401`, `403`, `404`, and `503` responses.
- **Document tests:** the application test keeps forbidding `/api/` paths, and a new public test forbids `/app-api`, browser, and protocol paths.

Later children add their `/api/v1` operations to the public document.

### 8. Documentation page

`/api/docs` uses `Swashbuckle.AspNetCore.SwaggerUI` for the UI only, which matches Phoenix's Swagger UI page. Lane B's entry check confirms the MIT license, `net11.0` compatibility, and a clean NuGet audit, then pins the version. It also confirms which files the pinned version serves and whether they use inline script.

- **Routes:** the middleware serves `/api/docs` (redirecting to `/api/docs/index.html`, which the tests expect) and an exact allowlist of its static files: `index.html`, `index.js`, `index.css`, `swagger-ui.css`, `swagger-ui-bundle.js`, `swagger-ui-standalone-preset.js`, `oauth2-redirect.js`, and the two favicons. Every other `/api/docs/**` path, including the pinned unguarded `oauth2-redirect.html` and its embedded-provider aliases such as `/api/docs/oauth2-redirect/html`, returns the Problem Details `404`.
- **Callback:** the registered callback is extensionless, so a literal anonymous endpoint at `/api/docs/oauth2-redirect` serves a target-owned callback page with the docs CSP.
  - The page first loads a small target-owned same-origin guard script, served by its own literal anonymous endpoint at `/api/docs/oauth2-redirect-guard.js` so the `/api/{**path}` fallback cannot answer it; the route-precedence test covers both paths. Inside a `try`/`catch`, the guard checks for an opener that carries `swaggerUIRedirectOauth2`. Only then does it load the pinned `oauth2-redirect.js`.
  - With no opener, a cross-origin opener, or a non-Swagger opener, the page shows a static "return to the documentation page" message, posts nothing, and raises no script error.
  - These routes are mapped with explicit anonymous metadata, so neither the deny-all policies nor the `/api/{**path}` fallback catch them.
- **Configuration:**
  - reads `/api/openapi`;
  - client `11111111-1111-1111-1111-111111111111` with `usePkceWithAuthorizationCodeGrant` and no secret;
  - `OAuth2RedirectUrl` set to `{Identity:Issuer}/api/docs/oauth2-redirect`;
  - `displayOperationId`, `defaultModelsExpandDepth: -1`, `persistAuthorization: false`, and `deepLinking: false`, so nothing reaches storage or the URL hash.
  - The page description tells the reader to sign in on the target first and links to sign-in, because a magic link opens in another tab and cannot complete a popup flow.
- **Headers:**
  - a docs-specific CSP of `default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'`. Any inline Swagger UI configuration is served as a same-origin file instead.
  - `Referrer-Policy: no-referrer` and `Cache-Control: no-cache`.
  - No `Cross-Origin-Opener-Policy` on the documentation routes, `/openid/authorize`, the sign-in shell, `/openid/authorize/continue`, or the callback. A header test pins that.
- **Development server:** the `^/api/` proxy lets developers load and read the page on the Vite server. Authorizing needs the issuer origin, because the callback resolves against the issuer.

**Evidence:**
- `documentation-client.e2e.ts` stays, because it proves the continuation cookie, refresh rotation, and code-replay revocation.
- A new desktop-only `api-docs.e2e.ts` covers the page journey:
  1. Sign in on the target and open `/api/docs`.
  2. Authorize `catalog:read`, capturing the popup with `waitForEvent('popup')`, and wait for it to close.
  3. Assert the S256 challenge, the exact redirect, and no secret.
  4. Run "Try it out" on catalog search and get `200`.
  5. Assert that storage, URLs, and history hold no token.
  6. Open the callback with no opener and assert the static message and no page error.
- A docs-specific axe helper records findings without failing. Serious or critical findings inside third-party Swagger UI markup that configuration cannot fix are recorded as accepted limitations. The documentation page is not a Vue application route.

### 9. Browser application

- **Routes:**
  - `/catalog/mtg/cards`, `/catalog/mtg/cards/:id`, and `/catalog/mtg/prints/:id`, all session-guarded like Phoenix, in the lazy `catalog` route group.
  - `/catalog` redirects to the list. `/catalog/cards/:id` is removed (it was never canonical).
  - `/` becomes the home page in `src/features/home`, replacing `src/features/bootstrap`. It carries the Phoenix heading "Build from the cards you own.", with links to the catalog (signed in) or access (anonymous) and to API docs. Collection and decks links arrive with their children.
- **URL state:**
  - Vue Router owns `q`, `page`, `sets[]`, `rarities[]`, `colors[]`, and `types[]`, with Phoenix's case normalization.
  - Detail and print routes carry the same keys, print-family links pass them along, and a "Back to search" control rebuilds the exact list URL.
  - The URL-parameter allowlist in the e2e fixtures grows to these keys.
  - Search input uses a 650 ms debounce that replaces the history entry, while submit pushes a new entry (Phoenix parity). The search field has `maxlength="200"`, and a `q` value from a URL longer than 200 code points after trimming (`[...q.trim()].length`, not `.length`) renders a validation message. A Vitest case covers astral characters.
- **Pagination:**
  - Previous and next controls keep the page in the URL. Phoenix uses infinite scroll; numbered paging keeps the URL shareable and the controls keyboard-reachable. This is a recorded browser difference.
  - A page change moves focus to the results heading, because query-only navigations do not move focus.
  - Previous results stay visible, dimmed, while the next page loads.
- **Filters:** a `<dialog>` opened with `showModal`, labelled, closed by Escape, and returning focus to the Filters button. It contains:
  - a set list showing 18 options, or 24 while searching, with a search field;
  - rarity options, and type options with their own search;
  - W/U/B/R/G/C toggles with `aria-pressed`.

  Toggles update the URL immediately with a history replace. The results query is debounced by 300 ms, so a burst of toggles fetches once. Removable chips and "Clear filters" sit outside the dialog.
- **Results:** the image or a "No image" state, a preview badge, a face-count badge from `face_count` (Phoenix hard-codes "2 faces"), color identity, and "N total · M std".
- **Detail:**
  - the featured panel with an image dialog that returns focus to its image button;
  - a face selector;
  - mana symbols, the printed-as line, type line, symbolized Oracle text, keywords, colors, and prices labelled USD, USD foil, USD etched, EUR, and EUR foil;
  - the release badge in Phoenix's four variants;
  - the thirteen-row legality panel or the release-pending panel;
  - print families with nested variations and collector numbers shown when a set repeats;
  - special prints in a collapsed "Art and memorabilia" disclosure.

  Purchase links, treatment labels, the Scryfall link, printed text, and flavor text stay API-only, as in Phoenix.
- **States:**
  - `absent`, `incompatible`, and `not_ready` each have their own copy. `incompatible` with `legacy_catalog_verification_required` names the inspection rerun, and the e2e stack has no incompatible server, so that state is proved in Vitest.
  - A `400` for a malformed identifier renders as not found.
- **Header:** sticky, with Home, Catalog and Settings (signed in), API Docs (always, a full-page link), the theme control, and account actions.
- **Theme:**
  - Local Storage key `grimoire:theme` holds `light` or `dark`; system mode removes it, and invalid values mean system.
  - A render-blocking classic head script sets `data-theme` and `data-theme-preference` on `<html>` before the app bundle runs.
    - A small Vite plugin emits it with `emitFile({ type: 'asset', name: 'theme-boot.js', ... })`, so `assetFileNames` fingerprints it (not `fileName`, which would leave it unhashed), and injects it into `<head>` before the module entry through `transformIndexHtml`, in both build and serve modes. Its fingerprinted file name must match the immutable-asset pattern in `TargetSpaHosting.cs`.
    - A build test proves the Vite manifest lists the file. `release.mjs` staging and `check-bundle-budgets.mjs` then count it as part of the initial budget. If Vite does not list it, both scripts instead read the shell's head script tag.
    - A release test proves the shell references it in `<head>` before the module entry and that the server sends it with immutable caching.
  - CSS defaults to `@media (prefers-color-scheme)` tokens, so system mode never flashes, and `data-theme` overrides them. Every literal color becomes a token, and the root declares `color-scheme`. Light and dark `theme-color` metas are added.
  - The theme follows `prefers-color-scheme` changes in system mode and syncs across tabs through `storage` events.
  - A unit test checks token-pair contrast for text, borders, and the focus ring, because axe skips non-text contrast.
  - Phoenix's `phx:theme` is not migrated, because the origins differ and the setting is cosmetic.
- **Theme evidence:** a `MutationObserver` init script records `data-theme` when `#app` gets its first child, proving the theme is applied before render. e2e also proves:
  - the theme survives sign-out and sign-in;
  - no account or session request carries it;
  - a fresh browser context does not inherit it;
  - system mode follows `emulateMedia` changes.

  Together these prove both `identity-and-access` theme scenarios.
- **Accessibility matrix:**
  - One read-only `accessibility-matrix.e2e.ts` loops `emulateMedia({ colorScheme })` over light and dark, plus a stored override that contradicts the OS setting. It covers every Vue route and state, listed with its server and how it is reached in a table at the top of the matrix spec, and runs axe at both viewport projects.
  - Existing account journeys stay single-scheme to avoid doubling magic-link and rate-limited flows.
  - The matrix reaches settings with a fresh sign-in, so the ten-minute recency window never turns it into the reauthentication state. The reauthentication state is covered as its own row.
  - Focus checks cover the filters dialog, the image dialog, and paging.
- **Budgets:** initial ≤ 250 KiB, catalog ≤ 150 KiB, and accounts ≤ 60 KiB gzip; the last build measured 52.7, 9.0, and 16.3 KB. No new frontend dependency is added.
- **Storage allowlist:** the release fixtures allow only `grimoire:theme` with `light` or `dark`. The four tests that assert completely empty storage move to the shared allowlist assertion.

### 10. Fixtures and evidence

- **Fixture database:**
  - One checked-in `tests/Fixtures/catalog/legacy-catalog.v2.sql` holds plain DDL and data only, with no psql meta-commands, roles, or grants. `PostgreSqlFixture` (through Npgsql) and the release e2e harness (through psql) both load it, and each harness applies its own roles and grants.
  - Drift variants become post-load `ALTER` statements: type drift, index drift, unique-index drift, wrong-principal foreign key, unusable index, partial, not ready, and the new missing-privilege variant.
  - It replaces `src/frontend/e2e/fixtures/legacy-catalog.sql`, and a test proves its fingerprint equals the v2 manifest.
  - The corpus covers:
    - multi-face cards and variation families;
    - art-series, memorabilia, and blank-token special prints;
    - missing set metadata, and missing images or preferred sizes;
    - standard-family and non-family prints, and preview and released prints, against a fixed clock;
    - `C` and multicolor identities, type fragments outside the offered options, and mixed-case filter values;
    - exact, substring, token-prefix, typo, weak-token, rules-text-only, wildcard-character, final-sigma, and accented-name queries;
    - same-print set and rarity filtering, ties on every ordering key, a `Guid`-versus-string order trap, and long collector numbers;
    - known and unknown symbols;
    - readiness rows: none, a partial selection, newer started, failed, or skipped imports, completed with no concept rows, and a null `finished_at`.
- **Differential comparison:**
  - **Setup:** a labelled disposable `postgres:16.14-alpine` on a free port is Ecto-migrated and seeded offline with Phoenix's committed seed (`mix catalog.bootstrap mtg`, with `DATABASE_URL` pointing at it). The toolchain is `mise exec elixir@1.19.5-otp-28 erlang@28.4.2`; CI pins OTP 28.4.1, a one-patch difference already recorded in bootstrap and identity. Seeding starts the Phoenix application, including Oban, against the disposable database only, so the seeding step writes job rows there; only the reference run is read-only. Phoenix is not started under Compose, and no file under `src/` changes.
  - **Reference side:** a checked-in read-only script, `scripts/target/catalog-parity/reference.exs`, run with `mix run --no-start`. It starts only the Repo, calls the Phoenix catalog context and JSON view functions for a fixed corpus, and writes normalized JSON.
  - **Target side:** the release image reads the same database through `inspect-legacy` and `/api/v1` with a target-issued token.
  - **Corpus:** browse pages 1, 2, and a deep page; about 30 searches covering typos, substrings, prefixes, face names, weak overlaps, wildcards, and accents; filter combinations; and detail, prints, and print calls for 25 identifiers, in both locales.
  - **Pass condition:** objects are compared after key-order normalization, numbers by value, and strings exactly. Every difference must be a sanctioned difference from Decision 4.
- **Representative canonical comparison:** with explicit Repository Owner approval at execution time, the target runs `inspect-legacy` and a read-only catalog pass against the preserved database, behind before-and-after snapshots of schema, rows, roles, grants, and the migration ledger.
  - The pass covers browse, ten searches, and ten detail, prints, and print reads.
  - It records the v2 match, unchanged snapshots, totals equal to direct read-only SQL counts, and the image hosts seen.
- **Performance:**
  - **Setup:** the seeded disposable database, with the release image and database each limited to 2 CPUs and 2 GiB, a warm cache, and the Gate-0 client shape (10 warm-ups, then 3 × 50 requests at concurrency 1 and 5).
  - **Baseline:** the Phoenix statements for the same workloads are captured from the reference script and timed first with `EXPLAIN (ANALYZE, BUFFERS)` on the same database.
  - **Budgets:** browse and search p95 at concurrency 1 must stay at or below 1.25 × the Phoenix statements' summed median execution time plus 100 ms. Detail, prints, and print p95 must stay at or below 300 ms. Zero errors are allowed at either concurrency, and the concurrency-5 percentiles are recorded.
  - **A miss:** stops for the owner's decision and an index handoff to 5.2, because the read-only legacy schema cannot be indexed here. Phoenix's Gate-0 numbers (p95 of about 4.9 s at concurrency 5 in dev mode) are context only.

### 11. Validation and acceptance gates

| Gate | Pass condition |
| --- | --- |
| Spec | strict validation of every active change and main spec; `pnpm run check:openspec`; the deltas inspected with `--deltas-only`; and an archive rehearsal in a throwaway worktree. This is the first use of RENAMED and REMOVED in this repository. |
| Scenario map | Every owned or shared scenario of the five capabilities, plus the two `identity-and-access` theme scenarios, names a passing test. Ingestion-produced scenarios are marked as proved on the read side only. |
| Fixture | Every catalog-management read scenario passes on the fixture database against a fixed clock. |
| Contract | Field-by-field wire tests for every public-api catalog field, including null presence and absent keys; `sets[]` order and plain repeated keys; page normalization including `2147483647`; `mode`; and the `400`, `401`, `403`, `404`, and `503` envelopes and their order. Also: literal routes beat both fallbacks; the browser transport refuses bearer tokens and `/api/v1` refuses cookies; identical representations on both transports; the `/api/health` body; both documents and the generated client without drift; document schemas matching serialized responses; and no bootstrap route, tag, or operation. |
| Query | Read-only statement capture on the legacy connection, the `IsRead` check of every query shape, cancellation, the v2 fingerprint, outdated-version and missing-privilege refusals by object class, a read-time `42501` becoming the unavailable outcome, and schema-qualified extension calls. |
| Diagnostics | Log shape and redaction tests for the catalog completion event. |
| Browser | The accessibility matrix; catalog journeys covering every catalog state, filters, pagination focus, Oracle detail, print families, print detail, filtered print context, back to search, and direct refresh; home, header, and the theme evidence; and the existing account journeys. axe reports no serious or critical finding on any Vue route. Storage holds only the theme entry, and the cookie set is unchanged. The documentation page gets its journey and recorded axe findings. |
| Budgets | 250, 150, and 60 KiB gzip. |
| Differential, canonical, and performance | as in Decision 10 |
| Full | `pnpm target:validate` with `stack.mjs verify` updated (new catalog routes, `/api/health`, `/api/openapi`, `/api/docs`, and catalog `absent` on a clean stack); external-mode e2e. `mix precommit` is not required, because no Phoenix file may change. |
| Review | Independent plan review (contract, .NET and data, Vue and browser lanes), and implementation and evidence review per slice, until no material feedback remains. |

### 12. Slices, ownership, and concurrency

- **Slice 1, plan approval:** strict validation, the three plan-review lanes, the umbrella edits in Decision 1, and one commit.
- **Slice 2, foundations:** it ends green, with the bootstrap endpoints still in place, before any Slice 3 lane starts. It runs as three concurrent worktree lanes with disjoint files, sharing two contract files whose bytes the orchestrator freezes in the lane briefs: `CatalogReadiness.cs` and `IDisplayLocaleResolver.cs`.
  - **Lane D, data:** the manifest, probes, mapping, grant sites, fixture, Ecto-equality check, readiness, and cache.
  - **Lane R, rules:** the display-locale rule, the symbology copy, and the architecture tests.
  - **Lane S, surface:** the records, binder, stub service, endpoint groups, HTTP pieces, and both documents.

  The orchestrator merges the lanes, owns the `CatalogModule.cs` registrations and the csproj merge, and regenerates the artifacts. Slice 2 covers:
  - the v2 manifest with its privilege and extension classes, the version read from the resource, and the Ecto-equality check;
  - the fixture SQL and both harness consumers;
  - `ICatalogReadiness`, the null ordering, the display-locale rule and contract, the symbology copy, and `TimeProvider`;
  - the frozen representation records, the read-service interface, a stub read service, the parameter binder, and both endpoint groups returning real readiness and validation outcomes;
  - `PublicApiFailures`, `/api/health`, the `/api/{**path}` fallback, both OpenAPI documents with the drift target, the embedded public document, and the regenerated `schema.ts`.

  From this commit on, the orchestrator alone regenerates the documents and `schema.ts`. A lane that needs a representation change asks the orchestrator.
- **Slice 3, three concurrent lanes** in worktrees reset to the Slice 2 commit, with disjoint ownership:

  | Lane | Owns | Lane-local done criteria |
  | --- | --- | --- |
  | A, query and presentation | `Features/Catalog/Internal/{Persistence,Rules,Reading}/**` except the frozen records, and their unit and PostgreSQL tests | unit and fixture-database tests pass; registers nothing in `CatalogModule.cs` and deletes no bootstrap type |
  | B, transports and docs | `Features/Catalog/Internal/Http/**`; the docs-page host files and callback page; the `Program.cs`, `TargetBoundaryFallbacks.cs`, and `TargetSpaHosting.cs` changes and their tests; backend and script probe repointing; diagnostics; the public-document tests; `scripts/target/stack.mjs` verify; the Swashbuckle pin | contract tests pass against the Slice 2 stub read service; header and route tests pass |
  | C, Vue | `src/frontend/**`: routes, views, home, header, theme and its Vite plugin, palette, storage allowlist, budgets, the `^/api/` proxy, frontend probe repointing, `check-boundaries.mjs`, `check-bundle-budgets.mjs`, and the e2e suites including the matrix and `api-docs.e2e.ts` | Vitest with MSW, typecheck, lint, boundaries, and budgets pass; release e2e runs only after integration |

  The orchestrator owns `CatalogModule.cs`, the bootstrap deletions, the shared integration-test helpers, and generated artifacts. It integrates the lanes, compares copied files byte for byte, runs the database-backed contract tests and the release e2e, and sends failures back to the owning lane. It commits the slice with evidence and ticks after review.
- **Slice 4, evidence and documentation:**
  - the differential, canonical (owner approval at execution time), and performance runs;
  - `README.md`, `docs/architecture.md`, `docs/development/target-development.md`, and the operations guide;
  - full validation, broad review, and a commit.
- **Slice 5, archive:** verification against every scenario, the umbrella 5.1 tick, archive with normal sync, and a commit.

Only the orchestrator runs `pnpm target:*` or Compose. Release e2e and Testcontainers use random ports and may run concurrently. Never touch the `grimoire` Compose project, `grimoire-db-1`, or `grimoire_postgres-data` except for the approved read-only canonical pass.

## Risks / Trade-offs

- **Search speed on the read-only legacy schema.** Phoenix's predicates cannot use the existing trigram index, and no index can be added here. The relative budget in Decision 10 separates a target regression from schema limits. A miss is either accepted by the owner or turned into index work owned by 5.2.
- **Parity of a complex ranking.** The named parity hazards, the fixture traps, and the differential corpus catch drift. The six fixes and the target-only differences are explicit and listed, not silent.
- **First REMOVED and RENAMED deltas.** The archive rehearsal in a throwaway worktree proves the sync before the real archive.
- **The v2 manifest makes existing verifications incompatible.** This is intended. The operations guide, the `503` detail, and the Vue `incompatible` copy name the `inspect-legacy` rerun.
- **Third-party documentation UI accessibility.** It is outside the Vue-route axe gate and recorded instead.
- **Day-boundary flakiness.** Release status and ordering use an injected clock in tests, and the differential runs both sides on the same UTC day.
- **Theme and palette churn.** Tokenizing every color touches most styles. The contrast unit test and the both-scheme matrix contain the regression risk.

## Migration Plan

There is no data migration. Developers rebuild, grant their legacy reader `SELECT` on `catalog_sets` with the operations guide's statement, and run `inspect-legacy` again against any legacy catalog. Rollback reverts the commits. The preserved database is never written.

## Open Decisions

None. The Repository Owner approved the canonical read-only pass and accepted the one performance miss on 2026-11-18; [Implementation Evidence](#implementation-evidence) records both.

## Plan Review Evidence

### Round 1 (2026-11-17)

Three independent lanes reviewed the first draft: contract, .NET and data, and Vue and browser. There was no P0. Material findings and their dispositions:

| Lane | Material findings | Incorporated change |
| --- | --- | --- |
| Contract | Treatment finish rule wrong; new Accounts contract outside the closed list; extension check contradicting the fingerprint clause; target wire rules only in the design; `prices_display` absent-key ambiguity; symbol-token shape; standard family not read-testable; print `image_uri` exception; `/api/health` document placement; malformed-id definition; theme scenarios without proof; image-provider gap disposition; "application route" undefined | Presentation requirement rewritten; display locale moved to Catalog with no Accounts change; `Explicit Legacy and Platform Persistence Ownership` modified; `MTG Catalog Search Contract` and `JSON Envelopes and Error Outcomes` modified with target-scoped rules; health routes named; Decisions 1 and 5 |
| .NET and data | Nonexistent Compose reader grants; inspection passing without read privileges; two documents unworkable with the current drift target and runtime serving; Slice 3 lanes not disjoint; page offset overflow; CTE and `search_path` hazards; unpinned parity hazards; locale resolver conflict; fixture variants; snake_case and wire-type mechanics; documentation callback path; differential numeric normalization; budget realism | Decisions 2, 3, 4, 5, 7, 8, and 10 and the Slice 3 ownership table |
| Vue and browser | Theme scenarios without proof; lost back-to-search state; CSP against the e2e image hosts; documentation-page mechanics; dropped identity evidence in the documentation-client test; vague accessibility matrix; theme-boot mechanism; missing catalog states and validation; page cap; incomplete probe inventory; lane done criteria | Decisions 5, 6, 8, and 9 and the Slice 3 ownership table; `vue-frontend-application` back-to-search, states, and route definition |

### Round 2 (2026-11-17)

| Lane | Material findings | Incorporated change |
| --- | --- | --- |
| Vue and browser | Every round-1 finding resolved. Two new P2s: the stock `oauth2-redirect.js` throws without a Swagger opener; the theme head script's manifest, staging, and budget accounting were unpinned | Decision 8 guard script and the step-6 no-error assertion; Decision 9 `emitFile`/`transformIndexHtml` mechanism, the manifest and release tests, and `release.mjs` added to Lane C. The P3s on dev-mode injection, matrix settings recency, and debounced filter refetches were also adopted. Round 3 rereview: both P2s resolved, no material findings; three P3s adopted (the guard script's own route, `emitFile` with `name` so the file is fingerprinted, and the code-point count for a URL `q`). |
| Contract | None. All 13 round-1 findings resolved; three P3s | Adopted: the special-print flag and empty purchase links scoped to the target so frozen Phoenix still conforms; "non-empty" for scalar Oracle text; the `q` bound measured in Unicode code points with 200 and 201 tests |
| .NET and data | None. All 13 round-1 findings resolved; four P3s | Adopted: the embedded public document's rebuild step and served-bytes test; the state cache on the injected `TimeProvider`, caching refusals too; extensions probed before privileges with exact `regprocedure` signatures; the seeding step's Oban writes noted |

Round-1 P3 nits were incorporated where they sharpened the plan, including the release-date sources, the scalar Oracle text, face fallbacks, the five-second state cache, single-event diagnostics, the docs e2e mechanics, and the `^/api/` proxy key.

## Implementation Evidence

Task evidence lives in `tasks.md` under each slice. This section records Slice 4's integrated results and the accepted limitations.

**Slice 4 (2026-11-18).** Two lanes ran:
- **Parity and performance lane:** in the main checkout, writing only `scripts/target/catalog-parity/**` and the `test:target-scripts` line. It was the only lane that used the target stack.
- **Documentation lane:** in a worktree reset to `35bc0ee`. Its four files were copied and compared byte for byte.

The orchestrator ran the canonical pass, the full gate, and the broad review.
- **Differential:** 304 comparisons in both locales, with 0 unsanctioned differences.
- **Performance:** every budget was met except one browse repetition, which was accepted.
- **Canonical pass:** read-only, with identical before-and-after snapshots, a `v2` match, and only the Scryfall image hosts.
- **Gate:** `pnpm target:validate` and the external-mode e2e passed.

**Accepted limitations:**

- **Browse budget miss:**
  - Browse page 1's first concurrency-1 repetition after the `target-web` restart had a p95 of 3,123 ms against a 3,041 ms budget; its later repetitions were 2,686 and 2,437 ms.
  - The Repository Owner accepted the miss on 2026-11-18.
  - The owner chose acceptance over the index handoff Decision 10 offers, so none was added. The cost is Phoenix's sequential scans of `catalog_oracle_cards`, which the read-only legacy schema cannot index. Any index work stays with umbrella Task 5.2's schema ownership.
- **Superuser login for the canonical pass:**
  - Creating a reader role would itself have written to the preserved database, so the pass connected as that database's existing superuser login, through the target's forced read-only legacy sessions.
  - The guarantee was the identical before-and-after snapshots, not role privileges.
  - The superuser password was in the `target-web` container environment for the duration of the pass, on the local machine only.
- **Search totals partly recounted:**
  - In the canonical pass only the browse total was recounted with direct SQL (34,955).
  - The ten search totals were recorded, not recounted. Their predicate and ranking parity with Phoenix rests on the Task 4.1 differential and the Task 3.1 fixture tests.
- **Sanctioned differences the seed cannot show:**
  - The committed seed has no blank-token special print (fix 3), and no stored JSON `null` for purchase links: Phoenix already returns `{}` for a print without purchase URIs.
  - The corpus also has no unpaired surrogate, which cannot be URL-encoded as UTF-8, and no raw 16-byte identifier.
  - The Task 3.1 fixture and contract tests prove these.
  - For fixes 5 and 6 Phoenix has no response body, so the differential checks only that the target answers `200`; for fix 6, that unusable search or color text matches nothing.
- **Tie-break sanction scope:** fix 2 is sanctioned when the names at each position are equal. It does not require the same identifier set, because a tie that straddles a page edge legitimately changes which identifiers land on the page.
- **Concurrency-5 latency:** browse and search p95 at concurrency 5 were 2.7–9.7 s. Decision 10 sets no concurrency-5 budget, so these numbers are only recorded.

### Task 5.1 Verification Evidence

**Scenario verification (2026-11-18).** Four independent read-only reviewers checked every scenario against the target tests and code:

| Scope | Scenarios | Proved | Partial | Gap | Other |
| --- | --- | --- | --- | --- | --- |
| `catalog-management` ADDED, read-owned main-spec scenarios, and the two `identity-and-access` theme scenarios | 49 | 32 | 5 | 0 | 12 ingestion-owned, not read scope |
| `public-api` MODIFIED and ADDED, plus the unchanged catalog scenarios | 32 | 25 | 2 | 0 | 1 handoff to 5.3; 4 not catalog-read scope |
| `modern-dotnet-platform` and `delivery-and-operability` | 29 | 24 | 5 | 0 | — |
| `vue-frontend-application` | 18 | 14 | 3 | 1 | — |

Every partial and gap was closed by a new test, except two:
- **"Log a catalog read":** closed by a spec correction. A session or scope refusal happens before readiness, so its event has no catalog state. The `delivery-and-operability` delta and Decision 6 now say "once readiness has been consulted".
- **"Enumerate the public REST operations":** proved for `/api/health` and the four catalog operations. The six `/api/v1/cards` operations and the administrator import operation belong to the umbrella's `migrate-collection` (5.3) and `migrate-catalog-ingestion-operations` (5.2) rows. That ownership already exists, so it is not a new handoff.

None of the MODIFIED blocks dropped or garbled baseline text. The REMOVED and RENAMED names match the main specs exactly. The per-scenario results came from the four reviewers' reports, which were not kept.

**Proved-or-handed-off list.** Every read-owned scenario is proved, with these exceptions:
- **Handed off:** the collection half of "Prefer the saved actor locale", to `migrate-collection` (5.3), through the Decision 1 display-locale handoff.
- **Proved on the read side only:** the ingestion-produced scenarios (seed, import, standard-family derivation, featured-print choice), from fixture rows.
- **Not read scope:** the twelve ingestion-only `catalog-management` scenarios (seven `Full Default-Cards Dataset Selection` and five `Reproducible Local Catalog Seed`). They stay with umbrella task 5.2's base scope.
- **Theme scenarios:** "Expect theme preference to roam with the account" and "Apply the browser-local theme choice" are proved by `theme.e2e.ts`.

**New proofs.** Two worktree lanes worked on disjoint files; the orchestrator copied them and compared each byte for byte.
- **Backend tests:**
  - `catalog-management`: treatment labels, a stored image link with no sizes, standard-family fields, provider provenance, and flavor-text-only search, all on the fixture database;
  - `public-api`: a bearer user's saved locale wins over `Accept-Language`, and raw prices and dates are the same in both locales;
  - `modern-dotnet-platform`:
    - inspection refuses a revoked function `EXECUTE` without reading a catalog table;
    - both transports serve byte-equal representations from the real read service;
    - reads leave the legacy snapshot unchanged, in sessions read-only by the connection's own startup options;
  - `delivery-and-operability`: `stop` never removes volumes, and stopping a legacy-connected host leaves the legacy catalog unchanged;
  - small hardening: the `WWW-Authenticate` value, plain repeated set keys on real data, and the SPA fallback test's current catalog routes.
- **Frontend tests:**
  - return to the same search text, filters, and page through a refresh and a print-family link;
  - variations and special prints opened from the Oracle detail;
  - an automatic end-of-test storage and URL guard on every release browser test, with narrow exceptions for the stub client's authorization `code` and the PKCE `code_challenge`;
  - `check-dev-proxy.mjs`, which proves `/api/docs` reaches ASP.NET Core through the Vite proxy.

  The proxy target can be overridden with `GRIMOIRE_DEV_PROXY_TARGET`, for the check only. The scenario's clause that authorizing needs the target origin is proved by the issuer-relative redirect in `ApiDocumentationTests` and `documentation-client.e2e.ts`.

No product defect was found. **Review:** an independent review of the new tests found no P1 or P2. Its P3s were fixed:
- the callback guard now drops only `code`;
- the read-only source is asserted;
- the proxy check has timeouts;
- an empty proxy variable falls back to the default.

These P3s were accepted: one treatment fixture with a single promotion type, the rule tests cover the first-promotion rule, and extra browser contexts closed before the guard runs.

**Gate.** `pnpm target:validate` passed on the integrated tree:
- `dotnet test`: 1,724 passed, 0 failed;
- `frontend:check`: 709 Vitest tests and the proxy check;
- release e2e: 417 passed, 1 skipped;
- `test:target-scripts`: 96 passed;
- the clean-volume stack: verify passed 21 of 21 checks and the restart gates 31 of 31.

After the P3 fixes, `frontend:check`, the release e2e, and `CatalogReadPostgreSqlTests` were run again: 709 Vitest and the proxy check, 417 release e2e passed with 1 skipped, and 78 of 78 in the class.

**Archive.** A rehearsal in a throwaway copy with the pinned CLI (1.4.1) synced all five specs: 3 added, 14 modified, 1 removed, and 2 renamed. The result passed `openspec validate --all --strict`. The renamed `vue-frontend-application` requirements land after `Accessible Responsive Baseline`, because the CLI appends renamed blocks; their content is unchanged.

