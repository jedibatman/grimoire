Rules:
- One contributor builds the change on `change/fix-dotnet-crypto-advisory/1`, cut from `main` after the claim. Nothing is pushed without the owner's approval.
- Tests run only in disposable stacks: `grimoire-validate` through `pnpm validate`. Never `grimoire-app`.
- Before each commit: `pnpm validate` (or, for an openspec-only commit, `pnpm run check:openspec` and `pnpm run check:docs`), `pnpm check:naming`, and, on the build branch, `pnpm check:write-set`. Commit unsigned.

## 1. Plan

- [ ] 1.1 Run `pnpm exec openspec validate fix-dotnet-crypto-advisory --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, and `git diff --check`
- [ ] 1.2 Independent plan review until no material feedback remains, recorded in the design
- [ ] 1.3 Land the plan on `main`, set `write-set.json` to `building`, and claim it with `pnpm change:claim fix-dotnet-crypto-advisory`

## 2. Pins (review tier T1)

- [ ] 2.1 `src/backend/Directory.Packages.props`: add the `Microsoft.Bcl.Cryptography` 10.0.16 pin with its comment (design Decision 2); `dotnet restore src/backend/Grimoire.slnx` reports no NU19xx
- [ ] 2.2 `global.json`, `Dockerfile`, and `docs/development/development.md`: move to SDK 11.0.101 and runtime image 11.0.1 (design Decision 3). Check: `dotnet --version` in the repository prints 11.0.101, and after the image build `docker run --rm --entrypoint dotnet grimoire-validate:local --list-runtimes` shows `Microsoft.NETCore.App` and `Microsoft.AspNetCore.App` at 11.0.1
- [ ] 2.3 Check: `dotnet nuget why src/backend/Grimoire.slnx Microsoft.Bcl.Cryptography` names only 10.0.16; `dotnet list src/backend/Grimoire.slnx package --vulnerable --include-transitive` reports none; `git grep -n -i -E "NuGetAudit|NU190[1-4]|NoWarn|WarningsNotAsErrors"` finds nothing new outside `openspec/` and the existing architecture test. Record the output in the design's Evidence

## 3. Evidence And Review

- [ ] 3.1 `pnpm validate`, `pnpm check:naming`, and `pnpm check:write-set` pass; record them in the design
- [ ] 3.2 Glossary performance check (design Decision 5): copy the owner's Comprehensive Rules edition into this worktree's ignored `.tmp/catalog-imports/`, ingest it with `pnpm rules:ingest --profile validate`, run `node scripts/perf/glossary/perf.mjs --only first-list`, and record each restart round's `1510` build time in the design
- [ ] 3.3 Independent implementation review until no material findings remain, recorded in the design. Commit
- [ ] 3.4 Merge the branch into `main` with `--no-ff`, then archive with spec sync on `main`
