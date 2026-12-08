## Context

The web process serves plain HTTP on `127.0.0.1:8080` and compresses nothing. `Program.cs` builds the pipeline as `UseRequestDiagnostics`, `UseResponseSecurity`, `UseExceptionHandler`, `UseSpaStaticFiles`, `UseIdentityGate`, `UseRateLimiter`, authentication and authorization, then the endpoint maps. On 12/8/2026 the owner asked for compression on the few responses that are expensive over the wire, and nothing else.

### What Is Large

Static sizes come from the release build in `src/frontend/dist` (built 12/7/2026). Data sizes are estimates from the code and the frontend's wire fixtures, compressed with Node's zlib at the fastest settings; the .NET encoders gave the same Brotli bytes for the main bundle.

| Response | Raw | Brotli `Fastest` | gzip `Fastest` | How Often |
| --- | --- | --- | --- | --- |
| Main bundle `index-*.js` | 209,014 B | 80,250 B | about 80 KB | Every cold load |
| All 52 JavaScript files | 581,919 B | 233,405 B | 224,430 B | Lazy, per view |
| All 33 CSS files | 105,440 B | 32,806 B | 30,703 B | Lazy, per view |
| Collection list, 1,000 copies (865 groups, about 430 B each; no paging) | about 371 KB | about 80 KB | about 86 KB | Every Home and `/cards` visit |
| Deck workspace, 100-card Commander deck (about 540 B per entry plus about 320 B of report per entry) | about 90 KB | about 20 KB (estimated 4:1) | about 20 KB | Every deck open and every deck edit, which returns the workspace |
| Catalog search page (20 summaries of about 4 KB with their display print) | about 80 KB | about 18 KB (estimated 4:1) | about 20 KB | Every search and page turn |
| Playtest session view (four seats' public state, legal actions, and the whole action log as `p1` sees it) | tens of KB, growing with every log entry (not measured) | | | Every read, action, and advance |
| `/api/openapi` | 137,358 B | 9,581 B | 11,798 B | Only when the API docs page opens |
| Analytics dashboard (30 snapshots, ten movers, five positions) | about 12 KB | | | Once per `/analytics` visit |
| Deck list for 20 decks, glossary, console, health, account and protocol routes | a few KB or less | | | |

The two PNGs (225 KB together) are already compressed and gain nothing. The shell is 1,037 bytes.

## Goals / Non-Goals

**Goals:** compress the static bundles and the four largest data reads; leave every other response, every auth route included, exactly as it is today.

**Non-Goals:**

- HTTPS-only serving, which is its own later change.
- Compressing anything off the list: the shell, small reads, the API docs and `/api/openapi`, the bearer `/api/v1` forms, health, and every account, sign-in, and provider route.
- Precompressed static files at build time, a later option that would reach Brotli's 62 KB for the main bundle with no per-request work.
- A totals-only endpoint for Home.

## Decisions

### Decision 1: The framework middleware, Brotli then gzip, at `Fastest`

`Http/ResponseCompressionPolicy.cs` registers `AddResponseCompression` with `EnableForHttps = true` and the Brotli then gzip providers at `CompressionLevel.Fastest`. The middleware picks the highest quality value in `Accept-Encoding` and breaks ties by provider order, so `br, gzip` gets Brotli, `gzip` gets gzip, and no `Accept-Encoding` gets the plain body. Framework defaults stay for everything else, the compressible types included: since .NET 8 the default list already holds `text/javascript`, which the static file provider sends for `.js`, beside `text/css` and `application/json`. The `Vary`, `ETag`, range, and HEAD defaults stay too.

### Decision 2: A short allowlist, gated by path

`UseListedResponseCompression` runs `app.UseWhen(ResponseCompressionPolicy.IsListed, branch => branch.UseResponseCompression())` right after `UseExceptionHandler` and before `UseSpaStaticFiles`, so the bundles are covered and the exception handler's own problems stay plain. `IsListed` is true when the decoded request path starts, by whole segment and ignoring case (`PathString.StartsWithSegments` with `OrdinalIgnoreCase`, as `ResponseSecurity` matches), with one of these prefixes:

| Prefix | Why |
| --- | --- |
| `/app-assets/assets` | Vite's hashed JavaScript and CSS, 687 KB raw in all; the PNGs beside them are skipped by content type |
| `/app-api/collection/cards` | The collection list, the largest data read, on every Home visit |
| `/app-api/decks` | The deck workspace, returned on every open and edit |
| `/app-api/catalog/mtg/cards` | Catalog search pages and card detail |
| `/app-api/playtests/sessions` | The session view with its whole action log, returned on every action |

Every other path is never wrapped, so no account, sign-in, provider, or mailbox response can be compressed, and a route added later stays plain until someone lists it. None of the listed prefixes carries a credential. The smaller routes that share a listed prefix (a collection item, the deck list, a delete) are compressed too, which is harmless.

### Decision 3: Tests

Two new files, test-first:

- `tests/Grimoire.Server.IntegrationTests/Http/ResponseCompressionTests.cs`: for a hashed bundle (on an unreachable-database host with a temporary web root, as `SpaHostingTests` does) and for each listed data route, on the existing transport hosts with their fixture data (`CollectionTransportTestHost`, `DeckTransportTestHost`, `CatalogTransportTestHost`, `PlaytestHttpTestHost`), each case first asserts a `200` with `application/json` (or `text/javascript` for the bundle), so a faked host's `503` `problem+json` cannot pass, then that the response is `br` for `Accept-Encoding: br, gzip`, `gzip` for `gzip`, and plain with no `Accept-Encoding`, and that a compressed body decodes to the plain bytes.
- `tests/Grimoire.Server.IntegrationTests/Http/ResponseCompressionPostgreSqlTests.cs`: one spot check through `ProviderTestHost`: `GET /app-api/account/antiforgery` and the `/oauth/token` exchange stay plain when the client asks for `br, gzip`.

### Decision 4: The spec home is `modern-dotnet-platform`

It is a rule about the ASP.NET Core host's pipeline. `README.md` does not change: no route, contract, or auth behavior changes, only content negotiation.

### Owner Decisions (12/8/2026)

1. Dynamic compression with the framework middleware: Brotli first, then gzip, at `CompressionLevel.Fastest`, with `EnableForHttps = true`.
2. Never compress a secret-bearing response; enforced by compressing only an explicit list.
3. Compress only the responses that are expensive over the wire; keep the change small.
4. HTTPS-only serving is a later change.
5. Brotli at `Fastest`; the playtest session view stays on the list (plan approval).

### Plan Approval (12/8/2026)

The Repository Owner approved the simplified plan with the recommended answers: Brotli stays at `Fastest`, and the playtest session view stays on the list.

## Risks / Trade-offs

- [A listed route later starts returning a credential, or echoing requester text beside private data (BREACH)] → Review any change under a listed prefix. The collection list is the one case in flight: `collection-lookup-quick-add` is asked to drop its `meta.search.query` echo, which its session says is cheap. Whichever change lands second confirms in its review that the echo is gone; no code enforces it.
- [Framework defaults keep one strong `ETag` and `Accept-Ranges` on compressed static files] → Browsers do not range-fetch scripts or styles; revisit only if a real client trips on it.
- [CPU per response] → `Fastest`, one local user, five prefixes.

## Evidence

| Run | Result |
| --- | --- |
| The five compression cases before the code (12/8/2026) | 5 of 6 failed, each only on the missing `Content-Encoding` after a `200` with the expected media type; the plain-secret-route case passed |
| The same tests after the code, with `SpaHostingTests` and `ProblemDetailsPipelineTests` (12/8/2026) | 57 of 57 passed; `HealthEndpointTests` and `RequestDiagnosticsTests` 24 of 24 |
| `pnpm validate` at `66f40d5a`, load about 3 to 5 (12/8/2026) | Passed in 10m00s, every lane: backend 7,223 run, 7,211 passed, 12 skipped, 0 failed; browser 965 passed, 13 skipped, 0 failed. `pnpm check:naming` no hits; `pnpm check:write-set` inside the declared set |
| `pnpm validate` at `4b8608e7` (after the review fixes and a merge of `main`), load 17.9 at the start (12/8/2026) | Passed in 9m44s, every lane: backend 7,222 passed, 12 skipped, 0 failed; browser 965 passed, 13 skipped, 0 failed |
| `grimoire-validate` stack, main bundle `index-C3P18y3j.js` (12/8/2026) | 209,014 bytes plain; 98,476 gzip; 88,214 Brotli. The streamed sizes are larger than the one-shot figures in What Is Large, because the middleware compresses as the file streams |
| `grimoire-validate` stack, main stylesheet `index-D8TG87VQ.css` (12/8/2026) | 17,326 bytes plain; 6,216 gzip; 5,510 Brotli |
| `grimoire-validate` stack, `Accept-Encoding: br, gzip` on `/app-api/account/antiforgery`, `/oauth/token` (GET and POST), the shell, and a signed-out collection read (12/8/2026) | No `Content-Encoding` on any of them |
| Signed-in data reads (12/8/2026) | Not measured on the stack, which has no catalog or user data; the integration tests prove each listed read is Brotli and decodes to the plain body |
| Path-rule theory after review (12/8/2026) | `ResponseCompressionTests` 16 of 16 passed, including an uppercase path and the `decksx`, `owned-counts`, and `prints` look-alikes |

## Review Record

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
| Plan 1 (12/8/2026) | Independent general-purpose subagent | 1: the route-table guard could pass vacuously, because catch-all fallbacks such as `/app-api/{**path}` matched by prefix would excuse any new `/app-api` or `/api/v1` route. Minor (7): the guard host must run in Development to map `/dev/mailbox`; the PostgreSQL tests did not say how to send `Accept-Encoding`, and an `/auth` sign-in start has no body and needs an upstream provider; no `304`, HEAD, or `If-Range` coverage, and a shared strong `ETag` with `Accept-Ranges` could splice plain bytes onto a compressed partial; no scenario-to-test map, scenario 3 tested only at unit level, and SVG and problem JSON never asserted; the raw-target half of the path rule adds no protection; "secret" read as "credential" without asking the owner; a `Program.cs` split file must be in the write set before the claim | Fallbacks match by exact pattern only; prefix exclusions may not be ancestors of allowlisted prefixes; the classifier is its own file with synthetic-pattern tests; the guard host runs in Development; `DefaultRequestHeaders.AcceptEncoding` named and the `/auth` case is the boundary `404`; compressed responses get a weak `ETag` and no `Accept-Ranges`, with `304`, HEAD, and `If-Range` tests; scenario-to-test table, an integration look-alike test, and SVG and problem JSON cases; the path rule is decoded-only, with the raw check moved to Alternatives; open questions 1 and 5 added (Brotli level with measured .NET sizes and times); the split file is added to the write set before the claim |
| Plan 2 (12/8/2026) | Same reviewer | 1: open question 1 recommended credentials only on the premise that no private GET reflects requester text, but `collection-lookup-quick-add` makes the collection list echo `q` beside the user's notes. Minor (3): `304`s kept the strong `ETag` and `Accept-Ranges` and lacked `Vary`; the coordination with `collection-lookup-quick-add` understated the shared docs and left its two new routes unclassified; the HEAD expectation was a hedge | Open question 1 states the echo as fact and offers four choices; allowed prefixes split into public and private tiers. With input from the `collection-lookup-quick-add` session (dropping the echo costs it little), and after checking that no other private GET reflects request text, the design takes (c): that change drops the echo, and a reflection probe over every private GET enforces "no echo"; (b), a no-query rule, is the recorded fallback. New spec scenario and test-table row. `Vary`, the weak `ETag`, and no `Accept-Ranges` now apply to every compressible or `304` response on the branch, with a `304` assertion. `/app-api/collection/owned-counts` and `/undo-add` are classified as excluded and the Coordination text names the three shared docs. HEAD's headers are stated outright |
| Plan 3 (12/8/2026) | Same reviewer | None. Minor (5): the probe's marker identifiers reached only fixed `404`s and `403`s, so it covered list routes alone; the path-segment rule was worded too broadly; the `304` case was keyed on status, not `Content-Type`; HEAD forged a `Content-Encoding`; task 1.3 did not depend on the echo being dropped. Also, `owned-counts` had a weak exclusion reason | The probe fills route parameters with real owned identifiers on the collection, deck, and playtest hosts and runs again as an administrator, with the marker only in query values; the rule now reads "no free text the requester chose; identifiers only when they match the caller's own records"; the `304` case follows `Content-Type`, so a PNG `304` keeps its strong `ETag` and `Accept-Ranges`; HEAD pins the weak `ETag`, `Vary`, and no `Accept-Ranges`, with no `Content-Encoding`; task 1.3 depends on the owner picking (c) and `collection-lookup-quick-add` amending its plan, with (b) as the fallback; `owned-counts` is excluded as a cross-site GET that echoes `oracle_card_ids` beside private counts. No further material findings |
| Owner simplification (12/8/2026) | Repository Owner | The plan had drifted into the weeds: compress only the endpoints that are expensive over the wire, and keep the change small | Redrafted around measured sizes: an explicit list of the hashed bundles and four data reads replaces the credential-based allowlist, so auth routes stay plain by construction. Dropped from rounds 1 to 3: the route-table guard and classifier, the reflection probe, the public and private tiers, the excluded-prefix inventory, and the custom `Vary`, weak `ETag`, `Accept-Ranges`, and HEAD handling. They guarded a broad allowlist; with five listed prefixes and no auth route anywhere near them, framework defaults and one spot check cover the risk. Open questions cut to two; review tier T1 |
| Plan 4 (12/8/2026) | Independent general-purpose subagent | None. Minor (3): the encoding tests could pass on a faked host's `503` `problem+json`; the `text/javascript` conditional was needless, since .NET 8 and later list it by default; the echo coordination read as settled when it is an ask | Each encoding case asserts a `200` with its content type first; Decision 1 states the default and drops the conditional; task 1.3, the Risks, and the Coordination say the ask goes to `collection-lookup-quick-add` and whichever change lands second confirms the echo is gone in its review. No further material findings |
| Implementation (12/8/2026) | Fresh general-purpose subagent, tier T1 | None. Minor (4): the case and whole-segment rules had no test; task and status text lagged the work; test-first was not visible in history; the design guide's Home note said "compressed" without "when the browser asks" | A path-rule theory with an uppercase path and look-alikes; tasks and status lines updated; the failing run recorded in Evidence; the Home note reworded. No further material findings |
| Implementation confirmation (12/8/2026) | Same reviewer | None. Minor (1): task 4.1 was ticked although two of its stack measurements were not taken | Task 4.1 reworded to what was measured, naming the integration tests as the proof for the data reads. No further material findings |
