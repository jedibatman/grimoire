Status: drafted 12/8/2026; plan review closed after three rounds, then redrafted small at the Repository Owner's request and confirmed in round 4 (design, Review Record). Approved by the Repository Owner 12/8/2026 (Brotli `Fastest`, playtest session view kept). Built on `change/response-compression/a`, validated, and reviewed at T1 with no material findings; merged into `main` and archived with spec sync 12/8/2026.

Rules:
- One contributor builds the change on `change/response-compression/a`, cut from `main` after the claim; it merges `main` often, and its `write-set.json` matches `main`'s.
- Tests run only in disposable databases (Testcontainers and `grimoire-validate`). Never `grimoire-app`.
- Tests come first: each new compression test fails on `main` before the code that makes it pass.
- Before each commit: `pnpm validate` (or, for an openspec-only commit, `pnpm run check:openspec` and `pnpm run check:docs`), `pnpm check:naming`, and `pnpm check:write-set`. Commit unsigned.

## 1. Plan

- [x] 1.1 Run `pnpm exec openspec validate response-compression --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, and `git diff --check`
- [x] 1.2 Independent review of the redraft until no material feedback remains, recorded in the design (round 4, closed 12/8/2026)
- [x] 1.3 The owner answers the open questions and approves the plan; fold the answers in. `collection-lookup-quick-add` is asked to drop its `meta.search.query` echo; whichever change lands second confirms in its review that the echo is gone (no code enforces it)
- [x] 1.4 Re-read every active change's `write-set.json`; if another `building` change owns or shares `src/backend/Grimoire.Server/Program.cs`, add the split-out pipeline file to `owned` before claiming. Land the plan on `main`, set `write-set.json` to `building`, claim it with `pnpm change:claim response-compression`, and cut `change/response-compression/a`

## 2. Compression (review tier T1)

- [x] 2.1 `tests/Grimoire.Server.IntegrationTests/Http/ResponseCompressionTests.cs`: a `200` with the expected content type, then `br`, `gzip`, and plain, for a hashed bundle and each listed data route, per design Decision 3; they fail on `main`
- [x] 2.2 `tests/Grimoire.Server.IntegrationTests/Http/ResponseCompressionPostgreSqlTests.cs`: the antiforgery token and `/oauth/token` stay plain when the client asks for `br, gzip`
- [x] 2.3 `src/backend/Grimoire.Server/Http/ResponseCompressionPolicy.cs`: the five prefixes, `IsListed`, the service registration, and `UseListedResponseCompression`, per Decisions 1 and 2
- [x] 2.4 `src/backend/Grimoire.Server/Program.cs`: register the services and add the gate right after `UseExceptionHandler`; every test from this section passes

## 3. Documentation (review tier T0)

- [x] 3.1 `docs/architecture.md`: a short Response Compression note under SPA Hosting naming the five prefixes and saying everything else, auth routes included, is sent plain
- [x] 3.2 `docs/design/design-system.md`: the Home note says the collection list is now compressed and only a totals-only endpoint is left

## 4. Acceptance

- [x] 4.1 Against the `grimoire-validate` stack (never `grimoire-app`), record in the design's Evidence the transferred size of the main bundle and stylesheet with `br`, `gzip`, and no `Accept-Encoding`, and that secret-bearing routes stay plain. The stack holds no catalog or user data, so the collection list and playtest view are proven compressed by the integration tests instead of sized on the stack
- [x] 4.2 Both spec scenarios are covered by passing tests
- [x] 4.3 `pnpm validate`, `pnpm check:naming`, and `pnpm check:write-set` pass on the branch; record them in the design

## 5. Review And Archive

- [x] 5.1 Independent implementation review at tier T1 until no material findings remain, recorded in the design
- [x] 5.2 After the merge into `main`, archive with spec sync on `main`
