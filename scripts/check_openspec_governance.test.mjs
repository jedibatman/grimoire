import assert from "node:assert/strict";
import { createHash } from "node:crypto";
import {
  chmodSync,
  existsSync,
  mkdirSync,
  mkdtempSync,
  renameSync,
  rmSync,
  symlinkSync,
  unlinkSync,
  writeFileSync,
} from "node:fs";
import { tmpdir } from "node:os";
import path from "node:path";
import { spawnSync } from "node:child_process";
import test from "node:test";

import {
  CANONICAL_RETIRED_PLANNING_ENTRIES,
  assertPackageManager,
  checkRetiredPlanningFreeze,
  parseManifest,
  resolveLocalOpenSpec,
  runGovernanceCheck,
} from "./check_openspec_governance.mjs";

const MANIFEST_PATH = "openspec/legacy-planning-manifest.sha256";
const EXPECTED_PNPM_ENV = Object.freeze({
  npm_config_user_agent: "pnpm/10.17.1 npm/? node/v24.0.0 darwin arm64",
});

const CATALOG_ENTRY = CANONICAL_RETIRED_PLANNING_ENTRIES.find(
  (entry) => entry.path === "docs/catalog-source-roadmap.md",
);

// This one small canonical blob is intentionally self-contained so the tests still
// prove an unchanged file passes after the documentation-curation change deletes
// the retired planning corpus from the working tree.
const CATALOG_SOURCE_ROADMAP = `# Catalog Source Roadmap

Grimoire keeps Scryfall as the active Magic: The Gathering source while the
product is still validating market fit. The current goal is to avoid future
source lock-in without paying the migration cost too early.

## Current stance

- Scryfall remains the active MTG metadata and image source for bootstrap,
  sync, and local browsing.
- No direct Gatherer ingestion work is planned in the current phase.
- New catalog features should prefer normalized domain fields over downstream
  dependence on raw Scryfall payload shape.

## Roadmap

### Phase 1: Keep Scryfall, stop deepening the dependency

- Continue using Scryfall for current bootstrap, sync, and image support.
- Avoid new product features that hardcode Scryfall-specific concepts into core
  domain logic unless there is no reasonable alternative.
- Prefer normalized card and print fields when adding new metadata.

### Phase 2: Introduce provider boundaries

- Split ingestion into explicit provider roles:
  - metadata provider
  - valuation provider
  - imagery provider
- Keep Scryfall as the only concrete implementation at first, but treat it as
  one provider rather than the platform itself.
- Add source metadata to imports and imported records so Grimoire can track the
  upstream provider, dataset version, and external identifiers that produced
  the local record.
- Keep catalog readiness independent from imagery so the product can still work
  if image sourcing changes later.

### Phase 3: Prepare the non-Scryfall replacement path

- Make MTGJSON the default replacement target for card and print metadata if
  commercialization becomes real.
- Treat valuation and pricing as a separate provider concern from metadata,
  since the product value is collection analytics and aggregate value rather
  than card browsing alone.
- Treat images as supplemental rather than core to product readiness.

### Phase 4: Commercialization trigger

Begin the migration away from Scryfall only when one of these becomes true:

- Grimoire shows strong market fit and a real monetization plan.
- Scryfall usage becomes a concrete business blocker.
- Legal review says continuing with Scryfall is incompatible with the planned
  paid model.

At that point:

- move metadata to MTGJSON or another commercially acceptable source
- decide image strategy separately
- only pursue Gatherer ingestion if Wizards permission and licensing are
  secured in writing

### Phase 5: Optional official-source track

- Keep Gatherer as a future research track rather than the default roadmap.
- Revisit a Gatherer adapter only if official access becomes strategically
  important and written permission exists for automated access and any needed
  image usage.

## Implementation principles

- Keep browser and API behavior source-agnostic wherever practical.
- Preserve current Scryfall commands and workflows during the transition.
- Make missing images a supported state.
- Ensure valuation and analytics can operate without image presence.

## Why this roadmap

- Scryfall is practical for the current pre-market-fit stage.
- MTGJSON is the leading candidate for a paid-product metadata path.
- Gatherer is technically interesting but remains legally risky enough that it
  should stay permission-gated unless commercialization justifies the work.
`;

function sha256(contents) {
  return createHash("sha256").update(contents).digest("hex");
}

function fullPath(root, repoPath) {
  return path.join(root, ...repoPath.split("/"));
}

function writeRepoFile(root, repoPath, contents, options) {
  const destination = fullPath(root, repoPath);
  mkdirSync(path.dirname(destination), { recursive: true });
  writeFileSync(destination, contents, options);
  return destination;
}

function canonicalManifest(entries = CANONICAL_RETIRED_PLANNING_ENTRIES) {
  return `${entries.map(({ hash, path: repoPath }) => `${hash}  ${repoPath}`).join("\n")}\n`;
}

function git(root, ...args) {
  const result = spawnSync("git", args, {
    cwd: root,
    encoding: "utf8",
  });
  assert.equal(
    result.status,
    0,
    `git ${args.join(" ")} failed: ${result.stderr || result.error?.message || "unknown error"}`,
  );
  return result;
}

function makeRepo(t, { manifest = true } = {}) {
  const root = mkdtempSync(path.join(tmpdir(), "grimoire-openspec-governance-"));
  t.after(() => rmSync(root, { recursive: true, force: true }));
  git(root, "init", "-q");
  if (manifest) {
    writeRepoFile(root, MANIFEST_PATH, canonicalManifest());
  }
  return root;
}

function writeProjectPackage(root, overrides = {}) {
  const packageJson = {
    name: "governance-fixture",
    private: true,
    packageManager: "pnpm@10.17.1",
    devDependencies: { "@fission-ai/openspec": "1.4.1" },
    ...overrides,
  };
  writeRepoFile(root, "package.json", `${JSON.stringify(packageJson, null, 2)}\n`);
}

function writeLocalOpenSpec(root, metadataOverrides = {}) {
  const packageDir = fullPath(root, "node_modules/@fission-ai/openspec");
  mkdirSync(path.join(packageDir, "bin"), { recursive: true });
  writeFileSync(
    path.join(packageDir, "package.json"),
    `${JSON.stringify({
      name: "@fission-ai/openspec",
      version: "1.4.1",
      type: "module",
      bin: { openspec: "bin/openspec.js" },
      ...metadataOverrides,
    })}\n`,
  );
  writeFileSync(path.join(packageDir, "bin", "openspec.js"), "export {};\n");
}

function makeRunnableRepo(t) {
  const root = makeRepo(t, { manifest: false });
  writeProjectPackage(root);
  writeLocalOpenSpec(root);
  return root;
}

function successfulResult(stdout = "") {
  return { error: undefined, status: 0, stdout, stderr: "" };
}

function validationSpawn(calls, { changesStatus = 0, specsStatus = 0 } = {}) {
  return (command, args) => {
    if (command === "git") {
      calls.push("git");
      return successfulResult("");
    }
    if (command === process.execPath && args.includes("--changes")) {
      calls.push("changes");
      return { ...successfulResult(), status: changesStatus };
    }
    if (command === process.execPath && args.includes("--specs")) {
      calls.push("specs");
      return { ...successfulResult(), status: specsStatus };
    }
    assert.fail(`unexpected process: ${command} ${args.join(" ")}`);
  };
}

assert.equal(sha256(CATALOG_SOURCE_ROADMAP), CATALOG_ENTRY.hash);

test("a canonical manifest with deleted retired planning files passes", (t) => {
  const root = makeRepo(t);
  assert.doesNotThrow(() => checkRetiredPlanningFreeze(root));
});

test("a canonical manifest with an unchanged retired planning file passes", (t) => {
  const root = makeRepo(t);
  writeRepoFile(root, CATALOG_ENTRY.path, CATALOG_SOURCE_ROADMAP);
  assert.doesNotThrow(() => checkRetiredPlanningFreeze(root));
});

test("manifest entry order is not authoritative", (t) => {
  const root = makeRepo(t, { manifest: false });
  writeRepoFile(root, MANIFEST_PATH, canonicalManifest([...CANONICAL_RETIRED_PLANNING_ENTRIES].reverse()));
  assert.doesNotThrow(() => checkRetiredPlanningFreeze(root));
});

test("unsafe manifest grammar is rejected consistently", async (t) => {
  const hash = "0".repeat(64);
  const cases = [
    ["empty path", `${hash}  \n`],
    ["uppercase hash", `${"A".repeat(64)}  docs/file.md\n`],
    ["one separator space", `${hash} docs/file.md\n`],
    ["tab separator", `${hash}\tdocs/file.md\n`],
    ["POSIX absolute", `${hash}  /docs/file.md\n`],
    ["drive absolute", `${hash}  C:/docs/file.md\n`],
    ["drive relative", `${hash}  C:docs/file.md\n`],
    ["UNC absolute", `${hash}  //server/share/file.md\n`],
    ["Windows separators", `${hash}  docs\\planning\\file.md\n`],
    ["empty segment", `${hash}  docs//file.md\n`],
    ["dot segment", `${hash}  docs/./file.md\n`],
    ["traversal segment", `${hash}  docs/../file.md\n`],
    ["trailing segment", `${hash}  docs/file.md/\n`],
    ["NUL", `${hash}  docs/file\0.md\n`],
    ["CRLF", `${hash}  docs/file.md\r\n`],
    ["blank line", `${hash}  docs/file.md\n\n`],
  ];

  for (const [name, contents] of cases) {
    await t.test(name, () => {
      assert.throws(() => parseManifest(contents), /retired planning manifest/);
    });
  }
});

test("duplicate manifest paths are rejected", () => {
  const line = `${CATALOG_ENTRY.hash}  ${CATALOG_ENTRY.path}`;
  assert.throws(
    () => parseManifest(`${line}\n${line}\n`),
    /duplicate path/,
  );
});

test("manifest semantic attacks cannot redefine the permanent baseline", async (t) => {
  const changedContent = `${CATALOG_SOURCE_ROADMAP}\ncoordinated rewrite\n`;
  const cases = [
    ["missing entry", CANONICAL_RETIRED_PLANNING_ENTRIES.slice(1)],
    [
      "extra entry",
      [...CANONICAL_RETIRED_PLANNING_ENTRIES, { hash: "0".repeat(64), path: "notes/extra.md" }],
    ],
    [
      "changed hash",
      CANONICAL_RETIRED_PLANNING_ENTRIES.map((entry) => (
        entry.path === CATALOG_ENTRY.path ? { ...entry, hash: "0".repeat(64) } : entry
      )),
    ],
    [
      "renamed path",
      CANONICAL_RETIRED_PLANNING_ENTRIES.map((entry) => (
        entry.path === CATALOG_ENTRY.path ? { ...entry, path: "notes/catalog-roadmap.md" } : entry
      )),
    ],
    [
      "coordinated file and hash rewrite",
      CANONICAL_RETIRED_PLANNING_ENTRIES.map((entry) => (
        entry.path === CATALOG_ENTRY.path ? { ...entry, hash: sha256(changedContent) } : entry
      )),
      changedContent,
    ],
  ];

  for (const [name, entries, replacement] of cases) {
    await t.test(name, (subtest) => {
      const root = makeRepo(subtest, { manifest: false });
      writeRepoFile(root, MANIFEST_PATH, canonicalManifest(entries));
      if (replacement) writeRepoFile(root, CATALOG_ENTRY.path, replacement);
      assert.throws(() => checkRetiredPlanningFreeze(root), /retired planning manifest/);
    });
  }
});

test("a modified canonical file fails while the manifest is present", (t) => {
  const root = makeRepo(t);
  writeRepoFile(root, CATALOG_ENTRY.path, `${CATALOG_SOURCE_ROADMAP}\nmodified\n`);
  assert.throws(() => checkRetiredPlanningFreeze(root), /retired planning file was modified/);
});

test("new regular files and symlinks under docs/planning are forbidden", async (t) => {
  await t.test("regular file", (subtest) => {
    const root = makeRepo(subtest);
    writeRepoFile(root, "docs/planning/new-plan.md", "new authority\n");
    assert.throws(() => checkRetiredPlanningFreeze(root), /new retired planning path/);
  });

  await t.test("symlink", (subtest) => {
    const root = makeRepo(subtest);
    writeRepoFile(root, "symlink-target.md", "new authority\n");
    mkdirSync(fullPath(root, "docs/planning"), { recursive: true });
    symlinkSync("../../symlink-target.md", fullPath(root, "docs/planning/new-plan.md"));
    assert.throws(() => checkRetiredPlanningFreeze(root), /new retired planning path/);
  });
});

test("manifest, canonical file, and planning-root symlinks are forbidden", async (t) => {
  await t.test("manifest symlink", (subtest) => {
    const root = makeRepo(subtest, { manifest: false });
    writeRepoFile(root, "openspec/manifest-target.sha256", canonicalManifest());
    symlinkSync("manifest-target.sha256", fullPath(root, MANIFEST_PATH));
    assert.throws(() => checkRetiredPlanningFreeze(root), /manifest must be a regular file/);
  });

  await t.test("canonical file symlink", (subtest) => {
    const root = makeRepo(subtest);
    const target = writeRepoFile(root, "catalog-target.md", CATALOG_SOURCE_ROADMAP);
    mkdirSync(path.dirname(fullPath(root, CATALOG_ENTRY.path)), { recursive: true });
    symlinkSync(target, fullPath(root, CATALOG_ENTRY.path));
    assert.throws(() => checkRetiredPlanningFreeze(root), /retired planning path must be a regular file/);
  });

  await t.test("planning-root symlink", (subtest) => {
    const root = makeRepo(subtest);
    mkdirSync(fullPath(root, "docs/planning-target"), { recursive: true });
    symlinkSync("planning-target", fullPath(root, "docs/planning"));
    assert.throws(() => checkRetiredPlanningFreeze(root), /planning root must be a real directory/);
  });
});

test("a symlinked ancestor of a canonical retired planning file is forbidden", (t) => {
  const root = makeRepo(t);
  writeRepoFile(root, "linked-docs/catalog-source-roadmap.md", CATALOG_SOURCE_ROADMAP);
  symlinkSync("linked-docs", fullPath(root, "docs"));

  assert.throws(
    () => checkRetiredPlanningFreeze(root),
    /retired planning path contains a symlink/,
  );
});

test("staged and untracked exact-content moves are detected outside the root", async (t) => {
  await t.test("staged rename with spaces", (subtest) => {
    const root = makeRepo(subtest);
    const source = writeRepoFile(root, CATALOG_ENTRY.path, CATALOG_SOURCE_ROADMAP);
    git(root, "add", MANIFEST_PATH, CATALOG_ENTRY.path);
    const destination = fullPath(root, "archive/staged retired planning roadmap.md");
    mkdirSync(path.dirname(destination), { recursive: true });
    renameSync(source, destination);
    git(root, "add", "-A");
    assert.throws(() => checkRetiredPlanningFreeze(root), /retired planning content was copied or renamed/);
  });

  await t.test("untracked copy with spaces", (subtest) => {
    const root = makeRepo(subtest);
    writeRepoFile(root, CATALOG_ENTRY.path, CATALOG_SOURCE_ROADMAP);
    writeRepoFile(root, "scratch/untracked retired planning roadmap.md", CATALOG_SOURCE_ROADMAP);
    assert.throws(() => checkRetiredPlanningFreeze(root), /retired planning content was copied or renamed/);
  });
});

test("a staged exact-content blob remains forbidden after its worktree copy changes", (t) => {
  const root = makeRepo(t);
  const destination = "archive/staged retired planning roadmap.md";
  writeRepoFile(root, destination, CATALOG_SOURCE_ROADMAP);
  git(root, "add", destination);
  writeRepoFile(root, destination, "different worktree content\n");

  assert.throws(
    () => checkRetiredPlanningFreeze(root),
    /retired planning content was copied or renamed/,
  );
});

test("a staged canonical mutation fails even when the worktree is restored", (t) => {
  const root = makeRepo(t);
  writeRepoFile(root, CATALOG_ENTRY.path, CATALOG_SOURCE_ROADMAP);
  git(root, "add", CATALOG_ENTRY.path);
  writeRepoFile(root, CATALOG_ENTRY.path, `${CATALOG_SOURCE_ROADMAP}\nmodified in index\n`);
  git(root, "add", CATALOG_ENTRY.path);
  writeRepoFile(root, CATALOG_ENTRY.path, CATALOG_SOURCE_ROADMAP);

  assert.throws(
    () => checkRetiredPlanningFreeze(root),
    /cached retired planning path differs from the permanent baseline/,
  );
});

test("Git candidate enumeration failure is fatal", (t) => {
  const root = makeRepo(t);
  const spawn = () => ({ status: 128, stdout: "", stderr: "not a Git repository" });
  assert.throws(
    () => checkRetiredPlanningFreeze(root, { spawn }),
    /Git candidate enumeration failed/,
  );
});

test("invalid UTF-8 Git candidate output fails closed", (t) => {
  const root = makeRepo(t);
  const spawn = () => successfulResult(Buffer.from([0xff, 0x00]));

  assert.throws(
    () => checkRetiredPlanningFreeze(root, { spawn }),
    /Git candidate path is not valid UTF-8/,
  );
});

test("zero-exception mode passes only with an absent manifest and planning root", (t) => {
  const root = makeRepo(t, { manifest: false });
  assert.doesNotThrow(() => checkRetiredPlanningFreeze(root));
});

test("zero-exception mode rejects every surviving canonical path", async (t) => {
  for (const entry of CANONICAL_RETIRED_PLANNING_ENTRIES) {
    await t.test(entry.path, (subtest) => {
      const root = makeRepo(subtest, { manifest: false });
      writeRepoFile(root, entry.path, "surviving retired planning path\n");
      assert.throws(() => checkRetiredPlanningFreeze(root), /zero-exception mode forbids canonical path/);
    });
  }
});

test("manifest deletion cannot bypass planning-root or content enforcement", async (t) => {
  await t.test("empty planning root", (subtest) => {
    const root = makeRepo(subtest, { manifest: false });
    mkdirSync(fullPath(root, "docs/planning"), { recursive: true });
    assert.throws(() => checkRetiredPlanningFreeze(root), /planning root itself to be absent/);
  });

  await t.test("planning-root symlink", (subtest) => {
    const root = makeRepo(subtest, { manifest: false });
    mkdirSync(fullPath(root, "docs/elsewhere"), { recursive: true });
    symlinkSync("elsewhere", fullPath(root, "docs/planning"));
    assert.throws(() => checkRetiredPlanningFreeze(root), /planning root itself to be absent/);
  });

  await t.test("matching untracked content", (subtest) => {
    const root = makeRepo(subtest, { manifest: false });
    writeRepoFile(root, "notes/reintroduced roadmap.md", CATALOG_SOURCE_ROADMAP);
    assert.throws(() => checkRetiredPlanningFreeze(root), /retired planning content was copied or renamed/);
  });
});

test("ignored untracked copies are outside the repository contract until cached", (t) => {
  const root = makeRepo(t, { manifest: false });
  writeRepoFile(root, ".gitignore", "ignored/\n");
  writeRepoFile(root, "ignored/retired planning roadmap.md", CATALOG_SOURCE_ROADMAP);
  assert.doesNotThrow(() => checkRetiredPlanningFreeze(root));

  git(root, "add", "-f", "ignored/retired planning roadmap.md");
  assert.throws(() => checkRetiredPlanningFreeze(root), /retired planning content was copied or renamed/);
});

test("package-manager and dependency provenance must match exact pins", async (t) => {
  const cases = [
    ["packageManager drift", { packageManager: "pnpm@11.9.0" }, EXPECTED_PNPM_ENV],
    [
      "OpenSpec dependency range",
      { devDependencies: { "@fission-ai/openspec": "^1.4.1" } },
      EXPECTED_PNPM_ENV,
    ],
    ["pnpm user-agent drift", {}, { npm_config_user_agent: "pnpm/11.9.0 node/v24.0.0" }],
    ["pnpm prerelease suffix drift", {}, { npm_config_user_agent: "pnpm/10.17.1-rc.1 node/v24.0.0" }],
    ["pnpm build suffix drift", {}, { npm_config_user_agent: "pnpm/10.17.1+local node/v24.0.0" }],
    ["missing package-script user agent", {}, {}],
  ];

  for (const [name, overrides, env] of cases) {
    await t.test(name, (subtest) => {
      const root = makeRepo(subtest, { manifest: false });
      writeProjectPackage(root, overrides);
      assert.throws(() => assertPackageManager(root, env));
    });
  }
});

test("a matching global CLI cannot mask a missing local package", (t) => {
  const root = makeRepo(t, { manifest: false });
  writeProjectPackage(root);
  const marker = fullPath(root, "global-openspec-ran");
  const globalBinDir = fullPath(root, "global-bin");
  mkdirSync(globalBinDir, { recursive: true });
  const globalBin = path.join(globalBinDir, "openspec");
  writeFileSync(globalBin, `#!/bin/sh\nprintf ran > ${JSON.stringify(marker)}\n`);
  chmodSync(globalBin, 0o755);

  let spawnCalls = 0;
  const env = {
    ...EXPECTED_PNPM_ENV,
    PATH: `${globalBinDir}${path.delimiter}${process.env.PATH || ""}`,
  };
  assert.throws(
    () => runGovernanceCheck(root, {
      env,
      spawn: () => {
        spawnCalls += 1;
        return successfulResult();
      },
    }),
    /repository-local .* package metadata is missing or invalid/,
  );
  assert.equal(spawnCalls, 0);
  assert.equal(existsSync(marker), false);
});

test("local OpenSpec metadata and JavaScript bin are both provenance boundaries", async (t) => {
  await t.test("version drift", (subtest) => {
    const root = makeRepo(subtest, { manifest: false });
    writeLocalOpenSpec(root, { version: "1.5.0" });
    assert.throws(() => resolveLocalOpenSpec(root), /must be exactly 1\.4\.1/);
  });

  await t.test("missing declared bin", (subtest) => {
    const root = makeRepo(subtest, { manifest: false });
    writeLocalOpenSpec(root);
    unlinkSync(fullPath(root, "node_modules/@fission-ai/openspec/bin/openspec.js"));
    assert.throws(() => resolveLocalOpenSpec(root), /bin is missing or invalid/);
  });

  await t.test("non-JavaScript declared bin", (subtest) => {
    const root = makeRepo(subtest, { manifest: false });
    writeLocalOpenSpec(root, { bin: { openspec: "bin/openspec" } });
    assert.throws(() => resolveLocalOpenSpec(root), /must declare an openspec JavaScript bin/);
  });
});

test("validation ordering stops before later phases", async (t) => {
  await t.test("package-manager failure stops before Git and OpenSpec", (subtest) => {
    const root = makeRunnableRepo(subtest);
    const calls = [];
    assert.throws(
      () => runGovernanceCheck(root, {
        env: { npm_config_user_agent: "pnpm/11.9.0" },
        spawn: validationSpawn(calls),
      }),
      /governance must run through pnpm/,
    );
    assert.deepEqual(calls, []);
  });

  await t.test("freeze failure stops before OpenSpec", (subtest) => {
    const root = makeRunnableRepo(subtest);
    mkdirSync(fullPath(root, "docs/planning"), { recursive: true });
    const calls = [];
    assert.throws(
      () => runGovernanceCheck(root, {
        env: EXPECTED_PNPM_ENV,
        spawn: validationSpawn(calls),
      }),
      /planning root itself to be absent/,
    );
    assert.deepEqual(calls, ["git"]);
  });

  await t.test("active-change failure stops before main specs", (subtest) => {
    const root = makeRunnableRepo(subtest);
    const calls = [];
    assert.throws(
      () => runGovernanceCheck(root, {
        env: EXPECTED_PNPM_ENV,
        spawn: validationSpawn(calls, { changesStatus: 1 }),
      }),
      /OpenSpec validate --changes .* failed/,
    );
    assert.deepEqual(calls, ["git", "changes"]);
  });

  await t.test("main-spec failure follows successful change validation", (subtest) => {
    const root = makeRunnableRepo(subtest);
    const calls = [];
    assert.throws(
      () => runGovernanceCheck(root, {
        env: EXPECTED_PNPM_ENV,
        spawn: validationSpawn(calls, { specsStatus: 1 }),
      }),
      /OpenSpec validate --specs .* failed/,
    );
    assert.deepEqual(calls, ["git", "changes", "specs"]);
  });
});

test("successful strict change and empty-main-spec validations complete", (t) => {
  const root = makeRunnableRepo(t);
  const calls = [];
  assert.doesNotThrow(() => runGovernanceCheck(root, {
    env: EXPECTED_PNPM_ENV,
    spawn: validationSpawn(calls),
  }));
  assert.deepEqual(calls, ["git", "changes", "specs"]);
});

test("write sets are checked after strict validation", async (t) => {
  const building = (owned) => `${JSON.stringify({ phase: "building", owned })}\n`;

  await t.test("changes without write sets pass", (subtest) => {
    const root = makeRunnableRepo(subtest);
    writeRepoFile(root, "openspec/changes/a/proposal.md", "# A\n");
    assert.doesNotThrow(() => runGovernanceCheck(root, {
      env: EXPECTED_PNPM_ENV,
      spawn: validationSpawn([]),
    }));
  });

  await t.test("overlapping building write sets fail after both validations", (subtest) => {
    const root = makeRunnableRepo(subtest);
    writeRepoFile(root, "openspec/changes/a/write-set.json", building(["src/**"]));
    writeRepoFile(root, "openspec/changes/b/write-set.json", building(["src/b.ts"]));
    const calls = [];
    assert.throws(
      () => runGovernanceCheck(root, { env: EXPECTED_PNPM_ENV, spawn: validationSpawn(calls) }),
      (error) => {
        assert.equal(error.name, "GovernanceError");
        assert.match(error.message, /a owns "src\/\*\*" and b owns "src\/b\.ts"/);
        return true;
      },
    );
    assert.deepEqual(calls, ["git", "changes", "specs"]);
  });

  await t.test("a malformed write set fails with its repository path", (subtest) => {
    const root = makeRunnableRepo(subtest);
    writeRepoFile(root, "openspec/changes/a/write-set.json", `${JSON.stringify({ phase: "done", owned: [] })}\n`);
    assert.throws(
      () => runGovernanceCheck(root, { env: EXPECTED_PNPM_ENV, spawn: validationSpawn([]) }),
      /openspec\/changes\/a\/write-set\.json has an unknown phase "done"/,
    );
  });
});
