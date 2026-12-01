import { createHash } from "node:crypto";
import {
  lstatSync,
  readFileSync,
  realpathSync,
} from "node:fs";
import path from "node:path";
import { spawnSync } from "node:child_process";
import { pathToFileURL } from "node:url";
import { checkActiveWriteSets, WriteSetError } from "./openspec_write_sets.mjs";

const EXPECTED_PNPM = "10.17.1";
const EXPECTED_OPENSPEC = "1.4.1";
const MANIFEST_PATH = "openspec/legacy-planning-manifest.sha256";
const PLANNING_ROOT = "docs/planning";

export const CANONICAL_RETIRED_PLANNING_ENTRIES = Object.freeze([
  Object.freeze({
    hash: "7d41d111da35bffe1e9486def7f6841c907e04e837576b14ecb7dafeb92f5df9",
    path: ".artifacts/browser/2026-04-02T14-27-26-618Z-session/t03-browser-timeline.json",
    size: 4650,
  }),
  Object.freeze({
    hash: "18db5e1368a0fbc83269c381f8c3880fd408e3703617e942438416abc6cb9308",
    path: "docs/catalog-source-roadmap.md",
    size: 3325,
  }),
  Object.freeze({
    hash: "9e0a2958fdaa28da23915425d3bac5cd0a8ea5b8f21ff5cf0aea1545da41c570",
    path: "docs/planning/commander-capability-coverage/owner-plan.md",
    size: 449095,
  }),
  Object.freeze({
    hash: "c17eb99d775d894d32614bd621cbd55cff8515b1ef9db199f95cc3d2cb996dc0",
    path: "docs/planning/commander-capability-coverage/selected-deck-baseline-2026-06-03.md",
    size: 3526,
  }),
  Object.freeze({
    hash: "683888132db426d175722393e7bb05c151d6bea2fc9004b3a176b87c3cf5f50f",
    path: "docs/planning/deck-import-bulk-edit/owner-plan.md",
    size: 43278,
  }),
  Object.freeze({
    hash: "dd75a230d3e7938ae8618031c5a85bdf3e979a7140714cb4cdbb3c30411904f5",
    path: "docs/planning/deck-playtester/owner-plan.md",
    size: 89006,
  }),
  Object.freeze({
    hash: "1d64bd01b52d7c62c8a29b06b948ec7158cee21105be62f670805ceee5847104",
    path: "docs/planning/full-scryfall-catalog/owner-plan.md",
    size: 40584,
  }),
  Object.freeze({
    hash: "37e80774fc3c3b5e1a2184051a3bb5bd077e27fc82617926106c93cd5c0976e2",
    path: "docs/planning/mtg-rules-engine/owner-plan.md",
    size: 36611,
  }),
]);

const CANONICAL_BY_PATH = new Map(
  CANONICAL_RETIRED_PLANNING_ENTRIES.map((entry) => [entry.path, entry.hash]),
);
const CANONICAL_HASHES = new Set(
  CANONICAL_RETIRED_PLANNING_ENTRIES.map((entry) => entry.hash),
);
const CANONICAL_SIZES = new Set(
  CANONICAL_RETIRED_PLANNING_ENTRIES.map((entry) => entry.size),
);

class GovernanceError extends Error {
  constructor(message) {
    super(message);
    this.name = "GovernanceError";
  }
}

function fail(message) {
  throw new GovernanceError(message);
}

function relativeDiagnostic(repoPath) {
  return JSON.stringify(repoPath);
}

function lstatIfPresent(filePath) {
  try {
    return lstatSync(filePath);
  } catch (error) {
    if (error?.code === "ENOENT") return undefined;
    throw error;
  }
}

function hashFile(filePath) {
  return createHash("sha256").update(readFileSync(filePath)).digest("hex");
}

function assertNoSymlinkComponents(root, repoPath) {
  let current = root;
  const segments = repoPath.split("/");
  for (const [index, segment] of segments.entries()) {
    current = path.join(current, segment);
    const stat = lstatIfPresent(current);
    if (!stat) return false;
    if (stat.isSymbolicLink()) {
      fail(`retired planning path contains a symlink: ${relativeDiagnostic(repoPath)}`);
    }
    if (index < segments.length - 1 && !stat.isDirectory()) {
      fail(`retired planning path has a non-directory ancestor: ${relativeDiagnostic(repoPath)}`);
    }
  }
  return true;
}

export function assertSafeManifestPath(repoPath) {
  if (typeof repoPath !== "string" || repoPath.length === 0) {
    fail("retired planning manifest contains an empty path");
  }
  if (repoPath.includes("\0") || repoPath.includes("\\")) {
    fail(`retired planning manifest contains an unsafe path: ${relativeDiagnostic(repoPath)}`);
  }
  if (
    repoPath.startsWith("/")
    || repoPath.startsWith("//")
    || /^[A-Za-z]:/.test(repoPath)
  ) {
    fail(`retired planning manifest contains an absolute path: ${relativeDiagnostic(repoPath)}`);
  }

  const segments = repoPath.split("/");
  if (
    segments.some((segment) => segment === "" || segment === "." || segment === "..")
    || path.posix.normalize(repoPath) !== repoPath
  ) {
    fail(`retired planning manifest contains a non-canonical path: ${relativeDiagnostic(repoPath)}`);
  }
}

export function parseManifest(contents) {
  const lines = contents.endsWith("\n")
    ? contents.slice(0, -1).split("\n")
    : contents.split("\n");

  if (lines.length === 0 || (lines.length === 1 && lines[0] === "")) {
    fail("retired planning manifest is empty");
  }

  const entries = [];
  const seenPaths = new Set();
  for (const line of lines) {
    const match = /^([0-9a-f]{64})  ([^\r\n]+)$/.exec(line);
    if (!match) {
      fail("retired planning manifest must use lowercase SHA-256, two spaces, and a POSIX path");
    }

    const [, hash, repoPath] = match;
    assertSafeManifestPath(repoPath);
    if (seenPaths.has(repoPath)) {
      fail(`retired planning manifest contains a duplicate path: ${relativeDiagnostic(repoPath)}`);
    }
    seenPaths.add(repoPath);
    entries.push({ hash, path: repoPath });
  }

  return entries;
}

function assertCanonicalManifest(entries) {
  if (entries.length !== CANONICAL_RETIRED_PLANNING_ENTRIES.length) {
    fail("retired planning manifest does not contain the exact canonical eight entries");
  }

  for (const entry of entries) {
    if (CANONICAL_BY_PATH.get(entry.path) !== entry.hash) {
      fail(
        `retired planning manifest differs from the permanent baseline at ${relativeDiagnostic(entry.path)}`,
      );
    }
  }
}

function assertRegularFile(root, repoPath, expectedHash) {
  const fullPath = path.join(root, ...repoPath.split("/"));
  const initialStat = lstatIfPresent(fullPath);
  if (!initialStat) return false;
  if (!initialStat.isFile() || initialStat.isSymbolicLink()) {
    fail(`retired planning path must be a regular file: ${relativeDiagnostic(repoPath)}`);
  }
  assertNoSymlinkComponents(root, repoPath);
  const stat = lstatSync(fullPath);
  if (!stat.isFile() || stat.isSymbolicLink()) {
    fail(`retired planning path must be a regular file: ${relativeDiagnostic(repoPath)}`);
  }
  const actualHash = hashFile(fullPath);
  if (actualHash !== expectedHash) {
    fail(`retired planning file was modified: ${relativeDiagnostic(repoPath)}`);
  }
  return true;
}

function runGit(root, args, spawn, options = {}) {
  const result = spawn(
    "git",
    args,
    {
      cwd: root,
      maxBuffer: 16 * 1024 * 1024,
      ...options,
    },
  );

  if (result.error || result.status !== 0) {
    const detail = result.error?.message || String(result.stderr || "").trim() || "unknown error";
    fail(`Git candidate enumeration failed: ${detail}`);
  }

  return result.stdout;
}

function decodeGitPath(buffer) {
  const decoded = buffer.toString("utf8");
  if (!Buffer.from(decoded, "utf8").equals(buffer)) {
    fail("Git candidate path is not valid UTF-8");
  }
  return decoded;
}

function nulRecords(output) {
  const buffer = Buffer.isBuffer(output) ? output : Buffer.from(output || "", "utf8");
  const records = [];
  let start = 0;
  for (let index = 0; index < buffer.length; index += 1) {
    if (buffer[index] !== 0) continue;
    if (index > start) records.push(buffer.subarray(start, index));
    start = index + 1;
  }
  if (start !== buffer.length) {
    fail("Git candidate enumeration did not end with a NUL delimiter");
  }
  return records;
}

export function enumerateGitCandidates(root, spawn = spawnSync) {
  const candidates = new Map();
  const output = runGit(
    root,
    ["ls-files", "-z", "--stage", "--cached", "--others", "--exclude-standard", "--", "."],
    spawn,
  );
  for (const record of nulRecords(output)) {
    const tabIndex = record.indexOf(9);
    const metadata = tabIndex < 0 ? "" : record.subarray(0, tabIndex).toString("ascii");
    const match = /^([0-7]{6}) ([0-9a-f]{40,64}) ([0-3])$/.exec(metadata);
    const pathBytes = match ? record.subarray(tabIndex + 1) : record;
    const repoPath = decodeGitPath(pathBytes);
    const candidate = candidates.get(repoPath) || { indexEntries: [], path: repoPath, untracked: false };
    if (match) {
      candidate.indexEntries.push({ mode: match[1], oid: match[2] });
    } else {
      candidate.untracked = true;
    }
    candidates.set(repoPath, candidate);
  }

  return [...candidates.values()];
}

function hashIndexBlob(root, oid, spawn) {
  const sizeOutput = runGit(root, ["cat-file", "-s", oid], spawn);
  const size = Number.parseInt(String(sizeOutput).trim(), 10);
  if (!Number.isSafeInteger(size) || size < 0) {
    fail("Git returned an invalid cached blob size");
  }
  if (!CANONICAL_SIZES.has(size)) return undefined;

  const contents = runGit(root, ["cat-file", "blob", oid], spawn);
  const buffer = Buffer.isBuffer(contents) ? contents : Buffer.from(contents || "", "utf8");
  return createHash("sha256").update(buffer).digest("hex");
}

function assertNoReintroducedContent(root, candidates, manifestMode, spawn) {
  for (const candidate of candidates) {
    const { path: repoPath } = candidate;
    const canonicalHash = CANONICAL_BY_PATH.get(repoPath);
    if (canonicalHash) {
      if (!manifestMode) {
        fail(`zero-exception mode forbids cached or untracked canonical path ${relativeDiagnostic(repoPath)}`);
      }
      for (const indexEntry of candidate.indexEntries) {
        if (!indexEntry.mode.startsWith("100") || hashIndexBlob(root, indexEntry.oid, spawn) !== canonicalHash) {
          fail(`cached retired planning path differs from the permanent baseline: ${relativeDiagnostic(repoPath)}`);
        }
      }
      continue;
    }

    if (repoPath.startsWith(`${PLANNING_ROOT}/`)) {
      fail(`new retired planning path is forbidden: ${relativeDiagnostic(repoPath)}`);
    }

    for (const indexEntry of candidate.indexEntries) {
      if (
        indexEntry.mode.startsWith("100")
        && CANONICAL_HASHES.has(hashIndexBlob(root, indexEntry.oid, spawn))
      ) {
        fail(`retired planning content was copied or renamed to ${relativeDiagnostic(repoPath)}`);
      }
    }

    const fullPath = path.join(root, ...repoPath.split("/"));
    const stat = lstatIfPresent(fullPath);
    if (!stat || !stat.isFile() || stat.isSymbolicLink()) continue;
    if (!CANONICAL_SIZES.has(stat.size)) continue;

    if (CANONICAL_HASHES.has(hashFile(fullPath))) {
      fail(`retired planning content was copied or renamed to ${relativeDiagnostic(repoPath)}`);
    }
  }
}

export function checkRetiredPlanningFreeze(root, { spawn = spawnSync } = {}) {
  const manifestFullPath = path.join(root, ...MANIFEST_PATH.split("/"));
  const manifestStat = lstatIfPresent(manifestFullPath);
  const candidates = enumerateGitCandidates(root, spawn);

  if (manifestStat) {
    if (!manifestStat.isFile() || manifestStat.isSymbolicLink()) {
      fail("retired planning manifest must be a regular file, not a symlink");
    }
    assertNoSymlinkComponents(root, MANIFEST_PATH);
    assertCanonicalManifest(parseManifest(readFileSync(manifestFullPath, "utf8")));

    const planningRootPath = path.join(root, ...PLANNING_ROOT.split("/"));
    const planningRootStat = lstatIfPresent(planningRootPath);
    if (planningRootStat && (!planningRootStat.isDirectory() || planningRootStat.isSymbolicLink())) {
      fail("retired planning root must be a real directory while the manifest exists");
    }
    if (planningRootStat) assertNoSymlinkComponents(root, PLANNING_ROOT);

    for (const entry of CANONICAL_RETIRED_PLANNING_ENTRIES) {
      assertRegularFile(root, entry.path, entry.hash);
    }
  } else {
    for (const entry of CANONICAL_RETIRED_PLANNING_ENTRIES) {
      const fullPath = path.join(root, ...entry.path.split("/"));
      if (lstatIfPresent(fullPath)) {
        fail(`zero-exception mode forbids canonical path ${relativeDiagnostic(entry.path)}`);
      }
    }

    const planningRoot = path.join(root, ...PLANNING_ROOT.split("/"));
    if (lstatIfPresent(planningRoot)) {
      fail("zero-exception mode requires the docs/planning root itself to be absent");
    }
  }

  assertNoReintroducedContent(root, candidates, Boolean(manifestStat), spawn);
}

export function assertPackageManager(root, env = process.env) {
  const projectPackage = JSON.parse(readFileSync(path.join(root, "package.json"), "utf8"));
  if (projectPackage.packageManager !== `pnpm@${EXPECTED_PNPM}`) {
    fail(`packageManager must be exactly pnpm@${EXPECTED_PNPM}`);
  }
  if (projectPackage.devDependencies?.["@fission-ai/openspec"] !== EXPECTED_OPENSPEC) {
    fail(`@fission-ai/openspec must be pinned exactly to ${EXPECTED_OPENSPEC}`);
  }

  const userAgent = env.npm_config_user_agent || "";
  if (!new RegExp(`^pnpm/${EXPECTED_PNPM.replaceAll(".", "\\.")}(?:\\s|$)`).test(userAgent)) {
    fail(`governance must run through pnpm ${EXPECTED_PNPM}; observed ${JSON.stringify(userAgent)}`);
  }
}

export function resolveLocalOpenSpec(root) {
  const packageDir = path.join(root, "node_modules", "@fission-ai", "openspec");
  const packageJsonPath = path.join(packageDir, "package.json");
  const packageStat = lstatIfPresent(packageJsonPath);
  if (!packageStat || !packageStat.isFile() || packageStat.isSymbolicLink()) {
    fail("repository-local @fission-ai/openspec package metadata is missing or invalid");
  }

  const metadata = JSON.parse(readFileSync(packageJsonPath, "utf8"));
  if (metadata.name !== "@fission-ai/openspec" || metadata.version !== EXPECTED_OPENSPEC) {
    fail(`repository-local OpenSpec must be exactly ${EXPECTED_OPENSPEC}`);
  }

  const declaredBin = typeof metadata.bin === "string" ? metadata.bin : metadata.bin?.openspec;
  if (typeof declaredBin !== "string" || path.extname(declaredBin) !== ".js") {
    fail("repository-local OpenSpec must declare an openspec JavaScript bin");
  }

  const realPackageDir = realpathSync(packageDir);
  const realNodeModules = realpathSync(path.join(root, "node_modules"));
  if (!realPackageDir.startsWith(`${realNodeModules}${path.sep}`)) {
    fail("repository-local OpenSpec package resolves outside node_modules");
  }
  const candidateBin = path.resolve(packageDir, declaredBin);
  const binStat = lstatIfPresent(candidateBin);
  if (!binStat || !binStat.isFile() || binStat.isSymbolicLink()) {
    fail("repository-local OpenSpec bin is missing or invalid");
  }
  const realBin = realpathSync(candidateBin);
  if (!realBin.startsWith(`${realPackageDir}${path.sep}`)) {
    fail("repository-local OpenSpec bin resolves outside its package");
  }

  return realBin;
}

function runOpenSpec(root, binPath, args, spawn = spawnSync) {
  const result = spawn(process.execPath, [binPath, ...args], {
    cwd: root,
    env: process.env,
    stdio: "inherit",
  });
  if (result.error || result.status !== 0) {
    fail(`OpenSpec ${args.join(" ")} failed`);
  }
}

export function runGovernanceCheck(
  root = process.cwd(),
  { env = process.env, spawn = spawnSync } = {},
) {
  assertPackageManager(root, env);
  const localOpenSpecBin = resolveLocalOpenSpec(root);
  checkRetiredPlanningFreeze(root, { spawn });
  runOpenSpec(root, localOpenSpecBin, ["validate", "--changes", "--strict", "--no-interactive"], spawn);
  runOpenSpec(root, localOpenSpecBin, ["validate", "--specs", "--strict", "--no-interactive"], spawn);
  try {
    checkActiveWriteSets(root);
  } catch (error) {
    if (error instanceof WriteSetError) fail(error.message);
    throw error;
  }
}

function isMainModule() {
  return process.argv[1] && import.meta.url === pathToFileURL(path.resolve(process.argv[1])).href;
}

if (isMainModule()) {
  try {
    runGovernanceCheck();
    console.log("OpenSpec governance checks passed.");
  } catch (error) {
    console.error(`OpenSpec governance check failed: ${error.message}`);
    process.exitCode = 1;
  }
}
