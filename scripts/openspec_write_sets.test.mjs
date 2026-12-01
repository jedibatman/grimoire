import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { mkdirSync, mkdtempSync, readdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import os from "node:os";
import path from "node:path";
import test from "node:test";

import {
  acquireLock,
  changeFromBranch,
  checkActiveWriteSets,
  checkBranch,
  claimChange,
  declaresPath,
  findConflicts,
  parsePattern,
  parseWriteSet,
  patternContains,
  patternsOverlap,
  requirementNames,
  WriteSetError,
} from "./openspec_write_sets.mjs";

const CHANGES = "openspec/changes";

function writeSet(members) {
  return JSON.stringify({ phase: "building", owned: [], ...members });
}

function change(name, members, requirements = []) {
  const claims = new Map();
  for (const [capability, requirement] of requirements) {
    claims.set(`${capability}\0${requirement}`, { capability, requirement });
  }
  return { name, writeSet: parseWriteSet(writeSet(members)), requirements: claims };
}

function overlap(a, b) {
  return patternsOverlap(parsePattern(a), parsePattern(b));
}

function writeRepoFile(root, repoPath, contents) {
  const full = path.join(root, ...repoPath.split("/"));
  mkdirSync(path.dirname(full), { recursive: true });
  writeFileSync(full, contents);
}

function git(root, ...args) {
  const result = spawnSync("git", args, { cwd: root, encoding: "utf8" });
  assert.equal(result.status, 0, `git ${args.join(" ")}: ${result.stderr}`);
  return result.stdout.trim();
}

function makeRepo(t) {
  const root = mkdtempSync(path.join(os.tmpdir(), "grimoire-write-sets-"));
  t.after(() => rmSync(root, { recursive: true, force: true }));
  git(root, "init", "--quiet", "--initial-branch=main");
  git(root, "config", "user.email", "test@example.invalid");
  git(root, "config", "user.name", "Test");
  git(root, "config", "commit.gpgsign", "false");
  writeRepoFile(root, "README.md", "readme\n");
  git(root, "add", "-A");
  git(root, "commit", "--quiet", "-m", "init");
  return root;
}

function commitAll(root, message) {
  git(root, "add", "-A");
  git(root, "commit", "--quiet", "-m", message);
}

function delta(requirement, section = "MODIFIED") {
  return `## ${section} Requirements\n\n### Requirement: ${requirement}\nThe system SHALL do it.\n`;
}

// ---------------------------------------------------------------------------------------------
// Form

test("parseWriteSet accepts the documented members and defaults", () => {
  const parsed = parseWriteSet(JSON.stringify({ phase: "planned", owned: [] }));
  assert.equal(parsed.phase, "planned");
  assert.deepEqual([parsed.owned, parsed.shared, parsed.exclude, parsed.eventIds], [[], [], [], []]);
  const full = parseWriteSet(writeSet({ owned: ["a/**", "a/b.ts", "a/c*.ts"], shared: ["README.md"], eventIds: ["1730-1739"] }));
  assert.deepEqual(full.owned.map((pattern) => pattern.kind), ["tree", "exact", "glob"]);
  assert.deepEqual(full.eventIds[0], { text: "1730-1739", first: 1730, last: 1739 });
});

test("parseWriteSet rejects malformed files and names the offending value", () => {
  const cases = [
    ["not json", /not valid JSON/],
    ["[]", /JSON object/],
    [JSON.stringify({ phase: "building", owned: [], extra: 1 }), /unknown member "extra"/],
    [JSON.stringify({ phase: "done", owned: [] }), /unknown phase "done"/],
    [JSON.stringify({ phase: "building" }), /missing "owned"/],
    [writeSet({ owned: ["/abs/path"] }), /absolute: "\/abs\/path"/],
    [writeSet({ owned: ["C:/x"] }), /absolute/],
    [writeSet({ owned: ["a\\b"] }), /unsafe/],
    [writeSet({ owned: ["a\0b"] }), /unsafe/],
    [writeSet({ owned: ["a/../b"] }), /not a canonical repository path: "a\/..\/b"/],
    [writeSet({ owned: ["a/./b"] }), /not a canonical/],
    [writeSet({ owned: ["a//b"] }), /not a canonical/],
    [writeSet({ owned: [""] }), /non-empty string/],
    [writeSet({ owned: ["a/**/b.ts"] }), /\* only in its last segment/],
    [writeSet({ owned: ["a/b**"] }), /\*\* only as its whole last segment/],
    [writeSet({ owned: ["a*/b.ts"] }), /\* only in its last segment/],
    [writeSet({ owned: ["**"] }), /whole repository/],
    [writeSet({ eventIds: ["1739-1730"] }), /first id exceeds its last: "1739-1730"/],
    [writeSet({ eventIds: ["1730"] }), /malformed event id range "1730"/],
  ];
  for (const [text, expected] of cases) {
    assert.throws(() => parseWriteSet(text, "openspec/changes/x/write-set.json"), (error) => {
      assert.ok(error instanceof WriteSetError);
      assert.match(error.message, /openspec\/changes\/x\/write-set\.json/);
      assert.match(error.message, expected);
      return true;
    }, text);
  }
});

// ---------------------------------------------------------------------------------------------
// Overlap and containment

test("pattern overlap is conservative", () => {
  assert.equal(overlap("a/**", "a/b/c.ts"), true);
  assert.equal(overlap("a/**", "a/b/**"), true);
  assert.equal(overlap("a/b/**", "a/**"), true);
  assert.equal(overlap("a/**", "b/**"), false);
  assert.equal(overlap("a/**", "ab/c.ts"), false);
  assert.equal(overlap("a/**", "a/b/*.ts"), true);
  assert.equal(overlap("a/b/**", "a/*.ts"), false);
  assert.equal(overlap("a/x.ts", "a/x.ts"), true);
  assert.equal(overlap("a/x.ts", "a/y.ts"), false);
  assert.equal(overlap("a/col*.ts", "a/collection.ts"), true);
  assert.equal(overlap("a/col*.ts", "a/deck.ts"), false);
  assert.equal(overlap("a/col*.ts", "a/collection*.ts"), true);
  assert.equal(overlap("a/col*.ts", "a/deck*.ts"), false);
  assert.equal(overlap("a/*.ts", "a/*.vue"), false);
  assert.equal(overlap("a/*.ts", "a/x*"), true);
  assert.equal(overlap("a/*.ts", "b/*.ts"), false);
});

test("containment is proved only in the documented cases", () => {
  const contains = (a, b) => patternContains(parsePattern(a), parsePattern(b));
  assert.equal(contains("a/x.ts", "a/x.ts"), true);
  assert.equal(contains("a/**", "a/b/x.ts"), true);
  assert.equal(contains("a/**", "a/b/**"), true);
  assert.equal(contains("a/**", "a/*.ts"), true);
  assert.equal(contains("a/*.ts", "a/x.ts"), true);
  assert.equal(contains("a/*.ts", "a/*.ts"), true);
  assert.equal(contains("a/col*.ts", "a/collection*.ts"), false);
  assert.equal(contains("a/x.ts", "a/**"), false);
  assert.equal(contains("a/b/**", "a/**"), false);
});

// ---------------------------------------------------------------------------------------------
// Conflicts

const CATALOG = "src/backend/Grimoire.Server/Features/Catalog";
const LOOKUP = `${CATALOG}/Contracts/ICatalogPrintLookup.cs`;
const TESTS = "tests/Grimoire.Server.IntegrationTests";
const OPENAPI_TESTS = `${TESTS}/OpenApi/AppOpenApiDocumentTests.cs`;

test("two building changes that own the same file conflict", () => {
  const conflicts = findConflicts([change("a", { owned: [`${CATALOG}/**`] }), change("b", { owned: [LOOKUP] })]);
  assert.equal(conflicts.length, 1);
  assert.match(conflicts[0], /a owns ".*Catalog\/\*\*" and b owns ".*ICatalogPrintLookup\.cs"/);
});

test("an exclusion yields a file to another change", () => {
  assert.deepEqual(findConflicts([
    change("a", { owned: [`${CATALOG}/**`], exclude: [LOOKUP] }),
    change("b", { owned: [LOOKUP] }),
  ]), []);
});

test("an exclusion that cannot be proved does not waive the overlap", () => {
  const conflicts = findConflicts([
    change("a", { owned: ["src/frontend/src/api/**"], exclude: ["src/frontend/src/api/col*.ts"] }),
    change("b", { owned: ["src/frontend/src/api/collection*.ts"] }),
  ]);
  assert.equal(conflicts.length, 1);
});

test("a broad owner yields a list file it must still edit", () => {
  const a = change("a", { owned: [`${TESTS}/**`], exclude: [OPENAPI_TESTS], shared: [OPENAPI_TESTS] });
  const b = change("b", { owned: [], shared: [OPENAPI_TESTS] });
  assert.deepEqual(findConflicts([a, b]), []);
});

test("an owner without an exclusion conflicts with a change that shares its file", () => {
  const conflicts = findConflicts([change("a", { owned: [`${TESTS}/**`] }), change("b", { shared: [OPENAPI_TESTS] })]);
  assert.equal(conflicts.length, 1);
  assert.match(conflicts[0], /a owns .* and b shares/);
});

test("shared files and planned changes do not conflict", () => {
  assert.deepEqual(findConflicts([change("a", { shared: ["README.md"] }), change("b", { shared: ["README.md"] })]), []);
  const planned = { ...change("p", { owned: [LOOKUP] }) };
  planned.writeSet = { ...planned.writeSet, phase: "planned" };
  assert.deepEqual(findConflicts([planned, change("b", { owned: [LOOKUP] })]), []);
});

test("intersecting event id ranges conflict", () => {
  const conflicts = findConflicts([change("a", { eventIds: ["1730-1739"] }), change("b", { eventIds: ["1735-1744"] })]);
  assert.deepEqual(conflicts, ["a takes event ids 1730-1739 and b takes 1735-1744"]);
  assert.deepEqual(findConflicts([change("a", { eventIds: ["1730-1739"] }), change("b", { eventIds: ["1740-1749"] })]), []);
});

test("two building changes that touch the same requirement conflict", () => {
  const requirement = ["vue-frontend-application", "Bounded Frontend Payload And Browser Storage"];
  const conflicts = findConflicts([change("a", {}, [requirement]), change("b", {}, [requirement])]);
  assert.deepEqual(conflicts, [
    'a and b both change requirement "Bounded Frontend Payload And Browser Storage" in vue-frontend-application',
  ]);
});

test("requirementNames reads every delta section, including renames", () => {
  const text = [
    "## ADDED Requirements", "", "### Requirement: One", "Text.", "",
    "## MODIFIED Requirements", "", "### Requirement: Two", "",
    "## REMOVED Requirements", "", "### Requirement: Three", "",
    "## RENAMED Requirements", "", "- FROM: `### Requirement: Four`", "- TO: `### Requirement: Five`",
  ].join("\n");
  assert.deepEqual([...requirementNames(text)].sort(), ["Five", "Four", "One", "Three", "Two"]);
});

// ---------------------------------------------------------------------------------------------
// The governance check on a tree

test("checkActiveWriteSets reads active changes and ignores archived ones", (t) => {
  const root = makeRepo(t);
  checkActiveWriteSets(root);
  writeRepoFile(root, `${CHANGES}/a/write-set.json`, writeSet({ owned: ["src/x.ts"] }));
  writeRepoFile(root, `${CHANGES}/archive/2026-01-01-b/write-set.json`, writeSet({ owned: ["src/x.ts"] }));
  writeRepoFile(root, `${CHANGES}/archive/2026-01-01-c/write-set.json`, "not json");
  checkActiveWriteSets(root);
  writeRepoFile(root, `${CHANGES}/b/write-set.json`, writeSet({ owned: ["src/**"] }));
  assert.throws(() => checkActiveWriteSets(root), /a owns "src\/x\.ts" and b owns "src\/\*\*"/);
  writeRepoFile(root, `${CHANGES}/b/write-set.json`, "{");
  assert.throws(() => checkActiveWriteSets(root), /openspec\/changes\/b\/write-set\.json is not valid JSON/);
});

test("checkActiveWriteSets finds requirement conflicts in delta specs", (t) => {
  const root = makeRepo(t);
  for (const name of ["a", "b"]) {
    writeRepoFile(root, `${CHANGES}/${name}/write-set.json`, writeSet({}));
    writeRepoFile(root, `${CHANGES}/${name}/specs/cap/spec.md`, delta("Shared Rule"));
  }
  assert.throws(() => checkActiveWriteSets(root), /a and b both change requirement "Shared Rule" in cap/);
});

// ---------------------------------------------------------------------------------------------
// Claims

test("change:claim commits a free write set on the trunk", (t) => {
  const root = makeRepo(t);
  writeRepoFile(root, `${CHANGES}/a/write-set.json`, writeSet({ owned: ["src/a/**"] }));
  const message = claimChange(root, "a");
  assert.match(message, /claim a \(building, 1 owned\)/);
  assert.equal(git(root, "status", "--porcelain"), "");
  assert.equal(git(root, "log", "-1", "--format=%s"), message);
  assert.equal(git(root, "log", "-1", "--format=%G?"), "N");
});

test("change:claim refuses an overlap and commits nothing", (t) => {
  const root = makeRepo(t);
  writeRepoFile(root, `${CHANGES}/a/write-set.json`, writeSet({ owned: ["src/**"] }));
  commitAll(root, "a building");
  const head = git(root, "rev-parse", "HEAD");
  writeRepoFile(root, `${CHANGES}/b/write-set.json`, writeSet({ owned: ["src/b.ts"] }));
  assert.throws(() => claimChange(root, "b"), /a owns "src\/\*\*" and b owns "src\/b\.ts"/);
  assert.equal(git(root, "rev-parse", "HEAD"), head);
});

test("change:claim refuses the wrong checkout and other changes", (t) => {
  const root = makeRepo(t);
  writeRepoFile(root, `${CHANGES}/a/write-set.json`, writeSet({}));
  writeRepoFile(root, "src/other.ts", "x\n");
  assert.throws(() => claimChange(root, "a"), /also changed: src\/other\.ts/);
  rmSync(path.join(root, "src"), { recursive: true });
  git(root, "switch", "--quiet", "-c", "change/a/1");
  assert.throws(() => claimChange(root, "a"), /runs only in the checkout that has main checked out; this one is on change\/a\/1/);
  git(root, "switch", "--quiet", "main");
  assert.throws(() => claimChange(root, "../a"), /usage/);
});

test("change:claim refuses to move a building change back to planned", (t) => {
  const root = makeRepo(t);
  writeRepoFile(root, `${CHANGES}/a/write-set.json`, writeSet({ owned: ["src/**"] }));
  commitAll(root, "a building");
  writeRepoFile(root, `${CHANGES}/a/write-set.json`, JSON.stringify({ phase: "planned", owned: [] }));
  assert.throws(() => claimChange(root, "a"), /a is building on main; it stays building until it archives/);
  writeRepoFile(root, `${CHANGES}/a/write-set.json`, writeSet({ owned: [] }));
  assert.match(claimChange(root, "a"), /building, 0 owned/);
});

test("change:claim refuses while another claim holds the lock", (t) => {
  const root = makeRepo(t);
  const lockDir = path.join(root, ".git", "grimoire-change-claim.lock");
  mkdirSync(lockDir);
  writeFileSync(path.join(lockDir, "holder"), `${process.pid}\n`);
  writeRepoFile(root, `${CHANGES}/a/write-set.json`, writeSet({}));
  assert.throws(() => claimChange(root, "a"), /change claim lock is held by process/);
});

test("acquireLock reclaims a lock whose holder has ended", (t) => {
  const dir = mkdtempSync(path.join(os.tmpdir(), "grimoire-lock-"));
  t.after(() => rmSync(dir, { recursive: true, force: true }));
  const lockDir = path.join(dir, "lock");
  const release = acquireLock(lockDir, { pid: 111, alive: () => false });
  assert.throws(() => acquireLock(lockDir, { pid: 222, alive: (pid) => pid === 111 }), /held by process 111/);
  const second = acquireLock(lockDir, { pid: 222, alive: () => false });
  second();
  release();
});

// ---------------------------------------------------------------------------------------------
// Branch diff check

function branchRepo(t, members = { owned: ["src/a/**"] }) {
  const root = makeRepo(t);
  writeRepoFile(root, `${CHANGES}/a/write-set.json`, writeSet(members));
  writeRepoFile(root, "src/a/one.ts", "one\n");
  writeRepoFile(root, "src/b/two.ts", "two\n");
  commitAll(root, "claim a");
  git(root, "switch", "--quiet", "-c", "change/a/1");
  return root;
}

test("changeFromBranch reads change/<name>/<part>", () => {
  assert.equal(changeFromBranch("change/add-collection-import/1"), "add-collection-import");
  assert.equal(changeFromBranch("change/a/b/c"), undefined);
  assert.equal(changeFromBranch("feature/x"), undefined);
});

test("a branch that stays inside its write set passes", (t) => {
  const root = branchRepo(t);
  writeRepoFile(root, "src/a/one.ts", "changed\n");
  writeRepoFile(root, "src/a/new.ts", "new\n");
  writeRepoFile(root, `${CHANGES}/a/tasks.md`, "- [x] done\n");
  writeRepoFile(root, "src/frontend/src/api/generated/schema.ts", "export {};\n");
  writeRepoFile(root, "src/backend/Grimoire.Server/openapi/grimoire.json", "{}\n");
  commitAll(root, "work");
  assert.deepEqual(checkBranch(root), { name: "a", checked: 5 });
});

test("a branch that edits an undeclared file fails", (t) => {
  const root = branchRepo(t);
  writeRepoFile(root, "src/b/two.ts", "changed\n");
  commitAll(root, "stray");
  assert.throws(() => checkBranch(root), /a branch check failed against main:\n {2}- outside the declared set: src\/b\/two\.ts/);
});

test("deleted and renamed paths are checked under both names", (t) => {
  const root = branchRepo(t);
  git(root, "mv", "src/b/two.ts", "src/a/two.ts");
  commitAll(root, "move");
  assert.throws(() => checkBranch(root), /outside the declared set: src\/b\/two\.ts/);
});

test("a branch that widens its own claim fails on the write set and the new path", (t) => {
  const root = branchRepo(t);
  writeRepoFile(root, `${CHANGES}/a/write-set.json`, writeSet({ owned: ["src/a/**", "src/b/**"] }));
  writeRepoFile(root, "src/b/two.ts", "changed\n");
  commitAll(root, "widen");
  assert.throws(() => checkBranch(root), (error) => {
    assert.match(error.message, /outside the declared set: openspec\/changes\/a\/write-set\.json/);
    assert.match(error.message, /outside the declared set: src\/b\/two\.ts/);
    return true;
  });
});

test("the declared set is read from the base tip, so a trunk claim widens the branch", (t) => {
  const root = branchRepo(t);
  writeRepoFile(root, "src/b/two.ts", "changed\n");
  commitAll(root, "work");
  git(root, "switch", "--quiet", "main");
  writeRepoFile(root, `${CHANGES}/a/write-set.json`, writeSet({ owned: ["src/a/**", "src/b/**"] }));
  claimChange(root, "a");
  git(root, "switch", "--quiet", "change/a/1");
  assert.equal(checkBranch(root).name, "a");
});

test("a branch that takes a requirement another build holds fails", (t) => {
  const root = makeRepo(t);
  writeRepoFile(root, `${CHANGES}/a/write-set.json`, writeSet({ owned: ["src/a/**"] }));
  writeRepoFile(root, `${CHANGES}/b/write-set.json`, writeSet({ owned: ["src/b/**"] }));
  writeRepoFile(root, `${CHANGES}/b/specs/cap/spec.md`, delta("Held Rule"));
  writeRepoFile(root, `${CHANGES}/c/write-set.json`, JSON.stringify({ phase: "planned", owned: [] }));
  writeRepoFile(root, `${CHANGES}/c/specs/cap/spec.md`, delta("Planned Rule"));
  commitAll(root, "claims");
  git(root, "switch", "--quiet", "-c", "change/a/1");
  writeRepoFile(root, `${CHANGES}/a/specs/cap/spec.md`, `${delta("Planned Rule")}\n### Requirement: Free Rule\nText.\n`);
  commitAll(root, "free deltas");
  assert.equal(checkBranch(root).name, "a");
  writeRepoFile(root, `${CHANGES}/a/specs/cap/spec.md`, delta("Held Rule"));
  commitAll(root, "held delta");
  assert.throws(() => checkBranch(root), /a and b both change requirement "Held Rule" in cap/);
});

test("the branch check needs a change name and a base write set", (t) => {
  const root = makeRepo(t);
  git(root, "switch", "--quiet", "-c", "feature/x");
  assert.throws(() => checkBranch(root), /name the branch change\/<name>\/<part> or pass --change <name> \(branch: feature\/x\)/);
  assert.throws(() => checkBranch(root, { change: "missing" }), /missing has no write-set\.json on main/);
});

test("--change and --base select the change and base", (t) => {
  const root = branchRepo(t);
  git(root, "branch", "-m", "older-name");
  git(root, "branch", "trunk-copy", "main");
  writeRepoFile(root, "src/a/one.ts", "changed\n");
  commitAll(root, "work");
  assert.equal(checkBranch(root, { change: "a", base: "trunk-copy" }).name, "a");
});

test("requirement conflicts hold across ADDED, MODIFIED, REMOVED, and RENAMED", (t) => {
  const root = makeRepo(t);
  writeRepoFile(root, `${CHANGES}/a/write-set.json`, writeSet({}));
  writeRepoFile(root, `${CHANGES}/a/specs/cap/spec.md`, delta("Old Rule", "REMOVED"));
  writeRepoFile(root, `${CHANGES}/b/write-set.json`, writeSet({}));
  writeRepoFile(root, `${CHANGES}/b/specs/cap/spec.md`,
    "## RENAMED Requirements\n\n- FROM: `### Requirement: Old Rule`\n- TO: `### Requirement: New Rule`\n");
  writeRepoFile(root, `${CHANGES}/c/write-set.json`, writeSet({}));
  writeRepoFile(root, `${CHANGES}/c/specs/cap/spec.md`, delta("New Rule", "ADDED"));
  assert.throws(() => checkActiveWriteSets(root), (error) => {
    assert.match(error.message, /a and b both change requirement "Old Rule" in cap/);
    assert.match(error.message, /b and c both change requirement "New Rule" in cap/);
    return true;
  });
});

test("change:claim works from the trunk checkout while a worktree builds a branch", (t) => {
  const root = makeRepo(t);
  const worktree = path.join(root, ".worktrees", "a-1");
  git(root, "worktree", "add", "--quiet", "-b", "change/a/1", worktree, "main");
  writeRepoFile(root, ".gitignore", ".worktrees/\n");
  commitAll(root, "ignore worktrees");
  writeRepoFile(worktree, `${CHANGES}/b/write-set.json`, writeSet({}));
  assert.throws(() => claimChange(worktree, "b"), /this one is on change\/a\/1/);
  writeRepoFile(root, `${CHANGES}/b/write-set.json`, writeSet({ owned: ["src/b/**"] }));
  assert.match(claimChange(root, "b"), /claim b/);
  assert.equal(git(worktree, "show", `main:${CHANGES}/b/write-set.json`), writeSet({ owned: ["src/b/**"] }));
});

test("a deleted undeclared path fails the branch check", (t) => {
  const root = branchRepo(t);
  git(root, "rm", "--quiet", "src/b/two.ts");
  commitAll(root, "delete");
  assert.throws(() => checkBranch(root), /outside the declared set: src\/b\/two\.ts/);
});

test("a yielded list file is in both changes' declared sets", () => {
  const a = change("a", { owned: [`${TESTS}/**`], exclude: [OPENAPI_TESTS, `${TESTS}/Catalog/**`], shared: [OPENAPI_TESTS] });
  const b = change("b", { shared: [OPENAPI_TESTS] });
  assert.equal(declaresPath(a.writeSet, OPENAPI_TESTS), true);
  assert.equal(declaresPath(b.writeSet, OPENAPI_TESTS), true);
  assert.equal(declaresPath(a.writeSet, `${TESTS}/Catalog/ImportTests.cs`), false);
  assert.equal(declaresPath(a.writeSet, `${TESTS}/Decks/DeckTests.cs`), true);
  assert.equal(declaresPath(b.writeSet, `${TESTS}/Decks/DeckTests.cs`), false);
});

test("the branch check honours exclude plus shared", (t) => {
  const root = branchRepo(t, { owned: ["src/**"], exclude: ["src/b/**", "src/a/list.ts"], shared: ["src/a/list.ts"] });
  writeRepoFile(root, "src/a/list.ts", "shared edit\n");
  writeRepoFile(root, "src/a/one.ts", "owned edit\n");
  commitAll(root, "inside");
  assert.equal(checkBranch(root).checked, 2);
  writeRepoFile(root, "src/b/two.ts", "excluded edit\n");
  commitAll(root, "excluded");
  assert.throws(() => checkBranch(root), /outside the declared set: src\/b\/two\.ts/);
});

test("a rename into an undeclared path fails under its new name", (t) => {
  const root = branchRepo(t);
  git(root, "mv", "src/a/one.ts", "src/b/one.ts");
  commitAll(root, "move out");
  assert.throws(() => checkBranch(root), (error) => {
    assert.match(error.message, /outside the declared set: src\/b\/one\.ts/);
    assert.doesNotMatch(error.message, /src\/a\/one\.ts/);
    return true;
  });
});

test("a missing base is named as a missing base", (t) => {
  const root = branchRepo(t);
  assert.throws(() => checkBranch(root, { base: "origin/main" }), /the base origin\/main is not a commit in this repository/);
});

test("requirementNames accepts the lenient forms OpenSpec applies", () => {
  const text = [
    "## Modified Requirements", "###Requirement:  Spaced  Name", "",
    "## removed requirements", "- `### Requirement: Bullet Removal`", "",
    "##  Renamed Requirements", "FROM: `### Requirement: Bare From`", "TO: `### Requirement: Bare To`",
  ].join("\n");
  assert.deepEqual([...requirementNames(text)].sort(), ["Bare From", "Bare To", "Bullet Removal", "Spaced Name"]);
});

test("the claim lock is never visible without its holder", (t) => {
  const dir = mkdtempSync(path.join(os.tmpdir(), "grimoire-lock-"));
  t.after(() => rmSync(dir, { recursive: true, force: true }));
  const lockDir = path.join(dir, "lock");
  mkdirSync(lockDir);
  writeFileSync(path.join(lockDir, "holder"), "garbage\n");
  assert.throws(() => acquireLock(lockDir, { pid: 5, alive: () => false }), /has no readable holder; remove it/);
  rmSync(lockDir, { recursive: true });
  mkdirSync(lockDir);
  const release = acquireLock(lockDir, { pid: 5, alive: () => false });
  assert.equal(readFileSync(path.join(lockDir, "holder"), "utf8"), "5\n");
  release();
  assert.deepEqual(readdirSync(dir), []);
});
