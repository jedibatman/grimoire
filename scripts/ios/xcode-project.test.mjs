// The Xcode project's package wiring (design, Decision 3 and the Build Record): each of
// the five packages needs both a local package reference and a folder reference in the
// `Packages` group of `project.pbxproj`, because with the package references alone
// Xcode 27.2 silently skips the package test bundles; and `Grimoire.xctestplan` lists
// all seven test bundles.
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { describe, test } from "node:test";

const PROJECT_FILE = new URL("../../src/ios/Grimoire.xcodeproj/project.pbxproj", import.meta.url);
const TEST_PLAN_FILE = new URL("../../src/ios/Grimoire.xctestplan", import.meta.url);
const PACKAGES = ["GrimoireData", "GrimoireEvents", "GrimoireCollection", "GrimoirePortability", "GrimoireRecognition"];
const PROJECT_CONTAINER = "container:Grimoire.xcodeproj";
const TEST_BUNDLES = [
  ["GrimoireTests", PROJECT_CONTAINER],
  ["GrimoireUITests", PROJECT_CONTAINER],
  ...PACKAGES.map((name) => [`${name}Tests`, `container:Packages/${name}`]),
];

// Every object in the pbxproj text, as { id, body, start, end }: the body is the text
// between its braces, and start and end bound the whole entry with its line break.
function projectObjects(text) {
  const objects = [];
  const pattern = /^\t\t([0-9A-F]{24}) (?:\/\* [^*]* \*\/ )?= \{/gm;
  for (const match of text.matchAll(pattern)) {
    const open = match.index + match[0].length;
    let depth = 1;
    let index = open;
    for (; index < text.length && depth > 0; index += 1) {
      if (text[index] === "{") depth += 1;
      else if (text[index] === "}") depth -= 1;
    }
    const end = text.startsWith(";\n", index) ? index + 2 : index;
    objects.push({ id: match[1], body: text.slice(open, index - 1), start: match.index, end });
  }
  return objects;
}

const field = (body, key) => new RegExp(`(?:^|[\\s{;])${key} = ("[^"]*"|[^;]*);`).exec(body)?.[1]?.replace(/^"|"$/g, "");

// Answers a list of problems with the project text; empty when the wiring holds.
function checkProject(text) {
  const problems = [];
  const objects = projectObjects(text);
  const of = (isa) => objects.filter((object) => field(object.body, "isa") === isa);
  const localReferences = new Set(of("XCLocalSwiftPackageReference").map((object) => field(object.body, "relativePath")));
  const listed = new Set(
    (/packageReferences = \(([^)]*)\)/.exec(text)?.[1] ?? "").match(/[0-9A-F]{24}/g) ?? [],
  );
  const listedPaths = new Set(
    of("XCLocalSwiftPackageReference")
      .filter((object) => listed.has(object.id))
      .map((object) => field(object.body, "relativePath")),
  );
  const packagesGroups = of("PBXGroup").filter((object) => field(object.body, "path") === "Packages");
  const groupChildren = new Set(
    packagesGroups.flatMap((object) => (/children = \(([^)]*)\)/.exec(object.body)?.[1] ?? "").match(/[0-9A-F]{24}/g) ?? []),
  );
  const folders = new Set(
    of("PBXFileReference")
      .filter((object) => groupChildren.has(object.id) && field(object.body, "lastKnownFileType") === "wrapper")
      .map((object) => field(object.body, "path")),
  );
  for (const name of PACKAGES) {
    const relative = `Packages/${name}`;
    if (!localReferences.has(relative) || !listedPaths.has(relative)) {
      problems.push(`project.pbxproj has no local package reference to ${relative} in packageReferences.`);
    }
    if (!folders.has(name)) problems.push(`project.pbxproj has no folder reference to ${name} in the Packages group.`);
  }
  return problems;
}

// Answers a list of problems with the test plan text; empty when it lists exactly the seven bundles.
function checkTestPlan(text) {
  const plan = JSON.parse(text);
  const found = (plan.testTargets ?? []).map(({ target }) => `${target?.name} in ${target?.containerPath}`).sort();
  const expected = TEST_BUNDLES.map(([name, container]) => `${name} in ${container}`).sort();
  const problems = [];
  for (const item of expected) if (!found.includes(item)) problems.push(`Grimoire.xctestplan does not list ${item}.`);
  for (const item of found) if (!expected.includes(item)) problems.push(`Grimoire.xctestplan lists ${item}, which is not one of the seven.`);
  for (const { target, skipped } of plan.testTargets ?? []) {
    if (skipped) problems.push(`Grimoire.xctestplan skips ${target?.name}.`);
  }
  return problems;
}

const projectText = readFileSync(PROJECT_FILE, "utf8");
const testPlanText = readFileSync(TEST_PLAN_FILE, "utf8");

// The project text without the object `id` and without every other line naming it.
function withoutObject(text, id) {
  const object = projectObjects(text).find((candidate) => candidate.id === id);
  return (text.slice(0, object.start) + text.slice(object.end))
    .split("\n")
    .filter((line) => !line.includes(id))
    .join("\n");
}

function objectId(text, isa, key, value) {
  return projectObjects(text).find((object) => field(object.body, "isa") === isa && field(object.body, key) === value)?.id;
}

describe("Xcode project wiring", () => {
  test("the real project has both references for each package", () => {
    assert.deepEqual(checkProject(projectText), []);
  });

  test("the real test plan lists the seven test bundles", () => {
    assert.deepEqual(checkTestPlan(testPlanText), []);
  });

  test("removing the Packages folder group fails for all five packages", () => {
    const group = objectId(projectText, "PBXGroup", "path", "Packages");
    assert.ok(group, "the real project has a Packages group");
    const problems = checkProject(withoutObject(projectText, group));
    assert.deepEqual(
      problems,
      PACKAGES.map((name) => `project.pbxproj has no folder reference to ${name} in the Packages group.`),
    );
  });

  test("removing one folder reference fails for that package", () => {
    const folder = objectId(projectText, "PBXFileReference", "path", "GrimoireEvents");
    assert.ok(folder);
    assert.deepEqual(checkProject(withoutObject(projectText, folder)), [
      "project.pbxproj has no folder reference to GrimoireEvents in the Packages group.",
    ]);
  });

  test("removing one local package reference fails for that package", () => {
    const reference = objectId(projectText, "XCLocalSwiftPackageReference", "relativePath", "Packages/GrimoireData");
    assert.ok(reference);
    assert.deepEqual(checkProject(withoutObject(projectText, reference)), [
      "project.pbxproj has no local package reference to Packages/GrimoireData in packageReferences.",
    ]);
  });

  test("a test plan missing a bundle, naming an extra one, or skipping one fails", () => {
    const plan = JSON.parse(testPlanText);
    const missing = { ...plan, testTargets: plan.testTargets.filter(({ target }) => target.name !== "GrimoireCollectionTests") };
    assert.deepEqual(checkTestPlan(JSON.stringify(missing)), [
      "Grimoire.xctestplan does not list GrimoireCollectionTests in container:Packages/GrimoireCollection.",
    ]);
    const extra = {
      ...plan,
      testTargets: [...plan.testTargets, { target: { containerPath: "container:Packages/Other", identifier: "OtherTests", name: "OtherTests" } }],
    };
    assert.deepEqual(checkTestPlan(JSON.stringify(extra)), [
      "Grimoire.xctestplan lists OtherTests in container:Packages/Other, which is not one of the seven.",
    ]);
    const skipped = { ...plan, testTargets: plan.testTargets.map((entry, index) => (index === 0 ? { ...entry, skipped: true } : entry)) };
    assert.deepEqual(checkTestPlan(JSON.stringify(skipped)), [`Grimoire.xctestplan skips ${plan.testTargets[0].target.name}.`]);
  });
});
