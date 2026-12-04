Status: plan review closed after two rounds and claimed 2026-12-04 (`b9e6a07c`); built, merged into `main` (`a39dfe79`), and archived with spec sync 2026-12-04.

Rules:
- One contributor builds the change on its own branch after the orchestrator claims `write-set.json`.
- Tests run only in disposable stacks: the integration tests' own containers and `grimoire-validate`. Never `grimoire-app`. Nothing is pushed.
- Before each commit: `pnpm check:naming`; before handoff, `pnpm validate` and `pnpm check:write-set --change keep-reversible-card-prints`. Commit unsigned.

## 1. Plan

- [x] 1.1 Run `pnpm exec openspec validate keep-reversible-card-prints --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, and `git diff --check`
- [x] 1.2 Independent plan review until no material feedback remains, recorded in the design's Review Record
- [x] 1.3 The orchestrator lands the plan on `main`, sets `write-set.json` to `building`, and claims it with `pnpm change:claim keep-reversible-card-prints`. Landed as `d301dd79`, claimed as `b9e6a07c`

## 2. Code (Review Tier T1)

- [x] 2.0 Before any code change, run `catalog-seed-refresh --from-file` on the cached `default-cards-20261127100622.jsonl.gz` into a scratch directory and confirm the card file is byte-identical to the committed one (if the gzip bytes differed for a non-content reason, compare the decompressed bytes). Recorded in design Decision 5: byte-identical
- [x] 2.1 Add `tests/Fixtures/catalog/reversible-cards/payloads.json`: Overgrown Tomb ECL 350, Estrid, the Masked SLD 1327, and Estrid, the Masked C18 40, unchanged from `default-cards-20261127100622.jsonl.gz`
- [x] 2.2 `CatalogPrintNormalizer.cs`: `OracleId(ProviderPayload)` per design Decision 1, used by `MissingRequiredFields` and `Normalize`. Tests in `CatalogPrintStreamingTests.cs`, written first: the fixture's ECL 350 streams into a row with Overgrown Tomb's Oracle ID, Scryfall's name, face names `["Overgrown Tomb"]`, the front face's image, and its search text; faces that disagree, a face without `oracle_id`, a non-object face, an empty `card_faces`, and a non-`reversible_card` layout with face Oracle IDs each count as `missing oracle_id`; a top-level `oracle_id` wins over face values; a reversible row whose top-level `oracle_id` is a number falls back to its faces; a malformed face `oracle_id` fails the stream
- [x] 2.3 `CatalogFinalizePlanner.cs`: a `reversible_card` print is special in the featured pick (design Decision 3). Test in `CatalogFinalizePlannerTests.cs`: the fixture's Estrid pair features C18 40 although SLD 1327 sorts first by the display key alone; a concept whose other base print is a Standard-family token features the token (the Mechtitan shape); a concept with only a reversible print features it
- [x] 2.4 `CatalogSeedRefreshCommand.cs`: count Oracle IDs through `OracleId`. Test in `CatalogSeedRefreshCommandTests.cs`: a local card file holding the fixture keeps all three rows in the seed, and the manifest counts 3 prints and 2 Oracle IDs
- [x] 2.5 PostgreSQL import test in `CatalogImportPostgreSqlTests.cs`: a local snapshot of the fixture stores the three prints with no skips, ECL 350 linked to Overgrown Tomb's Oracle concept, and Estrid's concept featuring C18 40 with its name and payload
- [x] 2.6 `staple-coverage.mjs`: `loadUniverse` and `loadDeckCards` skip `reversible_card` prints (design Decision 4), with a test in `staple-coverage.test.mjs`; correct the "as the import does" doc comment in `CatalogSeedReader.cs`
- [x] 2.7 Task-group review; `pnpm check:naming`. No material findings; three minor taken (design Review Record)

## 3. Seed (Review Tier T1)

- [x] 3.1 Copy the cached bulk file into a scratch directory under its own name and set the copy's modification time to `2026-11-27T10:06:22Z` in UTC (`TZ=UTC touch -t 202611271006.22 <copy>`; design Decision 5)
- [x] 3.2 With the code change, regenerate from that copy into a scratch directory (with `--update-symbology-copy` if `symbology_seed.json` changed), confirm the manifest's `source_download_uri` and `source_updated_at` (`2026-11-27T10:06:22Z`), confirm the decoded card rows equal the old rows plus exactly the 92 reversible rows with every common row byte-equal, and copy the files over `src/catalog-seed/mtg`. Compare every Oracle concept's featured print ID between the old and new bundles with a temporary, uncommitted test over `CatalogSeedImportTests`' import path; they must be equal. Record the manifest, the card-file SHA-256, and the comparison in the design
- [x] 3.3 Update the set literals in `CatalogSourcePreparerTests.cs` and `CatalogSetResolverTests.cs`; add to `CatalogSeedImportTests.cs` a check that the committed seed holds ECL 350 under Overgrown Tomb's Oracle ID and that no featured print is `reversible_card`
- [x] 3.4 Regenerate the rules support manifest (`GRIMOIRE_SUPPORT_MANIFEST_WRITE=1`, `SupportManifestTests`); confirm the summary shows no changed rows and the diff touches only the header
- [x] 3.5 Rules coverage Seed Refresh (`scripts/rules-coverage/README.md`): `pin`, `deck-reseed`, `pin`, a fresh coverage report in `grimoire-validate`, `extract`, `deck-support`, `pin --coverage` with the descriptive fields, `rank`, `deck`, `check`. Confirm the staple ranking and deck milestones are unchanged apart from the input digests they record, and the capability version is unchanged
- [x] 3.6 Task-group review; `pnpm check:naming`. No material findings; two minor taken (design Review Record)

## 4. Acceptance

- [x] 4.1 `pnpm validate`, `pnpm check:naming`, `pnpm check:write-set --change keep-reversible-card-prints`, and `pnpm exec openspec validate keep-reversible-card-prints --strict` pass; record them in the design
- [x] 4.2 Independent implementation review until no material findings remain, recorded in the design. One round, no material findings
- [x] 4.3 After the orchestrator merges into `main`, archive with spec sync
