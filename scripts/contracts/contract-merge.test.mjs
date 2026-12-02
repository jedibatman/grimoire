// Proves the .gitattributes rule for generated contracts: a two-sided change stops as a conflict
// without merge markers, and a one-sided change merges cleanly.
import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { copyFileSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";

const REPO_ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "../..");
const GENERATED = [
  "src/backend/Grimoire.Server/openapi/grimoire.json",
  "src/backend/Grimoire.Server/openapi/grimoire-public.json",
  "src/frontend/src/api/generated/schema.ts",
];

function git(root, args, { allowFailure = false } = {}) {
  const result = spawnSync("git", args, { cwd: root, encoding: "utf8" });
  if (!allowFailure) assert.equal(result.status, 0, `git ${args.join(" ")}: ${result.stderr}`);
  return result;
}

function write(root, repoPath, contents) {
  const full = path.join(root, ...repoPath.split("/"));
  mkdirSync(path.dirname(full), { recursive: true });
  writeFileSync(full, contents);
}

function read(root, repoPath) {
  return readFileSync(path.join(root, ...repoPath.split("/")), "utf8");
}

function commit(root, message) {
  git(root, ["add", "-A"]);
  git(root, ["commit", "--quiet", "-m", message]);
}

function contract(operations) {
  return `{\n  "paths": {\n${operations.map((name) => `    "/api/${name}": {}`).join(",\n")}\n  }\n}\n`;
}

function makeRepo(t) {
  const root = mkdtempSync(path.join(os.tmpdir(), "grimoire-contract-merge-"));
  t.after(() => rmSync(root, { recursive: true, force: true }));
  git(root, ["init", "--quiet", "--initial-branch=main"]);
  git(root, ["config", "user.email", "test@example.invalid"]);
  git(root, ["config", "user.name", "Test"]);
  git(root, ["config", "commit.gpgsign", "false"]);
  copyFileSync(path.join(REPO_ROOT, ".gitattributes"), path.join(root, ".gitattributes"));
  for (const file of GENERATED) write(root, file, contract(["base"]));
  commit(root, "base");
  git(root, ["switch", "--quiet", "-c", "change/x/1"]);
  return root;
}

test("the repository marks every generated contract with the binary merge driver", () => {
  for (const file of GENERATED) {
    const output = git(REPO_ROOT, ["check-attr", "merge", "linguist-generated", "--", file]).stdout;
    assert.match(output, new RegExp(`${file}: merge: binary`));
    assert.match(output, new RegExp(`${file}: linguist-generated: true`));
  }
});

test("a contract both sides changed conflicts without merge markers", (t) => {
  const root = makeRepo(t);
  for (const file of GENERATED) write(root, file, contract(["base", "branch"]));
  commit(root, "branch operation");
  git(root, ["switch", "--quiet", "main"]);
  for (const file of GENERATED) write(root, file, contract(["base", "trunk"]));
  commit(root, "trunk operation");
  git(root, ["switch", "--quiet", "change/x/1"]);

  const merge = git(root, ["merge", "--no-edit", "main"], { allowFailure: true });
  assert.notEqual(merge.status, 0);
  const conflicted = git(root, ["diff", "--name-only", "--diff-filter=U"]).stdout.trim().split("\n").sort();
  assert.deepEqual(conflicted, [...GENERATED].sort());
  for (const file of GENERATED) {
    const text = read(root, file);
    assert.doesNotMatch(text, /^(<<<<<<<|=======|>>>>>>>)/m);
    assert.equal(text, contract(["base", "branch"]));
  }
});

test("a contract only one side changed merges without a conflict", (t) => {
  const root = makeRepo(t);
  for (const file of GENERATED) write(root, file, contract(["base", "branch"]));
  commit(root, "branch operation");
  git(root, ["switch", "--quiet", "main"]);
  write(root, "README.md", "trunk work\n");
  commit(root, "unrelated trunk work");
  git(root, ["merge", "--quiet", "--no-edit", "change/x/1"]);
  for (const file of GENERATED) assert.equal(read(root, file), contract(["base", "branch"]));
});
