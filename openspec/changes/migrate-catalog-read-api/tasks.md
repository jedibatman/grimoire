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

- [ ] 2.1 Capture `LegacyCatalogShape.v2.json` from the Phoenix catalog migrations, following design Decision 2: the read columns of the three catalog tables, the four `catalog_sets` columns, and the `pg_trgm` and `fuzzystrmatch` extensions pinned to `public`.
  - Read the manifest version from the resource instead of the hard-coded `v1`.
  - Add the `extension` and `privilege` probe object classes to inspection and the state probe, and map a read-time `42501` to the catalog-unavailable outcome.
  - Add `catalog_sets` to every reader grant site: `cluster.sql`, the per-harness grants, and `PostgreSqlFixture` `readableTables`, `DigestTableRows`, and `EffectivePrivilegeSnapshotSql`.
  - Prove the v2 fingerprint equals that of a disposable Ecto-migrated database. Use `postgres:16.14-alpine` and the Decision 10 toolchain, change no Phoenix file, and remove the container afterwards.
- [ ] 2.2 Add `tests/fixtures/catalog/legacy-catalog.v2.sql`, holding plain DDL and the Decision 10 corpus with Scryfall-host image links.
  - Load it from `PostgreSqlFixture` and from the release e2e harness, each applying its own roles and grants.
  - Convert the drift variants to post-load `ALTER` statements and add the missing-privilege variant.
  - Retire `src/frontend/e2e/fixtures/legacy-catalog.sql`.
  - Add a test that the fixture's fingerprint equals the v2 manifest.
- [ ] 2.3 Add the shared contracts and supporting pieces:
  - publish `ICatalogReadiness` (state token plus general and Commander readiness), ordering completed imports by `finished_at DESC NULLS FIRST, inserted_at DESC`, with the five-second state cache driven by the injected `TimeProvider`;
  - add the Catalog display-locale rule and its `IDisplayLocaleResolver` contract, taking the saved locale from `CurrentUser.Locale` and changing nothing in Accounts;
  - add the embedded symbology copy with its byte-equality test against `src/priv/catalog/mtg/symbology_seed.json`;
  - inject `TimeProvider`;
  - extend the architecture tests.
- [ ] 2.4 Freeze the interface surface the lanes build on:
  - the representation records, with explicit snake_case names, the decimal-string converter and schema transformer, and the typed symbol token;
  - the read-service interface and a stub implementation;
  - the parameter binder: bracket and plain keys, case normalization, whole-integer pages from 1 to 2,147,483,647 with a 64-bit offset, the 200-character `q` bound, and string identifiers;
  - both endpoint groups, ordering checks as scope, then readiness, then bound or identifier.

  Then add the HTTP pieces: the generic `400`, `404`, and `503` writers in `PublicApiFailures`, `GET /api/health`, and the `/api/{**path}` Problem Details fallback. Finally the documents: the public group and `ShouldInclude` filters, both documents in `GrimoireCheckOpenApiDocument`, `/api/openapi` served from the embedded committed document, the regenerated documents and `schema.ts`, and updated and new document tests.
- [ ] 2.5 Obtain independent .NET and data review; fix and rereview material findings. Run the target backend gate, `pnpm frontend:check`, the release e2e suite (the fixture switch touches it), and strict OpenSpec validation. Update Tasks 2.1–2.4 with evidence and commit the slice.

## 3. Catalog Reads, Transports, Documentation Page, And Vue Experience

- [ ] 3.1 Lane A: implement the read service and product rules from design Decisions 4 and 5:
  - search predicates and schema-qualified extension calls, ranking, browse order, special-product exclusion, and filters;
  - the display-print key and filter-sensitive featured print, print families, and special prints;
  - detail, grouped prints, and print detail;
  - presentation: release status, treatments, finishes, prices and display, dates, legalities, symbols and Oracle text, faces, images, and purchase links;
  - filter options and counts.

  Include the four fixes and every named parity hazard. Add unit tests per rule and PostgreSQL integration tests on the fixture database against a fixed clock, covering every read-owned `catalog-management` scenario and the ADDED presentation scenarios. Add the `IsRead` check of every query shape, read-only statement capture, and cancellation tests.
- [ ] 3.2 Lane B: wire both transports, keeping the Slice 2 stub read service until integration. Set the catalog state on `TargetDiagnosticContext` and add redaction tests.
  - **Bootstrap probes:** repoint the backend and script consumers listed in design Decision 6.
  - **Documentation page:** run the Swashbuckle entry check and pin the version. Serve `/api/docs`, the target-owned callback page at `/api/docs/oauth2-redirect` and its opener guard script at `/api/docs/oauth2-redirect-guard.js` (with a docs-CSP header test), and the docs CSP and headers.
  - **Headers and routes:** add the shell `img-src` change in `TargetSpaHosting.cs`, the no-COOP header test across the popup chain, and the route-precedence tests.
  - **Verify:** update `stack.mjs verify`.
  - **Contract tests:** add the Contract gate tests that run against the stub, including the public-document tests and transport refusals.
- [ ] 3.3 Lane C: build the Vue routes and views from design Decision 9:
  - list, filters dialog, chips, pagination with focus, and back to search;
  - Oracle detail, print families, print detail, and the image dialog;
  - every state, including the `incompatible` copy and the validation message;
  - the home page in `src/features/home`, the sticky header, the theme control with its Vite head-script plugin, and the tokenized light and dark palette;
  - the `/catalog` redirect and removal of the probe copy and bootstrap route;
  - the `^/api/` proxy, the storage allowlist, budget groups, and `check-boundaries.mjs`, `check-bundle-budgets.mjs`, and `release.mjs`;
  - frontend probe repointing.

  Add Vitest and component tests, including the contrast and `incompatible`-state tests. Write `accessibility-matrix.e2e.ts`, the catalog journeys, the theme evidence, and `api-docs.e2e.ts` (keeping `documentation-client.e2e.ts`); these run after integration.
- [ ] 3.4 Integrate the slice:
  - wire `CatalogModule.cs` to Lane A's service;
  - delete the bootstrap types and route;
  - merge the three lanes, comparing every copied file byte for byte;
  - regenerate the artifacts and run the database-backed contract tests and release e2e, sending failures back to the owning lane.

  Obtain independent .NET and data, contract and security, and Vue and accessibility reviews; fix and rereview material findings. Run `pnpm target:validate` and the external-mode e2e. Update Tasks 3.1–3.3 with evidence and commit the slice.

## 4. Differential, Canonical, Performance, And Documentation Evidence

- [ ] 4.1 Run the differential comparison:
  - seed a labelled disposable `postgres:16.14-alpine` offline with Phoenix's committed catalog seed;
  - add `scripts/target/catalog-parity/`, holding the read-only `reference.exs` run with `mix run --no-start`, the corpus, the target runner, and the normalizer;
  - run the Decision 10 differential in both locales.

  Every difference must be a sanctioned Decision 4 difference. Record the result and keep the database for Task 4.2.
- [ ] 4.2 On that database, time the captured Phoenix statements with `EXPLAIN (ANALYZE, BUFFERS)`. Then run the Decision 10 workloads with the release image under the resource limits, recording percentiles, errors, and plans. Remove the container afterwards. A budget miss stops for the Repository Owner's decision and a 5.2 handoff.
- [ ] 4.3 With explicit Repository Owner approval at execution time, run `inspect-legacy` and the read-only catalog pass against the preserved database behind before-and-after snapshots. Record the v2 match, the unchanged snapshots, totals matching direct read-only SQL, and the image hosts seen. If the owner refuses, record the deferral and stop before archive.
- [ ] 4.4 Update `README.md`, `docs/architecture.md`, `docs/development/target-development.md`, and the operations guide:
  - the catalog routes with their pipelines and auth boundaries;
  - `/api/health`, `/api/openapi`, and `/api/docs`, including the sign-in-first and dev-server notes;
  - the v2 inspection rerun and the reader `GRANT` statements;
  - the theme key;
  - the removed bootstrap seams.

  Pass `pnpm run check:docs` and `pnpm run test:docs`.
- [ ] 4.5 Run the full gate: `pnpm target:validate`, external-mode e2e, strict validation of every change and main spec, `pnpm run check:openspec`, `git diff --check`, and the secret and local-path scans. Complete independent broad implementation and evidence review against the design's gates; fix and rereview until no material feedback remains. Record evidence and accepted limitations in the design and commit.

## 5. Archive

- [ ] 5.1 Verify the implementation against every added and modified requirement and scenario, every unchanged read-owned `catalog-management` and catalog `public-api` scenario, and the two `identity-and-access` theme scenarios. Use a proved-or-handed-off list whose handoffs are only those in design Decision 1. Rehearse `openspec archive` in a throwaway worktree, archive with normal sync, check umbrella task 5.1, and commit the archive move and the main-spec mutation together.
