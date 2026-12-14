Rules:
- One contributor builds the change on `change/fix-dotnet-crypto-advisory/1`, cut from `main` after the claim. Nothing is pushed without the owner's approval.
- Tests run only in disposable stacks: `grimoire-validate` through `pnpm validate`. Never `grimoire-app`.
- Before each commit: `pnpm validate` (or, for an openspec-only commit, `pnpm run check:openspec` and `pnpm run check:docs`), `pnpm check:naming`, and, on the build branch, `pnpm check:write-set`. Commit unsigned.

## 1. Plan

- [x] 1.1 Run `pnpm exec openspec validate fix-dotnet-crypto-advisory --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, and `git diff --check`
- [x] 1.2 Independent plan review until no material feedback remains, recorded in the design (two rounds, closed 2026-12-14)
- [x] 1.3 Land the plan on `main`, set `write-set.json` to `building`, and claim it with `pnpm change:claim fix-dotnet-crypto-advisory`. Landed as `409e9ff7`, claimed as `fcd86b57`

## 2. Pins (review tier T1)

- [x] 2.1 `src/backend/Directory.Packages.props`: add the `Microsoft.Bcl.Cryptography` 10.0.16 pin with its comment (design Decision 2); `dotnet restore src/backend/Grimoire.slnx` reports no NU19xx
- [x] 2.2 `global.json`, `Dockerfile`, and `docs/development/development.md`: move to SDK 11.0.101 and runtime image 11.0.1 (design Decision 3). Check: `dotnet --version` in the repository prints 11.0.101; the image check runs in task 3.1
- [x] 2.3 Check: `dotnet nuget why src/backend/Grimoire.slnx Microsoft.Bcl.Cryptography` names only 10.0.16; `dotnet list src/backend/Grimoire.slnx package --vulnerable --include-transitive` reports none; `git grep -n -i -E "NuGetAudit|NU190[1-4]|NoWarn|WarningsNotAsErrors"` finds nothing new: outside `openspec/`, only the existing architecture test's property lists and three test method names that contain `NoWarning`. Record the output in the design's Evidence

## 3. Evidence And Review

- [x] 3.1 `pnpm validate`, `pnpm check:naming`, and `pnpm check:write-set` pass; after the gate's image build, `docker run --rm --entrypoint dotnet grimoire-validate:local --list-runtimes` shows `Microsoft.NETCore.App` and `Microsoft.AspNetCore.App` at 11.0.1; record them in the design
- [x] 3.2 Glossary performance check (design Decision 5), following `scripts/perf/README.md` (Prerequisites and Mechanic Glossary): `pnpm reset --profile validate` and `pnpm catalog:bootstrap --profile validate`; copy the owner's edition `mtg_rules_20261106.txt` into this worktree's ignored `.tmp/catalog-imports/` and run `pnpm rules:ingest --profile validate --file mtg_rules_20261106.txt --rules-version 20261106 --effective-date 2026-11-06`; apply the 2-CPU, 2-GiB limits to `db` and `web` and restart `web`; run `node scripts/perf/glossary/perf.mjs --only first-list --out .tmp/perf/glossary/perf.json`; record each restart round's `1510` build time in the design; then `pnpm stop --profile validate`
- [x] 3.3 Independent implementation review until no material findings remain, recorded in the design. Commit
- [x] 3.4 Merge the branch into `main` with `--no-ff`, then archive with spec sync on `main`. Merged as `36e3fd30`
