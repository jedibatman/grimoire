## 1. Plan Approval And Program Alignment

- [x] 1.1 Strictly validate the proposal, design, five capability deltas, and task graph. Confirm:
  - the deltas match the umbrella handoff for `catalog-management`, `public-api`, `modern-dotnet-platform`, and `vue-frontend-application`;
  - the umbrella row and task 5.1 add `delivery-and-operability` (design Decision 1);
  - archive mode is normal sync;
  - no Phoenix edit and no canonical write is planned.

  Inspect the parsed deltas with `--deltas-only`.

  Evidence (2026-11-17): `openspec validate migrate-catalog-read-api --strict` and `openspec validate modernize-grimoire-platform --strict` pass. `--deltas-only` parses 20 deltas over the five capabilities: 4 ADDED, 13 MODIFIED, 1 REMOVED (`Representative Catalog Vertical Slice`), and 2 RENAMED. The umbrella row and task 5.1 name `delivery-and-operability`. Archive mode is normal sync. No file under the Phoenix `src/` paths and no canonical write is planned; the canonical read-only pass in Task 4.3 waits for owner approval at execution time. `pnpm run check:openspec`, `pnpm run check:docs`, and `git diff --check` pass.
- [x] 1.2 Complete independent contract (specs and `public-api`), .NET and data (query port, v2 manifest, transports), and Vue and browser (routes, theme, accessibility, documentation page) plan reviews. Incorporate material findings, rereview to no material feedback, and record each lane in the design's Plan Review Evidence.

  Evidence (2026-11-17): three independent lanes over three rounds. Round 1 raised 13 contract, 13 .NET and data, and 11 Vue and browser P1/P2 findings, all incorporated. Round 2 closed the contract and .NET and data lanes with no material findings; the Vue lane found two new P2s, which round 3 confirmed resolved with no material findings. Adopted P3s are listed in the design's Plan Review Evidence.
- [x] 1.3 Apply the umbrella edits from design Decision 1: the Decision 2 row and task 5.1 capability list, and the handoffs appended to tasks 5.2, 5.3, and 5.4. Commit the approved plan with the umbrella edits.

  Evidence (2026-11-17): the umbrella design row and task 5.1 add `delivery-and-operability`; tasks 5.2, 5.3, and 5.4 carry the dated catalog handoffs. Committed with the plan.

## 2. Foundations: Shape, Fixtures, Contracts, And Documents

- [x] 2.1 Capture `LegacyCatalogShape.v2.json` from the Phoenix catalog migrations, following design Decision 2: the read columns of the three catalog tables, the four `catalog_sets` columns, and the `pg_trgm` and `fuzzystrmatch` extensions pinned to `public`.
  - Read the manifest version from the resource instead of the hard-coded `v1`.
  - Add the `extension` and `privilege` probe object classes to inspection and the state probe, and map a read-time `42501` to the catalog-unavailable outcome.
  - Add `catalog_sets` to every reader grant site: `cluster.sql`, the per-harness grants, and `PostgreSqlFixture` `readableTables`, `DigestTableRows`, and `EffectivePrivilegeSnapshotSql`.
  - Prove the v2 fingerprint equals that of a disposable Ecto-migrated database. Use `postgres:16.14-alpine` and the Decision 10 toolchain, change no Phoenix file, and remove the container afterwards.

  Evidence (2026-11-17):
  - **Manifest:** `LegacyCatalogShape.v2.json` replaces v1, and its version is read from the resource; the loader rejects a name that disagrees with the embedded version.
  - **Probe order:** the shape probe checks extensions in `public`, then the search functions by schema, name, and argument types through `pg_namespace`, `pg_class`, and `pg_proc`, then `USAGE`, `SELECT`, and `EXECUTE`. A missing `USAGE` now reports class `privilege`, not `connection`.
  - **Read-time privilege loss:** a `42501` during a read clears the readiness cache and returns the catalog-unavailable outcome with `legacy_catalog_privilege_denied`.
  - **Grant sites:** the e2e grants, `PostgreSqlFixture`, the reader digest, and the privilege snapshot cover `catalog_sets` and the three functions.
  - **Ecto equality:**
    - **Setup:** a disposable `postgres:16.14-alpine` labelled `grimoire.lane-d-ecto=true` was migrated with `mise exec elixir@1.19.5-otp-28 erlang@28.4.2 -- mix ecto.migrate` through `20260602170000`.
    - **Result:** a read-only reader probed it through `LegacyCatalogShapeProbe`. Expected and observed fingerprints were both `6957672ede91380008d9a1357ea26635e5229b9a5954392ca5f0abca40b08a26`, and revoking `SELECT` on `catalog_sets` gave class `privilege`.
    - **Cleanup:** the container was removed, and no Phoenix file changed.
- [x] 2.2 Add `tests/Fixtures/catalog/legacy-catalog.v2.sql`, holding plain DDL and the Decision 10 corpus with Scryfall-host image links.
  - Load it from `PostgreSqlFixture` and from the release e2e harness, each applying its own roles and grants.
  - Convert the drift variants to post-load `ALTER` statements and add the missing-privilege variant.
  - Retire `src/frontend/e2e/fixtures/legacy-catalog.sql`.
  - Add a test that the fixture's fingerprint equals the v2 manifest.

  Evidence (2026-11-17):
  - **Contents:** `tests/Fixtures/catalog/legacy-catalog.v2.sql` holds 86 MTG concepts (five browse pages), 202 prints, 92 sets, seven import rows, and an other-source sentinel. It was produced by the Phoenix import and exported as plain DDL and data with Scryfall-host images. It uses the existing capitalized `tests/Fixtures` directory, so no two paths differ only by case.
  - **Loaders:** `PostgreSqlFixture` and the e2e harness (`legacy-owner.sql` and `legacy-grants.sql`) each apply their own roles and grants.
  - **Variants:** the drift variants are post-load `ALTER` statements, plus a missing-privilege variant.
  - **Retired:** `src/frontend/e2e/fixtures/legacy-catalog.sql` is gone.
  - **Tests:** `LegacyCatalogShapeManifestTests` and `LegacyCatalogV2PostgreSqlTests` prove the fixture fingerprint equals the manifest.
- [x] 2.3 Add the shared contracts and supporting pieces:
  - publish `ICatalogReadiness` (state token plus general and Commander readiness), ordering completed imports by `finished_at DESC NULLS FIRST, inserted_at DESC`, with the five-second state cache driven by the injected `TimeProvider`;
  - add the Catalog display-locale rule and its `IDisplayLocaleResolver` contract, taking the saved locale from `CurrentUser.Locale` and changing nothing in Accounts;
  - add the embedded symbology copy with its byte-equality test against `src/priv/catalog/mtg/symbology_seed.json`;
  - inject `TimeProvider`;
  - extend the architecture tests.

  Evidence (2026-11-17):
  - **Readiness:** `CatalogReadiness` implements the contract. General readiness and Commander readiness (the full-catalog selection) mirror `catalog_ready?` and `mtg_commander_catalog_ready?`, ordered `finished_at DESC NULLS FIRST, inserted_at DESC` and pinned by a null-`finished_at` row.
  - **Cache:** the five-second cache runs on the injected `TimeProvider`, caches refusals, and keys on the verification row. A generation counter stops an observation that started before invalidation from writing a stale entry.
  - **Display locale:** `DisplayLocaleResolver` ports `localization.ex`, quirks included. Of 84 cases, all match the Elixir functions except a doubled `;q=`, which Phoenix crashes on and the target treats as weight 0. Accounts is unchanged.
  - **Symbology:** `symbology.v1.json` is byte-equal to the seed.
  - **Architecture tests:** they enforce the Catalog `Internal` layout, `*ProductRule` placement, no `Accounts.Internal` reference, and no ambient clock reads in `Features.Catalog`.
- [x] 2.4 Freeze the interface surface the lanes build on:
  - the representation records, with explicit snake_case names, the decimal-string converter and schema transformer, and the typed symbol token;
  - the read-service interface and a stub implementation;
  - the parameter binder: bracket and plain keys, case normalization, whole-integer pages from 1 to 2,147,483,647 with a 64-bit offset, the 200-character `q` bound, and string identifiers;
  - both endpoint groups, ordering checks as scope, then readiness, then bound or identifier.

  Then add the HTTP pieces: the generic `400`, `404`, and `503` writers in `PublicApiFailures`, `GET /api/health`, and the `/api/{**path}` Problem Details fallback. Finally the documents: the public group and `ShouldInclude` filters, both documents in `GrimoireCheckOpenApiDocument`, `/api/openapi` served from the embedded committed document, the regenerated documents and `schema.ts`, and updated and new document tests.

  Evidence (2026-11-17):
  - **Records:** the representation records match `catalog_json.ex` field for field, with snake_case names, decimal-string prices, `JsonElement` payloads, and typed symbol tokens.
  - **Binder:** it handles bracket and plain keys, Phoenix-whitespace trimming, case normalization with dedupe, digits-only pages up to 2,147,483,647 with a 64-bit offset, the `q` bound at 200 code points (astral characters tested at 200 and 201), and the hyphenated-UUID identifier form.
  - **Endpoints:** both endpoint groups run their checks in order (scope, readiness, then input) against the stub read service, and contract tests cover every refusal on both transports.
  - **HTTP pieces:** `PublicApiFailures` gains `400`, `404`, and `503` writers; `GET /api/health` and the `/api/{**path}` Problem Details `404` are added.
  - **Documents:** `openapi/grimoire-target.json` (application) and `openapi/grimoire-public.json` (public) are both drift-checked and share no operation. `/api/openapi` serves the embedded committed bytes, and `schema.ts` is regenerated.
- [x] 2.5 Obtain independent .NET and data review; fix and rereview material findings. Run the target backend gate, `pnpm frontend:check`, the release e2e suite (the fixture switch touches it), and strict OpenSpec validation. Update Tasks 2.1–2.4 with evidence and commit the slice.

  Evidence (2026-11-17):
  - **Lanes:** Slice 2 ran as three disjoint worktree lanes: D (data), R (rules), and S (surface). Every copied file was compared byte for byte, and the two temporary adapters were replaced at integration.
  - **Review:** the independent .NET and data review found three P2s: schema `USAGE` was misreported as `connection`; no test covered an outdated manifest version; the Ecto evidence was unrecorded. It also raised four P3s. All were fixed, and the rereview found no material findings.
  - **Gate on the merged tree:** `dotnet format --verify-no-changes`, the Release build with both drift checks, `dotnet test` (1,258 before the fixes; 1,270 passed after them, 0 failed), `pnpm run frontend:check` (521 Vitest tests), release e2e (168 passed both before and after the fixes), strict OpenSpec validation, `check:openspec`, `check:docs`, `test:docs`, and `test:target-scripts`.
  - **Docs:** `docs/architecture.md`, `README.md`, and the operations guide now describe the v2 manifest, the grants, and the outdated-verification rerun.

## 3. Catalog Reads, Transports, Documentation Page, And Vue Experience

- [x] 3.1 Lane A: implement the read service and product rules from design Decisions 4 and 5:
  - search predicates and schema-qualified extension calls, ranking, browse order, special-product exclusion, and filters;
  - the display-print key and filter-sensitive featured print, print families, and special prints;
  - detail, grouped prints, and print detail;
  - presentation: release status, treatments, finishes, prices and display, dates, legalities, symbols and Oracle text, faces, images, and purchase links;
  - filter options and counts.

  Include the six fixes and every named parity hazard. Add unit tests per rule and PostgreSQL integration tests on the fixture database against a fixed clock, covering every read-owned `catalog-management` scenario and the ADDED presentation scenarios. Add the `IsRead` check of every query shape, read-only statement capture, and cancellation tests.

  Evidence (2026-11-18):
  - **Service:** `CatalogReadService`, `CatalogPresenter`, `CatalogSearchSql`, and one product rule per concern in `Internal/Rules/` port `catalog.ex` and `catalog_json.ex`. Every value is a parameter, and all three extension calls are `public.`-qualified.
  - **Fixes:** all six Decision 4 fixes have tests. Two came out of this slice: a tokenless search (Phoenix fails with `42P10`), and a NUL or unpaired surrogate, which answers empty and sends no statement (Phoenix fails with `22021`).
  - **Parity hazards:** each has a named rule test and a fixture-database test. They cover Elixir-default lowercasing and uppercasing (the binder uses both, and the uppercase table was derived against Elixir 1.20.5 over every code point), text-compared browse dates, and the display-print key. Edit-distance, face-exact, and similarity buckets are each proved by a test that fails when its SQL branch is mutated.
  - **Read safety:** every query shape passes `IsRead`, captured statements are SELECT-only, cancellation stops a read, and a mid-service `42501` invalidates readiness. 64-bit counts clamp to 32-bit.
  - **Filter options:** set options list undated sets first, then the newest release, then code.
  - **Tests:** the rule and fixture tests live in `tests/Grimoire.Server.IntegrationTests/Catalog/CatalogRead*.cs`, because the unit project cannot see internal types. The Catalog namespace passed 530 of 530.
- [x] 3.2 Lane B: wire both transports, keeping the Slice 2 stub read service until integration. Set the catalog state on `TargetDiagnosticContext` and add redaction tests.
  - **Bootstrap probes:** repoint the backend and script consumers listed in design Decision 6.
  - **Documentation page:** run the Swashbuckle entry check and pin the version. Serve `/api/docs`, the target-owned callback page at `/api/docs/oauth2-redirect` and its opener guard script at `/api/docs/oauth2-redirect-guard.js` (with a docs-CSP header test), and the docs CSP and headers.
  - **Headers and routes:** add the shell `img-src` change in `TargetSpaHosting.cs`, the no-COOP header test across the popup chain, and the route-precedence tests.
  - **Verify:** update `stack.mjs verify`.
  - **Contract tests:** add the Contract gate tests that run against the stub, including the public-document tests and transport refusals.

  Evidence (2026-11-18):
  - **Transports:** both were already wired in Slice 2. This slice adds:
    - contract tests for page normalization, trimming, binding of bracketed and plain keys, and one redacted event per outcome;
    - an unexpected `/api/v1/**` failure that returns the Phoenix `500` `errors` envelope, while other paths keep Problem Details;
    - an `X-Trace-Id` header on every `/api/v1/**` and `/api/health` response, equal to the logged trace identifier and declared in the public document.
  - **Documentation page:** `TargetApiDocumentation.cs` serves `Swashbuckle.AspNetCore.SwaggerUI` 11.0.1 (MIT, `net11.0`, no dependencies, clean audit, no inline script). It serves an exact allowlist of eleven paths plus the target-owned callback and guard; every other `/api/docs/**` path, including the unguarded `oauth2-redirect.html` and its aliases, returns the Problem Details `404`. The docs CSP and headers are tested, and a PostgreSQL test walks the popup chain with no COOP at any step through to a `catalog:read` call.
  - **Shell and routes:** the shell CSP adds the two Scryfall `img-src` hosts, and route-precedence tests cover API, health, docs, and the fallbacks.
  - **Probe consumers:** the probes moved to `/app-api/catalog/mtg/cards`, which still refuses anonymous callers (Decision 6). `stack.mjs verify` checks the catalog `401`s, health with `X-Trace-Id`, `/api/openapi`, the docs headers and allowlist, the shell `img-src`, and the `/api` `404` problem.
- [x] 3.3 Lane C: build the Vue routes and views from design Decision 9:
  - list, filters dialog, chips, pagination with focus, and back to search;
  - Oracle detail, print families, print detail, and the image dialog;
  - every state, including the `incompatible` copy and the validation message;
  - the home page in `src/features/home`, the sticky header, the theme control with its Vite head-script plugin, and the tokenized light and dark palette;
  - the `/catalog` redirect and removal of the probe copy and bootstrap route;
  - the `^/api/` proxy, the storage allowlist, budget groups, and `check-boundaries.mjs`, `check-bundle-budgets.mjs`, and `release.mjs`;
  - frontend probe repointing.

  Add Vitest and component tests, including the contrast and `incompatible`-state tests. Write `accessibility-matrix.e2e.ts`, the catalog journeys, the theme evidence, and `api-docs.e2e.ts` (keeping `documentation-client.e2e.ts`); these run after integration.

  Evidence (2026-11-18):
  - **Views:** the list, filters dialog, chips, paging with focus, back to search, Oracle detail, print families, print detail, image dialog, every state, home, the sticky header, the theme control, and the `theme-boot.js` head plugin all follow Decision 9. The probe copy and bootstrap feature are removed.
  - **Safety:** image URLs are limited to the two Scryfall hosts, and no `v-html` is used. The too-long search is tied to its field with `aria-invalid` and `aria-describedby`.
  - **Proof:**
    - Vitest covers every state and the type and color filter, with a request recorder that sees every filter key.
    - The palette contrast tests include the focus ring against every surface it sits on.
    - The e2e accessibility matrix covers every route in light, dark, and stored-light-on-dark, including the external-approval and email-change confirm states. Its focus checks measure ring contrast of at least 3:1.
    - The theme-before-first-render test fails when the head script is removed.
    - A 640 px test proves focus clears the sticky header.
    - `api-docs.e2e.ts` runs the PKCE journey through Swagger UI.
- [x] 3.4 Integrate the slice:
  - wire `CatalogModule.cs` to Lane A's service;
  - delete the bootstrap types and route;
  - merge the three lanes, comparing every copied file byte for byte;
  - regenerate the artifacts and run the database-backed contract tests and release e2e, sending failures back to the owning lane.

  Obtain independent .NET and data, contract and security, and Vue and accessibility reviews; fix and rereview material findings. Run `pnpm target:validate` and the external-mode e2e. Update Tasks 3.1–3.3 with evidence and commit the slice.

  Evidence (2026-11-18):
  - **Integration:** three worktree lanes reset to `5321454` were copied into the main checkout, with every file compared byte for byte. `CatalogModule` registers `CatalogReadService`. The bootstrap endpoints, `CatalogReader`, the bootstrap records, the stub service, the `Bootstrap` tag, and `x-grimoire-bootstrap` are deleted. `BootstrapRetirementTests` pin their absence and the `/app-api` fallback `404`. Both documents and `schema.ts` are regenerated.
  - **Integration failures:** the first integrated e2e run had 50 failures. They were fixed at the cause: accessible-name spacing, visible-focus restoration, and three e2e tests that disagreed with the design.
  - **Reviews:** each closed with no material findings on rereview.
    - **.NET and data:** one P2 (typo and similarity ranking unproved) and five P3s.
    - **Contract and security:** one P1 (`/api/v1` crash returned Problem Details), one P2 (Swagger UI package files reachable through embedded-provider aliases), two P3s, and one nit.
    - **Vue and accessibility:** one P1 (theme focus ring at 1.03:1), three P2s (type-filter proof, matrix gaps, a vacuous first-render test), and five P3s.
  - **Design and spec changes:**
    - Decision 4: the fifth and sixth fixes, Elixir casing, and undated-set order.
    - Decision 6: the probe target, the `/api/v1` `500` envelope, and `X-Trace-Id`.
    - Decision 8: the static-file allowlist.
    - The `modern-dotnet-platform` delta scopes the unexpected-failure scenario to paths outside `/api/v1` and adds its `/api/v1` counterpart.
  - **Gate:** `pnpm target:validate` passed. It ran format, the Release build with drift checks, `dotnet test` (1,700 passed, 0 failed), EF pending-model checks, `frontend:check` (707 Vitest), release e2e (415 passed, 1 desktop-only skip), `test:target-scripts`, the image build, and the clean-volume stack with `verify` and 31 of 31 restart gates.
  - **More checks:**
    - external-mode e2e (82 passed);
    - `openspec validate --all --strict`;
    - `check:openspec`, `check:docs`, `test:docs`;
    - `git diff --check`.
  - **Deferred to Task 4.4:** the README and architecture text for these behaviours.

## 4. Differential, Canonical, Performance, And Documentation Evidence

- [x] 4.1 Run the differential comparison:
  - seed a labelled disposable `postgres:16.14-alpine` offline with Phoenix's committed catalog seed;
  - add `scripts/target/catalog-parity/`, holding the read-only `reference.exs` run with `mix run --no-start`, the corpus, the target runner, and the normalizer;
  - run the Decision 10 differential in both locales.

  Every difference must be a sanctioned Decision 4 difference. Record the result and keep the database for Task 4.2.
- [x] 4.2 On that database, time the captured Phoenix statements with `EXPLAIN (ANALYZE, BUFFERS)`. Then run the Decision 10 workloads with the release image under the resource limits, recording percentiles, errors, and plans. Remove the container afterwards. A budget miss stops for the Repository Owner's decision and a 5.2 handoff.
- [x] 4.3 With explicit Repository Owner approval at execution time, run `inspect-legacy` and the read-only catalog pass against the preserved database behind before-and-after snapshots. Record the v2 match, the unchanged snapshots, totals matching direct read-only SQL, and the image hosts seen. If the owner refuses, record the deferral and stop before archive.
- [x] 4.4 Update `README.md`, `docs/architecture.md`, `docs/development/target-development.md`, and the operations guide:
  - the catalog routes with their pipelines and auth boundaries;
  - `/api/health`, `/api/openapi`, and `/api/docs`, including the sign-in-first and dev-server notes;
  - the v2 inspection rerun and the reader `GRANT` statements;
  - the theme key;
  - the removed bootstrap seams.

  Pass `pnpm run check:docs` and `pnpm run test:docs`.
- [x] 4.5 Run the full gate: `pnpm target:validate`, external-mode e2e, strict validation of every change and main spec, `pnpm run check:openspec`, `git diff --check`, and the secret and local-path scans. Complete independent broad implementation and evidence review against the design's gates; fix and rereview until no material feedback remains. Record evidence and accepted limitations in the design and commit.

  Evidence (2026-11-18):
  - **4.1 differential:** the new `scripts/target/catalog-parity/` harness ran on a labelled disposable `postgres:16.14-alpine`. It was Ecto-migrated and seeded offline with `mix catalog.bootstrap mtg` on Elixir 1.19.5 and OTP 28 (`erlang@28.4.2`). `reference.exs` ran as a non-superuser reader with the operations-guide grants, in a read-only session; the target ran the release image after `inspect-legacy`, with a token from the documentation client.
    - **Corpus:** 152 entries per locale: 71 index requests (browse pages, 37 searches, and filter combinations) and 27 each of detail, prints, and print.
    - **Result:** in en-US and en-GB, on the same UTC day, 304 comparisons gave 276 identical, 28 with only sanctioned differences, and 0 unsanctioned.
    - **Differences by fix:**
      - fix 1, wildcards: 10 differences in 2 entries;
      - fix 2, tie-break: 2 in 2;
      - fix 4, page parsing: 14 in 4;
      - fix 5, tokenless search: 6 in 6, where Phoenix fails with `42P10` and answers `500`;
      - fix 6, NUL: 6 in 6, where Phoenix answers `400` (`22021`) and the target answers `200`;
      - the search bound: 2 in 2;
      - malformed identifiers: 6 in 6.
    - **Comparer:** Fix 6 now requires an empty result when the unusable text is in `q` or a color, fix 4 accepts only row, page, and next-page differences, and fix 3 applies only to detail, prints, and print entries. Both were added after review, and the recorded comparison still passes.
  - **4.2 performance:** Phoenix's captured statements were timed with `EXPLAIN (ANALYZE, BUFFERS)`, 7 runs after warm-ups.
    - **Limits:** the database and `target-web` were each limited to 2 CPUs, 2 GiB, and 256 PIDs. `target-web` was restarted after the limits were applied, because .NET sizes its heap at start; the first attempt, limited without a restart, was killed for running out of memory.
    - **Gate-0 client:** 10 warm-ups, then 3 × 50 requests at concurrency 1 and 5. Every workload had zero errors at both concurrencies.
    - **Browse and search, p95 at concurrency 1:** within budget in every repetition except one. For example, the worst search-filtered repetition was 921 ms against 1,257 ms, and filter-browse 3,284 ms against 4,137 ms.
    - **The miss:** browse page 1's first repetition after the restart was 3,123 ms against 3,041 ms; the next two were 2,686 and 2,437 ms. The Repository Owner accepted this miss on 2026-11-18. One database backend used a full core while `target-web` stayed low, so the cost is Phoenix's sequential scans, not the target.
    - **Detail, prints, and print:** p95 at most 31 ms at concurrency 1, against 300 ms (at most 40 ms at concurrency 5).
    - **Concurrency 5:** p95 was 2.7–9.7 s for browse and search, recorded only.
    - The disposable database and the target stack were removed afterwards.
  - **4.3 canonical pass:** the Repository Owner approved reading the preserved database. Only `grimoire-db-1` was started, with `docker start`.
    - **Snapshots:** the identity Task 7.2 snapshot script, run in read-only sessions, recorded digests and counts for the schema with ACLs, roles, database ACLs, role settings, the 42-row migration ledger, all 27 user tables, and the write counters. A control pair of snapshots was identical, and the baseline matched the identity pass's after-snapshot.
    - **Inspection:** `inspect-legacy` from the release image recorded `available` against manifest `v2`.
    - **Reads:** all 41 canonical reads answered `200`: browse, ten searches, and ten each of detail, prints, and print. The browse total of 34,955 equals a direct read-only `count(*)` with the same base predicate. Images come only from `cards.scryfall.io` and `svgs.scryfall.io`.
    - **After:** the after-snapshot was identical, all 33 lines. The container was returned to stopped, and the volume's CreatedAt (2026-04-03T11:42:10Z) is unchanged.
    - The design's Implementation Evidence records the reader login and the search totals as accepted limitations.
  - **4.4 documentation:**
    - **`README.md`:** the target status table, `/api/v1`, `/api/docs`, and the closed gaps.
    - **`docs/architecture.md`:** new sections, Target Catalog Routes and Target API Documentation; the bootstrap-only section and its link are removed, along with the noncanonical-bootstrap wording; and the `/api/v1` `500` envelope, `X-Trace-Id`, the `/api/docs` allowlist, the four-table grants, and the `grimoire:theme` key.
    - **`docs/development/target-development.md`:** API documentation in development, the theme key, and both documents' regeneration.
    - **`docs/operations/target-operations.md`:** `/api/health`, catalog outcomes per transport, the v2 rerun, and the diagnostics without a new event.
    - **Review fixes:** where a catalog state and reason appear, the `/api/health` document placement, the Problem Details exceptions for protocol errors, and the documentation client's consent.
    - `check:docs` and `test:docs` (67) pass.
  - **4.5 gate:** `pnpm target:validate` passed. It ran:
    - format and the Release build with drift checks;
    - `dotnet test`: 1,700 passed, 0 failed;
    - the EF pending-model checks;
    - `frontend:check`, with 707 Vitest tests and the budgets at 52.9, 17.1, and 15.9 KiB gzip;
    - release e2e: 415 passed, with 1 desktop-only skip;
    - `test:target-scripts`, including the new parity tests: 95 passed;
    - the image build;
    - the clean-volume stack: verify passed 21 of 21 checks and the restart gates 31 of 31.

    The other checks:
    - external-mode e2e: 82 passed;
    - `openspec validate --all --strict` with the pinned CLI (1.4.1): 15 of 15;
    - `check:openspec`;
    - `git diff --check`;
    - the local-path and secret scans: no hits beyond the README's placeholder variables.
  - **Broad review:** independent broad implementation and evidence review found one P1, six P2s, and seven P3s.
    - **P1:** the browse miss, which went to the owner and was accepted.
    - **P2s, fixed or recorded:** the superuser login and the search totals as accepted limitations, two doc misstatements, the unused pooled-percentile claim, and the unexercised sanctions as accepted limitations.
    - **P3s, fixed:** the comparer's fix 4 and fix 6 sanctions, the Problem Details exceptions, the consent wording, the misplaced Slice 3 evidence, the README cleanup and Docker Desktop notes, and the harness and test listings.
    - **P3s, recorded:** the fix 2 id-set check, which a tie across a page edge legitimately breaks, and the unpaired-surrogate URL encoding.
    - **Rereview:** every prior finding was resolved or recorded, and no P1 or P2 remained. Its P3s were fixed: fix 3 limited to detail and print entries, fix 4 to row and next-page differences, the superuser wording, four evidence numbers and phrasings, and the handoff wording.

## 5. Archive

- [x] 5.1 Verify the implementation against every added and modified requirement and scenario, every unchanged read-owned `catalog-management` and catalog `public-api` scenario, and the two `identity-and-access` theme scenarios. Use a proved-or-handed-off list whose handoffs are only those in design Decision 1. Rehearse `openspec archive` in a throwaway worktree, archive with normal sync, check umbrella task 5.1, and commit the archive move and the main-spec mutation together.
  Evidence (2026-11-18): four independent reviewers mapped every scenario: 95 proved and 16 partial or gap, plus 12 ingestion-owned, 4 outside the catalog-read scope, and 1 handoff to 5.3. Two worktree lanes added the missing backend and frontend proofs. "Log a catalog read" was corrected to match Decision 6, and an independent review of the new tests found no P1 or P2. `pnpm target:validate` passed: 1,724 .NET tests, 709 Vitest, 417 release e2e, 96 script tests, verify 21 of 21, and restart gates 31 of 31. An archive rehearsal in a throwaway copy synced cleanly. The design's Task 5.1 Verification Evidence has the per-capability table and the proved-or-handed-off list. The only handoff is the collection half of "Prefer the saved actor locale", to 5.3, under Decision 1. The archive with normal sync and umbrella task 5.1 are committed together.
