// Cases for the naming scan come from scripts/naming/cases.json, so this file
// spells no scanned term itself.
import assert from "node:assert/strict";
import { chmodSync, mkdirSync, mkdtempSync, readFileSync, rmSync, symlinkSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import path from "node:path";
import { spawnSync } from "node:child_process";
import test from "node:test";
import { fileURLToPath } from "node:url";

import {
  compileTerms,
  exemptionFor,
  loadTerms,
  scanFile,
  scanMode,
  staleExemptions,
} from "./check_naming.mjs";

const SCRIPT = fileURLToPath(new URL("./check_naming.mjs", import.meta.url));
const CASES = JSON.parse(readFileSync(new URL("./naming/cases.json", import.meta.url), "utf8"));
const terms = loadTerms();
const allChanges = terms.exemptions.map((entry) => entry.change);

function scanCase(entry) {
  const active = new Set(entry.activeChanges ?? allChanges);
  if (scanMode(entry.path, terms) === "skip" || exemptionFor(entry.path, terms, active)) return [];
  return scanFile(entry.path, entry.text, terms);
}

for (const entry of CASES.scan) {
  test(`scan: ${entry.name}`, () => {
    const hits = scanCase(entry);
    assert.deepEqual(hits.map((hit) => hit.term), entry.hits, JSON.stringify(hits));
    if (entry.locations) {
      assert.deepEqual(hits.map((hit) => `${hit.line}:${hit.column}`), entry.locations);
    }
  });
}

for (const entry of CASES.exemptions) {
  test(`exemption: ${entry.name}`, () => {
    const config = { ...terms.config, exemptions: entry.exemptions };
    const stale = staleExemptions(compileTerms(config), entry.files);
    assert.deepEqual(stale.map((item) => item.change), entry.stale);
    if (entry.reason) assert.equal(stale[0].reason, entry.reason);
  });
}

test("every scanned area has a seeded hit", () => {
  const areas = [
    "src/backend/", "src/frontend/", "tests/", "scripts/", ".github/workflows/", "docs/", "openspec/specs/",
    "README.md", "AGENTS.md", "compose.yml", "Dockerfile", ".dockerignore", "package.json",
  ];
  const inArea = (file, area) => (area.endsWith("/") ? file.startsWith(area) : file === area);
  for (const area of areas) {
    const seeded = CASES.scan.some((entry) => inArea(entry.path, area) && entry.hits.length > 0);
    assert.ok(seeded, `no seeded hit under ${area}`);
  }
});

function git(cwd, ...args) {
  const result = spawnSync("git", args, { cwd, encoding: "utf8" });
  assert.equal(result.status, 0, result.stderr);
}

test("command exits non-zero on hits and expired exemptions, zero when clean", () => {
  const root = mkdtempSync(path.join(tmpdir(), "naming-check-"));
  try {
    git(root, "init", "--quiet");
    const write = (file, text) => {
      mkdirSync(path.dirname(path.join(root, file)), { recursive: true });
      writeFileSync(path.join(root, file), text);
    };
    write("README.md", "# Fixture\n\nThe application.\n");
    mkdirSync(path.join(root, "src/frontend/src"), { recursive: true });
    mkdirSync(path.join(root, "docs"), { recursive: true });
    symlinkSync("../src/frontend/src", path.join(root, "docs/linked-dir"));
    write("src/backend/Grimoire.Server/openapi/grimoire.json", "{}");
    chmodSync(path.join(root, "src/backend/Grimoire.Server/openapi/grimoire.json"), 0o000);
    for (const change of allChanges) write(`openspec/changes/${change}/proposal.md`, "# Proposal\n");
    const run = () => spawnSync(process.execPath, [SCRIPT], { cwd: root, encoding: "utf8" });

    let result = run();
    assert.equal(result.status, 0, result.stdout + result.stderr);

    const seeded = CASES.scan.find((entry) => entry.name === "backend type name");
    write(seeded.path, `${seeded.text}\n`);
    result = run();
    assert.equal(result.status, 1);
    assert.match(result.stdout, new RegExp(`^${seeded.path}:${seeded.locations[0]}: ${seeded.hits[0]} `, "m"));

    const linked = path.join(root, "linked-check.mjs");
    symlinkSync(SCRIPT, linked);
    result = spawnSync(process.execPath, [linked], { cwd: root, encoding: "utf8" });
    assert.equal(result.status, 1, "a symlinked entry point still runs the check");

    rmSync(path.join(root, seeded.path));
    rmSync(path.join(root, "openspec/changes", allChanges[0]), { recursive: true });
    result = run();
    assert.equal(result.status, 1);
    assert.match(result.stdout, new RegExp(`exemption for ${allChanges[0]} has expired`));
  } finally {
    rmSync(root, { recursive: true, force: true });
  }
});

test("command exits 2 when it cannot run", () => {
  const root = mkdtempSync(path.join(tmpdir(), "naming-check-"));
  try {
    const result = spawnSync(process.execPath, [SCRIPT], { cwd: root, encoding: "utf8" });
    assert.equal(result.status, 2, result.stdout + result.stderr);
  } finally {
    rmSync(root, { recursive: true, force: true });
  }
});
