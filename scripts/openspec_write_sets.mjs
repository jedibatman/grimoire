// Declared change write sets: parsing, overlap between building changes, serialized claims on
// the trunk, and the branch diff check.
//
//   node scripts/openspec_write_sets.mjs claim <change>                    (pnpm change:claim)
//   node scripts/openspec_write_sets.mjs check-branch [--change <name>] [--base <ref>]
//                                                                          (pnpm check:write-set)
//
// The governance command calls checkActiveWriteSets after strict OpenSpec validation. See
// docs/development/parallel-changes.md for the flow these commands serve.
import { spawnSync } from "node:child_process";
import { randomBytes } from "node:crypto";
import {
  existsSync,
  lstatSync,
  mkdirSync,
  readdirSync,
  readFileSync,
  renameSync,
  rmSync,
  writeFileSync,
} from "node:fs";
import path from "node:path";
import { pathToFileURL } from "node:url";

/** The one trunk branch (the Repository Owner's decision, 2026-12-01). */
export const TRUNK = "main";

export const CHANGES_ROOT = "openspec/changes";
export const WRITE_SET_FILE = "write-set.json";
export const GENERATED_CONTRACTS = Object.freeze([
  "src/backend/Grimoire.Server/openapi/grimoire.json",
  "src/backend/Grimoire.Server/openapi/grimoire-public.json",
  "src/frontend/src/api/generated/schema.ts",
]);

const MEMBERS = new Set(["phase", "owned", "shared", "exclude", "eventIds"]);
const PHASES = new Set(["planned", "building"]);
const CLAIM_LOCK = "grimoire-change-claim.lock";

export class WriteSetError extends Error {
  constructor(message) {
    super(message);
    this.name = "WriteSetError";
  }
}

function fail(message) {
  throw new WriteSetError(message);
}

function quote(value) {
  return JSON.stringify(value);
}

// ---------------------------------------------------------------------------------------------
// Patterns

function escapeRegExp(text) {
  return text.replace(/[.+?^${}()|[\]\\]/g, "\\$&");
}

/**
 * Parses one path pattern: an exact path, `dir/**`, or a path whose last segment alone holds
 * one or more `*`. Throws on anything else.
 */
export function parsePattern(text, label = "pattern") {
  if (typeof text !== "string" || text.length === 0) fail(`${label} must be a non-empty string`);
  if (text.includes("\0") || text.includes("\\")) fail(`${label} is unsafe: ${quote(text)}`);
  if (text.startsWith("/") || /^[A-Za-z]:/.test(text)) fail(`${label} is absolute: ${quote(text)}`);
  const segments = text.split("/");
  if (segments.some((segment) => segment === "" || segment === "." || segment === "..")) {
    fail(`${label} is not a canonical repository path: ${quote(text)}`);
  }
  const last = segments.at(-1);
  const parents = segments.slice(0, -1);
  if (parents.some((segment) => segment.includes("*"))) {
    fail(`${label} may use * only in its last segment: ${quote(text)}`);
  }
  const dir = parents.join("/");
  if (last === "**") {
    if (parents.length === 0) fail(`${label} may not claim the whole repository: ${quote(text)}`);
    return { kind: "tree", text, dir };
  }
  if (last.includes("**")) fail(`${label} may use ** only as its whole last segment: ${quote(text)}`);
  if (last.includes("*")) {
    const pieces = last.split("*");
    return {
      kind: "glob",
      text,
      dir,
      prefix: pieces[0],
      suffix: pieces.at(-1),
      regex: new RegExp(`^${pieces.map(escapeRegExp).join("[^/]*")}$`),
    };
  }
  return { kind: "exact", text, dir };
}

function within(child, ancestor) {
  return child === ancestor || child.startsWith(`${ancestor}/`);
}

/** Whether a concrete repository path matches a parsed pattern. */
export function matchesPattern(pattern, repoPath) {
  if (pattern.kind === "exact") return repoPath === pattern.text;
  if (pattern.kind === "tree") return repoPath.startsWith(`${pattern.dir}/`);
  const slash = repoPath.lastIndexOf("/");
  const dir = slash < 0 ? "" : repoPath.slice(0, slash);
  return dir === pattern.dir && pattern.regex.test(repoPath.slice(slash + 1));
}

function globsMayMeet(a, b) {
  const prefixesMeet = a.prefix.startsWith(b.prefix) || b.prefix.startsWith(a.prefix);
  const suffixesMeet = a.suffix.endsWith(b.suffix) || b.suffix.endsWith(a.suffix);
  return prefixesMeet && suffixesMeet;
}

/**
 * Whether two patterns might match a common path. Conservative: a true answer may be a false
 * alarm, a false answer never misses an overlap.
 */
export function patternsOverlap(a, b) {
  if (a.kind === "tree" && b.kind === "tree") return within(a.dir, b.dir) || within(b.dir, a.dir);
  if (a.kind === "tree" || b.kind === "tree") {
    const [tree, other] = a.kind === "tree" ? [a, b] : [b, a];
    return other.kind === "exact" ? matchesPattern(tree, other.text) : within(other.dir, tree.dir);
  }
  if (a.kind === "exact" && b.kind === "exact") return a.text === b.text;
  if (a.kind === "exact" || b.kind === "exact") {
    const [exact, glob] = a.kind === "exact" ? [a, b] : [b, a];
    return matchesPattern(glob, exact.text);
  }
  return a.dir === b.dir && globsMayMeet(a, b);
}

/** Whether every path `inner` can match is provably matched by `container`. */
export function patternContains(container, inner) {
  if (container.kind === "exact") return inner.kind === "exact" && inner.text === container.text;
  if (container.kind === "tree") {
    return inner.kind === "exact" ? matchesPattern(container, inner.text) : within(inner.dir, container.dir);
  }
  if (inner.kind === "exact") return matchesPattern(container, inner.text);
  return inner.kind === "glob" && inner.text === container.text;
}

// ---------------------------------------------------------------------------------------------
// Write sets

function patternList(object, member, label, required) {
  if (!(member in object)) {
    if (required) fail(`${label} is missing ${quote(member)}`);
    return [];
  }
  const value = object[member];
  if (!Array.isArray(value)) fail(`${label} ${quote(member)} must be an array`);
  return value.map((entry, index) => parsePattern(entry, `${label} ${member}[${index}]`));
}

/** Parses and validates the text of one `write-set.json`. */
export function parseWriteSet(text, label = WRITE_SET_FILE) {
  let object;
  try {
    object = JSON.parse(text);
  } catch (error) {
    fail(`${label} is not valid JSON: ${error.message}`);
  }
  if (object === null || typeof object !== "object" || Array.isArray(object)) {
    fail(`${label} must be a JSON object`);
  }
  for (const key of Object.keys(object)) {
    if (!MEMBERS.has(key)) fail(`${label} has an unknown member ${quote(key)}`);
  }
  if (!PHASES.has(object.phase)) fail(`${label} has an unknown phase ${quote(object.phase)}`);

  const eventIds = [];
  if ("eventIds" in object) {
    if (!Array.isArray(object.eventIds)) fail(`${label} "eventIds" must be an array`);
    for (const range of object.eventIds) {
      const match = typeof range === "string" ? /^(\d{1,9})-(\d{1,9})$/.exec(range) : null;
      if (!match) fail(`${label} has a malformed event id range ${quote(range)}`);
      const first = Number(match[1]);
      const last = Number(match[2]);
      if (first > last) fail(`${label} has an event id range whose first id exceeds its last: ${quote(range)}`);
      eventIds.push({ text: range, first, last });
    }
  }

  return {
    phase: object.phase,
    owned: patternList(object, "owned", label, true),
    shared: patternList(object, "shared", label, false),
    exclude: patternList(object, "exclude", label, false),
    eventIds,
  };
}

/** Whether a write set declares a path: `(owned − exclude) ∪ shared`. */
export function declaresPath(writeSet, repoPath) {
  if (writeSet.shared.some((pattern) => matchesPattern(pattern, repoPath))) return true;
  return writeSet.owned.some((pattern) => matchesPattern(pattern, repoPath))
    && !writeSet.exclude.some((pattern) => matchesPattern(pattern, repoPath));
}

// ---------------------------------------------------------------------------------------------
// Delta spec requirements

// As lenient as OpenSpec's own delta parser, which applies every one of these forms at archive.
const SECTION = /^##\s+(ADDED|MODIFIED|REMOVED|RENAMED)\s+Requirements\s*$/i;
const REQUIREMENT = /^###\s*Requirement:\s*(.+?)\s*$/i;
const BULLET_REQUIREMENT = /^\s*-\s*`?###\s*Requirement:\s*(.+?)`?\s*$/i;
const RENAME = /^\s*(?:-\s*)?(?:FROM|TO):\s*`?###\s*Requirement:\s*(.+?)`?\s*$/i;

/** The requirement names a delta spec adds, modifies, removes, or renames. */
export function requirementNames(text) {
  const names = new Set();
  let section;
  for (const line of text.split(/\r?\n/)) {
    const heading = SECTION.exec(line);
    if (heading) {
      section = heading[1].toUpperCase();
      continue;
    }
    if (line.startsWith("## ")) {
      section = undefined;
      continue;
    }
    if (!section) continue;
    const requirement = REQUIREMENT.exec(line);
    if (requirement) names.add(requirement[1].replace(/\s+/g, " "));
    if (section === "REMOVED") {
      const bullet = BULLET_REQUIREMENT.exec(line);
      if (bullet) names.add(bullet[1].replace(/\s+/g, " "));
    }
    if (section === "RENAMED") {
      const rename = RENAME.exec(line);
      if (rename) names.add(rename[1].replace(/\s+/g, " "));
    }
  }
  return names;
}

// ---------------------------------------------------------------------------------------------
// Trees: the working tree, or a Git revision

/** Reads the working tree under `root`. */
export function workingTree(root) {
  const full = (repoPath) => path.join(root, ...repoPath.split("/"));
  return {
    readFile(repoPath) {
      try {
        const stat = lstatSync(full(repoPath));
        if (!stat.isFile()) return undefined;
        return readFileSync(full(repoPath), "utf8");
      } catch (error) {
        if (error?.code === "ENOENT" || error?.code === "ENOTDIR") return undefined;
        throw error;
      }
    },
    listFiles(prefix) {
      const files = [];
      const walk = (repoDir) => {
        let entries;
        try {
          entries = readdirSync(full(repoDir), { withFileTypes: true });
        } catch (error) {
          if (error?.code === "ENOENT" || error?.code === "ENOTDIR") return;
          throw error;
        }
        for (const entry of entries) {
          const child = `${repoDir}/${entry.name}`;
          if (entry.isDirectory()) walk(child);
          else if (entry.isFile()) files.push(child);
        }
      };
      walk(prefix);
      return files.sort();
    },
  };
}

function runGit(root, args, spawn, { allowFailure = false } = {}) {
  const result = spawn("git", args, { cwd: root, encoding: "utf8", maxBuffer: 64 * 1024 * 1024 });
  if (result.error || result.status !== 0) {
    if (allowFailure) return undefined;
    const detail = result.error?.message || String(result.stderr || "").trim() || "unknown error";
    fail(`git ${args.join(" ")} failed: ${detail}`);
  }
  return String(result.stdout ?? "");
}

/** Reads the tree of a Git revision. */
export function gitTree(root, revision, spawn = spawnSync) {
  return {
    readFile(repoPath) {
      return runGit(root, ["show", `${revision}:${repoPath}`], spawn, { allowFailure: true });
    },
    listFiles(prefix) {
      const output = runGit(root, ["ls-tree", "-r", "-z", "--name-only", revision, "--", prefix], spawn);
      return output.split("\0").filter(Boolean).sort();
    },
  };
}

/** Every active change in a tree with its write set (when present) and requirement claims. */
export function readActiveChanges(tree) {
  const names = new Set();
  for (const file of tree.listFiles(CHANGES_ROOT)) {
    const [name] = file.slice(CHANGES_ROOT.length + 1).split("/");
    if (name && name !== "archive" && file !== `${CHANGES_ROOT}/${name}`) names.add(name);
  }
  return [...names].sort().map((name) => readChange(tree, name));
}

function readChange(tree, name) {
  const dir = `${CHANGES_ROOT}/${name}`;
  const writeSetPath = `${dir}/${WRITE_SET_FILE}`;
  const text = tree.readFile(writeSetPath);
  return {
    name,
    writeSetPath,
    writeSet: text === undefined ? undefined : parseWriteSet(text, writeSetPath),
    requirements: readRequirements(tree, dir),
  };
}

function readRequirements(tree, dir) {
  const claims = new Map();
  const specsDir = `${dir}/specs`;
  for (const file of tree.listFiles(specsDir)) {
    if (!file.endsWith("/spec.md")) continue;
    const capability = file.slice(specsDir.length + 1, -"/spec.md".length);
    for (const requirement of requirementNames(tree.readFile(file) ?? "")) {
      claims.set(`${capability}\0${requirement}`, { capability, requirement });
    }
  }
  return claims;
}

// ---------------------------------------------------------------------------------------------
// Conflicts between building changes

function waived(owner, otherPattern) {
  return owner.writeSet.exclude.some((exclude) => patternContains(exclude, otherPattern));
}

function pathConflicts(a, b) {
  const conflicts = [];
  for (const ownedA of a.writeSet.owned) {
    for (const ownedB of b.writeSet.owned) {
      if (patternsOverlap(ownedA, ownedB) && !waived(a, ownedB) && !waived(b, ownedA)) {
        conflicts.push(`${a.name} owns ${quote(ownedA.text)} and ${b.name} owns ${quote(ownedB.text)}`);
      }
    }
  }
  for (const [owner, sharer] of [[a, b], [b, a]]) {
    for (const owned of owner.writeSet.owned) {
      for (const shared of sharer.writeSet.shared) {
        if (patternsOverlap(owned, shared) && !waived(owner, shared)) {
          conflicts.push(`${owner.name} owns ${quote(owned.text)} and ${sharer.name} shares ${quote(shared.text)}`);
        }
      }
    }
  }
  return conflicts;
}

function eventConflicts(a, b) {
  const conflicts = [];
  for (const rangeA of a.writeSet.eventIds) {
    for (const rangeB of b.writeSet.eventIds) {
      if (rangeA.first <= rangeB.last && rangeB.first <= rangeA.last) {
        conflicts.push(`${a.name} takes event ids ${rangeA.text} and ${b.name} takes ${rangeB.text}`);
      }
    }
  }
  return conflicts;
}

function requirementConflicts(a, b) {
  const conflicts = [];
  for (const [key, claim] of a.requirements) {
    if (b.requirements.has(key)) {
      conflicts.push(
        `${a.name} and ${b.name} both change requirement ${quote(claim.requirement)} in ${claim.capability}`,
      );
    }
  }
  return conflicts;
}

/** Every conflict between pairs of building changes. */
export function findConflicts(changes) {
  const building = changes.filter((change) => change.writeSet?.phase === "building");
  const conflicts = [];
  for (let i = 0; i < building.length; i += 1) {
    for (let j = i + 1; j < building.length; j += 1) {
      const [a, b] = [building[i], building[j]];
      conflicts.push(...pathConflicts(a, b), ...eventConflicts(a, b), ...requirementConflicts(a, b));
    }
  }
  return conflicts;
}

function assertNoConflicts(conflicts) {
  if (conflicts.length > 0) {
    fail(`building changes overlap:\n${conflicts.map((line) => `  - ${line}`).join("\n")}`);
  }
}

/** The governance check: every active write set is well formed and building changes are disjoint. */
export function checkActiveWriteSets(root) {
  assertNoConflicts(findConflicts(readActiveChanges(workingTree(root))));
}

// ---------------------------------------------------------------------------------------------
// Claims

function processAlive(pid) {
  if (!Number.isSafeInteger(pid) || pid <= 0) return false;
  try {
    process.kill(pid, 0);
    return true;
  } catch (error) {
    return error?.code === "EPERM";
  }
}

/**
 * Takes an exclusive lock directory, reclaiming one whose holder has ended. Returns a release
 * function.
 */
export function acquireLock(lockDir, { pid = process.pid, alive = processAlive, label = "lock" } = {}) {
  const readHolder = (dir) => {
    try {
      const holder = Number.parseInt(readFileSync(path.join(dir, "holder"), "utf8"), 10);
      return Number.isSafeInteger(holder) ? holder : undefined;
    } catch {
      return undefined;
    }
  };
  const nonce = randomBytes(8).toString("hex");
  for (let attempt = 0; attempt < 3; attempt += 1) {
    // Build the lock beside its final name and rename it into place, so no reader ever sees a
    // lock without its holder.
    const staging = `${lockDir}.${pid}.${nonce}`;
    mkdirSync(staging, { recursive: true });
    writeFileSync(path.join(staging, "holder"), `${pid}\n`);
    try {
      renameSync(staging, lockDir);
      return () => {
        if (readHolder(lockDir) === pid) rmSync(lockDir, { recursive: true, force: true });
      };
    } catch (error) {
      rmSync(staging, { recursive: true, force: true });
      if (!["EEXIST", "ENOTEMPTY", "EPERM"].includes(error?.code)) throw error;
    }
    const holder = readHolder(lockDir);
    if (holder === undefined) {
      if (!existsSync(lockDir)) continue;
      fail(`the ${label} at ${lockDir} has no readable holder; remove it if no claim is running`);
    }
    if (alive(holder)) fail(`the ${label} is held by process ${holder}`);
    // The holder has ended: move its lock aside, and put it back if it changed hands meanwhile.
    const tombstone = `${lockDir}.stale.${pid}.${nonce}`;
    try {
      renameSync(lockDir, tombstone);
    } catch (error) {
      if (error?.code === "ENOENT") continue;
      throw error;
    }
    if (readHolder(tombstone) !== holder) {
      try {
        renameSync(tombstone, lockDir);
      } catch {
        // Another claim took the lock meanwhile; leave the moved lock for it to settle.
      }
      fail(`the ${label} changed hands while it was being reclaimed; try again`);
    }
    rmSync(tombstone, { recursive: true, force: true });
  }
  fail(`could not take the ${label}`);
}

function parsePorcelain(output) {
  const records = output.split("\0").filter(Boolean);
  const paths = [];
  for (let index = 0; index < records.length; index += 1) {
    const record = records[index];
    paths.push(record.slice(3));
    // A rename or copy carries its source as the next record.
    if (record[0] === "R" || record[0] === "C") paths.push(records[++index]);
  }
  return paths;
}

/**
 * `pnpm change:claim <name>`: checks the working-tree write set of one change against every
 * other active change and commits it on the trunk only when it passes.
 */
export function claimChange(root, name, { spawn = spawnSync, trunk = TRUNK } = {}) {
  if (!/^[a-z0-9]+(?:-[a-z0-9]+)*$/.test(name ?? "")) fail("usage: pnpm change:claim <change-name>");
  const top = runGit(root, ["rev-parse", "--show-toplevel"], spawn).trim();
  const branch = runGit(root, ["symbolic-ref", "--quiet", "--short", "HEAD"], spawn, { allowFailure: true })?.trim();
  if (branch !== trunk) fail(`change:claim runs only in the checkout that has ${trunk} checked out; this one is on ${branch ?? "a detached HEAD"}`);

  const commonDir = path.resolve(top, runGit(root, ["rev-parse", "--git-common-dir"], spawn).trim());
  const release = acquireLock(path.join(commonDir, CLAIM_LOCK), { label: "change claim lock" });
  try {
    const writeSetPath = `${CHANGES_ROOT}/${name}/${WRITE_SET_FILE}`;
    const changed = parsePorcelain(runGit(top, ["status", "--porcelain=v1", "-z", "--untracked-files=all"], spawn));
    const others = changed.filter((repoPath) => repoPath !== writeSetPath);
    if (others.length > 0) {
      fail(`change:claim needs a checkout whose only change is ${writeSetPath}; also changed: ${others.join(", ")}`);
    }
    if (changed.length === 0) fail(`${writeSetPath} has no change to claim`);

    const tree = workingTree(top);
    const text = tree.readFile(writeSetPath);
    if (text === undefined) fail(`${writeSetPath} does not exist`);
    const next = parseWriteSet(text, writeSetPath);
    const committed = runGit(top, ["show", `HEAD:${writeSetPath}`], spawn, { allowFailure: true });
    if (committed !== undefined && next.phase === "planned") {
      const previous = parseWriteSet(committed, `${trunk}:${writeSetPath}`);
      if (previous.phase === "building") {
        fail(`${name} is building on ${trunk}; it stays building until it archives (narrow "owned" instead)`);
      }
    }
    assertNoConflicts(findConflicts(readActiveChanges(tree)));

    runGit(top, ["add", "--", writeSetPath], spawn);
    const message = `chore(openspec): claim ${name} (${next.phase}, ${next.owned.length} owned)`;
    runGit(top, ["-c", "commit.gpgsign=false", "commit", "--quiet", "-m", message, "--", writeSetPath], spawn);
    return message;
  } finally {
    release();
  }
}

// ---------------------------------------------------------------------------------------------
// Branch diff check

export function changeFromBranch(branch) {
  const match = /^change\/([a-z0-9]+(?:-[a-z0-9]+)*)\/[^/]+$/.exec(branch ?? "");
  return match?.[1];
}

function parseNameStatus(output) {
  const records = output.split("\0");
  const paths = [];
  for (let index = 0; index + 1 < records.length; index += 2) {
    if (records[index] === "") break;
    paths.push(records[index + 1]);
  }
  return paths;
}

/**
 * `pnpm check:write-set`: fails when the branch changes a path outside its change's declared
 * set, read from the base, or takes a requirement another building change holds there.
 */
export function checkBranch(root, { change, base = TRUNK, spawn = spawnSync } = {}) {
  let name = change;
  if (!name) {
    const branch = runGit(root, ["symbolic-ref", "--quiet", "--short", "HEAD"], spawn, { allowFailure: true })?.trim();
    name = changeFromBranch(branch);
    if (!name) {
      fail(`cannot tell this branch's change: name the branch change/<name>/<part> or pass --change <name> (branch: ${branch ?? "detached"})`);
    }
  }
  const dir = `${CHANGES_ROOT}/${name}`;
  const writeSetPath = `${dir}/${WRITE_SET_FILE}`;
  if (runGit(root, ["rev-parse", "--verify", "--quiet", `${base}^{commit}`], spawn, { allowFailure: true }) === undefined) {
    fail(`the base ${base} is not a commit in this repository; fetch it or pass --base <ref>`);
  }
  const baseTree = gitTree(root, base, spawn);
  const baseText = baseTree.readFile(writeSetPath);
  if (baseText === undefined) fail(`${name} has no ${WRITE_SET_FILE} on ${base}; claim it there first`);
  const writeSet = parseWriteSet(baseText, `${base}:${writeSetPath}`);

  const mergeBase = runGit(root, ["merge-base", base, "HEAD"], spawn).trim();
  const changed = parseNameStatus(
    runGit(root, ["diff", "--name-status", "-z", "--no-renames", mergeBase, "HEAD"], spawn),
  );
  const headText = gitTree(root, "HEAD", spawn).readFile(writeSetPath);
  const outside = changed.filter((repoPath) => {
    if (repoPath === writeSetPath) return headText !== baseText;
    if (repoPath.startsWith(`${dir}/`)) return false;
    if (GENERATED_CONTRACTS.includes(repoPath)) return false;
    return !declaresPath(writeSet, repoPath);
  });

  const self = { name, requirements: readRequirements(gitTree(root, "HEAD", spawn), dir) };
  const requirementClashes = readActiveChanges(baseTree)
    .filter((other) => other.name !== name && other.writeSet?.phase === "building")
    .flatMap((other) => requirementConflicts(self, other));

  const problems = [
    ...outside.map((repoPath) => `outside the declared set: ${repoPath}`),
    ...requirementClashes,
  ];
  if (problems.length > 0) {
    fail(`${name} branch check failed against ${base}:\n${problems.map((line) => `  - ${line}`).join("\n")}`);
  }
  return { name, checked: changed.length };
}

// ---------------------------------------------------------------------------------------------
// Command line

export function parseArguments(argv) {
  const [command, ...rest] = argv;
  const options = { command, positional: [] };
  for (let index = 0; index < rest.length; index += 1) {
    const argument = rest[index];
    if (argument === "--change" || argument === "--base") {
      const value = rest[++index];
      if (!value || value.startsWith("--")) fail(`${argument} needs a value`);
      options[argument.slice(2)] = value;
    } else if (argument.startsWith("--")) {
      fail(`unknown option ${argument}`);
    } else {
      options.positional.push(argument);
    }
  }
  return options;
}

export function main(argv, { cwd = process.cwd(), spawn = spawnSync } = {}) {
  const options = parseArguments(argv);
  if (options.command === "claim") {
    if (options.positional.length !== 1) fail("usage: pnpm change:claim <change-name>");
    return claimChange(cwd, options.positional[0], { spawn });
  }
  if (options.command === "check-branch") {
    const result = checkBranch(cwd, { change: options.change, base: options.base, spawn });
    return `${result.name}: ${result.checked} committed changed paths are inside the declared set (uncommitted edits are not checked).`;
  }
  fail("usage: openspec_write_sets.mjs claim <change> | check-branch [--change <name>] [--base <ref>]");
}

function isMainModule() {
  return process.argv[1] && import.meta.url === pathToFileURL(path.resolve(process.argv[1])).href;
}

if (isMainModule()) {
  try {
    console.log(main(process.argv.slice(2)));
  } catch (error) {
    console.error(error instanceof WriteSetError ? error.message : error);
    process.exitCode = 1;
  }
}
